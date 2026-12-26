using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Alpaxis.Forge.Formats;
using Alpaxis.Forge.Geometry;
using Alpaxis.Forge.Imaging;
using Alpaxis.Forge.Protocol.Session;
using Alpaxis.Forge.Remote;
using Alpaxis.Forge.Text;
using Alpaxis.Forge.UI.Toolkit;

namespace Alpaxis.Forge.UI.App;

public sealed partial class ForgeEditor
{
	private readonly List<(string Label, Action? Run, bool Danger, PixelImage? Icon)> _explorerItems = [];
	private string? _explorerCopied;
	private ServerConnection? _menuServer;
	private string[] _newNpc = ["", "OBJECT", "onlinestartlocal.nw", "30.5", "30"];

	private void AddItem(string label, Action run, bool danger = false) => _explorerItems.Add((label, run, danger, null));

	private void AddPictured(string label, PixelImage? icon, Action run) => _explorerItems.Add((label, run, false, icon));

	private void AddLine()
	{
		if (_explorerItems.Count > 0 && _explorerItems[^1].Run is not null)
			_explorerItems.Add(("", null, false, null));
	}

	private void OpenExplorerMenu(UiContext c, ExplorerNode node, PointI at)
	{
		FillExplorerMenu(node);
		ShowItems(c, at);
	}

	private void FillExplorerMenu(ExplorerNode node)
	{
		_explorerItems.Clear();
		_menuServer = Server;
		void Add(string label, Action run) => AddItem(label, run);
		switch (node.Kind)
		{
			case NodeKind.File:
				AddFileItems(FilesWith(node), AddItem, AddLine);
				break;
			case NodeKind.Folder:
				AddFolderItems(node, AddItem, AddLine);
				break;
			case NodeKind.Group:
				AddGroupItems(node, AddItem);
				if (_menuServer is { } lists && node.Id is not ("Players" or "Staff"))
					Add("Open in a Window", () => OpenList(lists, node.Label));
				break;
			case NodeKind.Script:
				AddScriptItems(node.Script!, AddItem, AddLine);
				break;
			case NodeKind.Player:
				AddPlayerItems(node.Label, node.Player, node.Talk, AddItem, AddLine);
				break;
			case NodeKind.Channel:
				Add("Join", () => OpenNode(node));
				Add("Copy Name", () => CopyOut(node.Label));
				break;
			case NodeKind.Elsewhere:
				Add(node.Open ? "Hide Players" : "Show Players", () => ToggleNode(node));
				Add("Copy Name", () => CopyOut(node.Label));
				break;
			case NodeKind.Text:
				Add("Open", () => OpenNode(node));
				break;
		}
	}

	/// <summary>Opens the menu with the entries that were added.</summary>
	private void ShowItems(UiContext c, PointI at)
	{
		if (_explorerItems.Count == 0)
			return;
		var lines = _explorerItems.Count(item => item.Run is null);
		var height = 10 + 26 * (_explorerItems.Count - lines) + 8 * lines;
		var width = Math.Max(170, 48 + _explorerItems.Max(item => c.Measure(item.Label, c.Metrics.BodySize, c.Metrics.FontName, 1 << 20, TextAlign.Start).X));
		var x = Math.Max(_room.Min.X, Math.Min(at.X, _room.Max.X - width - 4));
		var y = Math.Max(_room.Min.Y, Math.Min(at.Y, _room.Max.Y - height - 4));
		Menu = "explorer";
		MenuRect = RectI.From(x, y, x + width, y + height);
		_menuSeen = "";
		c.Invalidate();
	}

	private void DrawExplorerMenu(UiContext c)
	{
		var index = c.DrawMenu(Bs("popupMenu"), MenuRect, [.. _explorerItems.Select(item => new MenuItem { Label = item.Label, Icon = item.Icon ?? MenuIcon(item.Label, item.Danger), Enabled = true, Danger = item.Danger, Separator = item.Run is null })], MenuKind.Tool);
		if (index < 0 || index >= _explorerItems.Count)
			return;
		Menu = "";
		var (x, y) = c.Frame.Router.Position;
		_beside = RectI.From((int)x, (int)y, (int)x, (int)y);
		_explorerItems[index].Run?.Invoke();
		_beside = null;
		TakeCopied(c);
	}

	/// <summary>Puts what an entry copied on the clipboard.</summary>
	private void TakeCopied(UiContext c)
	{
		if (_explorerCopied is { } copied)
			(c.Frame.Keys.ClipboardOut, _explorerCopied) = (copied, null);
	}

	private void CopyOut(string text)
	{
		_explorerCopied = text;
		_status = "Copied " + (text.Contains('\n', StringComparison.Ordinal) ? "the names" : text);
	}

	private void AddFileItems(List<ExplorerNode> files, Action<string, Action, bool> add, Action line)
	{
		void Add(string label, Action run) => add(label, run, false);
		var many = files.Count > 1;
		var these = many ? string.Create(CultureInfo.InvariantCulture, $" {files.Count} Files") : "";
		var remote = ServerPath.IsServer(files[0].Path);
		Add("Open" + these, () => files.ForEach(OpenNode));
		line();
		if (remote)
			Add("Download" + these + "...", () => DownloadFiles(files));
		else if (_menuServer is { IsOpen: true })
			Add("Upload" + these + "...", () => AskUpload(files));
		var levels = files.Where(file => FileTypes.IsLevel(file.Label)).Select(file => file.Label).ToList();
		if (remote && !many && levels.Count == 1 && _menuServer is { HasScripts: true })
			Add("List Its NPCs", () => OpenServerText(ServerTexts.NpcsOf(levels[0])));
		if (remote && levels.Count > 0)
			Add(levels.Count == 1 ? "Update Level for Players" : string.Create(CultureInfo.InvariantCulture, $"Update {levels.Count} Levels for Players"), () => UpdateLevels(_menuServer, levels));
		var older = files.Where(file => FormatConversion.CanConvert(file.Label)).ToList();
		if (older.Count == 1)
			Add(FileTypes.IsMap(older[0].Label) ? "Convert Map and Levels..." : "Convert to " + GoPath.Ext(FormatConversion.NewName(older[0].Label)), () => ConvertFile(older[0].Path));
		else if (older.Count > 1)
			Add(string.Create(CultureInfo.InvariantCulture, $"Convert {older.Count} Files..."), () => OpenConvert(older[0].Path, [.. older.Select(file => file.Path)]));
		if (!many && SetshapeImageExtensions.Contains(GoPath.Ext(files[0].Label).ToLowerInvariant()))
			Add("Make a Tileset Definition...", () => _tilesetPicture = files[0].Path);
		OfferPackage([.. files.Select(file => file.Path)], Add);
		line();
		AddChanges(files, add);
		line();
		Add(many ? "Copy Names" : "Copy Name", () => CopyOut(string.Join('\n', files.Select(file => file.Label))));
		Add(many ? "Copy Paths" : "Copy Path", () => CopyOut(string.Join('\n', files.Select(file => PlaceOf(file.Path)))));
		if (!remote && Host.CanChooseFolder)
			Add("Show in Folder", () => Host.OpenFolder(files[0].Parent!.Path));
	}

	/// <summary>A path as the user knows it: without the server when it is on one.</summary>
	private static string PlaceOf(string path) => ServerPath.TryParse(path, out _, out var place) ? place : path;

	private void AddFolderItems(ExplorerNode folder, Action<string, Action, bool> add, Action line)
	{
		void Add(string label, Action run) => add(label, run, false);
		var remote = ServerPath.IsServer(folder.Path);
		if (HoldsFiles(folder))
		{
			if (remote)
				Add("Upload Files...", () => UploadInto(folder));
			Add("New File...", () => AskNewFile(folder));
			if (!remote && _own is not null)
				Add("New Folder...", () => AskNewFolder(folder));
			line();
		}
		Add("Refresh", () =>
		{
			folder.Open = true;
			Reload(folder);
		});
		Add("Show Thumbnails", () => OpenThumbnails(folder));
		Add("Convert Files in Here...", () => OpenConvert(folder.Path));
		if (HoldsFiles(folder))
			OfferPackage([folder.Path], Add);
		if (folder.Id == "files" && CanSync)
			Add("Back Up All Files...", () => OpenSync(Server, BackupPage));
		if (folder.Id == "files" && Host.CanChooseFolder && Server is { } server)
			Add("Find Missing Files...", () => OpenMissing(server));
		if (CanSync && (folder.Id == "files" || IsSynced(folder)) && Server is { } synced)
			Add("Backup and Sync...", () => OpenSync(synced));
		line();
		AddChanges([folder], add);
		line();
		Add("Copy Name", () => CopyOut(folder.Label));
		if (HoldsFiles(folder))
			Add("Copy Path", () => CopyOut(PlaceOf(folder.Path)));
		if (!remote && Host.CanChooseFolder)
			Add("Show in Folder", () => Host.OpenFolder(folder.Path));
	}

	private void AddGroupItems(ExplorerNode group, Action<string, Action, bool> add)
	{
		var scripts = _menuServer is { HasScripts: true };
		if (group.Id == "Weapons" && scripts)
			add("New Weapon...", () => AskNewScript(ScriptKind.Weapon), false);
		else if (group.Id == "Classes" && scripts)
			add("New Class...", () => AskNewScript(ScriptKind.Class), false);
		else if (group.Id == "NPCs" && scripts)
		{
			add("New NPC...", AskNewNpc, false);
			add("Loaded Levels", () => OpenServerText(ServerTexts.Levels), false);
			add("NPCs of a Level...", () => AskText("NPCs of a level", "List", [("Level", "")], texts =>
			{
				if (WrongName(texts[0]) is { Length: > 0 } wrong)
					return wrong;
				OpenServerText(ServerTexts.NpcsOf(texts[0]));
				return "";
			}), false);
		}
		else if (group.Id is "Players" or "Staff")
		{
			add("Player List...", () => OpenPlayers(_menuServer!), false);
			add("Admin Message to Everyone...", () => AdminMessageToAll(_menuServer!), false);
			add("Toall...", () => OpenMessage(_menuServer!, "Toall", "Send", session => session.SendToAllAsync), false);
			add("Accounts...", () => OpenAccounts(_menuServer!), false);
		}
		else if (group.Id == "Servers")
		{
			add("Refresh", () => Fire(_menuServer!.RefreshPlayersAsync), false);
			add("Player List...", () => OpenPlayers(_menuServer!), false);
		}
		else if (group.Id == "Channels")
			add("Join a Channel...", () => AskText("Join a channel", "Join", [("Channel", "#")], texts =>
			{
				if (texts[0].Trim('#') == "")
					return "Name a channel.";
				JoinChannel(texts[0]);
				return "";
			}), false);
	}

	/// <summary>Opens a text the server of the menu keeps beside its files.</summary>
	private void OpenServerText(string text) => OpenStudioFile(ServerPath.Of(_menuServer!.Name, text));

	private void AddScriptItems(ServerScript script, Action<string, Action, bool> add, Action line)
	{
		add("Open", () => OpenServerScript(script, null, _menuServer), false);
		if (script.Kind == ScriptKind.Npc)
		{
			add("Flags", () => OpenServerText(ServerTexts.FlagsOf(script.Name, script.Id)), false);
			add("Attributes", () => OpenServerText(ServerTexts.AttributesOf(script.Name, script.Id)), false);
			add("Reset", () => Request(session => session.ResetNpcAsync(script.Id), "Reset " + NameOf(script)), false);
			add("Warp...", () => AskText("Warp " + NameOf(script), "Warp", [("Level", ""), ("X", "30"), ("Y", "30")], texts => Place(texts, (session, x, y) => session.WarpNpcAsync(script.Id, x, y, texts[0]), "Warped " + NameOf(script))), false);
		}
		add("Copy Name", () => CopyOut(NameOf(script)), false);
		line();
		add("Delete...", () => AskToDelete([script], _menuServer!), true);
	}

	/// <summary>Asks whether to delete scripts from a server and deletes them.</summary>
	private void AskToDelete(ServerScript[] scripts, ServerConnection server)
	{
		var names = string.Join(", ", scripts.Take(5).Select(NameOf)) + (scripts.Length > 5 ? string.Create(CultureInfo.InvariantCulture, $" and {scripts.Length - 5} more") : "");
		AskConfirm($"Delete {(scripts.Length == 1 ? "the " + KindName(scripts[0].Kind) + " " : "")}{names} from {server.Name}? This cannot be undone.", false, () =>
		{
			_menuServer = server;
			Request(async session =>
			{
				foreach (var script in scripts)
					if (!(script.Kind switch
					{
						ScriptKind.Weapon => await session.DeleteWeaponAsync(script.Name).ConfigureAwait(true),
						ScriptKind.Class => await session.DeleteClassAsync(script.Name).ConfigureAwait(true),
						_ => await session.DeleteNpcAsync(script.Id).ConfigureAwait(true),
					}))
						return false;
				return scripts[0].Kind != ScriptKind.Weapon || await session.RequestWeaponListAsync().ConfigureAwait(true);
			}, "Deleted " + names);
		});
	}

	private static string KindName(ScriptKind kind) => kind switch { ScriptKind.Weapon => "weapon", ScriptKind.Class => "class", _ => "NPC" };

	/// <summary>Sends a request to the server and says when it is done.</summary>
	private void Request(Func<IRcSession, Task<bool>> request, string done) => Fire(async () =>
	{
		if (_menuServer is not { IsOpen: true } server)
			throw new IOException("There is no connection to a server.");
		if (!await request(server.Session).ConfigureAwait(true))
			throw new IOException(server.Session.LastError is { Length: > 0 } error ? error : "The server did not get the request.");
		_status = done;
	});

	/// <summary>Reads a level and a place in it from the fields and sends the request with them.</summary>
	private string Place(IReadOnlyList<string> texts, Func<IRcSession, double, double, Task<bool>> request, string done)
	{
		if (texts[0] == "")
			return "Name a level.";
		if (!double.TryParse(texts[1], NumberStyles.Float, CultureInfo.InvariantCulture, out var x) || !double.TryParse(texts[2], NumberStyles.Float, CultureInfo.InvariantCulture, out var y))
			return "X and Y are numbers of tiles, such as 30.5.";
		Request(session => request(session, x, y), done);
		return "";
	}

	private void AskNewScript(ScriptKind kind)
	{
		var weapon = kind == ScriptKind.Weapon;
		AskText(weapon ? "New weapon" : "New class", "Create", weapon ? [("Name", "-"), ("Image", "")] : [("Name", "")], texts =>
		{
			var name = texts[0];
			if (name.Trim('-') == "")
				return "Enter a name.";
			if (_menuServer?.Scripts(kind).Any(script => script.Name == name) == true)
				return name + " exists already.";
			Request(async session =>
			{
				var sent = weapon ? await session.AddWeaponAsync(name, texts[1], "").ConfigureAwait(true) && await session.RequestWeaponListAsync().ConfigureAwait(true) : await session.AddClassAsync(name, "\n").ConfigureAwait(true);
				if (sent)
					OpenServerScript(new ServerScript(kind, name), null, _menuServer);
				return sent;
			}, "Created " + name);
			return "";
		});
	}

	private void AskNewNpc() => AskText("New NPC", "Create", [("Name", _newNpc[0]), ("Type", _newNpc[1]), ("Level", _newNpc[2]), ("X", _newNpc[3]), ("Y", _newNpc[4])], texts =>
	{
		if (texts[0] == "" || texts[1] == "")
			return "Enter a name and a type.";
		_newNpc = ["", .. texts.Skip(1)];
		Request(session =>
		{
			var taken = session.Npcs.Select(npc => npc.Id).ToHashSet();
			var id = 1000;
			while (taken.Contains(id))
				id++;
			return session.CreateNpcAsync(texts[0], id, texts[1], _menuServer!.Account, texts[2], texts[3], texts[4]);
		}, "Created " + texts[0]);
		return "";
	});
}
