using System.Text;
using System.Text.Json.Nodes;
using Alpaxis.Forge.Gani;
using Alpaxis.Forge.Imaging;
using Alpaxis.Forge.Storage;
using Alpaxis.Forge.UI.App;
using Avalonia.Headless.XUnit;
using Avalonia.Input;

namespace Alpaxis.Forge.UI.Tests;

public sealed class GaniEditTests : IDisposable
{
	private const string Walk = "APXANI 1\nloop\nsprite 0 SPRITES at=0,0 size=24,12 name=shadow\nsprite 1 BODY at=0,32 size=32,32 name=body\nsprite 2 HEAD at=0,64 size=32,32 name=head\nframe:\n\tdown 0 12,36 1 8,16 2 8,0\nend\nframe:\n\tdown 0 12,36 1 8,18 2 8,2\nend\n";
	private readonly string _folder = Path.Combine(AppContext.BaseDirectory, "ganis-" + Guid.NewGuid().ToString("N"));
	private readonly Studio _studio;

	public GaniEditTests()
	{
		Directory.CreateDirectory(_folder);
		File.WriteAllText(Path.Combine(_folder, "walk.apa"), Walk);
		foreach (var name in new[] { "sprites.png", "body.png", "head19.png" })
			File.WriteAllBytes(Path.Combine(_folder, name), ImageCodec.EncodePng(new PixelImage(128, 128)));
		_studio = new Studio(new FileSystemStorage(), "{\"tutorials\":[\"forge\",\"explorer\",\"server\",\"sync\",\"players\",\"tileset\",\"apx\",\"apm\",\"apa\",\"editor\",\"level\",\"script\",\"gani\",\"mcp\",\"npc\"],\"workingDir\":" + JsonValue.Create(_folder).ToJsonString() + "}");
	}

	public void Dispose()
	{
		_studio.Dispose();
		Directory.Delete(_folder, true);
	}

	private Doc Doc => _studio.Editor.Docs[_studio.Editor.Active];

	private GaniView View => Doc.GaniView!;

	private string Text => Encoding.UTF8.GetString(Doc.Gani!.Encode());

	private async Task OpenAsync()
	{
		_studio.Editor.OpenStudioFile(Path.Combine(_folder, "walk.apa"));
		await _studio.WaitAsync(() => Doc.Title == "walk.apa" && Doc.Gani is not null, "walk.apa");
		_studio.Draw();
	}

	private void Select(params int[] pieces)
	{
		(View.PieceSel, View.PieceSelSet) = (pieces.Length > 0 ? pieces[0] : -1, [.. pieces]);
		_studio.Draw();
	}

	[AvaloniaFact]
	public async Task A_long_frame_leaves_room_for_the_others_in_the_timeline()
	{
		await OpenAsync();
		var frame = Doc.Gani!.Frames[0];
		Doc.Gani.Frames.Clear();
		for (var index = 0; index < 5; index++)
		{
			Doc.Gani.Frames.Add(frame.Clone());
			Doc.Gani.Frames[index].Duration = index == 1 ? 1650 : 50;
		}
		View.Frame = 1;
		_studio.Draw();
		var strip = _studio.Rects["ganiTimelineStrip"];
		foreach (var index in new[] { 0, 1, 2 })
			Assert.True(_studio.Rects["ganiFrameCard:" + index].Max.X <= strip.Max.X, "card " + index);
		Assert.True(_studio.Rects["ganiFrameCard:1"].Dx > _studio.Rects["ganiFrameCard:0"].Dx);
		_studio.Picture("211-long-frame");
	}

	[AvaloniaFact]
	public async Task The_layer_arrows_move_the_selected_sprite()
	{
		await OpenAsync();
		Select(0);
		_studio.Click("ganiLayerUp");
		Assert.Contains("frame:\n\tdown 1 8,16 0 12,36 2 8,0\n", Text, StringComparison.Ordinal);
		_studio.Click("ganiLayerUp");
		_studio.Click("ganiLayerUp");
		Assert.Contains("frame:\n\tdown 1 8,16 2 8,0 0 12,36\n", Text, StringComparison.Ordinal);
		Assert.Equal(2, View.PieceSel);
		_studio.Picture("170-sprite-layer");
		_studio.Click("ganiLayerDown");
		Assert.Contains("frame:\n\tdown 1 8,16 0 12,36 2 8,0\n", Text, StringComparison.Ordinal);
		_studio.Click("ganiLayer");
		_studio.Press(PhysicalKey.A, RawInputModifiers.Control);
		_studio.Type("0");
		Assert.Contains("frame:\n\tdown 0 12,36 1 8,16 2 8,0\n", Text, StringComparison.Ordinal);
		Assert.Contains("frame:\n\tdown 0 12,36 1 8,18 2 8,2\n", Text, StringComparison.Ordinal);
		Assert.Equal(0, Doc.Gani!.Layer);
	}

	[AvaloniaFact]
	public async Task Several_sprites_move_together()
	{
		await OpenAsync();
		Select(1, 0);
		_studio.Click("ganiLayerUp");
		Assert.Contains("frame:\n\tdown 2 8,0 0 12,36 1 8,16\n", Text, StringComparison.Ordinal);
		Assert.Equal([1, 2], View.PieceSelSet.Order());
	}

	[AvaloniaFact]
	public async Task The_layer_of_the_animation_keeps_what_the_arrows_set()
	{
		await OpenAsync();
		Select();
		_studio.Click("ganiLayerUp");
		_studio.Click("ganiLayerUp");
		_studio.Draw();
		Assert.Contains("\nlayer 2\n", Text, StringComparison.Ordinal);
		_studio.Click("ganiLayerDown");
		_studio.Draw();
		Assert.Contains("\nlayer 1\n", Text, StringComparison.Ordinal);
	}

	[AvaloniaFact]
	public async Task Timeline_pictures_are_made_again_only_after_a_change()
	{
		await OpenAsync();
		var (first, second) = (View.Thumbs[(0, 2)].Picture, View.Thumbs[(1, 2)].Picture);
		_studio.Click("gPlay");
		_studio.Draw();
		Assert.Same(first, View.Thumbs[(0, 2)].Picture);
		Doc.Gani!.Frames[0].Dirs[2][1].XOffset += 3;
		_studio.Draw();
		Assert.NotSame(first, View.Thumbs[(0, 2)].Picture);
		Assert.Same(second, View.Thumbs[(1, 2)].Picture);
		Doc.Gani.Sprites[2].Top += 32;
		_studio.Draw();
		Assert.NotSame(second, View.Thumbs[(1, 2)].Picture);
	}

	[AvaloniaFact]
	public async Task Playing_asks_for_a_repaint_only_when_the_next_frame_is_due()
	{
		await OpenAsync();
		var animation = Doc.Gani!;
		Assert.Equal([50, 1, 50, 50], new[] { 0, 49, 50, 100 }.Select(animation.LeftAt));
		View.PlayStart = DateTime.UtcNow.AddMilliseconds(-60);
		View.Playing = true;
		_studio.Draw();
		Assert.False(_studio.LastFrame.InvalidateRequested);
		Assert.InRange(_studio.LastFrame.NextDue!.Value.TotalMilliseconds, 1, 50);
		animation.Smooth = true;
		_studio.Draw();
		Assert.True(_studio.LastFrame.InvalidateRequested);
		(animation.Smooth, animation.Loop) = (false, false);
		View.PlayStart = DateTime.UtcNow.AddSeconds(-1);
		_studio.Draw();
		Assert.Equal((1, null, false), (View.Frame, _studio.LastFrame.NextDue, _studio.LastFrame.InvalidateRequested));
	}

	[AvaloniaFact]
	public async Task The_theme_menu_holds_all_its_entries_and_colors_the_canvas()
	{
		await OpenAsync();
		var green = _studio.Editor.Theme.CanvasVoid;
		_studio.Click("mainToolbar:colorScheme");
		var (menu, last) = (_studio.Rects["popupMenu.menu"], _studio.Rects["menu:Edit Custom CSS..."]);
		Assert.True(last.Max.Y <= menu.Max.Y && last.Min.Y > menu.Min.Y, $"{last} in {menu}");
		_studio.Click("menu:Colorful");
		_studio.Picture("195-theme-menu");
		_studio.Click("menu:Aqua");
		Assert.NotEqual(green, _studio.Editor.Theme.CanvasVoid);
		_studio.Picture("196-aqua-canvas");
		_studio.Click("mainToolbar:colorScheme");
		_studio.Click("menu:Edit Custom CSS...");
		Assert.True(_studio.Rects.ContainsKey("cssDialog"));
	}
}
