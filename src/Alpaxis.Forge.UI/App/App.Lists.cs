using System;
using System.Collections.Generic;
using System.Linq;
using Alpaxis.Forge.Geometry;
using Alpaxis.Forge.Remote;
using Alpaxis.Forge.UI.Toolkit;

namespace Alpaxis.Forge.UI.App;

public sealed partial class ForgeEditor
{
	private const string ListKind = "list";
	private readonly Dictionary<string, ExplorerTree> _listTrees = [];

	/// <summary>The rows that are drawn instead of those of the explorer.</summary>
	private ExplorerTree? _listTree;
	private bool _listsAsked;
	private PointI _listsAt;

	/// <summary>A document that was opened from a list beside the small window, and what that window showed before.</summary>
	private (Doc Doc, Doc? Before)? _besideCompact;

	/// <summary>Opens the menu of what can have a window beside the small one.</summary>
	private void ShowLists(UiContext c)
	{
		_listsAsked = false;
		CloseModals();
		_explorerItems.Clear();
		AddItem(ShowExplorer ? "Hide Explorer" : "Show Explorer", ToggleExplorer);
		if (Server is not { } server)
		{
			ShowItems(c, _listsAt);
			return;
		}
		AddLine();
		AddItem("Player List", () => OpenPlayers(server));
		AddLine();
		foreach (var name in new[] { "Weapons", "Classes", "NPCs" })
			AddItem(name, () => OpenList(server, name));
		AddLine();
		foreach (var name in new[] { "Server Files", "Servers", "Channels", "Configuration" })
			AddItem(name, () => OpenList(server, name));
		if (CanSync)
		{
			AddLine();
			AddItem("Backup and Sync", () => OpenSync(server));
		}
		ShowItems(c, _listsAt);
	}

	/// <summary>Opens a part of the explorer in a window.</summary>
	private void OpenList(ServerConnection server, string name)
	{
		var id = WindowId(server, "list:" + name);
		if (!_listTrees.TryGetValue(id, out var tree))
			_listTrees[id] = tree = new ExplorerTree { Key = id + ":" };
		var place = server.Name;
		string Count() => TabNamed(place)?.Tree.Groups.TryGetValue(name, out var group) == true && group.Note != "" ? " (" + group.Note + ")" : "";
		OpenFloat(new FloatWindow
		{
			Kind = ListKind,
			Id = id,
			Server = place,
			Title = () => name + Count() + (_servers.Count > 1 ? " - " + place : ""),
			Picture = () => GroupIcon(name),
			Size = new PointI(300, 420),
			Least = new PointI(180, 160),
			Field = tree.Filter,
			Draw = (c, r) => DrawList(c, r, place, name, tree),
		});
	}

	/// <summary>Opens the whole explorer in a window.</summary>
	private void OpenColumn() => OpenFloat(new FloatWindow { Kind = "explorer", Id = "explorer", Server = "", Title = () => "Explorer", Picture = () => _columnShowsObjects ? Icon("object-group", _theme.Text) : _columnShowsOwn || _servers.Count == 0 ? Icon("folder", FolderColor) : Icon("list", GroupColor), Size = new PointI(300, 460), Least = new PointI(180, 200), Draw = DrawColumnWindow });

	private void DrawColumnWindow(UiContext c, RectI r)
	{
		var (view, shown) = (_explorerView, new List<(ExplorerNode Node, RectI Row)>(_explorerShown));
		DrawColumn(c, r);
		_explorerView = view;
		_explorerShown.Clear();
		_explorerShown.AddRange(shown);
	}

	private void DrawList(UiContext c, RectI r, string place, string name, ExplorerTree tree)
	{
		if (TabNamed(place) is not { } tab)
			return;
		var (before, own, view, shown) = (_tab, _columnShowsOwn, _explorerView, new List<(ExplorerNode Node, RectI Row)>(_explorerShown));
		(_tab, _columnShowsOwn) = (tab, false);
		try
		{
			RefreshExplorerRoots();
			if (tab.Tree.Roots.Find(root => root.Label == name) is not { } node)
				return;
			if (node is { Kind: NodeKind.Folder, Open: false })
				ToggleNode(node);
			_listTree = tree;
			tree.Roots.Clear();
			tree.Roots.AddRange(node.Children ?? []);
			var high = c.Dp(24);
			var asks = RefreshOf(tab.Connection, name, node);
			var search = RectI.From(r.Min.X + 6, r.Min.Y + 6, r.Max.X - 6 - (asks is null ? 0 : high + 4), r.Min.Y + 6 + high);
			if (asks is var (hint, ready, ask))
			{
				var again = RectI.From(search.Max.X + 4, search.Min.Y, search.Max.X + 4 + high, search.Max.Y);
				c.MarkRect("list.refresh", again);
				if (c.Button(Bs(tree.Key + "refresh"), again, "", new ButtonOptions { Kind = ButtonKind.Toolbar, Icon = Icon("sync", ready ? c.Th.Text : c.Th.TextFaint), IconSize = 12, Disabled = !ready, Tooltip = hint }) && ready)
					ask();
			}
			c.MarkRect("list.search", search);
			var (filter, _) = c.Input(tree.Filter, search, "", "Search");
			if (LeavesSearch(tree.Filter))
			{
				tree.Finds = true;
				c.Frame.Focus(tree);
			}
			var foot = name is "Weapons" or "Classes" or "NPCs" ? c.Dp(38) : 0;
			DrawExplorerRows(c, RectI.From(r.Min.X, search.Max.Y + 6, r.Max.X, r.Max.Y - foot), filter.Trim());
			if (foot > 0)
				DrawListButtons(c, RectI.From(r.Min.X, r.Max.Y - foot, r.Max.X, r.Max.Y), node, tree);
		}
		finally
		{
			_listTree = null;
			_columnShowsOwn = own;
			if (_tab == tab)
				_tab = before;
			_explorerView = view;
			_explorerShown.Clear();
			_explorerShown.AddRange(shown);
		}
	}

	/// <summary>What asks the server for a list again, with its hint and whether it can now; null for lists the server cannot be asked for.</summary>
	private (string Hint, bool Ready, Action Ask)? RefreshOf(ServerConnection server, string name, ExplorerNode node) => name switch
	{
		"Server Files" => ("Refresh", server.IsOpen, () => ReloadOpen(node)),
		"Weapons" => ("Refresh", server is { IsOpen: true, HasScripts: true }, () => Fire(server.RefreshWeaponsAsync)),
		"Classes" or "NPCs" => ("Refresh: signs in to the NPC server again", server is { IsOpen: true, NamesScripts: true }, () => Fire(server.RefreshScriptsAsync)),
		"Servers" or "Staff" or "Players" => ("Refresh", server.IsOpen, () => Fire(server.RefreshPlayersAsync)),
		_ => null,
	};

	/// <summary>Draws the buttons that add, open and delete scripts; those of NPCs have more.</summary>
	private void DrawListButtons(UiContext c, RectI r, ExplorerNode group, ExplorerTree tree)
	{
		c.Fill(r, c.Th.PanelHeader);
		c.Fill(RectI.From(r.Min.X, r.Min.Y, r.Max.X, r.Min.Y + 1), c.Th.Border);
		var chosen = tree.Roots.Where(node => node.Script is not null && tree.Marked.Contains(node)).ToList();
		var (ready, npcs) = (Server is { IsOpen: true, HasScripts: true }, group.Id == "NPCs");
		var (gap, side) = (c.Dp(4), c.Dp(26));
		var room = r.Dx - c.Dp(12) - (npcs ? 4 * (side + gap) : 0);
		var words = room >= 3 * c.Dp(70) + 2 * gap;
		var x = r.Min.X + c.Dp(6);
		bool Button(string id, string label, string icon, string tip, bool usable, bool wide)
		{
			var place = RectI.From(x, r.Min.Y + (r.Dy - side) / 2, x + (wide ? Math.Min(c.Dp(90), (room - 2 * gap) / 3) : side), r.Min.Y + (r.Dy - side) / 2 + side);
			x = place.Max.X + gap;
			c.MarkRect("list." + id, place);
			return c.Button(Bs(tree.Key + id), place, wide ? label : "", new ButtonOptions { Kind = ButtonKind.Small, Icon = Icon(icon, !usable ? c.Th.TextFaint : id == "delete" ? c.Th.Error : c.Th.Text), IconSize = 13, Disabled = !usable, Tooltip = tip }) && usable;
		}
		var kind = group.Id switch { "Weapons" => "weapon", "Classes" => "class", _ => "NPC" };
		if (Button("add", "Add", "plus", "New " + kind, ready, words))
			RunMenuItem(c, group, "New");
		if (Button("edit", "Edit", "pencil", "Open the script", chosen.Count > 0, words))
			chosen.ForEach(OpenNode);
		if (Button("delete", "Delete", "trash", chosen.Count > 1 ? "Delete what is selected" : "Delete the " + kind, ready && chosen.Count > 0, words))
			AskToDelete([.. chosen.Select(node => node.Script!)], Server!);
		if (!npcs)
			return;
		foreach (var (word, icon, tip) in new[] { ("Flags", "map-pin", "Flags"), ("Attributes", "list", "Attributes"), ("Reset", "undo", "Reset the NPC"), ("Warp", "crosshairs", "Warp the NPC") })
			if (Button(word, "", icon, tip, ready && chosen.Count == 1, false))
				RunMenuItem(c, chosen[0], word);
	}

	/// <summary>Remembers that a document opened from a list goes beside the small window.</summary>
	private void KeepBeside(Doc doc)
	{
		if (Compact && Host.CanOpenWindows && (_drawing ? _view : _front)?.Float is FloatWindow { Kind: ListKind or "explorer" })
			_besideCompact = (doc, _compactShown);
	}

	/// <summary>Opens the window of the document that was opened from a list, so that the small window stays as it is.</summary>
	private void OpenBeside(UiContext c)
	{
		if (_besideCompact is not var (doc, before))
			return;
		_besideCompact = null;
		if (!Docs.Contains(doc) || doc.View is not null)
			return;
		OpenWindowFor(doc, WindowPlace + new PointI(c.Dp(48), c.Dp(48)), new PointI(c.Dp(900), c.Dp(620)), true);
		Active = before is null ? -1 : Docs.IndexOf(before);
	}
}
