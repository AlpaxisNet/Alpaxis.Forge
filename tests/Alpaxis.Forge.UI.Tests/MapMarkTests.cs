using System.Text;
using System.Text.Json.Nodes;
using Alpaxis.Forge.Editing;
using Alpaxis.Forge.Levels;
using Alpaxis.Forge.Mcp;
using Avalonia.Headless.XUnit;
using Avalonia.Input;

namespace Alpaxis.Forge.UI.Tests;

/// <summary>The marks of a map that players see on their map screen.</summary>
public sealed class MapMarkTests : IDisposable
{
	private const string World = "APXMAP 1\nsize 2 1\nmark Bank level=old.nw x=20 y=30 icon=bank.png\nmark \"Red Gate\" level=house.apx x=4.5 y=6\nlevels:\n\thouse.apx old.nw\nend\n";
	private readonly MemoryStorage _files = new();
	private readonly Studio _studio;

	public MapMarkTests()
	{
		foreach (var (name, text) in new[] { ("house.apx", "APXLEVEL 1\n"), ("old.nw", "GLEVNW01\n"), ("world.apm", World) })
			_files.Files["w/" + name] = Encoding.UTF8.GetBytes(text);
		_studio = new Studio(_files, "{\"tutorials\":[\"forge\",\"explorer\",\"server\",\"sync\",\"players\",\"tileset\",\"apx\",\"apm\",\"apa\",\"editor\",\"level\",\"play\"]}");
		if (_studio.Editor.ShowConfirm)
			_studio.Click("confirm.no");
	}

	public void Dispose() => _studio.Dispose();

	private LevelDocument Level => _studio.Editor.Docs[_studio.Editor.Active].Level!;

	private List<MapMark> Marks => Level.GMap!.Marks;

	private async Task OpenAsync()
	{
		await _studio.Editor.OpenPathAsync("w/world.apm");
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
	public async Task Marks_are_written_as_they_were_read_and_named_when_they_get_lost()
	{
		var map = GMap.Parse(Encoding.UTF8.GetBytes(World));
		Assert.Equal([new MapMark("Bank", "old.nw", 20, 30, "bank.png"), new MapMark("Red Gate", "house.apx", 4.5, 6, "")], map.Marks);
		Assert.Equal(World, Encoding.UTF8.GetString(map.SaveText()));
		Assert.Empty(GMap.Parse(Encoding.UTF8.GetBytes("APXMAP 1\nsize 1 1\nmark Lost x=1 y=2\n")).Marks);
		await OpenAsync();
		Assert.Contains("2 marks (Bank, Red Gate)", Level.MapLost("world.gmap"));
		Assert.Empty(Level.MapLost("world.apm"));
	}

	[AvaloniaFact]
	public async Task A_mark_is_made_named_dragged_undone_and_saved()
	{
		await OpenAsync();
		_studio.Click("settings.newMark");
		Assert.Equal(("New Mark", 3), (Marks[2].Name, Marks.Count));
		Fill("mark.name", "Harbour");
		Fill("mark.x", "70");
		Assert.NotEqual(70, Marks[2].X);
		Fill("mark.x", "40");
		Fill("mark.y", "20");
		Assert.Equal(("Harbour", 40.0, 20.0), (Marks[2].Name, Marks[2].X, Marks[2].Y));
		_studio.Picture("160-map-mark");
		var place = _studio.Rects["mapMark:2"];
		var from = new Avalonia.Point((place.Min.X + place.Max.X) / 2, (place.Min.Y + place.Max.Y) / 2);
		var before = Marks[2];
		_studio.Drag(from, new Avalonia.Point(from.X + 48, from.Y + 32));
		Assert.NotEqual(before, Marks[2]);
		Assert.Equal(before with { X = Marks[2].X, Y = Marks[2].Y }, Marks[2]);
		Level.Undo();
		Assert.Equal(before, Marks[2]);
		await Level.SaveAsync(_files);
		Assert.Contains($"\nmark Harbour level={before.Level} x=40 y=20\n", Encoding.UTF8.GetString(_files.Files["w/world.apm"]), StringComparison.Ordinal);
		_studio.Click("settings.deleteMark");
		Assert.Equal(["Bank", "Red Gate"], Marks.Select(mark => mark.Name));
	}

	[AvaloniaFact]
	public async Task Agents_set_and_delete_marks()
	{
		var tools = new McpRegistry();
		_studio.Editor.RegisterLevelTools(tools);
		async Task<(bool Failed, string Text)> CallAsync(JsonObject arguments)
		{
			var call = tools.CallAsync("map_set_mark", JsonNode.Parse(arguments.ToJsonString()));
			await _studio.WaitAsync(() => call.IsCompleted, "the tool");
			var result = await call;
			return (result.IsError, string.Join("\n", result.Content.Select(part => part.Text)));
		}
		await OpenAsync();
		var added = await CallAsync(new JsonObject { ["name"] = "Inn", ["in"] = "house.apx", ["x"] = 8, ["y"] = 9 });
		Assert.False(added.Failed, added.Text);
		Assert.Equal(new MapMark("Inn", "house.apx", 8, 9, ""), Marks[^1]);
		var changed = await CallAsync(new JsonObject { ["name"] = "Inn", ["new_name"] = "Tavern", ["icon"] = "mug.png" });
		Assert.False(changed.Failed, changed.Text);
		Assert.Equal(new MapMark("Tavern", "house.apx", 8, 9, "mug.png"), Marks[^1]);
		Assert.True((await CallAsync(new JsonObject { ["name"] = "Far", ["in"] = "cave.apx" })).Failed);
		Assert.False((await CallAsync(new JsonObject { ["name"] = "Bank", ["delete"] = true })).Failed);
		Assert.Equal(["Red Gate", "Tavern"], Marks.Select(mark => mark.Name));
	}
}
