using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using Alpaxis.Forge.Geometry;
using Alpaxis.Forge.Remote;
using Alpaxis.Forge.Text;
using Alpaxis.Forge.UI.Toolkit;

namespace Alpaxis.Forge.UI.App;

public sealed partial class ForgeEditor
{
	private const int ThumbnailSize = 256, KeptThumbnails = 400, ThumbnailsAtOnce = 4;

	private readonly Dictionary<string, ThumbnailView> _thumbnails = new(StringComparer.Ordinal);

	/// <summary>What a window with the small pictures of a folder shows.</summary>
	private sealed class ThumbnailView(string id, ExplorerNode folder)
	{
		public string Id { get; } = id;
		public ExplorerNode Folder { get; set; } = folder;
		public ExplorerNode? Picked { get; set; }
		public ScrollState Scroll { get; } = new();
		public InputState Filter { get; } = new();
		public Dictionary<ExplorerNode, PeekedPicture> Known { get; } = [];
		public HashSet<ExplorerNode> Reading { get; } = [];
		public List<ExplorerNode> Shown { get; } = [];
	}

	/// <summary>Opens a window that shows a folder with a small picture of each file that is one.</summary>
	private void OpenThumbnails(ExplorerNode folder)
	{
		var id = "thumbnails:" + folder.Path;
		if (_floats.Find(window => window.Id == id) is { } known)
		{
			if (_thumbnails[id].Folder != folder)
				ShowThumbnailsOf(_thumbnails[id], folder);
			OpenFloat(known);
			return;
		}
		var view = _thumbnails[id] = new ThumbnailView(id, folder);
		var server = ServerPath.TryParse(folder.Path, out var name, out _) ? name : "";
		if (folder.Children is null)
			LoadNode(folder);
		OpenFloat(new FloatWindow
		{
			Kind = "thumbnails", Id = id, Server = server, Size = new PointI(640, 460), Least = new PointI(280, 220), Field = view.Filter,
			Title = () => (PlaceOf(view.Folder.Path).TrimEnd('/', '\\') is { Length: > 0 } place ? place : view.Folder.Label) + (server != "" && _servers.Count > 1 ? " - " + server : ""),
			Draw = (c, r) => DrawThumbnails(c, r, view), Closed = () => _thumbnails.Remove(id),
		});
	}

	private void ShowThumbnailsOf(ThumbnailView view, ExplorerNode folder)
	{
		(view.Folder, view.Picked, view.Scroll.Offset) = (folder, null, 0);
		view.Known.Clear();
		view.Filter.SetText("");
		LoadNode(folder);
	}

	private void DrawThumbnails(UiContext c, RectI r, ThumbnailView view)
	{
		var (gap, high) = (c.Dp(6), c.Dp(24));
		var up = RectI.From(r.Min.X + gap, r.Min.Y + gap, r.Min.X + gap + high, r.Min.Y + gap + high);
		var again = RectI.From(r.Max.X - gap - c.Dp(70), up.Min.Y, r.Max.X - gap, up.Max.Y);
		var search = RectI.From(up.Max.X + c.Dp(4), up.Min.Y, again.Min.X - c.Dp(4), up.Max.Y);
		c.MarkRect("thumbnails.up", up);
		c.MarkRect("thumbnails.refresh", again);
		c.MarkRect("thumbnails.search", search);
		var above = view.Folder.Parent is { Kind: NodeKind.Folder } parent ? parent : null;
		if (c.Button(Bs("up:" + view.Id), up, "", new ButtonOptions { Kind = ButtonKind.Toolbar, Icon = Icon("chevron-up", c.Th.Text), IconSize = 12, Tooltip = "Up", Disabled = above is null }) && above is not null)
			ShowThumbnailsOf(view, above);
		if (c.Button(Bs("refresh:" + view.Id), again, "Refresh", new ButtonOptions { Kind = ButtonKind.Toolbar }))
		{
			view.Known.Clear();
			LoadNode(view.Folder);
		}
		var filter = c.Input(view.Filter, search, "", "Search").Text.Trim();
		var nodes = (view.Folder.Children ?? []).Where(node => node.Label.Contains(filter, StringComparison.OrdinalIgnoreCase)).ToList();
		var area = RectI.From(r.Min.X + gap, up.Max.Y + gap, r.Max.X - gap, r.Max.Y - gap);
		if (nodes.Count == 0)
			c.TextMid(area, view.Folder.Loading ? "Loading..." : filter != "" ? "Nothing found" : "The folder is empty", c.Metrics.BodySize, c.Th.TextDim, TextAlign.Center);
		var room = area.Dx - c.BarWidth - c.Dp(4);
		var columns = Math.Max(1, room / c.Dp(112));
		var (wide, tall) = (room / columns, c.Dp(118));
		var height = (nodes.Count + columns - 1) / columns * tall;
		if (LeavesSearch(view.Filter) && nodes.Count > 0)
		{
			(view.Picked, view.Scroll.Offset) = (nodes[0], 0);
			c.Frame.Focus(view);
		}
		view.Scroll.Offset += Area("scroll:" + view.Id).UpdateScroll(c.Frame, area);
		view.Scroll.Clamp(height - area.Dy);
		view.Shown.Clear();
		var opened = HandleThumbnailKeys(c, view, nodes, columns, area, tall);
		c.WithClip(area, () =>
		{
			for (var index = view.Scroll.Offset / tall * columns; index < nodes.Count; index++)
			{
				var corner = new PointI(area.Min.X + index % columns * wide, area.Min.Y + index / columns * tall - view.Scroll.Offset);
				if (corner.Y >= area.Max.Y)
					break;
				var (node, cell) = (nodes[index], RectI.From(corner.X, corner.Y, corner.X + wide - c.Dp(4), corner.Y + tall - c.Dp(4)));
				var place = cell.Intersect(area);
				var info = Area(string.Create(CultureInfo.InvariantCulture, $"{index % (columns * (area.Dy / tall + 2))}:{view.Id}")).Update(c.Frame, place, PointerCursor.Pointer);
				c.MarkRect("thumbnail:" + node.Label, cell);
				if (IsPicture(node))
					view.Shown.Add(node);
				DrawThumbnail(c, cell, view, node, info.Hover);
				if (info.Hover)
					HoverPicture(c, node, info.Position + place.Min);
				if (info.Started || info.RightClick)
				{
					view.Picked = node;
					c.Frame.Focus(view);
				}
				if (info.RightClick)
				{
					FillThumbnailMenu(node);
					ShowItems(c, info.Position + place.Min);
				}
				if (info.Double && info.Started)
					opened = node;
			}
		});
		ScrollBar(c, "bar:" + view.Id, area, view.Scroll, height);
		ReadThumbnails(view);
		if (opened is { Kind: NodeKind.Folder })
			ShowThumbnailsOf(view, opened);
		else if (opened is not null)
			OpenNode(opened);
	}

	private void FillThumbnailMenu(ExplorerNode node)
	{
		_explorerItems.Clear();
		_menuServer = ServerAt(node.Path) ?? Server;
		if (node.Kind == NodeKind.File)
			AddFileItems([node], AddItem, AddLine);
		else
			AddFolderItems(node, AddItem, AddLine);
	}

	/// <summary>Does what the keys say while the pictures have them; gives the file or folder to open.</summary>
	private ExplorerNode? HandleThumbnailKeys(UiContext c, ThumbnailView view, List<ExplorerNode> nodes, int columns, RectI area, int tall)
	{
		if (AnyDialogOpen())
			return null;
		ExplorerNode? opened = null;
		foreach (var key in c.Frame.Keys.TakeKeys(view))
		{
			var at = view.Picked is { } picked ? nodes.IndexOf(picked) : -1;
			var page = Math.Max(1, area.Dy / tall) * columns;
			int? to = !key.Pressed || nodes.Count == 0 ? null : key.Name switch
			{
				KeyNames.LeftArrow => at - 1,
				KeyNames.RightArrow => at + 1,
				KeyNames.UpArrow => at < columns ? at : at - columns,
				KeyNames.DownArrow => at < 0 ? 0 : at + columns < nodes.Count ? at + columns : at,
				KeyNames.PageUp => at - page,
				KeyNames.PageDown => at + page,
				KeyNames.Home => 0,
				KeyNames.End => nodes.Count - 1,
				_ => null,
			};
			if (to is { } next)
			{
				next = Clamp(next, 0, nodes.Count - 1);
				view.Picked = nodes[next];
				view.Scroll.Offset = Math.Max(Math.Min(view.Scroll.Offset, next / columns * tall), (next / columns + 1) * tall - area.Dy);
			}
			else if (!key.Pressed || !ThumbnailKey(c, key, view, at < 0 ? null : view.Picked, ref opened))
			{
				HandlePlayKey(key);
			}
			c.Invalidate();
		}
		SearchTyped(c, view, view.Filter);
		return opened;
	}

	private bool ThumbnailKey(UiContext c, KeyEventData key, ThumbnailView view, ExplorerNode? node, ref ExplorerNode? opened)
	{
		var word = (key.Name, (key.Modifiers & (KeyModifiers.Ctrl | KeyModifiers.Alt)) == KeyModifiers.Ctrl) switch
		{
			("C", true) => "Copy",
			("X", true) => "Cut",
			("V", true) => "Paste",
			(KeyNames.DeleteForward, false) => "Delete",
			("F2", false) => "Rename",
			_ => "",
		};
		if (word != "" && node is not null)
		{
			FillThumbnailMenu(node);
			return RunItem(c, word) || !IsForEditor(key);
		}
		switch (key.Name)
		{
			case KeyNames.Return or KeyNames.Enter:
				opened = node;
				return true;
			case KeyNames.DeleteBackward when view.Folder.Parent is { Kind: NodeKind.Folder } above:
				ShowThumbnailsOf(view, above);
				return true;
			case "F5":
				view.Known.Clear();
				LoadNode(view.Folder);
				return true;
			case KeyNames.Escape:
				view.Filter.SetText("");
				return true;
			default:
				return !IsForEditor(key);
		}
	}

	private void DrawThumbnail(UiContext c, RectI cell, ThumbnailView view, ExplorerNode node, bool hover)
	{
		if (view.Picked == node || hover)
			c.Fill(cell, view.Picked == node ? c.Th.SelectionBg : c.Th.PanelRaised);
		var foot = RectI.From(cell.Min.X + c.Dp(4), cell.Max.Y - c.Dp(20), cell.Max.X - c.Dp(4), cell.Max.Y);
		var box = RectI.From(cell.Min.X + c.Dp(4), cell.Min.Y + c.Dp(4), cell.Max.X - c.Dp(4), foot.Min.Y);
		var middle = new PointI((box.Min.X + box.Max.X) / 2, (box.Min.Y + box.Max.Y) / 2);
		if (view.Known.GetValueOrDefault(node)?.Image is { } image)
		{
			var scale = Math.Min(1, Math.Min(box.Dx / (double)image.Width, box.Dy / (double)image.Height));
			var (width, height) = (Math.Max(1, (int)(image.Width * scale)), Math.Max(1, (int)(image.Height * scale)));
			c.MarkRect("thumbnail.picture:" + node.Label, box);
			c.DrawImage(image, RectI.From(middle.X - width / 2, middle.Y - height / 2, middle.X - width / 2 + width, middle.Y - height / 2 + height), scale >= 1);
		}
		else
		{
			var half = c.Dp(18);
			c.DrawIconSmooth(NodeIcon(node, c.Th), RectI.From(middle.X - half, middle.Y - half, middle.X + half, middle.Y + half));
		}
		var text = c.Measure(node.Label, c.Metrics.SmallSize, c.Metrics.FontName, 1 << 20, TextAlign.Start).X;
		OneLine(c, text < foot.Dx ? RectI.From(foot.Min.X + (foot.Dx - text) / 2, foot.Min.Y, foot.Max.X, foot.Max.Y) : foot, node.Label, c.Metrics.SmallSize, c.Th.Text);
	}

	private static bool IsPicture(ExplorerNode node) => node.Kind == NodeKind.File && PictureTypes.Contains(GoPath.Ext(node.Label).ToLowerInvariant());

	/// <summary>Reads the pictures that are in view, a few at a time.</summary>
	private void ReadThumbnails(ThumbnailView view)
	{
		if (ServerPath.IsServer(view.Folder.Path) && ServerAt(view.Folder.Path) is not { IsOpen: true })
			return;
		foreach (var node in view.Shown.Where(node => !view.Known.ContainsKey(node)))
			if (view.Reading.Count >= ThumbnailsAtOnce)
				return;
			else if (view.Reading.Add(node))
				_ = ReadThumbnailAsync(view, node);
		if (view.Known.Count > KeptThumbnails)
			foreach (var node in view.Known.Where(entry => !view.Shown.Contains(entry.Key)).OrderBy(entry => entry.Value.At).Take(view.Known.Count - KeptThumbnails).Select(entry => entry.Key).ToList())
				view.Known.Remove(node);
	}

	private async Task ReadThumbnailAsync(ThumbnailView view, ExplorerNode node)
	{
		var stamp = ServerPath.IsServer(node.Path) ? default : StampOf(node.Path);
		var known = new PeekedPicture(DateTime.UtcNow, null, default);
		try
		{
			known = await ReadPictureAsync(node.Path, ThumbnailSize, ThumbnailSize).ConfigureAwait(true);
		}
		finally
		{
			view.Reading.Remove(node);
			if (view.Folder.Children?.Contains(node) == true && (known.Image is not null || !ServerPath.IsServer(node.Path) || ServerAt(node.Path) is { IsOpen: true }))
				view.Known[node] = known with { Stamp = stamp };
			Host.RequestFrame();
		}
	}

	/// <summary>Reads the pictures in view again whose files changed on this computer.</summary>
	private void PollThumbnails()
	{
		foreach (var view in _thumbnails.Values)
			foreach (var node in view.Shown.Where(node => !ServerPath.IsServer(node.Path) && view.Known.TryGetValue(node, out var known) && StampOf(node.Path) != known.Stamp).ToList())
			{
				view.Known.Remove(node);
				Host.RequestFrame();
			}
	}
}
