using System.Text;
using System.Text.Json.Nodes;
using Alpaxis.Forge.Editing;
using Alpaxis.Forge.Levels;
using Alpaxis.Forge.Mcp;
using Alpaxis.Forge.Storage;
using Avalonia;
using Avalonia.Headless.XUnit;
using Avalonia.Input;

namespace Alpaxis.Forge.UI.Tests;

/// <summary>Named areas, and names and classes of NPCs.</summary>
public sealed class AreaTests : IDisposable
{
	private const string Yard = "APXLEVEL 1\narea shop x=20 y=10 width=12 height=8\nnpc door_guard x=10 y=20 image=guard.png class=npc_guard:\n\tthis.guardrange = 5;\nend\nnpc x=30 y=30:\n\tsetimg(\"a.png\");\nend\n";
	private const string Old = "GLEVNW01\nNPC - 10 10\nsetimg(\"a.png\");\nNPCEND\n";
	private const string World = "APXMAP 1\nsize 2 1\nlevels:\n\tyard.apx old.nw\nend\n";
	private const string Seen = "{\"tutorials\":[\"forge\",\"explorer\",\"server\",\"sync\",\"players\",\"tileset\",\"apx\",\"apm\",\"apa\",\"editor\",\"level\",\"play\",\"npc\"]";
	private readonly MemoryStorage _files = new();
	private readonly Studio _studio;

	public AreaTests()
	{
		foreach (var (name, text) in new[] { ("yard.apx", Yard), ("old.nw", Old), ("world.apm", World) })
			_files.Files["w/" + name] = Encoding.UTF8.GetBytes(text);
		_studio = new Studio(_files, Seen + "}");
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
	}

	private void OpenNpc(int index)
	{
		_studio.Click("rtab.Built-In Objects");
		_studio.Open("npcRow:" + index);
		Assert.True(_studio.Rects.ContainsKey("npcDialog"), _studio.Editor.Status);
	}

	private void Fill(string field, string text)
	{
		_studio.Click(field);
		_studio.Press(PhysicalKey.A, RawInputModifiers.Control);
		_studio.Type(text);
	}

	[AvaloniaFact]
	public void Areas_and_names_are_written_as_they_were_read()
	{
		var level = LevelFormat.Decode(Encoding.UTF8.GetBytes(Yard), "yard.apx");
		Assert.Equal((LevelObjectKind.Area, "shop", 20.0, 10.0, 12, 8), (level.Objects[0].Type, level.Objects[0].Name, level.Objects[0].X, level.Objects[0].Y, level.Objects[0].Width, level.Objects[0].Height));
		Assert.Equal(("door_guard", "npc_guard", "this.guardrange = 5;"), (level.Objects[1].Name, level.Objects[1].Class, level.Objects[1].Code));
		Assert.Equal(("", ""), (level.Objects[2].Name, level.Objects[2].Class));
		var text = Encoding.UTF8.GetString(ApxFormat.Encode(level));
		Assert.EndsWith(Yard["APXLEVEL 1\n".Length..], text, StringComparison.Ordinal);
		Assert.Equal(["1 area (shop)", "1 NPC name (door_guard)", "1 NPC class (npc_guard)"], LevelSpots.Lost(level.Objects));
	}

	[AvaloniaFact]
	public async Task An_area_is_made_out_of_the_selection_named_and_saved()
	{
		await OpenAsync("yard.apx");
		_studio.Click("rtab.Built-In Objects");
		_studio.Editor.Selection = new TileSelection { Active = true, X1 = 4, Y1 = 5, X2 = 9, Y2 = 7 };
		_studio.Click("placeArea.icon");
		Assert.True(_studio.Editor.ShowObject, _studio.Editor.Status);
		var area = Level.Level.Objects[^1];
		Assert.Equal((LevelObjectKind.Area, "area1", 4.0, 5.0, 6, 3), (area.Type, area.Name, area.X, area.Y, area.Width, area.Height));
		Fill("object.field.area0", "shop");
		Assert.True(_studio.Rects.ContainsKey("object.wrong"));
		Fill("object.field.area0", "well");
		Fill("object.field.area3", "70");
		Assert.True(_studio.Rects.ContainsKey("object.wrong"));
		_studio.Picture("140-area-wrong");
		Fill("object.field.area3", "8");
		Assert.False(_studio.Rects.ContainsKey("object.wrong"));
		_studio.Click("object.objSave");
		Assert.False(_studio.Editor.ShowObject);
		_studio.Picture("141-area");
		await Level.SaveAsync(_files);
		Assert.Contains("\narea well x=4 y=5 width=8 height=3\n", Saved("yard.apx"), StringComparison.Ordinal);
	}

	[AvaloniaFact]
	public async Task An_area_is_moved_from_anywhere_inside_it()
	{
		_files.Files["w/land.apx"] = "APXLEVEL 1\nsize 300 64\narea zone x=0 y=0 width=300 height=20\narea dot x=285 y=30 width=1 height=1\nsign x=280 y=10:\n\tHello\nend\n"u8.ToArray();
		await OpenAsync("land.apx");
		var level = Level;
		(level.Zoom, level.PanX, level.PanY) = (1, -270 * 16, 0);
		_studio.Draw();
		var (zone, dot, sign) = (level.Level.Objects[0], level.Level.Objects[1], level.Level.Objects[2]);
		Point At(double x, double y) => new(_studio.Rects["canvas"].Min.X + level.PanX + x * 16, _studio.Rects["canvas"].Min.Y + level.PanY + y * 16);
		_studio.Drag(At(290.5, 10.5), At(290.5, 15.5));
		Assert.Equal((0, 0.0, 5.0, 300, 20), (_studio.Editor.SelectedObject, zone.X, zone.Y, zone.Width, zone.Height));
		_studio.Drag(At(280.5, 10.5), At(280.5, 12.5));
		Assert.Equal((2, 12.0, 5.0), (_studio.Editor.SelectedObject, sign.Y, zone.Y));
		_studio.Drag(At(285.5, 30.5), At(287.5, 33.5));
		_studio.Drag(At(287.5, 33.5), At(288.5, 35.5));
		Assert.Equal((1, 288.0, 35.0, 1, 1), (_studio.Editor.SelectedObject, dot.X, dot.Y, dot.Width, dot.Height));
		_studio.Editor.Selection = new TileSelection { Active = true, X1 = 286, Y1 = 7, X2 = 296, Y2 = 13 };
		_studio.Drag(At(289.5, 9.5), At(289.5, 12.5));
		Assert.Equal((5.0, 10), (zone.Y, _studio.Editor.Selection.Y1));
	}

	[AvaloniaFact]
	public async Task An_npc_gets_a_name_and_a_class_in_its_window()
	{
		await OpenAsync("yard.apx");
		OpenNpc(2);
		Fill("npc.name", "door_guard");
		Assert.True(_studio.Rects.ContainsKey("npc.wrong"));
		_studio.Picture("142-npc-name-taken");
		_studio.Click("npc.npcSave");
		Assert.True(_studio.Rects.ContainsKey("npcDialog"));
		Fill("npc.name", "baker");
		Fill("npc.class", "npc_shop");
		_studio.Click("npc.npcSave");
		Assert.False(_studio.Rects.ContainsKey("npcDialog"));
		await Level.SaveAsync(_files);
		Assert.Contains("\nnpc baker x=30 y=30 class=npc_shop:\n\tsetimg(\"a.png\");\nend\n", Saved("yard.apx"), StringComparison.Ordinal);
		await OpenAsync("old.nw");
		OpenNpc(0);
		Assert.True(_studio.Rects.ContainsKey("npc.needsOwn"));
		Assert.False(_studio.Rects.ContainsKey("npc.name"));
		_studio.Picture("143-npc-needs-apx");
	}

	[AvaloniaFact]
	public async Task An_area_stays_in_its_level_and_older_levels_take_none()
	{
		await OpenAsync("world.apm");
		Level.AddObject(new LevelObject { Type = LevelObjectKind.Area, Name = "shop", X = 60, Y = 60, Width = 8, Height = 8 });
		var area = Level.Level.Objects[^1];
		Assert.Equal(("shop1", 56.0, 56.0), (area.Name, area.X, area.Y));
		_studio.Editor.PlaceBuiltin(Level, "placeArea", 70, 5);
		Assert.Same(area, Level.Level.Objects[^1]);
		Assert.Contains(".apx", _studio.Editor.Status, StringComparison.Ordinal);
		_studio.Editor.PlaceBuiltin(Level, "placeSign", 25, 12);
		Assert.Contains(Level.Level.Objects, item => item is { Type: LevelObjectKind.Area, Name: "shop" });
	}

	[AvaloniaFact]
	public async Task Agents_add_areas_and_named_npcs()
	{
		var tools = new McpRegistry();
		_studio.Editor.RegisterLevelTools(tools);
		async Task<(bool Failed, string Text)> CallAsync(string tool, JsonObject arguments)
		{
			var call = tools.CallAsync(tool, JsonNode.Parse(arguments.ToJsonString()));
			await _studio.WaitAsync(() => call.IsCompleted, "the tool");
			var result = await call;
			return (result.IsError, string.Join("\n", result.Content.Select(part => part.Text)));
		}
		await OpenAsync("old.nw");
		await OpenAsync("yard.apx");
		JsonObject Area(string name, int x, int width, string? level = null) => new() { ["name"] = name, ["x"] = x, ["y"] = 2, ["width"] = width, ["height"] = 4, ["level"] = level ?? "yard.apx" };
		var added = await CallAsync("level_add_area", Area("well", 2, 4));
		Assert.False(added.Failed, added.Text);
		foreach (var wrong in new[] { Area("shop", 2, 4), Area("a b", 2, 4), Area("late", 62, 4), Area("well", 2, 4, "old.nw") })
			Assert.True((await CallAsync("level_add_area", wrong)).Failed, wrong.ToJsonString());
		Assert.False((await CallAsync("level_add_npc", new JsonObject { ["x"] = 5, ["y"] = 40, ["name"] = "baker", ["class"] = "npc_shop", ["level"] = "yard.apx" })).Failed);
		Assert.True((await CallAsync("level_add_npc", new JsonObject { ["x"] = 5, ["y"] = 44, ["name"] = "baker", ["level"] = "yard.apx" })).Failed);
		var yard = _studio.Editor.Docs.First(doc => doc.Title.EndsWith("yard.apx", StringComparison.Ordinal)).Level!.Level;
		Assert.True((await CallAsync("level_add_npc", new JsonObject { ["x"] = 5, ["y"] = 44, ["class"] = "npc_shop", ["level"] = "old.nw" })).Failed);
		var baker = yard.Objects[^1];
		Assert.False((await CallAsync("level_update_object", new JsonObject { ["level"] = "yard.apx", ["id"] = baker.Id, ["name"] = "", ["class"] = "npc_baker" })).Failed);
		Assert.Equal(("", "npc_baker"), (yard.Objects[^1].Name, yard.Objects[^1].Class));
		var list = await CallAsync("level_list_objects", new JsonObject { ["type"] = "area", ["level"] = "yard.apx" });
		Assert.Contains("well", list.Text, StringComparison.Ordinal);
	}

	[AvaloniaFact]
	public async Task Play_mode_runs_the_class_of_an_npc()
	{
		var folder = Path.Combine(AppContext.BaseDirectory, "areas-" + Guid.NewGuid().ToString("N"));
		Directory.CreateDirectory(folder);
		await File.WriteAllTextAsync(Path.Combine(folder, "yard.apx"), Yard);
		await File.WriteAllTextAsync(Path.Combine(folder, "npc_guard.txt"), "if (playerenters) {\n  toweapons Halberd;\n}\n");
		using (var studio = new Studio(new FileSystemStorage(), Seen + ",\"workingDir\":" + JsonValue.Create(folder).ToJsonString() + "}"))
		{
			studio.Editor.OpenStudioFile(Path.Combine(folder, "yard.apx"));
			await studio.WaitAsync(() => studio.Editor.Docs[studio.Editor.Active].Level?.Name == "yard.apx", "the level");
			studio.Click("mainToolbar:play");
			await studio.WaitAsync(() => studio.Editor.PlayMode, "play mode");
			await studio.WaitAsync(() => studio.Editor.PlayWeapons.Exists(weapon => weapon.Name == "Halberd"), "the weapon of the class");
			(studio.Editor.PlayX, studio.Editor.PlayY) = (25 * 16, 12 * 16);
			await studio.WaitAsync(() => studio.Editor.PlayAreas(studio.Editor.Docs[studio.Editor.Active].Level!).SequenceEqual(["shop"]), "the area");
			studio.Picture("144-play-area");
		}
		Directory.Delete(folder, true);
	}
}
