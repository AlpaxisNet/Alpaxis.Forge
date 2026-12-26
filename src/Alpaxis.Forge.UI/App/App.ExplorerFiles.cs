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
using Alpaxis.Forge.Protocol.Session;
using Alpaxis.Forge.Remote;
using Alpaxis.Forge.Text;
using Alpaxis.Forge.UI.Toolkit;

namespace Alpaxis.Forge.UI.App;

public sealed partial class ForgeEditor
{
	private static readonly TimeSpan OpensAfter = TimeSpan.FromMilliseconds(700);
	private readonly List<(ExplorerNode Node, RectI Row)> _explorerShown = [];
	private RectI _explorerView;
	private List<ExplorerNode>? _explorerDrag;
	private (int Number, RectI Place) _dragRow;
	private PointI? _dropAt;
	private (ExplorerNode? Node, DateTime Since) _dropOver;

	/// <summary>A file on its way into a folder: its name, where it comes from and how it is read.</summary>
	private sealed record IncomingFile(string Name, string From, Func<CancellationToken, Task<byte[]?>> ReadAsync);

	/// <summary>Shows where files that are dragged over the window would go; null when they left it.</summary>
	/// <param name="at">Where the pointer is.</param>
	public void HoverFiles(PointI? at)
	{
		_dropAt = at;
		Host.RequestFrame();
	}

	/// <summary>Takes files that were dropped on the window: a folder of the explorer gets them, anywhere else they are opened.</summary>
	/// <param name="paths">The files.</param>
	/// <param name="at">Where they were dropped.</param>
	public void DropFiles(IReadOnlyList<string> paths, PointI at)
	{
		var over = !AnyModal() && at.In(_explorerView);
		var folder = over ? DropFolder(at) : null;
		_dropAt = null;
		if (folder is null && !over && !AnyModal() && ActivePackage() is { } package)
		{
			DropOnPackage(package, paths);
			return;
		}
		if (folder is null && (!over || ListedServer is null))
		{
			foreach (var path in paths)
				Fire(() => HandleDroppedPathAsync(path));
			return;
		}
		if (folder is null)
		{
			_status = "Drop the files on a folder.";
			return;
		}
		Fire(async () =>
		{
			var files = new List<string>();
			foreach (var path in paths)
				if (!await Storage.IsFolderAsync(path).ConfigureAwait(true))
					files.Add(path);
			if (files.Count < paths.Count)
				ServerAt(folder.Path)?.Report("Whole folders cannot be uploaded, only files.");
			if (files.Count == 0)
				_status = "Whole folders cannot be uploaded, only files.";
			else
				CopyFiles([.. files.Select(Incoming)], folder.Path);
		});
	}

	private IncomingFile Incoming(string path) => new(GoPath.Base(path), path, stop => Storage.ReadAsync(path, stop));

	/// <summary>The folder that gets what is dropped at a place: the one there, the one the file there is in, or below the rows the one that is picked.</summary>
	private ExplorerNode? DropFolder(PointI at)
	{
		if (!at.In(_explorerView))
			return null;
		var node = _explorerShown.FirstOrDefault(shown => at.In(shown.Row)).Node ?? Tree.Picked;
		if (node?.Kind == NodeKind.File)
			node = node.Parent;
		return node is { Kind: NodeKind.Folder } && HoldsFiles(node) ? node : null;
	}

	/// <summary>Whether files can be put in a folder; the top of a server only has folders.</summary>
	private static bool HoldsFiles(ExplorerNode folder) => !ServerPath.TryParse(folder.Path, out _, out var place) || place != "";

	/// <summary>The files an action on one of them is for: all that are marked when it is one of those, else only itself.</summary>
	private List<ExplorerNode> FilesWith(ExplorerNode node) => Tree.Marked.Contains(node)
		? [.. Tree.Marked.Where(marked => marked.Kind == NodeKind.File && ServerPath.IsServer(marked.Path) == ServerPath.IsServer(node.Path)).OrderBy(marked => marked.Path, StringComparer.OrdinalIgnoreCase)]
		: [node];

	private void MarkNode(ExplorerNode node, bool add, bool range, List<(ExplorerNode Node, int Depth)> rows)
	{
		Tree.Cursor = node;
		var (from, to) = (range ? rows.FindIndex(row => row.Node == Tree.Picked) : -1, rows.FindIndex(row => row.Node == node));
		if (from >= 0 && to >= 0)
		{
			Tree.Marked.Clear();
			Tree.Marked.UnionWith(rows.GetRange(Math.Min(from, to), Math.Abs(to - from) + 1).Select(row => row.Node));
			return;
		}
		if (!add)
			Tree.Marked.Clear();
		if (!Tree.Marked.Add(node))
			Tree.Marked.Remove(node);
		Tree.Picked = node;
	}

	/// <summary>While files are dragged, scrolls at the edges and opens a closed folder the pointer rests on.</summary>
	private void FollowDrag(UiContext c, PointI at)
	{
		var edge = c.Dp(16);
		if (at.In(_explorerView) && (at.Y < _explorerView.Min.Y + edge || at.Y > _explorerView.Max.Y - edge))
			Tree.Scroll.Offset += at.Y < _explorerView.Min.Y + edge ? -c.Dp(5) : c.Dp(5);
		var node = _explorerShown.FirstOrDefault(shown => at.In(shown.Row)).Node;
		if (node is not { Kind: NodeKind.Folder, Open: false })
			_dropOver = default;
		else if (_dropOver.Node != node)
			_dropOver = (node, c.Frame.Now);
		else if (c.Frame.Now - _dropOver.Since > OpensAfter)
			ToggleNode(node);
		c.Invalidate();
	}

	/// <summary>Draws the names of the files that are dragged next to the pointer.</summary>
	private void DrawDraggedFiles(UiContext c)
	{
		if (_explorerDrag is not { } files || _dropAt is not { } at)
			return;
		var text = NameFiles(files) + (DropFolder(at) is { } folder && folder != files[0].Parent ? "  >  " + folder.Label : "");
		var width = c.Measure(text, c.Metrics.SmallSize, c.Metrics.FontName, 1 << 20, TextAlign.Start).X;
		var box = RectI.From(at.X + c.Dp(14), at.Y + c.Dp(6), at.X + c.Dp(30) + width, at.Y + c.Dp(28));
		c.Shadow(box);
		c.Fill(box, c.Th.DialogBg);
		c.Stroke(box, 1, c.Th.Accent);
		c.TextMid(RectI.From(box.Min.X + c.Dp(8), box.Min.Y, box.Max.X, box.Max.Y), text, c.Metrics.SmallSize, c.Th.Text, TextAlign.Start);
	}

	private void FinishDrag(List<ExplorerNode> files, PointI at)
	{
		if (at.In(_packageList) && ActivePackage() is { } package)
		{
			Fire(() => AddToPackageAsync(package, [.. files.Select(file => file.Path)]));
			return;
		}
		if (DropFolder(at) is not { } folder || folder == files[0].Parent)
			return;
		if (ServerPath.TryParse(folder.Path, out var to, out var place) && ServerPath.TryParse(files[0].Path, out var from, out _) && from == to)
			AskConfirm($"Move {NameFiles(files)} to {place}?", false, () => MoveFiles([.. files.Select(file => file.Path)], folder.Path));
		else if (ServerPath.IsServer(folder.Path) || ServerPath.IsServer(files[0].Path))
			CopyFiles([.. files.Select(file => Incoming(file.Path))], folder.Path);
		else if (_own is not null)
			AskConfirm($"Move {NameFiles(files)} to {folder.Label}?", false, () => MoveFiles([.. files.Select(file => file.Path)], folder.Path));
	}

	private static string NameFiles(IReadOnlyList<ExplorerNode> files) => NameFiles([.. files.Select(file => file.Label)]);

	private static string NameFiles(IReadOnlyList<string> names) => names.Count switch
	{
		1 => names[0],
		2 => names[0] + " and " + names[1],
		_ => string.Create(CultureInfo.InvariantCulture, $"{names[0]}, {names[1]} and {names.Count - 2} more"),
	};

	/// <summary>Puts files in a folder on a server or here, after a question when names are taken.</summary>
	private void CopyFiles(IReadOnlyList<IncomingFile> files, string folder) => Fire(async () =>
	{
		var up = ServerPath.TryParse(folder, out var server, out var place);
		var there = up ? await OpenServer(server).Files.BrowseAsync(place).ConfigureAwait(true) : await Task.Run(() => BrowseOwnAsync(folder)).ConfigureAwait(true);
		var names = there.Where(entry => !entry.IsFolder).Select(entry => entry.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
		string Target(IncomingFile file) => folder.TrimEnd('/', '\\') + "/" + file.Name;
		files = [.. files.Where(file => !file.From.Replace('\\', '/').Equals(Target(file).Replace('\\', '/'), StringComparison.OrdinalIgnoreCase))];
		if (files.GroupBy(file => file.Name, StringComparer.OrdinalIgnoreCase).FirstOrDefault(same => same.Count() > 1) is { } twice)
			throw new IOException($"{twice.Count()} of the files are named {twice.Key}; one folder cannot hold them.");
		var taken = files.Where(file => names.Contains(file.Name)).Select(file => file.Name).ToList();
		var (doing, done) = up ? ("Uploading", "Uploaded") : files.Any(file => ServerPath.IsServer(file.From)) ? ("Downloading", "Downloaded") : ("Copying", "Copied");
		var other = up ? ServerNamed(server) : files.Select(file => ServerAt(file.From)).FirstOrDefault(from => from is not null);
		void Run() => WorkThrough(files, file => file.Name, doing, done, async (file, stop) =>
		{
			ShowTransfers(other);
			var data = await file.ReadAsync(stop).ConfigureAwait(true) ?? throw new IOException(file.Name + " does not exist any more.");
			if (up)
				await OpenServer(server).Files.UploadAsync(place + "/" + file.Name, data, stop).ConfigureAwait(true);
			else
				await Storage.WriteAsync(Target(file), data).ConfigureAwait(true);
		}, other, folder);
		if (taken.Count > 0)
			AskConfirm($"{(up ? place : GoPath.Base(folder))} has {NameFiles(taken)} already. Replace {(taken.Count == 1 ? "it" : "them")}?", false, Run);
		else if (files.Count > 0)
			Run();
	});

	/// <summary>Gives the file transfers of a server their tab, without going to it.</summary>
	private void ShowTransfers(ServerConnection? server)
	{
		if (_servers.Find(tab => tab.Connection == server) is { } used)
			used.View.ShowsFiles = true;
	}

	/// <summary>How far the files are that are worked through.</summary>
	private sealed class FileWork(int files)
	{
		public string Name { get; set; } = "";
		public int Done { get; set; }
		public double Part { get; set; }
		public CancellationTokenSource Stop { get; } = new();
		public double Share => Math.Min(1, (Done + Part) / files);
	}

	private FileWork? _work;

	/// <summary>Draws a small bar at the right end of a status line while files are worked through; returns where the text ends.</summary>
	private int DrawWork(UiContext c, RectI line)
	{
		if (_work is not { } work)
			return line.Max.X;
		var middle = line.Min.Y + line.Dy / 2;
		var stop = RectI.From(line.Max.X - c.Dp(22), middle - c.Dp(8), line.Max.X - c.Dp(6), middle + c.Dp(8));
		c.MarkRect("status.stop", stop);
		if (c.Button(Bs("status.stop"), stop, "", new ButtonOptions { Kind = ButtonKind.Flat, Icon = Icon("times", c.Th.Text), IconSize = 9, Disabled = work.Stop.IsCancellationRequested, Tooltip = "Stop" }))
			work.Stop.Cancel();
		var bar = RectI.From(stop.Min.X - c.Dp(4 + 64), middle - c.Dp(3), stop.Min.X - c.Dp(4), middle + c.Dp(3));
		c.MarkRect("status.progress", bar);
		c.Fill(bar, c.Th.InputBg);
		c.Fill(RectI.From(bar.Min.X, bar.Min.Y, bar.Min.X + (int)Math.Round(bar.Dx * work.Share), bar.Max.Y), c.Th.Accent);
		return bar.Min.X - c.Dp(8);
	}

	/// <summary>Does the same with one file after the other, goes on when one fails, and lists the changed folders again.</summary>
	private void WorkThrough<T>(IReadOnlyList<T> files, Func<T, string> name, string doing, string done, Func<T, CancellationToken, Task> work, ServerConnection? server, params string[] folders) => Fire(async () =>
	{
		var (finished, failed, reason, state) = (0, 0, "", new FileWork(files.Count));
		void Hears(object? sender, FileTransferProgressEventArgs e)
		{
			if (e.Total <= 0 || !GoPath.Base(e.Path).Equals(state.Name, StringComparison.OrdinalIgnoreCase))
				return;
			state.Part = (double)e.Transferred / e.Total;
			Host.RequestFrame();
		}
		if (server is not null)
			server.Files.Transferred += Hears;
		_work = state;
		for (var index = 0; index < files.Count && !state.Stop.IsCancellationRequested; index++)
		{
			(state.Done, state.Part, state.Name) = (index, 0, name(files[index]));
			_status = doing + " " + name(files[index]) + (files.Count == 1 ? "" : string.Create(CultureInfo.InvariantCulture, $" ({index + 1} of {files.Count})"));
			Host.RequestFrame();
			try
			{
				await work(files[index], state.Stop.Token).ConfigureAwait(true);
				finished++;
			}
			catch (Exception stopped) when (state.Stop.IsCancellationRequested && (stopped is OperationCanceledException or IOException))
			{
				break;
			}
			catch (Exception failure) when (failure is IOException or UnauthorizedAccessException or TimeoutException)
			{
				(failed, reason) = (failed + 1, failure.Message);
				server?.Report(failure.Message);
				if (server is { IsOpen: false })
				{
					failed += files.Count - index - 1;
					break;
				}
			}
		}
		if (server is not null)
			server.Files.Transferred -= Hears;
		_work = _work == state ? null : _work;
		var count = files.Count - failed;
		_status = state.Stop.IsCancellationRequested && finished + failed < files.Count ? string.Create(CultureInfo.InvariantCulture, $"Stopped; {char.ToLowerInvariant(done[0])}{done[1..]} {finished} of {files.Count} files") : files.Count == 1 ? failed == 0 ? done + " " + name(files[0]) : reason : string.Create(CultureInfo.InvariantCulture, $"{done} {count} of {files.Count} files") + (failed == 0 ? "" : server is null ? ": " + reason : "; the output says why");
		if (folders.Any(folder => !ServerPath.IsServer(folder)) && Assets.Workspace != "")
			Assets.SetWorkspace(Assets.Workspace);
		foreach (var folder in folders.Distinct())
			ReloadFolder(folder);
	});

	private void ReloadFolder(string path)
	{
		static ExplorerNode? Find(IEnumerable<ExplorerNode> nodes, string wanted)
		{
			foreach (var node in nodes)
			{
				if (node.Kind == NodeKind.Folder && PlainPath(node.Path).Equals(wanted, StringComparison.OrdinalIgnoreCase))
					return node;
				if (node.Kind == NodeKind.Folder && node.Children is { } children && Find(children, wanted) is { } found)
					return found;
			}
			return null;
		}
		foreach (var tree in Trees)
		{
			if (Find(tree.Roots, PlainPath(path)) is not { } folder || (tree != Tree && folder.Children is null))
				continue;
			folder.Open |= tree == Tree;
			LoadNode(folder);
		}
	}

	private static string FolderOf(string path) => path.TrimEnd('/', '\\') is var plain && plain.LastIndexOfAny(['/', '\\']) is >= 0 and var cut ? plain[..cut] : "";

	private static string[] FoldersOf(IEnumerable<string> paths) => [.. paths.Select(FolderOf).Where(folder => folder != "").Distinct()];

	private void MoveFiles(IReadOnlyList<string> paths, string folder)
	{
		var remote = ServerPath.TryParse(folder, out var server, out var place);
		WorkThrough(paths, GoPath.Base, "Moving", "Moved", async (path, stop) =>
		{
			var to = folder.TrimEnd('/', '\\') + "/" + GoPath.Base(path);
			if (ServerPath.TryParse(path, out _, out var from))
				await OpenServer(server).Files.MoveAsync(from, place).ConfigureAwait(true);
			else
				await _own!.MoveAsync(path, to).ConfigureAwait(true);
			FollowFile(path, to);
		}, remote ? ServerNamed(server) : null, [.. FoldersOf(paths), folder]);
	}

	private void AskMove(IReadOnlyList<ExplorerNode> files)
	{
		var before = FolderOf(files[0].Path);
		var remote = ServerPath.TryParse(before, out var server, out var place);
		AskText("Move " + NameFiles(files), "Move", [("Folder", remote ? place : before)], texts =>
		{
			var typed = texts[0].Replace('\\', '/').TrimEnd('/');
			var folder = remote ? ServerPath.Of(server, typed) : Path.IsPathRooted(typed) ? typed : GoPath.Join(PlainPath(Assets.Workspace), typed);
			if (typed == "" || PlainPath(folder).Equals(PlainPath(before), StringComparison.OrdinalIgnoreCase))
				return "Name another folder" + (remote ? ", such as levels/houses." : ".");
			Fire(async () =>
			{
				if (!await Storage.IsFolderAsync(folder).ConfigureAwait(true))
					throw new IOException(typed + " is no folder" + (remote ? " your account can use on " + server : "") + ".");
				MoveFiles([.. files.Select(file => file.Path)], folder);
			});
			return "";
		});
	}

	/// <summary>Asks for the new name of a file or folder and renames it.</summary>
	private void AskRename(string path, bool folder)
	{
		var label = GoPath.Base(path);
		AskText("Rename " + label, "Rename", [("Name", label)], texts =>
		{
			var name = texts[0];
			if (WrongName(name) is { Length: > 0 } wrong)
				return wrong;
			if (!folder && OtherFormat(label, name))
				return ConvertInstead;
			if (name == label)
				return "";
			WorkThrough([path], _ => label, "Renaming", "Renamed", async (_, _) =>
			{
				var to = FolderOf(path) + "/" + name;
				if (ServerPath.TryParse(path, out var server, out var from))
					await OpenServer(server).Files.RenameAsync(from, name).ConfigureAwait(true);
				else
					await _own!.MoveAsync(path, to).ConfigureAwait(true);
				FollowFile(path, to);
			}, ServerAt(path), FoldersOf([path]));
			return "";
		});
	}

	private const string ConvertInstead = "Convert changes the format; a new ending alone does not.";

	private static bool OtherFormat(string before, string name) => !GoPath.Ext(name).Equals(GoPath.Ext(before), StringComparison.OrdinalIgnoreCase) && FileTypes.All.Contains(GoPath.Ext(before).ToLowerInvariant());

	private static string WrongName(string name) => name == "" || name.IndexOfAny(['/', '\\', ':', '*', '?', '"', '<', '>', '|']) >= 0 ? "Enter a name without / \\ : * ? \" < > |" : "";

	private void DeleteFiles(IReadOnlyList<ExplorerNode> files)
	{
		var remote = ServerPath.TryParse(files[0].Path, out var server, out _);
		var what = files is [{ Kind: NodeKind.Folder } folder] ? "the folder " + folder.Label + " with everything in it" : NameFiles(files);
		var after = remote || !_own!.Recycles(files[0].Path) ? "This cannot be undone." : "You can get " + (files.Count == 1 ? "it" : "them") + " back from the recycle bin.";
		AskConfirm($"Delete {what}{(remote ? " from " + server : "")}? {after}", false, () => WorkThrough([.. files.Select(file => file.Path)], GoPath.Base, "Deleting", "Deleted", async (path, stop) =>
		{
			if (ServerPath.TryParse(path, out _, out var place))
			{
				await OpenServer(server).Files.DeleteAsync(place).ConfigureAwait(true);
				return;
			}
			await _own!.DeleteAsync(path).ConfigureAwait(true);
			foreach (var doc in Docs.Where(doc => FileOf(doc) is { Length: > 0 } file && Within(file, path) && !IsUnsaved(doc)).ToList())
				CloseDoc(Docs.IndexOf(doc));
		}, remote ? ServerNamed(server) : null, FoldersOf(files.Select(file => file.Path))));
	}

	/// <summary>The file of a document, or an empty text.</summary>
	private static string FileOf(Doc doc) => doc.PicturePath != "" ? doc.PicturePath : PathOf(doc);

	/// <summary>Whether a path is a file or folder itself or lies inside the folder.</summary>
	private static bool Within(string path, string place)
	{
		var kind = ServerPath.IsServer(place) || !OperatingSystem.IsWindows() ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase;
		var (plain, top) = (PlainPath(path), PlainPath(place));
		return plain.Equals(top, kind) || plain.StartsWith(top + "/", kind);
	}

	/// <summary>Lets the tabs of a file, or of the files in a folder, go on with its new place.</summary>
	private void FollowFile(string from, string to)
	{
		string? Now(string path) => path != "" && Within(path, from) ? to + path[PlainPath(from).Length..] : null;
		foreach (var doc in Docs)
		{
			var moved = false;
			foreach (var member in doc.Level?.AllMembers() ?? [])
				if (Now(member.Path) is { } place)
					(member.Path, moved) = (place, true);
			if (doc.Level is { } level && Now(level.Path) is { } file)
				(level.Path, level.Name, moved) = (file, GoPath.Base(file), true);
			else if (Now(doc.GaniPath) is { } animation)
				(doc.GaniPath, doc.Title, moved) = (animation, (doc.GaniDirty ? "*" : "") + GoPath.Base(animation), true);
			else if (doc.Tileset is { } tileset && Now(tileset.Path) is { } sheet)
				(tileset.Path, doc.Title, moved) = (sheet, (tileset.Dirty ? "*" : "") + GoPath.Base(sheet), true);
			else if (doc.Package is { } package && Now(package.Path) is { } apu)
				(package.Path, doc.Title, moved) = (apu, (package.Dirty ? "*" : "") + GoPath.Base(apu), true);
			else if (Now(doc.PicturePath) is { } picture)
				(doc.PicturePath, doc.Title) = (picture, GoPath.Base(picture));
			else if (doc.Script is { } script && Now(script.Path) is { } text)
				(script.Path, doc.Title, moved) = (text, (script.Dirty ? "*" : "") + GoPath.Base(text), true);
			if (moved)
				Remember(doc);
		}
		SyncDocTitles();
	}

	private void DownloadFiles(IReadOnlyList<ExplorerNode> files) => Fire(async () =>
	{
		if (files.Count > 1)
		{
			if (await Host.PickFolderAsync().ConfigureAwait(true) is { Length: > 0 } folder)
				CopyFiles([.. files.Select(file => Incoming(file.Path))], folder);
			return;
		}
		ShowTransfers(ServerAt(files[0].Path));
		_status = "Downloading " + files[0].Label;
		var data = await Storage.ReadAsync(files[0].Path).ConfigureAwait(true) ?? throw new IOException(files[0].Label + " does not exist any more.");
		var saved = await Host.SaveFileAsync(files[0].Label, data).ConfigureAwait(true);
		_status = saved is null ? "" : "Saved " + saved.Name;
	});

	private void UploadInto(ExplorerNode folder) => Fire(async () =>
	{
		var picked = await Host.PickFilesAsync().ConfigureAwait(true);
		if (picked.Count > 0)
			CopyFiles([.. picked.Select(file => new IncomingFile(file.Name, file.Path, _ => Task.FromResult<byte[]?>(file.Content)))], folder.Path);
	});

	private void AskUpload(IReadOnlyList<ExplorerNode> files)
	{
		if (_menuServer is not { } server)
			return;
		AskText("Upload " + NameFiles(files) + " to " + server.Name, "Upload", [("Folder", _uploadFolder)], texts =>
		{
			var folder = texts[0].Replace('\\', '/').Trim('/');
			if (folder == "")
				return "Name a folder of the server, such as levels.";
			Fire(async () =>
			{
				if (!await OpenServer(server.Name).Files.IsFolderAsync(folder).ConfigureAwait(true))
					throw new IOException(folder + " is no folder your account can use on " + server.Name + ".");
				_uploadFolder = folder;
				CopyFiles([.. files.Select(file => Incoming(file.Path))], ServerPath.Of(server.Name, folder));
			});
			return "";
		});
	}

	private string _uploadFolder = "levels";

	private void AskNewFile(ExplorerNode folder) => AskText("New file in " + folder.Label, "Create", [("Name", "new" + ApxFormat.Extension)], texts =>
	{
		var name = texts[0];
		if (WrongName(name) is { Length: > 0 } wrong)
			return wrong;
		if (FileTypes.IsMap(name))
			return "Map Gen makes new maps.";
		if (GoPath.Ext(name) == "")
			return "The name needs an ending such as .apx, .apa or .txt.";
		var path = folder.Path.TrimEnd('/', '\\') + "/" + name;
		Fire(async () =>
		{
			if (await Storage.ExistsAsync(path).ConfigureAwait(true))
				throw new IOException(name + " exists already.");
			await Storage.WriteAsync(path, NewContent(name)).ConfigureAwait(true);
			ReloadFolder(folder.Path);
			OpenStudioFile(path);
		});
		return "";
	});

	private void AskNewFolder(ExplorerNode folder) => AskText("New folder in " + folder.Label, "Create", [("Name", "new folder")], texts =>
	{
		if (WrongName(texts[0]) is { Length: > 0 } wrong)
			return wrong;
		Fire(async () =>
		{
			await _own!.MakeFolderAsync(folder.Path.TrimEnd('/', '\\') + "/" + texts[0]).ConfigureAwait(true);
			ReloadFolder(folder.Path);
			_status = "Made " + texts[0];
		});
		return "";
	});

	private byte[] NewContent(string name)
	{
		if (FileTypes.IsAnimation(name))
		{
			var animation = NewAnimation();
			animation.FormatFor(name);
			return animation.Encode();
		}
		if (!FileTypes.IsLevel(name))
			return "\n"u8.ToArray();
		var level = new LevelDocument(Assets, Art) { Name = name };
		level.FormatFor(name);
		return level.Data();
	}

	private void UpdateLevels(ServerConnection? server, IReadOnlyList<string> levels) => WorkThrough(levels, level => level, "Updating", "Asked the server to update", async (level, _) =>
	{
		if (server is null || !await server.UpdateLevelAsync(level).ConfigureAwait(true))
			throw new IOException(level + " could not be updated.");
	}, server);
}
