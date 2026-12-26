using System.Text;
using Alpaxis.Forge.Protocol.Testing;
using Alpaxis.Forge.Protocol.Wire;
using Alpaxis.Forge.Theme;
using Alpaxis.Forge.UI.App;
using Avalonia.Headless.XUnit;
using Avalonia.Input;

namespace Alpaxis.Forge.UI.Tests;

public sealed partial class ServerTests
{
	private void PickTheme(string group, string name)
	{
		_studio.Click("mainToolbar:colorScheme");
		if (group != "")
			_studio.Click("menu:" + group);
		_studio.Click("menu:" + name);
	}

	[AvaloniaFact]
	public async Task A_custom_style_colors_scripts_and_gives_way_to_a_theme()
	{
		await OpenShopAsync();
		var plain = Script.Editor.Colors.Background;
		PickTheme("", "Edit Custom CSS...");
		_studio.Click("cssExample");
		_studio.Click("cssApply");
		_studio.Click("cssClose");
		Assert.True(_studio.Editor.UseCustomCss);
		Assert.Equal((Rgba.Rgb(0x0a0010), Rgba.Rgb(0xff44ff)), (Script.Editor.Colors.Background, Script.Editor.Colors.Scopes["keyword"]));
		_studio.Picture("340-custom-css-script");
		_studio.Click("mainToolbar:colorScheme");
		_studio.Click("menu:Dark");
		Assert.True(_studio.Rects.ContainsKey("menu:Custom CSS"));
		_studio.Picture("341-theme-groups");
		_studio.Click("menu:Solarized Dark");
		Assert.Equal((false, "Solarized Dark"), (_studio.Editor.UseCustomCss, _studio.Editor.CodeScheme));
		Assert.Equal((Rgba.Rgb(0x002b36), Rgba.Rgb(0x859900)), (Script.Editor.Colors.Background, Script.Editor.Colors.Scopes["keyword"]));
		Assert.Equal(Rgba.Rgb(0x002b36), _studio.Editor.Theme.WindowBg);
		_studio.Click("mainToolbar:colorScheme");
		Assert.False(_studio.Rects.ContainsKey("menu:Solarized Dark"));
		_studio.Picture("341-theme-current");
		_studio.Click("menu:Light");
		_studio.Picture("341-theme-other-group");
		_studio.Click("mainToolbar:colorScheme");
		Assert.Contains("canvas-bg", _studio.Editor.CustomCss, StringComparison.Ordinal);
		using (var next = new Studio(settings: Encoding.UTF8.GetString(_studio.Host.Stored["settings.json"])))
		{
			Assert.Equal((false, _studio.Editor.CustomCss, Rgba.Rgb(0x002b36)), (next.Editor.UseCustomCss, next.Editor.CustomCss, next.Editor.Theme.WindowBg));
			next.Click("mainToolbar:colorScheme");
			next.Click("menu:Edit Custom CSS...");
			Assert.Equal(Rgba.Rgb(0x002b36), next.Editor.ScriptColors.Background);
		}
		PickTheme("", "Custom CSS");
		Assert.Equal(Rgba.Rgb(0x0a0010), Script.Editor.Colors.Background);
		PickTheme("", "Default");
		Assert.Equal(plain, Script.Editor.Colors.Background);
	}

	[AvaloniaFact]
	public async Task Every_theme_colors_the_window_and_the_scripts()
	{
		await OpenShopAsync();
		var number = 0;
		foreach (var name in ForgeEditor.CodeSchemeNames)
		{
			var group = name is "Default" or "System" ? "" : name is "Light" or "Light Style" or "Fusion Light" ? "Light" : name is "Dark" or "One Dark" || name.StartsWith("Dark ", StringComparison.Ordinal) || name.EndsWith(" Dark", StringComparison.Ordinal) ? "Dark" : "Colorful";
			PickTheme(group, name);
			Assert.Equal(name, _studio.Editor.CodeScheme);
			var (code, window) = (Script.Editor.Colors, _studio.Editor.Theme);
			Assert.True(Math.Abs(Shade(code.Background) - Shade(code.Foreground)) > 60, name + ": text of scripts");
			Assert.True(Math.Abs(Shade(window.Panel) - Shade(window.Text)) > 60, name + ": text of the window");
			Assert.True(Math.Abs(Shade(window.SelectionBg) - Shade(window.Text)) > 40, name + ": text of a chosen row");
			Assert.Equal(Shade(window.WindowBg) > 140, Shade(code.Background) > 140);
			_studio.Picture("35-theme-" + number++.ToString("00", System.Globalization.CultureInfo.InvariantCulture) + "-" + name.Replace(' ', '-'));
		}
	}

	private static double Shade(Rgba color) => 0.299 * color.R + 0.587 * color.G + 0.114 * color.B;

	[AvaloniaFact]
	public async Task A_style_sheet_without_script_colors_still_fits_the_scripts()
	{
		await OpenShopAsync();
		await _studio.SetClipboardAsync("body { background: #f4f0e0; color: #202020; }");
		PickTheme("", "Edit Custom CSS...");
		_studio.Click("cssEditor");
		_studio.Press(PhysicalKey.V, RawInputModifiers.Control);
		await _studio.WaitAsync(() => { _studio.Click("cssApply"); return _studio.Editor.CustomCss != ""; }, "the pasted style");
		_studio.Click("cssClose");
		Assert.Equal((Rgba.Rgb(0xf4f0e0), Rgba.Rgb(0x202020)), (Script.Editor.Colors.Background, Script.Editor.Colors.Foreground));
		Assert.True(Shade(Script.Editor.Colors.Scopes["keyword"]) < 140);
		_studio.Picture("342-light-css-script");
	}

	[AvaloniaFact]
	public async Task The_explorer_lists_the_players_of_other_servers()
	{
		var client = await OpenPlayersAsync();
		await client.WaitForPacketAsync(ClientPacketId.RequestText, packet => packet.Text.Contains("pmservers", StringComparison.Ordinal));
		await FakeGameServer.SendServerTextAsync(client, "\u0047raalEngine", "pmservers", "Old Town", "Far Land");
		_studio.Click("explorer:Servers");
		await _studio.ShownAsync("explorer:Old Town");
		Assert.True(_studio.Rects.ContainsKey("explorer:Far Land"));
		_studio.Click("explorer:Old Town");
		await client.WaitForPacketAsync(ClientPacketId.RequestText, packet => packet.Text.Contains("pmserverplayers", StringComparison.Ordinal) && packet.Text.Contains("Old Town", StringComparison.Ordinal));
		await FakeGameServer.SendServerTextAsync(client, "\u0047raalEngine", "pmserverplayers", "Old Town", "16001\tMara\tMara of the North\tcastle.nw");
		await _studio.ShownAsync("explorer:Mara");
		_studio.Picture("343-servers-in-explorer");
		_studio.Open("explorer:Mara");
		await _studio.ShownAsync("float:talk:Mara");
		_studio.Picture("344-message-names-the-server");
		_studio.Click("float.pin:talk:Mara");
		_studio.MoveTo("output.tab:PM:Mara");
		_studio.Picture("345-pinned-from-elsewhere");
		_studio.Click("explorer:Old Town");
		await _studio.WaitAsync(() => !_studio.Rects.ContainsKey("explorer:Mara"), "the closed server");
	}

	[AvaloniaFact]
	public async Task Only_players_in_a_level_can_be_warped()
	{
		var client = await OpenPlayersAsync();
		await FakeGameServer.SendAddPlayerAsync(client, 6, "Zin", "Zin", "", 1);
		_studio.Click("explorer:Bob", MouseButton.Right);
		await _studio.ShownAsync("menu:Warp...");
		_studio.Press(PhysicalKey.Escape);
		_studio.Click("explorer:Staff");
		await _studio.ShownAsync("explorer:Zin");
		_studio.Click("explorer:Zin", MouseButton.Right);
		await _studio.ShownAsync("menu:Admin Message...");
		Assert.False(_studio.Rects.ContainsKey("menu:Warp..."));
	}
}
