using Avalonia.Headless.XUnit;
using Avalonia.Input;

namespace Alpaxis.Forge.UI.Tests;

public sealed partial class ServerTests
{
	private const string Nested = "function onCreated() {\n  if (this.on) {\n    this.price = 5;\n    this.count = 6;\n  }\n}\nfunction onTimeout() {\n  this.x = 1;\n}\n";

	private int RowsShown => Script.Editor.Text.Split('\n').Length - Script.Editor.Hidden.Count;

	[AvaloniaFact]
	public async Task The_names_of_parameters_stand_before_the_arguments_of_a_call()
	{
		await OpenShopAsync();
		await _studio.WaitAsync(() => Script.Editor.Hints.Count > 1, "the names");
		Assert.Contains(Script.Editor.Hints, hint => hint.Text == "item:" && hint.Offset == Shop.IndexOf("\"sword\"", StringComparison.Ordinal));
		Assert.Contains(Script.Editor.Hints, hint => hint.Text == "amount:" && hint.Offset == Shop.IndexOf("1)", StringComparison.Ordinal));
		_studio.Picture("243-parameter-names");
		Script.Editor.Editor.SetCaret(0, false);
		_studio.Type("// x\n");
		Assert.Contains(Script.Editor.Hints, hint => hint.Text == "item:" && hint.Offset == Script.Editor.Text.IndexOf("\"sword\"", StringComparison.Ordinal));
	}

	[AvaloniaFact]
	public async Task Calls_show_no_names_when_that_is_switched_off()
	{
		File.WriteAllText(OptionFile, "lspparamhints=false\r\n");
		await OpenShopAsync();
		Script.Editor.Editor.SetCaret(0, false);
		_studio.Type("temp.x = (5;\n");
		await _studio.WaitAsync(() => Script.Editor.Marks.Count > 0, "the check");
		Assert.Empty(Script.Editor.Hints);
	}

	[AvaloniaFact]
	public async Task Blocks_are_folded_and_the_caret_walks_around_them()
	{
		File.WriteAllText(OptionFile, "scriptfolding=true\r\n");
		await OpenWeaponAsync("-Shop", Nested);
		var editor = Script.Editor.Editor;
		_studio.Picture("244-folding");
		editor.SetCaret(Nested.IndexOf("price", StringComparison.Ordinal), false);
		_studio.Press(PhysicalKey.BracketLeft, RawInputModifiers.Control | RawInputModifiers.Shift);
		_studio.Draw();
		Assert.Equal((8, 1), (RowsShown, editor.LineOf(editor.Caret)));
		_studio.Picture("245-folded");
		_studio.Press(PhysicalKey.ArrowDown);
		Assert.Equal(4, editor.LineOf(editor.Caret));
		_studio.Press(PhysicalKey.ArrowUp);
		Assert.Equal(1, editor.LineOf(editor.Caret));
		editor.SetCaret(0, false);
		_studio.Type("\n");
		_studio.Draw();
		Assert.Equal((9, false), (RowsShown, Script.Editor.Hidden.Contains(2)));
		_studio.Press(PhysicalKey.F, RawInputModifiers.Control);
		_studio.Type("count");
		_studio.Draw();
		Assert.Equal((11, 4), (RowsShown, editor.LineOf(editor.Caret)));
		Script.Editor.FoldAll(true);
		_studio.Draw();
		Assert.Equal((6, 1), (RowsShown, editor.LineOf(editor.Caret)));
		Script.Editor.FoldAll(false);
		_studio.Draw();
		Assert.Equal(11, RowsShown);
	}
}
