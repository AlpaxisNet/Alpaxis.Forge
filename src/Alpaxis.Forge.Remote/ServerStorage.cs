using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Alpaxis.Forge.Protocol.Session;
using Alpaxis.Forge.Storage;

namespace Alpaxis.Forge.Remote;

/// <summary>The files of a connected game server, as the account's folder rights show them; paths are written <c>levels/start.nw</c>.</summary>
public sealed class ServerStorage : IForgeStorage, IDisposable
{
	private readonly IRcSession _session;
	private readonly IRcFileBrowser _files;
	private readonly SemaphoreSlim _turn = new(1, 1);
	private readonly ConcurrentDictionary<string, FileBrowserEntry> _opened = new(StringComparer.OrdinalIgnoreCase);

	/// <summary>Makes the storage of a session.</summary>
	/// <param name="session">The connected session.</param>
	/// <param name="files">The view of the server's files that only this storage uses.</param>
	public ServerStorage(IRcSession session, IRcFileBrowser files)
	{
		_session = session;
		_files = files;
	}

	/// <summary>How long the server may take to answer a request.</summary>
	public TimeSpan Timeout { get; init; } = TimeSpan.FromSeconds(30);

	/// <summary>Reads a file; returns null when it does not exist. Throws <see cref="IOException"/> when the server does not send it.</summary>
	/// <param name="path">The file.</param>
	/// <param name="cancel">Ends the wait.</param>
	public async Task<byte[]?> ReadAsync(string path, CancellationToken cancel = default)
	{
		var file = Clean(path);
		await _turn.WaitAsync(cancel).ConfigureAwait(false);
		try
		{
			if (await FindAsync(file, cancel).ConfigureAwait(false) is not { } entry)
				return null;
			var content = entry.Size == 0 ? [] : await _files.DownloadAsync(FolderOf(file) + entry.Name, cancel).ConfigureAwait(false);
			cancel.ThrowIfCancellationRequested();
			if (content is null)
				throw new IOException($"The server did not send {file}{Reason()}.");
			_opened[file] = entry;
			return content;
		}
		finally
		{
			_turn.Release();
		}
	}

	/// <summary>
	///     Writes a file and waits until the server has taken it. Throws <see cref="ServerFileChangedException"/> when someone else
	///     changed the file after it was read here, and <see cref="IOException"/> when the server refuses it.
	/// </summary>
	/// <param name="path">The file.</param>
	/// <param name="content">What it shall hold.</param>
	/// <param name="cancel">Ends the wait.</param>
	public Task WriteAsync(string path, byte[] content, CancellationToken cancel = default) => WriteAsync(path, content, false, cancel);

	/// <summary>Writes a file as <see cref="WriteAsync(string, byte[], CancellationToken)"/> does.</summary>
	/// <param name="path">The file.</param>
	/// <param name="content">What it shall hold.</param>
	/// <param name="overwrite">Whether a change someone else made after the file was read here is replaced.</param>
	/// <param name="cancel">Ends the wait.</param>
	public async Task WriteAsync(string path, byte[] content, bool overwrite, CancellationToken cancel = default)
	{
		var file = Clean(path);
		var folder = FolderOf(file);
		await _turn.WaitAsync(cancel).ConfigureAwait(false);
		try
		{
			var rights = await RightsAsync(cancel).ConfigureAwait(false);
			if (!rights.Any(right => right.AllowsWrite && right.Covers(folder, file[folder.Length..])))
				throw new IOException($"Your account may not write {file} on this server.");
			if (_session.MaxUploadFileSize > 0 && content.LongLength > _session.MaxUploadFileSize)
				throw new IOException($"{file} has {content.LongLength} bytes; the server takes at most {_session.MaxUploadFileSize}.");
			var before = await FindAsync(file, cancel).ConfigureAwait(false);
			if (!overwrite && _opened.TryGetValue(file, out var opened) && (before is null || before.Modified != opened.Modified || before.Size != opened.Size))
				throw new ServerFileChangedException(file, before is null);
			await UploadAsync(folder, before?.Name ?? file[folder.Length..], content, cancel).ConfigureAwait(false);
			var after = await FindAsync(file, cancel).ConfigureAwait(false);
			if (after is null || after.Size != content.LongLength)
				throw new IOException($"The server did not keep {file} as it was sent.");
			_opened[file] = after;
		}
		finally
		{
			_turn.Release();
		}
	}

	/// <inheritdoc/>
	public async Task<IReadOnlyList<string>> ListAsync(string folder, CancellationToken cancel = default)
	{
		var place = CleanFolder(folder);
		await _turn.WaitAsync(cancel).ConfigureAwait(false);
		try
		{
			var names = SubfoldersOf(place, await RightsAsync(cancel).ConfigureAwait(false)).Concat((await EntriesAsync(place, cancel).ConfigureAwait(false)).Select(entry => entry.Name.TrimEnd('/')));
			return names.Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.Ordinal).ToList();
		}
		finally
		{
			_turn.Release();
		}
	}

	/// <inheritdoc/>
	public async Task<bool> IsFolderAsync(string path, CancellationToken cancel = default)
	{
		await _turn.WaitAsync(cancel).ConfigureAwait(false);
		try
		{
			return await HasFolderAsync(CleanFolder(path), cancel).ConfigureAwait(false);
		}
		finally
		{
			_turn.Release();
		}
	}

	/// <inheritdoc/>
	public async Task<bool> ExistsAsync(string path, CancellationToken cancel = default)
	{
		await _turn.WaitAsync(cancel).ConfigureAwait(false);
		try
		{
			return await HasFolderAsync(CleanFolder(path), cancel).ConfigureAwait(false) || await FindAsync(Clean(path), cancel).ConfigureAwait(false) is not null;
		}
		finally
		{
			_turn.Release();
		}
	}

	/// <summary>Ends the use of the storage; the session stays connected.</summary>
	public void Dispose() => _turn.Dispose();

	private static string Clean(string path) => path.Replace('\\', '/').Trim('/');

	private static string CleanFolder(string path) => Clean(path) is { Length: > 0 } folder ? folder + "/" : "";

	private static string FolderOf(string file) => file[..(file.LastIndexOf('/') + 1)];

	private static IEnumerable<string> SubfoldersOf(string folder, IReadOnlyList<FileBrowserFolder> rights) =>
		rights.Select(right => right.Folder.Replace('\\', '/')).Where(name => name.Length > folder.Length && name.StartsWith(folder, StringComparison.OrdinalIgnoreCase)).Select(name => name[folder.Length..name.IndexOf('/', folder.Length)]);

	private string Reason() => _session.LastError is { Length: > 0 } error ? ": " + error.TrimEnd('.') : "";

	private async Task<bool> HasFolderAsync(string folder, CancellationToken cancel)
	{
		if (folder.Length == 0 || (await RightsAsync(cancel).ConfigureAwait(false)).Any(right => right.Folder.Replace('\\', '/').StartsWith(folder, StringComparison.OrdinalIgnoreCase)))
			return true;
		var name = folder.TrimEnd('/');
		var parent = FolderOf(name);
		return (await EntriesAsync(parent, cancel).ConfigureAwait(false)).Any(entry => entry.IsDirectory && string.Equals(entry.Name.TrimEnd('/'), name[parent.Length..], StringComparison.OrdinalIgnoreCase));
	}

	private async Task<FileBrowserEntry?> FindAsync(string file, CancellationToken cancel)
	{
		var folder = FolderOf(file);
		return (await EntriesAsync(folder, cancel).ConfigureAwait(false)).FirstOrDefault(entry => !entry.IsDirectory && string.Equals(entry.Name, file[folder.Length..], StringComparison.OrdinalIgnoreCase));
	}

	private async Task<IReadOnlyList<FileBrowserFolder>> RightsAsync(CancellationToken cancel) => _files.Folders.Count > 0
		? _files.Folders
		: (await AskAsync<ValueEventArgs<IReadOnlyList<FileBrowserFolder>>>(handler => _files.FoldersReceived += handler, handler => _files.FoldersReceived -= handler, _ => true, _files.StartAsync, "the folder list", cancel).ConfigureAwait(false)).Value;

	private async Task<IReadOnlyList<FileBrowserEntry>> EntriesAsync(string folder, CancellationToken cancel)
	{
		if ((await RightsAsync(cancel).ConfigureAwait(false)).FirstOrDefault(right => string.Equals(right.Folder.Replace('\\', '/'), folder, StringComparison.OrdinalIgnoreCase)) is not { } right || folder.Length == 0)
			return [];
		return (await AskAsync<FileBrowserFilesEventArgs>(handler => _files.FilesReceived += handler, handler => _files.FilesReceived -= handler, answer => string.Equals(CleanFolder(answer.Folder), folder, StringComparison.OrdinalIgnoreCase), () => _files.ChangeFolderAsync(right.Folder), "the files of " + folder, cancel).ConfigureAwait(false)).Files;
	}

	private async Task UploadAsync(string folder, string name, byte[] content, CancellationToken cancel)
	{
		TextEventArgs answer;
		try
		{
			answer = await AskAsync<TextEventArgs>(handler => _session.FileBrowserMessageReceived += handler, handler => _session.FileBrowserMessageReceived -= handler, message => UploadAnswer.Read(folder, name, message.Text) is not null, () => _files.UploadAsync(folder + name, content, cancel), "the upload of " + folder + name, cancel).ConfigureAwait(false);
		}
		catch (TimeoutException)
		{
			return;
		}
		if (UploadAnswer.Read(folder, name, answer.Text) is { Accepted: false } refused)
			throw new IOException(refused.Message);
	}

	private async Task<T> AskAsync<T>(Action<EventHandler<T>> subscribe, Action<EventHandler<T>> unsubscribe, Func<T, bool> matches, Func<Task<bool>> request, string what, CancellationToken cancel)
	{
		var answer = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
		void OnAnswer(object? sender, T value)
		{
			if (matches(value))
				answer.TrySetResult(value);
		}
		void OnDisconnected(object? sender, DisconnectedEventArgs value) => answer.TrySetException(new IOException($"The connection to the server ended before {what} arrived."));
		subscribe(OnAnswer);
		_session.Disconnected += OnDisconnected;
		try
		{
			if (!await request().ConfigureAwait(false))
				throw new IOException($"The request for {what} could not be sent{Reason()}.");
			return await answer.Task.WaitAsync(Timeout, cancel).ConfigureAwait(false);
		}
		finally
		{
			unsubscribe(OnAnswer);
			_session.Disconnected -= OnDisconnected;
		}
	}
}
