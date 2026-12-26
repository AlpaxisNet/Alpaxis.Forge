using System.Text;
using Alpaxis.Forge.Levels;
using Avalonia.Headless.XUnit;

namespace Alpaxis.Forge.UI.Tests;

public sealed class MapGenTests
{
	[AvaloniaFact]
	public async Task Map_Gen_writes_levels_and_a_map_in_the_new_formats()
	{
		var files = new MemoryStorage();
		using var studio = new Studio(files, "{\"tutorials\":[\"forge\",\"explorer\",\"server\",\"sync\",\"players\",\"tileset\",\"apx\",\"apm\",\"apa\",\"editor\",\"level\",\"map\"]}");
		studio.Host.Folder = "w";
		studio.Click("confirm.no");
		studio.Editor.ShowMapGen = true;
		studio.Click("gmPrefix");
		studio.Type("town");
		studio.Click("gmLinks");
		studio.Picture("30-map-gen");
		studio.Click("gmGenerate");
		await studio.WaitAsync(() => files.Files.Count > 0, "the files");
		Assert.Equal(["town.apm", "town_00-00.apx", "town_00-01.apx", "town_01-00.apx", "town_01-01.apx"], files.Files.Keys.Select(System.IO.Path.GetFileName).Order());
		var text = Encoding.UTF8.GetString(files.Files.Single(file => file.Key.EndsWith(".apm", StringComparison.Ordinal)).Value);
		Assert.StartsWith("APXMAP 1\nsize 2 2\n", text, StringComparison.Ordinal);
		Assert.EndsWith("levels:\n\ttown_00-00.apx town_01-00.apx\n\ttown_00-01.apx town_01-01.apx\nend\n", text, StringComparison.Ordinal);
		var first = files.Files.Single(file => file.Key.EndsWith("town_00-00.apx", StringComparison.Ordinal)).Value;
		Assert.StartsWith("APXLEVEL 1\n", Encoding.UTF8.GetString(first), StringComparison.Ordinal);
		var level = LevelFormat.Decode(first, "town_00-00.apx");
		Assert.Equal(["town_01-00.apx", "town_00-01.apx"], level.Objects.Select(item => item.NextLevel));
		Assert.All(level.Layers[0].Tiles, tile => Assert.Equal(NwFormat.NwTile(0x7ff), tile));
	}

	[AvaloniaFact]
	public async Task Map_Gen_makes_terrain_in_an_apm()
	{
		var files = new MemoryStorage();
		using var studio = new Studio(files, "{\"tutorials\":[\"forge\",\"explorer\",\"server\",\"sync\",\"players\",\"tileset\",\"apx\",\"apm\",\"apa\",\"editor\",\"level\",\"map\"]}");
		studio.Host.Folder = "w";
		studio.Click("confirm.no");
		studio.Editor.ShowMapGen = true;
		studio.Click("gmPrefix");
		studio.Type("hills");
		studio.Click("gmTerrain");
		studio.Click("gmGenerate");
		await studio.WaitAsync(() => files.Files.Count == 5, "the files");
		var data = files.Files.Single(file => file.Key.EndsWith(".apm", StringComparison.Ordinal)).Value;
		var map = GMap.Parse(data);
		Assert.True(map.Own);
		Assert.True(map.HasTerrain);
		Assert.Contains("\nterrain ", Encoding.UTF8.GetString(data), StringComparison.Ordinal);
		Assert.Equal(5, LevelFormat.Decode(files.Files.First(file => file.Key.EndsWith(".apx", StringComparison.Ordinal)).Value, "a.apx").TilesetType);
	}

	[Fact]
	public void A_written_map_reads_back_with_its_gaps()
	{
		List<IReadOnlyList<string>> names = [["a.apx", "", "old house.apx"], ["", "b.nw", ""]];
		var data = ApmFormat.Write(names, "my tiles.png");
		Assert.Equal("APXMAP 1\nsize 3 2\ntileset \"my tiles.png\"\nlevels:\n\ta.apx - \"old house.apx\"\n\t- b.nw -\nend\n", Encoding.UTF8.GetString(data));
		Assert.Equal(names, GMap.Parse(data).Grid());
	}
}
