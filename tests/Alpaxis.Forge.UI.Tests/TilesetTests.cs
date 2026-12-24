using Alpaxis.Forge.Imaging;
using Avalonia.Headless.XUnit;

namespace Alpaxis.Forge.UI.Tests;

public sealed class TilesetTests : IDisposable
{
	private readonly string _folder = Path.Combine(AppContext.BaseDirectory, "tileset-test");
	private readonly Studio _studio = new();

	public TilesetTests()
	{
		Directory.CreateDirectory(_folder);
		Write(_studio.Assets.DefaultTileset, 2048);
	}

	public void Dispose()
	{
		_studio.Dispose();
		Directory.Delete(_folder, true);
	}

	private void Write(string name, int width) => File.WriteAllBytes(Path.Combine(_folder, name), ImageCodec.EncodePng(new PixelImage(width, 512)));

	[AvaloniaFact]
	public async Task Refreshing_the_default_tileset_leaves_the_level_alone()
	{
		_studio.Editor.SetWorkingDirectory(_folder);
		var level = _studio.Editor.ActiveLevel()!;
		await _studio.WaitAsync(() => level.Tileset is { Width: 2048 }, "the tileset");
		Write(_studio.Assets.DefaultTileset, 1024);
		_studio.Click("refreshTileset");
		await _studio.WaitAsync(() => level.Tileset is { Width: 1024 }, "the new tileset");
		Assert.Equal(("", false), (level.TilesetName, level.Dirty));
	}

	[AvaloniaFact]
	public async Task Another_default_tileset_is_used_at_once()
	{
		Write("other.png", 1024);
		_studio.Editor.SetWorkingDirectory(_folder);
		var level = _studio.Editor.ActiveLevel()!;
		await _studio.WaitAsync(() => level.Tileset is { Width: 2048 }, "the tileset");
		_studio.Editor.SetDefaultTilesets("other.png", "");
		Assert.Equal((1024, "", "other.png"), (level.Tileset!.Width, level.TilesetName, level.TilesetFile));
		Assert.Contains("other.png", _studio.Editor.TilesetNames());
		Assert.False(level.Dirty);
	}
}
