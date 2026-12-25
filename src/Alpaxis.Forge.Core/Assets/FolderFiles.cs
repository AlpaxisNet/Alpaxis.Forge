using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Alpaxis.Forge.Storage;

namespace Alpaxis.Forge.Assets;

/// <summary>The files below a folder, read in the background and kept up to date by <see cref="Poll"/>.</summary>
internal sealed class FolderFiles : IDisposable
{
	private const int Limit = 50000;
	private static readonly char[] Separators = [Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar];
	private FolderWatch _watch;
	private Dictionary<string, string> _names = [];
	private Task<List<string>>? _reading;

	public FolderFiles(string folder)
	{
		(Folder, _watch) = (folder, new FolderWatch(folder));
		_reading = Task.Run(() => Scan(folder));
	}

	/// <summary>The folder.</summary>
	public string Folder { get; }

	/// <summary>The files known so far.</summary>
	public List<string> Files { get; private set; } = [];

	/// <summary>Finds a file by its lower-case name.</summary>
	public bool TryFind(string name, out string found) => _names.TryGetValue(name, out found!);

	/// <summary>Takes over what was read or changed since the last call; true when there was something.</summary>
	/// <param name="changed">Gets the paths of all that came or went.</param>
	/// <param name="whole">Whether the folder was read as a whole, so that any file may be another one.</param>
	public bool Poll(ICollection<string> changed, out bool whole)
	{
		whole = _reading is { IsCompleted: true };
		if (_reading is { } reading)
		{
			if (!whole)
				return false;
			_reading = null;
			if (reading.IsCompletedSuccessfully)
				Use(reading.Result);
			return true;
		}
		var changes = _watch.Take(out var missed);
		if (missed)
		{
			_watch.Dispose();
			_watch = new FolderWatch(Folder);
			_reading = Task.Run(() => Scan(Folder));
		}
		if (missed || changes.Count == 0)
			return false;
		var touched = Files.ToHashSet(StringComparer.Ordinal);
		Use(Merge(Files, changes, Arrived(changes)));
		touched.SymmetricExceptWith(Files);
		touched.UnionWith(changes.Keys);
		foreach (var path in touched)
			changed.Add(path);
		return true;
	}

	/// <inheritdoc/>
	public void Dispose() => _watch.Dispose();

	private void Use(List<string> files) => (Files, _names) = (files, ByName(files));

	/// <summary>The files by their lower-case names; of several with the same name the first counts.</summary>
	public static Dictionary<string, string> ByName(List<string> files)
	{
		var names = new Dictionary<string, string>();
		foreach (var file in files)
			names.TryAdd(Path.GetFileName(file).ToLowerInvariant(), file);
		return names;
	}

	/// <summary>The files that came with some changes, those in new folders too.</summary>
	public static List<string> Arrived(IReadOnlyDictionary<string, bool> changes)
	{
		var came = new List<string>();
		foreach (var (path, there) in changes)
			if (there && Directory.Exists(path))
				came.AddRange(Scan(path));
			else if (there && File.Exists(path))
				came.Add(path);
		return came;
	}

	/// <summary>A list of files after some changes.</summary>
	/// <param name="files">The files before.</param>
	/// <param name="changes">Each path with whether it is there now.</param>
	/// <param name="came">What <see cref="Arrived"/> found.</param>
	public static List<string> Merge(List<string> files, IReadOnlyDictionary<string, bool> changes, List<string> came)
	{
		var known = files.ToHashSet(StringComparer.Ordinal);
		var folders = new HashSet<string>(StringComparer.Ordinal);
		foreach (var file in files)
			for (var end = file.LastIndexOfAny(Separators); end > 0 && folders.Add(file[..end]);)
				end = file.LastIndexOfAny(Separators, end - 1);
		var gone = changes.Where(change => !change.Value && !known.Remove(change.Key) && folders.Contains(change.Key)).Select(change => change.Key + Path.DirectorySeparatorChar).ToList();
		var kept = files.Where(file => known.Contains(file) && !gone.Exists(folder => file.StartsWith(folder, StringComparison.Ordinal))).ToList();
		kept.AddRange(came.Where(file => !known.Contains(file)).Distinct(StringComparer.Ordinal).Take(Math.Max(0, Limit - kept.Count)));
		return kept;
	}

	/// <summary>Lists the files below a folder, without those in folders whose name starts with a dot.</summary>
	public static List<string> Scan(string root)
	{
		var files = new List<string>();
		if (!Directory.Exists(root))
			return files;
		var pending = new Stack<string>();
		pending.Push(root);
		while (pending.Count > 0 && files.Count < Limit)
		{
			string[] entries;
			try
			{
				entries = Directory.GetFileSystemEntries(pending.Pop());
			}
			catch (Exception failure) when (failure is IOException or UnauthorizedAccessException)
			{
				continue;
			}
			foreach (var entry in entries.Order(StringComparer.Ordinal))
			{
				if (Directory.Exists(entry))
				{
					if (!Path.GetFileName(entry).StartsWith('.'))
						pending.Push(entry);
					continue;
				}
				if (files.Count >= Limit)
					break;
				files.Add(entry);
			}
		}
		return files;
	}
}
