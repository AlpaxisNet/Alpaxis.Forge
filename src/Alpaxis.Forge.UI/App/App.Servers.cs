using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Alpaxis.Forge.Formats;
using Alpaxis.Forge.Geometry;
using Alpaxis.Forge.Protocol.ListServer;
using Alpaxis.Forge.Remote;
using Alpaxis.Forge.Remote.Sync;
using Alpaxis.Forge.Text;
using Alpaxis.Forge.UI.Toolkit;

namespace Alpaxis.Forge.UI.App;

public sealed partial class ForgeEditor
{
	private readonly List<ServerTab> _servers = [];
	private readonly ExplorerTree _ownTree = new();
	private readonly OutputView _ownView = new();
	private readonly Dictionary<string, ServerStorage> _serverFiles = [];
	private readonly Dictionary<string, Dictionary<string, byte[]>> _serverImages = [];
	private readonly ConcurrentDictionary<string, bool> _artAsked = new(StringComparer.OrdinalIgnoreCase);
	private ServerTab? _tab;
	private string _artServer = "";
	private int _artVersion;
	private (ServerTab? Tab, DateTime Since) _tabOver;
	private DateTime? _ownOver;

	/// <summary>The rows of the explorer: those of a server, or those of this computer alone.</summary>
	private sealed class ExplorerTree
	{
		public InputState Filter { get; } = new();
		public ScrollState Scroll { get; } = new();
		public List<ExplorerNode> Roots { get; } = [];
		public Dictionary<string, ExplorerNode> Groups { get; } = [];
		public HashSet<ExplorerNode> Marked { get; } = [];
		public ExplorerNode? Picked { get; set; }

		/// <summary>The row the keys go on from.</summary>
		public ExplorerNode? Cursor { get; set; }

		/// <summary>Whether the first row that was found gets marked.</summary>
		public bool Finds { get; set; }
		public string Folder { get; set; } = "\n";

		/// <summary>Names the areas of its rows; empty for the explorer.</summary>
		public string Key { get; init; } = "";
		public IReadOnlyList<SyncedFolder>? Synced { get; set; }
		public bool Stale { get; set; } = true;
	}

	/// <summary>What the output shows of a server.</summary>
	private sealed class OutputView() : ChatPane("output")
	{
		public string Tab { get; set; } = "";
		public string Wanted { get; set; } = "";
		public bool ToNc { get; set; }

		/// <summary>Whether the file transfers have their tab; it opens by itself when files are sent or fetched.</summary>
		public bool ShowsFiles { get; set; }

		/// <summary>The private conversations that are tabs, by account.</summary>
		public Dictionary<string, TalkView> Talks { get; } = new(StringComparer.OrdinalIgnoreCase);
	}

	/// <summary>A server the studio is connected to, or was until the connection got lost.</summary>
	private sealed class ServerTab(ServerConnection connection, ServerInfo info, string password, ServerArt art) : IDisposable
	{
		public ServerConnection Connection { get; } = connection;
		public ServerInfo Info { get; } = info;
		public string Password { get; } = password;
		public DateTime Since { get; } = DateTime.UtcNow;
		public ServerArt Art { get; } = art;
		public ExplorerTree Tree { get; } = new();
		public OutputView View { get; } = new();
		public HashSet<ServerScript> Published { get; } = [];
		public OutputLine? Last { get; set; }
		public bool News { get; set; }
		public string Name => Connection.Name;

		public void Dispose()
		{
			Art.Dispose();
			Connection.Dispose();
		}
	}

	/// <summary>The names of the servers that have a tab, in the order of the tabs.</summary>
	public IReadOnlyList<string> ServerNames => [.. _servers.Select(tab => tab.Name)];

	/// <summary>The servers that have a tab, in the order of the tabs.</summary>
	public IReadOnlyList<ServerConnection> Connections => [.. _servers.Select(tab => tab.Connection)];

	private ServerConnection? Server => _tab?.Connection;

	/// <summary>The server the explorer lists; null while it lists the files of this computer.</summary>
	private ServerConnection? ListedServer => _columnShowsOwn ? null : Server;

	private ExplorerTree Tree => _listTree ?? (_columnShowsOwn ? _ownTree : _tab?.Tree ?? _ownTree);

	private IEnumerable<ExplorerTree> Trees => _servers.Select(tab => tab.Tree).Prepend(_ownTree);

	private OutputView OutView => _tab?.View ?? _ownView;

	private ServerTab? TabNamed(string name) => _servers.Find(tab => tab.Name == name);

	private ServerConnection? ServerNamed(string name) => TabNamed(name)?.Connection;

	/// <summary>The connection to the server a path is on; null for a file of this computer or when that server has no tab.</summary>
	private ServerConnection? ServerAt(string path) => ServerPath.TryParse(path, out var name, out _) ? ServerNamed(name) : null;

	private ServerConnection OpenServer(string name) => ServerNamed(name) is { IsOpen: true } server ? server : throw new IOException(name + " is not connected.");

	/// <summary>The server a script belongs to; for scripts of this computer the one whose tab is shown.</summary>
	private ServerTab? TabOf(ScriptDoc sd) => sd.Server != "" ? TabNamed(sd.Server)
		: ServerPath.TryParse(sd.Owner is null ? sd.Path : PathOf(sd.Owner), out var name, out _) ? TabNamed(name) : _tab;

	/// <summary>Uses a server the user connected to: in the tab it had before, else in a new one.</summary>
	private void Attach(ServerConnection server, ServerInfo info, string password, bool show)
	{
		var at = _servers.FindIndex(tab => tab.Name == server.Name);
		var before = at < 0 ? null : _servers[at];
		if (before is not null)
		{
			server.Continue(before.Connection);
			EndServer(before);
		}
		if (_serverFiles.TryGetValue(server.Name, out var earlier))
			server.Files.Continue(earlier);
		_serverFiles[server.Name] = server.Files;
		if (_journals.TryGetValue(server.Name, out var journal))
			server.Tools.Journal.Continue(journal);
		_journals[server.Name] = server.Tools.Journal;
		foreach (var doc in Docs)
			if (ServerPath.TryParse(PathOf(doc), out var place, out var file) && place == server.Name)
				server.Files.Distrust(file, doc.Script?.Original);
		var tab = new ServerTab(server, info, password, new ServerArt(server.Files, (name, content) => UseServerFile(server.Name, name, content)));
		foreach (var (account, view) in before?.View.Talks ?? [])
			tab.View.Talks[account] = view;
		tab.View.Tab = before?.View.Tab ?? "";
		if (at < 0)
			_servers.Add(tab);
		else
			_servers[at] = tab;
		if (_artServer == server.Name)
			ShowArt("");
		_serverImages[server.Name] = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);
		FollowArt();
		server.Changed += () =>
		{
			tab.Tree.Stale = true;
			if (server.Output is [.., var last] && last != tab.Last)
			{
				tab.News |= tab != _tab && last.Source is OutputSource.Rc or OutputSource.Message;
				tab.Last = last;
			}
			KeepChannels(server);
			UpdateTray();
			Host.RequestFrame();
		};
		server.RightsChanged += () => tab.Tree.Roots.Where(root => root.Id == "files").ToList().ForEach(ReloadOpen);
		server.Alerted += PlayAlert;
		FollowPlayers(server);
		FollowSync(server);
		server.IsWatched = talk => FloatOf(talk) is not null || (tab == _tab && !OutputFolded && tab.View.Tab == TalkTab + talk.Account);
		server.Messaged += talk =>
		{
			tab.News |= tab != _tab;
			if (FloatOf(talk) is { } window)
				Raise(window);
		};
		server.Ended += reason => _status = "Disconnected from " + server.Name + ": " + reason;
		foreach (var channel in ChatChannels)
			Fire(() => server.JoinAsync(channel));
		KeepScriptHelp(tab);
		if (server.IsOpen)
			Fire(server.RefreshPlayersAsync);
		if (show || _tab == before)
		{
			ShowServer(tab);
			ShowExplorer = true;
			_columnShowsObjects = false;
		}
		UpdateTray();
		_status = "Connected to " + server.Name;
		Host.RequestFrame();
	}

	/// <summary>Shows the tab of a server; null when none is left.</summary>
	private void ShowServer(ServerTab? tab)
	{
		_tab = tab;
		_columnShowsOwn = false;
		if (tab is not null)
			tab.News = false;
		_helpVersion++;
		UpdateTray();
		Host.RequestFrame();
	}

	private void EndServer(ServerTab tab)
	{
		if (_backups.TryGetValue(tab.Name, out var backup))
			backup.Stop?.Cancel();
		tab.Dispose();
	}

	/// <summary>Ends the connection to a server and takes its tab away; open documents stay open.</summary>
	private void CloseServer(ServerTab tab)
	{
		var at = _servers.IndexOf(tab);
		if (at < 0)
			return;
		_servers.RemoveAt(at);
		EndSync(tab.Name);
		EndServer(tab);
		UpdateTray();
		(_explorerDrag, _dropAt) = (null, null);
		if (_tab == tab)
			ShowServer(_servers.Count == 0 ? null : _servers[Math.Min(at, _servers.Count - 1)]);
		FollowArt();
		_status = "Disconnected from " + tab.Name;
	}

	/// <summary>Ends all connections; open documents stay open.</summary>
	public void Disconnect()
	{
		foreach (var tab in _servers.ToList())
			CloseServer(tab);
	}

	private void AskToClose(ServerTab tab) =>
		AskBeforeLosing([.. Docs.Where(doc => OnServer(doc, tab.Name))], "Disconnect from " + tab.Name, () => AskToStopBackup("Disconnect", () => CloseServer(tab), tab.Name));

	/// <summary>Opens the window that connects to a server, or closes it.</summary>
	private void ToggleSignIn()
	{
		var was = ShowSignIn;
		CloseModals();
		if (!was)
			OpenSignIn();
	}

	/// <summary>The name of the server a document is a file or script of; empty for one of this computer.</summary>
	private static string ServerNameOf(Doc doc) => doc.Script is { Remote: not null } script ? script.Server : ServerPath.TryParse(doc.PicturePath != "" ? doc.PicturePath : PathOf(doc), out var server, out _) ? server : "";

	/// <summary>Whether a document is a file or script on a server, or on the one with a name.</summary>
	private static bool OnServer(Doc doc, string name = "") => ServerNameOf(doc) is { Length: > 0 } place && (name == "" || place == name);

	/// <summary>Asks the server whose pictures are shown for the files that are missing here.</summary>
	private void FollowArt()
	{
		if (_servers.Count == 0)
		{
			Assets.Wanted = null;
			return;
		}
		var context = SynchronizationContext.Current;
		void Want(string name) => TabNamed(_artServer)?.Art.Want(name);
		Assets.Wanted = name =>
		{
			if (!_artAsked.TryAdd(name, true))
				return;
			if (context is null)
				Want(name);
			else
				context.Post(_ => Want(name), null);
		};
	}

	private static bool UsesArt(Doc? doc) => doc is { Kind: not (DocKind.Script or DocKind.Picture or DocKind.Beautify or DocKind.Convert or DocKind.Panel) };

	/// <summary>Uses the pictures of the server the active document is on or synced from; another document of this computer gets those of the tab that is shown.</summary>
	private void SyncArt()
	{
		var used = HomeOf(_front);
		var front = used is not null && UsesArt(used == _view ? _activeDoc : used.Now.Shown) ? used : null;
		if (front != _view)
			return;
		var doc = UsesArt(_activeDoc) ? _activeDoc : null;
		if (doc is null && _syncedUsed == (_synced, _tab?.Name))
			return;
		var path = doc is null ? "" : PathOf(doc);
		var home = ServerPath.TryParse(path, out var name, out _) ? name : _synced.FirstOrDefault(folder => folder.Holds(path)) is { } around ? _servers.Find(tab => around.IsOf(tab.Name))?.Name ?? "" : null;
		var wanted = home is not null && (home == "" || _serverImages.ContainsKey(home)) ? home : _tab?.Name ?? _artServer;
		if (wanted != _artServer)
			ShowArt(wanted);
		UseSynced(path, home ?? _tab?.Name ?? "");
		if (doc is null || doc.ArtVersion == _artVersion)
			return;
		doc.ArtVersion = _artVersion;
		doc.Level?.ReloadTileset();
	}

	private void ShowArt(string server)
	{
		Assets.SwapCustomImages(_serverImages.TryGetValue(_artServer, out var before) ? before.Keys : [], _serverImages.TryGetValue(server, out var now) ? now : new Dictionary<string, byte[]>());
		Art.ForgetAnimations();
		_artAsked.Clear();
		_artServer = server;
		_artVersion++;
	}

	private void UseServerFile(string server, string name, byte[] content)
	{
		if (!_serverImages.TryGetValue(server, out var images))
			return;
		images[name] = content;
		if (server != _artServer)
			return;
		Assets.SetCustomImage(name, content);
		if (FileTypes.IsAnimation(name))
			Art.ForgetAnimations();
		foreach (var doc in Docs)
		{
			if (doc.Level is not { } level)
				continue;
			if (level.MainTileset is null || string.Equals(level.TilesetFile, name, StringComparison.OrdinalIgnoreCase))
				level.ReloadTileset();
			else
				level.Touch();
		}
		Host.RequestFrame();
	}

	/// <summary>Draws a tab for each server, the button that adds one and the tabs of the own files and the saved objects, in as many rows as they need; returns where they end.</summary>
	private int DrawServerTabs(UiContext c, RectI r, bool objects)
	{
		var height = c.Dp(27);
		int Wide(string text) => c.Measure(text, c.Metrics.BodySize, c.Metrics.FontName, 1 << 20, TextAlign.Start).X;
		int Extra(ServerTab tab) => c.Dp(ServerIcon(tab.Info) is null ? 48 : 69);
		var widths = _servers.Select(tab => Math.Min(r.Dx, Wide(tab.Name) + Extra(tab))).ToList();
		var (room, total) = (r.Dx - c.Dp(26), widths.Sum());
		if (total > room && total * 4 / 5 <= room)
			widths = [.. widths.Select(width => width * room / total)];
		widths.Add(c.Dp(26));
		widths.Add(Wide("My Files") + c.Dp(20));
		if (objects)
			widths.Add(Wide("Saved Objects") + c.Dp(20));
		var places = new List<RectI>();
		var at = r.Min;
		foreach (var width in widths)
		{
			if (at.X > r.Min.X && at.X + width > r.Max.X)
				at = new PointI(r.Min.X, at.Y + height);
			places.Add(RectI.From(at.X, at.Y, at.X + width, at.Y + height));
			at = new PointI(at.X + width, at.Y);
		}
		var end = at.Y + height + 1;
		c.Fill(RectI.From(r.Min.X, r.Min.Y, r.Max.X, end), c.Th.PanelHeader);
		c.Fill(RectI.From(r.Min.X, end - 1, r.Max.X, end), c.Th.Border);
		ServerTab? shown = null, closed = null;
		for (var index = 0; index < _servers.Count; index++)
		{
			var (tab, rect) = (_servers[index], places[index]);
			var server = tab.Connection;
			var active = tab == _tab && !_columnShowsObjects && !_columnShowsOwn;
			var close = RectI.From(rect.Max.X - c.Dp(22), rect.Min.Y + 4, rect.Max.X - c.Dp(4), rect.Max.Y - 4);
			var info = Area("server.tab:" + tab.Name).Update(c.Frame, rect, PointerCursor.Pointer);
			c.MarkRect("server.tab:" + tab.Name, rect);
			c.MarkRect("server.close:" + tab.Name, close);
			if (tab == _tab)
				c.MarkRect("explorer.disconnect", close);
			DrawTabBack(c, rect, active, info.Hover);
			var middle = rect.Min.Y + rect.Dy / 2;
			c.FillRounded(RectI.From(rect.Min.X + c.Dp(9), middle - 3, rect.Min.X + c.Dp(9) + 6, middle + 3), 3, !server.IsOpen ? c.Th.Error : server.HasScripts ? c.Th.Success : c.Th.Warning);
			var name = rect.Min.X + c.Dp(21);
			if (ServerIcon(tab.Info) is { } icon)
			{
				DrawServerIcon(c, icon, RectI.From(name, middle - c.Dp(8), name + c.Dp(16), middle + c.Dp(8)));
				name += c.Dp(21);
			}
			OneLine(c, RectI.From(name, rect.Min.Y, close.Min.X - 2, rect.Max.Y), tab.Name, c.Metrics.BodySize, active ? c.Th.TabActiveText : tab.News || server.Channels.Any(channel => channel.Unread > 0) ? c.Th.Accent : c.Th.TabText);
			var state = !server.IsOpen ? "Not connected" : server.HasScripts ? "" : server.NamesScripts ? "Connecting to NC..." : "No NPC server";
			var hint = rect.Dx >= Wide(tab.Name) + Extra(tab) ? state : state == "" ? tab.Name : tab.Name + ": " + state;
			if (info.Hover && hint != "" && !(info.Position + rect.Min).In(close))
				c.Tooltip(hint, info.Position + rect.Min);
			if (c.Button(Bs("server.close:" + tab.Name), close, "", new ButtonOptions { Kind = ButtonKind.Flat, Icon = Icon("times", c.Th.TextDim), IconSize = 9, Tooltip = "Disconnect from " + tab.Name }))
				closed = tab;
			else if (!HoldColumn(c, "server.tab:" + tab.Name, info, rect.Min, tab) && info.Clicked)
				shown = tab;
			if (_dropAt is not { } carried || !carried.In(rect) || active)
				_tabOver = _tabOver.Tab == tab ? default : _tabOver;
			else if (_tabOver.Tab != tab)
				_tabOver = (tab, c.Frame.Now);
			else if (c.Frame.Now - _tabOver.Since > OpensAfter)
				shown = tab;
		}
		var plus = places[_servers.Count];
		var add = RectI.From(plus.Min.X + 3, plus.Min.Y + 3, plus.Max.X - 1, plus.Max.Y - 3);
		c.MarkRect("server.add", add);
		if (c.Button(Bs("server.add"), add, "", new ButtonOptions { Kind = ButtonKind.Flat, Icon = Icon("plus", c.Th.TextDim), IconSize = 11, Tooltip = "Connect to another server" }))
			ToggleSignIn();
		bool Tab(string id, string label, RectI rect, bool active)
		{
			var info = Area(id).Update(c.Frame, rect, PointerCursor.Pointer);
			c.MarkRect(id, rect);
			DrawTabBack(c, rect, active, info.Hover);
			c.TextMid(rect, label, c.Metrics.BodySize, active ? c.Th.TabActiveText : c.Th.TabText, TextAlign.Center);
			return !HoldColumn(c, id, info, rect.Min) && info.Clicked;
		}
		var own = places[_servers.Count + 1];
		var ownShown = _columnShowsOwn && !_columnShowsObjects;
		_ownOver = _dropAt is { } over && over.In(own) && !ownShown ? _ownOver ?? c.Frame.Now : null;
		if (Tab("column:own", "My Files", own, ownShown) || c.Frame.Now - _ownOver > OpensAfter)
			(_columnShowsOwn, _columnShowsObjects) = (true, false);
		if (objects && Tab("column:objects", "Saved Objects", places[^1], _columnShowsObjects))
			_columnShowsObjects = true;
		if (shown is not null)
		{
			_columnShowsObjects = false;
			ShowServer(shown);
		}
		if (closed is not null)
			AskToClose(closed);
		return end;
	}

	private static void DrawTabBack(UiContext c, RectI rect, bool active, bool hover)
	{
		if (active)
		{
			c.Fill(rect, c.Th.TabActiveBg);
			c.Fill(RectI.From(rect.Min.X, rect.Max.Y - 2, rect.Max.X, rect.Max.Y), c.Th.Accent);
		}
		else if (hover)
		{
			c.Fill(rect, c.Th.TabHoverBg);
		}
	}
}
