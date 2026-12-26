using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using Alpaxis.Forge.Formats;
using Alpaxis.Forge.Gani;
using Alpaxis.Forge.Imaging;
using Alpaxis.Forge.Levels;
using Alpaxis.Forge.Text;
using Alpaxis.Forge.Theme;

namespace Alpaxis.Forge.Assets;

/// <summary>Finds and decodes the program's data files, and the files of the folder the user works in; keeps what it decoded.</summary>
/// <param name="data">The program's own data files.</param>
public sealed class AssetCatalog(IAssetSource data)
{
	private const string OwnIcons = "icons/";
	private static readonly string[] DefaultPictures = ["bodies", "hats", "heads", "horses", "images", "shields", "swords"];
	private static readonly TimeSpan MissingMemory = TimeSpan.FromSeconds(5);

	private readonly Lazy<Dictionary<string, string>> _defaults = new(() => new[] { "ani", "sounds" }.Concat(DefaultPictures).SelectMany(folder => data.ListFiles("defaults/" + folder)).ToDictionary(file => GoPath.Base(file), file => file, StringComparer.OrdinalIgnoreCase));
	private readonly object _lock = new();
	private readonly Dictionary<string, PixelImage> _images = [];
	private readonly Dictionary<string, (string Error, DateTime At)> _missing = [];

	private readonly Dictionary<string, TilesetRules> _tilesets = new(StringComparer.OrdinalIgnoreCase);

	private readonly Dictionary<string, (TilesetRules Rules, string Image)> _open = new(StringComparer.OrdinalIgnoreCase);
	private readonly Dictionary<string, GifAnimation?> _gifs = [];
	private readonly Dictionary<(string Name, int Size, Rgba Color, bool Tinted), PixelImage?> _icons = [];
	private readonly Dictionary<string, byte[]> _customImages = [];
	private readonly Dictionary<string, DateTime> _watched = [];
	private string _workspace = "";
	private Dictionary<string, string>? _workspaceIndex;
	private List<string> _workspaceFiles = [];
	private readonly Dictionary<string, FolderFiles> _folders = new(StringComparer.Ordinal);
	private List<FolderFiles> _before = [];
	private List<FolderFiles> _after = [];
	private bool _cacheRead;
	private bool _refreshing;

	/// <summary>Grows whenever <see cref="WorkspaceFiles"/> may have changed.</summary>
	public int ListVersion { get; private set; }

	/// <summary>Whether there is a folder in which files are found by name.</summary>
	public bool HasFolders
	{
		get
		{
			lock (_lock)
				return _workspace != "" || _before.Count + _after.Count > 0;
		}
	}

	/// <summary>The folder whose files are searched by name when the program's data has none; empty for none.</summary>
	public string Workspace
	{
		get
		{
			lock (_lock)
				return _workspace;
		}
	}

	/// <summary>Where the list of the workspace files is kept between runs; null keeps none.</summary>
	public FileNameCache? Cache { get; set; }

	/// <summary>The tileset of levels that name none; empty for none.</summary>
	public string DefaultTileset { get; set; } = Shipped(data, "tileset");

	/// <summary>The tileset of terrain maps that name none; empty for the one of levels.</summary>
	public string TerrainTileset { get; set; } = Shipped(data, "terrainTileset");

	/// <summary>Puts the tilesets of levels that name none back to those the program comes with.</summary>
	public void ResetTilesets() => (DefaultTileset, TerrainTileset) = (Shipped(data, "tileset"), Shipped(data, "terrainTileset"));

	/// <summary>Told the file name of everything that was looked for and is nowhere on this computer; called from any thread.</summary>
	public Action<string>? Wanted { get; set; }

	/// <summary>The time source, replaceable for tests.</summary>
	public Func<DateTime> Clock { get; set; } = () => DateTime.UtcNow;

	/// <summary>Reads a file of the program's data, else the workspace file of that name, else the default file of that name, or null.</summary>
	public byte[]? Read(string name) => data.Read(Normalize(name)) ?? ReadWorkspace(name) ?? ReadDefault(name);

	/// <summary>Reads one of the default animations, pictures and sounds the program comes with by its file name, or null.</summary>
	private byte[]? ReadDefault(string name) => _defaults.Value.TryGetValue(GoPath.Base(Normalize(name)), out var file) ? data.Read(file) : null;

	/// <summary>Reads an animation by the name scripts use for it, from the program's data or the workspace, or null.</summary>
	public byte[]? ReadAnimation(string name) => FileTypes.AnimationFiles(name).Select(file => data.Read("ganis/" + file) ?? ReadWorkspace(file)).Concat(FileTypes.AnimationFiles(name).Select(ReadDefault)).FirstOrDefault(found => found is not null);

	/// <summary>Reads an animation of the workspace by the name scripts use for it, or null.</summary>
	public byte[]? ReadWorkspaceAnimation(string name) => FileTypes.AnimationFiles(name).Select(ReadWorkspace).FirstOrDefault(found => found is not null);

	/// <summary>Reads an animation together with the sprites it shares with other ones.</summary>
	/// <param name="content">The bytes of the file.</param>
	/// <returns>The animation.</returns>
	public Animation ParseAnimation(byte[] content)
	{
		var animation = Animation.Parse(content);
		animation.Share(ReadShared);
		return animation;
	}

	/// <summary>Reads an animation file another one shares sprites with, by its file name, or null.</summary>
	/// <param name="name">The file name.</param>
	/// <returns>The bytes of the file.</returns>
	public byte[]? ReadShared(string name) => ReadWorkspace(name) ?? Read("ganis/" + name);

	/// <summary>Lists the files of a data folder and of the workspace folders with that path.</summary>
	public IReadOnlyList<string> ListFiles(string folder)
	{
		folder = Normalize(folder).TrimEnd('/');
		var suffix = "/" + folder;
		var found = data.ListFiles(folder).ToList();
		foreach (var part in folder switch { "ganis" => ["ani"], "sounds" => [folder], "images" => DefaultPictures, _ => Array.Empty<string>() })
			found.AddRange(data.ListFiles("defaults/" + part).Where(file => GoPath.Ext(file) != ".txt").Select(file => folder + "/" + GoPath.Base(file)));
		foreach (var file in WorkspaceFiles())
		{
			var parent = Path.GetDirectoryName(file)?.Replace('\\', '/') ?? "";
			if (folder != "" && parent.EndsWith(suffix, StringComparison.OrdinalIgnoreCase))
				found.Add(folder + "/" + Path.GetFileName(file));
		}
		return [.. found.Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.Ordinal)];
	}

	/// <summary>Lists the image files of a data folder.</summary>
	public List<string> ListImages(string folder) => [.. ListFiles(folder).Where(file => Path.GetExtension(file).ToLowerInvariant() is ".png" or ".gif" or ".jpg" or ".jpeg" or ".bmp").Order(StringComparer.Ordinal)];

	/// <summary>The font file bytes of a bundled font.</summary>
	public byte[]? FontData(string name) => Read("fonts/" + name);

	/// <summary>The names of the bundled font files, sorted.</summary>
	public List<string> FontNames() => [.. ListFiles("fonts").Select(Path.GetFileName).OfType<string>().Order(StringComparer.Ordinal)];

	/// <summary>The bundled change log text.</summary>
	public byte[]? Changelog() => Read("changelog.json");

	/// <summary>Chooses the folder whose files resolve by name; an empty name clears it.</summary>
	public void SetWorkspace(string folder)
	{
		lock (_lock)
		{
			_workspace = folder;
			_workspaceIndex = null;
			_workspaceFiles = [];
			ListVersion++;
			_watched.Clear();
			_images.Clear();
			_gifs.Clear();
		}
		ForgetImages("");
	}

	/// <summary>Makes data resolve under a file name; null removes it.</summary>
	public void SetCustomImage(string name, byte[]? content)
	{
		lock (_lock)
		{
			if (content is null)
				_customImages.Remove(name.ToLowerInvariant());
			else
				_customImages[name.ToLowerInvariant()] = content;
			foreach (var key in _gifs.Keys.Where(key => string.Equals(Path.GetFileName(key), name, StringComparison.OrdinalIgnoreCase)).ToList())
				_gifs.Remove(key);
		}
		ForgetImages(name);
	}

	/// <summary>Takes files that were given to the catalog away and gives it others, in one step.</summary>
	/// <param name="leaving">The names of the files that go.</param>
	/// <param name="coming">The files that come, by name.</param>
	public void SwapCustomImages(IEnumerable<string> leaving, IReadOnlyDictionary<string, byte[]> coming)
	{
		lock (_lock)
		{
			var changed = new HashSet<string>(coming.Keys, StringComparer.OrdinalIgnoreCase);
			foreach (var name in leaving)
			{
				changed.Add(name);
				_customImages.Remove(name.ToLowerInvariant());
			}
			foreach (var (name, content) in coming)
				_customImages[name.ToLowerInvariant()] = content;
			Forget(changed);
		}
	}

	/// <summary>The path of the file of the workspace or of another folder in use that has the file name of the given path, if there is one.</summary>
	public bool TryFindWorkspaceFile(string name, out string found)
	{
		var wanted = Path.GetFileName(Normalize(name)).ToLowerInvariant();
		lock (_lock)
		{
			foreach (var folder in _before)
				if (folder.TryFind(wanted, out found))
					return true;
			if (_workspace != "")
			{
				EnsureWorkspaceIndex();
				if (_workspaceIndex!.TryGetValue(wanted, out found!))
					return true;
			}
			foreach (var folder in _after)
				if (folder.TryFind(wanted, out found))
					return true;
			found = "";
			return false;
		}
	}

	/// <summary>Reads a file of the workspace by name; null when it is not there.</summary>
	public byte[]? ReadWorkspace(string name)
	{
		var normal = Normalize(name);
		lock (_lock)
		{
			if (_customImages.TryGetValue(Path.GetFileName(normal).ToLowerInvariant(), out var custom))
				return custom;
		}
		if (!TryFindWorkspaceFile(normal, out var found))
		{
			Wanted?.Invoke(Path.GetFileName(normal));
			return null;
		}
		var stamp = File.GetLastWriteTimeUtc(found);
		var content = TryReadFile(found);
		lock (_lock)
			_watched[found] = content is null ? default : stamp;
		return content;
	}

	/// <summary>Reads a file; null when another program holds it or it is gone.</summary>
	public static byte[]? TryReadFile(string path)
	{
		try
		{
			return File.ReadAllBytes(path);
		}
		catch (Exception error) when (error is IOException or UnauthorizedAccessException)
		{
			return null;
		}
	}

	/// <summary>Forgets the workspace files read so far whose modified time changed, and returns their file names.</summary>
	public List<string> PollChanges()
	{
		List<KeyValuePair<string, DateTime>> watched;
		lock (_lock)
			watched = [.. _watched];
		var changed = new List<string>();
		foreach (var (path, stamp) in watched)
		{
			var now = File.Exists(path) ? File.GetLastWriteTimeUtc(path) : stamp;
			if (now == stamp)
				continue;
			var name = Path.GetFileName(path);
			lock (_lock)
			{
				_watched[path] = now;
				foreach (var key in _gifs.Keys.Where(key => string.Equals(Path.GetFileName(key), name, StringComparison.OrdinalIgnoreCase)).ToList())
					_gifs.Remove(key);
			}
			ForgetImages(name);
			changed.Add(name);
		}
		return changed;
	}

	/// <summary>Every file below the workspace folder and the other folders in use, in the order in which names are looked up.</summary>
	public List<string> WorkspaceFiles()
	{
		lock (_lock)
		{
			if (_workspace != "")
				EnsureWorkspaceIndex();
			if (_before.Count + _after.Count == 0)
				return [.. _workspaceFiles];
			var own = _workspace == "" ? "" : Path.TrimEndingDirectorySeparator(Path.GetFullPath(_workspace)) + Path.DirectorySeparatorChar;
			IEnumerable<string> Others(List<FolderFiles> folders) => folders.SelectMany(folder => folder.Files).Where(file => own == "" || !file.StartsWith(own, StringComparison.OrdinalIgnoreCase));
			return [.. Others(_before), .. _workspaceFiles, .. Others(_after)];
		}
	}

	/// <summary>Finds files by name in more folders than the workspace; those that are new are read in the background until <see cref="PollFolders"/> tells that they are there.</summary>
	/// <param name="known">Every folder that may be used again soon; the others are given up.</param>
	/// <param name="before">The folders searched before the workspace.</param>
	/// <param name="after">The folders searched after it.</param>
	/// <returns>Whether names may lead to other files now.</returns>
	public bool UseFolders(IReadOnlyCollection<string> known, IReadOnlyList<string> before, IReadOnlyList<string> after)
	{
		lock (_lock)
		{
			foreach (var (folder, files) in _folders.Where(entry => !known.Contains(entry.Key)).ToList())
			{
				files.Dispose();
				_folders.Remove(folder);
			}
			if (_before.Select(files => files.Folder).SequenceEqual(before) && _after.Select(files => files.Folder).SequenceEqual(after))
				return false;
			List<FolderFiles> Those(IReadOnlyList<string> folders) => [.. folders.Select(folder => _folders.TryGetValue(folder, out var files) ? files : _folders[folder] = new FolderFiles(folder))];
			(_before, _after) = (Those(before), Those(after));
			ForgetAll();
			ListVersion++;
			return true;
		}
	}

	/// <summary>Finds a file by name in one folder of <see cref="UseFolders"/>, whether it is in use now or not.</summary>
	/// <param name="folder">The folder.</param>
	/// <param name="name">The file name.</param>
	/// <param name="found">Its path.</param>
	/// <returns>Whether there is one.</returns>
	public bool TryFindIn(string folder, string name, out string found)
	{
		lock (_lock)
		{
			found = "";
			return _folders.TryGetValue(folder, out var files) && files.TryFind(name.ToLowerInvariant(), out found);
		}
	}

	/// <summary>Takes files that came to or went from the folders of <see cref="UseFolders"/> into their lists.</summary>
	/// <param name="changed">Gets the paths of the files.</param>
	/// <param name="whole">Whether a folder was read as a whole, so that any of its files may be another one.</param>
	/// <returns>True when there were any or a folder was read.</returns>
	public bool PollFolders(List<string> changed, out bool whole)
	{
		lock (_lock)
		{
			var any = false;
			whole = false;
			foreach (var folder in _folders.Values)
			{
				any |= folder.Poll(changed, out var all);
				whole |= all;
			}
			if (!any)
				return false;
			ListVersion++;
			if (whole)
				ForgetAll();
			else
				Forget(changed.Select(path => Path.GetFileName(path)).ToHashSet(StringComparer.OrdinalIgnoreCase));
			return true;
		}
	}

	/// <summary>Takes files that appeared or went below the workspace folder into the list; false when the list is being read just now and the caller has to try again.</summary>
	/// <param name="changes">Each path with whether it is there now; null to read the whole folder again.</param>
	/// <returns>True when the list is up to date.</returns>
	public bool UpdateWorkspace(IReadOnlyDictionary<string, bool>? changes)
	{
		var came = FolderFiles.Arrived(changes ?? new Dictionary<string, bool>());
		lock (_lock)
		{
			if (_refreshing)
				return false;
			_missing.Clear();
			if (_workspaceIndex is null)
				return true;
			Forget(_defaults.Value.Keys.ToHashSet(StringComparer.OrdinalIgnoreCase));
			if (changes is null)
			{
				_workspaceIndex = null;
				return true;
			}
			UseWorkspaceFiles(FolderFiles.Merge(_workspaceFiles, changes, came));
			return true;
		}
	}

	/// <summary>Reads and keeps what the tiles of a sheet do; null when the file is missing or cannot be read.</summary>
	/// <param name="name">The file name of an .apt.</param>
	/// <returns>The tileset.</returns>
	public TilesetRules? Tileset(string name)
	{
		if (!AptFormat.Is(name))
			return null;
		lock (_lock)
			if (_open.TryGetValue(name, out var open))
				return open.Rules;
			else if (_tilesets.TryGetValue(name, out var known))
				return known;
		var path = "images/" + name;
		lock (_lock)
			if (_missing.TryGetValue(path, out var miss) && Clock() - miss.At < MissingMemory)
				return null;
		var error = $"tileset \"{name}\" not found";
		if (Read(path) is { } content)
			try
			{
				var rules = AptFormat.Read(content);
				lock (_lock)
					_tilesets[name] = rules;
				return rules;
			}
			catch (LevelFormatException failure)
			{
				error = failure.Message;
			}
		lock (_lock)
			_missing[path] = (error, Clock());
		return null;
	}

	/// <summary>Why a tileset could not be read.</summary>
	/// <param name="name">The file name of an .apt.</param>
	/// <returns>The reason; empty when it was read.</returns>
	public string TilesetError(string name)
	{
		if (Tileset(name) is not null)
			return "";
		lock (_lock)
			return _missing.TryGetValue("images/" + name, out var miss) ? miss.Error : "";
	}

	/// <summary>Uses the tilesets that are open in an editor in place of their files.</summary>
	/// <param name="open">Their file names and what is open; files that are not named are used again.</param>
	/// <returns>Whether a level may look different now.</returns>
	public bool UseTilesets(IEnumerable<(string Name, TilesetRules Rules)> open)
	{
		lock (_lock)
		{
			var before = _open.Select(item => (item.Key, item.Value.Image)).ToHashSet();
			_open.Clear();
			foreach (var (name, rules) in open)
				_open[name] = (rules, rules.Image);
			return !before.SetEquals(_open.Select(item => (item.Key, item.Value.Image)));
		}
	}

	/// <summary>The picture of a tileset.</summary>
	/// <param name="name">The file name of a picture or of an .apt.</param>
	/// <returns>The picture; null when there is none.</returns>
	public PixelImage? TilesetPicture(string name) => name == "" ? null : !AptFormat.Is(name) ? Image(GoPath.Join("images", name)) : Tileset(name) is { } rules ? Image(GoPath.Join("images", rules.Image)) : null;

	/// <summary>Drops the decoded pictures with a file name so they load again; an empty name drops only the memory of misses.</summary>
	public void ForgetImages(string name)
	{
		lock (_lock)
		{
			_missing.Clear();
			_tilesets.Remove(name);
			foreach (var key in _images.Keys.ToList())
				if (name != "" && string.Equals(Path.GetFileName(key), name, StringComparison.OrdinalIgnoreCase))
					_images.Remove(key);
		}
	}

	/// <summary>Decodes and keeps a picture; a path without an extension resolves to the first matching file, and the program's own icons never come from the working folder. Null when there is none.</summary>
	public PixelImage? Image(string name)
	{
		name = Normalize(name);
		lock (_lock)
		{
			if (_images.TryGetValue(name, out var cached))
				return cached;
			if (_missing.TryGetValue(name, out var miss) && Clock() - miss.At < MissingMemory)
				return null;
		}
		var extension = Path.GetExtension(name).ToLowerInvariant();
		var candidates = extension == "" ? new[] { name + ".png", name + ".gif", name + ".jpg", name + ".bmp" } : extension == ".png" ? [name, Path.ChangeExtension(name, ".gif")] : [name];
		var own = name.StartsWith(OwnIcons, StringComparison.OrdinalIgnoreCase);
		foreach (var bytes in candidates.Select(candidate => data.Read(candidate) ?? (own ? null : ReadWorkspace(candidate))).Concat(own ? [] : candidates.Select(ReadDefault)))
		{
			if (bytes is null)
				continue;
			var picture = ImageCodec.Decode(bytes);
			if (picture is null)
				continue;
			picture.Retained = true;
			lock (_lock)
			{
				_images[name] = picture;
				_missing.Remove(name);
			}
			return picture;
		}
		lock (_lock)
			_missing[name] = ($"image \"{name}\" not found", Clock());
		return null;
	}

	/// <summary>Tells whether a picture exists.</summary>
	public bool ImageExists(string name) => Image(name) is not null;

	/// <summary>The bundled application icon, or a blank 32 by 32 picture.</summary>
	public PixelImage Favicon() => Image("favicon.png") ?? new PixelImage(32, 32);

	/// <summary>Decodes an animated GIF with its frames composited.</summary>
	public GifAnimation? Gif(string name)
	{
		name = Normalize(name);
		lock (_lock)
		{
			if (_gifs.TryGetValue(name, out var cached))
				return cached;
		}
		var bytes = Read(name);
		var frames = bytes is null ? [] : ImageCodec.DecodeAnimation(bytes);
		foreach (var (frame, _) in frames)
			frame.Retained = true;
		var animation = frames.Count == 0 ? null : new GifAnimation([.. frames.Select(frame => frame.Frame)], [.. frames.Select(frame => frame.DelayMilliseconds)]);
		lock (_lock)
			_gifs[name] = animation;
		return animation;
	}

	/// <summary>Tells whether a name is a GIF file.</summary>
	public static bool IsGif(string name) => name.EndsWith(".gif", StringComparison.OrdinalIgnoreCase);

	/// <summary>A bundled icon scaled to a square size; null when it does not exist.</summary>
	public PixelImage? Icon(string name, int size)
	{
		size = Math.Max(1, size);
		var key = (name, size, default(Rgba), false);
		lock (_lock)
		{
			if (_icons.TryGetValue(key, out var cached))
				return cached;
		}
		var baseName = Path.GetFileName(name.Replace('\\', '/'));
		if (baseName.EndsWith(".svg", StringComparison.Ordinal))
			baseName = baseName[..^4];
		PixelImage? scaled = null;
		if (data.Read("icons-png/" + baseName + ".png") is { } bytes && ImageCodec.Decode(bytes) is { } source)
			scaled = ScaleNearest(source, size, size);
		if (scaled is not null)
			scaled.Retained = true;
		lock (_lock)
			_icons[key] = scaled;
		return scaled;
	}

	/// <summary>A bundled icon whose colour is replaced and whose shape is kept.</summary>
	public PixelImage? IconTinted(string name, int size, Rgba color)
	{
		color = color with { A = 0 };
		var key = (name, size, color, true);
		lock (_lock)
		{
			if (_icons.TryGetValue(key, out var cached))
				return cached;
		}
		var source = Icon(name, size);
		if (source is null)
			return null;
		var tinted = new PixelImage(source.Width, source.Height, new byte[source.Width * source.Height * 4], true);
		for (var y = 0; y < source.Height; y++)
		{
			for (var x = 0; x < source.Width; x++)
			{
				var offset = (y * source.Width + x) * 4;
				var alpha = source.Pixels[offset + 3];
				tinted.Pixels[offset] = (byte)((ushort)(color.R * alpha) / 255);
				tinted.Pixels[offset + 1] = (byte)((ushort)(color.G * alpha) / 255);
				tinted.Pixels[offset + 2] = (byte)((ushort)(color.B * alpha) / 255);
				tinted.Pixels[offset + 3] = alpha;
			}
		}
		tinted.Retained = true;
		lock (_lock)
			_icons[key] = tinted;
		return tinted;
	}

	/// <summary>Scales a picture to a size taking the nearest source pixel of each destination pixel.</summary>
	public static PixelImage ScaleNearest(PixelImage source, int width, int height) => ScaleNearest(source, source.Bounds, width, height);

	/// <summary>Scales a part of a picture to a size taking the nearest source pixel of each destination pixel.</summary>
	public static PixelImage ScaleNearest(PixelImage source, Alpaxis.Forge.Geometry.RectI part, int width, int height)
	{
		var result = new PixelImage(width, height, new byte[width * height * 4], true);
		for (var y = 0; y < height; y++)
		{
			var sourceY = (int)((2UL * (ulong)y + 1) * (ulong)part.Dy / (2UL * (ulong)height));
			for (var x = 0; x < width; x++)
			{
				var sourceX = (int)((2UL * (ulong)x + 1) * (ulong)part.Dx / (2UL * (ulong)width));
				result.Set(x, y, source.At(part.Min.X + sourceX, part.Min.Y + sourceY));
			}
		}
		return result;
	}

	private static string Shipped(IAssetSource data, string key)
	{
		if (data.Read("defaults.json") is not { } content)
			return "";
		using var defaults = JsonDocument.Parse(content);
		return defaults.RootElement.TryGetProperty(key, out var value) ? value.GetString() ?? "" : "";
	}

	private static string Normalize(string name)
	{
		name = name.Replace('\\', '/').TrimStart('/');
		return name.StartsWith("data/", StringComparison.Ordinal) ? name[5..] : name;
	}

	private void EnsureWorkspaceIndex()
	{
		if (_workspaceIndex is not null)
			return;
		var kept = _cacheRead ? null : Cache?.Load(_workspace);
		_cacheRead = true;
		UseWorkspaceFiles(kept is { Count: > 0 } ? [.. kept.Select(entry => entry.File)] : FolderFiles.Scan(_workspace));
		if (Cache is not { } cache || !Directory.Exists(_workspace))
			return;
		var (folder, files) = (_workspace, _workspaceFiles);
		_refreshing = true;
		new Thread(() =>
		{
			try
			{
				RefreshCache(cache, folder, files, kept is { Count: > 0 });
			}
			finally
			{
				lock (_lock)
					_refreshing = false;
			}
		}) { IsBackground = true }.Start();
	}

	private void UseWorkspaceFiles(List<string> files)
	{
		(_workspaceFiles, _workspaceIndex) = (files, FolderFiles.ByName(files));
		ListVersion++;
	}

	/// <summary>Looks at the folder again when its list came from the cache, then writes the cache.</summary>
	private void RefreshCache(FileNameCache cache, string folder, List<string> files, bool scan)
	{
		bool Current()
		{
			lock (_lock)
				return _workspaceFiles == files;
		}
		try
		{
			if (scan)
			{
				var found = FolderFiles.Scan(folder);
				lock (_lock)
				{
					if (_workspaceFiles != files)
						return;
					UseWorkspaceFiles(found);
				}
				if (!found.SequenceEqual(files))
					lock (_lock)
						ForgetAll();
				files = found;
			}
			cache.Save(folder, files, Current);
		}
		catch (Exception error) when (error is IOException or UnauthorizedAccessException)
		{
			return;
		}
	}

	/// <summary>Drops what was decoded from files with some names, so that it is read again.</summary>
	private void Forget(HashSet<string> names)
	{
		foreach (var key in _gifs.Keys.Where(key => names.Contains(Path.GetFileName(key))).ToList())
			_gifs.Remove(key);
		foreach (var key in _images.Keys.Where(key => names.Contains(Path.GetFileName(key))).ToList())
			_images.Remove(key);
		foreach (var name in names)
			_tilesets.Remove(name);
		_missing.Clear();
	}

	private void ForgetAll()
	{
		_images.Clear();
		_gifs.Clear();
		_tilesets.Clear();
		_missing.Clear();
	}
}
