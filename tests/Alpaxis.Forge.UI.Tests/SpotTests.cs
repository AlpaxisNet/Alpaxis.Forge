using System.Text;
using System.Text.Json.Nodes;
using Alpaxis.Forge.Levels;
using Alpaxis.Forge.Mcp;
using Avalonia.Headless.XUnit;
using Avalonia.Input;

namespace Alpaxis.Forge.UI.Tests;

public sealed class SpotTests : IDisposable
{
	private const int Grass = 4031;
	private const string Town = "APXLEVEL 1\nlink x=10 y=30 width=2 height=1 to=house.apx at=door newx=5 newy=6\n";
	private const string House = "APXLEVEL 1\nspot door x=20 y=21.5 dir=left\nspot back x=40 y=40\nnote \"Mara: the stairs are not finished, and the door on the left still needs its key\" x=8 y=8\n";
	private const string Old = "GLEVNW01\nLINK house.apx 10 10 2 1 5 6\n";
	private const string World = "APXMAP 1\nsize 2 1\nlevels:\n\thouse.apx old.nw\nend\n";
	private readonly MemoryStorage _files = new();
	private readonly Studio _studio;

	public SpotTests()
	{
		foreach (var (name, text) in new[] { ("town.apx", Town), ("house.apx", House), ("old.nw", Old), ("world.apm", World) })
			_files.Files["w/" + name] = Encoding.UTF8.GetBytes(text);
		_studio = new Studio(_files, "{\"tutorials\":[\"forge\",\"explorer\",\"server\",\"sync\",\"players\",\"tileset\",\"apx\",\"apm\",\"apa\",\"editor\",\"level\",\"play\"]}");
		if (_studio.Editor.ShowConfirm)
			_studio.Click("confirm.no");
	}

	public void Dispose() => _studio.Dispose();

	private string Text(string name) => Encoding.UTF8.GetString(_files.Files["w/" + name]);

	private Editing.LevelDocument Level => _studio.Editor.Docs[_studio.Editor.Active].Level!;

	private async Task OpenAsync(string name)
	{
		await _studio.Editor.OpenPathAsync("w/" + name);
		_studio.Draw();
	}

	private void Clear(string field, string text)
	{
		_studio.Click("object.field." + field);
		_studio.Press(PhysicalKey.A, RawInputModifiers.Control);
		_studio.Type(text);
	}

	private void OpenObject(int index, string kind)
	{
		_studio.Editor.SelectedObject = index;
		_studio.Click("levelToolbar:" + kind);
		Assert.True(_studio.Editor.ShowObject, _studio.Editor.Status);
	}

	[AvaloniaFact]
	public async Task A_spot_is_placed_named_and_saved()
	{
		await OpenAsync("town.apx");
		_studio.Click("rtab.Built-In Objects");
		Assert.False(_studio.Rects.ContainsKey("builtin.needsOwn"));
		_studio.Click("placeSpot.icon");
		_studio.Click("canvas");
		Assert.True(_studio.Editor.ShowObject);
		var spot = Level.Level.Objects[^1];
		Assert.Equal((LevelObjectKind.Spot, "spot1"), (spot.Type, spot.Spot));
		Clear("spot", "front door");
		Assert.True(_studio.Rects.ContainsKey("object.wrong"));
		_studio.Picture("70-spot-wrong");
		_studio.Click("object.objSave");
		Assert.True(_studio.Editor.ShowObject);
		Clear("spot", "front_door");
		Clear("spotX", "12.5");
		_studio.Click("dd:objSpotLooks");
		_studio.Click("dropdown:down");
		_studio.Picture("71-spot");
		_studio.Click("object.objSave");
		Assert.False(_studio.Editor.ShowObject);
		_studio.Click("placeNote.icon");
		_studio.Click("canvas");
		_studio.Click("objectText");
		_studio.Type("the bridge is not finished");
		_studio.Click("object.objSave");
		_studio.Picture("72-spot-and-note");
		_studio.Click("mainToolbar:save");
		await _studio.WaitAsync(() => Text("town.apx").Contains("spot front_door x=12.5 y=", StringComparison.Ordinal), "the saved spot");
		Assert.Contains(" dir=down\n", Text("town.apx"), StringComparison.Ordinal);
		Assert.Contains("note \"the bridge is not finished\" x=", Text("town.apx"), StringComparison.Ordinal);
	}

	[AvaloniaFact]
	public async Task An_older_level_offers_the_conversion_instead()
	{
		await OpenAsync("old.nw");
		Assert.Equal("old.nw (local)", _studio.Host.Title);
		_studio.Click("rtab.Built-In Objects");
		_studio.Click("placeSpot.icon");
		Assert.Equal("", _studio.Editor.PendingBuiltin);
		_studio.Picture("73-needs-apx");
		OpenObject(0, "editLinks");
		Assert.False(_studio.Rects.ContainsKey("object.field.at"));
		_studio.Picture("74-link-needs-apx");
		_studio.Click("object.needsOwn.convert");
		await _studio.WaitAsync(() => _files.Files.ContainsKey("w/old.apx"), "the converted level");
		Assert.False(_studio.Editor.ShowObject);
		Assert.True(Level.Level.Own);
		Assert.False(_studio.Rects.ContainsKey("builtin.needsOwn"));
		Assert.Equal(Old, Text("old.nw"));
	}

	[AvaloniaFact]
	public async Task A_link_takes_a_spot_of_its_level_from_the_list()
	{
		await OpenAsync("town.apx");
		OpenObject(0, "editLinks");
		await _studio.WaitAsync(() => { _studio.Click("dd:objSpot"); return _studio.Rects.ContainsKey("dropdown:back"); }, "the names of the spots");
		_studio.Picture("75-link-spots");
		_studio.Click("dropdown:back");
		Assert.False(_studio.Rects.ContainsKey("object.missingSpot"));
		Clear("at", "cellar");
		Assert.True(_studio.Rects.ContainsKey("object.missingSpot"));
		_studio.Picture("76-link-missing-spot");
		_studio.Click("object.objSave");
		Assert.Equal(("cellar", "40", "40"), (Level.Level.Objects[0].Spot, Level.Level.Objects[0].NextX, Level.Level.Objects[0].NextY));
		Assert.True(_studio.Rects.ContainsKey("spot.missing"));
		_studio.Picture("77-canvas-missing-spot");
		await OpenAsync("house.apx");
		Level.Level.Objects[1].Spot = "cellar";
		_studio.Editor.Active--;
		_studio.Draw();
		Assert.False(_studio.Rects.ContainsKey("spot.missing"));
	}

	[AvaloniaFact]
	public async Task Saving_to_an_older_format_asks_first()
	{
		await OpenAsync("house.apx");
		_studio.Host.SaveAs = "house.nw";
		_studio.Click("mainToolbar:saveAs");
		Assert.True(_studio.Editor.ShowConfirm);
		_studio.Picture("78-loss");
		_studio.Click("confirm.no");
		Assert.Equal((null, true, "house.apx"), (_studio.Host.Saved, Level.Level.Own, Level.Name));
		_studio.Click("mainToolbar:saveAs");
		_studio.Click("confirm.yes");
		await _studio.WaitAsync(() => _studio.Host.Saved is not null, "the saved file");
		Assert.StartsWith("GLEVNW01\n", Encoding.UTF8.GetString(_studio.Host.Saved!), StringComparison.Ordinal);
		Assert.False(Level.Level.Own);
	}

	[AvaloniaFact]
	public async Task Closing_the_question_keeps_the_file_as_it_was()
	{
		await OpenAsync("house.apx");
		Level.Level.SourceFormat = "nw";
		var tools = new McpRegistry();
		_studio.Editor.RegisterAppTools(tools);
		_studio.Click("mainToolbar:save");
		Assert.True(_studio.Editor.ShowConfirm);
		var call = tools.CallAsync("app_dialogs", new JsonObject { ["dismiss"] = true });
		await _studio.WaitAsync(() => call.IsCompleted && !_studio.Editor.ShowConfirm, "the closed question");
		Assert.Equal(House, Text("house.apx"));
		_studio.Click("mainToolbar:save");
		_studio.Click("confirm.yes");
		await _studio.WaitAsync(() => Text("house.apx").StartsWith("GLEVNW01", StringComparison.Ordinal), "the saved file");
	}

	[AvaloniaFact]
	public async Task Each_level_of_a_map_decides_for_itself()
	{
		await OpenAsync("world.apm");
		await _studio.WaitAsync(() => Level.Members.TrueForAll(member => member.Level is not null), "the levels of the map");
		Assert.Equal((true, false, true), (Level.OwnAt(63, 0), Level.OwnAt(64, 0), Level.AnyOwn));
		Assert.Empty(Level.Lost("w/world.apm"));
		var spot = Level.Level.Objects.First(item => item.Spot == "back");
		spot.X += 64;
		Assert.Equal(["1 spot (back)"], Level.Lost("w/world.apm"));
		_studio.Editor.PlaceBuiltin(Level, "placeSpot", 70, 5);
		Assert.Contains(".apx", _studio.Editor.Status, StringComparison.Ordinal);
		_studio.Editor.PlaceBuiltin(Level, "placeSpot", 5, 5);
		Assert.Equal("spot1", Level.Level.Objects[^1].Spot);
	}

	[AvaloniaFact]
	public async Task Fill_repeats_the_tiles_of_the_tileset_or_the_copied_ones()
	{
		await OpenAsync("house.apx");
		var level = Level;
		Array.Fill(level.Level.Layers[0].Tiles, 5);
		for (var row = 0; row < 64; row++)
			level.Level.SetTile(0, 20, row, 9);
		(level.Tool, level.Selected, level.BrushW, level.BrushH) = (Editing.EditTool.Fill, 5, 2, 2);
		var canvas = _studio.Rects["canvas"];
		void FillAt(int column, int row) => _studio.Click(new Avalonia.Point(canvas.Min.X + level.PanX + (column + 0.5) * 16 * level.Scale, canvas.Min.Y + level.PanY + (row + 0.5) * 16 * level.Scale));
		int Tile(int column, int row) => level.Level.GetTile(0, column, row);
		(level.PanX, level.PanY) = (0, 0);
		FillAt(4, 4);
		var under = 5 + level.TileColumns();
		Assert.Equal((5, 6, under, under + 1, 5, 6), (Tile(4, 4), Tile(5, 4), Tile(4, 5), Tile(5, 5), Tile(0, 0), Tile(3, 2)));
		Assert.Equal((9, 5), (Tile(20, 4), Tile(21, 4)));
		level.Level.SetTile(0, 30, 10, 40);
		level.Level.SetTile(0, 31, 10, 41);
		level.Level.SetTile(0, 32, 10, 42);
		_studio.Editor.Selection = new() { Active = true, X1 = 30, Y1 = 10, X2 = 32, Y2 = 10 };
		_studio.Editor.CopySelection(false);
		_studio.Editor.Selection = new();
		FillAt(24, 4);
		Assert.Equal((40, 41, 42, 40, 42, 5), (Tile(24, 4), Tile(25, 4), Tile(26, 9), Tile(27, 4), Tile(23, 4), Tile(4, 4)));
		_studio.Press(PhysicalKey.Z, RawInputModifiers.Control);
		Assert.Equal(5, Tile(24, 4));
	}

	[AvaloniaFact]
	public async Task A_player_arrives_at_the_spot()
	{
		await OpenAsync("house.apx");
		Array.Fill(Level.Level.Layers[0].Tiles, Grass);
		await OpenAsync("town.apx");
		Array.Fill(Level.Level.Layers[0].Tiles, Grass);
		_studio.Click("mainToolbar:play");
		await _studio.WaitAsync(() => _studio.Editor.PlayMode, "play mode");
		(_studio.Editor.PlayX, _studio.Editor.PlayY) = (9.5 * 16 + 24, 26 * 16 + 25);
		_studio.Hold(PhysicalKey.ArrowDown);
		var arrived = 0.0;
		await _studio.WaitAsync(() =>
		{
			if (Level.Name == "house.apx" && arrived == 0)
				arrived = _studio.Editor.PlayY;
			return arrived != 0;
		}, "the house");
		Assert.Equal(20, (_studio.Editor.PlayX - 24) / 16);
		Assert.InRange((arrived - 25) / 16, 21.5, 26);
	}

	[AvaloniaFact]
	public async Task Agents_add_spots_and_are_told_what_an_older_level_cannot_hold()
	{
		var tools = new McpRegistry();
		_studio.Editor.RegisterLevelTools(tools);
		async Task<(bool Failed, string Text)> CallAsync(string name, JsonObject arguments)
		{
			var call = tools.CallAsync(name, JsonNode.Parse(arguments.ToJsonString()));
			await _studio.WaitAsync(() => call.IsCompleted, name);
			var result = await call;
			return (result.IsError, string.Join("\n", result.Content.Select(part => part.Text)));
		}
		await OpenAsync("house.apx");
		await OpenAsync("town.apx");
		await OpenAsync("old.nw");
		Assert.Equal("", await CallAsync("level_add_spot", new JsonObject { ["level"] = "town.apx", ["x"] = 3.5, ["y"] = 4, ["name"] = "well", ["direction"] = "up" }) is { Failed: true } failed ? failed.Text : "");
		var well = _studio.Editor.Docs.First(doc => doc.Title.EndsWith("town.apx", StringComparison.Ordinal)).Level!.Level.Objects[^1];
		Assert.Equal(("well", 3.5, "up"), (well.Spot, well.X, well.Direction));
		var twice = await CallAsync("level_add_spot", new JsonObject { ["level"] = "town.apx", ["x"] = 9, ["y"] = 4, ["name"] = "well" });
		Assert.True(twice.Failed);
		Assert.Contains("already has another spot well", twice.Text, StringComparison.Ordinal);
		foreach (var (tool, extra) in new[] { ("level_add_spot", new JsonObject { ["name"] = "a" }), ("level_add_note", new JsonObject { ["text"] = "a" }), ("level_add_link", new JsonObject { ["target_level"] = "house.apx", ["target_spot"] = "door" }) })
		{
			(extra["level"], extra["x"], extra["y"]) = ("old.nw", 5, 5);
			var refused = await CallAsync(tool, extra);
			Assert.True(refused.Failed, tool);
			Assert.Contains("Only .apx levels", refused.Text, StringComparison.Ordinal);
		}
		Assert.False((await CallAsync("level_add_link", new JsonObject { ["level"] = "town.apx", ["x"] = 30, ["y"] = 30, ["target_level"] = "house.apx", ["target_spot"] = "cellar" })).Failed);
		Assert.Contains("has no spot cellar", (await CallAsync("level_check", new JsonObject { ["level"] = "town.apx" })).Text, StringComparison.Ordinal);
		var lossy = await CallAsync("level_save", new JsonObject { ["level"] = "town.apx", ["path"] = "C:/w/town.nw" });
		Assert.True(lossy.Failed);
		Assert.Contains("1 spot (well)", lossy.Text, StringComparison.Ordinal);
		Assert.DoesNotContain("C:/w/town.nw", _files.Files.Keys);
	}
}
