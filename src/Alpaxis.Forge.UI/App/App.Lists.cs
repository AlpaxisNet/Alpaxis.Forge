using System;
using System.Collections.Generic;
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
			var search = RectI.From(r.Min.X + 6, r.Min.Y + 6, r.Max.X - 6, r.Min.Y + 6 + c.Dp(24));
			c.MarkRect("list.search", search);
			var (filter, _) = c.Input(tree.Filter, search, "", "Search");
			if (LeavesSearch(tree.Filter))
			{
				tree.Finds = true;
				c.Frame.Focus(tree);
			}
			DrawExplorerRows(c, RectI.From(r.Min.X, search.Max.Y + 6, r.Max.X, r.Max.Y), filter.Trim());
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
		OpenWindowFor(doc, WindowPlace + new PointI(c.Dp(48), c.Dp(48)), new PointI(c.Dp(900), c.Dp(620)));
		Active = before is null ? -1 : Docs.IndexOf(before);
	}
}
