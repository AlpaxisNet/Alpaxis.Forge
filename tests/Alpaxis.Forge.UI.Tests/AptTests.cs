using System.Globalization;
using System.Text;
using Alpaxis.Forge.Editing;
using Alpaxis.Forge.Geometry;
using Alpaxis.Forge.Imaging;
using Alpaxis.Forge.Levels;
using Alpaxis.Forge.Theme;
using Alpaxis.Forge.UI.App;
using Avalonia;
using Avalonia.Headless.XUnit;
using Avalonia.Input;

namespace Alpaxis.Forge.UI.Tests;

public sealed class AptTests : IDisposable
{
	private const string Valley = "APXTILES 1\nimage valley.png\noutside at=0,2\ntype mud like=swamp speed=0.5\ntiles mud at=4,0 size=2,2\ntiles water 6,0\ntiles blocking at=2,26 size=2,2\nanimate at=8,0 steps=3 step=1,0 time=100\nbreak bush at=2,26 size=2,2 left=2,28 by=sword,lift glove=1 carry=261\n";
	private readonly MemoryStorage _files = new();
	private readonly Studio _studio;

	public AptTests()
	{
		Put("valley.apt", Valley);
		Put("field.apx", "APXLEVEL 2\ntileset valley.apt\nlayer 0:\nend\n");
		Put("plain.apx", "APXLEVEL 1\ntileset valley.png\n");
		Put("old.nw", "GLEVNW01\n");
		_files.Files["w/valley.png"] = Sheet();
		_studio = new Studio(_files, "{\"tutorials\":[\"forge\",\"explorer\",\"server\",\"sync\",\"players\",\"tileset\",\"apx\",\"apm\",\"apa\",\"editor\",\"level\",\"play\"]}");
		_studio.Assets.SetCustomImage("valley.png", Sheet());
		_studio.Assets.SetCustomImage("valley.apt", _files.Files["w/valley.apt"]);
		if (_studio.Editor.ShowConfirm)
			_studio.Click("confirm.no");
	}

	public void Dispose() => _studio.Dispose();

	private LevelDocument Level => _studio.Editor.ActiveLevel()!;

	private TilesetTab Tab => _studio.Editor.ActiveTileset()!;

	private void Put(string name, string text) => _files.Files["w/" + name] = Encoding.UTF8.GetBytes(text);

	private string Saved(string name) => Encoding.UTF8.GetString(_files.Files["w/" + name]);

	private static byte[] Sheet()
	{
		var picture = new PixelImage(2048, 512);
		for (var y = 0; y < 512; y++)
			for (var x = 0; x < 2048; x++)
				picture.Set(x, y, new Rgba((byte)(x / 16 * 20 % 256), (byte)(y / 16 * 8), (byte)((x / 16 + y / 16) % 2 * 120)));
		return ImageCodec.EncodePng(picture);
	}

	private async Task OpenAsync(string name)
	{
		await _studio.Editor.OpenPathAsync("w/" + name);
		_studio.Draw();
	}

	/// <summary>The middle of a tile of the sheet on the screen.</summary>
	private Point At(int column, int row)
	{
		var (view, cell) = (_studio.Rects["sheet.view"], 16 * Tab.Zoom);
		return new Point(view.Min.X - Tab.ScrollX + (column + 0.5) * cell, view.Min.Y - Tab.ScrollY + (row + 0.5) * cell);
	}

	private static TilesetRules Read(string text) => AptFormat.Read(Encoding.UTF8.GetBytes(text));

	[AvaloniaFact]
	public void A_file_is_written_as_it_was_read()
	{
		var rules = Read(Valley);
		Assert.Equal(Valley.Replace(" size=2,2 left", " left", StringComparison.Ordinal).Replace(" glove=1 carry=261", "", StringComparison.Ordinal), Encoding.UTF8.GetString(AptFormat.Write(rules)));
		var again = AptFormat.Read(AptFormat.Write(rules));
		Assert.Equal(AptFormat.Write(rules), AptFormat.Write(again));
		Assert.Equal((6, 11, 22, 0), (rules.TypeAt(new PointI(5, 1)), rules.TypeAt(new PointI(6, 0)), rules.TypeAt(new PointI(3, 27)), rules.TypeAt(new PointI(50, 20))));
		Assert.Equal((0.5, 1.0), (rules.SpeedAt(new PointI(4, 0)), rules.SpeedAt(new PointI(6, 0))));
		Assert.Throws<LevelFormatException>(() => Read("APXTILES 1\ntiles water 6,0\n"));
		Assert.Throws<LevelFormatException>(() => Read("APXTILES 2\nimage a.png\n"));
		Assert.Throws<LevelFormatException>(() => Read("APXTILES 1\nimage a.png\ntype water like=lava\n"));
		Assert.Throws<LevelFormatException>(() => Read("APXTILES 1\nimage a.png\ntiles 13 1,1\n"));
		var undefined = Read("APXTILES 1\nimage a.png\ntiles ice 1,1\n");
		Assert.Equal("ice 0", string.Join(' ', undefined.UndefinedTypes) + " " + undefined.TypeAt(new PointI(1, 1)).ToString(CultureInfo.InvariantCulture));
		Assert.Contains("tiles ice 1,1\n", Encoding.UTF8.GetString(AptFormat.Write(undefined)), StringComparison.Ordinal);
	}

	[AvaloniaFact]
	public void Types_are_found_in_any_case_and_the_last_line_of_a_name_counts()
	{
		var rules = Read("APXTILES 1\nimage a.png\ntype mud like=swamp speed=0.5\ntype Mud like=3\ntiles MUD 1,1\ntiles Blocking 2,1\nanimate at=0,4 steps=0\nanimate at=0,5 time=0\nanimate at=0,6 steps=2\n");
		Assert.Equal([new OwnTileType("Mud", 3)], rules.Types);
		Assert.Equal(("Mud", 3, "blocking", 6), (rules.TypeName(new PointI(1, 1)), rules.TypeAt(new PointI(1, 1)), rules.TypeName(new PointI(2, 1)), Assert.Single(rules.Animations).Area.Min.Y));
		Assert.Throws<LevelFormatException>(() => Read("APXTILES 1\nimage a.png\ntype Water like=lava\n"));
	}

	[AvaloniaFact]
	public async Task A_layer_whose_tileset_is_missing_uses_the_first_one()
	{
		Put("lost.apx", "APXLEVEL 2\ntileset valley.apt\ntileset gone.apt id=2 type=1\nlayer 0:\nend\nlayer 1 tileset=2:\nend\n");
		await OpenAsync("lost.apx");
		Assert.Equal(2, Level.Level.Layers[1].Look.Tileset);
		Assert.Same(Level.RulesAt(0, 1, 1), Level.RulesAt(1, 1, 1));
		Assert.NotNull(Level.RulesAt(1, 1, 1));
		Assert.Same(Level.PictureAt(0, 1, 1), Level.PictureAt(1, 1, 1));
		Assert.Contains("tileset gone.apt id=2 type=1", Encoding.UTF8.GetString(LevelFormat.Encode(Level.Level)), StringComparison.Ordinal);
	}

	[AvaloniaTheory]
	[InlineData(null)]
	[InlineData(0)]
	[InlineData(1)]
	public void Any_painting_reads_back_as_it_was(int? like)
	{
		var random = new Random(7);
		var rules = new TilesetRules { Image = "a.png", Like = like };
		rules.Types.Add(new OwnTileType("mud", 6, 0.5));
		foreach (var type in Enumerable.Range(0, 400).Select(turn => new[] { "mud", "blocking", "walkable", "water", null }[turn % 5]))
		{
			var (x, y) = (random.Next(128), random.Next(32));
			rules.Paint(RectI.From(x, y, x + random.Next(1, 14), y + random.Next(1, 9)), type);
		}
		var read = AptFormat.Read(AptFormat.Write(rules));
		for (var cell = 0; cell < 128 * 32; cell++)
		{
			var tile = new PointI(cell % 128, cell / 128);
			Assert.Equal((rules.TypeName(tile), rules.TypeAt(tile), rules.SpeedAt(tile)), (read.TypeName(tile), read.TypeAt(tile), read.SpeedAt(tile)));
		}
		Assert.Equal(AptFormat.Write(rules), AptFormat.Write(read));
	}

	[AvaloniaTheory]
	[InlineData(0)]
	[InlineData(1)]
	public async Task A_file_with_only_a_built_in_type_works_as_that_type(int type)
	{
		_studio.Assets.SetCustomImage("bare.apt", Encoding.UTF8.GetBytes($"APXTILES 1\nimage valley.png\nlike type={type}\n"));
		Put("own.apx", "APXLEVEL 2\ntileset bare.apt\n");
		Put("plain.apx", $"APXLEVEL 1\ntileset valley.png type={type}\n");
		int[] Types()
		{
			for (var tile = 0; tile < 4096; tile++)
				Level.Level.SetTile(0, tile % 64, tile / 64, tile);
			return [.. Enumerable.Range(0, 4096).Select(tile => Level.TileTypeAt(tile % 64 * 16 + 8, tile / 64 * 16 + 8))];
		}
		await OpenAsync("own.apx");
		Assert.NotNull(Level.RulesAt(0, 1, 1));
		var own = Types();
		await OpenAsync("plain.apx");
		Assert.Null(Level.RulesAt(0, 1, 1));
		Assert.Equal(Types(), own);
	}

	[AvaloniaFact]
	public async Task Things_are_found_turned_and_not_on_roofs()
	{
		_studio.Assets.SetCustomImage("bare.apt", Encoding.UTF8.GetBytes("APXTILES 1\nimage valley.png\ntype fast speed=50\ntiles fast 1,1\nbreak log at=20,10 size=3,2 left=30,12 by=bomb\nbreak log at=20,10 size=3,2 left=40,12 by=sword\n"));
		Put("own.apx", "APXLEVEL 2\ntileset bare.apt\nlayer 1:\nend\nlayer 2 above=yes:\nend\n");
		await OpenAsync("own.apx");
		static int[] Block(int column, int row) => [.. Enumerable.Range(0, 6).Select(cell => (row + cell / 3) * 128 + column + cell % 3)];
		for (var turn = 0; turn < 8; turn++)
		{
			var (tiles, columns) = TileTurn.Whole(Block(20, 10), 3, turn);
			for (var layer = 0; layer < 3; layer++)
			{
				for (var cell = 0; cell < 6; cell++)
					Level.Level.SetTile(layer, 10 + cell % columns, 20 + cell / columns, tiles[cell]);
				for (var cell = 0; cell < 6; cell++)
				{
					var found = Level.ThingAt(layer, 10 + cell % columns, 20 + cell / columns);
					Assert.Equal(layer == 2, found is null);
					if (found is null)
						continue;
					Assert.Equal((BreakBy.Sword, RectI.From(10, 20, 10 + columns, 20 + 6 / columns)), (found.Thing.By, found.Area));
					Assert.Equal(tiles, found.Tiles);
					Assert.Equal(TileTurn.Whole(Block(40, 12), 3, turn).Tiles, found.Remains);
				}
				Level.Level.SetTile(layer, 10, 20, TileTurn.With(tiles[0], turn ^ 1));
				Assert.Null(Level.ThingAt(layer, 11, 20));
				for (var cell = 0; cell < 6; cell++)
					Level.Level.SetTile(layer, 10 + cell % columns, 20 + cell / columns, -1);
			}
		}
		Assert.Equal(10, Level.RulesAt(0, 1, 1)!.SpeedAt(new PointI(1, 1)));
	}

	[AvaloniaFact]
	public async Task A_bomb_breaks_the_things_of_every_layer()
	{
		_studio.Assets.SetCustomImage("bare.apt", Encoding.UTF8.GetBytes("APXTILES 1\nimage valley.png\nlike type=0\nbreak log at=20,10 size=1,1 left=30,12 by=bomb\nbreak post at=21,10 size=1,1 left=31,12 by=sword\n"));
		Put("own.apx", "APXLEVEL 2\ntileset bare.apt\nlayer 1:\nend\nlayer 2:\nend\nlayer 3 above=yes:\nend\n");
		await OpenAsync("own.apx");
		foreach (var (cell, tile) in new[] { (0, 2), (1, 3), (2, 130), (3, 131) })
			Level.Level.SetTile(0, 40 + cell % 2, 40 + cell / 2, tile);
		foreach (var (cell, tile) in new[] { (0, 258), (1, 259), (2, 386), (3, 387) })
			Level.Level.SetTile(0, 50 + cell % 2, 40 + cell / 2, tile);
		foreach (var x in new[] { 40, 50 })
			foreach (var (layer, tile) in new[] { (1, (10 * 128) + 21), (2, (10 * 128) + 20), (3, (10 * 128) + 20) })
				Level.Level.SetTile(layer, x, 40, tile);
		_studio.Click("mainToolbar:play");
		await _studio.WaitAsync(() => _studio.Editor.PlayMode, "play mode");
		int[] Tiles(int x) => [.. Enumerable.Range(0, 4).Select(layer => Level.Level.GetTile(layer, x, 40))];
		Assert.True(_studio.Editor.BreakPlayLift((40 * 16) + 8, (40 * 16) + 8));
		Assert.Equal([1301, (10 * 128) + 21, (12 * 128) + 30, (10 * 128) + 20], Tiles(40));
		Assert.True(_studio.Editor.BreakPlayLift((50 * 16) + 8, (40 * 16) + 8));
		Assert.Equal([258, (10 * 128) + 21, (12 * 128) + 30, (10 * 128) + 20], Tiles(50));
		_studio.Press(PhysicalKey.Escape);
		await _studio.WaitAsync(() => !_studio.Editor.PlayMode, "the end of play mode");
		Assert.Equal((2, 258, (10 * 128) + 20), (Tiles(40)[0], Tiles(50)[0], Tiles(40)[2]));
		Put("mixed.apx", "APXLEVEL 2\ntileset bare.apt id=2\nlayer 1 tileset=2:\nend\n");
		await OpenAsync("mixed.apx");
		foreach (var (cell, tile) in new[] { (0, 2), (1, 3), (2, 130), (3, 131) })
			Level.Level.SetTile(0, 40 + cell % 2, 40 + cell / 2, tile);
		foreach (var (cell, tile) in new[] { (0, 258), (1, 259), (2, 386), (3, 387) })
			Level.Level.SetTile(0, 50 + cell % 2, 40 + cell / 2, tile);
		Level.Level.SetTile(1, 40, 40, (10 * 128) + 20);
		Level.Level.SetTile(1, 50, 40, (10 * 128) + 20);
		_studio.Click("mainToolbar:play");
		await _studio.WaitAsync(() => _studio.Editor.PlayMode, "play mode");
		Assert.True(_studio.Editor.BreakPlayLift((40 * 16) + 8, (40 * 16) + 8));
		Assert.True(_studio.Editor.BreakPlayLift((50 * 16) + 8, (40 * 16) + 8));
		Assert.Equal((1301, (12 * 128) + 30, 258, (12 * 128) + 30), (Level.Level.GetTile(0, 40, 40), Level.Level.GetTile(1, 40, 40), Level.Level.GetTile(0, 50, 40), Level.Level.GetTile(1, 50, 40)));
		_studio.Press(PhysicalKey.Escape);
		await _studio.WaitAsync(() => !_studio.Editor.PlayMode, "the end of play mode");
	}

	[AvaloniaFact]
	public async Task Each_type_is_shown_in_the_color_it_has_in_set_shape()
	{
		await OpenAsync("valley.apt");
		var types = TilesetRules.BuiltIn.Values.Skip(1).ToList();
		for (var index = 0; index < types.Count; index++)
			Tab.Rules.Paint(RectI.From(index % 5 * 8, index / 5 * 8, index % 5 * 8 + 6, index / 5 * 8 + 6), types[index]);
		(Tab.Rules.Image, Tab.Strength) = ("sprites.png", 0.51);
		_studio.Picture("221-type-colors");
		_studio.Click("sheet.larger");
		_studio.Click("sheet.larger");
		_studio.Picture("221-type-numbers");
		_studio.Editor.OpenUtility(DocKind.Setshape, "Set Shape");
		_studio.Picture("221-set-shape");
	}

	[AvaloniaFact]
	public async Task Tiles_that_lie_together_share_a_number_at_every_size()
	{
		await OpenAsync("valley.apt");
		Tab.Change(rules => rules.Paint(RectI.From(0, 0, TilesetRules.Columns, TilesetRules.Rows), "blocking"));
		Tab.Change(rules => rules.Paint(RectI.From(10, 10, 12, 12), "chair"));
		Tab.Change(rules => rules.Paint(RectI.From(20, 10, 21, 11), "bed"));
		foreach (var zoom in new[] { 0.5, 1, 2, 4 })
		{
			Tab.Zoom = zoom;
			_studio.Picture("223-numbers-" + (int)(zoom * 16));
			var numbers = Tab.Marks!.Value.Numbers;
			Assert.Single(numbers, entry => entry.Number == "3" && entry.Tiles == RectI.From(10, 10, 12, 12) || zoom == 4 && entry == (RectI.From(10, 10, 11, 11), "3"));
			Assert.Single(numbers, entry => entry.Number == "5");
			Assert.InRange(numbers.Count(entry => entry.Number == "22"), 20, zoom == 4 ? 5000 : 1100);
		}
		Tab.Zoom = 1;
		_studio.Click("sheet.numbers");
		Assert.False(_studio.Editor.ShowTypeNumbers);
		_studio.Picture("223-numbers-off");
		_studio.Click("sheet.numbers");
		Assert.True(_studio.Editor.ShowTypeNumbers);
		Tab.Strength = 0;
		_studio.Picture("223-numbers-no-color");
	}

	[AvaloniaTheory]
	[InlineData(MouseButton.Right)]
	[InlineData(MouseButton.Middle)]
	public async Task The_sheet_is_dragged_without_changing_the_type(MouseButton button)
	{
		await OpenAsync("valley.apt");
		Tab.Type = "water";
		_studio.Drag(At(20, 10), At(12, 10), button);
		Assert.Equal((128, "water"), (Tab.ScrollX, Tab.Type));
		_studio.Drag(At(12, 10), At(20, 10), button);
		Assert.Equal((0, "water"), (Tab.ScrollX, Tab.Type));
		_studio.Drag(At(3, 27), At(3, 27), button);
		Assert.Equal(button == MouseButton.Right ? "blocking" : "water", Tab.Type);
	}

	[AvaloniaFact]
	public async Task Types_are_painted_and_undone_and_saved()
	{
		await OpenAsync("valley.apt");
		Assert.Equal("valley.apt", _studio.Editor.Docs[_studio.Editor.Active].Title);
		_studio.Picture("220-tileset");
		_studio.MoveTo("tiles.row:14");
		Assert.Equal("", Tab.Shown);
		_studio.Click("sheet.only");
		_studio.MoveTo("tiles.row:14");
		Assert.Equal("blocking", Tab.Shown);
		_studio.Picture("220-one-type");
		_studio.Click("sheet.only");
		Tab.Type = "water";
		_studio.Click("sheet.Rectangle");
		_studio.Drag(At(10, 4), At(13, 6));
		Assert.Equal((11, 11, 0), (Tab.Rules.TypeAt(new PointI(10, 4)), Tab.Rules.TypeAt(new PointI(13, 6)), Tab.Rules.TypeAt(new PointI(14, 6))));
		_studio.Click("sheet.Brush");
		_studio.Drag(At(20, 10), At(24, 10));
		Assert.All(Enumerable.Range(20, 5), column => Assert.Equal(11, Tab.Rules.TypeAt(new PointI(column, 10))));
		_studio.Press(PhysicalKey.Z, RawInputModifiers.Control);
		Assert.Equal((0, 11), (Tab.Rules.TypeAt(new PointI(22, 10)), Tab.Rules.TypeAt(new PointI(10, 4))));
		_studio.Press(PhysicalKey.Y, RawInputModifiers.Control);
		Assert.Equal(11, Tab.Rules.TypeAt(new PointI(22, 10)));
		_studio.Press(PhysicalKey.Z, RawInputModifiers.Control);
		Tab.Type = "chair";
		_studio.Click("sheet.Fill");
		_studio.Drag(At(11, 5), At(11, 5));
		Assert.Equal((3, 0), (Tab.Rules.TypeAt(new PointI(13, 6)), Tab.Rules.TypeAt(new PointI(9, 4))));
		_studio.Click("sheet.Outside");
		_studio.Drag(At(7, 7), At(7, 7));
		_studio.Click("sheet.Pipette");
		_studio.Drag(At(4, 1), At(4, 1));
		Assert.Equal(("mud", TilesetTool.Brush, new PointI(7, 7)), (Tab.Type, Tab.Tool, Tab.Rules.Outside));
		_studio.Picture("221-painted-tileset");
		Assert.Equal("*valley.apt", _studio.Editor.Docs[_studio.Editor.Active].Title);
		_studio.Click("mainToolbar:save");
		await _studio.WaitAsync(() => !Tab.Dirty, "saving");
		Assert.Contains("tiles chair at=10,4 size=4,3\n", Saved("valley.apt"), StringComparison.Ordinal);
		Assert.Contains("outside at=7,7\n", Saved("valley.apt"), StringComparison.Ordinal);
	}

	[AvaloniaFact]
	public async Task A_new_type_gets_its_own_speed()
	{
		await OpenAsync("valley.apt");
		Tab.Type = "blocking";
		_studio.Click("type.new");
		_studio.Click("prompt.field:Name");
		_studio.Type("water");
		_studio.Click("prompt.ok");
		Assert.True(_studio.Editor.ShowPrompt);
		_studio.Press(PhysicalKey.A, RawInputModifiers.Control);
		_studio.Type("hedge");
		_studio.Click("prompt.ok");
		Assert.Equal(("hedge", 22), (Tab.Type, Tab.Rules.OwnType("hedge")!.Like));
		_studio.Click("settings.type.speed");
		_studio.Press(PhysicalKey.A, RawInputModifiers.Control);
		_studio.Type("0.25");
		Assert.Equal(0.25, Tab.Rules.OwnType("hedge")!.Speed);
		_studio.Click("settings.type.name");
		_studio.Press(PhysicalKey.A, RawInputModifiers.Control);
		_studio.Type("bramble");
		Assert.Equal(("bramble", 0.25), (Tab.Type, Tab.Rules.OwnType("bramble")!.Speed));
		_studio.Picture("222-own-type");
		_studio.Click("type.delete");
		Assert.Null(Tab.Rules.OwnType("bramble"));
	}

	[AvaloniaFact]
	public async Task Moving_tiles_and_things_that_break_are_drawn_on_the_sheet()
	{
		await OpenAsync("valley.apt");
		_studio.Click("tiles.part:Moving Tiles");
		_studio.Drag(At(0, 8), At(1, 8));
		Assert.Equal(new TileAnimation(RectI.From(0, 8, 2, 9), 4, new PointI(0, 1), 150), Tab.Rules.Animations[1]);
		_studio.Drag(At(0, 9), At(2, 8));
		Assert.Equal(new PointI(2, 0), Tab.Rules.Animations[1].Step);
		_studio.Picture("223-moving-tiles");
		_studio.Press(PhysicalKey.Z, RawInputModifiers.Control);
		Assert.Equal(new PointI(0, 1), Tab.Rules.Animations[1].Step);
		_studio.Click("tiles.part:Breakable");
		_studio.Drag(At(20, 10), At(21, 12));
		_studio.Drag(At(24, 10), At(24, 10));
		var thing = Tab.Rules.Things[1];
		Assert.Equal((RectI.From(20, 10, 22, 13), new PointI(24, 10), BreakBy.Sword | BreakBy.Bomb | BreakBy.Lift), (thing.Area, thing.Left, thing.By));
		_studio.Click("thing.Horse");
		Assert.True(Tab.Rules.Things[1].By.HasFlag(BreakBy.Horse));
		_studio.Picture("224-things");
	}

	[AvaloniaFact]
	public async Task A_level_plays_with_the_open_tileset()
	{
		await OpenAsync("field.apx");
		var level = Level;
		Assert.Equal("valley.apt", level.RulesFile);
		foreach (var (x, y, tile) in new[] { (30, 30, 26 * 128 + 2), (31, 30, 26 * 128 + 3), (30, 31, 27 * 128 + 2), (31, 31, 27 * 128 + 3), (10, 10, 6), (11, 10, 8), (12, 10, 40) })
			level.Level.SetTile(0, x, y, tile);
		level.Touch();
		Assert.Equal((22, 11, 0), (level.TileTypeAt(30 * 16, 31 * 16), level.TileTypeAt(10 * 16, 10 * 16), level.TileTypeAt(12 * 16, 10 * 16)));
		await OpenAsync("valley.apt");
		Tab.Type = "mud";
		_studio.Editor.Active = _studio.Editor.Docs.FindIndex(doc => doc.Tileset is not null);
		_studio.Click("sheet.Brush");
		_studio.Drag(At(40, 0), At(40, 0));
		Assert.Equal((6, 0.5), (level.TileTypeAt(12 * 16, 10 * 16), level.SpeedAt(12 * 16, 10 * 16)));
		_studio.Editor.Active = _studio.Editor.Docs.FindIndex(doc => doc.Level == level);
		_studio.Draw();
		_studio.Click("mainToolbar:play");
		await _studio.WaitAsync(() => _studio.Editor.PlayMode, "play mode");
		(_studio.Editor.PlayX, _studio.Editor.PlayY) = (31 * 16, 29 * 16);
		_studio.Draw();
		_studio.Picture("225-play-tileset");
		_studio.Press(PhysicalKey.Space);
		await _studio.WaitAsync(() => level.Level.GetTile(0, 30, 30) == 28 * 128 + 2, "the thing to break");
		Assert.Equal(29 * 128 + 3, level.Level.GetTile(0, 31, 31));
		Assert.Equal([new PointI(11, 10)], level.MovingPlaces(RectI.From(0, 0, 64, 64), LevelDocument.EveryLayer));
		Assert.Equal((8, 9, 10, 8), (LevelDocument.Moved(8, level.AnimationAt(0, 11, 10), 0), LevelDocument.Moved(8, level.AnimationAt(0, 11, 10), 100), LevelDocument.Moved(8, level.AnimationAt(0, 11, 10), 250), LevelDocument.Moved(8, level.AnimationAt(0, 11, 10), 300)));
		_studio.Press(PhysicalKey.Escape);
	}

	[AvaloniaFact]
	public async Task A_picture_becomes_a_tileset_that_the_level_uses()
	{
		await OpenAsync("plain.apx");
		var level = Level;
		_files.Files.Remove("w/valley.apt");
		_studio.Assets.SetCustomImage("valley.apt", null);
		_studio.Click("rtab.Tileset");
		Assert.True(_studio.Rects["editTileset"].Max.X <= _studio.Rects["tileset.row2"].Max.X);
		_studio.Picture("229-edit-tileset");
		_studio.Click("editTileset");
		await _studio.WaitAsync(() => _studio.Editor.ActiveTileset() is not null, "the tileset");
		Assert.Equal(("valley.png", 0, true), (Tab.Rules.Image, Tab.Rules.Like, Tab.Dirty));
		await _studio.WaitAsync(() => level.RulesFile == "valley.apt", "the level to use it");
		Assert.StartsWith("APXLEVEL 2\n", Encoding.UTF8.GetString(LevelFormat.Encode(level.Level)), StringComparison.Ordinal);
		await OpenAsync("old.nw");
		_studio.Click("rtab.Tileset");
		Assert.DoesNotContain("editTileset", _studio.Rects.Keys);
	}

	[AvaloniaFact]
	public async Task New_file_makes_a_tileset_of_a_picked_picture()
	{
		_studio.Host.PickedOne = new PickedFile("own.png", "w/own.png", Sheet());
		_studio.Editor.ShowNewFile = true;
		_studio.Picture("428-new-file");
		_studio.Click("newTileset");
		await _studio.WaitAsync(() => _studio.Editor.Menu != "", "the question");
		_studio.Picture("227-new-tileset");
		_studio.ClickMenu(1, 3);
		await _studio.WaitAsync(() => _studio.Editor.ActiveTileset() is not null, "the tileset");
		Assert.Equal(("own.png", 0, "w/own.apt", true), (Tab.Rules.Image, Tab.Rules.Like, Tab.Path, Tab.Dirty));
		Assert.NotNull(_studio.Assets.TilesetPicture("own.png"));
		_studio.Picture("228-new-tileset");
	}

	[AvaloniaFact]
	public async Task Checks_name_what_does_not_work()
	{
		Put("broken.apt", "APXTILES 1\nimage gone.png\ntiles ice 1,1\nbreak pot at=4,4 left=4,4 by=sword\n");
		await OpenAsync("broken.apt");
		_studio.Click("tiles.check");
		await _studio.ShownAsync("float:tilesetChecks");
		_studio.Picture("226-tileset-checks");
	}
}
