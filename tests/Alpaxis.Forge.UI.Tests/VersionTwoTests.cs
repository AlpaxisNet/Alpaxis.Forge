using System.Text;
using System.Text.Json.Nodes;
using Alpaxis.Forge.Editing;
using Alpaxis.Forge.Imaging;
using Alpaxis.Forge.Levels;
using Alpaxis.Forge.Mcp;
using Avalonia.Headless.XUnit;
using Avalonia.Input;

namespace Alpaxis.Forge.UI.Tests;

/// <summary>What needs version 2 of the level and map formats: turned tiles, further tilesets, other sizes and floors.</summary>
public sealed class VersionTwoTests : IDisposable
{
	private static readonly string Ground = string.Concat(Enumerable.Repeat("f/", 70));
	private static readonly string Hall = $"APXLEVEL 2\nsize 70 3\ntileset tiles1.png\ntileset winter.png id=2 type=1\nlayer 0:\n\t0 0 {Ground}\n\t0 1 {Ground}\n\t0 2 {Ground}\nend\nturns 0:\n\t3 1 104\nend\nlayer 1 tileset=2:\n\t68 2 HaHb\nend\nspot far x=66.5 y=1\n";
	private const string World = "APXMAP 2\nsize 2 1\nlevels:\n\thouse.apx yard.apx\nend\nlevels floor=-1:\n\t- cellar.apx\nend\n";
	private readonly MemoryStorage _files = new();
	private readonly Studio _studio;

	public VersionTwoTests()
	{
		foreach (var (name, text) in new[] { ("house.apx", "APXLEVEL 1\n"), ("yard.apx", "APXLEVEL 1\n"), ("cellar.apx", "APXLEVEL 1\nspot down x=3 y=4\n"), ("old.nw", "GLEVNW01\n"), ("hall.apx", Hall), ("world.apm", World), ("plain.apm", "APXMAP 1\nsize 2 1\nlevels:\n\thouse.apx yard.apx\nend\n"), ("wide.apm", "APXMAP 1\nsize 2 1\nlevels:\n\thouse.apx hall.apx\nend\n") })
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
		_studio.Draw();
	}

	private async Task<(bool Failed, string Text)> CallAsync(string tool, JsonObject arguments)
	{
		var tools = new McpRegistry();
		_studio.Editor.RegisterLevelTools(tools);
		var call = tools.CallAsync(tool, JsonNode.Parse(arguments.ToJsonString()));
		await _studio.WaitAsync(() => call.IsCompleted, "the tool");
		var result = await call;
		return (result.IsError, string.Join("\n", result.Content.Select(part => part.Text)));
	}

	private void Fill(string rect, string text)
	{
		_studio.Click(rect);
		_studio.Press(PhysicalKey.A, RawInputModifiers.Control);
		_studio.Type(text);
	}

	[AvaloniaFact]
	public void A_level_is_written_as_it_was_read_and_only_as_version_2_when_it_needs_it()
	{
		var level = LevelFormat.Decode(Encoding.UTF8.GetBytes(Hall), "hall.apx");
		Assert.Equal((70, 3, 1, 4), (level.Width, level.Height, TileTurn.Of(level.GetTile(0, 3, 1)), TileTurn.Of(level.GetTile(0, 5, 1))));
		Assert.Equal([new ExtraTileset(2, "winter.png", 1)], level.Tilesets);
		Assert.Equal(Hall, Encoding.UTF8.GetString(LevelFormat.Encode(level)));
		Assert.StartsWith("APXLEVEL 1\n", Encoding.UTF8.GetString(LevelFormat.Encode(LevelFormat.Decode(Encoding.UTF8.GetBytes("APXLEVEL 2\ntileset a.png\n"), "a.apx"))), StringComparison.Ordinal);
		foreach (var size in new[] { "0 5", "64 2000", "64" })
			Assert.Throws<LevelFormatException>(() => LevelFormat.Decode(Encoding.UTF8.GetBytes($"APXLEVEL 2\nsize {size}\n"), "a.apx"));
	}

	[AvaloniaFact]
	public void Turning_a_turned_tile_looks_like_turning_its_picture()
	{
		foreach (var step in new[] { TileTurn.Mirror, TileTurn.Flip, TileTurn.Rotate })
			for (var turn = 0; turn < 8; turn++)
				for (var at = 0; at < 9; at++)
				{
					var (x, y) = TileTurn.Source(at % 3, at / 3, 3, step);
					Assert.Equal(TileTurn.Source(x, y, 3, turn), TileTurn.Source(at % 3, at / 3, 3, TileTurn.Then(turn, step)));
				}
		var (tiles, width) = TileTurn.Block([1, 2, 3, 4, 5, 6], 3, TileTurn.Rotate);
		Assert.Equal(2, width);
		Assert.Equal([4, 1, 5, 2, 6, 3], tiles.Select(TileTurn.Index));
		Assert.All(tiles, tile => Assert.Equal(TileTurn.Rotate, TileTurn.Of(tile)));
		var again = tiles;
		for (var more = 0; more < 3; more++)
			(again, width) = TileTurn.Block(again, width, TileTurn.Rotate);
		Assert.Equal([1, 2, 3, 4, 5, 6], again);
		Assert.Equal(-1, TileTurn.With(-1, TileTurn.Flip));
	}

	[AvaloniaFact]
	public async Task Tiles_are_turned_in_the_palette_and_in_a_selection()
	{
		await OpenAsync("yard.apx");
		_studio.Click("tileset.mirrorTiles");
		Assert.Equal(TileTurn.Mirror, Level.Turn);
		_studio.Picture("180-turned-tiles");
		_studio.Click("tileset.turnTiles");
		Assert.Equal(TileTurn.Mirror | TileTurn.Rotate, Level.Turn);
		Level.Turn = 0;
		Assert.False((await CallAsync("level_set_tiles", new JsonObject { ["x"] = 2, ["y"] = 2, ["tiles"] = new JsonArray(new JsonArray(10, 11), new JsonArray(12, 13)), ["turns"] = new JsonArray(new JsonArray(0, 2)) })).Failed);
		Assert.Equal((10, TileTurn.With(11, 2)), (Level.Level.GetTile(0, 2, 2), Level.Level.GetTile(0, 3, 2)));
		_studio.Editor.Selection = new() { Active = true, X1 = 2, Y1 = 2, X2 = 3, Y2 = 3 };
		_studio.Editor.TurnTiles(Level, TileTurn.Rotate);
		Assert.Equal([12, 10, 13, 11], new[] { (2, 2), (3, 2), (2, 3), (3, 3) }.Select(at => TileTurn.Index(Level.Level.GetTile(0, at.Item1, at.Item2))));
		Assert.Contains("\"turns\"", (await CallAsync("level_get_tiles", new JsonObject { ["x"] = 2, ["y"] = 2, ["width"] = 2, ["height"] = 2 })).Text, StringComparison.Ordinal);
		_studio.Draw();
		Level.Undo();
		Assert.Equal((10, TileTurn.With(11, 2)), (Level.Level.GetTile(0, 2, 2), Level.Level.GetTile(0, 3, 2)));
		await Level.SaveAsync(_files);
		Assert.StartsWith("APXLEVEL 2\n", Saved("yard.apx"), StringComparison.Ordinal);
		Assert.Contains("turns 0:\n\t3 2 2\nend\n", Saved("yard.apx"), StringComparison.Ordinal);
		Assert.Equal(["how tiles are turned"], Level.Lost("yard.nw"));
		await OpenAsync("old.nw");
		_studio.Editor.TurnTiles(Level, TileTurn.Flip);
		Assert.Equal(0, Level.Turn);
		Assert.True((await CallAsync("level_fill_rect", new JsonObject { ["tile"] = 5, ["turn"] = 1, ["width"] = 2, ["height"] = 2 })).Failed);
	}

	[AvaloniaFact]
	public async Task A_layer_gets_its_own_tileset()
	{
		await OpenAsync("yard.apx");
		const string name = "winter.png";
		_studio.Assets.SetCustomImage(name, ImageCodec.EncodePng(new PixelImage(2048, 512)));
		var added = await CallAsync("level_set_layers", new JsonObject { ["action"] = "add" });
		Assert.False(added.Failed, added.Text);
		var looked = await CallAsync("level_set_layers", new JsonObject { ["action"] = "look", ["layer"] = 1, ["tileset"] = name, ["tileset_type"] = 1 });
		Assert.False(looked.Failed, looked.Text);
		Assert.Equal((name, 1), (Level.ExtraOf(1)!.Name, Level.ExtraOf(1)!.Type));
		Assert.Null(Level.ExtraOf(0));
		Assert.NotSame(Level.PictureAt(0, 1, 1), Level.PictureAt(1, 1, 1));
		Level.Layer = 1;
		_studio.Click("rtab.Layers");
		_studio.Picture("181-layer-tileset");
		await Level.SaveAsync(_files);
		Assert.Contains($"\ntileset {name} id=1 type=1\n", Saved("yard.apx"), StringComparison.Ordinal);
		Assert.Contains("\nlayer 1 tileset=1:\n", Saved("yard.apx"), StringComparison.Ordinal);
		Assert.True((await CallAsync("level_set_layers", new JsonObject { ["action"] = "look", ["layer"] = 1, ["tileset"] = "none.png" })).Failed);
		Assert.False((await CallAsync("level_set_layers", new JsonObject { ["action"] = "look", ["layer"] = 1, ["tileset"] = "" })).Failed);
		Assert.Empty(Level.Level.Tilesets);
	}

	[AvaloniaFact]
	public async Task A_level_gets_another_size_and_undo_brings_back_what_was_outside()
	{
		await OpenAsync("hall.apx");
		_studio.Click("rtab.Settings");
		_studio.Click("settings.resize");
		Fill("prompt.field:Width", "0");
		_studio.Click("prompt.ok");
		Assert.True(_studio.Editor.ShowPrompt);
		Fill("prompt.field:Width", "20");
		Fill("prompt.field:Height", "10");
		_studio.Picture("182-level-size");
		_studio.Click("prompt.ok");
		Assert.Equal((false, 20, 10, 0), (_studio.Editor.ShowPrompt, Level.Level.Width, Level.Level.Height, Level.Level.Objects.Count));
		Assert.Equal(4, TileTurn.Of(Level.Level.GetTile(0, 5, 1)));
		Level.Undo();
		Assert.Equal((70, 3, 1), (Level.Level.Width, Level.Level.Height, Level.Level.Objects.Count));
		Assert.False((await CallAsync("level_resize", new JsonObject { ["width"] = 100, ["height"] = 80 })).Failed);
		_studio.Draw();
		_studio.Picture("183-large-level");
		await OpenAsync("old.nw");
		Assert.True((await CallAsync("level_resize", new JsonObject { ["width"] = 100 })).Failed);
	}

	[AvaloniaFact]
	public async Task A_level_of_another_size_is_refused_on_a_map()
	{
		await OpenAsync("wide.apm");
		await _studio.WaitAsync(() => Level.Members[0].Level is not null, "the first level");
		Assert.Null(Level.Members[1].Level);
		Assert.NotEqual("", Level.Members[1].Refused);
		var before = Saved("hall.apx");
		await Level.SaveAsync(_files);
		Assert.Equal(before, Saved("hall.apx"));
	}

	[AvaloniaFact]
	public async Task Levels_of_a_map_keep_their_own_tileset_and_type()
	{
		const string Walls = "layer 0:\n\t0 0 QA\nend\n";
		const string Pair = "APXMAP 1\nsize 2 1\ntileset tiles1.png type=1\nlevels:\n\tplain.apx snow.apx\nend\n";
		foreach (var (name, text) in new[] { ("plain.apx", "APXLEVEL 1\n" + Walls), ("snow.apx", "APXLEVEL 1\ntileset winter.png\n" + Walls), ("pair.apm", Pair) })
			_files.Files["w/" + name] = Encoding.UTF8.GetBytes(text);
		_studio.Assets.SetCustomImage("winter.png", ImageCodec.EncodePng(new PixelImage(2048, 512)));
		await OpenAsync("pair.apm");
		await _studio.WaitAsync(() => Level.Members.All(member => member.Level is not null), "both levels");
		Assert.Equal((1, "tiles1.png"), (Level.GMap!.TilesetType, Level.GMap.Tileset()));
		Assert.Equal(Pair, Encoding.UTF8.GetString(Level.GMap.SaveText()));
		Assert.Equal((1, 0), (Level.TypeAt(0, 5, 5), Level.TypeAt(0, 70, 5)));
		Assert.Same(Level.MainTileset, Level.PictureAt(0, 5, 5));
		Assert.Same(_studio.Assets.TilesetPicture("winter.png"), Level.PictureAt(0, 70, 5));
		var (plain, snow) = (Saved("plain.apx"), Saved("snow.apx"));
		Level.Level.SetTile(0, 5, 5, 3);
		await Level.SaveAsync(_files);
		Assert.NotEqual(plain, Saved("plain.apx"));
		Assert.DoesNotContain("tileset", Saved("plain.apx"), StringComparison.Ordinal);
		Assert.Contains("tileset winter.png\n", snow, StringComparison.Ordinal);
		Assert.Contains("tileset winter.png\n", Saved("snow.apx"), StringComparison.Ordinal);
		Assert.True(Level.SetTileset("winter.png"));
		await Level.SaveAsync(_files);
		Assert.Contains("tileset winter.png type=1\n", Saved("pair.apm"), StringComparison.Ordinal);
		Assert.DoesNotContain("tileset", Saved("plain.apx"), StringComparison.Ordinal);
	}

	[AvaloniaFact]
	public async Task Tile_definitions_of_scripts_come_after_the_tilesets_of_levels_and_maps()
	{
		const string Walls = "layer 0:\n\t0 0 QA\nend\n";
		foreach (var (name, text) in new[] { ("plain.apx", "APXLEVEL 1\n" + Walls), ("snow.apx", "APXLEVEL 1\ntileset winter.png\n" + Walls), ("pair.apm", "APXMAP 1\nsize 2 1\nlevels:\n\tplain.apx snow.apx\nend\n"), ("named.apm", "APXMAP 1\nsize 2 1\ntileset cave.png\nlevels:\n\tplain.apx snow.apx\nend\n") })
			_files.Files["w/" + name] = Encoding.UTF8.GetBytes(text);
		foreach (var name in new[] { "winter.png", "cave.png", "script.png" })
			_studio.Assets.SetCustomImage(name, ImageCodec.EncodePng(new PixelImage(2048, 512)));
		foreach (var (file, plain) in new[] { ("pair.apm", "script.png"), ("named.apm", "cave.png") })
		{
			await OpenAsync(file);
			await _studio.WaitAsync(() => Level.Members.All(member => member.Level is not null), "both levels");
			Level.Tiledefs = [new Tiledef { Image = "script.png", Visible = true }];
			Level.ApplyTiledefs();
			Assert.Same(_studio.Assets.TilesetPicture(plain), Level.PictureAt(0, 5, 5));
			Assert.Same(_studio.Assets.TilesetPicture("winter.png"), Level.PictureAt(0, 70, 5));
		}
		foreach (var (file, picture) in new[] { ("plain.apx", "script.png"), ("snow.apx", "winter.png"), ("old.nw", "script.png") })
		{
			_files.Files["w/old.nw"] = Encoding.UTF8.GetBytes("GLEVNW01\nTILESET winter.png\n");
			await OpenAsync(file);
			Level.Tiledefs = [new Tiledef { Image = "script.png", Visible = true }];
			Level.ApplyTiledefs();
			Assert.Same(_studio.Assets.TilesetPicture(picture), Level.PictureAt(0, 5, 5));
		}
	}

	[AvaloniaFact]
	public async Task A_map_has_floors_that_are_shown_added_and_saved()
	{
		await OpenAsync("world.apm");
		Assert.Equal([-1, 0], Level.Floors());
		Assert.Equal(["house.apx", "yard.apx"], Level.Members.Select(member => member.File()));
		_studio.Click("canvas.floorDown");
		await _studio.WaitAsync(() => Level.Members.TrueForAll(member => member.Level is not null), "the levels of the floor");
		Assert.Equal((-1, "cellar.apx"), (Level.Floor, Assert.Single(Level.Members).File()));
		Assert.Equal((67.0, 4.0), (Assert.Single(Level.Level.Objects).X, Level.Level.Objects[0].Y));
		_studio.Click("rtab.Settings");
		_studio.Picture("184-floor");
		_studio.Click("floor.cell:0,0");
		Assert.Equal(["cellar.apx", "house_b1.apx"], Level.Members.Select(member => member.File()));
		_studio.Click("settings.floorAbove");
		Assert.Equal((1, 0), (Level.Floor, Level.Members.Count));
		_studio.Click("floor.cell:1,0");
		await Level.SaveAsync(_files);
		Assert.Equal("APXMAP 2\nsize 2 1\nlevels:\n\thouse.apx yard.apx\nend\nlevels floor=-1:\n\thouse_b1.apx cellar.apx\nend\nlevels floor=1:\n\t- yard_f1.apx\nend\n", Saved("world.apm"));
		Assert.StartsWith("APXLEVEL 1\n", Saved("house_b1.apx"), StringComparison.Ordinal);
		Assert.StartsWith("APXLEVEL 1\n", Saved("yard_f1.apx"), StringComparison.Ordinal);
		Assert.Contains("spot down x=3 y=4", Saved("cellar.apx"), StringComparison.Ordinal);
		Assert.Contains(Level.MapLost("world.gmap"), lost => lost.Contains("floor", StringComparison.Ordinal));
		_studio.Click("settings.deleteFloor");
		_studio.Click("confirm.yes");
		Assert.Equal((0, 2), (Level.Floor, Level.Floors().Count));
	}

	[AvaloniaFact]
	public async Task Agents_work_with_floors()
	{
		await OpenAsync("plain.apm");
		await _studio.WaitAsync(() => Level.Members.TrueForAll(member => member.Level is not null), "the levels");
		async Task<(bool Failed, string Text)> FloorAsync(string action, int floor, int column = 0) => await CallAsync("map_set_floor", new JsonObject { ["action"] = action, ["floor"] = floor, ["column"] = column, ["row"] = 0 });
		Assert.True((await FloorAsync("show", 1)).Failed);
		Assert.False((await FloorAsync("add", 1)).Failed);
		var added = await FloorAsync("add_level", 1, 1);
		Assert.Contains("yard_f1.apx", added.Text, StringComparison.Ordinal);
		Assert.True((await FloorAsync("add_level", 1, 1)).Failed);
		Assert.True((await FloorAsync("add_level", 1, 2)).Failed);
		Assert.False((await FloorAsync("show", 0)).Failed);
		Assert.Contains("floor 1", (await CallAsync("level_get_info", new JsonObject { ["level"] = "yard_f1.apx" })).Text, StringComparison.Ordinal);
		Assert.True((await FloorAsync("remove", 0)).Failed);
		Assert.False((await FloorAsync("remove_level", 1, 1)).Failed);
		Assert.False((await FloorAsync("remove", 1)).Failed);
		Assert.Equal([0], Level.Floors());
	}
}
