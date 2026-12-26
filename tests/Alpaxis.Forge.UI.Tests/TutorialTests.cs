using System.Text;
using Alpaxis.Forge.Geometry;
using Alpaxis.Forge.UI.App;
using Avalonia.Headless.XUnit;

namespace Alpaxis.Forge.UI.Tests;

/// <summary>Every callout of a tutorial finds the control it is about.</summary>
public sealed class TutorialTests : IDisposable
{
	private const string Sprites = "sprite 0 SPRITES at=0,0 size=24,12 name=shadow\nframe wait=1:\n\tdown 0 12,36\nend\n";
	private readonly MemoryStorage _files = new();
	private Studio? _studio;

	public void Dispose() => _studio?.Dispose();

	private Studio Open(string tutorial)
	{
		foreach (var (name, text) in new[] { ("old.nw", "GLEVNW01\n"), ("field.apx", "APXLEVEL 1\nlayer 0:\nend\n"), ("world.apm", "APXMAP 1\nsize 1 1\nlevels:\n\tfield.apx\nend\n"), ("tiles.apt", "APXTILES 1\nimage tiles.png\n"), ("heads.apu", "APXPACKAGE 1\npackage Heads\n"), ("walk.apa", "APXANI 1\n" + Sprites), ("shop.gs2", "function onCreated() {\n}\n") })
			_files.Files["w/" + name] = Encoding.UTF8.GetBytes(text);
		_studio = new Studio(_files, "{\"tutorials\":[" + string.Join(',', ForgeEditor.TutorialNames.Where(name => name != tutorial).Select(name => "\"" + name + "\"")) + "]}");
		return _studio;
	}

	internal static List<string> Walk(Studio studio, string tutorial)
	{
		if (studio.Editor.ShowConfirm)
			studio.Click("confirm.no");
		studio.Draw();
		var window = RectI.From(0, 0, 1500, 900);
		List<string> shown = [];
		for (var step = 0; step < 30 && studio.Editor.TutorialNow is var (name, title) && name == tutorial; step++)
		{
			Assert.Equal(studio.Rects["tutorial"], studio.Rects["tutorial"].Intersect(window));
			studio.Picture($"36-tutorial-{tutorial}-{step}");
			shown.Add(title);
			studio.Click("tutorialNext");
		}
		return shown;
	}

	[AvaloniaTheory]
	[InlineData("forge", "", "Import Motion", "Updates")]
	[InlineData("explorer", "")]
	[InlineData("level", "old.nw")]
	[InlineData("apx", "field.apx")]
	[InlineData("apm", "world.apm")]
	[InlineData("tileset", "tiles.apt")]
	[InlineData("package", "heads.apu")]
	[InlineData("gani", "walk.apa")]
	[InlineData("apa", "walk.apa")]
	[InlineData("script", "shop.gs2")]
	[InlineData("editor", "shop.gs2")]
	[InlineData("particle", "tool:Particle")]
	[InlineData("levelgen", "tool:LevelGen")]
	[InlineData("setshape", "tool:Setshape")]
	[InlineData("beautify", "tool:Beautify")]
	[InlineData("map", "map")]
	[InlineData("mcp", "mcp")]
	[InlineData("player", "player")]
	[InlineData("reference", "reference")]
	[InlineData("play", "field.apx")]
	[InlineData("movie", "walk.apa")]
	[InlineData("npc", "walk.apa", "Image")]
	public async Task Every_callout_is_shown(string tutorial, string open, params string[] missing)
	{
		var studio = Open(tutorial);
		if (open.StartsWith("tool:", StringComparison.Ordinal))
			studio.Editor.OpenUtility(Enum.Parse<DocKind>(open[5..]), "Tool");
		else if (open == "reference")
		{
			if (studio.Editor.ShowConfirm)
				studio.Click("confirm.no");
			studio.Click("titlebar:tbTools");
			studio.Click("menu:GameScript Reference");
		}
		else if (open.Contains('.', StringComparison.Ordinal))
			{
			studio.Editor.OpenStudioFile("w/" + open);
			await studio.WaitAsync(() => studio.Editor.Docs.Exists(doc => doc.Title == open), open);
		}
		if (tutorial is "play" or "movie")
			studio.Click(tutorial == "play" ? "mainToolbar:play" : "mainToolbar:movieMode");
		if (tutorial == "movie")
			studio.Click("confirm.yes");
		if (tutorial == "npc")
			studio.Editor.OpenGaniScript(studio.Editor.Docs[studio.Editor.Active], studio.Editor.Docs[studio.Editor.Active].Gani!);
		(studio.Editor.ShowMapGen, studio.Editor.ShowPlayer) = (open == "map", open == "player");
		if (open == "mcp")
		{
			studio.Host.McpFolder = Directory.CreateDirectory(Path.Combine(AppContext.BaseDirectory, "tutorial-mcp")).FullName;
			studio.Editor.StartMcp();
			(studio.Editor.ShowSettings, studio.Editor.SettingsTab) = (true, 5);
		}
		Assert.Equal(ForgeEditor.TutorialTitles(tutorial).Except(missing), Walk(studio, tutorial));
		Assert.False(studio.Editor.TutorialShown);
	}

	[AvaloniaFact]
	public void What_is_new_is_also_shown_to_those_who_saw_the_first_tutorial()
	{
		_studio = new Studio(_files, "{\"tutorials\":[\"forge\",\"level\",\"script\",\"gani\"]}");
		Assert.Equal(ForgeEditor.TutorialTitles("explorer"), Walk(_studio, "explorer"));
		Assert.Equal(ForgeEditor.TutorialTitles("apx"), Walk(_studio, "apx"));
		Assert.False(_studio.Editor.TutorialShown);
	}
}
