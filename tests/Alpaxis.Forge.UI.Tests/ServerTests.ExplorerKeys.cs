using System.Text;
using Avalonia.Headless.XUnit;
using Avalonia.Input;

namespace Alpaxis.Forge.UI.Tests;

public sealed partial class ServerTests
{
	[AvaloniaFact]
	public async Task The_explorer_is_used_with_the_keys()
	{
		foreach (var name in new[] { "a", "b", "c" })
			_game.Files["levels/" + name + "note.txt"] = Encoding.UTF8.GetBytes("text of " + name);
		await OpenLevelsAsync();
		_studio.Click("explorer:anote.txt");
		_studio.Press(PhysicalKey.ArrowDown);
		_studio.Press(PhysicalKey.F2);
		Assert.True(_studio.Editor.ShowPrompt);
		Answer("dnote.txt");
		await _studio.WaitAsync(() => _game.Files.ContainsKey("levels/dnote.txt"), "the new name");
		Assert.False(_game.Files.ContainsKey("levels/bnote.txt"));
		await _studio.ShownAsync("explorer:dnote.txt");
		_studio.Click("explorer:anote.txt");
		_studio.Press(PhysicalKey.ArrowDown, RawInputModifiers.Shift);
		_studio.Press(PhysicalKey.Delete);
		Assert.True(_studio.Editor.ShowConfirm);
		_studio.Picture("330-delete-with-key");
		_studio.Click("confirm.yes");
		await _studio.WaitAsync(() => !_game.Files.ContainsKey("levels/anote.txt") && !_game.Files.ContainsKey("levels/cnote.txt"), "both files to be deleted");
		Assert.True(_game.Files.ContainsKey("levels/dnote.txt"));
		_game.Files["levels/enote.txt"] = "new"u8.ToArray();
		_studio.Click("explorer:dnote.txt");
		_studio.Press(PhysicalKey.F5);
		await _studio.ShownAsync("explorer:enote.txt");
		_studio.Press(PhysicalKey.Backspace);
		_studio.Press(PhysicalKey.ArrowLeft);
		Assert.DoesNotContain("explorer:enote.txt", _studio.Rects.Keys);
		_studio.Press(PhysicalKey.ArrowRight);
		await _studio.ShownAsync("explorer:enote.txt");
		_studio.Type("enote");
		_studio.Draw();
		Assert.DoesNotContain("explorer:dnote.txt", _studio.Rects.Keys);
		_studio.Press(PhysicalKey.Enter);
		_studio.Picture("331-found-with-keys");
		_studio.Press(PhysicalKey.Enter);
		await _studio.WaitAsync(() => _studio.Editor.Docs.Any(doc => doc.Title == "enote.txt"), "the file");
	}

	[AvaloniaFact]
	public async Task A_key_leaves_a_row_alone_whose_mark_was_taken_away()
	{
		foreach (var name in new[] { "a", "b" })
			_game.Files["levels/" + name + "note.txt"] = Encoding.UTF8.GetBytes("text of " + name);
		await OpenLevelsAsync();
		_studio.Click("explorer:anote.txt");
		_studio.ClickWith("explorer:bnote.txt", RawInputModifiers.Control);
		_studio.ClickWith("explorer:bnote.txt", RawInputModifiers.Control);
		_studio.Press(PhysicalKey.Delete);
		Assert.True(_studio.Editor.ShowConfirm);
		_studio.Click("confirm.yes");
		await _studio.WaitAsync(() => !_game.Files.ContainsKey("levels/anote.txt"), "the marked file to be deleted");
		Assert.True(_game.Files.ContainsKey("levels/bnote.txt"));
		await _studio.WaitAsync(() => !_studio.Rects.ContainsKey("explorer:anote.txt"), "the shorter list");
		_studio.ClickWith("explorer:bnote.txt", RawInputModifiers.Control);
		_studio.ClickWith("explorer:bnote.txt", RawInputModifiers.Control);
		_studio.Press(PhysicalKey.Delete);
		Assert.False(_studio.Editor.ShowConfirm);
	}

	[AvaloniaFact]
	public async Task The_thumbnails_are_used_with_the_keys()
	{
		foreach (var name in new[] { "a", "b", "c" })
			_game.Files["levels/" + name + "note.txt"] = Encoding.UTF8.GetBytes("text of " + name);
		await OpenLevelsAsync();
		Pick("levels", "Show Thumbnails");
		await _studio.ShownAsync("thumbnail:anote.txt");
		_studio.Click("thumbnail:anote.txt");
		_studio.Press(PhysicalKey.ArrowRight);
		_studio.Press(PhysicalKey.Delete);
		Assert.True(_studio.Editor.ShowConfirm);
		_studio.Click("confirm.yes");
		await _studio.WaitAsync(() => !_studio.Rects.ContainsKey("thumbnail:bnote.txt"), "the file to be gone");
		Assert.True(_game.Files.ContainsKey("levels/anote.txt"));
		_studio.Click("thumbnail:anote.txt");
		_studio.Type("cnote");
		_studio.Draw();
		Assert.DoesNotContain("thumbnail:anote.txt", _studio.Rects.Keys);
		_studio.Press(PhysicalKey.Enter);
		_studio.Press(PhysicalKey.Enter);
		await _studio.WaitAsync(() => _studio.Editor.Docs.Any(doc => doc.Title == "cnote.txt"), "the file");
	}
}
