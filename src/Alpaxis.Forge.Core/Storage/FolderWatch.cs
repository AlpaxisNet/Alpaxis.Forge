using System;
using System.Collections.Generic;
using System.IO;

namespace Alpaxis.Forge.Storage;

/// <summary>Collects which files and folders appear and go below a folder, until somebody asks.</summary>
public sealed class FolderWatch : IDisposable
{
	private readonly object _lock = new();
	private readonly FileSystemWatcher? _watcher;
	private Dictionary<string, bool> _changes = new(StringComparer.Ordinal);
	private bool _missed;

	/// <summary>Begins to watch; a folder that cannot be watched never reports anything.</summary>
	/// <param name="folder">The folder.</param>
	public FolderWatch(string folder)
	{
		Folder = folder;
		if (folder == "" || OperatingSystem.IsBrowser() || OperatingSystem.IsIOS() || !Directory.Exists(folder))
			return;
		FileSystemWatcher? watcher = null;
		try
		{
			watcher = new FileSystemWatcher(folder) { IncludeSubdirectories = true, NotifyFilter = NotifyFilters.FileName | NotifyFilters.DirectoryName, InternalBufferSize = 65536 };
			watcher.Created += (_, change) => Note(change.FullPath, true);
			watcher.Deleted += (_, change) => Note(change.FullPath, false);
			watcher.Renamed += (_, change) =>
			{
				Note(change.OldFullPath, false);
				Note(change.FullPath, true);
			};
			watcher.Error += (_, _) =>
			{
				lock (_lock)
					_missed = true;
			};
			watcher.EnableRaisingEvents = true;
			_watcher = watcher;
		}
		catch (Exception failure) when (failure is IOException or ArgumentException or PlatformNotSupportedException)
		{
			watcher?.Dispose();
		}
	}

	/// <summary>The folder.</summary>
	public string Folder { get; }

	/// <summary>Hands over what happened since the last call: each path with whether it is there now.</summary>
	/// <param name="missed">Whether there was too much at once, so that the folder has to be read again.</param>
	/// <returns>The paths; empty when nothing happened.</returns>
	public IReadOnlyDictionary<string, bool> Take(out bool missed)
	{
		lock (_lock)
		{
			missed = _missed;
			_missed = false;
			if (_changes.Count == 0)
				return _changes;
			var taken = _changes;
			_changes = new Dictionary<string, bool>(StringComparer.Ordinal);
			return taken;
		}
	}

	/// <inheritdoc/>
	public void Dispose() => _watcher?.Dispose();

	private void Note(string path, bool there)
	{
		if (Path.GetDirectoryName(Path.GetRelativePath(Folder, path)) is { Length: > 0 } inside && Array.Exists(inside.Split(Path.DirectorySeparatorChar), part => part.StartsWith('.')))
			return;
		lock (_lock)
			_changes[path] = there;
	}
}
