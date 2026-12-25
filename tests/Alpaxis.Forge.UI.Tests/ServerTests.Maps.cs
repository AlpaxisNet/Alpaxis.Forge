using System.Globalization;
using System.Text;
using Alpaxis.Forge.Protocol.Wire;
using Avalonia.Headless.XUnit;
using Avalonia.Input;

namespace Alpaxis.Forge.UI.Tests;

public sealed partial class ServerTests
{
	private static byte[] Talking(string text) => Encoding.ASCII.GetBytes("APXLEVEL 1\nnpc x=4 y=5:\n\tmessage " + text + ";\nend\n");

	[AvaloniaFact]
	public async Task A_map_of_a_server_is_read_at_once_and_saved_where_its_levels_are()
	{
		var names = Enumerable.Range(0, 24).Select(index => string.Create(CultureInfo.InvariantCulture, $"field{index}.apx")).ToList();
		foreach (var name in names.SkipLast(2))
			_game.Files["levels/" + name] = Talking("in " + name);
		_game.Files["levels/houses/" + names[^2]] = Talking("far away");
		_game.Files["levels/world.apm"] = Encoding.ASCII.GetBytes("APXMAP 1\nsize 6 4\nlevels:\n" + string.Concat(names.Chunk(6).Select(row => "\t" + string.Join(' ', row) + "\n")) + "end\n");
		await OpenLevelsAsync();
		var client = _game.Connections[^1];
		int Asked() => client.Received.Count(packet => packet.Id == (int)ClientPacketId.FileBrowserCd);
		var before = Asked();
		_studio.Open("explorer:world.apm");
		await _studio.WaitAsync(() => _studio.Editor.Docs[^1].Title == "world.apm", "the map");
		var level = _studio.Editor.Docs[^1].Level!;
		_studio.Picture("335-map-of-a-server");
		Assert.InRange(Asked() - before, 1, 8);
		Assert.Equal("Opened world.apm; 1 of its 24 levels was not found", _studio.Editor.Status);
		Assert.Equal(["field23.apx"], level.Members.Where(member => member.Level is null).Select(member => member.File()));
		Assert.Equal("server:/Test Land/levels/houses/field22.apx", level.Members[22].Path);
		level.Level.Objects.First(item => item.Code.Contains("far away", StringComparison.Ordinal)).Code = "message moved;";
		level.Dirty = true;
		_studio.Press(PhysicalKey.S, RawInputModifiers.Control);
		await _studio.WaitAsync(() => !level.Dirty, "the saved map");
		Assert.Contains("moved", Encoding.ASCII.GetString(_game.Files["levels/houses/field22.apx"]), StringComparison.Ordinal);
		Assert.False(_game.Files.ContainsKey("levels/field22.apx"));
		Assert.Equal(Talking("in field3.apx"), _game.Files["levels/field3.apx"]);
		_studio.Editor.CloseDoc(_studio.Editor.Active);
		_game.Files["levels/field3.apx"] = Talking("changed by somebody else");
		_studio.Open("explorer:world.apm");
		await _studio.WaitAsync(() => _studio.Editor.Docs[^1].Level is { } again && again != level && again.GMap is not null, "the map again");
		level = _studio.Editor.Docs[^1].Level!;
		level.Level.Objects.First(item => item.Code.Contains("somebody else", StringComparison.Ordinal)).Code = "message mine;";
		level.Dirty = true;
		_studio.Press(PhysicalKey.S, RawInputModifiers.Control);
		await _studio.WaitAsync(() => !level.Dirty, "the second save");
		Assert.False(_studio.Editor.ShowConfirm);
		Assert.Contains("mine", Encoding.ASCII.GetString(_game.Files["levels/field3.apx"]), StringComparison.Ordinal);
	}

	[AvaloniaFact]
	public async Task A_map_read_again_takes_what_others_changed_on_every_floor()
	{
		_game.Files["levels/ground.apx"] = Talking("ground");
		_game.Files["levels/houses/attic.apx"] = Talking("attic");
		_game.Files["levels/tower.apm"] = Encoding.ASCII.GetBytes("APXMAP 2\nsize 1 1\nlevels:\n\tground.apx\nend\nlevels floor=1:\n\tattic.apx\nend\n");
		await OpenLevelsAsync();
		await Task.WhenAll(_studio.Editor.OpenPathAsync("server:/Test Land/levels/tower.apm"), _studio.Editor.OpenPathAsync("server:/Test Land/levels/tower.apm"));
		Assert.Single(_studio.Editor.Docs, doc => doc.Title == "tower.apm");
		var level = _studio.Editor.Docs[^1].Level!;
		Assert.Equal(["server:/Test Land/levels/ground.apx", "server:/Test Land/levels/houses/attic.apx"], level.AllMembers().Select(member => member.Path));
		_game.Files["levels/ground.apx"] = Talking("new ground from somebody");
		_game.Files["levels/houses/attic.apx"] = Talking("new attic from somebody");
		_studio.Click("mainToolbar:reset");
		await _studio.WaitAsync(() => _studio.Editor.Status == "Reloaded tower.apm", "the map read again");
		Assert.True(level.ShowFloor(1));
		Assert.Single(level.Level.Objects, item => item.Code.Contains("new attic", StringComparison.Ordinal)).Code = "message mine;";
		level.Dirty = true;
		_studio.Press(PhysicalKey.S, RawInputModifiers.Control);
		await _studio.WaitAsync(() => !level.Dirty, "the saved map");
		Assert.False(_studio.Editor.ShowConfirm);
		Assert.Contains("mine", Encoding.ASCII.GetString(_game.Files["levels/houses/attic.apx"]), StringComparison.Ordinal);
		Assert.Equal(Talking("new ground from somebody"), _game.Files["levels/ground.apx"]);
	}
}
