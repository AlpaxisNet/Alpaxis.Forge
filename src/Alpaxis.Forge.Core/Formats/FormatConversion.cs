using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Alpaxis.Forge.Gani;
using Alpaxis.Forge.Levels;
using Alpaxis.Forge.Storage;
using Alpaxis.Forge.Text;

namespace Alpaxis.Forge.Formats;

/// <summary>What a conversion takes and what it does besides writing the new files.</summary>
public sealed record ConversionOptions
{
	/// <summary>Whether levels are converted.</summary>
	public bool Levels { get; init; } = true;

	/// <summary>Whether animations are converted.</summary>
	public bool Animations { get; init; } = true;

	/// <summary>Whether maps are converted.</summary>
	public bool Maps { get; init; } = true;

	/// <summary>Whether update packages are converted.</summary>
	public bool Packages { get; init; } = true;

	/// <summary>Whether the folders inside a folder are converted too.</summary>
	public bool Subfolders { get; init; } = true;

	/// <summary>Whether links, maps and level scripts name the converted files afterwards.</summary>
	public bool Rename { get; init; } = true;

	/// <summary>Whether a file that has the new name already is written over.</summary>
	public bool Replace { get; init; }

	/// <summary>Whether the older files are moved into <see cref="FormatConversion.OldFolder"/>; only for files on this computer. Packages stay, because older clients read only those.</summary>
	public bool MoveOld { get; init; }
}

/// <summary>Converts levels, animations, maps and update packages of the older formats to the Alpaxis formats and reads every new file back before it is written.</summary>
/// <param name="storage">Where the files are.</param>
/// <param name="browse">Lists a folder: names, and whether each is a folder.</param>
/// <param name="options">What is converted.</param>
public sealed partial class FormatConversion(IForgeStorage storage, Func<string, Task<IReadOnlyList<(string Name, bool IsFolder)>>> browse, ConversionOptions options)
{
	/// <summary>The folder inside a converted folder that takes the older files when they are moved.</summary>
	public const string OldFolder = "old formats";

	private const int LongestName = 120;
	private readonly Dictionary<string, HashSet<string>> _names = new(StringComparer.Ordinal);
	private readonly HashSet<string> _renamed = new(StringComparer.OrdinalIgnoreCase);
	private readonly HashSet<string> _seen = new(StringComparer.OrdinalIgnoreCase);

	private sealed record Item(string Root, string Folder, string Name)
	{
		public string Path => Folder + "/" + Name;
		public byte[] Data { get; set; } = [];
	}

	/// <summary>What happened, one line each.</summary>
	public ConcurrentQueue<string> Lines { get; } = [];

	/// <summary>How many files there are to convert.</summary>
	public int Total { get; private set; }

	/// <summary>How many of them are done with, however it went.</summary>
	public int Done => Converted + Skipped + Failed;

	/// <summary>How many new files were written.</summary>
	public int Converted { get; private set; }

	/// <summary>How many files were left because the new name was taken.</summary>
	public int Skipped { get; private set; }

	/// <summary>How many files could not be converted.</summary>
	public int Failed { get; private set; }

	/// <summary>The path of the last file that was written.</summary>
	public string LastWritten { get; private set; } = "";

	/// <summary>Told when a number or the lines changed; called from any thread.</summary>
	public Action? Changed { get; init; }

	/// <summary>Whether a file has an older format that can be converted.</summary>
	/// <param name="name">The name or path.</param>
	public static bool CanConvert(string name) => FileTypes.IsOldPackage(name) || (FileTypes.All.Contains(GoPath.Ext(name).ToLowerInvariant()) && !IsOwn(name));

	/// <summary>The name of a file after its conversion.</summary>
	/// <param name="name">The name or path.</param>
	public static string NewName(string name) => name[..^GoPath.Ext(name).Length] + (FileTypes.IsMap(name) ? FileTypes.Map : FileTypes.IsAnimation(name) ? FileTypes.Animation : FileTypes.IsPackage(name) ? FileTypes.Package : ApxFormat.Extension);

	/// <summary>Converts files and all files of folders.</summary>
	/// <param name="sources">The paths.</param>
	/// <param name="cancel">Stops after the file at hand.</param>
	public async Task RunAsync(IReadOnlyList<string> sources, CancellationToken cancel = default)
	{
		var (found, others) = (new List<Item>(), new List<Item>());
		foreach (var source in sources.Select(path => path.Replace('\\', '/').TrimEnd('/')).Distinct(StringComparer.Ordinal))
		{
			if (await storage.IsFolderAsync(source, cancel).ConfigureAwait(false))
				await CollectAsync(source, source, found, others, cancel).ConfigureAwait(false);
			else if (source.LastIndexOf('/') is var cut && (await NamesAsync(source[..Math.Max(cut, 0)]).ConfigureAwait(false)).Contains(source[(cut + 1)..]) && Wanted(source))
				found.Add(new Item(source[..cut], source[..cut], source[(cut + 1)..]));
			else
				Say("There is nothing to convert at " + source);
		}
		Total = found.Count;
		Say(Total == 0 ? "No files of the older formats were found." : string.Create(CultureInfo.InvariantCulture, $"{Total} files to convert"));
		var ready = new List<Item>();
		foreach (var item in found)
		{
			cancel.ThrowIfCancellationRequested();
			if (!options.Replace && _names[item.Folder].Contains(NewName(item.Name)))
			{
				Skipped++;
				if (!FileTypes.IsAnimation(item.Name))
					_renamed.Add(item.Name);
				Say($"{item.Name}: left as it is, {NewName(item.Name)} exists already");
				continue;
			}
			await TryAsync(item, async () =>
			{
				item.Data = await storage.ReadAsync(item.Path, cancel).ConfigureAwait(false) ?? throw new IOException("the file cannot be read");
				Convert(item, false);
				if (!FileTypes.IsAnimation(item.Name))
					_renamed.Add(item.Name);
				ready.Add(item);
			}).ConfigureAwait(false);
		}
		foreach (var item in ready)
		{
			cancel.ThrowIfCancellationRequested();
			await TryAsync(item, async () =>
			{
				var target = NewName(item.Path);
				await storage.WriteAsync(target, Convert(item, options.Rename), cancel).ConfigureAwait(false);
				item.Data = [];
				LastWritten = target;
				Converted++;
				Say(item.Name + " -> " + GoPath.Base(target));
				if (options.MoveOld && !FileTypes.IsOldPackage(item.Name))
					Move(item);
			}).ConfigureAwait(false);
		}
		if (options.Rename && _renamed.Count > 0)
			foreach (var item in others.Where(item => Converted > 0 && !ready.Exists(done => done.Folder == item.Folder && NewName(done.Name).Equals(item.Name, StringComparison.OrdinalIgnoreCase))))
				await TryOtherAsync(item, cancel).ConfigureAwait(false);
		Say(string.Create(CultureInfo.InvariantCulture, $"Done: {Converted} converted, {Skipped} left as they are, {Failed} failed"));
	}

	private static bool IsOwn(string name) => GoPath.Ext(name).ToLowerInvariant() is ApxFormat.Extension or FileTypes.Map or FileTypes.Animation or FileTypes.Package or AptFormat.Extension;

	private bool Wanted(string name) => CanConvert(name) && (FileTypes.IsMap(name) ? options.Maps : FileTypes.IsAnimation(name) ? options.Animations : FileTypes.IsPackage(name) ? options.Packages : options.Levels);

	private void Say(string line)
	{
		Lines.Enqueue(line);
		Changed?.Invoke();
	}

	private async Task<HashSet<string>> NamesAsync(string folder)
	{
		if (!_names.TryGetValue(folder, out var names))
			names = Keep(folder, await browse(folder).ConfigureAwait(false));
		return names;
	}

	private HashSet<string> Keep(string folder, IReadOnlyList<(string Name, bool IsFolder)> entries)
	{
		var names = _names[folder] = new HashSet<string>(entries.Where(entry => !entry.IsFolder).Select(entry => entry.Name), StringComparer.OrdinalIgnoreCase);
		_seen.UnionWith(names);
		return names;
	}

	private async Task CollectAsync(string root, string folder, List<Item> found, List<Item> others, CancellationToken cancel)
	{
		cancel.ThrowIfCancellationRequested();
		var entries = await browse(folder).ConfigureAwait(false);
		Keep(folder, entries);
		foreach (var (name, _) in entries.Where(entry => !entry.IsFolder))
		{
			if (Wanted(name))
				found.Add(new Item(root, folder, name));
			else if (FileTypes.IsLevel(name) || FileTypes.IsMap(name) || GoPath.Ext(name).Equals(".txt", StringComparison.OrdinalIgnoreCase))
				others.Add(new Item(root, folder, name));
		}
		if (options.Subfolders)
			foreach (var (name, _) in entries.Where(entry => entry.IsFolder && !entry.Name.StartsWith('.') && !entry.Name.Equals(OldFolder, StringComparison.OrdinalIgnoreCase)))
				await CollectAsync(root, folder + "/" + name, found, others, cancel).ConfigureAwait(false);
	}

	private async Task TryAsync(Item item, Func<Task> act)
	{
		try
		{
			await act().ConfigureAwait(false);
		}
		catch (Exception failure) when (failure is IOException or UnauthorizedAccessException or LevelFormatException or FormatException or ArgumentException or InvalidOperationException or IndexOutOfRangeException or OverflowException)
		{
			Failed++;
			Say($"Could not convert {item.Name}: {(failure.Message.StartsWith(item.Name + ": ", StringComparison.Ordinal) ? failure.Message[(item.Name.Length + 2)..] : failure.Message)}");
		}
	}

	/// <summary>Lets a file that was not converted name the new files; texts of the older formats and scripts are only reported.</summary>
	private async Task TryOtherAsync(Item item, CancellationToken cancel)
	{
		cancel.ThrowIfCancellationRequested();
		try
		{
			if (await storage.ReadAsync(item.Path, cancel).ConfigureAwait(false) is not { } data)
				return;
			var text = ByteText.Decode(data);
			var changed = NewNames(text);
			if (changed == text)
				return;
			if (!IsOwn(item.Name))
			{
				Say(item.Name + " still names converted files; it was not changed");
				return;
			}
			await storage.WriteAsync(item.Path, ByteText.Encode(changed), cancel).ConfigureAwait(false);
			Say(item.Name + ": names of converted files changed");
		}
		catch (Exception failure) when (failure is IOException or UnauthorizedAccessException)
		{
			Say($"Could not check {item.Name}: {failure.Message}");
		}
	}

	private byte[] Convert(Item item, bool rename)
	{
		if (FileTypes.IsAnimation(item.Name))
		{
			var animation = Animation.Parse(item.Data);
			if (!animation.Movie && animation.Frames.Count == 0 && animation.Sprites.Count == 0 && animation.Script == "" && animation.DefaultOrder.Count == 0)
				throw new InvalidOperationException("it holds no animation");
			if (rename)
				animation.Script = NewNames(animation.Script);
			(animation.Own, animation.FrameCount) = (false, animation.Movie ? animation.FrameCount : 0);
			var old = animation.Encode();
			animation.Own = true;
			var data = animation.Encode();
			var copy = Animation.Parse(data);
			copy.Own = false;
			return copy.Encode().AsSpan().SequenceEqual(old) ? data : throw new InvalidOperationException("the new file would not hold everything");
		}
		if (FileTypes.IsMap(item.Name))
		{
			var map = GMap.Parse(rename ? ByteText.Encode(NewPattern(NewNames(ByteText.Decode(item.Data)))) : item.Data);
			map.Own = true;
			var data = map.SaveText();
			var copy = GMap.Parse(data);
			return copy.Width == map.Width && copy.Height == map.Height && Places(copy).SequenceEqual(Places(map)) && copy.SaveText().AsSpan().SequenceEqual(data) ? data : throw new InvalidOperationException("the new file would not hold everything");
		}
		if (FileTypes.IsOldPackage(item.Name))
		{
			var package = ApuFormat.ReadOld(item.Data);
			return ApuFormat.WriteChecked(!rename ? package : package with { Includes = [.. package.Includes.Select(name => FileTypes.IsOldPackage(name) && (_renamed.Contains(name) || _names[item.Folder].Contains(NewName(name))) ? NewName(name) : name)] });
		}
		var level = LevelFormat.Decode(item.Data, item.Name);
		if (rename)
			foreach (var part in level.Objects)
			{
				part.NextLevel = _renamed.Contains(GoPath.Base(part.NextLevel)) ? NewName(part.NextLevel) : part.NextLevel;
				part.Code = NewNames(part.Code);
			}
		var before = NwFormat.Encode(level);
		var written = ApxFormat.Encode(level);
		return NwFormat.Encode(ApxFormat.Decode(written)).AsSpan().SequenceEqual(before) ? written : throw new InvalidOperationException("the new file would not hold everything");
	}

	/// <summary>The level of every place of a map, row by row, with an empty name where there is none.</summary>
	private static IEnumerable<string> Places(GMap map)
	{
		var grid = map.Grid();
		return Enumerable.Range(0, map.Height).SelectMany(row => Enumerable.Range(0, map.Width).Select(column => row < grid.Count && column < grid[row].Count ? grid[row][column] : ""));
	}

	/// <summary>Gives every converted level and map a text names its new name; of names that end alike the longest that is a file counts.</summary>
	private string NewNames(string text)
	{
		StringBuilder? changed = null;
		var copied = 0;
		foreach (Match ending in OldEnding().Matches(text))
		{
			var known = false;
			for (var at = ending.Index - 1; at >= 0 && ending.Index - at <= LongestName && text[at] is not ('"' or '\n' or '/' or '\\' or '\t'); at--)
				if ((at == 0 || !(char.IsLetterOrDigit(text[at - 1]) || text[at - 1] is '_' or '-' or '.')) && text[at..(ending.Index + ending.Length)] is var name && _seen.Contains(name))
					known = _renamed.Contains(name);
			if (!known)
				continue;
			(changed ??= new StringBuilder()).Append(text, copied, ending.Index - copied).Append(ending.Value.Equals(FileTypes.OldMap, StringComparison.OrdinalIgnoreCase) ? FileTypes.Map : ApxFormat.Extension);
			copied = ending.Index + ending.Length;
		}
		return changed is null ? text : changed.Append(text, copied, text.Length - copied).ToString();
	}

	/// <summary>Gives the name pattern of a map the ending its converted levels have.</summary>
	private string NewPattern(string text) => Pattern().Replace(text, found => _renamed.Any(name => name.StartsWith(found.Groups[1].Value, StringComparison.OrdinalIgnoreCase) && FileTypes.IsLevel(name)) ? found.Value[..^GoPath.Ext(found.Value).Length] + ApxFormat.Extension : found.Value);

	private void Move(Item item)
	{
		var target = item.Root + "/" + OldFolder + item.Folder[item.Root.Length..] + "/" + item.Name;
		if (!File.Exists(item.Path))
			return;
		if (File.Exists(target))
		{
			Say($"{item.Name} was not moved: {OldFolder} has a file of that name");
			return;
		}
		Directory.CreateDirectory(Path.GetDirectoryName(target)!);
		File.Move(item.Path, target);
	}

	[GeneratedRegex(@"\.(nw|\x67raal|zelda|gmap)(?!\w|\.\w)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
	private static partial Regex OldEnding();

	[GeneratedRegex(@"(?<=^GENERATED\s+)([^\s_]+_)\S*\.(nw|\x67raal|zelda)(?=\s*$)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Multiline)]
	private static partial Regex Pattern();
}
