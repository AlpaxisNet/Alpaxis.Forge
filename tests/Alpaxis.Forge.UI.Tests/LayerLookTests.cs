using System.Text;
using System.Text.Json.Nodes;
using Alpaxis.Forge.Editing;
using Alpaxis.Forge.Geometry;
using Alpaxis.Forge.Imaging;
using Alpaxis.Forge.Levels;
using Alpaxis.Forge.Mcp;
using Avalonia.Headless.XUnit;
using Avalonia.Input;

namespace Alpaxis.Forge.UI.Tests;

public sealed class LayerLookTests : IDisposable
{
	private const string Roofs = "layer 1 name=roofs above=yes opacity=0.8 color=1,0.8,0.6 fade=yes:\n\t12 7 HaHb//Hd\nend\n";
	private static readonly LayerLook Look = new() { Name = "roofs", Above = true, Fade = true, Opacity = 0.8, Green = 0.8, Blue = 0.6 };
	private readonly MemoryStorage _files = new();
	private readonly Studio _studio;

	public LayerLookTests()
	{
		foreach (var (name, text) in new[] { ("house.apx", "APXLEVEL 1\n" + Roofs + "layer 3:\n\t1 1 Ha\nend\n"), ("yard.apx", "APXLEVEL 1\nlayer 1:\n\t1 1 Ha\nend\n"), ("old.nw", "GLEVNW01\n"), ("world.apm", "APXMAP 1\nsize 3 1\nlevels:\n\thouse.apx yard.apx old.nw\nend\n") })
			_files.Files["w/" + name] = Encoding.UTF8.GetBytes(text);
		_studio = new Studio(_files, "{\"tutorials\":[\"forge\",\"explorer\",\"server\",\"sync\",\"players\",\"tileset\",\"apx\",\"apm\",\"apa\",\"editor\",\"level\",\"play\"]}");
		if (_studio.Editor.ShowConfirm)
			_studio.Click("confirm.no");
	}

	public void Dispose() => _studio.Dispose();

	private LevelDocument Level => _studio.Editor.Docs[_studio.Editor.Active].Level!;

	private string Saved(string name) => Encoding.UTF8.GetString(_files.Files["w/" + name]);

	private async Task OpenAsync(string name)
	{
		await _studio.Editor.OpenPathAsync("w/" + name);
		await _studio.WaitAsync(() => Level.Members.TrueForAll(member => member.Level is not null), "the levels of the map");
		_studio.Click("rtab.Layers");
	}

	private void Fill(string field, string text)
	{
		_studio.Click("settings." + field);
		_studio.Press(PhysicalKey.A, RawInputModifiers.Control);
		_studio.Type(text);
	}

	[AvaloniaFact]
	public void The_look_of_a_layer_is_written_as_it_was_read()
	{
		var level = LevelFormat.Decode(Encoding.UTF8.GetBytes("APXLEVEL 1\n" + Roofs + "layer 2 name=empty:\nend\n"), "a.apx");
		Assert.Equal([LayerLook.Plain, Look, new LayerLook { Name = "empty" }], level.Layers.Select(layer => layer.Look));
		Assert.EndsWith(Roofs + "layer 2 name=empty:\nend\n", Encoding.UTF8.GetString(LevelFormat.Encode(level)), StringComparison.Ordinal);
		Assert.All(LevelFormat.Decode(NwFormat.Encode(level), "a.nw").Layers, layer => Assert.True(layer.Look.IsPlain));
		var odd = LevelFormat.Decode(Encoding.UTF8.GetBytes("APXLEVEL 1\nlayer 1 above=maybe opacity=7 color=1,2,0.5 glow=yes:\nend\n"), "a.apx");
		Assert.True(odd.Layers[1].Look.IsPlain);
	}

	[AvaloniaFact]
	public async Task The_look_is_changed_in_the_panel_undone_and_saved()
	{
		await OpenAsync("yard.apx");
		_studio.Click("layers.label:1");
		Fill("look.name", "roofs");
		Fill("look.opacity", "2");
		Assert.Equal(1, Level.LookOf(1).Opacity);
		Fill("look.opacity", "0.5");
		_studio.Click("look.fade");
		Assert.Equal(new LayerLook { Name = "roofs", Opacity = 0.5, Above = true, Fade = true }, Level.LookOf(1));
		_studio.Picture("130-layer-look");
		_studio.Click("layers.down:1");
		Assert.Equal(("roofs", ""), (Level.LookOf(0).Name, Level.LookOf(1).Name));
		Assert.False(Level.AnyAbove(0));
		_studio.Click("layers.up:0");
		_studio.Click("look.above");
		Assert.Equal((false, false), (Level.LookOf(1).Above, Level.LookOf(1).Fade));
		Assert.True(Level.Undo());
		Assert.True(Level.LookOf(1).Fade);
		await Level.SaveAsync(_files);
		Assert.Contains("\nlayer 1 name=roofs above=yes opacity=0.5 fade=yes:\n\t1 1 Ha\nend\n", Saved("yard.apx"), StringComparison.Ordinal);
		Assert.Equal(["the look of 1 layer (roofs)"], Level.Lost("w/yard.nw"));
	}

	[AvaloniaFact]
	public async Task Every_level_of_a_map_keeps_its_layers_and_older_ones_have_no_look()
	{
		await OpenAsync("world.apm");
		Assert.Equal(4, Level.Level.Layers.Count);
		Assert.Equal([Look, LayerLook.Plain, LayerLook.Plain], new[] { 0, 64, 128 }.Select(x => Level.LookAt(1, x, 0)));
		_studio.Click("layers.label:1");
		Fill("look.name", "tops");
		Assert.Equal(["tops", "tops", ""], new[] { 0, 64, 128 }.Select(x => Level.LookAt(1, x, 0).Name));
		Assert.Equal((0.8, 1.0), (Level.LookAt(1, 0, 0).Opacity, Level.LookAt(1, 64, 0).Opacity));
		Assert.True(Level.Undo());
		Assert.Equal(["roofs", "", ""], new[] { 0, 64, 128 }.Select(x => Level.LookAt(1, x, 0).Name));
		Assert.True(Level.Redo());
		await Level.SaveAsync(_files);
		Assert.Contains("\nlayer 1 name=tops above=yes opacity=0.8 color=1,0.8,0.6 fade=yes:\n\t12 7 HaHb//Hd\nend\n", Saved("house.apx"), StringComparison.Ordinal);
		Assert.Contains("\nlayer 3:\n\t1 1 Ha\nend\n", Saved("house.apx"), StringComparison.Ordinal);
		Assert.Contains("\nlayer 1 name=tops:\n\t1 1 Ha\nend\n", Saved("yard.apx"), StringComparison.Ordinal);
		await OpenAsync("old.nw");
		Assert.True(_studio.Rects.ContainsKey("look.needsOwn"));
	}

	[AvaloniaTheory]
	[InlineData("old.gmap", "GRMAP001\nWIDTH 1\nHEIGHT 1\nLEVELNAMES\n\"five.nw\"\nLEVELNAMESEND\n")]
	[InlineData("new.apm", "APXMAP 1\nsize 1 1\nlevels:\n\tfive.nw\nend\n")]
	public async Task A_map_takes_three_layers_of_an_older_level(string name, string map)
	{
		_files.Files["w/" + name] = Encoding.UTF8.GetBytes(map);
		_files.Files["w/five.nw"] = Encoding.UTF8.GetBytes("GLEVNW01\n" + string.Concat(Enumerable.Range(0, 5).Select(layer => $"BOARD 1 1 1 {layer} AB\n")));
		await OpenAsync(name);
		Assert.Equal([1, 1, 1], Level.Level.Layers.Select(layer => layer.Tiles[65]).Where(tile => tile >= 0));
		await OpenAsync("five.nw");
		Assert.Equal(5, Level.Level.Layers.Count);
	}

	[AvaloniaFact]
	public void Layers_are_tinted_and_split_at_the_players()
	{
		var level = Level;
		level.Tileset = new PixelImage(2048, 512, Enumerable.Repeat((byte)200, 2048 * 512 * 4).Select((value, at) => at % 4 == 3 ? (byte)255 : value).ToArray(), false);
		level.Level.EnsureLayer(1);
		level.Level.SetTile(1, 0, 0, 5);
		level.SetLook(1, _ => new LayerLook { Above = true, Opacity = 0.6, Red = 0 });
		var area = RectI.From(0, 0, 1, 1);
		Assert.Equal(new Rgba4(80, 200, 200, 255), Rgba4.Of(level.Bitmap(area, 1), 3, 3));
		Assert.Equal(new Rgba4(200, 200, 200, 255), Rgba4.Of(level.Bitmap(area, 1, LevelDocument.BelowPlayers), 3, 3));
		Assert.Equal(new Rgba4(0, 200, 200, 153), Rgba4.Of(level.Bitmap(area, 1, 1), 3, 3));
		Assert.NotEqual(level.TileSum(area), level.TileSum(area, LevelDocument.BelowPlayers));
		var before = level.TileSum(area);
		level.SetLook(1, look => look with { Opacity = 0.4 });
		Assert.NotEqual(before, level.TileSum(area));
	}

	private sealed record Rgba4(int R, int G, int B, int A)
	{
		public static Rgba4 Of(PixelImage image, int x, int y) => image.At(x, y) is var color ? new Rgba4(color.R, color.G, color.B, color.A) : null!;
	}

	[AvaloniaFact]
	public async Task A_roof_fades_over_the_player()
	{
		await OpenAsync("house.apx");
		_studio.Click("mainToolbar:play");
		await _studio.WaitAsync(() => _studio.Editor.PlayMode, "play mode");
		(_studio.Editor.PlayX, _studio.Editor.PlayY) = (12.5 * 16, 7.5 * 16);
		await _studio.WaitAsync(() => _studio.Editor.LayerSolid(1) == 0, "the roof to fade out");
		_studio.Picture("131-under-the-roof");
		(_studio.Editor.PlayX, _studio.Editor.PlayY) = (30 * 16, 30 * 16);
		await _studio.WaitAsync(() => _studio.Editor.LayerSolid(1) == 1, "the roof to come back");
	}

	[AvaloniaFact]
	public async Task Agents_style_layers()
	{
		var tools = new McpRegistry();
		_studio.Editor.RegisterLevelTools(tools);
		async Task<(bool Failed, string Text)> CallAsync(JsonObject arguments)
		{
			arguments.TryAdd("action", "look");
			var call = tools.CallAsync("level_set_layers", JsonNode.Parse(arguments.ToJsonString()));
			await _studio.WaitAsync(() => call.IsCompleted, "the tool");
			var result = await call;
			return (result.IsError, string.Join("\n", result.Content.Select(part => part.Text)));
		}
		await OpenAsync("old.nw");
		await OpenAsync("yard.apx");
		Assert.Contains("roofs", (await CallAsync(new JsonObject { ["layer"] = 1, ["name"] = "roofs", ["fade"] = true, ["color"] = new JsonArray(1, 0.5, 0.5) })).Text, StringComparison.Ordinal);
		Assert.Equal(new LayerLook { Name = "roofs", Above = true, Fade = true, Green = 0.5, Blue = 0.5 }, Level.LookOf(1));
		Assert.False((await CallAsync(new JsonObject { ["layer"] = 1, ["above"] = false })).Failed);
		Assert.Equal(new LayerLook { Name = "roofs", Green = 0.5, Blue = 0.5 }, Level.LookOf(1));
		foreach (var arguments in new[] { new JsonObject { ["layer"] = 0, ["above"] = true }, new JsonObject { ["layer"] = 1, ["opacity"] = 3 }, new JsonObject { ["layer"] = 0, ["level"] = "old.nw", ["name"] = "a" } })
			Assert.True((await CallAsync(arguments)).Failed, arguments.ToJsonString());
		await OpenAsync("world.apm");
		Assert.False((await CallAsync(new JsonObject { ["action"] = "move", ["layer"] = 1, ["to"] = 2 })).Failed);
		Assert.Equal(["", "roofs"], new[] { 1, 2 }.Select(layer => Level.LookAt(layer, 0, 0).Name));
	}
}
