using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using Alpaxis.Forge.Formats;
using Alpaxis.Forge.Geometry;
using Alpaxis.Forge.Imaging;
using Alpaxis.Forge.Levels;
using Alpaxis.Forge.Protocol.Session;
using Alpaxis.Forge.Remote;
using Alpaxis.Forge.Remote.Sync;
using Alpaxis.Forge.Text;
using Alpaxis.Forge.Theme;
using Alpaxis.Forge.UI.Toolkit;

namespace Alpaxis.Forge.UI.App;

public sealed partial class ForgeEditor
{
	private enum NodeKind
	{
		Folder,
		File,
		Group,
		Script,
		Player,
		Elsewhere,
		Channel,
		Text,
		Action,
	}

	private sealed class ExplorerNode
	{
		public required NodeKind Kind { get; init; }
		public required string Label { get; init; }
		public string Id { get; init; } = "";
		public string Path { get; init; } = "";
		public string Note { get; set; } = "";
		public ServerScript? Script { get; init; }
		public Action? Act { get; init; }
		public ExplorerNode? Parent { get; init; }
		public RcPlayer? Player { get; set; }
		public Conversation? Talk { get; set; }
		public bool Open { get; set; }
		public bool Loading { get; set; }
		public bool Again { get; set; }
		public List<ExplorerNode>? Children { get; set; }
		public bool HasChildren => Kind is NodeKind.Folder or NodeKind.Group or NodeKind.Elsewhere;
	}

	private void RefreshExplorerRoots()
	{
		if (Tree.Folder != Assets.Workspace || Tree.Roots.Count == 0)
		{
			Tree.Folder = Assets.Workspace;
			Tree.Roots.Clear();
			if (ListedServer is { } connected)
			{
				var files = new ExplorerNode { Kind = NodeKind.Folder, Label = "Server Files", Id = "files", Path = ServerPath.Of(connected.Name, "") };
				Tree.Roots.Add(files);
				foreach (var name in new[] { "Weapons", "Classes", "NPCs", "Staff", "Players", "Servers", "Channels", "Configuration" })
					Tree.Roots.Add(Tree.Groups[name] = new ExplorerNode { Kind = NodeKind.Group, Label = name, Id = name, Children = [], Open = Tree.Groups.TryGetValue(name, out var before) && before.Open });
			}
			var own = ListedServer is not null ? null : Tree.Folder == ""
				? new ExplorerNode { Kind = NodeKind.Action, Label = "Choose your working folder...", Id = "choose", Act = ChooseWorkingDirectory }
				: new ExplorerNode { Kind = NodeKind.Folder, Label = GoPath.Base(Tree.Folder), Id = "own", Path = Tree.Folder };
			if (own is not null)
				Tree.Roots.Add(own);
			if (own is { Kind: NodeKind.Folder })
				ToggleNode(own);
			(Tree.Stale, Tree.Synced) = (true, null);
		}
		ListSynced();
		if (!Tree.Stale || ListedServer is not { } server)
			return;
		Tree.Stale = false;
		foreach (var (name, kind) in new[] { ("Weapons", ScriptKind.Weapon), ("Classes", ScriptKind.Class), ("NPCs", ScriptKind.Npc) })
			Tree.Groups[name].Children = Keep(Tree.Groups[name], server.Scripts(kind).Select(script => new ExplorerNode { Kind = NodeKind.Script, Label = NameOf(script), Id = name + ":" + script.Id.ToString(CultureInfo.InvariantCulture) + ":" + script.Name, Script = script }));
		var players = PlayerNodes(server).ToLookup(node => node.Player is { Level: "" });
		Tree.Groups["Staff"].Children = Keep(Tree.Groups["Staff"], players[true]);
		Tree.Groups["Players"].Children = Keep(Tree.Groups["Players"], players[false]);
		var elsewhere = Tree.Groups["Servers"].Children = Keep(Tree.Groups["Servers"], server.OtherServers.Select(name => new ExplorerNode { Kind = NodeKind.Elsewhere, Label = name, Id = "server:" + name, Children = [] }));
		foreach (var other in elsewhere)
		{
			other.Open = server.Follows(other.Label);
			other.Children = Keep(other, other.Open ? PlayerNodesOn(server, other.Label) : []);
			other.Note = other.Children.Count == 0 ? "" : other.Children.Count.ToString(CultureInfo.InvariantCulture);
		}
		Tree.Groups["Channels"].Children = Keep(Tree.Groups["Channels"], server.NamedChannels.Select(channel => new ExplorerNode { Kind = NodeKind.Channel, Label = channel.Name, Id = "channel:" + channel.Name, Note = channel.Players }));
		Tree.Groups["Configuration"].Children = Keep(Tree.Groups["Configuration"], ServerTexts.Common.Select(text => new ExplorerNode { Kind = NodeKind.Text, Label = text, Id = "text:" + text, Path = ServerPath.Of(server.Name, text) }));
		foreach (var group in Tree.Groups.Values.Where(group => group.Id != "Configuration"))
			group.Note = group.Children!.Count.ToString(CultureInfo.InvariantCulture);
	}

	/// <summary>Takes the nodes a group had before for what is still there, so that they stay marked.</summary>
	private List<ExplorerNode> Keep(ExplorerNode group, IEnumerable<ExplorerNode> now)
	{
		var before = new Dictionary<string, ExplorerNode>(StringComparer.Ordinal);
		foreach (var node in group.Children ?? [])
			before.TryAdd(node.Id + "\n" + node.Label, node);
		var kept = now.Select(node =>
		{
			if (!before.Remove(node.Id + "\n" + node.Label, out var known))
				return node;
			(known.Note, known.Player, known.Talk) = (node.Note, node.Player, node.Talk);
			return known;
		}).ToList();
		Tree.Marked.ExceptWith(before.Values);
		return kept;
	}

	private void DrawExplorer(UiContext c, RectI r)
	{
		RefreshExplorerRoots();
		c.MarkRect("explorer", r);
		var y = r.Min.Y;
		var offers = false;
		if (_tab is { } tab && !_columnShowsOwn)
		{
			var server = tab.Connection;
			offers = server.IsOpen && Host.CanChooseFolder;
			if (!server.IsOpen)
			{
				var bar = RectI.From(r.Min.X, y, r.Max.X, y + c.Dp(26));
				var again = RectI.From(bar.Max.X - c.Dp(88), bar.Min.Y + 3, bar.Max.X - 6, bar.Max.Y - 1);
				c.TextMid(RectI.From(bar.Min.X + 9, bar.Min.Y, again.Min.X, bar.Max.Y), "Not connected", c.Metrics.SmallSize, c.Th.Error, TextAlign.Start);
				c.MarkRect("explorer.reconnect", again);
				if (c.Button(Bs("reconnect"), again, _signBusy != "" ? "..." : "Reconnect", new ButtonOptions { Kind = ButtonKind.Toolbar, Disabled = _signBusy != "" }))
					Reconnect(tab);
				y = bar.Max.Y;
			}
		}
		else if (!_columnShowsOwn)
		{
			var button = RectI.From(r.Min.X + 6, y + 6, r.Max.X - 6, y + 6 + c.Dp(26));
			c.MarkRect("explorer.connect", button);
			if (c.Button(Bs("explorerConnect"), button, "Connect to a server", new ButtonOptions { AlignLeft = true, Kind = ButtonKind.Toolbar, Icon = Icon("link", c.Th.Text), IconSize = 13 }))
				ToggleSignIn();
			y = button.Max.Y;
		}
		var runs = BackupRuns && _backupServer == ListedServer?.Name;
		var keep = RectI.From(r.Max.X - 6 - (offers ? c.Dp(runs ? 95 : 24) : 0), y + 6, r.Max.X - 6, y + 6 + c.Dp(24));
		if (offers)
			c.MarkRect("explorer.backup", keep);
		if (offers && c.Button(Bs("explorerBackup"), keep, runs ? "Backup " + (_backupProgress.FoldersTotal == 0 ? 0 : 100 * _backupProgress.FoldersDone / _backupProgress.FoldersTotal).ToString(CultureInfo.InvariantCulture) + "%" : "", new ButtonOptions { Kind = ButtonKind.Toolbar, Icon = runs ? null : Icon("save", c.Th.Text), IconSize = 12, Tooltip = "Back up the server's files" }))
			OpenBackup();
		var sync = CanSync ? RectI.From((offers ? keep.Min.X - 4 : keep.Min.X) - c.Dp(24), keep.Min.Y, offers ? keep.Min.X - 4 : keep.Min.X, keep.Max.Y) : keep;
		if (sync != keep)
			DrawSyncButton(c, sync, ListedServer);
		var people = RectI.From(sync.Min.X - 4 - c.Dp(24), keep.Min.Y, sync.Min.X - 4, keep.Max.Y);
		if (ListedServer is { IsOpen: true } open)
		{
			c.MarkRect("explorer.players", people);
			if (c.Button(Bs("explorerPlayers"), people, "", new ButtonOptions { Kind = ButtonKind.Toolbar, Icon = Icon("user", c.Th.Text), IconSize = 12, Tooltip = "Player list" }))
				OpenPlayers(open);
		}
		else
			people = sync;
		var fresh = RectI.From((offers || people != keep ? people.Min.X - 4 : r.Max.X - 6) - c.Dp(24), keep.Min.Y, offers || people != keep ? people.Min.X - 4 : r.Max.X - 6, keep.Max.Y);
		c.MarkRect("explorer.refresh", fresh);
		if (c.Button(Bs("explorerRefresh"), fresh, "", new ButtonOptions { Kind = ButtonKind.Toolbar, Icon = Icon("sync", c.Th.Text), IconSize = 12, Disabled = ListedServer is { IsOpen: false } || (ListedServer is null && Tree.Folder == ""), Tooltip = "Refresh the files" }))
			RefreshExplorer();
		var search = RectI.From(r.Min.X + 6, y + 6, fresh.Min.X - 4, y + 6 + c.Dp(24));
		c.MarkRect("explorer.search", search);
		var (filter, _) = c.Input(Tree.Filter, search, "", "Search");
		if (LeavesSearch(Tree.Filter))
		{
			Tree.Finds = true;
			c.Frame.Focus(Tree);
		}
		var foot = RectI.From(r.Min.X, r.Max.Y - (ActiveLevel() is null ? c.Dp(22) : 0), r.Max.X, r.Max.Y);
		c.Fill(foot, c.Th.PanelHeader);
		c.WithClip(RectI.From(foot.Min.X, foot.Min.Y, foot.Dy > 0 ? DrawWork(c, foot) : foot.Max.X, foot.Max.Y), () => c.TextMid(RectI.From(foot.Min.X + 8, foot.Min.Y, foot.Min.X + 4000, foot.Max.Y), _status, c.Metrics.SmallSize, c.Th.TextDim, TextAlign.Start));
		DrawExplorerRows(c, RectI.From(r.Min.X, search.Max.Y + 6, r.Max.X, foot.Min.Y), filter.Trim());
	}

	/// <summary>Draws the arrow before a row that has more rows in it.</summary>
	private static void DrawFolderArrow(UiContext c, int x, double middle, bool open)
	{
		(double X, double Y)[] arrow = open ? [(x + 1, middle - 2), (x + 5, middle + 2), (x + 9, middle - 2)] : [(x + 3, middle - 4), (x + 7, middle), (x + 3, middle + 4)];
		c.Painter.StrokePolyline(arrow, 1.5, c.Map(c.Th.TextDim));
	}

	private void DrawExplorerRows(UiContext c, RectI view, string filter)
	{
		var rows = new List<(ExplorerNode Node, int Depth)>();
		bool Add(ExplorerNode node, int depth)
		{
			var at = rows.Count;
			rows.Add((node, depth));
			var match = filter == "" || (node.Kind != NodeKind.Action && depth > 0 && node.Label.Contains(filter, StringComparison.OrdinalIgnoreCase));
			var below = false;
			if (node.Children is { } children && (node.Open || filter != ""))
				foreach (var child in children)
					below |= Add(child, depth + 1);
			if (match || below)
				return true;
			rows.RemoveRange(at, rows.Count - at);
			return false;
		}
		foreach (var root in Tree.Roots)
			Add(root, 0);
		var height = c.Dp(20);
		if (Tree.Finds && rows.Count > 0)
			GoToRow(rows, Math.Max(0, rows.FindIndex(row => filter == "" || (row.Depth > 0 && row.Node.Label.Contains(filter, StringComparison.OrdinalIgnoreCase)))), false, view, height);
		Tree.Finds = false;
		HandleExplorerKeys(c, rows, view, height);
		Tree.Scroll.Offset += Area("explorer.scroll").UpdateScroll(c.Frame, view);
		Tree.Scroll.Clamp(Math.Max(0, rows.Count * height - view.Dy));
		var right = view.Max.X - (rows.Count * height > view.Dy ? c.BarWidth + 4 : 12);
		ExplorerNode? toggled = null, opened = null;
		_explorerView = view;
		var target = _dropAt is { } over ? DropFolder(over) : null;
		var (held, dropped, drawn) = (false, false, 0);
		_explorerShown.Clear();
		c.WithClip(view, () =>
		{
			for (var index = Tree.Scroll.Offset / height; index < rows.Count; index++)
			{
				var (node, depth) = rows[index];
				var top = view.Min.Y + index * height - Tree.Scroll.Offset;
				if (top >= view.Max.Y)
					break;
				var row = RectI.From(view.Min.X, top, view.Max.X, top + height);
				var place = row.Intersect(view);
				var number = index - Tree.Scroll.Offset / height;
				drawn = number + 1;
				var info = Area("explorer.row:" + number.ToString(CultureInfo.InvariantCulture)).Update(c.Frame, place, PointerCursor.Pointer);
				c.MarkRect("explorer:" + node.Label, row);
				_explorerShown.Add((node, place));
				if (Tree.Marked.Contains(node))
					c.Fill(row, c.Th.SelectionBg);
				else if (info.Hover)
					c.Fill(row, c.Th.PanelRaised);
				if (node == target)
					c.Stroke(row, 1, c.Th.Accent);
				if (info.Hover && _explorerDrag is null && AboutFile(node) is { Length: > 0 } about)
					c.Tooltip(about, info.Position + place.Min);
				if (info.Hover && _explorerDrag is null)
					HoverPicture(c, node, info.Position + place.Min);
				var x = row.Min.X + 6 + depth * c.Dp(14);
				var middle = row.Min.Y + height / 2.0;
				if (node.HasChildren)
				{
					DrawFolderArrow(c, x, middle, node.Open || filter != "");
				}
				x += c.Dp(13);
				var size = c.Dp(14);
				c.DrawIconSmooth(NodeIcon(node, c.Th), RectI.From(x, row.Min.Y + (height - size) / 2, x + size, row.Min.Y + (height - size) / 2 + size));
				x += size + 5;
				var note = node.Loading ? "..." : node.Note;
				var noteWidth = note == "" ? 0 : Math.Min(row.Dx / 2, c.Measure(note, c.Metrics.SmallSize, c.Metrics.FontName, 1 << 20, TextAlign.Start).X + 4);
				c.WithClip(RectI.From(x, row.Min.Y, right - noteWidth, row.Max.Y), () => c.TextMid(RectI.From(x, row.Min.Y, x + 4000, row.Max.Y), node.Label, c.Metrics.BodySize, node.Kind == NodeKind.Action ? c.Th.Accent : c.Th.Text, TextAlign.Start));
				if (note != "")
					c.TextMid(RectI.From(right - noteWidth, row.Min.Y, right, row.Max.Y), note, c.Metrics.SmallSize, Tree.Marked.Contains(node) ? c.Th.Text : c.Th.TextDim.Mix(c.Th.Text, 0.5f), TextAlign.End);
				var several = info.Ctrl || info.Shift;
				if (info.Started || info.RightClick)
					c.Frame.Focus(Tree);
				if (info.Started)
					Tree.Cursor = node;
				if (info.Started && (several || !Tree.Marked.Contains(node)))
					MarkNode(node, info.Ctrl, info.Shift, rows);
				if (info.RightClick && !Tree.Marked.Contains(node))
					MarkNode(node, false, false, rows);
				if (info.RightClick && node.Kind != NodeKind.Action)
				{
					Tree.Picked = node;
					OpenExplorerMenu(c, node, info.Position + place.Min);
				}
				held |= info.Pressed || info.Released;
				var way = info.Position - info.Origin;
				if (_explorerDrag is null && info.Dragging && node.Kind == NodeKind.File && Math.Max(Math.Abs(way.X), Math.Abs(way.Y)) > c.Dp(5))
					(_explorerDrag, _dragRow) = (FilesWith(node), (number, place));
				if (_explorerDrag is not null && (info.Pressed || info.Released))
					_dropAt = info.Position + place.Min;
				if (_explorerDrag is not null)
				{
					dropped |= info.Released;
					continue;
				}
				if (info.Clicked && !several && Tree.Marked.Count > 1)
					MarkNode(node, false, false, rows);
				if (info.Clicked && !several && (node.HasChildren || node.Kind == NodeKind.Action))
					toggled = node;
				else if (info.Double && info.Started && !several)
					opened = node;
			}
		});
		if (_explorerDrag is not null && _dragRow.Number >= drawn)
		{
			var info = Area("explorer.row:" + _dragRow.Number.ToString(CultureInfo.InvariantCulture)).Update(c.Frame, _dragRow.Place, PointerCursor.Pointer);
			(held, dropped) = (info.Pressed || info.Released, info.Released);
			_dropAt = held ? info.Position + _dragRow.Place.Min : _dropAt;
		}
		ScrollBar(c, "explorer.bar", view, Tree.Scroll, rows.Count * height);
		if (_dropAt is { } at)
			FollowDrag(c, at);
		if (_explorerDrag is { } dragged && (dropped || !held))
		{
			var end = _dropAt;
			(_explorerDrag, _dropAt) = (null, null);
			if (dropped && end is { } place)
				FinishDrag(dragged, place);
		}
		if (toggled is { Act: { } act })
			act();
		else if (toggled is not null)
			ToggleNode(toggled);
		if (opened is null)
			return;
		c.Frame.Focus(this);
		OpenNode(opened);
	}

	private PixelImage? NodeIcon(ExplorerNode node, Palette theme)
	{
		var folder = new Rgba(0xe2, 0xb8, 0x5c);
		return node.Kind switch
		{
			NodeKind.Folder => Icon(node.Open ? "folder-open" : "folder", folder),
			NodeKind.Group when node is { Id: "Players" or "Staff", Open: false } && node.Children?.Find(child => child.Talk is { Unread: > 0 }) is { } waits && Blinks() => PlayerIcon(waits.Player, waits.Talk),
			NodeKind.Group => Icon(node.Id switch { "Weapons" => "magic", "Classes" => "layer-group", "NPCs" => "box", "Servers" => "link", "Channels" => "list", "Configuration" => "gear", _ => "user" }, new Rgba(0x6f, 0xa8, 0xdc)),
			NodeKind.Script => Icon("code", new Rgba(0x9c, 0xcc, 0x65)),
			NodeKind.Player => PlayerIcon(node.Player, node.Talk),
			NodeKind.Channel => Icon("list", theme.TextDim),
			NodeKind.Elsewhere => Icon("link", theme.TextDim),
			NodeKind.Text => Icon("file", theme.TextDim),
			NodeKind.Action => Icon("folder-plus", theme.Accent),
			_ => GoPath.Ext(node.Label).ToLowerInvariant() switch
			{
				_ when FileTypes.IsLevel(node.Label) || FileTypes.IsMap(node.Label) => Assets.Image("icons/rcfiles_nw.png"),
				_ when FileTypes.IsAnimation(node.Label) => Assets.Image("icons/animation.png"),
				".png" or ".gif" or ".jpg" or ".bmp" or ".mng" => Icon("palette", new Rgba(0xce, 0x93, 0xd8)),
				".wav" or ".mp3" or ".ogg" or ".mid" => Icon("volume-high", theme.TextDim),
				_ => Icon("file", theme.TextDim),
			},
		};
	}

	private void ToggleNode(ExplorerNode node)
	{
		if (node.Kind == NodeKind.Elsewhere)
		{
			if (Server is { } server)
				Fire(() => server.FollowAsync(node.Label, !node.Open));
			return;
		}
		node.Open = !node.Open;
		if (node is { Open: true, Kind: NodeKind.Folder, Children: null })
			LoadNode(node);
	}

	/// <summary>Lists every folder again that is shown, and the players of the server.</summary>
	private void RefreshExplorer()
	{
		void Again(ExplorerNode node)
		{
			if (node.Kind != NodeKind.Folder || node.Children is not { } children)
				return;
			LoadNode(node);
			children.Where(child => child.Open).ToList().ForEach(Again);
		}
		if (ListedServer is null && Assets.Workspace != "")
			Assets.SetWorkspace(Assets.Workspace);
		if (ListedServer is { IsOpen: true } server)
			Fire(server.RefreshPlayersAsync);
		Tree.Roots.ToList().ForEach(Again);
	}

	/// <summary>Lists the folder of a node; folders that were open inside it stay open.</summary>
	private void LoadNode(ExplorerNode node)
	{
		if (node.Loading)
		{
			node.Again = true;
			return;
		}
		node.Loading = true;
		Fire(async () =>
		{
			try
			{
				var entries = ServerPath.TryParse(node.Path, out var server, out var folder)
					? await OpenServer(server).Files.BrowseAsync(folder).ConfigureAwait(true)
					: await Task.Run(() => BrowseOwnAsync(node.Path)).ConfigureAwait(true);
				var before = (node.Children ?? []).Where(child => child.Open || child.Kind == NodeKind.File).ToDictionary(child => (child.Kind, child.Label));
				node.Children = [.. entries.Select(entry =>
				{
					var kind = entry.IsFolder ? NodeKind.Folder : NodeKind.File;
					return before.Remove((kind, entry.Name), out var kept) ? kept : new ExplorerNode { Kind = kind, Label = entry.Name, Parent = node, Path = node.Path.TrimEnd('/', '\\') + "/" + entry.Name };
				})];
				foreach (var tree in Trees)
					tree.Marked.ExceptWith(before.Values);
			}
			catch (Exception failure) when (failure is System.IO.IOException or UnauthorizedAccessException)
			{
				node.Open = false;
				throw;
			}
			finally
			{
				node.Loading = false;
				if (node.Again)
				{
					node.Again = false;
					LoadNode(node);
				}
			}
		});
	}

	private async Task<IReadOnlyList<ServerEntry>> BrowseOwnAsync(string folder)
	{
		var entries = new List<ServerEntry>();
		foreach (var name in (await Storage.ListAsync(folder).ConfigureAwait(false)).Where(name => name is not (SyncNames.MetadataFolder or ".git")))
			entries.Add(new ServerEntry(name, await Storage.IsFolderAsync(GoPath.Join(folder, name)).ConfigureAwait(false), 0));
		return [.. entries.OrderByDescending(entry => entry.IsFolder).ThenBy(entry => entry.Name, StringComparer.OrdinalIgnoreCase)];
	}

	private void OpenNode(ExplorerNode node)
	{
		if (node.Script is { } script)
			OpenServerScript(script);
		else if (node.Kind is NodeKind.File or NodeKind.Text)
			OpenStudioFile(node.Path);
		else if (node.Kind == NodeKind.Channel)
			JoinChannel(node.Label);
		else if (node.Kind == NodeKind.Player && Server is { } server)
			OpenTalk(server, node.Player is { } player ? server.TalkTo(player) : node.Talk!);
	}
}
