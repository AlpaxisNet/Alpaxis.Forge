using Alpaxis.Forge.Assets;
using Alpaxis.Forge.Data;
using Alpaxis.Forge.Imaging;
using Avalonia.Headless.XUnit;

namespace Alpaxis.Forge.UI.Tests;

public sealed class DefaultFilesTests : IDisposable
{
	private readonly string _folder = Path.Combine(AppContext.BaseDirectory, "defaults-" + Guid.NewGuid().ToString("N"));

	public DefaultFilesTests() => Directory.CreateDirectory(_folder);

	public void Dispose() => Directory.Delete(_folder, true);

	[AvaloniaFact]
	public void Files_of_the_working_folder_come_before_the_default_ones()
	{
		var assets = new AssetCatalog(new EmbeddedAssets());
		Assert.Equal((true, true), (assets.Image("images/body.png") is not null, assets.Read("sounds/steps2.wav") is not null));
		Assert.Contains("ganis/idle.apa", assets.ListFiles("ganis"));
		Assert.Contains("images/head0.png", assets.ListImages("images"));
		Assert.DoesNotContain(assets.ListFiles("sounds"), file => file.EndsWith(".txt", StringComparison.Ordinal));
		var idle = assets.ParseAnimation(assets.ReadAnimation("idle.gani")!);
		Assert.True(idle.Own);
		File.WriteAllText(Path.Combine(_folder, "idle.gani"), "GANI0001\nANI\nANIEND\n");
		File.WriteAllBytes(Path.Combine(_folder, "body.png"), ImageCodec.EncodePng(new PixelImage(7, 7)));
		File.WriteAllBytes(Path.Combine(_folder, "sword1.gif"), Convert.FromBase64String("R0lGODlhAQABAIAAAAAAAP///yH5BAEAAAAALAAAAAABAAEAAAIBRAA7"));
		assets.SetWorkspace(_folder);
		Assert.Equal(1, assets.Image("images/sword1.png")!.Width);
		Assert.False(assets.ParseAnimation(assets.ReadAnimation("idle")!).Own);
		Assert.Equal(7, assets.Image("images/body.png")!.Width);
		File.WriteAllBytes(Path.Combine(_folder, "head0.png"), ImageCodec.EncodePng(new PixelImage(9, 9)));
		Assert.NotEqual(9, assets.Image("images/head0.png")!.Width);
		Assert.True(assets.UpdateWorkspace(new Dictionary<string, bool> { [Path.Combine(_folder, "head0.png")] = true }));
		Assert.Equal(9, assets.Image("images/head0.png")!.Width);
	}

	[AvaloniaFact]
	public void Terrain_uses_the_character_where_it_has_no_animation_of_its_own()
	{
		using var studio = new Studio(settings: "{\"tutorials\":[\"forge\",\"editor\"],\"terrainPlayer\":{\"Head\":\"khead0.png\",\"Body\":\"mine.png\",\"Hat\":\"khairs0.png\",\"Colors\":[],\"Ganis\":[\"human2_idle.apa\",\"human2_walk.gani\",\"own.apa\"]}}");
		var player = studio.Editor.TerrainPlayer;
		Assert.Equal(("head0.png", "mine.png", ""), (player.Head, player.Body, player.Hat));
		Assert.Equal(["human_idle.apa", "human_walk.apa", "own.apa"], player.Ganis[..3]);
		var walk = studio.Editor.PlayAnimation("walk", false).Animation!.Frames.Count;
		Assert.Equal((walk, false), (studio.Editor.PlayAnimation("human_walk", true).Animation!.Frames.Count, studio.Editor.PlayAnimation("human_walk", true).Terrain));
		Assert.False(studio.Editor.PlayAnimation("hurt", true).Terrain);
		studio.Editor.ShowPlayer = true;
		studio.Draw();
		var tabs = studio.Rects["player.tabs"];
		studio.Click(new Avalonia.Point(tabs.Max.X - 20, tabs.Min.Y + 10));
		studio.Picture("95-player-terrain");
		File.WriteAllText(Path.Combine(_folder, "human_walk.gani"), "GANI0001\nANI\nANIEND\n");
		studio.Assets.SetWorkspace(_folder);
		Assert.True(studio.Editor.PlayAnimation("human_walk", true).Terrain);
		Assert.True(studio.Editor.PlayAnimation("walk", true).Terrain);
		Assert.False(studio.Editor.PlayAnimation("walk", false).Terrain);
		Assert.False(studio.Editor.PlayAnimation("human_walk", false).Animation!.Own);
	}

	[AvaloniaFact]
	public void Player_settings_name_the_new_animations_and_show_the_default_character()
	{
		using var studio = new Studio(settings: "{\"tutorials\":[\"forge\",\"editor\"],\"player\":{\"Head\":\"head0.png\",\"Body\":\"body.png\",\"Colors\":[],\"Ganis\":[\"idle.gani\",\"own.gani\"]}}");
		Assert.Equal(["idle.apa", "own.gani"], studio.Editor.Player.Ganis[..2]);
		studio.Editor.ShowPlayer = true;
		studio.Draw();
		studio.Picture("95-player-settings");
	}
}
