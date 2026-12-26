using System.Text;
using Alpaxis.Forge.UI.App;
using Avalonia.Headless.XUnit;
using Avalonia.Input;

namespace Alpaxis.Forge.UI.Tests;

public sealed partial class ServerTests
{
	private const string Tools = "/**\n * What a number of things costs.\n * @param item The thing.\n * @param amount How many.\n */\npublic function priceOf(item, amount) {\n  return 5 * amount;\n}\n";
	private const string Shop = "function onCreated() {\n  join(\"shop_tools\");\n  this.price = priceOf(\"sword\", 1);\n}\n";

	private ScriptDoc Script => _studio.Editor.Docs[_studio.Editor.Active].Script!;

	private Task OpenShopAsync()
	{
		_nc.Classes["shop_tools"] = Tools;
		return OpenWeaponAsync("-Shop", Shop);
	}

	private async Task OpenWeaponAsync(string name, string code)
	{
		_nc.Weapons[name] = ("sword1.png", code);
		await ConnectAsync();
		_studio.Click("explorer:Weapons");
		await _studio.ShownAsync("explorer:" + name);
		_studio.Open("explorer:" + name);
		await _studio.ShownAsync("script.editor");
		_studio.Click("script.editor");
	}

	[AvaloniaFact]
	public async Task Completion_and_call_help_know_the_functions_of_a_joined_class()
	{
		await OpenShopAsync();
		var editor = Script.Editor.Editor;
		editor.SetCaret(editor.Text.LastIndexOf('}'), false);
		_studio.Type("  temp.sum = price");
		await _studio.WaitAsync(() =>
		{
			if (!_studio.Rects.Keys.Any(name => name.StartsWith("scriptComplete:priceOf", StringComparison.Ordinal)))
				_studio.Press(PhysicalKey.Space, RawInputModifiers.Control);
			return _studio.Rects.Keys.Any(name => name.StartsWith("scriptComplete:priceOf", StringComparison.Ordinal));
		}, "the function of the class in: " + string.Join(", ", _studio.Rects.Keys.Where(name => name.StartsWith("script", StringComparison.Ordinal))));
		_studio.Picture("15-completion");
		_studio.Press(PhysicalKey.Enter);
		Assert.Contains("temp.sum = priceOf(item, amount)", editor.Text, StringComparison.Ordinal);
		Assert.Equal("item", editor.SelectedText);
		await _studio.ShownAsync("scriptCall");
		_studio.Picture("16-call");
		_studio.Press(PhysicalKey.Tab);
		Assert.Equal("amount", editor.SelectedText);
		_studio.Press(PhysicalKey.Escape);
		Assert.False(_studio.Rects.ContainsKey("scriptCall"));
	}

	[AvaloniaFact]
	public async Task Mistakes_are_marked_and_can_be_stepped_through()
	{
		await OpenShopAsync();
		var editor = Script.Editor.Editor;
		editor.SetCaret(editor.Text.LastIndexOf('}'), false);
		_studio.Type("  temp.x = (5;\n  join(\"no_such_class\");\n");
		await _studio.ShownAsync("scriptProblems:error");
		Assert.NotEmpty(Script.Editor.Marks);
		editor.SetCaret(0, false);
		_studio.Picture("17-problems");
		_studio.Press(PhysicalKey.F8);
		Assert.True(editor.HasSelection);
		_studio.Click("scriptProblems:error");
		Assert.True(editor.HasSelection);
	}

	[AvaloniaFact]
	public async Task A_definition_in_a_class_opens_and_lists_its_uses()
	{
		await OpenShopAsync();
		var editor = Script.Editor.Editor;
		editor.SetCaret(editor.Text.IndexOf("priceOf", StringComparison.Ordinal) + 2, false);
		_studio.Press(PhysicalKey.F12);
		await _studio.WaitAsync(() => Script.Remote!.Name == "shop_tools", "the class");
		Assert.Equal("priceOf", Script.Editor.Editor.SelectedText);
		_studio.Click("script.editor");
		Script.Editor.Editor.SetCaret(Tools.IndexOf("priceOf", StringComparison.Ordinal) + 1, false);
		_studio.Press(PhysicalKey.F12, RawInputModifiers.Shift);
		await _studio.ShownAsync("scriptUses");
		_studio.Picture("18-uses");
		_studio.Press(PhysicalKey.ArrowDown);
		_studio.Press(PhysicalKey.Enter);
		await _studio.WaitAsync(() => Script.Remote!.Name == "-Shop", "the weapon");
		Assert.Equal("priceOf", Script.Editor.Editor.SelectedText);
	}

	[AvaloniaFact]
	public async Task The_wheel_scrolls_a_script_the_caret_is_in()
	{
		await OpenWeaponAsync("-Long", string.Concat(Enumerable.Range(0, 200).Select(line => "// line " + line + "\n")));
		_studio.Wheel("script.editor", 20);
		var scrolled = Script.Editor.ScrollY;
		Assert.True(scrolled > 200, "The script scrolled to " + scrolled);
		_studio.Draw();
		Assert.Equal(scrolled, Script.Editor.ScrollY);
		_studio.Press(PhysicalKey.ArrowRight);
		Assert.True(Script.Editor.ScrollY < scrolled);
	}

	[AvaloniaFact]
	public async Task Ctrl_and_the_wheel_change_the_size_of_scripts_and_chats()
	{
		await OpenWeaponAsync("-Long", string.Concat(Enumerable.Range(0, 200).Select(line => "// line " + line + "\n")));
		_studio.Wheel("script.editor", 20);
		var state = Script.Editor;
		var (size, line) = (state.Size, state.ScrollY / state.RowHeight);
		_studio.Wheel("script.editor", -3, RawInputModifiers.Control);
		_studio.Picture("420-larger-script");
		Assert.Equal(size + 3 * 1.2, state.Size, 6);
		Assert.InRange(state.ScrollY / state.RowHeight, line - 1, line + 1);
		_studio.Wheel("script.editor", 4, RawInputModifiers.Control);
		Assert.Equal(size - 1.2, state.Size, 6);
		_studio.Wheel("output.lines", -4, RawInputModifiers.Control);
		_studio.Picture("421-larger-chat");
		Assert.Contains("chatfontsize=13", File.ReadAllText(OptionFile), StringComparison.Ordinal);
		_studio.Wheel("output.lines", 100, RawInputModifiers.Control);
		Assert.Contains("chatfontsize=6", File.ReadAllText(OptionFile), StringComparison.Ordinal);
		Assert.Equal(size - 1.2, state.Size, 6);
	}

	[AvaloniaFact]
	public async Task A_kept_function_list_helps_without_a_server()
	{
		_studio.Click("confirm.no");
		_studio.Host.Stored["scriptapi.json"] = Encoding.UTF8.GetBytes("{\"setTimer\":{\"name\":\"setTimer\",\"type\":\"function\",\"params\":[\"seconds\"],\"scope\":\"script\",\"description\":\"Starts the timer.\"}}");
		var code = "function onCreated() {\n  \n}\n";
		_studio.Editor.OpenDocument(new Doc { Kind = DocKind.Script, Title = "test.gs2", Script = new ScriptDoc { Path = "test.gs2", Editor = new Toolkit.CodeEditorState { Colors = ForgeEditor.CodeColorsFor("Default") } } });
		Script.Editor.SetText(code);
		await _studio.ShownAsync("script.editor");
		_studio.Click("script.editor");
		Script.Editor.Editor.SetCaret(code.IndexOf("  \n", StringComparison.Ordinal) + 2, false);
		await _studio.WaitAsync(() =>
		{
			Script.Editor.Editor.SetCaret(code.IndexOf("  \n", StringComparison.Ordinal) + 2, false);
			_studio.Type("setTi");
			_studio.Type("m");
			var shown = _studio.Rects.Keys.Any(name => name.StartsWith("scriptComplete:setTimer", StringComparison.Ordinal));
			_studio.Picture("19-offline");
			if (!shown)
				Script.Editor.SetText(code);
			return shown;
		}, "setTimer");
		_studio.Press(PhysicalKey.Tab);
		Assert.Contains("  setTimer(seconds)\n", Script.Editor.Text, StringComparison.Ordinal);
	}

	[AvaloniaFact]
	public async Task A_damaged_function_list_leaves_the_built_in_help()
	{
		_studio.Click("confirm.no");
		_studio.Host.Stored["scriptapi.json"] = Encoding.UTF8.GetBytes("{\"setTimer\":");
		var code = "function onCreated() {\n  \n}\n";
		_studio.Editor.OpenDocument(new Doc { Kind = DocKind.Script, Title = "test.gs2", Script = new ScriptDoc { Path = "test.gs2", Editor = new Toolkit.CodeEditorState { Colors = ForgeEditor.CodeColorsFor("Default") } } });
		Script.Editor.SetText(code);
		await _studio.ShownAsync("script.editor");
		_studio.Click("script.editor");
		Script.Editor.Editor.SetCaret(code.IndexOf("  \n", StringComparison.Ordinal) + 2, false);
		_studio.Type("setch");
		await _studio.ShownAsync("scriptComplete");
		_studio.Press(PhysicalKey.Escape);
		Assert.False(_studio.Rects.ContainsKey("scriptComplete"));
	}
}
