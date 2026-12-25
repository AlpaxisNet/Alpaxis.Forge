using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Alpaxis.Forge.Geometry;
using Alpaxis.Forge.Remote;
using Alpaxis.Forge.Text;
using Alpaxis.Forge.UI.Toolkit;

namespace Alpaxis.Forge.UI.App;

public sealed partial class ForgeEditor
{
	/// <summary>The files a server misses, as its window shows them.</summary>
	private sealed class MissingView
	{
		public List<MissingCopy>? Files { get; set; }
		public InputState Folder { get; } = new();

		/// <summary>The folder that was searched.</summary>
		public string Root { get; set; } = "";
		public ScrollState Scroll { get; } = new();
		public string Note { get; set; } = "";
		public CancellationTokenSource? Stop { get; set; }
	}

	private readonly Dictionary<string, MissingView> _missing = new(StringComparer.OrdinalIgnoreCase);

	/// <summary>Opens the window with the files a server misses and asks for them.</summary>
	private void OpenMissing(ServerConnection server)
	{
		if (!_missing.TryGetValue(server.Name, out var view))
			(_missing[server.Name] = view = new MissingView()).Folder.SetText(Assets.Workspace);
		OpenFloat(new FloatWindow
		{
			Kind = "missing", Id = WindowId(server, "missing"), Server = server.Name, Title = () => _servers.Count > 1 ? "Missing Files - " + server.Name : "Missing Files", Size = new PointI(620, 420), Least = new PointI(400, 220),
			Draw = (c, r) => DrawMissing(c, r, view, server.Name),
		});
		if (view.Files is null && view.Stop is null)
			WorkOnMissing(view, cancel => AskMissing(view, server, cancel));
	}

	/// <summary>Does one thing at a time in the window; Stop ends it.</summary>
	private void WorkOnMissing(MissingView view, Func<CancellationToken, Task> work) => Fire(async () =>
	{
		if (view.Stop is not null)
			return;
		using var stop = view.Stop = new CancellationTokenSource();
		try
		{
			await work(stop.Token).ConfigureAwait(true);
		}
		catch (OperationCanceledException)
		{
			view.Note = "Stopped";
		}
		catch (Exception failure) when (failure is IOException or UnauthorizedAccessException or TimeoutException)
		{
			view.Note = failure.Message;
		}
		finally
		{
			view.Stop = null;
			Host.RequestFrame();
		}
	});

	private async Task AskMissing(MissingView view, ServerConnection server, CancellationToken cancel)
	{
		RefuseWhileSyncing(server);
		(view.Note, view.Files, view.Scroll.Offset) = ("Asking the server...", null, 0);
		var files = await server.FindMissingAsync(note =>
		{
			view.Note = note;
			Host.RequestFrame();
		}, cancel).ConfigureAwait(true);
		view.Files = [.. files.Select(file => new MissingCopy { File = file })];
		await FindCopies(view, server, cancel).ConfigureAwait(true);
	}

	/// <summary>Looks for the files in the folder that is entered and chooses those that can be uploaded.</summary>
	private static async Task FindCopies(MissingView view, ServerConnection server, CancellationToken cancel)
	{
		var folder = view.Folder.Text.Trim();
		var there = Path.IsPathFullyQualified(folder) && Directory.Exists(folder);
		(view.Note, view.Root) = (there ? "Searching the folder..." : "", folder);
		var files = view.Files!;
		var found = there && files.Count > 0 ? await MissingCopy.SearchAsync(folder, files.Select(file => file.File), cancel).ConfigureAwait(true) : null;
		var may = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
		foreach (var file in files.Where(file => !file.Done))
		{
			file.Found = found is null ? [] : MissingCopy.Order(file.File.Kind, folder, found[file.File.Name]);
			if (file.Place != "" && !may.ContainsKey(file.Place))
				may[file.Place] = await server.Files.MayWriteAsync(file.Place, cancel).ConfigureAwait(true);
			file.Problem = file.Place == "" ? "The folder config of the server has no folder for it"
				: !may[file.Place] ? "Your account may not write " + file.Place
				: !there ? "Choose the folder that has it"
				: file.Found.Count == 0 ? "Not in the folder" : WrongSize(file.Found[0], server);
			file.Blocked = !(file.Chosen = file.Problem == "");
		}
		view.Note = files.Count == 0 ? "Nothing is missing" : string.Create(CultureInfo.InvariantCulture, $"{files.Count} missing, {files.Count(file => file.Found.Count > 0)} found here");
	}

	private static string WrongSize(string path, ServerConnection server)
	{
		var (size, most) = (new FileInfo(path).Length, server.Tools.Session.MaxUploadFileSize);
		return size == 0 ? "The file is empty" : most > 0 && size > most ? "The file is larger than the server allows" : "";
	}

	private void RefuseWhileSyncing(ServerConnection server)
	{
		if (SyncsFiles(server.Name))
			throw new IOException("The files are being synchronised. Stop the sync first.");
	}

	private async Task UploadMissing(MissingView view, ServerConnection server, CancellationToken cancel)
	{
		RefuseWhileSyncing(server);
		var files = view.Files!.Where(file => file.Chosen && file.Ready).ToList();
		var sent = new List<string>();
		try
		{
			foreach (var file in files)
			{
				cancel.ThrowIfCancellationRequested();
				view.Note = string.Create(CultureInfo.InvariantCulture, $"Uploading {file.File.Name} ({files.IndexOf(file) + 1} of {files.Count})");
				Host.RequestFrame();
				try
				{
					var data = await File.ReadAllBytesAsync(file.Found[0], cancel).ConfigureAwait(true);
					await server.Files.UploadAsync(file.Place, data, cancel).ConfigureAwait(true);
					(file.Done, file.Problem, file.Chosen) = (true, "", false);
					sent.Add(FolderOf(ServerPath.Of(server.Name, file.Place)));
				}
				catch (Exception failure) when (failure is IOException or UnauthorizedAccessException or TimeoutException && server.IsOpen)
				{
					(file.Problem, file.Chosen) = (failure.Message, false);
				}
			}
			view.Note = string.Create(CultureInfo.InvariantCulture, $"Uploaded {files.Count(file => file.Done)} of {files.Count} files");
		}
		finally
		{
			foreach (var folder in server.IsOpen ? sent.Distinct() : [])
				ReloadFolder(folder);
		}
	}

	private void DrawMissing(UiContext c, RectI r, MissingView view, string name)
	{
		var (gap, busy, server) = (c.Dp(8), view.Stop is not null, ServerNamed(name) is { IsOpen: true } open ? open : null);
		var top = RectI.From(r.Min.X + gap, r.Min.Y + gap, r.Max.X - gap, r.Min.Y + gap + c.Dp(26));
		var choose = RectI.From(top.Max.X - c.Dp(84), top.Min.Y, top.Max.X, top.Max.Y);
		var folder = RectI.From(top.Min.X + c.Dp(64), top.Min.Y, choose.Min.X - c.Dp(6), top.Max.Y);
		c.TextMid(top, "Search in", c.Metrics.BodySize, c.Th.Text, TextAlign.Start);
		c.MarkRect("missing.folder", folder);
		c.MarkRect("missing.choose", choose);
		void Search()
		{
			if (view.Files is not null && server is not null)
				WorkOnMissing(view, cancel => FindCopies(view, server, cancel));
		}
		c.Input(view.Folder, folder, "", "A folder of this computer");
		if (view.Folder.Submitted)
		{
			view.Folder.Submitted = false;
			Search();
		}
		if (c.Button(Bs("missing.choose:" + name), choose, "Choose...", new ButtonOptions { Kind = ButtonKind.Dialog, Disabled = busy }))
			Fire(async () =>
			{
				if (await Host.PickFolderAsync().ConfigureAwait(true) is not { } picked)
					return;
				view.Folder.SetText(picked);
				Search();
			});
		var foot = RectI.From(r.Min.X + gap, r.Max.Y - c.Dp(33), r.Max.X - gap, r.Max.Y - c.Dp(7));
		var list = RectI.From(r.Min.X + gap, top.Max.Y + gap, r.Max.X - gap, foot.Min.Y - c.Dp(7));
		c.Fill(list, c.Th.InputBg);
		c.Stroke(list, 1, c.Th.InputBorder);
		var files = view.Files ?? [];
		DrawMissingRows(c, list.Inset(1), view, files, name, busy);
		var chosen = files.Count(file => file.Chosen && file.Ready);
		var go = RectI.From(foot.Max.X - c.Dp(112), foot.Min.Y, foot.Max.X, foot.Max.Y);
		var again = RectI.From(go.Min.X - c.Dp(106), foot.Min.Y, go.Min.X - c.Dp(6), foot.Max.Y);
		c.MarkRect("missing.go", go);
		c.MarkRect("missing.again", again);
		if (busy)
		{
			if (c.Button(Bs("missing.stop:" + name), go, "Stop", new ButtonOptions { Kind = ButtonKind.Dialog, Disabled = view.Stop!.IsCancellationRequested }))
				view.Stop!.Cancel();
		}
		else if (c.Button(Bs("missing.go:" + name), go, chosen == 0 ? "Upload" : string.Create(CultureInfo.InvariantCulture, $"Upload {chosen}"), new ButtonOptions { Kind = ButtonKind.Dialog, Bold = true, Disabled = chosen == 0 || server is null }))
			WorkOnMissing(view, cancel => UploadMissing(view, server!, cancel));
		if (c.Button(Bs("missing.again:" + name), again, "Search Again", new ButtonOptions { Kind = ButtonKind.Dialog, Disabled = busy || server is null }))
			WorkOnMissing(view, cancel => AskMissing(view, server!, cancel));
		var ready = files.Where(file => file.Ready).ToList();
		var all = RectI.From(foot.Min.X + c.Dp(6), foot.Min.Y, foot.Min.X + c.Dp(46), foot.Max.Y);
		if (ready.Count > 0 && !busy && ready.TrueForAll(file => file.Chosen) is var each && c.Checkbox(Bs("missing.all:" + name), all, "All", each) != each)
			ready.ForEach(file => file.Chosen = !each);
		OneLine(c, RectI.From(ready.Count > 0 && !busy ? all.Max.X + gap : foot.Min.X, foot.Min.Y, again.Min.X - gap, foot.Max.Y), view.Note, c.Metrics.SmallSize, c.Th.TextDim);
	}

	private void DrawMissingRows(UiContext c, RectI list, MissingView view, List<MissingCopy> files, string server, bool busy)
	{
		var height = c.Dp(38);
		view.Scroll.Offset = Clamp(view.Scroll.Offset + Area("missing.scroll:" + server).UpdateScroll(c.Frame, list), 0, Math.Max(0, files.Count * height - list.Dy));
		c.WithClip(list, () =>
		{
			for (var index = view.Scroll.Offset / height; index < files.Count && index * height - view.Scroll.Offset < list.Dy; index++)
			{
				var file = files[index];
				var id = "missing:" + server + ":" + index.ToString(CultureInfo.InvariantCulture);
				var row = RectI.From(list.Min.X, list.Min.Y + index * height - view.Scroll.Offset, list.Max.X - c.BarWidth, list.Min.Y + (index + 1) * height - view.Scroll.Offset);
				var info = Area(id).Update(c.Frame, row.Intersect(list), PointerCursor.Pointer);
				c.MarkRect("missing:" + file.File.Name, row);
				if (info.Hover)
					c.Fill(row, c.Th.PanelRaised);
				var left = row.Min.X + c.Dp(30);
				if (file.Ready)
					c.Checkbox(Bs(id + ".on"), RectI.From(row.Min.X + c.Dp(8), row.Min.Y, row.Min.X + c.Dp(24), row.Max.Y), "", file.Chosen);
				if (info.Clicked && file.Ready && !busy)
					file.Chosen = !file.Chosen;
				if (info.RightClick && !busy)
					OpenMissingMenu(c, view, file, server, info.Position);
				var half = RectI.From(left, row.Min.Y + c.Dp(3), row.Max.X - c.Dp(8), row.Min.Y + c.Dp(20));
				var wide = Math.Min(half.Dx / 2, c.Measure(file.File.Folder, c.Metrics.SmallSize, c.Metrics.FontName, 1 << 20, TextAlign.Start).X + 2);
				OneLine(c, RectI.From(half.Min.X, half.Min.Y, half.Max.X - wide - c.Dp(8), half.Max.Y), file.File.Name, c.Metrics.BodySize, c.Th.Text);
				OneLine(c, RectI.From(half.Max.X - wide, half.Min.Y, half.Max.X, half.Max.Y), file.File.Folder, c.Metrics.SmallSize, c.Th.TextDim);
				var under = RectI.From(left, half.Max.Y, half.Max.X, row.Max.Y - c.Dp(3));
				var state = file.Done ? "Uploaded" : file.Problem != "" ? file.Problem : Path.GetRelativePath(view.Root, file.Found[0]) + (file.Found.Count > 1 ? string.Create(CultureInfo.InvariantCulture, $" (1 of {file.Found.Count})") : "");
				OneLine(c, under, state + (file.File.UsedBy == "" ? "" : "  -  used by " + file.File.UsedBy), c.Metrics.SmallSize, file.Done ? c.Th.Accent : file.Problem != "" && file.Found.Count > 0 ? c.Th.Error : c.Th.TextDim);
			}
		});
		ScrollBar(c, "missing.bar:" + server, list, view.Scroll, files.Count * height);
	}

	/// <summary>Offers the other files with the name of a missing one.</summary>
	private void OpenMissingMenu(UiContext c, MissingView view, MissingCopy file, string server, PointI at)
	{
		_explorerItems.Clear();
		foreach (var path in file.Done ? [] : file.Found.Skip(1).Take(12))
			AddItem("Use " + Path.GetRelativePath(view.Root, path), () =>
			{
				file.Found = [path, .. file.Found.Where(other => other != path)];
				if (ServerNamed(server) is { } open)
					file.Problem = WrongSize(path, open);
				file.Blocked = !(file.Chosen = file.Problem == "");
			});
		if (_explorerItems.Count > 0)
			AddLine();
		AddItem("Copy Name", () => CopyOut(file.File.Name));
		if (file.File.UsedBy != "")
			AddItem("Copy Where It Is Used", () => CopyOut(file.File.UsedBy));
		if (file.Found.Count > 0)
			AddItem("Show in Folder", () => Host.OpenFolder(FolderOf(file.Found[0])));
		ShowItems(c, at);
	}
}
