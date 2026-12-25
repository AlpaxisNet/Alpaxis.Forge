using Avalonia.Headless.XUnit;
using Avalonia.Input;

namespace Alpaxis.Forge.UI.Tests;

public sealed partial class ServerTests
{
	private const string Prices = "function onCreated() {\n  this.price = 5;\n  this.Price = 6;\n  this.prices = 7;\n}\n";

	[AvaloniaFact]
	public async Task A_script_is_searched_while_the_text_is_typed()
	{
		await OpenWeaponAsync("-Shop", Prices);
		var editor = Script.Editor.Editor;
		editor.SetCaret(0, false);
		_studio.Press(PhysicalKey.F, RawInputModifiers.Control);
		_studio.Type("price");
		_studio.Draw();
		Assert.Equal((Prices.IndexOf("price", StringComparison.Ordinal), 3), (editor.SelectionStart, Script.Editor.Found.Count));
		_studio.Picture("240-find");
		_studio.Press(PhysicalKey.Enter);
		Assert.Equal("Price", editor.SelectedText);
		_studio.Press(PhysicalKey.F3);
		Assert.Equal(Prices.IndexOf("prices", StringComparison.Ordinal), editor.SelectionStart);
		_studio.Press(PhysicalKey.F3);
		Assert.Equal(Prices.IndexOf("price", StringComparison.Ordinal), editor.SelectionStart);
		_studio.Press(PhysicalKey.Enter, RawInputModifiers.Shift);
		Assert.Equal(Prices.IndexOf("prices", StringComparison.Ordinal), editor.SelectionStart);
		_studio.Click("find.word");
		_studio.Click("find.case");
		_studio.Draw();
		Assert.Single(Script.Editor.Found);
		_studio.Click("find.query");
		_studio.Press(PhysicalKey.Escape);
		_studio.Draw();
		Assert.False(_studio.Rects.ContainsKey("find"));
		Assert.Empty(Script.Editor.Found);
		editor.SetCaret(0, false);
		_studio.Type("// ");
		Assert.StartsWith("// function", editor.Text, StringComparison.Ordinal);
	}

	[AvaloniaFact]
	public async Task Matches_are_replaced_one_by_one_or_all_at_once()
	{
		await OpenWeaponAsync("-Shop", Prices);
		var editor = Script.Editor.Editor;
		editor.SetCaret(0, false);
		_studio.Press(PhysicalKey.H, RawInputModifiers.Control);
		_studio.Type("price");
		_studio.Press(PhysicalKey.Tab);
		_studio.Type("cost");
		_studio.Press(PhysicalKey.Enter);
		Assert.Contains("this.cost = 5;\n  this.Price = 6;", editor.Text, StringComparison.Ordinal);
		Assert.Equal("Price", editor.SelectedText);
		_studio.Picture("241-replace");
		_studio.Click("find.all");
		Assert.Equal(Prices.Replace("price", "cost", StringComparison.OrdinalIgnoreCase), editor.Text);
		Assert.True(Script.Dirty);
		editor.Undo();
		Assert.Contains("this.cost = 5;\n  this.Price = 6;", editor.Text, StringComparison.Ordinal);
	}

	[AvaloniaFact]
	public async Task A_line_is_gone_to_by_its_number()
	{
		await OpenWeaponAsync("-Shop", Prices);
		_studio.Press(PhysicalKey.G, RawInputModifiers.Control);
		_studio.Type("3");
		_studio.Picture("242-go-to-line");
		_studio.Press(PhysicalKey.Enter);
		_studio.Draw();
		Assert.Equal(2, Script.Editor.Editor.LineOf(Script.Editor.Editor.Caret));
		Assert.False(_studio.Rects.ContainsKey("find"));
	}

	[AvaloniaFact]
	public async Task Whole_lines_are_moved_copied_commented_and_deleted()
	{
		await OpenWeaponAsync("-Shop", "a;\nb;\nc;\n");
		var editor = Script.Editor.Editor;
		void After(PhysicalKey key, RawInputModifiers held, string text)
		{
			_studio.Press(key, held);
			Assert.Equal(text, editor.Text);
		}
		editor.SetCaret(0, false);
		After(PhysicalKey.ArrowDown, RawInputModifiers.Alt, "b;\na;\nc;\n");
		After(PhysicalKey.ArrowUp, RawInputModifiers.Alt, "a;\nb;\nc;\n");
		After(PhysicalKey.ArrowDown, RawInputModifiers.Alt | RawInputModifiers.Shift, "a;\na;\nb;\nc;\n");
		After(PhysicalKey.K, RawInputModifiers.Control | RawInputModifiers.Shift, "a;\nb;\nc;\n");
		After(PhysicalKey.Slash, RawInputModifiers.Control, "a;\n// b;\nc;\n");
		After(PhysicalKey.Slash, RawInputModifiers.Control, "a;\nb;\nc;\n");
		After(PhysicalKey.BracketRight, RawInputModifiers.Control, "a;\n  b;\nc;\n");
		After(PhysicalKey.Enter, RawInputModifiers.Control, "a;\n  b;\n  \nc;\n");
		After(PhysicalKey.Z, RawInputModifiers.Control, "a;\n  b;\nc;\n");
		editor.SetCaret(1, false);
		_studio.Press(PhysicalKey.L, RawInputModifiers.Control);
		Assert.Equal("a;\n", editor.SelectedText);
	}
}
