using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Alpaxis.Forge.Formats;
using Alpaxis.Forge.Geometry;
using Alpaxis.Forge.Protocol.Session;
using Alpaxis.Forge.Remote;
using Alpaxis.Forge.Text;
using Alpaxis.Forge.UI.Toolkit;

namespace Alpaxis.Forge.UI.App;

public sealed partial class ForgeEditor
{
	private readonly List<(string Label, Action? Run, bool Danger)> _explorerItems = [];
	private string? _explorerCopied;
	private ServerConnection? _menuServer;
	private string[] _newNpc = ["", "OBJECT", "onlinestartlocal.nw", "30.5", "30"];

	private void AddItem(string label, Action run, bool danger = false) => _explorerItems.Add((label, run, danger));

	private void AddLine()
	{
		if (_explorerItems.Count > 0 && _explorerItems[^1].Run is not null)
			_explorerItems.Add(("", null, false));
	}

	private void OpenExplorerMenu(UiContext c, ExplorerNode node, PointI at)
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
				break;
			case NodeKind.Script:
				AddScriptItems(node.Script!, AddItem, AddLine);
				break;
			case NodeKind.Player:
				Add("Private Message", () => OpenNode(node));
				Add("Message History", () => OpenHistory(_menuServer!, node.Label));
				if (node.Player is { } player)
					AddPlayerItems(player, AddItem, AddLine);
				else
					Add("Copy Account", () => CopyOut(node.Label));
				break;
			case NodeKind.Channel:
				Add("Join", () => OpenNode(node));
				Add("Copy Name", () => CopyOut(node.Label));
				break;
		}
		ShowItems(c, at);
	}

	/// <summary>Opens the menu with the entries that were added.</summary>
	private void ShowItems(UiContext c, PointI at)
	{
		if (_explorerItems.Count == 0)
			return;
		var lines = _explorerItems.Count(item => item.Run is null);
		var height = 10 + 26 * (_explorerItems.Count - lines) + 8 * lines;
		var width = Math.Max(170, 24 + _explorerItems.Max(item => c.Measure(item.Label, c.Metrics.BodySize, c.Metrics.FontName, 1 << 20, TextAlign.Start).X));
		var x = Math.Max(0, Math.Min(at.X, _winW - width - 4));
		var y = Math.Max(0, Math.Min(at.Y, _winH - height - 4));
		Menu = "explorer";
		MenuRect = RectI.From(x, y, x + width, y + height);
		_menuSeen = "";
		c.Invalidate();
	}

	private void DrawExplorerMenu(UiContext c)
	{
		var index = c.DrawMenu(Bs("popupMenu"), MenuRect, [.. _explorerItems.Select(item => new MenuItem { Label = item.Label, Enabled = true, Danger = item.Danger, Separator = item.Run is null })], MenuKind.Tool);
		if (index < 0 || index >= _explorerItems.Count)
			return;
		Menu = "";
		_explorerItems[index].Run?.Invoke();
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
		if (remote && levels.Count > 0)
			Add(levels.Count == 1 ? "Update Level for Players" : string.Create(CultureInfo.InvariantCulture, $"Update {levels.Count} Levels for Players"), () => UpdateLevels(_menuServer, levels));
		var older = files.Where(file => FormatConversion.CanConvert(file.Label)).ToList();
		if (older.Count == 1)
			Add(FileTypes.IsMap(older[0].Label) ? "Convert Map and Levels..." : "Convert to " + GoPath.Ext(FormatConversion.NewName(older[0].Label)), () => ConvertFile(older[0].Path));
		else if (older.Count > 1)
			Add(string.Create(CultureInfo.InvariantCulture, $"Convert {older.Count} Files..."), () => OpenConvert(older[0].Path, [.. older.Select(file => file.Path)]));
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
			LoadNode(folder);
		});
		Add("Convert Files in Here...", () => OpenConvert(folder.Path));
		if (folder.Id == "files")
			Add("Back Up All Files...", OpenBackup);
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
			add("New NPC...", AskNewNpc, false);
		else if (group.Id is "Players" or "Staff")
			add("Admin Message to Everyone...", () => AskText("Admin message to everyone", "Send", [("Message", "")], texts => Tell(texts[0], session => session.SendAdminMessageToAllAsync(texts[0]), "Sent the message to everyone")), false);
		else if (group.Id == "Channels")
			add("Join a Channel...", () => AskText("Join a channel", "Join", [("Channel", "#")], texts =>
			{
				if (texts[0].Trim('#') == "")
					return "Name a channel.";
				JoinChannel(texts[0]);
				return "";
			}), false);
	}

	private void AddScriptItems(ServerScript script, Action<string, Action, bool> add, Action line)
	{
		add("Open", () => OpenServerScript(script, null, _menuServer), false);
		if (script.Kind == ScriptKind.Npc)
		{
			add("Reset", () => Request(session => session.ResetNpcAsync(script.Id), "Reset " + NameOf(script)), false);
			add("Warp...", () => AskText("Warp " + NameOf(script), "Warp", [("Level", ""), ("X", "30"), ("Y", "30")], texts => Place(texts, (session, x, y) => session.WarpNpcAsync(script.Id, x, y, texts[0]), "Warped " + NameOf(script))), false);
		}
		add("Copy Name", () => CopyOut(NameOf(script)), false);
		line();
		add("Delete...", () => AskConfirm($"Delete the {KindName(script.Kind)} {NameOf(script)} from {_menuServer?.Name}? This cannot be undone.", false, () => Request(async session => script.Kind switch
		{
			ScriptKind.Weapon => await session.DeleteWeaponAsync(script.Name).ConfigureAwait(true) && await session.RequestWeaponListAsync().ConfigureAwait(true),
			ScriptKind.Class => await session.DeleteClassAsync(script.Name).ConfigureAwait(true),
			_ => await session.DeleteNpcAsync(script.Id).ConfigureAwait(true),
		}, "Deleted " + NameOf(script))), true);
	}

	private static string KindName(ScriptKind kind) => kind switch { ScriptKind.Weapon => "weapon", ScriptKind.Class => "class", _ => "NPC" };

	private void AddPlayerItems(RcPlayer player, Action<string, Action, bool> add, Action line)
	{
		void Add(string label, Action run) => add(label, run, false);
		var name = player.Account;
		Add("Admin Message...", () => AskText("Admin message to " + name, "Send", [("Message", "")], texts => Tell(texts[0], session => session.SendAdminMessageAsync(player.Id, texts[0]), "Sent the message to " + name)));
		line();
		Add("Warp...", () => AskText("Warp " + name, "Warp", [("Level", player.Level), ("X", "30"), ("Y", "30")], texts => Place(texts, (session, x, y) => session.WarpPlayerAsync(player.Id, texts[0], x, y), "Warped " + name)));
		if (FileTypes.IsLevel(player.Level))
			Add("Update Their Level", () => UpdateLevels(_menuServer, [player.Level]));
		add("Disconnect...", () => AskText("Disconnect " + name, "Disconnect", [("Reason", "")], texts =>
		{
			Request(session => session.DisconnectPlayerAsync(player.Id, texts[0]), "Disconnected " + name);
			return "";
		}), true);
		line();
		Add("Copy Account", () => CopyOut(name));
		if (player.Nickname != "")
			Add("Copy Nickname", () => CopyOut(player.Nickname));
		if (player.Level != "")
			Add("Copy Level", () => CopyOut(player.Level));
	}

	/// <summary>Sends a request to the server and says when it is done.</summary>
	private void Request(Func<IRcSession, Task<bool>> request, string done) => Fire(async () =>
	{
		if (_menuServer is not { IsOpen: true } server)
			throw new IOException("There is no connection to a server.");
		if (!await request(server.Session).ConfigureAwait(true))
			throw new IOException(server.Session.LastError is { Length: > 0 } error ? error : "The server did not get the request.");
		_status = done;
	});

	private string Tell(string message, Func<IRcSession, Task<bool>> request, string done)
	{
		if (message == "")
			return "Write a message.";
		Request(request, done);
		return "";
	}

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
