using System.Text;
using System.Text.Json.Nodes;
using Alpaxis.Forge.Editing;
using Alpaxis.Forge.Levels;
using Alpaxis.Forge.Mcp;
using Avalonia.Headless.XUnit;
using Avalonia.Input;

namespace Alpaxis.Forge.UI.Tests;

public sealed class LevelSettingsTests : IDisposable
{
	private const string Settings = "settings music=town.ogg volume=0.6 light=0.4 weather=rain pk=no sparring=yes zoom=1.5\n";
	private const string Zones = "defaults music=world.ogg light=1 weather=none\nzone \"Dark Forest\" from=1,1 to=2,1 music=forest.ogg weather=fog\nzone Swamp from=2,1 to=2,1 light=0.3\n";
	private const string World = "APXMAP 1\nsize 2 1\n" + Zones + "levels:\n\thouse.apx old.nw\nend\n";
	private readonly MemoryStorage _files = new();
	private readonly Studio _studio;

	public LevelSettingsTests()
	{
		foreach (var (name, text) in new[] { ("house.apx", "APXLEVEL 1\nsettings light=0.5\n"), ("old.nw", "GLEVNW01\n"), ("world.apm", World), ("old.gmap", "GRMAP001\nWIDTH 1\nHEIGHT 1\nLEVELNAMES\n\"old.nw\"\nLEVELNAMESEND\n") })
			_files.Files["w/" + name] = Encoding.UTF8.GetBytes(text);
		_studio = new Studio(_files, "{\"tutorials\":[\"forge\",\"explorer\",\"server\",\"sync\",\"players\",\"tileset\",\"apx\",\"apm\",\"apa\",\"editor\",\"level\",\"play\"]}");
		if (_studio.Editor.ShowConfirm)
			_studio.Click("confirm.no");
	}

	public void Dispose() => _studio.Dispose();

	private LevelDocument Level => _studio.Editor.Docs[_studio.Editor.Active].Level!;

	private async Task OpenAsync(string name)
	{
		await _studio.Editor.OpenPathAsync("w/" + name);
		await _studio.WaitAsync(() => Level.Members.TrueForAll(member => member.Level is not null), "the levels of the map");
		_studio.Click("rtab.Settings");
	}

	private void Fill(string field, string text)
	{
		_studio.Click("settings." + field);
		_studio.Press(PhysicalKey.A, RawInputModifiers.Control);
		_studio.Type(text);
	}

	[AvaloniaFact]
	public void Settings_are_written_as_they_were_read()
	{
		var level = LevelFormat.Decode(Encoding.UTF8.GetBytes("APXLEVEL 1\n" + Settings), "a.apx");
		Assert.Equal(new LevelSettings { Music = "town.ogg", Volume = 0.6, Light = 0.4, Weather = "rain", Pk = false, Sparring = true, Zoom = 1.5 }, level.Settings);
		Assert.StartsWith("APXLEVEL 1\n" + Settings, Encoding.UTF8.GetString(LevelFormat.Encode(level)), StringComparison.Ordinal);
		Assert.DoesNotContain("settings", Encoding.UTF8.GetString(NwFormat.Encode(level)), StringComparison.Ordinal);
		var silent = LevelFormat.Decode(Encoding.UTF8.GetBytes("APXLEVEL 1\nsettings music=\"\" light=2 pk=maybe zoom=near fishing=yes\n"), "a.apx");
		Assert.Equal(new LevelSettings { Music = "" }, silent.Settings);
		Assert.Contains("\nsettings music=\"\"\n", Encoding.UTF8.GetString(LevelFormat.Encode(silent)), StringComparison.Ordinal);
	}

	[AvaloniaFact]
	public void A_map_keeps_its_defaults_and_zones_and_the_last_zone_counts()
	{
		var map = GMap.Parse(Encoding.UTF8.GetBytes(World));
		Assert.Equal(World, Encoding.UTF8.GetString(map.SaveText()));
		Assert.Equal(["Dark Forest", "Swamp"], new[] { 0, 1 }.Select(column => MapZone.At(map.Zones, column, 0)?.Name));
		Assert.Null(MapZone.At(map.Zones, 2, 0));
		Assert.Equal(new LevelSettings { Music = "forest.ogg", Light = 1, Weather = "fog" }, map.Zones[0].Settings.Over(map.Defaults));
		var copy = map.Clone();
		copy.Zones.Clear();
		Assert.Equal(2, map.Zones.Count);
		var turned = GMap.Parse(Encoding.UTF8.GetBytes("APXMAP 1\nsize 3 3\nzone A from=3,2 to=1,1\nzone Broken from=0,1 to=2,2\nzone Lost\n"));
		Assert.Equal(new MapZone("A", 1, 1, 3, 2, LevelSettings.None), Assert.Single(turned.Zones));
	}

	[AvaloniaFact]
	public async Task A_level_is_set_in_the_panel_undone_and_saved()
	{
		await OpenAsync("house.apx");
		_studio.Picture("120-level-settings");
		Fill("light", "2");
		Assert.Equal(0.5, Level.Level.Settings.Light);
		Fill("light", "0.25");
		Fill("music", "inn.ogg");
		_studio.Click("dd:settings.weather");
		_studio.Picture("121-weather");
		_studio.Click("dropdown:rain");
		Assert.Equal(new LevelSettings { Light = 0.25, Music = "inn.ogg", Weather = "rain" }, Level.Level.Settings);
		Assert.True(Level.Dirty);
		Assert.True(Level.Undo());
		Assert.Null(Level.Level.Settings.Weather);
		Assert.True(Level.Undo());
		Assert.Equal(new LevelSettings { Light = 0.25 }, Level.Level.Settings);
		Assert.True(Level.Undo());
		Assert.Equal(new LevelSettings { Light = 0.5 }, Level.Level.Settings);
		Assert.True(Level.Redo());
		await Level.SaveAsync(_files);
		Assert.Contains("\nsettings light=0.25\n", Encoding.UTF8.GetString(_files.Files["w/house.apx"]), StringComparison.Ordinal);
		Assert.Equal(["level settings (light)"], Level.Lost("w/house.nw"));
	}

	[AvaloniaFact]
	public async Task Older_files_offer_the_conversion()
	{
		await OpenAsync("old.nw");
		Assert.True(_studio.Rects.ContainsKey("settings.needsOwn"));
		Assert.False(_studio.Rects.ContainsKey("settings.music"));
		Level.SetSettings(SettingsOwner.Level, 0, new LevelSettings { Light = 1 });
		Assert.True(Level.Level.Settings.IsEmpty);
		await OpenAsync("old.gmap");
		Assert.True(_studio.Rects.ContainsKey("settings.needsOwn"));
		Assert.False(_studio.Rects.ContainsKey("settings.newZone"));
	}

	[AvaloniaFact]
	public async Task Zones_are_added_placed_and_deleted_over_the_map()
	{
		await OpenAsync("world.apm");
		Assert.True(_studio.Rects.ContainsKey("zone:Dark Forest"));
		_studio.Click("settings.newZone");
		Fill("zone.name", "Town");
		Fill("zone.x1", "2");
		Fill("zone.x2", "1");
		Fill("music", "town.ogg");
		_studio.Picture("122-map-zone");
		Assert.Equal(new MapZone("Town", 2, 1, 2, 1, new LevelSettings { Music = "town.ogg" }), Level.GMap!.Zones[^1]);
		Assert.Equal(["map settings (music, light, weather)", "3 zones (Dark Forest, Swamp, Town)"], Level.MapLost("w/world.gmap"));
		Assert.Empty(Level.Lost("w/world.apm"));
		_studio.Click("dd:settings.owner");
		_studio.Picture("123-owners");
		_studio.Click("dropdown:house.apx");
		Assert.Equal(new LevelSettings { Music = "forest.ogg", Light = 1, Weather = "fog" }, Level.SettingsBelow(SettingsOwner.Member, 0));
		Fill("volume", "0.5");
		Assert.Equal(new LevelSettings { Light = 0.5, Volume = 0.5 }, Level.Members[0].Level!.Settings);
		Assert.True(Level.Undo());
		Assert.Equal(new LevelSettings { Light = 0.5 }, Level.Members[0].Level!.Settings);
		Assert.True(Level.Redo());
		await Level.SaveAsync(_files);
		Assert.Contains("\nsettings volume=0.5 light=0.5\n", Encoding.UTF8.GetString(_files.Files["w/house.apx"]), StringComparison.Ordinal);
		Assert.Contains(Zones + "zone Town from=2,1 to=2,1 music=town.ogg\nlevels:\n", Encoding.UTF8.GetString(_files.Files["w/world.apm"]), StringComparison.Ordinal);
		_studio.Click("dd:settings.owner");
		_studio.Click("dropdown:Zone: Swamp");
		_studio.Click("settings.deleteZone");
		Assert.Equal(["Dark Forest", "Town"], Level.GMap!.Zones.Select(zone => zone.Name));
		_studio.Host.SaveAs = "world.gmap";
		_studio.Click("mainToolbar:saveAs");
		Assert.True(_studio.Editor.ShowConfirm);
		_studio.Click("confirm.no");
		Assert.Null(_studio.Host.Saved);
	}

	[AvaloniaFact]
	public async Task Agents_change_settings_and_zones()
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
		await OpenAsync("old.nw");
		await OpenAsync("world.apm");
		Assert.False((await CallAsync("level_set_settings", new JsonObject { ["zone"] = "Swamp", ["weather"] = "storm", ["pk"] = true, ["clear"] = new JsonArray("light") })).Failed);
		Assert.Equal(new LevelSettings { Weather = "storm", Pk = true }, Level.GMap!.Zones[1].Settings);
		Assert.False((await CallAsync("map_set_zone", new JsonObject { ["name"] = "Swamp", ["new_name"] = "Bog", ["from_column"] = 1 })).Failed);
		Assert.Equal(("Bog", 1, 2), (Level.GMap!.Zones[1].Name, Level.GMap.Zones[1].Left, Level.GMap.Zones[1].Right));
		var outside = await CallAsync("map_set_zone", new JsonObject { ["name"] = "Far", ["to_column"] = 9 });
		Assert.True(outside.Failed);
		Assert.Contains("2 columns and 1 rows", outside.Text, StringComparison.Ordinal);
		Assert.False((await CallAsync("map_set_zone", new JsonObject { ["name"] = "Bog", ["delete"] = true })).Failed);
		Assert.Contains("Dark Forest", (await CallAsync("level_get_info", [])).Text, StringComparison.Ordinal);
		foreach (var (tool, arguments) in new[] { ("level_set_settings", new JsonObject { ["level"] = "old.nw", ["light"] = 0.5 }), ("map_set_zone", new JsonObject { ["level"] = "old.nw", ["name"] = "A" }), ("level_set_settings", new JsonObject { ["zone"] = "Nowhere", ["light"] = 0.5 }) })
			Assert.True((await CallAsync(tool, arguments)).Failed, tool);
	}
}
