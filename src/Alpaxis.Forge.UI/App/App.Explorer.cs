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
		Channel,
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
		public bool Open { get; set; }
		public bool Loading { get; set; }
		public bool Again { get; set; }
		public List<ExplorerNode>? Children { get; set; }
		public bool HasChildren => Kind is NodeKind.Folder or NodeKind.Group;
	}

	private readonly InputState _explorerFilter = new();
	private readonly ScrollState _explorerScroll = new();
	private readonly List<ExplorerNode> _explorerRoots = [];
	private readonly Dictionary<string, ExplorerNode> _explorerGroups = [];
	private ExplorerNode? _explorerPicked;
	private string _explorerFolder = "\n";
	private bool _explorerStale = true;

	private void ResetExplorer()
	{
		_explorerRoots.Clear();
		_explorerGroups.Clear();
		_explorerPicked = null;
		_explorerMarked.Clear();
		_explorerFolder = "\n";
		_explorerStale = true;
	}

	private void RefreshExplorerRoots()
	{
		if (_explorerFolder != Assets.Workspace || _explorerRoots.Count == 0)
		{
			_explorerFolder = Assets.Workspace;
			_explorerRoots.Clear();
			if (_server is { } connected)
			{
				var files = new ExplorerNode { Kind = NodeKind.Folder, Label = "Server Files", Id = "files", Path = ServerPath.Of(connected.Name, "") };
				_explorerRoots.Add(files);
				foreach (var name in new[] { "Weapons", "Classes", "NPCs", "Players", "Channels" })
					_explorerRoots.Add(_explorerGroups[name] = new ExplorerNode { Kind = NodeKind.Group, Label = name, Id = name, Children = [], Open = _explorerGroups.TryGetValue(name, out var before) && before.Open });
			}
			var own = _explorerFolder == ""
				? new ExplorerNode { Kind = NodeKind.Action, Label = "Choose your working folder...", Id = "choose", Act = ChooseWorkingDirectory }
				: new ExplorerNode { Kind = NodeKind.Folder, Label = _server is null ? GoPath.Base(_explorerFolder) : "My Files", Id = "own", Path = _explorerFolder };
			_explorerRoots.Add(own);
			if (own.Kind == NodeKind.Folder && _server is null)
				ToggleNode(own);
			_explorerStale = true;
		}
		if (!_explorerStale || _server is not { } server)
			return;
		_explorerStale = false;
		foreach (var (name, kind) in new[] { ("Weapons", ScriptKind.Weapon), ("Classes", ScriptKind.Class), ("NPCs", ScriptKind.Npc) })
			_explorerGroups[name].Children = Keep(_explorerGroups[name], server.Scripts(kind).Select(script => new ExplorerNode { Kind = NodeKind.Script, Label = NameOf(script), Id = name + ":" + script.Id.ToString(CultureInfo.InvariantCulture) + ":" + script.Name, Script = script }));
		_explorerGroups["Players"].Children = Keep(_explorerGroups["Players"], server.Players.Select(player => new ExplorerNode { Kind = NodeKind.Player, Label = player.Account, Id = "player:" + player.Id.ToString(CultureInfo.InvariantCulture), Note = player.Level, Player = player }));
		_explorerGroups["Channels"].Children = Keep(_explorerGroups["Channels"], server.NamedChannels.Select(channel => new ExplorerNode { Kind = NodeKind.Channel, Label = channel.Name, Id = "channel:" + channel.Name, Note = channel.Players }));
		foreach (var group in _explorerGroups.Values)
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
			(known.Note, known.Player) = (node.Note, node.Player);
			return known;
		}).ToList();
		_explorerMarked.ExceptWith(before.Values);
		return kept;
	}

	private void DrawExplorer(UiContext c, RectI r)
	{
		RefreshExplorerRoots();
		c.MarkRect("explorer", r);
		var y = r.Min.Y;
		if (_server is { } server)
		{
			var bar = RectI.From(r.Min.X, y, r.Max.X, y + c.Dp(26));
			var state = !server.IsOpen ? "Not connected" : server.HasScripts ? "" : server.NamesScripts ? "Connecting to NC..." : "No NPC server";
			c.Fill(RectI.From(bar.Min.X + 9, bar.Min.Y + bar.Dy / 2 - 3, bar.Min.X + 15, bar.Min.Y + bar.Dy / 2 + 3), !server.IsOpen ? c.Th.Error : server.HasScripts ? c.Th.Success : c.Th.Warning);
			c.TextMid(RectI.From(bar.Min.X + 21, bar.Min.Y, bar.Max.X - c.Dp(90), bar.Max.Y), server.Name, c.Metrics.BodySize, c.Th.Text, TextAlign.Start);
			var leave = RectI.From(bar.Max.X - c.Dp(28), bar.Min.Y + 2, bar.Max.X - 4, bar.Max.Y - 2);
			c.MarkRect("explorer.disconnect", leave);
			if (c.Button(Bs("explorerDisconnect"), leave, "", new ButtonOptions { Kind = ButtonKind.Toolbar, Icon = Icon("times", c.Th.Text), IconSize = 11, Tooltip = "Disconnect" }))
				ToggleConnection();
			var again = RectI.From(leave.Min.X - c.Dp(82), bar.Min.Y + 2, leave.Min.X - 3, bar.Max.Y - 2);
			var keep = RectI.From(leave.Min.X - (BackupRuns ? c.Dp(98) : c.Dp(27)), bar.Min.Y + 2, leave.Min.X - 3, bar.Max.Y - 2);
			var offers = server.IsOpen && Host.CanChooseFolder;
			if (offers)
				c.MarkRect("explorer.backup", keep);
			if (offers && c.Button(Bs("explorerBackup"), keep, BackupRuns ? "Backup " + (_backupProgress.FoldersTotal == 0 ? 0 : 100 * _backupProgress.FoldersDone / _backupProgress.FoldersTotal).ToString(CultureInfo.InvariantCulture) + "%" : "", new ButtonOptions { Kind = ButtonKind.Toolbar, Icon = BackupRuns ? null : Icon("save", c.Th.Text), IconSize = 12, Tooltip = "Back up the server's files" }))
				OpenBackup();
			if (!server.IsOpen)
				c.MarkRect("explorer.reconnect", again);
			if (server.IsOpen)
				c.TextMid(RectI.From(bar.Max.X - c.Dp(180), bar.Min.Y, (offers ? keep : leave).Min.X - 6, bar.Max.Y), BackupRuns ? "" : state, c.Metrics.SmallSize, c.Th.TextDim, TextAlign.End);
			else if (c.Button(Bs("reconnect"), again, _signBusy != "" ? "..." : "Reconnect", new ButtonOptions { Kind = ButtonKind.Toolbar, Disabled = _signBusy != "" }))
				Reconnect();
			y = bar.Max.Y;
		}
		else
		{
			var button = RectI.From(r.Min.X + 6, y + 6, r.Max.X - 6, y + 6 + c.Dp(26));
			c.MarkRect("explorer.connect", button);
			if (c.Button(Bs("explorerConnect"), button, "Connect to a server", new ButtonOptions { AlignLeft = true, Kind = ButtonKind.Toolbar, Icon = Icon("link", c.Th.Text), IconSize = 13 }))
				ToggleConnection();
			y = button.Max.Y;
		}
		var search = RectI.From(r.Min.X + 6, y + 6, r.Max.X - 6, y + 6 + c.Dp(24));
		c.MarkRect("explorer.search", search);
		var (filter, _) = c.Input(_explorerFilter, search, "", "Search");
		var foot = RectI.From(r.Min.X, r.Max.Y - (ActiveLevel() is null ? c.Dp(22) : 0), r.Max.X, r.Max.Y);
		c.Fill(foot, c.Th.PanelHeader);
		c.WithClip(foot, () => c.TextMid(RectI.From(foot.Min.X + 8, foot.Min.Y, foot.Min.X + 4000, foot.Max.Y), _status, c.Metrics.SmallSize, c.Th.TextDim, TextAlign.Start));
		DrawExplorerRows(c, RectI.From(r.Min.X, search.Max.Y + 6, r.Max.X, foot.Min.Y), filter.Trim());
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
		foreach (var root in _explorerRoots)
			Add(root, 0);
		var height = c.Dp(20);
		_explorerScroll.Offset += Area("explorer.scroll").UpdateScroll(c.Frame, view);
		_explorerScroll.Clamp(Math.Max(0, rows.Count * height - view.Dy));
		var right = view.Max.X - (rows.Count * height > view.Dy ? c.BarWidth + 4 : 12);
		ExplorerNode? toggled = null, opened = null;
		_explorerView = view;
		var target = _dropAt is { } over ? DropFolder(over) : null;
		var (held, dropped) = (false, false);
		_explorerShown.Clear();
		c.WithClip(view, () =>
		{
			for (var index = _explorerScroll.Offset / height; index < rows.Count; index++)
			{
				var (node, depth) = rows[index];
				var top = view.Min.Y + index * height - _explorerScroll.Offset;
				if (top >= view.Max.Y)
					break;
				var row = RectI.From(view.Min.X, top, view.Max.X, top + height);
				var place = row.Intersect(view);
				var info = Area("explorer.row:" + (index - _explorerScroll.Offset / height).ToString(CultureInfo.InvariantCulture)).Update(c.Frame, place, PointerCursor.Pointer);
				c.MarkRect("explorer:" + node.Label, row);
				_explorerShown.Add((node, place));
				if (_explorerMarked.Contains(node))
					c.Fill(row, c.Th.SelectionBg);
				else if (info.Hover)
					c.Fill(row, c.Th.PanelRaised);
				if (node == target)
					c.Stroke(row, 1, c.Th.Accent);
				var x = row.Min.X + 6 + depth * c.Dp(14);
				var middle = row.Min.Y + height / 2.0;
				if (node.HasChildren)
				{
					(double X, double Y)[] arrow = node.Open || filter != "" ? [(x + 1, middle - 2), (x + 5, middle + 2), (x + 9, middle - 2)] : [(x + 3, middle - 4), (x + 7, middle), (x + 3, middle + 4)];
					c.Painter.StrokePolyline(arrow, 1.5, c.Map(c.Th.TextDim));
				}
				x += c.Dp(13);
				var size = c.Dp(14);
				c.DrawIconSmooth(NodeIcon(node, c.Th), RectI.From(x, row.Min.Y + (height - size) / 2, x + size, row.Min.Y + (height - size) / 2 + size));
				x += size + 5;
				var note = node.Loading ? "..." : node.Note;
				var noteWidth = note == "" ? 0 : Math.Min(row.Dx / 2, c.Measure(note, c.Metrics.SmallSize, c.Metrics.FontName, 1 << 20, TextAlign.Start).X + 4);
				c.WithClip(RectI.From(x, row.Min.Y, right - noteWidth, row.Max.Y), () => c.TextMid(RectI.From(x, row.Min.Y, x + 4000, row.Max.Y), node.Label, c.Metrics.BodySize, node.Kind == NodeKind.Action ? c.Th.Accent : c.Th.Text, TextAlign.Start));
				if (note != "")
					c.TextMid(RectI.From(right - noteWidth, row.Min.Y, right, row.Max.Y), note, c.Metrics.SmallSize, c.Th.TextFaint, TextAlign.End);
				var several = info.Ctrl || info.Shift;
				if (info.Started && (several || !_explorerMarked.Contains(node)))
					MarkNode(node, info.Ctrl, info.Shift, rows);
				if (info.RightClick && !_explorerMarked.Contains(node))
					MarkNode(node, false, false, rows);
				if (info.RightClick && node.Kind != NodeKind.Action)
				{
					_explorerPicked = node;
					OpenExplorerMenu(c, node, info.Position + place.Min);
				}
				held |= info.Pressed || info.Released;
				var way = info.Position - info.Origin;
				if (_explorerDrag is null && info.Dragging && node.Kind == NodeKind.File && Math.Max(Math.Abs(way.X), Math.Abs(way.Y)) > c.Dp(5))
					_explorerDrag = FilesWith(node);
				if (_explorerDrag is not null && (info.Pressed || info.Released))
					_dropAt = info.Position + place.Min;
				if (_explorerDrag is not null)
				{
					dropped |= info.Released;
					continue;
				}
				if (info.Clicked && !several && _explorerMarked.Count > 1)
					MarkNode(node, false, false, rows);
				if (info.Clicked && !several && (node.HasChildren || node.Kind == NodeKind.Action))
					toggled = node;
				else if (info.Double && info.Started && !several)
					opened = node;
			}
		});
		ScrollBar(c, "explorer.bar", view, _explorerScroll, rows.Count * height);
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
		if (opened is not null)
			OpenNode(opened);
	}

	private PixelImage? NodeIcon(ExplorerNode node, Palette theme)
	{
		var folder = new Rgba(0xe2, 0xb8, 0x5c);
		return node.Kind switch
		{
			NodeKind.Folder => Icon(node.Open ? "folder-open" : "folder", folder),
			NodeKind.Group => Icon(node.Id switch { "Weapons" => "magic", "Classes" => "layer-group", "NPCs" => "box", "Channels" => "list", _ => "user" }, new Rgba(0x6f, 0xa8, 0xdc)),
			NodeKind.Script => Icon("code", new Rgba(0x9c, 0xcc, 0x65)),
			NodeKind.Player => Icon("user", theme.TextDim),
			NodeKind.Channel => Icon("list", theme.TextDim),
			NodeKind.Action => Icon("folder-plus", theme.Accent),
			_ => GoPath.Ext(node.Label).ToLowerInvariant() switch
			{
				_ when FileTypes.IsLevel(node.Label) || FileTypes.IsMap(node.Label) => Assets.Image("icons/rcfiles_nw.png"),
				_ when FileTypes.IsAnimation(node.Label) => Assets.Image("icons/actor_glyph.png"),
				".png" or ".gif" or ".jpg" or ".bmp" or ".mng" => Icon("palette", new Rgba(0xce, 0x93, 0xd8)),
				".wav" or ".mp3" or ".ogg" or ".mid" => Icon("volume-high", theme.TextDim),
				_ => Icon("file", theme.TextDim),
			},
		};
	}

	private void ToggleNode(ExplorerNode node)
	{
		node.Open = !node.Open;
		if (node is { Open: true, Kind: NodeKind.Folder, Children: null })
			LoadNode(node);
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
				_explorerMarked.ExceptWith(before.Values);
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
		foreach (var name in await Storage.ListAsync(folder).ConfigureAwait(false))
			entries.Add(new ServerEntry(name, await Storage.IsFolderAsync(GoPath.Join(folder, name)).ConfigureAwait(false), 0));
		return [.. entries.OrderByDescending(entry => entry.IsFolder).ThenBy(entry => entry.Name, StringComparer.OrdinalIgnoreCase)];
	}

	private void OpenNode(ExplorerNode node)
	{
		if (node.Script is { } script)
			OpenServerScript(script);
		else if (node.Kind == NodeKind.File)
			OpenStudioFile(node.Path);
		else if (node.Kind == NodeKind.Channel)
			JoinChannel(node.Label);
	}
}
