using Avalonia.Headless.XUnit;
using Avalonia.Input;

namespace Alpaxis.Forge.UI.Tests;

public sealed partial class ServerTests
{
	[AvaloniaFact]
	public async Task Several_carets_type_erase_and_move_together()
	{
		await OpenWeaponAsync("-Shop", Prices);
		var (state, editor) = (Script.Editor, Script.Editor.Editor);
		editor.SetCaret(Prices.IndexOf("price", StringComparison.Ordinal) + 1, false);
		_studio.Press(PhysicalKey.D, RawInputModifiers.Control);
		Assert.Equal("price", editor.SelectedText);
		_studio.Press(PhysicalKey.D, RawInputModifiers.Control);
		Assert.Equal((1, Prices.IndexOf("prices", StringComparison.Ordinal)), (state.More.Count, editor.SelectionStart));
		_studio.Press(PhysicalKey.D, RawInputModifiers.Control);
		Assert.Single(state.More);
		_studio.Picture("246-carets");
		_studio.Type("cost");
		Assert.Contains("this.cost = 5;\n  this.Price = 6;\n  this.costs = 7;", editor.Text, StringComparison.Ordinal);
		_studio.Press(PhysicalKey.Backspace);
		_studio.Press(PhysicalKey.Home);
		_studio.Type("//");
		Assert.Contains("  //this.cos = 5;\n  this.Price = 6;\n  //this.coss = 7;", editor.Text, StringComparison.Ordinal);
		_studio.Press(PhysicalKey.Z, RawInputModifiers.Control);
		Assert.Contains("  this.cos = 5;\n  this.Price = 6;\n  this.coss = 7;", editor.Text, StringComparison.Ordinal);
		_studio.Press(PhysicalKey.Z, RawInputModifiers.Control);
		Assert.Contains("this.costs = 7;", editor.Text, StringComparison.Ordinal);
		Assert.Empty(state.More);
	}

	[AvaloniaFact]
	public async Task Scripts_with_emoji_are_shown_and_edited()
	{
		const string code = "// a \ud83c\udf55 and \u2764\ufe0f\n// next\nthis.a = \"\ud83d\ude00\";\n";
		await OpenWeaponAsync("-Shop", "");
		var editor = Script.Editor.Editor;
		editor.Insert(code);
		editor.SetCaret(5, false);
		_studio.Draw();
		_studio.Picture("326-script-emoji");
		_studio.Press(PhysicalKey.ArrowRight);
		_studio.Type("x");
		Assert.StartsWith("// a \ud83c\udf55x and ", editor.Text, StringComparison.Ordinal);
		_studio.Press(PhysicalKey.Backspace);
		_studio.Press(PhysicalKey.Backspace);
		Assert.StartsWith("// a  and \u2764\ufe0f\n", editor.Text, StringComparison.Ordinal);
		_studio.Press(PhysicalKey.End);
		_studio.Press(PhysicalKey.Backspace);
		Assert.StartsWith("// a  and \n", editor.Text, StringComparison.Ordinal);
	}

	[AvaloniaFact]
	public async Task Carets_are_added_above_below_and_at_line_ends_and_let_go()
	{
		await OpenWeaponAsync("-Shop", "a;\nb;\nc;\n");
		var (state, editor) = (Script.Editor, Script.Editor.Editor);
		editor.SetCaret(1, false);
		_studio.Press(PhysicalKey.ArrowDown, RawInputModifiers.Control | RawInputModifiers.Alt);
		_studio.Press(PhysicalKey.ArrowDown, RawInputModifiers.Control | RawInputModifiers.Alt);
		_studio.Type("1");
		Assert.Equal("a1;\nb1;\nc1;\n", editor.Text);
		_studio.Press(PhysicalKey.Slash, RawInputModifiers.Control);
		Assert.Equal("// a1;\n// b1;\n// c1;\n", editor.Text);
		_studio.Press(PhysicalKey.Z, RawInputModifiers.Control);
		Assert.Equal("a1;\nb1;\nc1;\n", editor.Text);
		editor.Select(0, 7);
		_studio.Press(PhysicalKey.I, RawInputModifiers.Alt | RawInputModifiers.Shift);
		Assert.Single(state.More);
		_studio.Press(PhysicalKey.Enter);
		Assert.Equal("a1;\n\nb1;\n\nc1;\n", editor.Text);
		_studio.Press(PhysicalKey.Escape);
		Assert.Empty(state.More);
		_studio.ClickWith("script.editor", RawInputModifiers.Alt);
		Assert.Single(state.More);
		editor.SetCaret(0, false);
		editor.Select(0, 1);
		_studio.Press(PhysicalKey.L, RawInputModifiers.Control | RawInputModifiers.Shift);
		Assert.Empty(state.More);
		_studio.Press(PhysicalKey.A, RawInputModifiers.Control);
		_studio.Type("x y x y x");
		editor.Select(0, 1);
		_studio.Press(PhysicalKey.L, RawInputModifiers.Control | RawInputModifiers.Shift);
		_studio.Press(PhysicalKey.C, RawInputModifiers.Control);
		Assert.Equal("x\nx\nx", await _studio.ClipboardAsync());
		_studio.Press(PhysicalKey.Delete);
		Assert.Equal(" y  y ", editor.Text);
		_studio.Press(PhysicalKey.A, RawInputModifiers.Control);
		_studio.Type("start   one two");
		state.SetCarets([(5, 5), (7, 7)]);
		_studio.Press(PhysicalKey.Delete, RawInputModifiers.Control);
		Assert.Equal(("start", 5), (editor.Text, editor.Caret));
		Assert.Empty(state.More);
	}
}
