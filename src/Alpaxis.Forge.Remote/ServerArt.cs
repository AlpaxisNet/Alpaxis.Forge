using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

namespace Alpaxis.Forge.Remote;

/// <summary>Finds pictures, sounds and animations by file name on a server and downloads those the editor asks for. Used from one context.</summary>
/// <param name="files">The server's files.</param>
/// <param name="found">Told of each file that arrived: its name and content.</param>
public sealed class ServerArt(ServerStorage files, Action<string, byte[]> found) : IDisposable
{
	private readonly HashSet<string> _asked = new(StringComparer.OrdinalIgnoreCase);
	private readonly Queue<string> _wanted = new();
	private readonly CancellationTokenSource _closing = new();
	private Dictionary<string, string>? _index;
	private bool _running;

	/// <summary>Asks for a file that is not on this computer; each name is looked for once.</summary>
	/// <param name="name">The file name.</param>
	public void Want(string name)
	{
		if (_closing.IsCancellationRequested || name.LastIndexOf('.') <= 0 || !_asked.Add(name))
			return;
		_wanted.Enqueue(name);
		if (!_running)
			_ = RunAsync();
	}

	/// <summary>Stops looking.</summary>
	public void Dispose() => _closing.Cancel();

	private async Task RunAsync()
	{
		_running = true;
		try
		{
			_index ??= await IndexAsync().ConfigureAwait(true);
			while (_wanted.TryDequeue(out var name))
			{
				if (!_index.TryGetValue(name, out var path))
					continue;
				try
				{
					if (await files.ReadAsync(path, _closing.Token).ConfigureAwait(true) is { Length: > 0 } content && !_closing.IsCancellationRequested)
						found(name, content);
				}
				catch (IOException)
				{
					continue;
				}
			}
		}
		catch (Exception failure) when (failure is IOException or OperationCanceledException or ObjectDisposedException)
		{
			_wanted.Clear();
		}
		finally
		{
			_running = false;
		}
	}

	private async Task<Dictionary<string, string>> IndexAsync()
	{
		var index = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
		foreach (var folder in await files.FoldersAsync(_closing.Token).ConfigureAwait(true))
			foreach (var entry in await files.BrowseAsync(folder, _closing.Token).ConfigureAwait(true))
				if (!entry.IsFolder)
					index.TryAdd(entry.Name, folder + entry.Name);
		return index;
	}
}
