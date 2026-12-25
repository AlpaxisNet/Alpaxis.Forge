using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Alpaxis.Forge.Formats;
using Alpaxis.Forge.Geometry;
using Alpaxis.Forge.Imaging;
using Alpaxis.Forge.Protocol.ListServer;
using Alpaxis.Forge.Protocol.Session;
using Alpaxis.Forge.Remote;
using Alpaxis.Forge.Text;
using Alpaxis.Forge.Theme;
using Alpaxis.Forge.UI.Toolkit;

namespace Alpaxis.Forge.UI.App;

public sealed partial class ForgeEditor
{
	private static readonly string[] ScriptFiles = [".gs", ".gs1", ".gs2", ".npc"];
	private readonly HashSet<string> _serverImages = new(StringComparer.OrdinalIgnoreCase);
	private readonly ButtonState _explorerSplitter = new();
	private readonly ButtonState _outputSplitter = new();
	private ServerConnection? _server;
	private ServerInfo? _serverInfo;
	private ServerArt? _serverArt;
	private readonly Dictionary<string, ServerStorage> _serverFiles = [];
	private bool _columnShowsObjects;

	/// <summary>Whether the explorer is shown.</summary>
	public bool ShowExplorer { get; set; } = true;

	/// <summary>The width of the explorer.</summary>
	public int ExplorerWidth { get; set; } = 250;

	/// <summary>The height of the output.</summary>
	public int OutputHeight { get; set; } = 170;

	/// <summary>Whether the output is folded to its header.</summary>
	public bool OutputFolded { get; set; }

	/// <summary>The name of the connected server; empty when there is none.</summary>
	public string ServerName => _server is { IsOpen: true } server ? server.Name : "";

	/// <summary>The chat channels and private chats that are open on the connected server.</summary>
	public IReadOnlyList<ChatChannel> Channels => _server?.Channels ?? [];

	/// <summary>The lines of the output.</summary>
	public IReadOnlyList<OutputLine> Output => _server?.Output ?? [];

	/// <summary>Draws the explorer, the output and, in the room they leave, the active document.</summary>
	private void DrawStudio(UiContext c, RectI body)
	{
		var split = c.Dp(4);
		var main = body;
		if (ShowExplorer)
		{
			var width = Math.Max(245, Math.Min(ExplorerWidth, body.Dx - 600));
			var column = RectI.From(body.Min.X, body.Min.Y, body.Min.X + width, body.Max.Y);
			DrawColumn(c, column);
			ExplorerWidth = Math.Max(245, ExplorerWidth + c.Splitter(_explorerSplitter, RectI.From(column.Max.X, body.Min.Y, column.Max.X + split, body.Max.Y), true));
			main = RectI.From(column.Max.X + split, body.Min.Y, body.Max.X, body.Max.Y);
		}
		if (_server is { } server)
		{
			var height = OutputFolded ? c.Dp(24) : Math.Max(c.Dp(60), Math.Min(OutputHeight, body.Dy - 300));
			var output = RectI.From(main.Min.X, main.Max.Y - height, main.Max.X, main.Max.Y);
			DrawOutput(c, output, server);
			if (!OutputFolded)
				OutputHeight = Math.Max(c.Dp(60), OutputHeight - c.Splitter(_outputSplitter, RectI.From(main.Min.X, output.Min.Y - split, main.Max.X, output.Min.Y), false));
			main = RectI.From(main.Min.X, main.Min.Y, main.Max.X, output.Min.Y - split);
		}
		c.WithClip(main, () => DrawDocument(c, main));
	}

	private void DrawColumn(UiContext c, RectI r)
	{
		c.Fill(r, c.Th.Panel);
		var level = ActiveLevel();
		if (level is null)
			_columnShowsObjects = false;
		var tabs = RectI.From(r.Min.X, r.Min.Y, r.Max.X, r.Min.Y + c.Dp(28));
		c.Fill(tabs, c.Th.PanelHeader);
		c.Fill(RectI.From(tabs.Min.X, tabs.Max.Y - 1, tabs.Max.X, tabs.Max.Y), c.Th.Border);
		var width = level is null ? r.Dx : r.Dx / 2;
		bool Tab(string id, string label, int index, bool active)
		{
			var rect = RectI.From(r.Min.X + index * width, tabs.Min.Y, r.Min.X + (index + 1) * width, tabs.Max.Y - 1);
			var info = Area(id).Update(c.Frame, rect, PointerCursor.Pointer);
			c.MarkRect(id, rect);
			if (active && level is not null)
			{
				c.Fill(rect, c.Th.TabActiveBg);
				c.Fill(RectI.From(rect.Min.X, rect.Max.Y - 2, rect.Max.X, rect.Max.Y), c.Th.Accent);
			}
			else if (info.Hover && level is not null)
			{
				c.Fill(rect, c.Th.TabHoverBg);
			}
			c.TextMid(rect, label, c.Metrics.BodySize, active ? c.Th.TabActiveText : c.Th.TabText, TextAlign.Center);
			return info.Clicked;
		}
		if (Tab("column:explorer", "Explorer", 0, !_columnShowsObjects))
			_columnShowsObjects = false;
		if (level is not null && Tab("column:objects", "Saved Objects", 1, _columnShowsObjects))
			_columnShowsObjects = true;
		var rest = RectI.From(r.Min.X, tabs.Max.Y, r.Max.X, r.Max.Y);
		if (_columnShowsObjects && level is not null)
			c.WithClip(rest, () => DrawObjectLibrary(c, rest, level));
		else
			DrawExplorer(c, rest);
	}

	private void ToggleExplorer()
	{
		ShowExplorer = !ShowExplorer;
		SaveSettings();
	}

	private void ToggleConnection()
	{
		if (_server is { } server)
		{
			AskBeforeLosing([.. Docs.Where(OnServer)], "Disconnect from " + server.Name, () => AskToStopBackup("Disconnect", Disconnect));
			return;
		}
		var was = ShowSignIn;
		CloseModals();
		if (!was)
			OpenSignIn();
	}

	/// <summary>Whether a document is a file or script on a server.</summary>
	private static bool OnServer(Doc doc) => doc.Script is { Remote: not null } || ServerPath.IsServer(PathOf(doc));

	private static string PathOf(Doc doc) => doc.Script?.Path ?? doc.Level?.Path ?? doc.GaniPath;

	/// <summary>The name of a document without the mark of unsaved changes; the names of weapons may start with that character too.</summary>
	private static string NameOf(Doc doc) => doc.Script?.Remote is { } script ? NameOf(script) : doc.Title.TrimStart('*');

	private static string NameOf(ServerScript script) => script.Name != "" ? script.Name : "NPC " + script.Id.ToString(CultureInfo.InvariantCulture);

	/// <summary>Whether closing a document loses work that is stored nowhere.</summary>
	private static bool Unsaved(Doc doc) => doc.Script is { Dirty: true, Owner: null } || (OnServer(doc) && (doc.Level is { Dirty: true } || doc.GaniDirty));

	/// <summary>Does something at once when no document would lose work, else after the user agreed.</summary>
	private void AskBeforeLosing(IReadOnlyList<Doc> docs, string what, Action act) => AskAbout([.. docs.Where(Unsaved)], what, act);

	private void AskAbout(List<Doc> unsaved, string what, Action act)
	{
		if (unsaved.Count == 0)
			act();
		else
			AskConfirm($"{(unsaved.Count == 1 ? NameOf(unsaved[0]) + " has" : unsaved.Count + " documents have")} unsaved changes. {what} anyway?", false, act);
	}

	/// <summary>Uses a server the user connected to.</summary>
	private void Attach(ServerConnection server, ServerInfo info)
	{
		Disconnect();
		foreach (var name in _serverImages)
			Assets.SetCustomImage(name, null);
		_serverImages.Clear();
		if (_serverFiles.TryGetValue(server.Name, out var earlier))
			server.Files.Continue(earlier);
		_serverFiles[server.Name] = server.Files;
		if (_journals.TryGetValue(server.Name, out var journal))
			server.Tools.Journal.Continue(journal);
		_journals[server.Name] = server.Tools.Journal;
		foreach (var doc in Docs)
			if (ServerPath.TryParse(PathOf(doc), out var place, out var file) && place == server.Name)
				server.Files.Distrust(file);
		_server = server;
		_serverInfo = info;
		var art = _serverArt = new ServerArt(server.Files, UseServerFile);
		var context = SynchronizationContext.Current;
		var asked = new ConcurrentDictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
		Assets.Wanted = name =>
		{
			if (!asked.TryAdd(name, true))
				return;
			if (context is null)
				art.Want(name);
			else
				context.Post(_ => art.Want(name), null);
		};
		Assets.ForgetImages("");
		server.Changed += () =>
		{
			_explorerStale = true;
			KeepChannels(server);
			Host.RequestFrame();
		};
		server.Alerted += PlayAlert;
		server.Ended += reason => _status = "Disconnected from " + server.Name + ": " + reason;
		foreach (var channel in ChatChannels)
			Fire(() => server.JoinAsync(channel));
		KeepScriptHelp(server);
		ResetExplorer();
		foreach (var level in Docs.Select(doc => doc.Level).OfType<Alpaxis.Forge.Editing.LevelDocument>().Where(level => level.Tileset is null))
			level.ReloadTileset();
		ShowExplorer = true;
		_columnShowsObjects = false;
		_status = "Connected to " + server.Name;
		Host.RequestFrame();
	}

	/// <summary>Ends the connection; open documents stay open.</summary>
	public void Disconnect()
	{
		if (_server is not { } server)
			return;
		Assets.Wanted = null;
		_serverArt?.Dispose();
		_serverArt = null;
		_server = null;
		_backupStop?.Cancel();
		server.Dispose();
		ResetExplorer();
		_status = "Disconnected from " + server.Name;
	}

	private void UseServerFile(string name, byte[] content)
	{
		_serverImages.Add(name);
		Assets.SetCustomImage(name, content);
		foreach (var doc in Docs)
		{
			if (doc.Level is not { } level)
				continue;
			if (level.Tileset is null || string.Equals(level.TilesetFile, name, StringComparison.OrdinalIgnoreCase))
				level.ReloadTileset();
			else
				level.Touch();
		}
		Host.RequestFrame();
	}

	/// <summary>Makes the next read of a server file the one its changes are compared with, unless an open map holds the file.</summary>
	private void ReadAnew(string path)
	{
		if (ServerPath.TryParse(path, out _, out var file) && !Docs.Any(doc => doc.Level is { } level && level.Members.Any(member => member.Path == path)))
			_server?.Files.Forget(file);
	}

	private ServerConnection OpenServer(string name) => _server is { IsOpen: true } server && server.Name == name ? server : throw new System.IO.IOException(name + " is not connected.");

	/// <summary>Opens a script of the connected server in a tab, or shows its tab.</summary>
	/// <param name="script">The script.</param>
	/// <param name="then">What to do once it is shown.</param>
	public void OpenServerScript(ServerScript script, Action<ScriptDoc>? then = null)
	{
		if (_server is not { } server)
			return;
		var open = Docs.FindIndex(doc => doc.Script is { Remote: { } remote } sd && sd.Server == server.Name && remote.Kind == script.Kind && remote.Id == script.Id && remote.Name == script.Name);
		if (open >= 0)
		{
			Active = open;
			then?.Invoke(Docs[open].Script!);
			return;
		}
		_status = "Opening " + NameOf(script);
		Fire(async () =>
		{
			var text = await server.ReadScriptAsync(script).ConfigureAwait(true);
			var opened = new ScriptDoc { Remote = script, Server = server.Name, Opened = text, Editor = NewScriptEditor(text.Text) };
			OpenDocument(new Doc { Kind = DocKind.Script, Title = NameOf(script), Script = opened });
			then?.Invoke(opened);
			_status = "Opened " + NameOf(script);
		});
	}

	/// <summary>Opens a file of the explorer in the editor for its type.</summary>
	public void OpenStudioFile(string path)
	{
		var name = GoPath.Base(path);
		var extension = GoPath.Ext(name).ToLowerInvariant();
		_status = "Opening " + name;
		Fire(async () =>
		{
			if (FileTypes.All.Contains(extension))
			{
				await OpenFileDataAsync(name, path, []).ConfigureAwait(true);
				if (_status.StartsWith("Open failed", StringComparison.Ordinal))
					_server?.Report(_status);
				return;
			}
			var open = Docs.FindIndex(doc => doc.PicturePath == path || doc.Script?.Path == path);
			if (open >= 0)
			{
				Active = open;
				return;
			}
			ReadAnew(path);
			var data = await Storage.ReadAsync(path).ConfigureAwait(true) ?? throw new System.IO.FileNotFoundException(name + " does not exist any more.");
			if (extension is ".png" or ".gif" or ".jpg" or ".jpeg" or ".bmp" or ".mng" or ".webp")
				OpenDocument(new Doc { Kind = DocKind.Picture, Title = name, PicturePath = path, Picture = ImageCodec.Decode(data) ?? throw new System.IO.InvalidDataException(name + " is not a picture that can be shown.") });
			else if (Array.IndexOf(data, (byte)0) >= 0)
				throw new System.IO.InvalidDataException(name + " is not a text, and there is no editor for it.");
			else
				OpenText(name, path, data, extension);
			_status = "Opened " + name;
		});
	}

	private void OpenText(string name, string path, byte[] data, string extension)
	{
		var text = ByteText.Decode(data);
		var editor = NewScriptEditor(text);
		if (Array.IndexOf(ScriptFiles, extension) < 0)
			editor.Tokens = [];
		OpenDocument(new Doc { Kind = DocKind.Script, Title = name, Script = new ScriptDoc { Path = path, Plain = Array.IndexOf(ScriptFiles, extension) < 0, Returns = text.Contains("\r\n", StringComparison.Ordinal), Original = text, Editor = editor } });
	}

	/// <summary>Saves a text file or a script of the server.</summary>
	private void SaveText(Doc doc, ScriptDoc sd, bool overwrite) => Fire(async () =>
	{
		try
		{
			await SaveTextAsync(doc, sd, overwrite).ConfigureAwait(true);
			_status = "Saved " + NameOf(doc);
		}
		catch (ServerFileChangedException change)
		{
			AskReplace(change, () => SaveText(doc, sd, true));
		}
	});

	private async Task SaveTextAsync(Doc doc, ScriptDoc sd, bool overwrite)
	{
		var text = sd.Editor.Text;
		if (sd.Remote is { } script)
			sd.Opened = await OpenServer(sd.Server).WriteScriptAsync(script, sd.Opened!, text, overwrite).ConfigureAwait(true);
		else
			await Storage.WriteAsync(sd.Path, ByteText.Encode(sd.Returns ? text.Replace("\n", "\r\n", StringComparison.Ordinal) : text)).ConfigureAwait(true);
		if (sd.Remote is null)
			sd.Original = text;
		if (sd.Editor.Text != text)
			return;
		sd.Dirty = false;
		doc.Title = NameOf(doc);
	}

	/// <summary>Saves a file; when someone else changed it on the server the user decides whether it is replaced.</summary>
	private void SaveTo(Func<Task> save) => Fire(async () =>
	{
		try
		{
			await save().ConfigureAwait(true);
		}
		catch (ServerFileChangedException change)
		{
			AskReplace(change, () => SaveTo(save));
		}
	});

	private void AskReplace(ServerFileChangedException change, Action replace)
	{
		_status = change.Message;
		_server?.Report(change.Message);
		AskConfirm($"{GoPath.Base(change.Path)}{change.What} Replace it with yours?", false, () =>
		{
			_server?.Files.Forget(change.Path);
			replace();
		});
	}

	private static string ScriptPlace(ScriptDoc sd, Doc doc) => sd.Remote is { } script ? $"{script.Kind} on {sd.Server}"
		: ServerPath.TryParse(sd.Path, out var server, out var file) ? $"{file} on {server}"
		: sd.Path != "" ? sd.Path : GoPath.Base(doc.Title);

	private void DrawPicture(UiContext c, RectI r, Doc doc)
	{
		var bar = c.Dp(52);
		var tabs = c.Dp(32);
		DrawMainToolbar(c, RectI.From(r.Min.X, r.Min.Y, r.Max.X, r.Min.Y + bar));
		DrawDocTabs(c, RectI.From(r.Min.X, r.Min.Y + bar, r.Max.X, r.Min.Y + bar + tabs));
		var area = RectI.From(r.Min.X, r.Min.Y + bar + tabs, r.Max.X, r.Max.Y - c.Dp(24));
		var status = RectI.From(r.Min.X, area.Max.Y, r.Max.X, r.Max.Y);
		c.Fill(area, c.Th.CanvasVoid);
		c.Fill(status, c.Th.PanelHeader);
		if (doc.Picture is not { } picture)
			return;
		var fit = Math.Min((area.Dx - 40) / (double)picture.Width, (area.Dy - 40) / (double)picture.Height);
		var zoom = fit >= 1 ? Math.Min(8, Math.Floor(fit)) : fit;
		var (width, height) = (Math.Max(1, (int)(picture.Width * zoom)), Math.Max(1, (int)(picture.Height * zoom)));
		var at = new PointI(area.Min.X + (area.Dx - width) / 2, area.Min.Y + (area.Dy - height) / 2);
		var rect = RectI.From(at.X, at.Y, at.X + width, at.Y + height);
		c.Checkerboard(rect, new Rgba(0x3a, 0x3a, 0x3a), new Rgba(0x48, 0x48, 0x48), 8);
		c.DrawImage(picture, rect, zoom >= 1);
		c.TextMid(RectI.From(status.Min.X + 8, status.Min.Y, status.Max.X - 8, status.Max.Y), $"{picture.Width} x {picture.Height}", c.Metrics.SmallSize, c.Th.Text, TextAlign.Start);
	}
}
