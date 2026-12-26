using Avalonia.Threading;
using Avalonia.Headless;
using Avalonia.Controls;
using Alpaxis.Forge.UI.Toolkit;
using Alpaxis.Forge.Geometry;
using Alpaxis.Forge.UI.App;
using Alpaxis.Forge.Editing;
using Avalonia;
using Avalonia.Headless.XUnit;
using Avalonia.Input;

namespace Alpaxis.Forge.UI.Tests;

/// <summary>Tabs that are dragged out of the window and work in windows of their own.</summary>
public sealed class WindowTests : IDisposable
{
	private readonly Studio _studio = new();

	public WindowTests()
	{
		if (_studio.Editor.ShowConfirm)
			_studio.Click("confirm.no");
		_studio.Host.CanOpenWindows = true;
		_studio.Editor.AddLevelTab(new LevelDocument(_studio.Assets, _studio.Editor.Art) { Zoom = 2, CenterPending = true });
		_studio.Draw();
	}

	public void Dispose()
	{
		foreach (var window in _studio.Host.Windows.ToList())
			window.Close();
		_studio.Draw();
		_studio.Dispose();
	}

	private static Point Middle(RectI place) => new(place.Min.X + 30, place.Min.Y + place.Dy / 2);

	private TestWindow PullOut(int tab)
	{
		_studio.Drag(Middle(_studio.Rects["tab:" + tab]), new Point(1700, 300));
		var window = _studio.Host.Windows[^1];
		window.Draw();
		_studio.Draw();
		return window;
	}

	[AvaloniaFact]
	public void A_tab_dragged_out_of_the_window_gets_a_window_of_its_own()
	{
		var (first, second) = (_studio.Editor.Docs[0], _studio.Editor.Docs[1]);
		_studio.Carry("tab:1", "winClose");
		Assert.NotNull(_studio.Host.Dragged);
		Assert.Equal(PointerCursor.Grabbing, _studio.LastFrame.Router.Cursor);
		Assert.True(_studio.Host.DraggedAt.Size.X > 100 && _studio.Host.DraggedAt.Place.X > 1400);
		_studio.Release("tab:1");
		Assert.Null(_studio.Host.Dragged);
		Assert.Empty(_studio.Host.Windows);
		Assert.Same(second, _studio.Editor.Docs[1]);
		var window = PullOut(1);
		_studio.Picture("400-main-window");
		Picture(window, "401-second-window");
		Assert.Same(second, Assert.Single(_studio.Editor.DocsOfWindow(0)));
		Assert.Equal(0, _studio.Editor.Active);
		Assert.DoesNotContain("tab:1", _studio.Rects.Keys);
		Assert.Contains("tab:0", window.Rects.Keys);
		Assert.DoesNotContain("explorer", window.Rects.Keys);
		Assert.Contains(second.Title, window.Title, StringComparison.Ordinal);
		window.Click("winClose");
		_studio.Draw();
		Assert.Equal((0, 0), (_studio.Editor.WindowCount, _studio.Host.Windows.Count));
		Assert.Contains("tab:1", _studio.Rects.Keys);
		Assert.Equal([first, second], _studio.Editor.Docs);
	}

	[AvaloniaFact]
	public void Each_window_edits_its_own_level()
	{
		var (first, second) = (_studio.Editor.Docs[0].Level!, _studio.Editor.Docs[1].Level!);
		var window = PullOut(1);
		var (before, other) = (first.Data(), second.Data());
		_studio.Editor.PaletteSel = RectI.From(1, 1, 2, 2);
		window.Click("levelToolbar:toolDraw");
		var canvas = window.Rects["canvas"];
		window.Click(new Point(canvas.Min.X + canvas.Dx / 2, canvas.Min.Y + canvas.Dy / 2));
		_studio.Draw();
		Assert.Equal((false, true), (first.Dirty, second.Dirty));
		Assert.Equal(before, first.Data());
		window.Click("levelToolbar:undo");
		Assert.Equal(other, second.Data());
		Assert.Equal(0, _studio.Editor.Active);
	}

	[AvaloniaFact]
	public void Menus_and_dialogs_open_in_the_window_that_asked()
	{
		var window = PullOut(1);
		window.Click("mainToolbar:convert");
		_studio.Draw();
		Assert.Contains("popupMenu.menu", window.Rects.Keys);
		Assert.DoesNotContain("popupMenu.menu", _studio.Rects.Keys);
		_studio.Click("explorer.search");
		Assert.Equal("", _studio.Editor.Menu);
		window.Click("mainToolbar:new");
		_studio.Draw();
		var dialog = _studio.Host.Windows[^1];
		dialog.Draw();
		Assert.Equal((2, "New File"), (_studio.Host.Windows.Count, dialog.Title));
		Assert.Contains("newLevel", dialog.Rects.Keys);
		var raised = dialog.Raised;
		_studio.Click("tab:0");
		Assert.True(dialog.Raised > raised);
		Assert.True(_studio.Editor.ShowNewFile);
		dialog.Click("newLevel");
		window.Draw();
		Assert.Same(window, Assert.Single(_studio.Host.Windows));
		Assert.Equal(2, _studio.Editor.DocsOfWindow(0).Count);
		Picture(window, "402-two-tabs");
		_studio.Draw();
		Assert.Equal(0, _studio.Editor.Active);
	}

	[AvaloniaFact]
	public void A_menu_reaches_beyond_a_small_window()
	{
		_studio.Surface.Room = () => RectI.From(-400, -300, 2400, 1500);
		Overlay? shown = null;
		_studio.Surface.OverlayShown = overlay => shown = overlay;
		_studio.Resize(900, 160);
		Assert.Null(shown);
		_studio.Click("tab:0", MouseButton.Right);
		_studio.Draw();
		Assert.NotNull(shown);
		Assert.True(_studio.Editor.MenuRect.Max.Y > 160 && _studio.Editor.MenuRect.Intersect(shown.Place) == _studio.Editor.MenuRect);
		var surface = new OverlaySurface(_studio.Surface) { Shown = shown };
		var window = new Window { Width = shown.Place.Dx, Height = shown.Place.Dy, Content = surface };
		window.Show();
		Dispatcher.UIThread.RunJobs();
		AvaloniaHeadlessPlatform.ForceRenderTimerTick();
		Studio.Picture(window, "430-menu-window");
		var last = _studio.Rects.Where(rect => rect.Key.StartsWith("menu:", StringComparison.Ordinal)).MaxBy(rect => rect.Value.Max.Y);
		Assert.True(last.Value.Min.Y > 160, last.Key);
		var tabs = _studio.Editor.Docs.Count;
		var close = _studio.Rects["menu:Close"];
		var at = new Point(close.Min.X + 20 - shown.Place.Min.X, close.Min.Y + 10 - shown.Place.Min.Y);
		window.MouseMove(at);
		_studio.Draw();
		window.MouseDown(at, MouseButton.Left);
		window.MouseUp(at, MouseButton.Left);
		_studio.Draw();
		Assert.Equal(("", tabs - 1), (_studio.Editor.Menu, _studio.Editor.Docs.Count));
		Assert.Null(shown);
		_studio.Click("tab:0", MouseButton.Right);
		_studio.Surface.DismissOverlays();
		_studio.Draw();
		Assert.Equal("", _studio.Editor.Menu);
		window.Close();
	}

	[AvaloniaFact]
	public void Tabs_go_from_window_to_window_and_an_empty_one_closes()
	{
		var window = PullOut(1);
		window.MoveTo(new PointI(2000, 100));
		_studio.Editor.Active = 1;
		_studio.Draw();
		Assert.Equal((0, true), (_studio.Editor.Active, window.Raised > 0));
		var bar = Middle(_studio.Rects["tabs"]);
		window.Drag(Middle(window.Rects["tab:0"]), new Point(bar.X + 200 - 2000, bar.Y - 100));
		_studio.Draw();
		Assert.Empty(_studio.Host.Windows);
		Assert.Equal((0, 1), (_studio.Editor.WindowCount, _studio.Editor.Active));
		_studio.Click("tab:1", MouseButton.Right);
		_studio.Click("menu:Move to New Window");
		Assert.Single(_studio.Host.Windows);
		_studio.Editor.CloseDoc(1);
		_studio.Host.Windows[0].Draw();
		_studio.Draw();
		Assert.Empty(_studio.Host.Windows);
	}

	[AvaloniaFact]
	public void A_tab_chosen_between_two_frames_is_shown_in_its_window_and_the_main_one_keeps_its_own()
	{
		for (var more = 0; more < 2; more++)
			_studio.Editor.AddLevelTab(new LevelDocument(_studio.Assets, _studio.Editor.Art) { Zoom = 2, CenterPending = true });
		_studio.Draw();
		var (own, chosen) = (_studio.Editor.Docs[1], _studio.Editor.Docs[2]);
		var window = PullOut(3);
		_studio.Drag(Middle(_studio.Rects["tab:2"]), new Point(1700, 300));
		var other = _studio.Host.Windows[^1];
		other.Draw();
		_studio.Click("tab:1");
		window.Draw();
		var raised = other.Raised;
		_studio.Editor.Active = _studio.Editor.Docs.IndexOf(chosen);
		window.Draw();
		_studio.Draw();
		Assert.True(other.Raised > raised);
		Assert.Same(own, _studio.Editor.Docs[_studio.Editor.Active]);
	}

	[AvaloniaFact]
	public void A_level_is_played_in_its_window_while_the_main_one_goes_on()
	{
		var window = PullOut(1);
		window.Click("mainToolbar:play");
		Assert.True(_studio.Editor.PlayMode);
		_studio.Draw();
		Assert.True(_studio.Editor.PlayMode);
		Assert.Contains("canvas", _studio.Rects.Keys);
		Assert.DoesNotContain("canvas", window.Rects.Keys);
		Picture(window, "403-played");
		window.Click("winClose");
		_studio.Draw();
		Assert.False(_studio.Editor.PlayMode);
	}

	[AvaloniaTheory]
	[InlineData(3, 3, 60, 40, 160, 140, 1600, 1000)]
	[InlineData(1497, 3, 1550, -30, 100, 70, 1653, 1000)]
	[InlineData(3, 897, -40, 950, 57, 100, 1600, 1053)]
	[InlineData(1497, 897, 1550, 950, 100, 100, 1653, 1053)]
	[InlineData(2, 400, -48, 460, 50, 100, 1600, 1000)]
	[InlineData(700, 2, 760, -48, 100, 50, 1600, 1000)]
	[InlineData(3, 3, 2000, 2000, 700, 400, 1600, 1000)]
	public void The_edge_that_is_dragged_moves_and_the_opposite_one_stays(int fromX, int fromY, int toX, int toY, int left, int top, int right, int bottom)
	{
		_studio.Host.CanResize = true;
		_studio.Host.Place = new PointI(100, 100);
		_studio.Draw();
		_studio.Drag(new Point(fromX, fromY), new Point(toX, toY));
		Assert.InRange(_studio.Host.Placed.Min.X, left - 4, left + 4);
		Assert.InRange(_studio.Host.Placed.Min.Y, top - 4, top + 4);
		Assert.InRange(_studio.Host.Placed.Max.X, right - 4, right + 4);
		Assert.InRange(_studio.Host.Placed.Max.Y, bottom - 4, bottom + 4);
	}

	private static void Picture(TestWindow window, string name)
	{
		window.Draw();
		Studio.Picture(window.Window, name);
	}
}
