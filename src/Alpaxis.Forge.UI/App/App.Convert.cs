using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Alpaxis.Forge.Editing;
using Alpaxis.Forge.Formats;
using Alpaxis.Forge.Geometry;
using Alpaxis.Forge.Levels;
using Alpaxis.Forge.Remote;
using Alpaxis.Forge.Text;
using Alpaxis.Forge.Theme;
using Alpaxis.Forge.UI.Toolkit;

namespace Alpaxis.Forge.UI.App;

public sealed partial class ForgeEditor
{
	private readonly InputState _convertFolder = new();
	private readonly ScrollState _convertScroll = new();
	private readonly List<string> _convertLog = [];
	private List<string>? _convertFiles;
	private ConversionOptions _convertOptions = new();
	private FormatConversion? _conversion;
	private CancellationTokenSource? _convertStop;
	private bool _convertHeld;

	/// <summary>Whether the tab that converts files to the Alpaxis formats is shown.</summary>
	public bool ShowConvert => Active >= 0 && Active < Docs.Count && Docs[Active].Kind == DocKind.Convert;

	/// <summary>Whether files are being converted.</summary>
	public bool ConvertRuns => _convertStop is not null;

	/// <summary>The title of the converter's tab, with how far it is while it runs.</summary>
	private string ConvertTitle(Doc doc) => ConvertRuns && _conversion is { Total: > 0 } running ? string.Create(CultureInfo.InvariantCulture, $"{doc.Title} {100L * Math.Min(running.Done, running.Total) / running.Total}%") : doc.Title;

	/// <summary>Opens the tab that converts files; one that is open keeps its log unless something else is to be converted.</summary>
	/// <param name="source">The folder or file it begins with.</param>
	/// <param name="files">The files to convert instead of a folder.</param>
	private void OpenConvert(string source, List<string>? files = null)
	{
		CloseModals();
		var known = files is null && source == _convertFolder.Text && Docs.Exists(doc => doc.Kind == DocKind.Convert);
		OpenUtility(DocKind.Convert, "Convert Files");
		if (ConvertRuns || known)
			return;
		_convertFiles = files;
		_convertFolder.SetText(source);
		_conversion = null;
		_convertLog.Clear();
	}

	private async Task<IReadOnlyList<(string Name, bool IsFolder)>> BrowseForConversionAsync(string folder)
	{
		if (!ServerPath.TryParse(folder, out var server, out var place))
			return [.. (await BrowseOwnAsync(folder).ConfigureAwait(false)).Select(entry => (entry.Name, entry.IsFolder))];
		return [.. (await OpenServer(server).Files.BrowseAsync(place).ConfigureAwait(false)).Where(entry => !entry.Name.EndsWith(".txt", StringComparison.OrdinalIgnoreCase)).Select(entry => (entry.Name, entry.IsFolder))];
	}

	private void StartConvert()
	{
		var sources = _convertFiles ?? [_convertFolder.Text.Trim()];
		if (ConvertRuns || sources is [""])
			return;
		if (ServerPath.TryParse(sources[0], out var server, out _))
			AskConfirm($"The new files are written to {server} next to the older ones. Go on?", false, () => RunConvert(sources, _convertOptions with { MoveOld = false }, null));
		else
			RunConvert(sources, _convertOptions, null);
	}

	private void RunConvert(List<string> sources, ConversionOptions options, Action<FormatConversion>? then)
	{
		if (ConvertRuns)
		{
			_status = "Other files are still being converted.";
			return;
		}
		_convertLog.Clear();
		_convertHeld = false;
		var stop = _convertStop = new CancellationTokenSource();
		var conversion = _conversion = new FormatConversion(Storage, BrowseForConversionAsync, options) { Changed = Host.RequestFrame };
		Fire(async () =>
		{
			try
			{
				await Task.Run(() => conversion.RunAsync(sources, stop.Token)).ConfigureAwait(true);
				_status = string.Create(CultureInfo.InvariantCulture, $"Converted {conversion.Converted} of {conversion.Total} files");
				then?.Invoke(conversion);
			}
			catch (OperationCanceledException)
			{
				conversion.Lines.Enqueue("Stopped");
				_status = "The conversion was stopped";
			}
			finally
			{
				_convertStop = null;
				stop.Dispose();
				if (Assets.Workspace != "" && !ServerPath.IsServer(sources[0]))
					Assets.SetWorkspace(Assets.Workspace);
				RefreshTrees();
				Host.RequestFrame();
			}
		});
	}

	private void RefreshOpenFolders(IEnumerable<ExplorerNode> nodes)
	{
		foreach (var node in nodes.Where(node => node is { Open: true, Children: not null }))
		{
			RefreshOpenFolders(node.Children!);
			if (node.Kind == NodeKind.Folder)
				LoadNode(node);
		}
	}

	/// <summary>Converts one file next to itself, after a question when the new name is taken.</summary>
	/// <param name="path">The file.</param>
	private void ConvertFile(string path)
	{
		if (FileTypes.IsMap(path))
		{
			Fire(() => ConvertMapAsync(path));
			return;
		}
		void Run(bool replace) => RunConvert([path], new ConversionOptions { Replace = replace }, done =>
		{
			var name = GoPath.Base(path);
			while (done.Lines.TryDequeue(out var line))
				if (line.StartsWith("Could not", StringComparison.Ordinal))
					_status = line;
			if (done.Converted > 0)
				_status = $"Converted {name} to {GoPath.Base(done.LastWritten)}" + (FileTypes.IsLevel(name) ? "; other files still link to " + name : "");
			Server?.Report(_status);
		});
		var target = FormatConversion.NewName(path);
		Fire(async () =>
		{
			if (await Storage.ExistsAsync(target).ConfigureAwait(true))
				AskConfirm(GoPath.Base(target) + " exists already. Replace it?", false, () => Run(true));
			else
				Run(false);
		});
	}

	/// <summary>Opens the window with a map and those of its levels that have an older format.</summary>
	private async Task ConvertMapAsync(string path)
	{
		var map = GMap.Parse(await Storage.ReadAsync(path).ConfigureAwait(true) ?? throw new IOException(GoPath.Base(path) + " cannot be read."));
		var folder = path.Replace('\\', '/') is var full ? full[..Math.Max(0, full.LastIndexOf('/'))] : "";
		var near = (await BrowseForConversionAsync(folder).ConfigureAwait(true)).Select(entry => entry.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
		var files = new List<string> { path };
		foreach (var name in map.Floors.Values.Prepend(map.Grid()).SelectMany(rows => rows).SelectMany(row => row).Where(FormatConversion.CanConvert).Distinct(StringComparer.OrdinalIgnoreCase))
		{
			if (near.Contains(name))
				files.Add(folder + "/" + name);
			else if (!ServerPath.IsServer(path) && Assets.TryFindWorkspaceFile(name, out var found))
				files.Add(found);
		}
		OpenConvert(path, files);
	}

	/// <summary>The menu entry for the active tab, and whether it can be converted.</summary>
	private (string Label, bool Enabled) ConvertActiveLabel()
	{
		if (ActiveGaniDoc() is { Gani: { } animation })
			return (animation.Own ? "This animation is in the .apa format" : "Convert this animation to .apa", !animation.Own);
		if (ActiveLevel() is not { } level)
			return ("Convert this file", false);
		if (level.GMap is { } map)
			return (map.Own ? "This map is in the .apm format" : "Convert this map and its levels...", !map.Own);
		var own = level.Level.SourceFormat == ApxFormat.Name;
		return (own ? "This level is in the .apx format" : "Convert this level to .apx", !own);
	}

	/// <summary>Writes the active tab in its Alpaxis format next to the older file and goes on with the new file.</summary>
	private void ConvertActive()
	{
		var gani = ActiveGaniDoc();
		var level = gani is null ? ActiveLevel() : null;
		if (gani?.Gani is null && level is null)
			return;
		var path = gani is not null ? gani.GaniPath : level!.Path;
		if (level?.GMap is not null && path != "")
		{
			if (level.Dirty)
				_status = "Save the map before it is converted.";
			else
				ConvertFile(path);
			return;
		}
		var target = FormatConversion.CanConvert(path) ? FormatConversion.NewName(path) : "";
		async Task WriteAsync()
		{
			if (gani is not null)
			{
				gani.Gani!.Own = true;
				if (target == "")
				{
					(gani.Title, gani.GaniDirty) = (NewTitle(gani.Title, FileTypes.Animation), true);
				}
				else
				{
					(gani.GaniPath, gani.GaniDirty) = (target, true);
					gani.Gani.Raw = await SaveGaniDocAsync(gani).ConfigureAwait(true);
				}
			}
			else if (target == "")
			{
				var name = NewTitle(level!.Name, level.GMap is null ? ApxFormat.Extension : FileTypes.Map);
				level.FormatFor(name);
				(level.Name, level.Dirty) = (name, true);
			}
			else
			{
				var old = GoPath.Base(path);
				foreach (var link in level!.Level.Objects.Where(item => item.NextLevel.Equals(old, StringComparison.OrdinalIgnoreCase)))
					link.NextLevel = GoPath.Base(target);
				await level.SaveAsAsync(Storage, target).ConfigureAwait(true);
			}
			SyncDocTitles();
			_status = target == "" ? "Converted; save it to keep the new format" : "Converted to " + GoPath.Base(target) + "; " + GoPath.Base(path) + " stays as it was";
			RefreshTrees();
		}
		Fire(async () =>
		{
			if (target != "" && await Storage.ExistsAsync(target).ConfigureAwait(true))
				AskConfirm(GoPath.Base(target) + " exists already. Replace it?", false, () => Fire(WriteAsync));
			else
				await WriteAsync().ConfigureAwait(true);
		});
	}

	private void RefreshTrees()
	{
		foreach (var tree in Trees)
			RefreshOpenFolders(tree.Roots);
	}

	private static string NewTitle(string name, string extension) => (name = name.TrimStart('*')) == "" ? "untitled" + extension : name[..^GoPath.Ext(name).Length] + extension;

	private void DrawConvert(UiContext c, RectI r)
	{
		while (_conversion is { } running && running.Lines.TryDequeue(out var line))
			_convertLog.Add(line);
		c.MarkRect("convert", r);
		c.Fill(r, c.Th.Panel);
		var (left, right) = (r.Min.X + c.Dp(14), Math.Min(r.Max.X - c.Dp(14), r.Min.X + c.Dp(860)));
		var y = r.Min.Y + c.Dp(14);
		var go = RectI.From(right - c.Dp(110), y, right, y + c.Dp(28));
		c.MarkRect("convert.go", go);
		var pickFile = RectI.From(go.Min.X - c.Dp(72), y, go.Min.X - c.Dp(8), y + c.Dp(28));
		var pickFolder = RectI.From(pickFile.Min.X - c.Dp(84), y, pickFile.Min.X - c.Dp(6), y + c.Dp(28));
		var source = RectI.From(left, y, pickFolder.Min.X - c.Dp(8), y + c.Dp(28));
		c.MarkRect("convert.source", source);
		if (_convertFiles is { Count: > 1 } files)
			OneLine(c, source, string.Create(CultureInfo.InvariantCulture, $"{GoPath.Base(files[0])} and {files.Count - 1} of its levels"), c.Metrics.BodySize, c.Th.Text);
		else if (ConvertRuns)
			OneLine(c, source, _convertFolder.Text, c.Metrics.BodySize, c.Th.Text);
		else
		{
			var before = _convertFolder.Text;
			c.Input(_convertFolder, source, "", "A folder or a file");
			_convertFiles = _convertFolder.Text == before ? _convertFiles : null;
		}
		c.MarkRect("convert.folder", pickFolder);
		c.MarkRect("convert.file", pickFile);
		void Chosen(string? path)
		{
			if (string.IsNullOrEmpty(path))
				return;
			_convertFiles = null;
			_convertFolder.SetText(path);
		}
		if (c.Button(Bs("convert.folder"), pickFolder, "Folder...", new ButtonOptions { Kind = ButtonKind.Dialog, Disabled = ConvertRuns || !Host.CanChooseFolder }))
			Fire(async () => Chosen(await Host.PickFolderAsync().ConfigureAwait(true)));
		if (c.Button(Bs("convert.file"), pickFile, "File...", new ButtonOptions { Kind = ButtonKind.Dialog, Disabled = ConvertRuns || !Host.CanChooseFolder }))
			Fire(async () => Chosen((await Host.PickFileAsync([.. FileTypes.All.Append(FileTypes.OldPackage).Where(FormatConversion.CanConvert)]).ConfigureAwait(true))?.Path));
		y = source.Max.Y + c.Dp(10);
		var column = (right - left) / 3;
		bool Check(string id, int at, string label, bool value)
		{
			var place = RectI.From(left + at * column, y, left + (at + 1) * column - c.Dp(6), y + c.Dp(22));
			var next = c.Checkbox(Bs("convert." + id), place, label, value);
			return ConvertRuns ? value : next;
		}
		var o = _convertOptions;
		o = o with { Levels = Check("levels", 0, "Levels to .apx", o.Levels), Animations = Check("animations", 1, "Animations to .apa", o.Animations), Maps = Check("maps", 2, "Maps to .apm", o.Maps) };
		y += c.Dp(24);
		o = o with { Packages = Check("packages", 0, "Packages to .apu", o.Packages), Subfolders = Check("subfolders", 1, "Folders inside it too", o.Subfolders), Rename = Check("rename", 2, "Update links and names", o.Rename) };
		y += c.Dp(24);
		o = o with { Replace = Check("replace", 0, "Replace existing files", o.Replace) };
		if (!ServerPath.IsServer(_convertFolder.Text))
			o = o with { MoveOld = c.Checkbox(Bs("convert.move"), RectI.From(left + column, y, right, y + c.Dp(22)), $"Move the older files into a folder named \"{FormatConversion.OldFolder}\"", o.MoveOld) };
		y += c.Dp(24);
		if (!ConvertRuns)
			_convertOptions = o;
		y += c.Dp(8);
		var bar = RectI.From(left, y, right, y + c.Dp(8));
		c.Fill(bar, c.Th.PanelDark);
		if (_conversion is { Total: > 0, Done: > 0 } state)
			c.Fill(RectI.From(bar.Min.X, bar.Min.Y, bar.Min.X + (int)((long)bar.Dx * Math.Min(state.Done, state.Total) / state.Total), bar.Max.Y), c.Th.Accent);
		y = bar.Max.Y + c.Dp(6);
		var counts = _conversion is { } now ? string.Create(CultureInfo.InvariantCulture, $"{now.Converted} converted · {now.Skipped} left · {now.Failed} failed") : "";
		c.TextMid(RectI.From(left, y, right, y + c.Dp(18)), "Every new file is read back and compared before it is written.", c.Metrics.SmallSize, c.Th.TextDim, TextAlign.Start);
		c.TextMid(RectI.From(left, y, right, y + c.Dp(18)), counts, c.Metrics.SmallSize, c.Th.TextDim, TextAlign.End);
		DrawLog(c, RectI.From(left, y + c.Dp(24), r.Max.X - c.Dp(14), r.Max.Y - c.Dp(14)), "convert", _convertLog, _convertScroll, ref _convertHeld);
		if (ConvertRuns && c.Button(Bs("convert.stop"), go, "Stop", new ButtonOptions { Kind = ButtonKind.Dialog, Disabled = _convertStop!.IsCancellationRequested }))
			_convertStop!.Cancel();
		else if (!ConvertRuns && c.Button(Bs("convert.start"), go, "Convert", new ButtonOptions { Kind = ButtonKind.Dialog, Bold = true, Disabled = _convertFolder.Text.Trim() == "" || !(o.Levels || o.Animations || o.Maps || o.Packages) }))
			StartConvert();
	}

	/// <summary>Draws the lines of a log that follows its end until it is scrolled up.</summary>
	private void DrawLog(UiContext c, RectI log, string id, List<string> lines, ScrollState scroll, ref bool held, Func<string, Rgba>? ink = null)
	{
		c.MarkRect(id + ".log", log);
		c.Fill(log, c.Th.PanelDark);
		c.Stroke(log, 1, c.Th.Border);
		var height = c.Dp(16);
		var content = lines.Count * height + c.Dp(8);
		var limit = Math.Max(0, content - log.Dy);
		scroll.Offset = Clamp((held ? scroll.Offset : limit) + Area(id + ".scroll").UpdateScroll(c.Frame, log), 0, limit);
		ScrollBar(c, id + ".bar", log, scroll, content, false);
		held = scroll.Offset < limit;
		c.WithClip(RectI.From(log.Min.X + 1, log.Min.Y + 1, log.Max.X - c.BarWidth, log.Max.Y - 1), () =>
		{
			for (var index = scroll.Offset / height; index < lines.Count; index++)
			{
				var top = log.Min.Y + c.Dp(4) + index * height - scroll.Offset;
				if (top > log.Max.Y)
					break;
				var line = lines[index];
				var failed = line.StartsWith("Could not", StringComparison.Ordinal) || line.StartsWith("Refused", StringComparison.Ordinal) || line.StartsWith("The backup failed", StringComparison.Ordinal);
				c.TextMid(RectI.From(log.Min.X + c.Dp(8), top, log.Min.X + 4000, top + height), line, c.Metrics.SmallSize, ink?.Invoke(line) ?? (failed ? c.Th.Error : c.Th.Text), TextAlign.Start);
			}
		});
	}
}
