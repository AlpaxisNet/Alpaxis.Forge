using System.Globalization;
using Alpaxis.Forge.UI.Keys;
using Avalonia.Headless.XUnit;
using Avalonia.Input;

namespace Alpaxis.Forge.UI.Tests;

public sealed partial class ServerTests
{
	private VimMode Vim => Script.Assist.Vim!;

	private string Marked => Script.Editor.Text.Insert(Script.Editor.CaretShown, "|");

	private Task OpenVimAsync(string more = "") => OpenWithKeysAsync("scriptkeybinds=true\r\nscriptkeymap=nvim\r\nscripttabwidth=2\r\nscriptusetabs=false\r\n" + more, "a\n");

	private void Put(string marked)
	{
		Script.Editor.SetText(marked.Replace("|", "", StringComparison.Ordinal));
		Script.Editor.Editor.SetCaret(marked.IndexOf('|', StringComparison.Ordinal), false);
		_studio.Draw();
	}

	[AvaloniaTheory]
	[InlineData(false)]
	[InlineData(true)]
	public async Task Neovim_keys_do_what_vim_does(bool apart)
	{
		await OpenVimAsync();
		await _studio.SetClipboardAsync("CLIP");
		var wrong = new List<string>();
		foreach (var (before, keys, after, caret) in VimCases.All)
		{
			Put(before);
			_studio.Keys(keys, apart);
			var (expected, got) = caret ? (after, Marked) : (after.Replace("|", "", StringComparison.Ordinal), Script.Editor.Text);
			if (got != expected)
				wrong.Add(string.Create(CultureInfo.InvariantCulture, $"{before} + {keys} = {got} instead of {expected} [{Vim.Status}] {Vim.Message}").Replace("\n", "\\n", StringComparison.Ordinal).Replace("\u001b", "<Esc>", StringComparison.Ordinal).Replace("\u0016", "<C-V>", StringComparison.Ordinal).Replace("\r", "<CR>", StringComparison.Ordinal).Replace("\b", "<BS>", StringComparison.Ordinal));
			_studio.Keys("\u001b\u001b");
		}
		Assert.True(wrong.Count == 0, string.Create(CultureInfo.InvariantCulture, $"{wrong.Count} of {VimCases.All.Length}:\n") + string.Join("\n", wrong));
	}

	[AvaloniaFact]
	public async Task The_caret_is_a_block_and_text_beside_a_block_appears_on_every_line()
	{
		await OpenVimAsync();
		Put("function onCreated() {\n  this.price = 5;\n  |this.name = \"a\";\n  this.size = 2;\n}\n");
		Assert.Equal(("-- NORMAL --", true), (Vim.Status, Script.Editor.BlockCaret));
		_studio.Picture("250-vim-normal");
		_studio.Keys("viw");
		Assert.Equal("-- VISUAL --", Vim.Status);
		_studio.Picture("251-vim-visual");
		_studio.Keys("\u001b");
		Put("|ab\nab\nab");
		_studio.Keys("\u0016jjl");
		Assert.Equal(("-- VISUAL BLOCK --", 2), (Vim.Status, Script.Editor.More.Count));
		_studio.Picture("252-vim-block");
		_studio.Keys("I// x");
		Assert.Equal(("// xab\n// xab\n// xab", false), (Script.Editor.Text, Script.Editor.BlockCaret));
		_studio.Press(PhysicalKey.W, RawInputModifiers.Control);
		Assert.Equal("// ab\n// ab\n// ab", Script.Editor.Text);
		_studio.Keys("\u001b");
		Assert.Empty(Script.Editor.More);
		Put("\ta|b\n  ab");
		_studio.Keys("\u0016jd");
		Assert.Equal("\ta\n  a", Script.Editor.Text);
		Put("|abc def");
		_studio.Keys("2d");
		Assert.Equal("-- NORMAL --  2d", Vim.Status);
		_studio.Keys("\u001bvV");
		Assert.Equal("-- VISUAL LINE --", Vim.Status);
		_studio.Keys("\u001b:wx");
		Assert.Equal(":wx", Vim.Status);
		_studio.Keys("\b");
		Assert.Equal(":w", Vim.Status);
	}

	[AvaloniaFact]
	public async Task The_clipboard_is_pasted_while_inserting_and_is_a_register()
	{
		await OpenVimAsync();
		await _studio.SetClipboardAsync("xy");
		Put("|ab");
		_studio.Press(PhysicalKey.V, RawInputModifiers.Control | RawInputModifiers.Shift);
		await _studio.WaitAsync(() => Script.Editor.Text == "xyab", "Ctrl+Shift+V");
		_studio.Keys("\u001b0i\u0016");
		await _studio.WaitAsync(() => Script.Editor.Text == "xyxyab", "Ctrl+V while inserting");
		Put("|ab\ncd");
		_studio.Keys("\"+yy");
		await _studio.WaitAsync(() => _studio.ClipboardAsync().GetAwaiter().GetResult() == "ab\n", "the line on the clipboard");
		_studio.Keys("j\"+p");
		await _studio.WaitAsync(() => Script.Editor.Text == "ab\ncd\nab", "the line of the clipboard");
		_studio.Keys("u");
		Assert.Equal("ab\ncd", Script.Editor.Text);
		_studio.Keys("gg\u0016j");
		for (var frame = 0; frame < 5; frame++)
		{
			await Task.Delay(20);
			_studio.Draw();
		}
		Assert.Equal(("ab\ncd", "-- VISUAL BLOCK --"), (Script.Editor.Text, Vim.Status));
	}

	[AvaloniaFact]
	public async Task Macros_and_substitutions_say_what_they_do()
	{
		await OpenVimAsync();
		Put("|a\nb");
		_studio.Keys("qw");
		Assert.Equal("-- NORMAL --  recording @w", Vim.Status);
		_studio.Keys("A(");
		_studio.Press(PhysicalKey.ArrowLeft);
		_studio.Keys("x\u001bq");
		Assert.Equal("-- NORMAL --", Vim.Status);
		var first = Script.Editor.Text.Split('\n')[0];
		_studio.Keys("j@w");
		Assert.Equal(first.Replace('a', 'b'), Script.Editor.Text.Split('\n')[1]);
		_studio.Keys("u");
		Assert.Equal(first + "\nb", Script.Editor.Text);
		Put("|a");
		_studio.Keys("qeqqeix\u001b@eq");
		Assert.Equal("xa", Script.Editor.Text);
		_studio.Keys("@e");
		Assert.Contains("stopped", Vim.Message, StringComparison.Ordinal);
		Assert.True(Script.Editor.Text.Length > 10);
		_studio.Keys("u");
		Assert.Equal("xa", Script.Editor.Text);
		Put("|a a\na");
		_studio.Keys(":%s/a/b/gn\r");
		Assert.Equal(("3 matches on 2 lines", "a a\na"), (Vim.Message, Script.Editor.Text));
		_studio.Keys(":%s/a/b/gc\r");
		Assert.Equal("Replace with \"b\"? y n a q l", Vim.Status);
		_studio.Picture("253-vim-confirm");
		_studio.Keys("zyn");
		Assert.Equal("b a\na", Script.Editor.Text);
		_studio.Keys("y");
		Assert.Equal(("2 substitutions", "b a\nb", "-- NORMAL --"), (Vim.Message, Script.Editor.Text, Vim.Status));
		_studio.Keys(":%s/zz/b/\r");
		Assert.Contains("not found", Vim.Message, StringComparison.Ordinal);
		_studio.Keys(":'xs/a/b/\r");
		Assert.Contains("no mark x", Vim.Message, StringComparison.Ordinal);
		Script.Editor.ReadOnly = true;
		_studio.Keys(":%s/b/a/g\r");
		Assert.Equal("b a\nb", Script.Editor.Text);
		Script.Editor.ReadOnly = false;
		Put("|" + string.Concat(Enumerable.Repeat("a b\n", 5000)));
		var watch = System.Diagnostics.Stopwatch.StartNew();
		_studio.Keys(":%s/a/x/\r");
		Assert.Equal(5000, Script.Editor.Text.Count(character => character == 'x'));
		_studio.Keys("gg\u0016Gd");
		Assert.DoesNotContain("x", Script.Editor.Text, StringComparison.Ordinal);
		Assert.True(watch.Elapsed < TimeSpan.FromSeconds(15), "took " + watch.Elapsed);
	}

	[AvaloniaFact]
	public async Task An_insertion_is_one_step_to_undo()
	{
		await OpenVimAsync();
		Put("|a");
		_studio.Keys("ihello\u001bu");
		Assert.Equal("a", Script.Editor.Text);
		_studio.Press(PhysicalKey.R, RawInputModifiers.Control);
		Assert.Equal("helloa", Script.Editor.Text);
		Put("|a");
		_studio.Keys("ione\u001batwo\u001b");
		Assert.Equal("onetwoa", Script.Editor.Text);
		_studio.Keys("u");
		Assert.Equal("onea", Script.Editor.Text);
		Put("|a");
		_studio.Keys("xib\u001bic");
		_studio.Press(PhysicalKey.Z, RawInputModifiers.Control);
		_studio.Press(PhysicalKey.Z, RawInputModifiers.Control);
		_studio.Keys("de\u001bu");
		Assert.Equal("", Script.Editor.Text);
	}

	[AvaloniaFact]
	public async Task Selections_of_the_mouse_are_visual_mode_and_shown_places_are_not()
	{
		await OpenVimAsync("scriptfolding=true\r\n");
		Put("|abc def");
		Script.Editor.Editor.Select(4, 6);
		_studio.Keys("d");
		Assert.Equal("abc f", Script.Editor.Text);
		Script.Editor.Editor.Select(0, 3);
		Vim.OnShown();
		_studio.Keys("x");
		Assert.Equal("bc f", Script.Editor.Text);
		Put("|a\nb");
		Script.Editor.ReadOnly = true;
		_studio.Keys("ddxihJjyy");
		Assert.Equal(("a\n|b", "-- NORMAL --"), (Marked, Vim.Status));
		Script.Editor.ReadOnly = false;
		_studio.Keys("p");
		Assert.Equal("a\nb\nb", Script.Editor.Text);
		Put("|function f() {\n  a;\n  b;\n}\nc;");
		_studio.Keys("zc");
		_studio.Keys("j");
		Assert.Equal("}", Script.Editor.Text[Script.Editor.CaretShown..][..1]);
		_studio.Keys("k");
		Assert.Equal((0, 2), (Script.Editor.CaretShown, Script.Editor.Hidden.Count));
		_studio.Keys("zo");
		Assert.Empty(Script.Editor.Hidden);
		Put("|a" + string.Concat(Enumerable.Repeat("\nb", 200)));
		_studio.Press(PhysicalKey.D, RawInputModifiers.Control);
		Assert.True(Script.Editor.Editor.LineOf(Script.Editor.Editor.Caret) > 5);
		_studio.Press(PhysicalKey.U, RawInputModifiers.Control);
		Assert.Equal(0, Script.Editor.Editor.LineOf(Script.Editor.Editor.Caret));
		_studio.Press(PhysicalKey.F, RawInputModifiers.Control);
		Assert.True(Script.Editor.ScrollY > 0 && !_studio.Rects.ContainsKey("find"));
	}

	[AvaloniaFact]
	public async Task The_command_line_saves_and_closes_a_script()
	{
		await OpenVimAsync();
		var docs = _studio.Editor.Docs.Count;
		_studio.Keys("ggix\u001b:w\r");
		await _studio.WaitAsync(() => _nc.Weapons["-Shop"].Script.StartsWith("xa", StringComparison.Ordinal), "the script on the server");
		_studio.Keys(":nothing\r");
		Assert.Contains("nothing", Vim.Message, StringComparison.Ordinal);
		_studio.Keys("iy\u001b:q\r");
		Assert.True(_studio.Editor.ShowConfirm);
		_studio.Click("confirm.no");
		Assert.Equal(docs, _studio.Editor.Docs.Count);
		_studio.Click("script.editor");
		_studio.Keys(":wq\r");
		await _studio.WaitAsync(() => _studio.Editor.Docs.Count == docs - 1, "the closed script");
		Assert.StartsWith("yxa", _nc.Weapons["-Shop"].Script, StringComparison.Ordinal);
	}

	[AvaloniaFact]
	public async Task The_window_of_an_npc_has_the_modes_and_refuses_a_taken_name()
	{
		await OpenVimAsync();
		_studio.Editor.Active = 0;
		_studio.Draw();
		var level = _studio.Editor.Docs[0].Level!;
		level.AddObject(new Levels.LevelObject { Type = Levels.LevelObjectKind.Npc, Name = "guard", X = 5, Y = 5, Code = "a;\n" });
		level.AddObject(new Levels.LevelObject { Type = Levels.LevelObjectKind.Npc, Name = "baker", X = 9, Y = 5, Code = "b;\n" });
		_studio.Click("rtab.Built-In Objects");
		void OpenNpc()
		{
			_studio.Open("npcRow:0");
			Assert.True(_studio.Rects.ContainsKey("npcDialog"));
		}
		OpenNpc();
		_studio.Click("npc.name");
		_studio.Press(PhysicalKey.A, RawInputModifiers.Control);
		_studio.Type("baker");
		_studio.Click("npcEditor");
		_studio.Keys("ggix\u001b");
		_studio.Picture("255-vim-npc");
		_studio.Keys(":w\r");
		Assert.True(_studio.Rects.ContainsKey("npcDialog"));
		Assert.Equal(("guard", "a;\n"), (level.Level.Objects[0].Name, level.Level.Objects[0].Code));
		_studio.Keys(":q\r");
		Assert.False(_studio.Rects.ContainsKey("npcDialog"));
		OpenNpc();
		_studio.Click("npcEditor");
		_studio.Keys("ggix\u001b:wq\r");
		Assert.False(_studio.Rects.ContainsKey("npcDialog"));
		Assert.Equal("xa;\n", level.Level.Objects[0].Code);
	}

	[AvaloniaFact]
	public async Task Neovim_is_a_choice_of_the_script_keys_and_goes_with_suggestions()
	{
		await OpenWithKeysAsync("lspcompletion=true\r\n", "function onCreated() {\n}\n");
		Assert.Null(Script.Assist.Vim);
		OpenSettings("Script Keys");
		_studio.Click("dd:settings.option:scriptkeymap");
		_studio.Click("dropdown:Neovim");
		_studio.Draw();
		_studio.Picture("254-vim-choice");
		_studio.Click("settingsOK");
		Assert.Contains("scriptkeymap=nvim", File.ReadAllLines(OptionFile));
		_studio.Click("script.editor");
		Assert.Equal("-- NORMAL --", Vim.Status);
		Put("|function onCreated() {\n  findplay\n}\n");
		_studio.Keys("jA");
		_studio.Type("e");
		await _studio.WaitAsync(() => Script.Assist.Found is not null, "the suggestions");
		_studio.Press(PhysicalKey.Enter);
		Assert.Contains("findplayer(", Script.Editor.Text, StringComparison.Ordinal);
		_studio.Keys("\u001b\u001b");
		Assert.Equal(("-- NORMAL --", true), (Vim.Status, Script.Assist.Found is null));
		OpenSettings("Script Keys");
		_studio.Click("dd:settings.option:scriptkeymap");
		_studio.Click("dropdown:VS Code");
		_studio.Click("settingsOK");
		_studio.Draw();
		Assert.Equal((null, false), (Script.Assist.Vim, Script.Editor.BlockCaret));
	}
}
