using System.Text;
using Alpaxis.Forge.Formats;
using Alpaxis.Forge.Gani;
using Alpaxis.Forge.Levels;
using Alpaxis.Forge.Text;
using Avalonia.Headless.XUnit;
using Avalonia.Input;

namespace Alpaxis.Forge.UI.Tests;

/// <summary>What all three formats have: who made a file, the checks and the view of changes.</summary>
public sealed class AllFormatsTests : IDisposable
{
	private const string About = "about author=Mara text=\"Harbour, winter version\"\n";
	private const string House = "APXLEVEL 1\n" + About + "layer 0:\n\t0 0 AAAA\nend\nlink x=5 y=6 to=gone.apx newx=1 newy=1\nsign x=10 y=20:\n\tHello\nend\n";
	private static readonly string[] Letters = ["a", "b", "c", "d", "e", "f"];
	private readonly MemoryStorage _files = new();
	private readonly Studio _studio;

	public AllFormatsTests()
	{
		_files.Files["w/house.apx"] = Encoding.UTF8.GetBytes(House);
		_files.Files["w/walk.apa"] = Encoding.UTF8.GetBytes("APXANI 1\n" + About + "sprite 1 SPRITES 0 0 24 12 shadow\nframe:\n\t1 0 0\nend\n");
		_studio = new Studio(_files, "{\"tutorials\":[\"forge\",\"explorer\",\"server\",\"sync\",\"players\",\"tileset\",\"apx\",\"apm\",\"apa\",\"editor\",\"level\",\"play\",\"gani\"]}");
		if (_studio.Editor.ShowConfirm)
			_studio.Click("confirm.no");
	}

	public void Dispose() => _studio.Dispose();

	private string Saved(string name) => Encoding.UTF8.GetString(_files.Files["w/" + name]);

	private async Task OpenAsync(string name)
	{
		await _studio.Editor.OpenPathAsync("w/" + name);
		_studio.Draw();
	}

	private void Fill(string rect, string text)
	{
		_studio.Click(rect);
		_studio.Press(PhysicalKey.A, RawInputModifiers.Control);
		_studio.Press(PhysicalKey.Backspace);
		_studio.Type(text);
	}

	[AvaloniaFact]
	public void Every_format_says_who_made_a_file()
	{
		var said = new FileAbout("Mara", "Harbour, winter version");
		Assert.Equal("Harbour, winter version (by Mara)", said.ToString());
		foreach (var text in new[] { House, "APXANI 1\n" + About, "APXMAP 1\nsize 1 1\n" + About + "levels:\n\thouse.apx\nend\n" })
			Assert.Equal(said, FileAbout.Of(Encoding.UTF8.GetBytes(text)));
		Assert.Equal(FileAbout.None, FileAbout.Of(Encoding.UTF8.GetBytes("GLEVNW01\n" + About)));
		Assert.Contains(About, Encoding.UTF8.GetString(LevelFormat.Encode(ApxFormat.Decode(Encoding.UTF8.GetBytes(House)))), StringComparison.Ordinal);
		Assert.Contains(About, Encoding.UTF8.GetString(ApaFormat.Encode(ApaFormat.Decode(_files.Files["w/walk.apa"]))), StringComparison.Ordinal);
		var map = GMap.Parse(Encoding.UTF8.GetBytes("APXMAP 1\nsize 1 1\n" + About + "levels:\n\thouse.apx\nend\n"));
		map.Modified = true;
		Assert.Contains(About, Encoding.UTF8.GetString(map.SaveText()), StringComparison.Ordinal);
	}

	[AvaloniaFact]
	public async Task The_author_is_changed_in_the_settings()
	{
		await OpenAsync("house.apx");
		_studio.Click("rtab.Settings");
		Fill("settings.author", "Ann B");
		_studio.Picture("200-about-level");
		_studio.Click("mainToolbar:save");
		await _studio.WaitAsync(() => Saved("house.apx").Contains("about author=\"Ann B\" text=\"Harbour, winter version\"", StringComparison.Ordinal), "the saved level");
		Assert.Contains("what it says about itself", _studio.Editor.Docs[_studio.Editor.Active].Level!.Lost("house.nw"));
		await OpenAsync("walk.apa");
		Fill("gani.about", "");
		Fill("gani.author", "Ann");
		_studio.Picture("201-about-animation");
		_studio.Click("mainToolbar:save");
		await _studio.WaitAsync(() => Saved("walk.apa").Contains("about author=Ann\n", StringComparison.Ordinal), "the saved animation");
	}

	[AvaloniaFact]
	public async Task The_checks_list_what_does_not_work_and_show_the_place()
	{
		await OpenAsync("house.apx");
		_studio.Click("levelToolbar:functions");
		_studio.Click("menu:Check Level");
		await _studio.ShownAsync("check:0");
		_studio.Picture("202-checks");
		_studio.Click("check:0");
		var level = _studio.Editor.Docs[_studio.Editor.Active].Level!;
		var chosen = Assert.Single(_studio.Editor.SelectedObjects);
		Assert.Equal(LevelObjectKind.Link, level.Level.Objects[chosen].Type);
		level.Level.Objects.RemoveAt(chosen);
		var before = _studio.Rects.Keys.Count(name => name.StartsWith("check:", StringComparison.Ordinal));
		_studio.Click("checks.again");
		await _studio.WaitAsync(() => _studio.Rects.Keys.Count(name => name.StartsWith("check:", StringComparison.Ordinal)) < before, "the shorter list");
	}

	[AvaloniaTheory]
	[InlineData("hall.apx", "APXLEVEL 2\nsize 70 64\n", "hall.apm", "hall.apm")]
	[InlineData("hall.apx", "APXLEVEL 2\nsize 70 64\n", "hall.1-0.apx", "hall.apm")]
	[InlineData("hall.apx", "APXLEVEL 2\nsize 60 64\n", "hall.apm", "")]
	[InlineData("hall.apm", "APXMAP 1\nsize 1 1\nlevels:\n\thouse.apx\nend\nlevels floor=-1:\n\thouse.apx\nend\n", "hall.-1.apm", "hall.-1.apm")]
	public async Task The_checks_warn_of_files_with_a_name_the_game_gives(string file, string text, string other, string made)
	{
		_files.Files["C:/w/house.apx"] = Encoding.UTF8.GetBytes(House);
		_files.Files["C:/w/" + file] = Encoding.UTF8.GetBytes(text);
		_files.Files["C:/w/" + other] = [];
		await _studio.Editor.OpenPathAsync("C:/w/" + file);
		_studio.Draw();
		var (problems, _) = await _studio.Editor.FindProblems(_studio.Editor.Docs[_studio.Editor.Active]);
		Assert.Equal(made == "" ? [] : [$"a map named {made} of"], problems.Where(problem => problem.Kind == "file").Select(problem => problem.Text[problem.Text.IndexOf("a map", StringComparison.Ordinal)..(problem.Text.IndexOf(" of ", StringComparison.Ordinal) + 3)]));
	}

	[AvaloniaFact]
	public async Task The_changes_stand_beside_the_saved_file()
	{
		await OpenAsync("house.apx");
		_studio.Click("rtab.Settings");
		Fill("settings.music", "town.ogg");
		_studio.Click("tab:" + _studio.Editor.Active, MouseButton.Right);
		_studio.Click("menu:Show Changes");
		await _studio.ShownAsync("change:0");
		_studio.Picture("203-changes");
		_studio.Click("mainToolbar:save");
		await _studio.WaitAsync(() => Saved("house.apx").Contains("settings music=town.ogg", StringComparison.Ordinal), "the saved level");
		_studio.Click("changes.again");
		await _studio.WaitAsync(() => !_studio.Rects.ContainsKey("change:0"), "no differences");
	}

	[AvaloniaFact]
	public void Lines_are_put_beside_each_other()
	{
		Assert.Equal([new(0, 0, true), new(1, 1, false), new(2, -1, false), new(3, 2, true), new(-1, 3, false), new(4, 4, true)], LineChange.Compare(["a", "b", "c", "d", "f"], ["a", "x", "d", "e", "f"]));
		Assert.All(LineChange.Compare(Letters, Letters), row => Assert.True(row.Same));
		Assert.Equal(6, LineChange.Compare([], Letters).Count(row => row.Before < 0));
		Assert.Equal(6, LineChange.Compare(Letters, []).Count(row => row.After < 0));
	}
}
