using Alpaxis.Forge.Editing;
using Alpaxis.Forge.UI.App;
using Alpaxis.Forge.UI.Toolkit;
using Avalonia;
using Avalonia.Headless.XUnit;
using Avalonia.Input;

namespace Alpaxis.Forge.UI.Tests;

/// <summary>Groups of tabs: made in the menu, folded, dragged and kept for the next start.</summary>
public sealed class TabGroupTests : IDisposable
{
	private readonly Studio _studio = new();
	private readonly Doc[] _docs;

	public TabGroupTests()
	{
		if (_studio.Editor.ShowConfirm)
			_studio.Click("confirm.no");
		foreach (var name in new[] { "maxy/one", "maxy/two", "three", "four" })
			_studio.Editor.AddLevelTab(new LevelDocument(_studio.Assets, _studio.Editor.Art) { Name = name, Zoom = 1 });
		_studio.Editor.CloseDoc(0);
		_studio.Draw();
		_docs = [.. _studio.Editor.Docs];
		Assert.Equal(4, _docs.Length);
	}

	public void Dispose() => _studio.Dispose();

	private void Menu(string on, string entry)
	{
		_studio.Click(on, MouseButton.Right);
		_studio.Click("menu:" + entry);
	}

	private void Group(int tab, string name)
	{
		Menu("tab:" + tab, "New Group...");
		_studio.Press(PhysicalKey.A, RawInputModifiers.Control);
		_studio.Type(name);
		_studio.Press(PhysicalKey.Enter);
		_studio.Draw();
	}

	private string Order() => string.Concat(_studio.Editor.Docs.Select(doc => Array.IndexOf(_docs, doc)));

	private string Members(string name) => string.Concat(_studio.Editor.Docs.Where(doc => doc.Group?.Name == name).Select(doc => Array.IndexOf(_docs, doc)));

	private void Pull(string from, double x)
	{
		var place = _studio.Rects[from];
		_studio.Drag(new Point(place.Min.X + 12, place.Min.Y + place.Dy / 2), new Point(x, place.Min.Y + place.Dy / 2));
	}

	[AvaloniaFact]
	public void A_group_is_made_folded_and_taken_apart()
	{
		Group(0, "maxy");
		Menu("tab:2", "Add to \"maxy\"");
		_studio.Draw();
		Assert.Equal(("0213", "02"), (Order(), Members("maxy")));
		Group(3, "other");
		Assert.NotEqual(_docs[0].Group!.Color, _docs[3].Group!.Color);
		_studio.Picture("90-tab-groups");
		_studio.Click("tab:2");
		_studio.Click("tab.group:maxy");
		_studio.Draw();
		Assert.True(_docs[0].Group!.Collapsed);
		Assert.DoesNotContain("tab:0", _studio.Rects.Keys);
		Assert.Contains("tab:2", _studio.Rects.Keys);
		_studio.Picture("91-tab-group-folded");
		_studio.Click("tab.group:maxy", MouseButton.Right);
		_studio.Picture("92-tab-group-menu");
		_studio.Click("menu:three");
		_studio.Draw();
		Assert.Equal(1, _studio.Editor.Active);
		Assert.Contains("tab:1", _studio.Rects.Keys);
		Assert.DoesNotContain("tab:0", _studio.Rects.Keys);
		Menu("tab.group:maxy", "Color...");
		_studio.Picture("93-tab-group-colors");
		_studio.Click("menu:Red");
		Assert.Equal(7, _docs[0].Group!.Color);
		_studio.Click("tab.group:maxy");
		Menu("tab:0", "Remove from Group");
		Assert.Equal(("2013", "2"), (Order(), Members("maxy")));
		Menu("tab.group:other", "Ungroup");
		Assert.Null(_docs[3].Group);
		Menu("tab.group:maxy", "Close Group");
		_studio.Draw();
		Assert.Equal("013", Order());
		Assert.DoesNotContain("tab.group:maxy", _studio.Rects.Keys);
	}

	[AvaloniaFact]
	public async Task A_group_takes_a_color_of_ones_own_and_keeps_it()
	{
		Group(0, "maxy");
		Menu("tab.group:maxy", "Color...");
		_studio.Click("menu:Custom...");
		_studio.Draw();
		_studio.Picture("94-tab-group-custom");
		var box = _studio.Rects["color.dialog"];
		_studio.Click(new Point(box.Min.X + 235, box.Min.Y + 110));
		_studio.Click("colorOK");
		var own = _docs[0].Group!.Own;
		Assert.NotNull(own);
		_studio.Picture("95-tab-group-custom-label");
		Assert.True(_studio.Editor.SaveSession());
		using (var next = new Studio(session: _studio.Host.Stored["session.json"]))
		{
			await next.WaitAsync(() => next.Editor.Docs.Count == 4, "the tabs");
			Assert.Equal(own, next.Editor.Docs[0].Group!.Shade);
		}
		Menu("tab.group:maxy", "Color...");
		_studio.Click("menu:Red");
		Assert.Equal((null, 7), (_docs[0].Group!.Own, _docs[0].Group!.Color));
	}

	[AvaloniaFact]
	public void Tabs_are_dragged_into_a_group_and_out_of_it_and_groups_move_as_one()
	{
		Group(1, "maxy");
		Menu("tab:2", "Add to \"maxy\"");
		_studio.Draw();
		Pull("tab:0", _studio.Rects["tab.group:maxy"].Max.X - 3);
		Assert.Equal(("0123", "012"), (Order(), Members("maxy")));
		Pull("tab:1", _studio.Rects["tab.group:maxy"].Min.X + 3);
		Assert.Equal(("1023", "02"), (Order(), Members("maxy")));
		Pull("tab:2", _studio.Rects["tab:3"].Max.X - 5);
		Assert.Equal(("1032", "0"), (Order(), Members("maxy")));
		Menu("tab:3", "Add to \"maxy\"");
		_studio.Draw();
		Assert.Equal(("1023", "02"), (Order(), Members("maxy")));
		Pull("tab.group:maxy", _studio.Rects["tab:3"].Max.X - 5);
		Assert.Equal(("1302", "02"), (Order(), Members("maxy")));
		Assert.False(_docs[0].Group!.Collapsed);
		Pull("tab.group:maxy", _studio.Rects["tab:0"].Min.X + 5);
		Assert.Equal("0213", Order());
		_studio.Click("tab:3");
		_studio.Click("tab.group:maxy");
		Pull("tab:2", _studio.Rects["tab.group:maxy"].Min.X + 3);
		Assert.Equal(("1023", "02"), (Order(), Members("maxy")));
		Pull("tab:0", _studio.Rects["tab.group:maxy"].Max.X - 3);
		Assert.Equal(("0213", "02"), (Order(), Members("maxy")));
	}

	[AvaloniaTheory]
	[InlineData(true)]
	[InlineData(false)]
	public void A_group_goes_into_a_window_of_its_own_and_back(bool drag)
	{
		Group(0, "maxy");
		Menu("tab:1", "Add to \"maxy\"");
		_studio.Host.CanOpenWindows = true;
		_studio.Click("tab:1");
		_studio.Click("tab.group:maxy");
		_studio.Draw();
		if (drag)
		{
			_studio.Carry("tab.group:maxy", "winClose");
			Assert.NotNull(_studio.Host.Dragged);
			Assert.Equal(PointerCursor.Grabbing, _studio.LastFrame.Router.Cursor);
			_studio.Release("tab:1");
			Assert.NotEqual(PointerCursor.Grabbing, _studio.LastFrame.Router.Cursor);
			Assert.Equal((0, 2), (_studio.Editor.WindowCount, _docs.Count(doc => doc.Group is not null)));
			var label = _studio.Rects["tab.group:maxy"];
			_studio.Drag(new Point(label.Min.X + 5, label.Min.Y + 5), new Point(1700, 300));
		}
		else
		{
			Menu("tab.group:maxy", "Move to New Window");
		}
		_studio.Draw();
		var window = _studio.Host.Windows[^1];
		window.Draw();
		Assert.Equal([_docs[0], _docs[1]], _studio.Editor.DocsOfWindow(0));
		Assert.Equal("01", Members("maxy"));
		Assert.Contains("tab.group:maxy", window.Rects.Keys);
		Assert.DoesNotContain("tab.group:maxy", _studio.Rects.Keys);
		window.Click("tab.group:maxy", MouseButton.Right);
		window.Click("menu:Move to Main Window");
		_studio.Draw();
		Assert.Equal((0, "01"), (_studio.Editor.WindowCount, Members("maxy")));
		Assert.Contains("tab.group:maxy", _studio.Rects.Keys);
	}

	[AvaloniaFact]
	public async Task Groups_come_back_at_the_next_start()
	{
		Group(1, "maxy");
		Menu("tab:2", "Add to \"maxy\"");
		_studio.Click("tab:0");
		_studio.Click("tab.group:maxy");
		Assert.True(_studio.Editor.SaveSession());
		using var next = new Studio(session: _studio.Host.Stored["session.json"]);
		await next.WaitAsync(() => next.Editor.Docs.Count == 4, "the tabs");
		next.Draw();
		var group = next.Editor.Docs[1].Group!;
		Assert.Equal(("maxy", true, null, null), (group.Name, group.Collapsed, next.Editor.Docs[0].Group, next.Editor.Docs[3].Group));
		Assert.Same(group, next.Editor.Docs[2].Group);
		Assert.Contains("tab.group:maxy", next.Rects.Keys);
		Assert.DoesNotContain("tab:1", next.Rects.Keys);
	}
}
