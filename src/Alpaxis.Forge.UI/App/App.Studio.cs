using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Alpaxis.Forge.Editing;
using Alpaxis.Forge.Formats;
using Alpaxis.Forge.Geometry;
using Alpaxis.Forge.Imaging;
using Alpaxis.Forge.Protocol.ListServer;
using Alpaxis.Forge.Protocol.Session;
using Alpaxis.Forge.Remote;
using Alpaxis.Forge.Scripts;
using Alpaxis.Forge.Text;
using Alpaxis.Forge.Theme;
using Alpaxis.Forge.UI.Toolkit;

namespace Alpaxis.Forge.UI.App;

public sealed partial class ForgeEditor
{
	private static readonly string[] ScriptFiles = [".gs", ".gs1", ".gs2", ".npc"];
	private readonly ButtonState _explorerSplitter = new();
	private readonly ButtonState _outputSplitter = new();
	private bool _columnShowsObjects;
	private bool _columnShowsOwn;

	/// <summary>Whether the explorer is shown.</summary>
	public bool ShowExplorer { get; set; } = true;

	/// <summary>The width of the explorer.</summary>
	public int ExplorerWidth { get; set; } = 250;

	/// <summary>The height of the output.</summary>
	public int OutputHeight { get; set; } = 170;

	/// <summary>Whether the output is folded to its header.</summary>
	public bool OutputFolded { get; set; }

	/// <summary>The name of the connected server whose tab is shown; empty when there is none.</summary>
	public string ServerName => Server is { IsOpen: true } server ? server.Name : "";

	/// <summary>The chat channels and private chats that are open on the server whose tab is shown.</summary>
	public IReadOnlyList<ChatChannel> Channels => Server?.Channels ?? [];

	/// <summary>The lines of the output.</summary>
	public IReadOnlyList<OutputLine> Output => Server?.Output ?? [];

	/// <summary>Draws the explorer, the output and, in the room they leave, the active document.</summary>
	private void DrawStudio(UiContext c, RectI body)
	{
		SyncArt();
		var split = c.Dp(4);
		var main = body;
		_studioBody = body;
		(_stripWidth, _columnLeast) = (c.Dp(46), c.Dp(130));
		if (ShowExplorer)
		{
			var right = ExplorerRight;
			var column = ColumnAt(body, right);
			if (IsStrip)
				DrawStrip(c, column);
			else
				c.WithClip(column, () => DrawColumn(c, column));
			var edge = right ? column.Min.X - split : column.Max.X;
			var moved = c.Splitter(_explorerSplitter, RectI.From(edge, body.Min.Y, edge + split, body.Max.Y), true);
			ExplorerWidth = Math.Max(_stripWidth, ExplorerWidth + (right ? -moved : moved));
			if (IsStrip && !_explorerSplitter.Area.IsHeld)
				ExplorerWidth = _stripWidth;
			main = right ? RectI.From(body.Min.X, body.Min.Y, edge, body.Max.Y) : RectI.From(edge + split, body.Min.Y, body.Max.X, body.Max.Y);
		}
		var alone = Compact && Active < 0;
		if (alone && Server is null)
		{
			DrawCompactEmpty(c, main);
			return;
		}
		if (Server is { } server)
		{
			var height = alone ? main.Dy : OutputFolded ? c.Dp(24) : Math.Max(c.Dp(60), Math.Min(OutputHeight, body.Dy - (Compact ? c.Dp(180) : 300)));
			var output = RectI.From(main.Min.X, main.Max.Y - height, main.Max.X, main.Max.Y);
			DrawOutput(c, output, server);
			if (alone)
				return;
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
		_columnShowsOwn &= _servers.Count > 0;
		var rest = RectI.From(r.Min.X, _servers.Count > 0 ? DrawServerTabs(c, r, level is not null) : DrawOwnTabs(c, r, level is not null), r.Max.X, r.Max.Y);
		if (_columnShowsObjects && level is not null)
			c.WithClip(rest, () => DrawObjectLibrary(c, rest, level));
		else
			DrawExplorer(c, rest);
	}

	/// <summary>Draws the heading of the explorer while there is no server; returns where it ends.</summary>
	private int DrawOwnTabs(UiContext c, RectI r, bool objects)
	{
		var tabs = RectI.From(r.Min.X, r.Min.Y, r.Max.X, r.Min.Y + c.Dp(28));
		c.Fill(tabs, c.Th.PanelHeader);
		c.Fill(RectI.From(tabs.Min.X, tabs.Max.Y - 1, tabs.Max.X, tabs.Max.Y), c.Th.Border);
		var width = objects ? r.Dx / 2 : r.Dx;
		bool Tab(string id, string label, int index, bool active)
		{
			var rect = RectI.From(r.Min.X + index * width, tabs.Min.Y, r.Min.X + (index + 1) * width, tabs.Max.Y - 1);
			var info = Area(id).Update(c.Frame, rect, PointerCursor.Pointer);
			c.MarkRect(id, rect);
			if (objects)
				DrawTabBack(c, rect, active, info.Hover);
			c.TextMid(rect, label, c.Metrics.BodySize, active ? c.Th.TabActiveText : c.Th.TabText, TextAlign.Center);
			return !HoldColumn(c, id, info, rect.Min) && info.Clicked;
		}
		if (Tab("column:explorer", "Explorer", 0, !_columnShowsObjects))
			_columnShowsObjects = false;
		if (objects && Tab("column:objects", "Saved Objects", 1, _columnShowsObjects))
			_columnShowsObjects = true;
		return tabs.Max.Y;
	}

	private void ToggleExplorer()
	{
		ShowExplorer = !ShowExplorer;
		SaveSettings();
	}

	private static string PathOf(Doc doc) => doc.Script?.Path ?? doc.Level?.Path ?? doc.Tileset?.Path ?? doc.Package?.Path ?? doc.GaniPath;

	/// <summary>The name of a document without the mark of unsaved changes; the names of weapons may start with that character too.</summary>
	private static string NameOf(Doc doc) => doc.Script?.Remote is { } script ? NameOf(script) : doc.Title.TrimStart('*');

	private static string NameOf(ServerScript script) => script.Name != "" ? script.Name : "NPC " + script.Id.ToString(CultureInfo.InvariantCulture);

	/// <summary>Whether closing a document loses work that is stored nowhere.</summary>
	private static bool Unsaved(Doc doc) => doc.Script is { Dirty: true, Owner: null } || doc.Tileset is { Dirty: true } || doc.Package is { Dirty: true } || (OnServer(doc) && (doc.Level is { Dirty: true } || doc.GaniDirty));

	/// <summary>Does something at once when no document would lose work, else after the user agreed.</summary>
	private void AskBeforeLosing(IReadOnlyList<Doc> docs, string what, Action act) => AskAbout([.. docs.Where(Unsaved)], what, act);

	private void AskAbout(List<Doc> unsaved, string what, Action act)
	{
		if (unsaved.Count == 0)
			act();
		else
			AskConfirm($"{(unsaved.Count == 1 ? NameOf(unsaved[0]) + " has" : unsaved.Count + " documents have")} unsaved changes. {what} anyway?", false, act);
	}

	/// <summary>Makes the next read of a server file the one its changes are compared with, unless an open map holds the file.</summary>
	private void ReadAnew(string path)
	{
		if (ServerPath.TryParse(path, out _, out var file) && !Docs.Any(doc => doc.Level is { } level && level.AllMembers().Any(member => member.Path == path)))
			ServerAt(path)?.Files.Forget(file);
	}

	/// <summary>Compares later changes of a server's level or map with what was just read, except for files another tab has open.</summary>
	/// <param name="read">The level or map that was read.</param>
	/// <param name="shown">The one of a tab it takes the place of.</param>
	private void RenewFiles(LevelDocument read, LevelDocument? shown = null)
	{
		if (ServerAt(read.Path) is not { } server)
			return;
		var open = Docs.Where(doc => doc.Level is null || doc.Level != shown).SelectMany(doc => (doc.Level?.AllMembers().Select(member => member.Path) ?? []).Prepend(PathOf(doc))).ToHashSet(StringComparer.OrdinalIgnoreCase);
		foreach (var path in read.AllMembers().Select(member => member.Path).Prepend(read.Path))
			if (!open.Contains(path) && ServerPath.TryParse(path, out _, out var file))
				server.Files.Renew(file);
	}

	/// <summary>Opens a script of a server in a tab, or shows its tab.</summary>
	/// <param name="script">The script.</param>
	/// <param name="then">What to do once it is shown.</param>
	/// <param name="on">The server; null for the one whose tab is shown.</param>
	public void OpenServerScript(ServerScript script, Action<ScriptDoc>? then = null, ServerConnection? on = null)
	{
		if ((on ?? Server) is not { } server)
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
			KeepCopy(server, copies => copies.PathOf(server.Name, script, false), text.Text);
			var opened = new ScriptDoc { Remote = script, Server = server.Name, Opened = text, Editor = NewScriptEditor(text.Text) };
			var doc = new Doc { Kind = DocKind.Script, Title = NameOf(script), Script = opened };
			OpenDocument(doc);
			then?.Invoke(opened);
			_status = "Opened " + NameOf(script);
			FollowExternal(doc);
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
					(ServerAt(path) ?? Server)?.Report(_status);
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
			editor.Tokens = TextColors(path, editor.Text);
		editor.ReadOnly = ServerPath.TryParse(path, out _, out var file) && ServerTexts.IsFixed(file);
		if (IsServerText(path) && ServerAt(path) is { } server)
			KeepCopy(server, copies => copies.PathOf(server.Name, file, false), text);
		var doc = new Doc { Kind = DocKind.Script, Title = name, Script = new ScriptDoc { Path = path, Plain = Array.IndexOf(ScriptFiles, extension) < 0, Returns = text.Contains("\r\n", StringComparison.Ordinal), Original = text, Editor = editor } };
		OpenDocument(doc);
		FollowExternal(doc);
	}

	/// <summary>The colored parts of a text that is not a script; only the texts a server keeps beside its files have some.</summary>
	private static List<SyntaxToken> TextColors(string path, string text) => ServerPath.TryParse(path, out _, out var file) ? ServerTexts.Tokens(file, text) : [];

	/// <summary>Keeps a copy of a text of a server; a text without a place for one is left out.</summary>
	private void KeepCopy(ServerConnection server, Func<EditorCopies, string> place, string text)
	{
		if (Logins is null || place(new EditorCopies(Logins.Folder)) is not { Length: > 0 } path)
			return;
		Fire(async () =>
		{
			try
			{
				await EditorCopies.KeepAsync(path, text).ConfigureAwait(true);
			}
			catch (Exception failure) when (failure is System.IO.IOException or UnauthorizedAccessException)
			{
				server.Report("No copy was kept: " + failure.Message);
			}
		});
	}

	/// <summary>The copy of a script or text of a server; empty when there is no place for one.</summary>
	private static string CopyOf(EditorCopies copies, ScriptDoc sd, bool sent) => sd.Remote is { } script ? copies.PathOf(sd.Server, script, sent)
		: ServerPath.TryParse(sd.Path, out var server, out var file) && ServerTexts.Is(file) ? copies.PathOf(server, file, sent) : "";

	/// <summary>Saves a text file or a script of the server.</summary>
	private void SaveText(Doc doc, ScriptDoc sd, bool overwrite) => Fire(() => TrySaveTextAsync(doc, sd, overwrite));

	/// <summary>Saves a text file or a script of the server; false when the user is asked first because it was changed there.</summary>
	private async Task<bool> TrySaveTextAsync(Doc doc, ScriptDoc sd, bool overwrite)
	{
		try
		{
			await SaveTextAsync(doc, sd, overwrite).ConfigureAwait(true);
			_status = "Saved " + NameOf(doc);
			return true;
		}
		catch (ServerFileChangedException change)
		{
			AskReplace(change, TabOf(sd)?.Connection, () => SaveText(doc, sd, true));
			return false;
		}
	}

	private async Task SaveTextAsync(Doc doc, ScriptDoc sd, bool overwrite)
	{
		var text = sd.Editor.Text;
		if (TabOf(sd)?.Connection is { } on && (sd.Remote is not null || IsServerText(sd.Path)))
			KeepCopy(on, copies => CopyOf(copies, sd, true), text);
		if (sd.Remote is { } script)
			sd.Opened = await OpenServer(sd.Server).WriteScriptAsync(script, sd.Opened!, text, overwrite).ConfigureAwait(true);
		else if (overwrite && IsServerText(sd.Path) && ServerPath.TryParse(sd.Path, out var server, out var file))
			await OpenServer(server).Files.WriteAsync(file, ByteText.Encode(text), true).ConfigureAwait(true);
		else
			await SaveAsync(doc, () => Storage.WriteAsync(sd.Path, ByteText.Encode(sd.Returns ? text.Replace("\n", "\r\n", StringComparison.Ordinal) : text))).ConfigureAwait(true);
		if (sd.Remote is null)
			sd.Original = text;
		if (sd.External is { } external)
			await external.WriteAsync(text).ConfigureAwait(true);
		if (sd.Editor.Text != text)
			return;
		sd.Dirty = false;
		doc.Title = NameOf(doc);
	}

	/// <summary>Saves a file; when someone else changed it on the server the user decides whether it is replaced.</summary>
	/// <param name="path">The file.</param>
	/// <param name="save">Saves it.</param>
	private void SaveTo(string path, Func<Task> save) => Fire(async () =>
	{
		try
		{
			await save().ConfigureAwait(true);
		}
		catch (ServerFileChangedException change)
		{
			AskReplace(change, ServerAt(path), () => SaveTo(path, save));
		}
	});

	private void AskReplace(ServerFileChangedException change, ServerConnection? server, Action replace)
	{
		_status = change.Message;
		server?.Report(change.Message);
		AskConfirm($"{GoPath.Base(change.Path)}{change.What} Replace it with yours?", false, () =>
		{
			if (!ServerTexts.Is(change.Path))
				server?.Files.Forget(change.Path);
			replace();
		});
	}

	private static string ScriptPlace(ScriptDoc sd, Doc doc) => sd.Remote is { } script ? $"{script.Kind} on {sd.Server}"
		: ServerPath.TryParse(sd.Path, out var server, out var file) ? $"{file} on {server}"
		: sd.Path != "" ? sd.Path : GoPath.Base(doc.Title);

	private void DrawPicture(UiContext c, RectI r, Doc doc)
	{
		var bar = Compact ? 0 : c.Dp(52);
		var tabs = c.Dp(32);
		if (!Compact)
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
		if (!IsSheet(picture))
			return;
		var make = RectI.From(status.Max.X - LabelWidth(c, "Make a Tileset Definition") - c.Dp(8), status.Min.Y + 2, status.Max.X - c.Dp(8), status.Max.Y - 2);
		c.MarkRect("picture.tileset", make);
		if (c.Button(Bs("picture.tileset"), make, "Make a Tileset Definition", new ButtonOptions { Kind = ButtonKind.Small, Tooltip = "Say what each tile of this picture does" }))
			_tilesetPicture = doc.PicturePath;
	}
}
