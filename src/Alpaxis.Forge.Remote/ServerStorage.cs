using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Alpaxis.Forge.Protocol.Session;
using Alpaxis.Forge.Storage;
using Alpaxis.Forge.Text;

namespace Alpaxis.Forge.Remote;

/// <summary>The files of a connected game server, as the account's folder rights show them; paths are written <c>levels/start.nw</c>.</summary>
public sealed class ServerStorage : IFarFiles, IDisposable
{
	private const int ReadsAtOnce = 4;
	private static readonly FileBrowserEntry Unknown = new("", "", -1, -1);
	private readonly IRcSession _session;
	private readonly IRcFileBrowser _files;
	private readonly SemaphoreSlim _turn = new(1, 1);
	private readonly ConcurrentDictionary<string, FileBrowserEntry> _opened = new(StringComparer.OrdinalIgnoreCase);
	private readonly ConcurrentDictionary<string, FileBrowserEntry> _read = new(StringComparer.OrdinalIgnoreCase);
	private readonly SemaphoreSlim _textTurn = new(1, 1);
	private readonly ConcurrentDictionary<string, string?> _texts = new(StringComparer.Ordinal);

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
		if (ServerTexts.Is(file))
			return ByteText.Encode(await ReadTextAsync(file, cancel).ConfigureAwait(false));
		await _turn.WaitAsync(cancel).ConfigureAwait(false);
		try
		{
			if (await FindAsync(file, cancel).ConfigureAwait(false) is not { } entry)
				return null;
			var content = entry.Size == 0 ? [] : await _files.DownloadAsync(FolderOf(file) + entry.Name, cancel).ConfigureAwait(false);
			cancel.ThrowIfCancellationRequested();
			if (content is null)
				throw new IOException($"The server did not send {file}{Reason()}.");
			_read[file] = entry;
			_opened.TryAdd(file, entry);
			return content;
		}
		finally
		{
			_turn.Release();
		}
	}

	/// <inheritdoc/>
	public bool IsFar(string path) => true;

	/// <inheritdoc/>
	public async Task<IReadOnlyList<FoundFile>> ReadManyAsync(string folder, IReadOnlyCollection<string> names, IProgress<int>? read = null, CancellationToken cancel = default)
	{
		var home = CleanFolder(folder);
		var top = home[..(home.IndexOf('/', StringComparison.Ordinal) + 1)];
		var left = names.ToHashSet(StringComparer.OrdinalIgnoreCase);
		var found = new List<(string Folder, FileBrowserEntry Entry)>();
		await _turn.WaitAsync(cancel).ConfigureAwait(false);
		try
		{
			var folders = (await RightsAsync(cancel).ConfigureAwait(false)).Select(right => right.Folder.Replace('\\', '/')).Where(other => other.StartsWith(top, StringComparison.OrdinalIgnoreCase));
			foreach (var place in folders.Prepend(home).Distinct(StringComparer.OrdinalIgnoreCase).ToList())
				if (left.Count > 0)
					foreach (var entry in await EntriesAsync(place, cancel).ConfigureAwait(false))
						if (!entry.IsDirectory && left.Remove(entry.Name))
							found.Add((place, entry));
		}
		finally
		{
			_turn.Release();
		}
		var done = 0;
		using var gate = new SemaphoreSlim(ReadsAtOnce);
		using var stop = CancellationTokenSource.CreateLinkedTokenSource(cancel);
		return await Task.WhenAll(found.Select(async item =>
		{
			var file = item.Folder + item.Entry.Name;
			await gate.WaitAsync(stop.Token).ConfigureAwait(false);
			try
			{
				var content = item.Entry.Size == 0 ? [] : await _files.DownloadAsync(file, stop.Token).ConfigureAwait(false);
				stop.Token.ThrowIfCancellationRequested();
				if (content is null)
				{
					var reason = Reason();
					await stop.CancelAsync().ConfigureAwait(false);
					throw new IOException($"The server did not send {file}{reason}.");
				}
				_read[file] = item.Entry;
				_opened.TryAdd(file, item.Entry);
				read?.Report(Interlocked.Increment(ref done));
				return new FoundFile(file, content);
			}
			finally
			{
				gate.Release();
			}
		})).ConfigureAwait(false);
	}

	/// <summary>Compares later changes of a file with what was read last, also when it had been opened before.</summary>
	/// <param name="path">The file.</param>
	public void Renew(string path)
	{
		if (_read.TryGetValue(Clean(path), out var entry))
			_opened[Clean(path)] = entry;
	}

	/// <summary>Reads a file only to show it, which does not count as opening it; null when it does not exist, is empty or is larger than allowed.</summary>
	/// <param name="path">The file.</param>
	/// <param name="limit">The most bytes it may have.</param>
	/// <param name="cancel">Ends the wait.</param>
	public async Task<byte[]?> PeekAsync(string path, long limit, CancellationToken cancel = default)
	{
		var file = Clean(path);
		await _turn.WaitAsync(cancel).ConfigureAwait(false);
		try
		{
			var folder = FolderOf(file);
			var entries = _listed.Folder == folder && Environment.TickCount64 - _listed.At < ListedTime ? _listed.Entries : await EntriesAsync(folder, cancel).ConfigureAwait(false);
			return Named(entries, file) is { } entry && entry.Size > 0 && entry.Size <= limit ? await _files.DownloadAsync(FolderOf(file) + entry.Name, cancel).ConfigureAwait(false) : null;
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

	/// <summary>Raised while a file goes up or down, with the bytes that are through.</summary>
	public event EventHandler<FileTransferProgressEventArgs>? Transferred
	{
		add => _files.TransferProgressChanged += value;
		remove => _files.TransferProgressChanged -= value;
	}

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

	/// <summary>Whether the account may write a file.</summary>
	/// <param name="path">The file.</param>
	/// <param name="cancel">Ends the wait.</param>
	public async Task<bool> MayWriteAsync(string path, CancellationToken cancel = default)
	{
		await _turn.WaitAsync(cancel).ConfigureAwait(false);
		try
		{
			return await AllowsWriteAsync(Clean(path), cancel).ConfigureAwait(false);
		}
		finally
		{
			_turn.Release();
		}
	}

	private async Task<bool> AllowsWriteAsync(string file, CancellationToken cancel)
	{
		var folder = FolderOf(file);
		return (await RightsAsync(cancel).ConfigureAwait(false)).Any(right => right.AllowsWrite && right.Covers(folder, file[folder.Length..]));
	}

	private async Task RequireWriteAsync(string file, CancellationToken cancel)
	{
		if (!await AllowsWriteAsync(file, cancel).ConfigureAwait(false))
			throw new IOException($"Your account may not write {file} on this server.");
	}

	private async Task StoreAsync(string path, byte[] content, bool overwrite, bool remember, CancellationToken cancel)
	{
		var file = Clean(path);
		var folder = FolderOf(file);
		if (ServerTexts.Is(file))
		{
			await WriteTextAsync(file, ByteText.Decode(content), overwrite, cancel).ConfigureAwait(false);
			return;
		}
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
		foreach (var (file, opened) in earlier._texts)
			_texts.TryAdd(file, opened);
	}

	/// <summary>Counts a file as changed by someone else unless it was read here, for one that was opened in an earlier run.</summary>
	/// <param name="path">The file.</param>
	/// <param name="held">What one of the <see cref="ServerTexts"/> held when it was opened, when that is known.</param>
	public void Distrust(string path, string? held = null)
	{
		if (ServerTexts.Is(Clean(path)))
			_texts.TryAdd(Clean(path), held);
		else
			_opened.TryAdd(Clean(path), Unknown);
	}

	/// <summary>Forgets when a file was first read: the next read counts as the first, and a write before it replaces any change.</summary>
	/// <param name="path">The file.</param>
	public void Forget(string path)
	{
		_opened.TryRemove(Clean(path), out _);
		_texts.TryRemove(Clean(path), out _);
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
		if (ServerTexts.Is(Clean(path)))
			return true;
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
	public void Dispose()
	{
		_turn.Dispose();
		_textTurn.Dispose();
	}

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

	private async Task<FileBrowserEntry?> FindAsync(string file, CancellationToken cancel) => Named(await EntriesAsync(FolderOf(file), cancel).ConfigureAwait(false), file);

	private static FileBrowserEntry? Named(IReadOnlyList<FileBrowserEntry> entries, string file) =>
		entries.FirstOrDefault(entry => !entry.IsDirectory && string.Equals(entry.Name, file[FolderOf(file).Length..], StringComparison.OrdinalIgnoreCase));

	private volatile bool _foldersOld;

	/// <summary>Makes the next use of the files ask the server again which folders the account may see.</summary>
	public void ForgetFolders() => _foldersOld = true;

	private async Task<IReadOnlyList<FileBrowserFolder>> RightsAsync(CancellationToken cancel)
	{
		if (_files.Folders.Count > 0 && !_foldersOld)
			return _files.Folders;
		_foldersOld = false;
		try
		{
			return (await AskAsync<ValueEventArgs<IReadOnlyList<FileBrowserFolder>>>(handler => _files.FoldersReceived += handler, handler => _files.FoldersReceived -= handler, _ => true, _files.StartAsync, "the folder list", cancel).ConfigureAwait(false)).Value;
		}
		catch
		{
			_foldersOld = true;
			throw;
		}
	}

	/// <summary>How long a list of a folder is used again to show files, in milliseconds.</summary>
	private const int ListedTime = 60_000;

	private (string Folder, long At, IReadOnlyList<FileBrowserEntry> Entries) _listed = ("", 0, []);

	private async Task<IReadOnlyList<FileBrowserEntry>> EntriesAsync(string folder, CancellationToken cancel)
	{
		if ((await RightsAsync(cancel).ConfigureAwait(false)).FirstOrDefault(right => string.Equals(right.Folder.Replace('\\', '/'), folder, StringComparison.OrdinalIgnoreCase)) is not { } right || folder.Length == 0)
			return [];
		var entries = (await AskAsync<FileBrowserFilesEventArgs>(handler => _files.FilesReceived += handler, handler => _files.FilesReceived -= handler, answer => string.Equals(CleanFolder(answer.Folder), folder, StringComparison.OrdinalIgnoreCase), () => _files.ChangeFolderAsync(right.Folder), "the files of " + folder, cancel).ConfigureAwait(false)).Files;
		_listed = (folder, Environment.TickCount64, entries);
		return entries;
	}

	private async Task UploadAsync(string folder, string name, byte[] content, CancellationToken cancel)
	{
		TextEventArgs answer;
		try
		{
			answer = await AskAsync<TextEventArgs>(handler => _session.FileBrowserMessageReceived += handler, handler => _session.FileBrowserMessageReceived -= handler, message => UploadAnswer.Read(folder, name, message.Text) is not null, async () => await _files.UploadAsync(folder + name, content, cancel).ConfigureAwait(false) || (cancel.IsCancellationRequested ? throw new OperationCanceledException(cancel) : false), "the upload of " + folder + name, CancellationToken.None).ConfigureAwait(false);
		}
		catch (TimeoutException)
		{
			return;
		}
		if (UploadAnswer.Read(folder, name, answer.Text) is { Accepted: false } refused)
			throw new IOException(refused.Message);
	}

	private async Task<string> ReadTextAsync(string file, CancellationToken cancel)
	{
		await _textTurn.WaitAsync(cancel).ConfigureAwait(false);
		try
		{
			var text = await FetchTextAsync(file, cancel).ConfigureAwait(false);
			_texts.TryAdd(file, text);
			return text;
		}
		finally
		{
			_textTurn.Release();
		}
	}

	/// <summary>Sends a text and reads it back. Of flags only those the user changed are sent, because scripts change the others all the time.</summary>
	private async Task WriteTextAsync(string file, string text, bool overwrite, CancellationToken cancel)
	{
		if (ServerTexts.IsFixed(file))
			throw new IOException($"{file} can only be read.");
		await _textTurn.WaitAsync(cancel).ConfigureAwait(false);
		try
		{
			var before = await FetchTextAsync(file, cancel).ConfigureAwait(false);
			var known = _texts.TryGetValue(file, out var opened);
			var flags = ServerTexts.HoldsFlags(file);
			var sent = flags && opened is not null ? ServerTexts.Merge(opened, text, before, overwrite) : overwrite || !known || (opened is not null && ServerTexts.Same(before, opened)) ? text : null;
			if (sent is null)
				throw new ServerFileChangedException(file, false, opened is not null);
			if (!ServerTexts.Same(sent, before))
			{
				if (!await SendTextAsync(file, sent).ConfigureAwait(false))
					throw new IOException($"{file} could not be sent{Reason()}.");
				var after = await FetchTextAsync(file, cancel).ConfigureAwait(false);
				if (flags && opened is not null ? !ServerTexts.Same(ServerTexts.Merge(opened, text, after, true)!, after) : ServerTexts.Same(after, before))
					throw new IOException($"The server did not keep the change to {file}. Look at the output for its reason.");
				before = after;
			}
			_texts[file] = flags ? text : before;
		}
		finally
		{
			_textTurn.Release();
		}
	}

	private Task<bool> SendTextAsync(string file, string text) => file switch
	{
		ServerTexts.Options => _session.UploadServerOptionsAsync(text),
		ServerTexts.Flags => _session.UploadServerFlagsAsync(text),
		ServerTexts.Folders => _session.UploadFolderConfigAsync(text),
		_ => _session.SetNpcFlagsAsync(ServerTexts.NpcOf(file)!.Value, text),
	};

	private async Task<string> FetchTextAsync(string file, CancellationToken cancel)
	{
		try
		{
			var text = file switch
			{
				ServerTexts.Options => (await AskAsync<TextEventArgs>(handler => _session.ServerOptionsReceived += handler, handler => _session.ServerOptionsReceived -= handler, _ => true, _session.RequestServerOptionsAsync, file, cancel).ConfigureAwait(false)).Text,
				ServerTexts.Flags => (await AskAsync<TextEventArgs>(handler => _session.ServerFlagsReceived += handler, handler => _session.ServerFlagsReceived -= handler, _ => true, _session.RequestServerFlagsAsync, file, cancel).ConfigureAwait(false)).Text,
				ServerTexts.Folders => (await AskAsync<TextEventArgs>(handler => _session.FolderConfigReceived += handler, handler => _session.FolderConfigReceived -= handler, _ => true, _session.RequestFolderConfigAsync, file, cancel).ConfigureAwait(false)).Text,
				ServerTexts.Levels => (await AskAsync<TextEventArgs>(handler => _session.LevelListReceived += handler, handler => _session.LevelListReceived -= handler, _ => true, _session.RequestLevelListAsync, file, cancel).ConfigureAwait(false)).Text,
				_ when ServerTexts.NpcOf(file) is { } npc => (await AskAsync<NpcTextEventArgs>(handler => _session.NpcFlagsReceived += handler, handler => _session.NpcFlagsReceived -= handler, answer => answer.NpcId == npc, () => _session.RequestNpcFlagsAsync(npc), file, cancel).ConfigureAwait(false)).Text,
				_ when ServerTexts.AttributesNpcOf(file) is { } npc => (await AskAsync<NpcTextEventArgs>(handler => _session.NpcAttributesReceived += handler, handler => _session.NpcAttributesReceived -= handler, answer => answer.NpcId == npc, () => _session.RequestNpcAttributesAsync(npc), file, cancel).ConfigureAwait(false)).Text,
				_ => (await AskAsync<LocalNpcsEventArgs>(handler => _session.LocalNpcsReceived += handler, handler => _session.LocalNpcsReceived -= handler, _ => true, () => _session.RequestLocalNpcsAsync(ServerTexts.LevelOf(file)!), file, cancel).ConfigureAwait(false)).Text,
			};
			return text.Replace("\r\n", "\n", StringComparison.Ordinal);
		}
		catch (TimeoutException)
		{
			throw new IOException($"The server did not send {file}. The output may say why; your account needs the right for it.");
		}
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
		catch (TimeoutException)
		{
			throw new TimeoutException($"The server did not answer the request for {what}.");
		}
		finally
		{
			unsubscribe(OnAnswer);
			_session.Disconnected -= OnDisconnected;
		}
	}
}
