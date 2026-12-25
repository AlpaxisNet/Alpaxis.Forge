using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Alpaxis.Forge.Geometry;
using Alpaxis.Forge.Remote.Sync;
using Alpaxis.Forge.UI.Toolkit;

namespace Alpaxis.Forge.UI.App;

public sealed partial class ForgeEditor
{
	/// <summary>A folder of a server that can be chosen for the sync.</summary>
	private sealed class SyncFolder(string path, int depth)
	{
		public string Path { get; } = path;
		public int Depth { get; } = depth;
		public bool Open { get; set; }

		/// <summary>The folders in it; null until the server was asked.</summary>
		public List<SyncFolder>? Below { get; set; }
		public bool Asked { get; set; }
	}

	/// <summary>The window that chooses the folders of a sync.</summary>
	private sealed class SyncFoldersView(SyncView sync)
	{
		public SyncView Sync { get; } = sync;
		public HashSet<string> Chosen { get; } = new(SyncNames.SplitFolders(sync.Now.Settings.FileFolders), StringComparer.Ordinal);
		public List<SyncFolder>? Roots { get; set; }
		public string Note { get; set; } = "Asking the server...";
		public ScrollState Scroll { get; } = new();
	}

	private void OpenSyncFolders(SyncView sync)
	{
		if (ServerNamed(sync.Server) is not { } server)
			return;
		var view = new SyncFoldersView(sync);
		var id = WindowId(server, "syncfolders");
		_floats.RemoveAll(window => window.Id == id);
		OpenFloat(new FloatWindow { Kind = "syncfolders", Id = id, Server = server.Name, Title = () => "Folders to sync", Size = new PointI(360, 380), Least = new PointI(260, 200), Draw = (c, r) => DrawSyncFolders(c, r, view, id) });
		Fire(async () =>
		{
			var roots = await sync.Engine.RequestFileRootsAsync(CancellationToken.None).ConfigureAwait(true);
			view.Roots = [.. (roots ?? []).Select(root => new SyncFolder(root, 0))];
			view.Note = roots is null ? "The server did not send its folders" : roots.Count == 0 ? "Your account may read no folder" : "";
			Host.RequestFrame();
		});
	}

	private void LoadSyncFolder(SyncFoldersView view, SyncFolder folder) => Fire(async () =>
	{
		if (folder.Asked)
			return;
		folder.Asked = true;
		var below = await view.Sync.Engine.ListSubfoldersAsync(folder.Path, CancellationToken.None).ConfigureAwait(true);
		folder.Below = below is null ? null : [.. below.Select(path => new SyncFolder(path, folder.Depth + 1))];
		folder.Asked = below is not null;
		if (below is null)
			(folder.Open, view.Note) = (false, "The server did not answer for " + folder.Path);
		Host.RequestFrame();
	});

	private void DrawSyncFolders(UiContext c, RectI r, SyncFoldersView view, string id)
	{
		var gap = c.Dp(8);
		var foot = RectI.From(r.Min.X + gap, r.Max.Y - c.Dp(33), r.Max.X - gap, r.Max.Y - c.Dp(7));
		var list = RectI.From(r.Min.X + gap, r.Min.Y + gap, r.Max.X - gap, foot.Min.Y - c.Dp(7));
		c.Fill(list, c.Th.InputBg);
		c.Stroke(list, 1, c.Th.InputBorder);
		var rows = new List<SyncFolder>();
		void Add(SyncFolder folder)
		{
			rows.Add(folder);
			if (folder.Open)
				folder.Below?.ForEach(Add);
		}
		view.Roots?.ForEach(Add);
		var (height, inside) = (c.Dp(22), list.Inset(1));
		view.Scroll.Offset = Clamp(view.Scroll.Offset + Area(id + ".list").UpdateScroll(c.Frame, inside), 0, Math.Max(0, rows.Count * height - inside.Dy));
		c.WithClip(inside, () =>
		{
			for (var index = view.Scroll.Offset / height; index < rows.Count && index * height - view.Scroll.Offset < inside.Dy; index++)
				DrawSyncFolder(c, inside, RectI.From(inside.Min.X, inside.Min.Y + index * height - view.Scroll.Offset, inside.Max.X - c.BarWidth, inside.Min.Y + (index + 1) * height - view.Scroll.Offset), view, rows[index]);
		});
		ScrollBar(c, id + ".bar", inside, view.Scroll, rows.Count * height);
		if (rows.Count == 0)
			c.TextMid(inside, view.Note, c.Metrics.BodySize, c.Th.TextDim, TextAlign.Center);
		var use = RectI.From(foot.Max.X - c.Dp(84), foot.Min.Y, foot.Max.X, foot.Max.Y);
		c.MarkRect("syncfolders.use", use);
		OneLine(c, RectI.From(foot.Min.X, foot.Min.Y, use.Min.X - gap, foot.Max.Y), rows.Count > 0 && view.Note != "" ? view.Note : view.Chosen.Count == 0 ? "None ticked: all folders" : view.Chosen.Count == 1 ? "1 folder" : view.Chosen.Count + " folders", c.Metrics.SmallSize, c.Th.TextDim);
		if (!c.Button(Bs(id + ".use"), use, "Use These", new ButtonOptions { Kind = ButtonKind.Dialog, Bold = true, Disabled = view.Roots is null }))
			return;
		ChangeSync(view.Sync, settings => settings with { FileFolders = SyncNames.JoinFolders(view.Chosen.Order(StringComparer.Ordinal)) });
		if (_floats.Find(window => window.Id == id) is { } window)
			CloseFloat(c, window);
	}

	private void DrawSyncFolder(UiContext c, RectI list, RectI row, SyncFoldersView view, SyncFolder folder)
	{
		var id = "syncfolder:" + view.Sync.Server + ":" + folder.Path;
		var info = Area(id).Update(c.Frame, row.Intersect(list), PointerCursor.Pointer);
		c.MarkRect("syncfolder:" + folder.Path, row);
		if (info.Hover)
			c.Fill(row, c.Th.PanelRaised);
		var x = row.Min.X + c.Dp(6) + folder.Depth * c.Dp(16);
		var arrow = RectI.From(x, row.Min.Y, x + c.Dp(18), row.Max.Y);
		if (folder.Below is null || folder.Below.Count > 0)
			DrawFolderArrow(c, x + c.Dp(3), row.Min.Y + row.Dy / 2.0, folder.Open);
		c.MarkRect("syncfolder.open:" + folder.Path, arrow);
		var box = RectI.From(arrow.Max.X + c.Dp(2), row.Min.Y, arrow.Max.X + c.Dp(18), row.Max.Y);
		var within = view.Chosen.Any(chosen => folder.Path.StartsWith(chosen + "/", StringComparison.Ordinal));
		var ticked = within || view.Chosen.Contains(folder.Path);
		var pressed = c.Checkbox(Bs(id + ".on"), box, "", ticked) != ticked;
		OneLine(c, RectI.From(box.Max.X + c.Dp(6), row.Min.Y, row.Max.X - 4, row.Max.Y), folder.Depth == 0 ? folder.Path : SyncNames.NameOf(folder.Path), c.Metrics.BodySize, c.Th.Text);
		if (!info.Clicked && !pressed)
			return;
		if (!pressed && (info.Position + row.Min).X < arrow.Max.X)
		{
			folder.Open = !folder.Open;
			if (folder.Open)
				LoadSyncFolder(view, folder);
		}
		else if (!within && !view.Chosen.Remove(folder.Path))
		{
			view.Chosen.Add(folder.Path);
		}
	}
}
