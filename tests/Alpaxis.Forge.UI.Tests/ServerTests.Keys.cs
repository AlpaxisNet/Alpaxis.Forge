using Avalonia.Headless.XUnit;
using Avalonia.Input;

namespace Alpaxis.Forge.UI.Tests;

public sealed partial class ServerTests
{
	private async Task<TextEditing.TextEditorModel> OpenWithKeysAsync(string options, string code)
	{
		File.WriteAllText(OptionFile, options);
		await OpenWeaponAsync("-Shop", code);
		return Script.Editor.Editor;
	}

	[AvaloniaFact]
	public async Task Two_keys_after_each_other_run_one_command()
	{
		var editor = await OpenWithKeysAsync("", "one\ntwo\n");
		editor.SetCaret(0, false);
		_studio.Press(PhysicalKey.K, RawInputModifiers.Control);
		_studio.Draw();
		Assert.Equal("Ctrl+K", Script.Assist.Chord.ToString());
		_studio.Picture("249-pair-of-keys");
		_studio.Press(PhysicalKey.C, RawInputModifiers.Control);
		_studio.Draw();
		Assert.Equal(("// one\ntwo\n", null), (editor.Text, Script.Assist.Chord));
		_studio.Press(PhysicalKey.K, RawInputModifiers.Control);
		_studio.Press(PhysicalKey.U, RawInputModifiers.Control);
		Assert.Equal("one\ntwo\n", editor.Text);
		_studio.Press(PhysicalKey.K, RawInputModifiers.Control);
		_studio.Press(PhysicalKey.X);
		_studio.Type("x");
		_studio.Draw();
		Assert.Equal("one\ntwo\n", editor.Text);
		_studio.Press(PhysicalKey.X);
		_studio.Type("x");
		_studio.Draw();
		Assert.Equal("xone\ntwo\n", editor.Text);
	}

	[AvaloniaFact]
	public async Task The_keys_of_another_editor_are_used_when_chosen()
	{
		var editor = await OpenWithKeysAsync("scriptkeybinds=true\r\nscriptkeymap=jetbrains\r\n", "function a() {\n}\nfunction b() {\n}\n");
		editor.SetCaret(0, false);
		_studio.Press(PhysicalKey.ArrowDown, RawInputModifiers.Alt);
		Assert.Equal(editor.Text.IndexOf("a()", StringComparison.Ordinal), editor.Caret);
		_studio.Press(PhysicalKey.ArrowDown, RawInputModifiers.Alt);
		Assert.Equal(editor.Text.IndexOf("b()", StringComparison.Ordinal), editor.Caret);
		_studio.Press(PhysicalKey.ArrowUp, RawInputModifiers.Alt);
		Assert.Equal(editor.Text.IndexOf("a()", StringComparison.Ordinal), editor.Caret);
		_studio.Press(PhysicalKey.D, RawInputModifiers.Control);
		Assert.StartsWith("function a() {\nfunction a() {\n", editor.Text, StringComparison.Ordinal);
		_studio.Press(PhysicalKey.Y, RawInputModifiers.Control);
		Assert.StartsWith("function a() {\n}\n", editor.Text, StringComparison.Ordinal);
		_studio.Press(PhysicalKey.F, RawInputModifiers.Control);
		_studio.Draw();
		Assert.True(_studio.Rects.ContainsKey("find"));
	}

	[AvaloniaFact]
	public async Task A_profile_of_your_own_changes_single_keys()
	{
		var editor = await OpenWithKeysAsync("scriptkeybinds=true\r\nscriptkeymap=custom:Mine\r\nscriptkeyprofiles=[{\"name\":\"Mine\",\"base\":\"vscode\",\"keys\":{\"Ctrl+D\":\"DeleteLines\",\"Ctrl+Shift+K\":\"\"}}]\r\n", "one\ntwo\n");
		editor.SetCaret(0, false);
		_studio.Press(PhysicalKey.K, RawInputModifiers.Control | RawInputModifiers.Shift);
		Assert.Equal("one\ntwo\n", editor.Text);
		_studio.Press(PhysicalKey.D, RawInputModifiers.Control);
		Assert.Equal("two\n", editor.Text);
		_studio.Press(PhysicalKey.ArrowDown, RawInputModifiers.Alt | RawInputModifiers.Shift);
		Assert.Equal("two\ntwo\n", editor.Text);
	}

	[AvaloniaFact]
	public async Task Keys_that_were_taken_away_do_nothing()
	{
		var editor = await OpenWithKeysAsync("scriptkeybinds=true\r\nscriptkeymap=custom:Mine\r\nscriptkeyprofiles=[{\"name\":\"Mine\",\"base\":\"jetbrains\",\"keys\":{\"Ctrl+F\":\"\",\"Ctrl+K Ctrl+M\":\"Duplicate\"}}]\r\n", "one\ntwo\n");
		editor.SetCaret(0, false);
		_studio.Press(PhysicalKey.F, RawInputModifiers.Control);
		_studio.Draw();
		Assert.False(_studio.Rects.ContainsKey("find"));
		_studio.Press(PhysicalKey.H, RawInputModifiers.Control);
		_studio.Draw();
		Assert.True(_studio.Rects.ContainsKey("find"));
		_studio.Press(PhysicalKey.Escape);
		_studio.Draw();
		_studio.Press(PhysicalKey.A, RawInputModifiers.Control);
		_studio.Press(PhysicalKey.C, RawInputModifiers.Control);
		_studio.Draw();
		_studio.Press(PhysicalKey.K, RawInputModifiers.Control);
		_studio.Press(PhysicalKey.V, RawInputModifiers.Control);
		_studio.Draw();
		_studio.Draw();
		Assert.Equal("one\ntwo\n", editor.Text);
		editor.SetCaret(0, false);
		_studio.Press(PhysicalKey.V, RawInputModifiers.Control);
		await _studio.WaitAsync(() => editor.Text == "one\ntwo\none\ntwo\n", "the pasted text");
	}

	[AvaloniaFact]
	public async Task Own_keys_are_made_changed_and_shared_in_the_settings()
	{
		File.WriteAllText(OptionFile, "");
		_studio.Editor.Logins!.LoadOptions();
		_studio.Draw();
		if (_studio.Editor.ShowConfirm)
			_studio.Click("confirm.no");
		OpenSettings("Script Keys");
		_studio.Draw();
		Assert.False(_studio.Rects.ContainsKey("settings.addkey:MoveLinesUp"));
		_studio.Picture("250-script-keys");
		_studio.Click("settings.button:new");
		_studio.Press(PhysicalKey.A, RawInputModifiers.Control);
		_studio.Type("Mine");
		_studio.Press(PhysicalKey.Enter);
		_studio.Draw();
		_studio.Click("settings.addkey:MoveLinesUp");
		_studio.Click("dropdown:Press a key...");
		_studio.Draw();
		_studio.Press(PhysicalKey.K, RawInputModifiers.Control);
		_studio.Press(PhysicalKey.M, RawInputModifiers.Control);
		_studio.Draw();
		_studio.Picture("251-press-keys");
		_studio.Press(PhysicalKey.Enter);
		_studio.Draw();
		Assert.True(_studio.Rects.ContainsKey("settings.key:MoveLinesUp:Ctrl+K Ctrl+M"));
		_studio.Click("settings.key:MoveLinesUp:Alt+Up");
		_studio.Draw();
		Assert.False(_studio.Rects.ContainsKey("settings.key:MoveLinesUp:Alt+Up"));
		_studio.Click("settings.addkey:Duplicate");
		_studio.Click("dropdown:JetBrains:  Ctrl+D");
		_studio.Draw();
		_studio.Picture("252-own-keys");
		_studio.Click("settings.button:copy");
		_studio.Draw();
		var shared = await _studio.ClipboardAsync();
		Assert.Contains("\"name\":\"Mine\"", shared, StringComparison.Ordinal);
		_studio.Click("settingsOK");
		var stored = File.ReadAllLines(OptionFile);
		Assert.Contains("scriptkeybinds=true", stored);
		Assert.Contains("scriptkeymap=custom:Mine", stored);
		Assert.Contains("scriptkeyprofiles=[{\"name\":\"Mine\",\"base\":\"vscode\",\"keys\":{\"Ctrl+K Ctrl+M\":\"MoveLinesUp\",\"Alt+Up\":\"\",\"Ctrl+D\":\"Duplicate\"}}]", stored);
		OpenSettings("Script Keys");
		Fill("keysearch", "ctrl+d");
		_studio.Draw();
		Assert.True(_studio.Rects.ContainsKey("settings.key:Duplicate:Ctrl+D"));
		Assert.False(_studio.Rects.ContainsKey("settings.key:FindNext:F3"));
		_studio.Click("settings.button:delete");
		_studio.Click("confirm.yes");
		_studio.Click("settingsOK");
		stored = File.ReadAllLines(OptionFile);
		Assert.Contains("scriptkeymap=vscode", stored);
		Assert.DoesNotContain(stored, line => line.StartsWith("scriptkeyprofiles=[", StringComparison.Ordinal));
	}
}
