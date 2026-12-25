using System.Text;
using Alpaxis.Forge.Formats;
using Alpaxis.Forge.Gani;
using Alpaxis.Forge.Levels;

namespace Alpaxis.Forge.UI.Tests;

public sealed class FormatTests
{
	private const string Heights = "\t0 0 0 0 0 0 0 0 0\n";

	private const string LevelText = "APXLEVEL 1\ntileset \"my tiles.png\" type=2\nlayer 1:\n\t2 3 BA//BB\nend\n"
		+ "link x=30 y=20 width=2 height=1 to=\"old house.apx\" newx=30.5 newy=playery newlayer=1\n"
		+ "sign x=10 y=12:\n\tHello \"you\"\n\n\tend\nend\n"
		+ "chest x=5 y=6 item=greenrupee sign=2\nbaddy x=10 y=11.5 type=2 layer=1:\n\tHa!\n\n\tOuch\nend\n"
		+ "npc x=10.5 y=20 image=\"my npc.png\":\n\tfunction onCreated() {\n\t\tthis.x = 5;\n\n\t}\n\tNPCEND\nend\n";

	private const string AnimationText = "APXANI 1\nloop\ncontinuous\nantialias\nlayer 2\nnext idle\ndefault HEAD head19.png\ndefault PARAM1 light1.png\n"
		+ "sprite 0 SPRITES at=0,0 size=24,12 name=shadow\nsprite 5 \"my sword.png\" at=1,2 size=32,16 name=\"big one\" zoom=1.5 stretchx=2 rotate=1.5 color=1,0.5,0,0.8 mode=1\nsprite 6 HEAD at=0,64 size=32,32\n"
		+ "attach 5 6 at=3,-4 behind\nattach 5 0 at=1,1\n"
		+ "frame wait=3:\n\tup 0 12,36 5 8,-9\n\tleft PARAM1 1,2\n\tright 6 0,0\n\tsound step.wav at=1.5,2\n\tsound \"far away.wav\" at=0,0 after=2\nend\nframe:\n\tup 0 12,36\nend\n"
		+ "script:\n\tfunction onPlayerEnters() {\n\t\tSCRIPTEND\n\t}\nend\n";

	private const string MapText = "APXMAP 1\nsize 2 1\nimage \"my map.png\"\nminimap mini.png\ntileset tiles1.png\nloadall\nnoautomap\nterrain seed=7 base=1 evenborders=true height=5 chaos=0.6 levelheight=4 levelchaos=0.5\n"
		+ "levels:\n\ttown_a-1.apx \"town b-1.apx\"\nend\n";

	private static byte[] Bytes(string text) => Encoding.UTF8.GetBytes(text);

	private static string Text(byte[] data) => Encoding.UTF8.GetString(data);

	[Fact]
	public void A_level_is_written_as_it_was_read()
	{
		var level = LevelFormat.Decode(Bytes(LevelText), "a.apx");
		Assert.Equal(("my tiles.png", 2, "apx"), (level.TilesetName, level.TilesetType, level.SourceFormat));
		Assert.Equal((NwFormat.NwTile(64), -1, NwFormat.NwTile(65)), (level.Layers[1].Tiles[3 * 64 + 2], level.Layers[1].Tiles[3 * 64 + 3], level.Layers[1].Tiles[3 * 64 + 4]));
		Assert.Equal(["old house.apx", "", "", "", ""], level.Objects.Select(item => item.NextLevel));
		Assert.Equal("Hello \"you\"\n\nend\n", level.Objects[1].Text);
		Assert.Equal(["Ha!", "", "Ouch"], level.Objects[3].Verses);
		Assert.Equal("function onCreated() {\n\tthis.x = 5;\n\n}\nNPCEND", level.Objects[4].Code);
		var written = Text(LevelFormat.Encode(level));
		Assert.Equal(LevelText, System.Text.RegularExpressions.Regex.Replace(written, "layer 0:\n(\t0 \\d+ [A-Za-z0-9+/]{128}\n){64}end\n", ""));
		Assert.Equal(written, Text(LevelFormat.Encode(LevelFormat.Decode(Bytes(written.Replace("\n", "\r\n", StringComparison.Ordinal)), "a.apx"))));
	}

	[Fact]
	public void Spots_and_notes_are_written_as_they_were_read()
	{
		const string Written = "link x=10 y=0 width=2 height=1 to=town.apx at=front_door newx=30 newy=12\nspot front_door x=30 y=12 dir=down\nspot well x=4.5 y=8 layer=1\nnote \"Mara: the bridge\\nis \\\"not\\\" finished\" x=12 y=5\n";
		var level = LevelFormat.Decode(Bytes("APXLEVEL 1\n" + Written), "town.apx");
		Assert.Equal([LevelObjectKind.Link, LevelObjectKind.Spot, LevelObjectKind.Spot, LevelObjectKind.Note], level.Objects.Select(item => item.Type));
		Assert.Equal(("front_door", 30.0, 12.0, "down"), (level.Objects[1].Spot, level.Objects[1].X, level.Objects[1].Y, level.Objects[1].Direction));
		Assert.Equal("Mara: the bridge\nis \"not\" finished", level.Objects[3].Text);
		Assert.EndsWith(Written, Text(LevelFormat.Encode(level)), StringComparison.Ordinal);
		Assert.Equal(["2 spots (front_door, well)", "1 link to a spot (town.apx#front_door)", "1 note"], LevelSpots.Lost(level.Objects));
		var old = LevelFormat.Decode(NwFormat.Encode(level), "town.nw");
		Assert.Equal((LevelObjectKind.Link, "", "30"), (Assert.Single(old.Objects).Type, old.Objects[0].Spot, old.Objects[0].NextX));
	}

	[Fact]
	public void An_older_level_takes_no_spots_even_when_they_are_written_into_it()
	{
		var level = LevelFormat.Decode(Bytes("GLEVNW01\nspot front_door x=1 y=2\nnote hello x=1 y=2\nLINK town.apx 1 2 1 1 3 4 at=front_door\n"), "a.apx");
		Assert.False(level.Own);
		Assert.Empty(LevelSpots.Lost(level.Objects));
	}

	[Theory]
	[InlineData("town.apx#front_door", "town.apx", "front_door")]
	[InlineData("old house.APX#a", "old house.APX", "a")]
	[InlineData("town.apx", "town.apx", "")]
	[InlineData("town.nw#front_door", "town.nw#front_door", "")]
	[InlineData("#1.apx", "#1.apx", "")]
	public void Only_the_name_of_an_own_level_has_a_spot(string name, string level, string spot) => Assert.Equal((level, spot), LevelSpots.Split(name));

	[Fact]
	public void A_taken_name_gets_the_next_number()
	{
		LevelObject[] spots = [new() { Type = LevelObjectKind.Spot, Spot = "door" }, new() { Type = LevelObjectKind.Spot, Spot = "door1" }, new() { Type = LevelObjectKind.Link, Spot = "door2" }];
		Assert.Equal(["door2", "well", "spot1"], new[] { "door", "well", "" }.Select(wish => LevelSpots.FreeName(spots, wish)));
	}

	[Fact]
	public void An_older_level_keeps_everything_in_the_new_format()
	{
		var old = "GLEVNW01\n" + string.Concat(Enumerable.Range(0, 64).Select(row => $"BOARD 0 {row} 64 0 {string.Concat(Enumerable.Repeat(row % 2 == 0 ? "AB" : "//", 64))}\n"))
			+ "\nBOARD 4 5 2 2 CACB\nLINK b.nw 0 0 1 64 61 playery\nSIGN 3 4\nfirst\nsecond\nSIGNEND\n\nCHEST 1 2 bow 3\nBADDY 4 5 1\none\n\nthree\nBADDYEND\n\nNPC - 7 8.5\nfunction a() {\n}\nNPCEND\n\nTILESET tiles1.png 1\nHEIGHTS\n"
			+ string.Concat(Enumerable.Range(0, 9).Select(row => string.Join(',', Enumerable.Range(0, 9).Select(column => (row * column / 2.0).ToString(System.Globalization.CultureInfo.InvariantCulture))) + "\n")) + "HEIGHTSEND\n";
		var level = LevelFormat.Decode(Bytes(old), "a.nw");
		var before = Text(NwFormat.Encode(level));
		var copy = LevelFormat.Decode(ApxFormat.Encode(level), "a.apx");
		Assert.Equal(before, Text(NwFormat.Encode(copy)));
	}

	[Fact]
	public void An_animation_is_written_as_it_was_read()
	{
		var animation = Animation.Parse(Bytes(AnimationText));
		Assert.True(animation is { Own: true, Loop: true, Continuous: true, Antialias: true, Movie: false, SingleDir: false, Layer: 2, NextAni: "idle" });
		Assert.Equal(("CUSTOM", "my sword.png", "big one", 1), (animation.Sprites[5].Type, animation.Sprites[5].CustomImage, animation.Sprites[5].Comment, animation.Sprites[5].AttachBehind));
		Assert.Equal((200, 50), (animation.Frames[0].Duration, animation.Frames[1].Duration));
		Assert.Equal([1, 3], animation.Frames[0].Sounds.Select(sound => sound.Tag));
		Assert.Equal([2, 1, 0, 1], animation.Frames[0].Dirs.Select(pieces => pieces.Count));
		Assert.Equal(("PARAM1", -1), (animation.Frames[0].Dirs[1][0].SpriteName, animation.Frames[0].Dirs[1][0].SpriteIndex));
		Assert.Equal(AnimationText, Text(animation.Encode()));
	}

	[Fact]
	public void An_older_animation_keeps_everything_in_the_new_format()
	{
		var old = "GANI0001\nSPRITE 0 SPRITES 0 0 24 12 shadow\nSPRITE 7 sword1.png 0 32 32 16 left sword\nSPRITE 8 ATTR1 0 0 32 32\nCOLOREFFECT 7 1 0.5 0 0.8\nZOOMEFFECT 7 1.5\nROTATEEFFECT 7 0.785398\nSTRETCHXEFFECT 7 2\nEFFECTMODE 7 1\nATTACHSPRITE 7 0 1 2\nATTACHSPRITE2 7 8 3 -4\nLOOP\nCONTINUOUS\nSETBACKTO idle\nLAYER 3\nDEFAULTHEAD head19.png\nDEFAULTPARAM1 light.png\nSCRIPT\nfunction onPlayerEnters() {\n  x = 1;\n\n}\nSCRIPTEND\n\nANI\n0 12 36, 7 8 -9\nPARAM1 1 2\n0 12 36\nATTR1 0 0\nWAIT 3\nPLAYSOUND step.wav 1 2.5\n\n0 1 1\n0 1 1\n0 1 1\n0 1 1\nPLAYSOUND early.wav 1.5 2\nWAIT 1\n\nANIEND\n";
		var animation = Animation.Parse(Bytes(old));
		var before = Text(animation.Encode());
		Assert.True(animation.FormatFor("a.apa"));
		var copy = Animation.Parse(animation.Encode());
		Assert.True(copy.Own);
		Assert.Equal((2, "sword1.png", "function onPlayerEnters() {\n  x = 1;\n\n}"), (copy.Frames.Count, copy.Sprites[7].CustomImage, copy.Script));
		copy.FormatFor("a.gani");
		Assert.Equal(before, Text(copy.Encode()));
	}

	[Fact]
	public void Turned_sprites_keep_their_exact_angle()
	{
		var angles = Enumerable.Range(1, 60).Select(step => (step / 10.0).ToString(System.Globalization.CultureInfo.InvariantCulture)).Append("0.7853981634").ToArray();
		var animation = Animation.Parse(Bytes("GANI0001\n" + string.Concat(angles.Select((angle, index) => $"SPRITE {index} BODY 0 0 32 32\nROTATEEFFECT {index} {angle}\n"))));
		var before = Text(animation.Encode());
		animation.Own = true;
		var written = Text(animation.Encode());
		Assert.All(angles, angle => Assert.Contains(" rotate=" + angle + "\n", written, StringComparison.Ordinal));
		var copy = Animation.Parse(Bytes(written));
		copy.Own = false;
		Assert.Equal(before, Text(copy.Encode()));
	}

	[Fact]
	public void A_movie_keeps_its_actors()
	{
		var text = "APXANI 1\nmovie length=60\nactor CHAR hero:\n\t0 dx=0,dy=1,ani=walk\n\t20 dx=5,chat=\"Hi, you\"\nend\nactor TEXT title:\n\t0 text=\"The end\"\nend\n";
		var movie = Animation.Parse(Bytes(text));
		Assert.Equal((true, 60, 2), (movie.Movie, movie.FrameCount, movie.MovieItems.Count));
		Assert.Equal("dx=5,chat=\"Hi, you\"", movie.MovieItems[0].Frames[20]);
		Assert.Equal(text, Text(movie.Encode()));
	}

	[Fact]
	public void A_map_is_written_as_it_was_read()
	{
		var plain = string.Join('\n', MapText.Split('\n').Where(line => !line.StartsWith("terrain", StringComparison.Ordinal)));
		var map = GMap.Parse(Bytes(plain));
		Assert.Equal((2, 1, "my map.png", "mini.png", "tiles1.png", true, true), (map.Width, map.Height, map.MapImage, map.MinimapImage, map.Tileset(), map.NoAutomapping, map.Own));
		Assert.Equal([["town_a-1.apx", "town b-1.apx"]], map.Grid());
		Assert.Equal(plain, Text(map.SaveText()));
		var hills = GMap.Parse(Bytes(MapText));
		Assert.True(hills is { HasTerrain: true, Ready: true, MapSeed: 7u, EvenBorders: true, LevelChaos: 0.5 });
		var again = GMap.Parse(hills.SaveText());
		Assert.Equal(hills.HeightMap, again.HeightMap);
		Assert.Equal(hills.RandomSeeds, again.RandomSeeds);
		Assert.Equal(Text(hills.SaveText()), Text(again.SaveText()));
	}

	[Fact]
	public void An_older_map_keeps_everything_in_the_new_format()
	{
		var map = GMap.Parse(Bytes("GRMAP001\r\nWIDTH 2\r\nHEIGHT 2\r\nMAPIMG m.png\r\nLOADFULLMAP\r\nLOADATSTART\r\n\"a.nw\",\"b.nw\"\r\nLOADATSTARTEND\r\nGENSEED 3\r\nGENHEIGHT 9\r\nLEVELNAMES\r\n\"a.nw\",\"\"\r\n\"\",\"b.nw\"\r\nLEVELNAMESEND\r\nHEIGHTS a.nw 8 8\r\n" + string.Concat(Enumerable.Repeat("1 2 3 4 5 6 7 8 9\r\n", 9)) + "HEIGHTSEND\r\n"));
		map.Own = true;
		var text = Text(map.SaveText());
		Assert.StartsWith("APXMAP 1\nsize 2 2\n", text, StringComparison.Ordinal);
		Assert.Contains("\nloadall\nloadfirst:\n\ta.nw b.nw\nend\n", text, StringComparison.Ordinal);
		Assert.Contains("\nlevels:\n\ta.nw -\n\t- b.nw\nend\n", text, StringComparison.Ordinal);
		var copy = GMap.Parse(Bytes(text));
		Assert.Equal([["a.nw", ""], ["", "b.nw"]], copy.Grid());
		Assert.Equal(map.HeightMap, copy.HeightMap);
		Assert.Equal((map.Overrides[0].Name, 9.0), (copy.Overrides[0].Name, copy.Overrides[0].Samples[80]));
	}

	[Theory]
	[InlineData("\ta.apx - c.apx\n\t- - f.apx\n")]
	[InlineData("a.apx - c.apx\n - - f.apx  \n")]
	public void A_hyphen_is_a_place_without_a_level(string rows)
	{
		var map = GMap.Parse(Bytes("APXMAP 1\nsize 3 2\nlevels:\n" + rows + "end\n"));
		Assert.Equal([["a.apx", "", "c.apx"], ["", "", "f.apx"]], map.Grid());
		Assert.Contains("levels:\n\ta.apx - c.apx\n\t- - f.apx\nend\n", Text(map.SaveText()), StringComparison.Ordinal);
	}

	[Fact]
	public void Short_and_missing_rows_end_in_gaps()
	{
		var map = GMap.Parse(Bytes("APXMAP 1\nsize 3 4\nlevels:\n\ta.apx\n\n\t- b-1.apx - d.apx\nend\n"));
		Assert.Equal([["a.apx", "", ""], ["", "", ""], ["", "b-1.apx", ""], ["", "", ""]], map.Grid());
		Assert.Contains("levels:\n\ta.apx - -\n\t- - -\n\t- b-1.apx -\n\t- - -\nend\n", Text(map.SaveText()), StringComparison.Ordinal);
	}

	[Fact]
	public void The_size_of_a_map_may_stand_after_its_levels() => Assert.Equal([["a.apx", "b.apx"]], GMap.Parse(Bytes("APXMAP 1\nlevels:\n\ta.apx b.apx\nend\nsize 2 1\n")).Grid());

	[Theory]
	[InlineData("APXMAP 1\nlevels:\n\ta.apx\nend\n")]
	[InlineData("APXMAP 1\nsize 0 1\n")]
	[InlineData("APXMAP 1\nsize 2 -1\nlevels:\n\ta.apx\nend\n")]
	public void A_map_without_a_size_is_refused(string text) => Assert.Contains("no size", Assert.Throws<LevelFormatException>(() => GMap.Parse(Bytes(text))).Message, StringComparison.Ordinal);

	[Theory]
	[InlineData("APXLEVEL 2\n", "newer version")]
	[InlineData("APXLEVEL one\n", "no version")]
	[InlineData("APXLEVEL 1\nsign x=1 y=2:\n\thello\n", "has no end")]
	[InlineData("APXLEVEL 1\nnpc image=\"a.png\n", "closing quote")]
	[InlineData("APXLEVEL 1\n:\n", "has no word")]
	public void A_damaged_file_says_what_is_wrong(string text, string reason) => Assert.Contains(reason, Assert.Throws<LevelFormatException>(() => LevelFormat.Decode(Bytes(text), "a.apx")).Message, StringComparison.Ordinal);

	[Fact]
	public void Unknown_parts_are_left_out()
	{
		var level = LevelFormat.Decode(Bytes("APXLEVEL 1\nweather rain:\n\tnpc x=1 y=1\nend\nheights:\n" + string.Concat(Enumerable.Repeat(Heights, 9)) + "end\nnpc x=3 y=4 image=a.png shade=0.5\n"), "a.apx");
		Assert.Equal((1, 3.0, "a.png", ""), (level.Objects.Count, level.Objects[0].X, level.Objects[0].Image, level.Objects[0].Code));
		Assert.Equal(81, level.Heights!.Length);
	}

	[Fact]
	public void Saving_offers_the_format_of_the_file_first()
	{
		static string[] Offered(string name) => [.. FileTypes.SaveChoices(name).Select(choice => choice.Extension)];
		Assert.Equal([".apa", ".gani"], Offered("jump_motion.apa"));
		Assert.Equal([".gani", ".apa"], Offered("walk.gani"));
		Assert.Equal([".apx", ".nw"], Offered("town.apx"));
		Assert.Equal([".apm", ".gmap"], Offered("world.apm"));
		Assert.Empty(Offered("jump.motion"));
	}

	[Fact]
	public void Scripts_name_animations_without_their_extension()
	{
		Assert.Equal(["walk.apa", "walk.gani"], FileTypes.AnimationFiles("walk"));
		Assert.Equal(["walk.apa", "walk.gani"], FileTypes.AnimationFiles("walk.gani"));
		Assert.Equal("walk", FileTypes.AnimationName("walk.apa"));
	}
}
