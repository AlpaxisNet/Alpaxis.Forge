using System.Text;
using Alpaxis.Forge.Protocol.Wire;
using Alpaxis.Forge.UI.App;
using Avalonia.Headless.XUnit;
using Avalonia.Input;

namespace Alpaxis.Forge.UI.Tests;

public sealed partial class ServerTests
{
	private (int Width, int Height) WindowSize => (_studio.LastFrame.Window.Dx, _studio.LastFrame.Window.Dy);

	private bool SavedCompact => Encoding.UTF8.GetString(_studio.Host.Stored["settings.json"]).Replace(" ", "", StringComparison.Ordinal).Contains("\"compact\":true", StringComparison.Ordinal);

	[AvaloniaFact]
	public async Task A_server_is_used_in_a_small_window()
	{
		await ConnectAsync();
		_studio.Click("output.compact");
		_studio.Draw();
		Assert.Equal((true, -1, (760, 500), true), (_studio.Editor.Compact, _studio.Editor.Active, WindowSize, SavedCompact));
		Assert.DoesNotContain(_studio.Rects.Keys, name => name.StartsWith("mainToolbar:", StringComparison.Ordinal) || name is "output.fold" or "titlebar:tbParticle" or "tabs");
		Assert.Equal(_studio.LastFrame.Window.Max.Y, _studio.Rects["output"].Max.Y);
		_studio.Click("output.command");
		_studio.Type("hello from the small window");
		_studio.Press(PhysicalKey.Enter);
		Assert.Equal("hello from the small window", (await _game.Connections[^1].WaitForPacketAsync(ClientPacketId.RcChat)).Text);
		_studio.Picture("350-compact-chat");
		_studio.Click("explorer:Weapons");
		await _studio.ShownAsync("explorer:-Shop");
		_studio.Open("explorer:-Shop");
		await _studio.WaitAsync(() => _studio.Editor.Active >= 0, "the script");
		_studio.Picture("351-compact-script");
		Assert.Equal((true, DocKind.Script), (_studio.Editor.Compact, _studio.Editor.Docs[_studio.Editor.Active].Kind));
		Assert.Contains("mainToolbar:save", _studio.Rects.Keys);
		Assert.Contains("tab:0", _studio.Rects.Keys);
		Assert.DoesNotContain("tab:1", _studio.Rects.Keys);
		_studio.Click("mainToolbar:scriptFind");
		Assert.Contains("find", _studio.Rects.Keys);
		_studio.Click("output.fold");
		_studio.Picture("352-compact-folded");
		_studio.Click("tab:0", MouseButton.Right);
		Assert.Contains("menu:Close", _studio.Rects.Keys);
		Assert.DoesNotContain("menu:Close Others", _studio.Rects.Keys);
		_studio.Press(PhysicalKey.Escape);
		_studio.Click("tab.close:0");
		_studio.Draw();
		Assert.Equal((true, -1), (_studio.Editor.Compact, _studio.Editor.Active));
		Assert.Contains("output.command", _studio.Rects.Keys);
		_studio.Click("titlebar:tbSettings");
		_studio.Picture("353-compact-settings");
		_studio.Editor.CloseModals();
		_studio.Click("output.compact");
		_studio.Draw();
		Assert.Equal((false, 0, (1500, 900), false), (_studio.Editor.Compact, _studio.Editor.Active, WindowSize, SavedCompact));
		Assert.Contains("mainToolbar:save", _studio.Rects.Keys);
		_studio.Host.CanResize = true;
		_studio.Click("output.compact");
		_studio.Resize(620, 400);
		_studio.Draw();
		_studio.Picture("356-compact-smaller");
		_studio.Click("output.compact");
		_studio.Draw();
		_studio.Click("output.compact");
		_studio.Draw();
		Assert.Equal((true, (620, 400)), (_studio.Editor.Compact, WindowSize));
	}

	[AvaloniaFact]
	public async Task Opening_a_level_brings_the_editor_back()
	{
		await ConnectAsync();
		_studio.Click("output.compact");
		_studio.Click("explorer:Server Files");
		await _studio.ShownAsync("explorer:levels");
		_studio.Click("explorer:levels");
		await _studio.ShownAsync("explorer:start.nw");
		_studio.Open("explorer:start.nw");
		await _studio.WaitAsync(() => !_studio.Editor.Compact, "the whole editor");
		Assert.Equal("start.nw", _studio.Editor.ActiveLevel()?.Name);
	}

	[AvaloniaFact]
	public void The_small_window_comes_back_at_the_next_start()
	{
		using var next = new Studio(settings: "{\"tutorials\":[\"forge\",\"explorer\"],\"compact\":true,\"compactWidth\":700,\"compactHeight\":420}", session: Encoding.UTF8.GetBytes("{\"tabs\":[{\"kind\":" + (int)DocKind.Particle + ",\"title\":\"Particle Emulator\"}],\"active\":0}"));
		next.Draw();
		next.Draw();
		Assert.Equal((true, -1, 700, 420), (next.Editor.Compact, next.Editor.Active, next.LastFrame.Window.Dx, next.LastFrame.Window.Dy));
		next.Picture("354-compact-start");
		next.Click("compact.connect");
		next.Picture("355-compact-sign-in");
		Assert.True(next.Editor.ShowSignIn);
		next.Editor.CloseModals();
		next.Click("output.compact");
		next.Draw();
		Assert.Equal((false, DocKind.Particle), (next.Editor.Compact, next.Editor.Docs[next.Editor.Active].Kind));
	}
}
