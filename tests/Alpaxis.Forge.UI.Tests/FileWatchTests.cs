using System.Text;
using Alpaxis.Forge.Imaging;
using Alpaxis.Forge.Levels;
using Alpaxis.Forge.Storage;
using Avalonia.Headless.XUnit;
using Avalonia.Input;

namespace Alpaxis.Forge.UI.Tests;

public sealed class FileWatchTests : IDisposable
{
	private const string Level = "APXLEVEL 1\nnpc x=4 y=5 image=door.png:\n\tmessage {0};\nend\n";
	private const string Walk = "GANI0001\nSPRITE    0 SPRITES            0    0   24   12 shadow\nDEFAULTSPRITES sprites.png\nLOOP\nANI\n   0   {0}   0\n   0   0   0\n   0   0   0\n   0   0   0\n\nANIEND\n";
	private readonly string _folder = Path.Combine(AppContext.BaseDirectory, "watch-" + Guid.NewGuid().ToString("N"));
	private readonly Studio _studio;

	public FileWatchTests()
	{
		Directory.CreateDirectory(_folder);
		Write("town.apx", string.Format(Level, "one"));
		Write("walk.gani", string.Format(Walk, 1));
		Write("notes.txt", "first\nsecond\nthird");
		Write("world.apm", "APXMAP 1\nsize 2 1\nlevels:\n\ttown.apx east.apx\nend\n");
		_studio = new Studio(new FileSystemStorage(), Settings);
	}

	public void Dispose()
	{
		_studio.Dispose();
		Directory.Delete(_folder, true);
	}

	private string Settings => "{\"tutorials\":[\"forge\",\"explorer\",\"server\",\"sync\",\"players\",\"tileset\",\"apx\",\"apm\",\"apa\",\"editor\",\"level\",\"script\",\"gani\",\"mcp\",\"npc\"],\"workingDir\":" + System.Text.Json.Nodes.JsonValue.Create(_folder).ToJsonString() + "}";

	private string In(string name) => Path.Combine(_folder, name);

	private void Write(string name, string text) => File.WriteAllText(In(name), text, Encoding.Latin1);

	private Alpaxis.Forge.UI.App.Doc Doc => _studio.Editor.Docs[_studio.Editor.Active];

	private async Task OpenAsync(string name)
	{
		_studio.Editor.OpenStudioFile(In(name));
		await _studio.WaitAsync(() => Doc.Title == name, name);
		for (var end = DateTime.UtcNow.AddSeconds(1.2); DateTime.UtcNow < end; await Task.Delay(50))
			_studio.Draw();
	}

	private string Script() => Doc.Level!.Level.Objects.Find(item => item.Type == LevelObjectKind.Npc)?.Code ?? "";

	[AvaloniaFact]
	public async Task A_level_changed_by_another_program_is_loaded_in_place()
	{
		await OpenAsync("town.apx");
		var (level, zoom, pan) = (Doc.Level!, Doc.Level!.Zoom, Doc.Level!.PanX);
		_studio.Editor.OpenScript(Doc, 0);
		var script = Doc.Script!;
		_studio.Editor.Active--;
		Write("town.apx", string.Format(Level, "two"));
		await _studio.WaitAsync(() => Script().Contains("message two", StringComparison.Ordinal), "the new level");
		Assert.Same(level, Doc.Level);
		Assert.Equal((zoom, pan, false), (level.Zoom, level.PanX, level.Dirty));
		Assert.Contains("message two", script.Editor.Text, StringComparison.Ordinal);
		Assert.True(level.Undo());
		Assert.Contains("message one", Script(), StringComparison.Ordinal);
	}

	[AvaloniaFact]
	public async Task A_thumbnail_follows_the_picture_on_disk()
	{
		File.WriteAllBytes(In("door.png"), ImageCodec.EncodePng(new PixelImage(16, 16)));
		var folder = Path.GetFileName(_folder);
		await _studio.ShownAsync("explorer:" + folder);
		_studio.Click("explorer:" + folder, MouseButton.Right);
		_studio.Click("menu:Show Thumbnails");
		await _studio.ShownAsync("thumbnail.picture:door.png");
		File.WriteAllText(In("door.png"), "no picture");
		await _studio.WaitAsync(() => !_studio.Rects.ContainsKey("thumbnail.picture:door.png"), "the picture to be read again");
	}

	[AvaloniaFact]
	public async Task Unsaved_changes_are_only_replaced_after_a_question()
	{
		await OpenAsync("town.apx");
		Doc.Level!.Level.Objects[0].X = 20;
		Doc.Level.Dirty = true;
		Write("town.apx", string.Format(Level, "two"));
		await _studio.WaitAsync(() => _studio.Editor.ShowConfirm, "the question");
		_studio.Picture("80-changed-outside");
		_studio.Click("confirm.no");
		await Task.Delay(1300);
		_studio.Draw();
		Assert.Equal((false, 20.0), (_studio.Editor.ShowConfirm, Doc.Level.Level.Objects[0].X));
		Write("town.apx", string.Format(Level, "three"));
		await _studio.WaitAsync(() => _studio.Editor.ShowConfirm, "the next question");
		_studio.Click("confirm.yes");
		await _studio.WaitAsync(() => Script().Contains("message three", StringComparison.Ordinal), "the new level");
		Assert.Equal((false, 4.0), (Doc.Level.Dirty, Doc.Level.Level.Objects[0].X));
	}

	[AvaloniaFact]
	public async Task Saving_here_is_not_taken_for_a_change_by_somebody_else()
	{
		await OpenAsync("town.apx");
		Doc.Level!.Snapshot();
		Doc.Level.Level.Objects[0].X = 20;
		Doc.Level.Dirty = true;
		_studio.Click("mainToolbar:save");
		await _studio.WaitAsync(() => !Doc.Level.Dirty, "the saved level");
		Doc.Level.Level.Objects[0].X = 21;
		Doc.Level.Dirty = true;
		await Task.Delay(1500);
		_studio.Draw();
		Assert.Equal((false, 21.0, 1), (_studio.Editor.ShowConfirm, Doc.Level.Level.Objects[0].X, Doc.Level.History().Undo));
	}

	[AvaloniaFact]
	public async Task Files_are_saved_by_themselves_a_moment_after_the_last_change()
	{
		await OpenAsync("town.apx");
		var town = Doc;
		void Move(int to) => (town.Level!.Level.Objects[0].X, town.Level.Dirty) = (to, true);
		async Task PassAsync(double seconds)
		{
			for (var end = DateTime.UtcNow.AddSeconds(seconds); DateTime.UtcNow < end; await Task.Delay(50))
				_studio.Draw();
		}
		Move(20);
		await PassAsync(3.5);
		Assert.True(town.Level!.Dirty);
		_studio.Editor.Autosave = true;
		await PassAsync(2);
		Move(21);
		await PassAsync(2);
		Assert.True(town.Level.Dirty);
		await _studio.WaitAsync(() => _studio.Editor.Status == "Saved town.apx", "the saved level");
		Assert.False(town.Level.Dirty);
		Assert.Contains("x=21", File.ReadAllText(In("town.apx")), StringComparison.Ordinal);
		await OpenAsync("notes.txt");
		_studio.Editor.AutoReload = false;
		Write("notes.txt", "from another program");
		Doc.Script!.Editor.SetText("mine");
		Doc.Script.Dirty = true;
		var blank = _studio.Editor.Docs.First(doc => doc.Level is { Path: "" }).Level!;
		blank.Dirty = true;
		await PassAsync(4);
		Assert.Equal("from another program", File.ReadAllText(In("notes.txt")));
		Assert.True(blank.Dirty);
		Assert.False(_studio.Editor.ShowConfirm);
	}

	[AvaloniaFact]
	public async Task Unsaved_work_of_an_earlier_run_is_saved_only_after_another_change()
	{
		await OpenAsync("notes.txt");
		Doc.Script!.Editor.SetText("earlier");
		Doc.Script.Dirty = true;
		await _studio.WaitAsync(() => Encoding.UTF8.GetString(_studio.Host.Stored.GetValueOrDefault("session.json") ?? []).Contains("earlier", StringComparison.Ordinal), "the stored tabs");
		using var next = new Studio(new FileSystemStorage(), Settings, _studio.Host.Stored["session.json"]);
		next.Editor.Autosave = true;
		await next.WaitAsync(() => next.Editor.Docs.Exists(doc => doc.Script is { Dirty: true }), "the restored tab");
		var text = next.Editor.Docs.Find(doc => doc.Script is not null)!.Script!;
		for (var end = DateTime.UtcNow.AddSeconds(4); DateTime.UtcNow < end; await Task.Delay(50))
			next.Draw();
		Assert.Equal((true, "first\nsecond\nthird"), (text.Dirty, File.ReadAllText(In("notes.txt"))));
		text.Editor.SetText("later");
		await next.WaitAsync(() => !text.Dirty, "the saved text");
		Assert.Equal("later", File.ReadAllText(In("notes.txt")));
	}

	[AvaloniaFact]
	public async Task What_is_changed_while_a_file_is_written_stays_unsaved()
	{
		var files = new HeldStorage(new FileSystemStorage());
		using var studio = new Studio(files, Settings);
		foreach (var name in new[] { "town.apx", "walk.gani" })
		{
			studio.Editor.OpenStudioFile(In(name));
			await studio.WaitAsync(() => studio.Editor.Docs[studio.Editor.Active].Title == name, name);
			var doc = studio.Editor.Docs[studio.Editor.Active];
			void Change(int to)
			{
				if (doc.Level is { } level)
				{
					(level.Level.Objects[0].X, level.Dirty) = (to, true);
					return;
				}
				doc.Gani!.Frames[0].Dirs[0][0].XOffset = to;
				studio.Editor.MarkGaniDirty(doc);
			}
			Change(20);
			var (held, before) = (new TaskCompletionSource(), files.Written);
			files.Held = held;
			studio.Click("mainToolbar:save");
			await studio.WaitAsync(() => files.Written > before, "the file on the disk");
			Change(21);
			await Task.Delay(1500);
			studio.Draw();
			Assert.False(studio.Editor.ShowConfirm);
			files.Held = null;
			held.SetResult();
			await studio.WaitAsync(() => studio.Editor.Status == "Saved " + name, "the end of the save");
			Assert.True(doc.Level?.Dirty ?? doc.GaniDirty);
			Assert.Equal("*" + name, doc.Title);
			await Task.Delay(1200);
			studio.Draw();
			Assert.False(studio.Editor.ShowConfirm);
			studio.Click("mainToolbar:save");
			await studio.WaitAsync(() => doc.Title == name, "the second save");
			Assert.Contains("21", File.ReadAllText(In(name)), StringComparison.Ordinal);
		}
	}

	[AvaloniaFact]
	public async Task A_map_that_was_saved_in_part_is_not_taken_for_changed_by_somebody_else()
	{
		Write("east.apx", string.Format(Level, "east"));
		var files = new HeldStorage(new FileSystemStorage()) { Refused = "east.apx" };
		using var studio = new Studio(files, Settings);
		studio.Editor.OpenStudioFile(In("world.apm"));
		await studio.WaitAsync(() => studio.Editor.Docs[studio.Editor.Active].Title == "world.apm", "the map");
		var level = studio.Editor.Docs[studio.Editor.Active].Level!;
		foreach (var item in level.Level.Objects)
			item.Y = 9;
		level.Dirty = true;
		studio.Click("mainToolbar:save");
		await studio.WaitAsync(() => studio.Editor.Status.Contains("in use", StringComparison.Ordinal), "the failure");
		Assert.Contains("y=9", File.ReadAllText(In("town.apx")), StringComparison.Ordinal);
		await Task.Delay(1500);
		studio.Draw();
		Assert.Equal((false, true), (studio.Editor.ShowConfirm, level.Dirty));
		files.Refused = null;
		studio.Click("mainToolbar:save");
		await studio.WaitAsync(() => !level.Dirty, "the second save");
		Assert.Contains("y=9", File.ReadAllText(In("east.apx")), StringComparison.Ordinal);
		Assert.Equal(2, files.Written);
	}

	[AvaloniaFact]
	public async Task A_level_of_an_open_map_is_loaded_again_and_a_new_one_appears()
	{
		await OpenAsync("world.apm");
		await _studio.WaitAsync(() => Script().Contains("message one", StringComparison.Ordinal), "the first level");
		Write("town.apx", string.Format(Level, "two"));
		await _studio.WaitAsync(() => Script().Contains("message two", StringComparison.Ordinal), "the changed level");
		Assert.Null(Doc.Level!.Members[1].Level);
		Write("east.apx", string.Format(Level, "east"));
		await _studio.WaitAsync(() => Doc.Level!.Members[1].Level is not null, "the new level");
		Assert.Contains(Doc.Level.Level.Objects, item => item.X == 68 && item.Code.Contains("message east", StringComparison.Ordinal));
	}

	[AvaloniaFact]
	public async Task An_animation_is_loaded_again_and_a_second_save_keeps_the_edit()
	{
		await OpenAsync("walk.gani");
		_studio.Picture("81-animation-tab");
		Doc.GaniView!.Zoom = 4;
		Write("walk.gani", string.Format(Walk, 7));
		await _studio.WaitAsync(() => Doc.Gani!.Frames[0].Dirs[0][0].XOffset == 7, "the new animation");
		Assert.Equal((4.0, false, 1), (Doc.GaniView.Zoom, Doc.GaniDirty, Doc.GaniView.Undo.Count));
		Doc.Gani!.Frames[0].Dirs[0][0].XOffset = 9;
		_studio.Editor.MarkGaniDirty(Doc);
		for (var time = 0; time < 2; time++)
			await _studio.Editor.SaveGaniDocAsync(Doc);
		Assert.Contains("0   9   0", File.ReadAllText(In("walk.gani")), StringComparison.Ordinal);
	}

	[AvaloniaFact]
	public async Task A_text_keeps_the_caret_and_can_be_taken_back()
	{
		await OpenAsync("notes.txt");
		var editor = Doc.Script!.Editor;
		editor.Editor.SetCaret(editor.Editor.IndexOf(1, 3), false);
		Write("notes.txt", "zero\r\nsecond again\r\nthird");
		await _studio.WaitAsync(() => editor.Text == "zero\nsecond again\nthird", "the new text");
		Assert.Equal((1, 3, true, false), (editor.Editor.LineOf(editor.Editor.Caret), editor.Editor.Caret - editor.Editor.LineStarts[1], Doc.Script.Returns, Doc.Script.Dirty));
		Assert.True(editor.Editor.Undo());
		Assert.Equal("first\nsecond\nthird", editor.Text);
	}

	[AvaloniaFact]
	public async Task The_explorer_and_the_file_list_follow_the_folder()
	{
		await _studio.ShownAsync("explorer:walk.gani");
		Assert.True(_studio.Assets.TryFindWorkspaceFile("walk.gani", out _));
		Directory.CreateDirectory(In("art"));
		File.WriteAllBytes(In("art/sprites9.png"), ImageCodec.EncodePng(new PixelImage(4, 4)));
		File.Move(In("walk.gani"), In("run.gani"));
		await _studio.ShownAsync("explorer:run.gani");
		await _studio.ShownAsync("explorer:art");
		Assert.DoesNotContain("explorer:walk.gani", _studio.Rects.Keys);
		Assert.False(_studio.Assets.TryFindWorkspaceFile("walk.gani", out _));
		await _studio.WaitAsync(() => _studio.Assets.Image("sprites9.png") is not null, "the new picture");
	}

	private void Menu(string on, string entry)
	{
		_studio.Click(on, MouseButton.Right);
		_studio.Click("menu:" + entry);
	}

	private async Task AnswerAsync(string text)
	{
		await _studio.ShownAsync("prompt");
		_studio.Press(PhysicalKey.A, Avalonia.Input.RawInputModifiers.Control);
		_studio.Type(text);
		_studio.Press(PhysicalKey.Enter);
	}

	[AvaloniaFact]
	public async Task Files_of_the_working_folder_can_be_renamed_moved_copied_and_deleted()
	{
		await OpenAsync("town.apx");
		await _studio.ShownAsync("explorer:town.apx");
		_studio.Click("explorer:town.apx", MouseButton.Right);
		_studio.Picture("82-file-menu");
		_studio.Click("menu:Rename...");
		await AnswerAsync("city.apx");
		await _studio.ShownAsync("explorer:city.apx");
		Assert.Equal((false, true, "city.apx"), (File.Exists(In("town.apx")), File.Exists(In("city.apx")), Doc.Title));
		Assert.EndsWith("/city.apx", Doc.Level!.Path, StringComparison.Ordinal);
		_studio.Click("explorer:" + Path.GetFileName(_folder), MouseButton.Right);
		_studio.Picture("83-folder-menu");
		_studio.Click("menu:New Folder...");
		await AnswerAsync("maps");
		await _studio.ShownAsync("explorer:maps");
		Menu("explorer:city.apx", "Cut");
		Menu("explorer:maps", "Paste city.apx");
		await _studio.WaitAsync(() => File.Exists(In("maps/city.apx")) && !File.Exists(In("city.apx")), "the moved file");
		await _studio.WaitAsync(() => Doc.Level.Path.EndsWith("/maps/city.apx", StringComparison.Ordinal), "the tab to follow");
		Menu("explorer:maps", "Rename...");
		await AnswerAsync("levels");
		await _studio.ShownAsync("explorer:levels");
		await _studio.WaitAsync(() => Doc.Level.Path.EndsWith("/levels/city.apx", StringComparison.Ordinal), "the tab to follow its folder");
		Menu("explorer:levels", "Duplicate");
		await _studio.ShownAsync("explorer:levels-copy");
		Assert.True(File.Exists(In("levels-copy/city.apx")));
		Menu("explorer:notes.txt", "Copy");
		Menu("explorer:levels", "Paste notes.txt");
		await _studio.WaitAsync(() => File.Exists(In("levels/notes.txt")), "the copy");
		Menu("explorer:notes.txt", "Duplicate");
		await _studio.ShownAsync("explorer:notes-copy.txt");
		Menu("explorer:levels", "Delete...");
		await _studio.WaitAsync(() => _studio.Editor.ShowConfirm, "the question");
		_studio.Picture("84-delete-folder");
		_studio.Click("confirm.no");
		Assert.True(Directory.Exists(In("levels")));
		Menu("explorer:levels", "Delete...");
		_studio.Click("confirm.yes");
		await _studio.WaitAsync(() => !Directory.Exists(In("levels")), "the deleted folder");
		await _studio.WaitAsync(() => !_studio.Editor.Docs.Exists(doc => doc.Title == "city.apx"), "its tab to close");
		Assert.True(File.Exists(In("notes.txt")));
	}

	[AvaloniaFact]
	public async Task A_rename_never_replaces_a_file_or_changes_the_format()
	{
		await _studio.ShownAsync("explorer:town.apx");
		Write("city.apx", string.Format(Level, "city"));
		Menu("explorer:town.apx", "Rename...");
		await AnswerAsync("town.nw");
		Assert.True(_studio.Rects.ContainsKey("prompt"));
		await AnswerAsync("city.apx");
		await _studio.WaitAsync(() => _studio.Editor.Status.Contains("exists already", StringComparison.Ordinal), "the refusal");
		Assert.Contains("message one", File.ReadAllText(In("town.apx")), StringComparison.Ordinal);
		Assert.Contains("message city", File.ReadAllText(In("city.apx")), StringComparison.Ordinal);
	}

	[AvaloniaFact]
	public async Task Tabs_have_a_menu_to_close_and_rename()
	{
		foreach (var name in new[] { "town.apx", "walk.gani", "notes.txt" })
			await OpenAsync(name);
		string[] Titles() => [.. _studio.Editor.Docs.Select(doc => doc.Title)];
		Assert.Equal(["untitled.apx", "town.apx", "walk.gani", "notes.txt"], Titles());
		_studio.Click("tab:1", MouseButton.Right);
		_studio.Picture("85-tab-menu");
		_studio.Click("menu:Rename...");
		await AnswerAsync("city.apx");
		await _studio.WaitAsync(() => Titles()[1] == "city.apx", "the new title");
		Assert.True(File.Exists(In("city.apx")));
		Menu("tab:0", "Rename...");
		await AnswerAsync("draft");
		Assert.Equal("draft.apx", Titles()[0]);
		Menu("tab:1", "Close to the Left");
		Assert.Equal(["city.apx", "walk.gani", "notes.txt"], Titles());
		Menu("tab:1", "Close to the Right");
		Assert.Equal(["city.apx", "walk.gani"], Titles());
		_studio.Editor.Docs[0].Level!.Dirty = true;
		Menu("tab:1", "Close Others");
		await _studio.WaitAsync(() => _studio.Editor.ShowConfirm, "the question");
		_studio.Click("confirm.no");
		Assert.Equal(2, Titles().Length);
		Menu("tab:1", "Close Others");
		_studio.Click("confirm.yes");
		Assert.Equal(["walk.gani"], Titles());
		Menu("tab:0", "Close");
		Assert.Empty(Titles());
	}

	[AvaloniaFact]
	public async Task Files_from_the_system_open_after_the_tabs_of_the_last_start()
	{
		using var fresh = new Studio(new FileSystemStorage(), Settings);
		fresh.Editor.OpenFiles([In("town.apx"), In("walk.gani")]);
		await fresh.WaitAsync(() => fresh.Editor.Docs.Exists(doc => doc.Title == "town.apx") && fresh.Editor.Docs.Exists(doc => doc.Title == "walk.gani"), "both files");
	}

	[AvaloniaFact]
	public void The_explorer_can_be_dragged_to_the_other_side_and_stays_there()
	{
		var width = _studio.Rects["explorer.connect"].Dx;
		_studio.Carry("column:explorer", "mainToolbar:play");
		Assert.True(_studio.Rects["explorer.dock"].Min.X > 1000);
		_studio.Picture("86-dragging-the-explorer");
		_studio.LetGo("mainToolbar:play");
		_studio.Picture("87-explorer-right");
		Assert.Equal((true, 1494, width), (_studio.Editor.ExplorerRight, _studio.Rects["explorer.connect"].Max.X, _studio.Rects["explorer.connect"].Dx));
		Assert.DoesNotContain("explorer.dock", _studio.Rects.Keys);
		using (var next = new Studio(new FileSystemStorage(), Encoding.UTF8.GetString(_studio.Host.Stored["settings.json"])))
			Assert.True(next.Editor.ExplorerRight);
		_studio.Click("column:explorer", MouseButton.Right);
		_studio.Picture("88-explorer-heading-menu");
		_studio.Click("menu:Move to the Left Side");
		Assert.Equal((false, 6), (_studio.Editor.ExplorerRight, _studio.Rects["explorer.connect"].Min.X));
		_studio.Carry("column:explorer", "explorer.search");
		_studio.LetGo("explorer.search");
		Assert.False(_studio.Editor.ExplorerRight);
	}
}
