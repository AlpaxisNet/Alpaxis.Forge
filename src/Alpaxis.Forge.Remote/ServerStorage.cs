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
	private static readonly FileBrowserEntry Unknown = new("", "", -1, -1);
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
			_opened.TryAdd(file, entry);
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
	public Task WriteAsync(string path, byte[] content, bool overwrite, CancellationToken cancel = default) => StoreAsync(path, content, overwrite, true, cancel);

	/// <summary>Puts a file on the server that was not edited here and replaces one of the same name; an editor that has that one open still notices the change.</summary>
	/// <param name="path">The file.</param>
	/// <param name="content">What it shall hold.</param>
	/// <param name="cancel">Ends the wait.</param>
	public Task UploadAsync(string path, byte[] content, CancellationToken cancel = default) => StoreAsync(path, content, true, false, cancel);

	/// <summary>Deletes a file. Throws <see cref="IOException"/> when the server keeps it.</summary>
	/// <param name="path">The file.</param>
	/// <param name="cancel">Ends the wait.</param>
	public async Task DeleteAsync(string path, CancellationToken cancel = default)
	{
		var file = Clean(path);
		await _turn.WaitAsync(cancel).ConfigureAwait(false);
		try
		{
			await RequireWriteAsync(file, cancel).ConfigureAwait(false);
			var entry = await FindAsync(file, cancel).ConfigureAwait(false) ?? throw new IOException($"{file} does not exist any more.");
			if (!await _files.DeleteAsync(FolderOf(file) + entry.Name).ConfigureAwait(false))
				throw new IOException($"{file} could not be deleted{Reason()}.");
			if (await FindAsync(file, cancel).ConfigureAwait(false) is not null)
				throw new IOException($"The server did not delete {file}.");
		}
		finally
		{
			_turn.Release();
		}
	}

	/// <summary>Gives a file another name in its folder. Throws <see cref="IOException"/> when the name is taken or the server refuses it.</summary>
	/// <param name="path">The file.</param>
	/// <param name="name">The new name.</param>
	/// <param name="cancel">Ends the wait.</param>
	public Task RenameAsync(string path, string name, CancellationToken cancel = default) => RelocateAsync(path, FolderOf(Clean(path)) + name, file => _files.RenameAsync(file, name), cancel);

	/// <summary>Moves a file to another folder. Throws <see cref="IOException"/> when that folder has a file of its name or the server refuses it.</summary>
	/// <param name="path">The file.</param>
	/// <param name="folder">The folder.</param>
	/// <param name="cancel">Ends the wait.</param>
	public Task MoveAsync(string path, string folder, CancellationToken cancel = default) => RelocateAsync(path, CleanFolder(folder) + Clean(path)[FolderOf(Clean(path)).Length..], file => _files.MoveAsync(file, CleanFolder(folder)), cancel);

	private async Task RelocateAsync(string path, string target, Func<string, Task<bool>> request, CancellationToken cancel)
	{
		var file = Clean(path);
		var same = file.Equals(target, StringComparison.OrdinalIgnoreCase);
		await _turn.WaitAsync(cancel).ConfigureAwait(false);
		try
		{
			await RequireWriteAsync(file, cancel).ConfigureAwait(false);
			await RequireWriteAsync(target, cancel).ConfigureAwait(false);
			var entry = await FindAsync(file, cancel).ConfigureAwait(false) ?? throw new IOException($"{file} does not exist any more.");
			if (!same && await FindAsync(target, cancel).ConfigureAwait(false) is not null)
				throw new IOException($"{target} exists already.");
			if (!await request(FolderOf(file) + entry.Name).ConfigureAwait(false))
				throw new IOException($"{file} could not be moved{Reason()}.");
			var after = await FindAsync(target, cancel).ConfigureAwait(false);
			if (after is null || (!same && await FindAsync(file, cancel).ConfigureAwait(false) is not null))
				throw new IOException($"The server did not move {file} to {target}.");
			if (_opened.TryRemove(file, out var opened))
				_opened[target] = entry.Modified == opened.Modified && entry.Size == opened.Size ? after : opened;
		}
		finally
		{
			_turn.Release();
		}
	}

	private async Task RequireWriteAsync(string file, CancellationToken cancel)
	{
		var folder = FolderOf(file);
		if (!(await RightsAsync(cancel).ConfigureAwait(false)).Any(right => right.AllowsWrite && right.Covers(folder, file[folder.Length..])))
			throw new IOException($"Your account may not write {file} on this server.");
	}

	private async Task StoreAsync(string path, byte[] content, bool overwrite, bool remember, CancellationToken cancel)
	{
		var file = Clean(path);
		var folder = FolderOf(file);
		await _turn.WaitAsync(cancel).ConfigureAwait(false);
		try
		{
			await RequireWriteAsync(file, cancel).ConfigureAwait(false);
			if (_session.MaxUploadFileSize > 0 && content.LongLength > _session.MaxUploadFileSize)
				throw new IOException($"{file} has {content.LongLength} bytes; the server takes at most {_session.MaxUploadFileSize}.");
			var before = await FindAsync(file, cancel).ConfigureAwait(false);
			if (!overwrite && _opened.TryGetValue(file, out var opened) && (before is null || before.Modified != opened.Modified || before.Size != opened.Size))
				throw new ServerFileChangedException(file, before is null, opened != Unknown);
			await UploadAsync(folder, before?.Name ?? file[folder.Length..], content, cancel).ConfigureAwait(false);
			var after = await FindAsync(file, cancel).ConfigureAwait(false);
			if (after is null || after.Size != content.LongLength)
				throw new IOException($"The server did not keep {file} as it was sent.");
			if (remember)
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

	/// <summary>Lists a folder with what the server tells about each entry, folders first.</summary>
	/// <param name="folder">The folder; empty for the top.</param>
	/// <param name="cancel">Ends the wait.</param>
	public async Task<IReadOnlyList<ServerEntry>> BrowseAsync(string folder, CancellationToken cancel = default)
	{
		var place = CleanFolder(folder);
		await _turn.WaitAsync(cancel).ConfigureAwait(false);
		try
		{
			var rights = await RightsAsync(cancel).ConfigureAwait(false);
			var entries = await EntriesAsync(place, cancel).ConfigureAwait(false);
			var folders = SubfoldersOf(place, rights).Concat(entries.Where(entry => entry.IsDirectory).Select(entry => entry.Name.TrimEnd('/'))).Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.OrdinalIgnoreCase);
			var files = entries.Where(entry => !entry.IsDirectory).OrderBy(entry => entry.Name, StringComparer.OrdinalIgnoreCase);
			return [.. folders.Select(name => new ServerEntry(name, true, 0)), .. files.Select(entry => new ServerEntry(entry.Name, false, entry.Size))];
		}
		finally
		{
			_turn.Release();
		}
	}

	/// <summary>The folders the account may look into.</summary>
	/// <param name="cancel">Ends the wait.</param>
	public async Task<IReadOnlyList<string>> FoldersAsync(CancellationToken cancel = default)
	{
		await _turn.WaitAsync(cancel).ConfigureAwait(false);
		try
		{
			return [.. (await RightsAsync(cancel).ConfigureAwait(false)).Select(right => right.Folder.Replace('\\', '/')).Distinct(StringComparer.OrdinalIgnoreCase)];
		}
		finally
		{
			_turn.Release();
		}
	}

	/// <summary>Takes over what an earlier connection to the same server read, so that changes made in between are noticed.</summary>
	/// <param name="earlier">The files of that connection.</param>
	public void Continue(ServerStorage earlier)
	{
		foreach (var (file, opened) in earlier._opened)
			_opened.TryAdd(file, opened);
	}

	/// <summary>Counts a file as changed by someone else unless it was read here, for one that was opened in an earlier run.</summary>
	/// <param name="path">The file.</param>
	public void Distrust(string path) => _opened.TryAdd(Clean(path), Unknown);

	/// <summary>Forgets when a file was first read: the next read counts as the first, and a write before it replaces any change.</summary>
	/// <param name="path">The file.</param>
	public void Forget(string path) => _opened.TryRemove(Clean(path), out _);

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
