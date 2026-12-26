using System;
using System.Collections.Generic;
using System.Linq;
using Alpaxis.Forge.Geometry;
using Alpaxis.Forge.Theme;
using Alpaxis.Forge.UI.Toolkit;

namespace Alpaxis.Forge.UI.App;

public sealed partial class ForgeEditor
{
	private readonly List<EditorView> _views = [];

	/// <summary>The window that is drawn; null for the main one, also between the frames.</summary>
	private EditorView? _view;

	/// <summary>The window used last, which has the menus and dialogs; null for the main one.</summary>
	private EditorView? _front;

	/// <summary>The window whose level has the selection.</summary>
	private EditorView? _selectionIn;

	/// <summary>The window the level is played in, and whether that is another one than the one that is drawn.</summary>
	private EditorView? _playIn;
	private bool _playsElsewhere;
	private bool _drawing;

	/// <summary>What the main window remembers while another one is drawn.</summary>
	private EditorView.State? _mainState;

	/// <summary>The window a dragged tab is held over, and whether there is one.</summary>
	private (EditorView? View, bool Is) _heldOver;
	private bool _dragShown;

	/// <summary>How many windows with tabs there are beside the main one.</summary>
	public int WindowCount => _views.Count(view => view.Float is null);

	/// <summary>The documents that have a tab in a window beside the main one.</summary>
	public IReadOnlyList<Doc> DocsOfWindow(int index) => Docs.FindAll(doc => doc.View == _views.FindAll(view => view.Float is null)[index]);

	/// <summary>The window with tabs that a window belongs to: itself, or the one it was opened from.</summary>
	private EditorView? HomeOf(EditorView? view) => view?.Float is null ? view : view.Home is { } home && _views.Contains(home) ? home : null;

	/// <summary>The window whose documents the one that is drawn works with.</summary>
	private EditorView? DocsIn => HomeOf(_view);

	private EditorView.State Keep() => new()
	{
		Shown = Active >= 0 && Active < Docs.Count ? Docs[Active] : null, Own = _ownDoc, Tabs = _tabBar, DocTabs = _docTabs, Size = new PointI(_winW, _winH), Title = _shownTitle, SnapDoc = _snapDoc, Snap = _snapImage, Compact = Compact, Maximized = _maximized,
	};

	private void Use(EditorView.State state)
	{
		_ownDoc = state.Own;
		(_tabBar, _docTabs, _winW, _winH, _shownTitle, _snapDoc, _snapImage, Compact, _maximized) = (state.Tabs, state.DocTabs, state.Size.X, state.Size.Y, state.Title, state.SnapDoc, state.Snap, state.Compact, state.Maximized);
		_active = state.Shown is { } shown && Docs.IndexOf(shown) is >= 0 and var at && shown.View == DocsIn ? at : state.Shown is null && DocsIn is null ? -1 : NearDoc(Docs.Count - 1);
		_activeDoc = _active >= 0 ? Docs[_active] : null;
	}

	/// <summary>The document of the window that is drawn at a position, or the nearest one after or before it; -1 when it has none.</summary>
	private int NearDoc(int from)
	{
		var next = from < 0 ? -1 : Docs.FindIndex(Math.Min(from, Docs.Count), doc => doc.View == DocsIn);
		return next >= 0 ? next : Docs.FindLastIndex(doc => doc.View == DocsIn);
	}

	/// <summary>Draws a window beside the main one.</summary>
	internal void DrawView(EditorView view, UiContext c)
	{
		if (!_views.Contains(view) || _drawing)
			return;
		ShowOwnDoc();
		_mainState = Keep();
		_view = view;
		if (view.Float is not null)
			view.Now.Shown = (DocsIn?.Now ?? _mainState).Shown;
		Use(view.Now);
		var before = _activeDoc;
		try
		{
			if (view.Float is Dialog dialog ? dialog.IsOpen() : view.Float is FloatWindow window ? window.View == view && _floats.Contains(window) : Active >= 0)
				Draw(c);
			else if (view.Float is not Dialog)
				view.Window?.Close();
			EndDialogs();
			view.Now = Keep();
			if (view.Float is not null && _activeDoc is { } chosen && chosen != before)
			{
				ShowIn(chosen.View, chosen);
				ShowWindowOf(chosen.View);
			}
		}
		finally
		{
			_view = null;
			Use(_mainState);
			_mainState = null;
		}
	}

	/// <summary>Draws a frame of a window with only what belongs to it: another window keeps its selection and its game.</summary>
	private void DrawApart(UiContext c, Action draw)
	{
		_drawing = true;
		if (_front != _view && !AnyModal() && (c.Frame.Router.PressedThisFrame || c.Frame.Keys.PressedThisFrame))
		{
			(Menu, DropdownId) = ("", "");
			_front = _view;
		}
		if (_front == _view && _selectionIn != DocsIn && ActiveLevel() is not null)
		{
			ResetLevelSelection();
			_selectionIn = DocsIn;
		}
		_playsElsewhere = PlayMode && _playIn != _view;
		PlayMode &= !_playsElsewhere;
		var kept = _selectionIn == DocsIn ? null : HideSelection();
		try
		{
			ShowOwnDoc();
			draw();
			if (_front != _view && AnyModal())
			{
				ModalBlockOnly(c, c.Frame.Window);
				if (c.Frame.Router.PressedThisFrame)
					ShowWindowOf(_front);
			}
			ShowOwnDoc();
		}
		finally
		{
			kept?.Invoke();
			PlayMode |= _playsElsewhere;
			(_playsElsewhere, _drawing) = (false, false);
		}
	}

	/// <summary>Takes the selection of another window away; what is returned puts it back.</summary>
	private Action HideSelection()
	{
		var before = (Selection, SelectedObject, _floatEd, _moveTiles, _resizeOrig, _selecting, _pendingSel, _movingSel, _resizingSel, _pasteActive, _objDragActive, StampArmed);
		var objects = SelectedObjects.ToList();
		(Selection, SelectedObject, _floatEd, _moveTiles, _resizeOrig, _selecting, _pendingSel, _movingSel, _resizingSel, _pasteActive, _objDragActive, StampArmed) = (default, -1, null, null, null, false, false, false, false, false, false, false);
		SelectedObjects.Clear();
		return () =>
		{
			(Selection, SelectedObject, _floatEd, _moveTiles, _resizeOrig, _selecting, _pendingSel, _movingSel, _resizingSel, _pasteActive, _objDragActive, StampArmed) = before;
			SelectedObjects.Clear();
			SelectedObjects.UnionWith(objects);
		};
	}

	/// <summary>When a document of another window was chosen, shows it there and stays with the one of this window.</summary>
	private void ShowOwnDoc()
	{
		if (Active < 0 || Active >= Docs.Count || Docs[Active] is not { } doc || doc.View == DocsIn)
		{
			_ownDoc = Active >= 0 && Active < Docs.Count ? Docs[Active] : null;
			return;
		}
		_active = _ownDoc is { } own && own.View == DocsIn && Docs.IndexOf(own) is >= 0 and var at ? at : _ownDoc is null && DocsIn is null ? -1 : NearDoc(Active);
		_activeDoc = _active >= 0 ? Docs[_active] : null;
		_ownDoc = _activeDoc;
		ShowIn(doc.View, doc);
		ShowWindowOf(doc.View);
	}

	private Doc? _ownDoc;

	private void ShowIn(EditorView? view, Doc doc)
	{
		if (view == _view)
			Active = Docs.IndexOf(doc);
		else if ((view?.Now ?? _mainState) is { } state)
			state.Shown = doc;
	}

	private void ShowWindowOf(EditorView? view)
	{
		if (!AnyModal())
			_front = view;
		if (view is null)
			Host.ShowWindow();
		else
			view.Window?.Activate();
	}

	/// <summary>Gives a tab to a window.</summary>
	private void GiveTab(Doc doc, EditorView? view)
	{
		if (PlayingLevel is not null && doc.Level == PlayingLevel && (PlayMode || _playsElsewhere))
		{
			EndPlay();
			_playsElsewhere = false;
		}
		if (_selectionIn == doc.View && doc.Level is not null)
			ResetLevelSelection();
		var (at, shown) = (Docs.IndexOf(doc), Active >= 0 && Active < Docs.Count && Docs[Active] == doc);
		doc.Group = doc.View == view ? doc.Group : null;
		doc.View = view;
		if (shown && view != _view)
		{
			_active = NearDoc(at);
			_activeDoc = _active >= 0 ? Docs[_active] : null;
		}
		foreach (var window in _floats.Where(window => window.Doc == doc))
			if (window.View is { Float: not null } apart)
				apart.Home = view;
			else
				window.View = view;
		ShowIn(view, doc);
		Host.RequestFrame();
	}

	/// <summary>Gives all tabs of a group to a window, where they stay a group.</summary>
	private void GiveGroup(TabGroup group, EditorView? view)
	{
		var members = TabsOf(group);
		var shown = Active >= 0 && Active < Docs.Count && members.Contains(Docs[Active]) ? Docs[Active] : members[0];
		foreach (var doc in members)
		{
			GiveTab(doc, view);
			doc.Group = group;
		}
		ShowIn(view, shown);
	}

	/// <summary>Opens a window that has one tab or the tabs of its group, taken from the window they were in.</summary>
	/// <param name="doc">The document of the tab.</param>
	/// <param name="place">Where the window goes on the screen, in device pixels.</param>
	/// <param name="size">Its size in device pixels.</param>
	/// <param name="beside">Whether the document closes with the window.</param>
	/// <param name="group">The group that goes with it; null for the tab alone.</param>
	private void OpenWindowFor(Doc doc, PointI place, PointI size, bool beside = false, TabGroup? group = null)
	{
		var view = new EditorView(this) { Beside = beside };
		_views.Add(view);
		if (group is null)
			GiveTab(doc, view);
		else
			GiveGroup(group, view);
		if (!AnyModal())
			_front = view;
		view.Window = Host.OpenWindow(new WindowContent(view, place, size, () => EndView(view), paths => OpenFiles(paths), new PointI((int)(MinCompactWidth * _unit), (int)(MinCompactHeight * _unit)), _ => { }));
	}

	/// <summary>Whether the tabs of a window close with it, because the main window is or was the small one.</summary>
	private bool ClosesTabs(EditorView view) => view.Beside || (_mainState?.Compact ?? Compact);

	/// <summary>Closes the window that is drawn; it stays when its tabs would lose changes and the user wants to keep them.</summary>
	private void CloseView(EditorView view)
	{
		var docs = Docs.Where(doc => doc.View == view).ToList();
		if (view.Float is null && ClosesTabs(view) && docs.Exists(LosesWork))
			CloseDocs(docs);
		else
			view.Window?.Close();
	}

	/// <summary>Closes the tabs of a closed window or gives them back to the main one.</summary>
	private void EndView(EditorView view)
	{
		if (!_views.Remove(view))
			return;
		if (PlayMode && _playIn == view)
			EndPlay();
		LeaveDialog(view);
		if (view.Float is Dialog dialog)
		{
			if (!view.Ends && dialog.IsOpen())
				dialog.Close();
			Host.RequestFrame();
			return;
		}
		if (view.Float is FloatWindow shows)
		{
			if (shows.View == view && _floats.Remove(shows))
				shows.Closed?.Invoke();
			Host.RequestFrame();
			return;
		}
		if (_selectionIn == view)
		{
			ResetLevelSelection();
			_selectionIn = null;
		}
		if (ClosesTabs(view))
			foreach (var doc in Docs.Where(doc => doc.View == view && !LosesWork(doc)).ToList())
				CloseDoc(Docs.IndexOf(doc));
		var back = Docs.Where(doc => doc.View == view).ToList();
		back.ForEach(doc => doc.View = null);
		foreach (var window in _floats.Where(window => window.View == view))
			window.View = null;
		if (Active < 0 && back.Count > 0)
			Active = Docs.IndexOf(view.Now.Shown is { } shown && back.Contains(shown) ? shown : back[^1]);
		Host.RequestFrame();
	}

	private PointI WindowPlace => _view is null ? Host.Place : _view.Window?.Place ?? default;

	private static bool Holds(EditorView.State state, PointI origin, PointI at) => !state.DocTabs.IsEmpty && (at - origin).In(state.DocTabs.Inset(-8));

	/// <summary>The window whose tabs lie under a place of the screen, other than the one that is drawn.</summary>
	private (EditorView? View, bool Is) TabsAt(PointI at)
	{
		if (_view is not null && _mainState is { } main && Holds(main, Host.Place, at))
			return (null, true);
		return _views.Find(view => view != _view && Holds(view.Now, view.Window?.Place ?? default, at)) is { } found ? (found, true) : default;
	}

	/// <summary>Ends the drag of a tab away from the others: into another window, into a window of its own, or out as a window inside this one.</summary>
	private void DropTab(UiContext c, Doc doc)
	{
		var at = new PointI(_tabBar.DragX, _tabBar.DragY);
		if (Host.CanOpenWindows && TabsAt(WindowPlace + at) is { Is: true } over)
		{
			GiveTab(doc, over.View);
			ShowWindowOf(over.View);
		}
		else if (doc.Panel is not null)
		{
			PopOut(c, doc, at);
		}
		else
		{
			DropOutside(c, doc, null, at);
		}
	}

	/// <summary>Ends the drag of a group away from the tabs: into another window or into a window of its own.</summary>
	private void DropGroup(UiContext c, TabGroup group)
	{
		var at = new PointI(_tabBar.DragX, _tabBar.DragY);
		if (Host.CanOpenWindows && TabsAt(WindowPlace + at) is { Is: true } over)
		{
			GiveGroup(group, over.View);
			ShowWindowOf(over.View);
		}
		else
		{
			DropOutside(c, TabsOf(group)[0], group, at);
		}
	}

	private void DropOutside(UiContext c, Doc doc, TabGroup? group, PointI at)
	{
		if (!Host.CanOpenWindows || at.In(c.Frame.Window))
			return;
		var place = WindowPlace + at - new PointI(c.Dp(80), c.Dp(_metrics.TitleBarHeight + 68));
		if (_view is { Window: { } own } && TabbedDocs().Count == (group is null ? 1 : TabsOf(group).Count))
			own.MoveTo(place);
		else
			OpenWindowFor(doc, place, _view is null ? new PointI(Math.Min(_winW, c.Dp(1100)), Math.Min(_winH, c.Dp(750))) : new PointI(_winW, _winH), group: group);
	}

	/// <summary>Shows the tab that is dragged above all windows, or takes it away once it is let go.</summary>
	private void FollowDraggedTab(UiContext c)
	{
		if (_tabBar.DragActive || _tabBar.GroupDragActive)
			c.Frame.Router.ForceCursor(PointerCursor.Grabbing);
		var index = DraggedDoc();
		var drags = (_tabBar.DragActive || _tabBar.GroupAway is not null) && index >= 0 && _snapDoc == Docs[index];
		if (drags)
			_dragTitle = _tabBar.GroupAway is { } away ? string.Create(System.Globalization.CultureInfo.InvariantCulture, $"{away.Name} ({TabsOf(away).Count} tabs)").TrimStart() : Docs[index].Title;
		if (!Host.CanOpenWindows)
		{
			if (drags)
			{
				var (box, room) = (TabPreviewSize(c, Docs[index]), c.Frame.Window);
				DrawTabPreview(c, Docs[index], new PointI(Math.Max(0, Math.Min(_tabBar.DragX + 14, room.Max.X - box.X)), Math.Max(0, Math.Min(_tabBar.DragY + 16, room.Max.Y - box.Y))));
			}
			return;
		}
		if (!drags)
		{
			if (_dragShown && _dragFrom == _view)
			{
				(_dragShown, _heldOver) = (false, default);
				Host.ShowDragged(null, default, default);
				Host.RequestFrame();
			}
			return;
		}
		var edge = c.Dp(16);
		var at = WindowPlace + new PointI(_tabBar.DragX, _tabBar.DragY);
		var size = TabPreviewSize(c, Docs[index]);
		(_dragShown, _dragFrom) = (true, _view);
		Host.ShowDragged(new DraggedTab(this, Docs[index], _snapImage, edge), at + new PointI(14 - edge, 16 - edge), new PointI(size.X + 2 * edge, size.Y + 2 * edge));
		var over = TabsAt(at);
		if (over == _heldOver)
			return;
		_heldOver = over;
		Host.RequestFrame();
	}

	private EditorView? _dragFrom;

	/// <summary>Marks the tabs of this window while a tab of another one is held over them.</summary>
	private void DrawTabOver(UiContext c)
	{
		if (!_heldOver.Is || _heldOver.View != _view || _view?.Float is not null)
			return;
		var head = _heldTalk ? _outputHead : _docTabs;
		c.MarkRect("tabs.over", head);
		c.Fill(head, c.Th.Accent.WithAlpha(70));
		c.Stroke(head, 1, c.Th.Accent);
		if (_movedFloat)
			c.TextMid(head, _heldTalk ? "Drop here to pin" : "Drop here to make it a tab", c.Metrics.BodySize, c.Th.Text, TextAlign.Center);
	}

	/// <summary>The picture of a tab that is dragged.</summary>
	private sealed class DraggedTab(ForgeEditor editor, Doc doc, Imaging.PixelImage? snap, int edge) : IThemedScreen
	{
		public Palette Theme => editor.Theme;

		public Metrics Metrics => editor.Metrics;

		public ColorRemap Remap => editor.Remap;

		public void Draw(UiContext ui)
		{
			var before = editor._snapImage;
			editor._snapImage = snap;
			editor.DrawTabPreview(ui, doc, new PointI(edge, edge));
			editor._snapImage = before;
		}
	}
}
