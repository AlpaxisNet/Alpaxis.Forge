using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Alpaxis.Forge.Geometry;
using Alpaxis.Forge.Imaging;
using Alpaxis.Forge.Protocol.Session;
using Alpaxis.Forge.Remote;
using Alpaxis.Forge.Theme;
using Alpaxis.Forge.UI.Toolkit;

namespace Alpaxis.Forge.UI.App;

public sealed partial class ForgeEditor
{
	private static readonly string[] PlayerTabs = ["This Server", "Guilds", "Servers", "Channels"];
	private static readonly string[] PlayerStates = ["Online", "Away", "Offline"];
	private static readonly string[][] PlayerColumns = [["Nick", "Account", "Level", "ID"], ["Guild"], ["Nick", "Account", "Level"], ["Channel", "Players", "ID"]];

	/// <summary>The window that lists the players of a server.</summary>
	private sealed class PlayersView
	{
		public InputState Filter { get; } = new();
		public ScrollState Scroll { get; } = new();
		public int Tab { get; set; }
		public double[][] Shares { get; } = [[0.32, 0.27, 0.29, 0.12], [1], [0.4, 0.3, 0.3], [0.6, 0.2, 0.2]];
		public (int Column, bool Down)[] Sorts { get; } = [(1, false), (0, false), (0, false), (0, false)];
		public HashSet<string> Marked { get; } = [];
		public HashSet<string> Closed { get; } = [];
		public string Anchor { get; set; } = "";

		/// <summary>Whether closing the list made the account away.</summary>
		public bool Away { get; set; }
	}

	/// <summary>A row of the player list.</summary>
	private sealed record PlayerRow(string Id, string[] Cells)
	{
		public PixelImage? Icon { get; init; }
		public int Depth { get; init; }
		public RcPlayer? Player { get; init; }

		/// <summary>Whether the row can be opened and whether it is open.</summary>
		public bool? Open { get; init; }
		public Action? Run { get; init; }
	}

	private static readonly Rgba ListIcon = new(0x6f, 0xa8, 0xdc);
	private readonly Dictionary<string, PlayersView> _playerLists = new(StringComparer.OrdinalIgnoreCase);

	private void OpenPlayers(ServerConnection server)
	{
		if (!_playerLists.TryGetValue(server.Name, out var view))
			_playerLists[server.Name] = view = new PlayersView();
		var name = server.Name;
		OpenPanel(new FloatWindow
		{
			Kind = "players",
			Icon = "user",
			Name = "Player List",
			Id = WindowId(server, "players"),
			Server = name,
			Title = () => _servers.Count > 1 ? "Player List - " + name : "Player List",
			Size = new PointI(520, 440),
			Least = new PointI(430, 220),
			Field = view.Filter,
			Closed = () => LeavePlayers(name, view),
			Draw = (c, r) =>
			{
				if (ServerNamed(name) is { } open)
					DrawPlayers(c, r, view, open);
			},
		});
		Fire(server.RefreshPlayersAsync);
		ComeBack(server);
	}

	/// <summary>Shows the account as away while its player list is closed, when the user has chosen so.</summary>
	private void LeavePlayers(string name, PlayersView view)
	{
		if (!Shared.On("attachaway") || ServerNamed(name) is not { IsOpen: true, Status: 0 } server)
			return;
		view.Away = true;
		Fire(() => server.SetStatusAsync(1));
		_status = "You are shown as away until you open the player list again";
	}

	/// <summary>Shows the account as online again when closing the player list made it away.</summary>
	private void ComeBack(ServerConnection server)
	{
		if (!_playerLists.TryGetValue(server.Name, out var view) || !view.Away)
			return;
		view.Away = false;
		if (server.Status == 1)
			Fire(() => server.SetStatusAsync(0));
	}

	private void DrawPlayers(UiContext c, RectI r, PlayersView view, ServerConnection server)
	{
		var gap = c.Dp(6);
		var top = DrawTabRow(c, r, "players.tab", PlayerTabs, view.Tab, index =>
		{
			view.Tab = index;
			view.Scroll.Offset = 0;
			view.Marked.Clear();
		});
		var search = RectI.From(r.Min.X + gap, top + gap, r.Max.X - gap, top + gap + c.Dp(24));
		c.MarkRect("players.search", search);
		var filter = c.Input(view.Filter, search, "", "Search").Text.Trim();
		var foot = RectI.From(r.Min.X, r.Max.Y - c.Dp(34), r.Max.X, r.Max.Y);
		var list = RectI.From(r.Min.X + gap, search.Max.Y + gap, r.Max.X - gap, foot.Min.Y);
		c.Fill(list, c.Th.InputBg);
		c.Stroke(list, 1, c.Th.InputBorder);
		DrawPlayerRows(c, list.Inset(1), view, server, PlayerRowsOf(view, server, filter));
		var state = RectI.From(foot.Min.X + gap, foot.Min.Y + c.Dp(5), foot.Min.X + gap + c.Dp(92), foot.Max.Y - c.Dp(5));
		DropdownButton(c, "players.status", state, PlayerStates[server.Status], PlayerStates, server.Status, index => Fire(() => server.SetStatusAsync(index)));
		DrawButtons(c, RectI.From(state.Max.X + c.Dp(4), state.Min.Y, foot.Max.X - gap, state.Max.Y), ("players.refresh", "Refresh", "", () => Fire(server.RefreshPlayersAsync)), ("players.mass", "Mass PM", "Write to the marked players, or to everyone", () => MassMessage(view, server)), ("players.admin", "Admin Message", "Write to everyone on the server", () => AdminMessageToAll(server)), ("players.accounts", "Accounts", "", () => OpenAccounts(server)));
	}

	private void AdminMessageToAll(ServerConnection server) => OpenMessage(server, "Admin Message to Everyone", "Send", session => session.SendAdminMessageToAllAsync);

	/// <summary>Writes to the marked players, or to everyone when fewer than two are marked.</summary>
	private void MassMessage(PlayersView view, ServerConnection server)
	{
		var players = server.Players;
		var marked = view.Tab == 0 ? players.Where(player => view.Marked.Contains(PlayerKey(player))).ToList() : [];
		var ids = (marked.Count > 1 ? marked : players).Select(player => player.Id).Distinct().ToList();
		if (ids.Count > 0)
			OpenMessage(server, marked.Count > 1 ? "Mass PM to " + ids.Count.ToString(CultureInfo.InvariantCulture) + " Players" : "Mass PM to Everyone", "Send", session => text => session.SendMassPrivateMessageAsync(ids, text));
	}

	private static string PlayerKey(RcPlayer player) => player.Id.ToString(CultureInfo.InvariantCulture) + ":" + player.Account;

	private List<PlayerRow> PlayerRowsOf(PlayersView view, ServerConnection server, string filter)
	{
		var (column, down) = view.Sorts[view.Tab];
		bool Fits(string[] cells) => filter == "" || cells.Any(cell => cell.Contains(filter, StringComparison.OrdinalIgnoreCase));
		IEnumerable<PlayerRow> Sorted(IEnumerable<PlayerRow> rows)
		{
			var order = Comparer<string>.Create((a, b) => long.TryParse(a, NumberStyles.Integer, CultureInfo.InvariantCulture, out var x) && long.TryParse(b, NumberStyles.Integer, CultureInfo.InvariantCulture, out var y) ? x.CompareTo(y) : StringComparer.OrdinalIgnoreCase.Compare(a, b));
			return down ? rows.OrderByDescending(row => row.Cells[column], order) : rows.OrderBy(row => row.Cells[column], order);
		}
		PlayerRow Row(RcPlayer player, params string[] cells) => new(PlayerKey(player), cells)
		{
			Icon = PlayerIcon(player, server.Conversations.FirstOrDefault(talk => talk.Account.Equals(player.Account, StringComparison.OrdinalIgnoreCase))), Depth = 1, Player = player, Run = () => OpenTalk(server, server.TalkTo(player)),
		};
		var rows = new List<PlayerRow>();
		void Group(string name, bool open, Action toggle, IEnumerable<PlayerRow> inside, string note = "")
		{
			rows.Add(new PlayerRow("group:" + name, [name + note]) { Open = open, Run = toggle });
			if (open || filter != "")
				rows.AddRange(Sorted(inside.Where(row => Fits(row.Cells))));
		}
		switch (view.Tab)
		{
			case 0:
				var players = server.Players.ToLookup(player => player.Level == "");
				foreach (var staff in new[] { true, false })
				{
					var name = staff ? "Staff" : "Players";
					Group(name, !view.Closed.Contains(name), () => _ = view.Closed.Remove(name) || view.Closed.Add(name),
						players[staff].Select(player => Row(player, player.Nickname, player.Account, player.Level, player.Id.ToString(CultureInfo.InvariantCulture))), " (" + players[staff].Count().ToString(CultureInfo.InvariantCulture) + ")");
				}
				break;
			case 1:
				rows.AddRange(Sorted(server.Guilds.Select(guild => new PlayerRow("guild:" + guild, [guild]) { Icon = Icon("user", ListIcon) }).Where(row => Fits(row.Cells))));
				break;
			case 2:
				foreach (var other in server.OtherServers)
				{
					var open = server.Follows(other);
					Group(other, open, () => Fire(() => server.FollowAsync(other, !open)), open ? server.PlayersOn(other).Select(player => Row(player, player.NicknameOnServer, player.Account, player.Level)) : []);
				}
				break;
			default:
				rows.AddRange(Sorted(server.NamedChannels.Select(channel => new PlayerRow("channel:" + channel.Name, [channel.Name, channel.Players, channel.Id]) { Icon = Icon("list", ListIcon), Run = () => JoinChannel(channel.Name) }).Where(row => Fits(row.Cells))));
				break;
		}
		return rows;
	}

	private void DrawPlayerRows(UiContext c, RectI r, PlayersView view, ServerConnection server, List<PlayerRow> rows)
	{
		var (columns, shares, high) = (PlayerColumns[view.Tab], view.Shares[view.Tab], c.Dp(20));
		var head = RectI.From(r.Min.X, r.Min.Y, r.Max.X, r.Min.Y + c.Dp(22));
		var wide = r.Dx - c.Dp(12);
		var edges = new int[columns.Length + 1];
		for (var index = 0; index < columns.Length; index++)
			edges[index + 1] = edges[index] + (int)(wide * shares[index]);
		c.Fill(head, c.Th.PanelHeader);
		for (var index = 0; index < columns.Length; index++)
		{
			var cell = RectI.From(head.Min.X + edges[index], head.Min.Y, index == columns.Length - 1 ? head.Max.X : head.Min.X + edges[index + 1], head.Max.Y);
			var name = "players.sort:" + columns[index];
			c.MarkRect(name, cell);
			var info = Area(name + ":" + server.Name).Update(c.Frame, cell, PointerCursor.Pointer);
			var (column, down) = view.Sorts[view.Tab];
			OneLine(c, RectI.From(cell.Min.X + c.Dp(6), cell.Min.Y, cell.Max.X - c.Dp(14), cell.Max.Y), columns[index], c.Metrics.SmallSize, info.Hover ? c.Th.Text : c.Th.TextDim);
			if (column == index)
			{
				var (x, y) = (cell.Max.X - c.Dp(10), cell.Min.Y + cell.Dy / 2.0);
				c.Painter.StrokePolyline(down ? [(x - 3, y - 2), (x, y + 2), (x + 3, y - 2)] : [(x - 3, y + 2), (x, y - 2), (x + 3, y + 2)], 1.5, c.Map(c.Th.TextDim));
			}
			if (info.Clicked)
				view.Sorts[view.Tab] = (index, column == index && !down);
		}
		for (var index = 1; index < columns.Length; index++)
		{
			var grip = RectI.From(head.Min.X + edges[index] - 2, head.Min.Y, head.Min.X + edges[index] + 2, head.Max.Y);
			var way = Math.Clamp(c.Splitter(Bs("players.split:" + index.ToString(CultureInfo.InvariantCulture) + ":" + server.Name), grip, true) / (double)Math.Max(1, wide), 0.05 - shares[index - 1], shares[index] - 0.05);
			(shares[index - 1], shares[index]) = (shares[index - 1] + way, shares[index] - way);
		}
		var body = RectI.From(r.Min.X, head.Max.Y, r.Max.X, r.Max.Y);
		view.Scroll.Offset = Clamp(view.Scroll.Offset + Area("players.scroll:" + server.Name).UpdateScroll(c.Frame, body), 0, Math.Max(0, rows.Count * high - body.Dy));
		c.WithClip(body, () =>
		{
			for (var index = view.Scroll.Offset / high; index < rows.Count && index * high - view.Scroll.Offset < body.Dy; index++)
			{
				var row = rows[index];
				var place = RectI.From(body.Min.X, body.Min.Y + index * high - view.Scroll.Offset, body.Max.X, body.Min.Y + (index + 1) * high - view.Scroll.Offset);
				DrawPlayerRow(c, place, edges, row, view.Marked.Contains(row.Id), out var info, body);
				if (info.Started && row.Open is null)
					MarkPlayer(view, rows, index, info.Ctrl, info.Shift);
				if ((row.Open is null ? info.Started && info.Double : info.Clicked) && row.Run is { } run)
					run();
				if (!info.RightClick)
					continue;
				if (!view.Marked.Contains(row.Id) && row.Open is null)
					MarkPlayer(view, rows, index, false, false);
				OpenPlayerRowMenu(c, server, row, info.Position);
			}
		});
		ScrollBar(c, "players.bar:" + server.Name, body, view.Scroll, rows.Count * high);
	}

	private void DrawPlayerRow(UiContext c, RectI place, int[] edges, PlayerRow row, bool marked, out ClickInfo info, RectI view)
	{
		info = Area("players.row:" + row.Id).Update(c.Frame, place.Intersect(view), PointerCursor.Pointer);
		c.MarkRect("players:" + (row.Player?.Account ?? row.Cells[0]), place);
		if (marked || info.Hover)
			c.Fill(place, marked ? c.Th.SelectionBg : c.Th.PanelRaised);
		var x = place.Min.X + c.Dp(6);
		var middle = place.Min.Y + place.Dy / 2.0;
		if (row.Open is { } open)
		{
			(double X, double Y)[] arrow = open ? [(x + 1, middle - 2), (x + 5, middle + 2), (x + 9, middle - 2)] : [(x + 3, middle - 4), (x + 7, middle), (x + 3, middle + 4)];
			c.Painter.StrokePolyline(arrow, 1.5, c.Map(c.Th.TextDim));
			OneLine(c, RectI.From(x + c.Dp(14), place.Min.Y, place.Max.X, place.Max.Y), row.Cells[0], c.Metrics.BodySize, c.Th.Text);
			return;
		}
		x += row.Depth * c.Dp(10);
		if (row.Icon is { } icon)
			c.DrawIconSmooth(icon, RectI.From(x, (int)middle - c.Dp(7), x + c.Dp(14), (int)middle + c.Dp(7)));
		for (var index = 0; index < row.Cells.Length; index++)
			OneLine(c, RectI.From(index == 0 ? x + c.Dp(18) : place.Min.X + edges[index] + c.Dp(6), place.Min.Y, place.Min.X + edges[index + 1] - c.Dp(4), place.Max.Y), row.Cells[index], c.Metrics.BodySize, c.Th.Text);
	}

	private static void MarkPlayer(PlayersView view, List<PlayerRow> rows, int at, bool add, bool range)
	{
		var from = range ? rows.FindIndex(row => row.Id == view.Anchor) : -1;
		if (from >= 0)
		{
			view.Marked.Clear();
			view.Marked.UnionWith(rows.Skip(Math.Min(from, at)).Take(Math.Abs(from - at) + 1).Where(row => row.Open is null).Select(row => row.Id));
			return;
		}
		if (!add)
			view.Marked.Clear();
		if (!add || !view.Marked.Remove(rows[at].Id))
			view.Marked.Add(rows[at].Id);
		view.Anchor = rows[at].Id;
	}

	private void OpenPlayerRowMenu(UiContext c, ServerConnection server, PlayerRow row, PointI at)
	{
		_menuServer = server;
		_explorerItems.Clear();
		if (row.Player is { } player)
			AddPlayerItems(player.Account, player, null, AddItem, AddLine);
		else if (row.Run is { } run)
			AddItem(row.Open switch { true => "Close", false => "Open", null => "Join" }, run);
		if (row.Player is null)
			AddItem("Copy Name", () => CopyOut(row.Cells[0]));
		ShowItems(c, at);
	}
}
