using System.Text;
using System.Text.Json.Nodes;
using Alpaxis.Forge.Gani;
using Alpaxis.Forge.Geometry;
using Alpaxis.Forge.Storage;
using Alpaxis.Forge.UI.App;
using Avalonia.Headless.XUnit;
using Avalonia.Input;

namespace Alpaxis.Forge.UI.Tests;

public sealed class FrameMarkTests : IDisposable
{
	private const string Slash = "APXANI 1\nloop\nsmooth\nsprite 0 SPRITES at=0,0 size=24,12 name=shadow\nsprite 1 BODY at=0,32 size=32,32 name=body\nframe wait=1:\n\tdown 0 12,36 1 8,16 0 0,0\n\thit body at=8,16 size=32,32\n\tpoint hand down at=20,30\n\tevent step\nend\nframe time=16:\n\tdown 0 20,36 1 8,26\n\thit sword down at=8,40 size=24,12\nend\n";
	private const string Old = "GANI0001\nSPRITE    0 SPRITES            0    0   24   12 shadow\nANI\n   0   1   0\n   0   0   0\n   0   0   0\n   0   0   0\n\nANIEND\n";
	private readonly string _folder = Path.Combine(AppContext.BaseDirectory, "marks-" + Guid.NewGuid().ToString("N"));
	private readonly Studio _studio;

	public FrameMarkTests()
	{
		Directory.CreateDirectory(_folder);
		File.WriteAllText(Path.Combine(_folder, "slash.apa"), Slash);
		File.WriteAllText(Path.Combine(_folder, "old.gani"), Old);
		_studio = new Studio(new FileSystemStorage(), "{\"tutorials\":[\"forge\",\"explorer\",\"server\",\"sync\",\"players\",\"tileset\",\"apx\",\"apm\",\"apa\",\"editor\",\"level\",\"script\",\"gani\",\"mcp\",\"npc\"],\"workingDir\":" + JsonValue.Create(_folder).ToJsonString() + "}");
	}

	public void Dispose()
	{
		_studio.Dispose();
		Directory.Delete(_folder, true);
	}

	private Doc Doc => _studio.Editor.Docs[_studio.Editor.Active];

	private Animation Animation => Doc.Gani!;

	private string Text => Encoding.UTF8.GetString(Animation.Encode());

	private static Animation Read(string text) => Alpaxis.Forge.Gani.Animation.Parse(Encoding.UTF8.GetBytes(text));

	private async Task OpenAsync(string name)
	{
		_studio.Editor.OpenStudioFile(Path.Combine(_folder, name));
		await _studio.WaitAsync(() => Doc.Title == name && Doc.Gani is not null, name);
		_studio.Draw();
	}

	private void Show(string rect)
	{
		Doc.GaniView!.SettingsScroll.Offset = 100000;
		_studio.Draw();
		_studio.Draw();
		Assert.True(_studio.Rects.ContainsKey(rect), rect);
	}

	[AvaloniaFact]
	public void Marks_times_and_smooth_stay_in_the_file()
	{
		var animation = Read(Slash);
		Assert.Equal(Slash, Encoding.UTF8.GetString(animation.Encode()));
		Assert.Equal(Slash, Encoding.UTF8.GetString(animation.Clone().Encode()));
		Assert.Equal([100, 16], animation.Frames.Select(frame => frame.Duration));
		Assert.Equal(["body", "hand", "step"], animation.MarksAt(0, 2).Select(mark => mark.Name));
		Assert.Equal(["body", "step"], animation.MarksAt(0, 1).Select(mark => mark.Name));
	}

	[AvaloniaFact]
	public void An_older_file_names_what_it_loses()
	{
		var animation = Read(Slash);
		Assert.Equal(["the smooth movement", "the hit boxes", "the points", "the events", "frame times that are not a multiple of 50 ms"], animation.Lost("slash.gani"));
		Assert.Empty(animation.Lost("slash.apa"));
		animation.FormatFor("slash.gani");
		Assert.Equal([100, 50], animation.Frames.Select(frame => frame.Duration));
		Assert.False(animation.Smooth || animation.Frames.Exists(frame => frame.Marks.Count > 0));
	}

	[AvaloniaFact]
	public void Sprites_and_points_slide_to_the_next_frame()
	{
		var animation = Read(Slash);
		Assert.Equal([(16, 36), (8, 21), (0, 0)], animation.PiecesAt(0, 2, 0.5).Select(piece => (piece.XOffset, piece.YOffset)));
		Assert.Equal((16, 36), animation.PiecesAt(1, 2, 0.5).Select(piece => (piece.XOffset, piece.YOffset)).First());
		Assert.Equal(new PointI(20, 30), animation.PointAt("HAND", 1, 2));
		Assert.Null(animation.PointAt("hand", 1, 1));
		Assert.Equal((0.5, 0.5, 0.0), (animation.PartAt(50), animation.PartAt(108), animation.PartAt(116)));
		var steps = animation.InSteps(30);
		Assert.Equal((4, 116), (steps.Frames.Count, steps.TotalDuration()));
		Assert.Single(steps.Frames, frame => frame.Marks.Exists(mark => mark.Kind == FrameMarkKind.Event));
		animation.Loop = false;
		Assert.Equal(20, animation.PiecesAt(1, 2, 0.5)[0].XOffset);
		animation.Smooth = false;
		Assert.Equal(12, animation.PiecesAt(0, 2, 0.5)[0].XOffset);
	}

	[AvaloniaFact]
	public async Task Marks_are_added_changed_and_dragged()
	{
		await OpenAsync("slash.apa");
		_studio.Click("ganiFrameCard:1");
		Show("gani.addPoint");
		_studio.Click("gani.addPoint");
		Assert.Contains("\tpoint hand down at=24,24\n", Text, StringComparison.Ordinal);
		Show("gani.mark.x");
		_studio.Click("gani.mark.x");
		_studio.Press(PhysicalKey.A, RawInputModifiers.Control);
		_studio.Type("30");
		Assert.Contains("\tpoint hand down at=30,24\n", Text, StringComparison.Ordinal);
		_studio.Picture("150-frame-marks");
		var canvas = _studio.Rects["gani.canvas"];
		var center = Doc.GaniView!.ViewCenter(canvas, Animation, 2);
		var corner = new Avalonia.Point(center.X + 32, center.Y + 52);
		_studio.Drag(corner, new Avalonia.Point(corner.X + 10, corner.Y + 6));
		Assert.Contains("\thit sword down at=8,40 size=34,18\n", Text, StringComparison.Ordinal);
		_studio.Press(PhysicalKey.Delete);
		Assert.DoesNotContain("hit sword", Text, StringComparison.Ordinal);
		_studio.Press(PhysicalKey.Z, RawInputModifiers.Control);
		_studio.Press(PhysicalKey.Z, RawInputModifiers.Control);
		Assert.Contains("\thit sword down at=8,40 size=24,12\n", Text, StringComparison.Ordinal);
	}

	[AvaloniaFact]
	public async Task A_box_is_copied_to_all_frames()
	{
		await OpenAsync("slash.apa");
		Show("gani.mark:0");
		_studio.Click("gani.mark:0");
		Show("gani.markToAll");
		_studio.Click("gani.markToAll");
		Assert.Equal(2, Text.Split("\thit body at=8,16 size=32,32\n").Length - 1);
	}

	[AvaloniaFact]
	public async Task An_older_animation_offers_the_conversion()
	{
		await OpenAsync("old.gani");
		Show("gani.marksNeedOwn");
		Assert.False(_studio.Rects.ContainsKey("gani.addHit"));
		_studio.Picture("151-marks-need-apa");
		_studio.Click("gSmooth");
		Assert.False(Animation.Smooth);
	}
}
