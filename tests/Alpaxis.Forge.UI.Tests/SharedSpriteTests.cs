using System.Text;
using System.Text.Json.Nodes;
using Alpaxis.Forge.Gani;
using Alpaxis.Forge.Storage;
using Avalonia.Headless.XUnit;
using Avalonia.Input;

namespace Alpaxis.Forge.UI.Tests;

public sealed class SharedSpriteTests : IDisposable
{
	private const string Walk = "APXANI 1\nuse deeper.apa\nsprite 0 SPRITES at=0,0 size=24,12 name=shadow\nsprite 1 BODY at=0,{0} size=32,32 name=body\nsprite 2 HEAD at=0,0 size=32,32 name=head\nattach 1 2 at=0,-16\nframe:\n\tup 0 0,0\nend\n";
	private const string Run = "APXANI 1\nuse walk.apa\nsprite 2 HEAD at=0,64 size=32,32 name=\"own head\"\nframe:\n\tup 0 12,36 1 8,16\n\tleft 0 12,36 1 8,16\n\tdown 0 12,36 1 8,16\n\tright 0 12,36 1 8,16\nend\n";
	private const string Old = "GANI0001\nSPRITE    0 SPRITES            0    0   24   12 shadow\nANI\n   0   1   0\n   0   0   0\n   0   0   0\n   0   0   0\n\nANIEND\n";
	private readonly string _folder = Path.Combine(AppContext.BaseDirectory, "shared-" + Guid.NewGuid().ToString("N"));
	private readonly Studio _studio;

	public SharedSpriteTests()
	{
		Directory.CreateDirectory(_folder);
		Write("walk.apa", Walk.Replace("{0}", "32", StringComparison.Ordinal));
		Write("deeper.apa", "APXANI 1\nsprite 9 SPRITES at=0,0 size=8,8\nframe:\n\tup 9 0,0\nend\n");
		Write("run.apa", Run);
		Write("old.gani", Old);
		_studio = new Studio(new FileSystemStorage(), "{\"tutorials\":[\"forge\",\"explorer\",\"server\",\"sync\",\"players\",\"tileset\",\"apx\",\"apm\",\"apa\",\"editor\",\"level\",\"script\",\"gani\",\"mcp\",\"npc\"],\"workingDir\":" + JsonValue.Create(_folder).ToJsonString() + "}");
	}

	public void Dispose()
	{
		_studio.Dispose();
		Directory.Delete(_folder, true);
	}

	private string In(string name) => Path.Combine(_folder, name);

	private void Write(string name, string text) => File.WriteAllText(In(name), text, Encoding.Latin1);

	private Alpaxis.Forge.UI.App.Doc Doc => _studio.Editor.Docs[_studio.Editor.Active];

	private Animation Animation => Doc.Gani!;

	private async Task OpenAsync(string name)
	{
		_studio.Editor.OpenStudioFile(In(name));
		await _studio.WaitAsync(() => Doc.Title == name && Animation.Uses.Count == Animation.Sprites.Values.Select(sprite => sprite.From).Where(from => from != "").Distinct().Count(), name);
	}

	private static Animation Shared(string text, params (string Name, string Text)[] files)
	{
		var animation = Alpaxis.Forge.Gani.Animation.Parse(Encoding.UTF8.GetBytes(text));
		animation.Share(name => files.FirstOrDefault(file => file.Name == name).Text is { } found ? Encoding.UTF8.GetBytes(found) : null);
		return animation;
	}

	[AvaloniaFact]
	public void Own_sprites_win_and_only_one_step_is_followed()
	{
		var animation = Shared(Run, ("walk.apa", Walk.Replace("{0}", "32", StringComparison.Ordinal)), ("deeper.apa", "APXANI 1\nsprite 9 SPRITES at=0,0 size=8,8\n"));
		Assert.Equal([2, 0, 1], animation.Order);
		Assert.Equal(("", 64, "walk.apa"), (animation.Sprites[2].From, animation.Sprites[2].Top, animation.Sprites[1].From));
		Assert.Empty(animation.UseProblems);
		Assert.Equal(Run, Encoding.UTF8.GetString(animation.Encode()));
		Assert.Equal(Run, Encoding.UTF8.GetString(animation.Clone().Encode()));
	}

	[AvaloniaFact]
	public void The_first_file_with_a_number_counts_and_problems_are_named()
	{
		var animation = Shared("APXANI 1\nuse a.apa\nuse b.apa\nuse old.gani\nuse gone.apa\nuse broken.apa\n", ("a.apa", "APXANI 1\nsprite 1 BODY at=0,1 size=8,8\n"), ("b.apa", "APXANI 1\nsprite 1 BODY at=0,2 size=8,8\nsprite 3 BODY at=0,3 size=8,8\n"), ("broken.apa", "APXANI 9\n"));
		Assert.Equal([(1, "a.apa", 1), (3, "b.apa", 3)], animation.Order.Select(index => (index, animation.Sprites[index].From, animation.Sprites[index].Top)));
		Assert.Equal(["old.gani: only sprites of an .apa can be shared", "gone.apa was not found", "broken.apa: APXANI 9 was made by a newer version of the program"], animation.UseProblems);
		Assert.Single(animation.Lost("b.gani"));
		Assert.Empty(animation.Lost("b.apa"));
	}

	[AvaloniaFact]
	public void An_older_file_gets_copies_of_the_shared_sprites()
	{
		var animation = Shared(Run, ("walk.apa", Walk.Replace("{0}", "32", StringComparison.Ordinal)));
		Assert.Empty(animation.Lost("run.gani"));
		animation.FormatFor("run.gani");
		var old = Alpaxis.Forge.Gani.Animation.Parse(animation.Encode());
		Assert.Equal([0, 1, 2], old.Sprites.Keys.Order());
		Assert.Empty(old.Uses);
		Assert.All(old.Sprites.Values, sprite => Assert.Equal("", sprite.From));
		Assert.Single(old.Sprites[1].Attached);
	}

	[AvaloniaFact]
	public async Task Shared_sprites_are_shown_and_made_own_ones()
	{
		await OpenAsync("run.apa");
		_studio.Click("gani.sprite:1");
		_studio.Picture("90-shared-sprite");
		Assert.True(_studio.Rects.ContainsKey("gani.sharedFrom"));
		Assert.False(_studio.Rects.ContainsKey("gani.spriteInput:comment"));
		_studio.Click("gani.makeOwn");
		Assert.True(_studio.Rects.ContainsKey("gani.spriteInput:comment"));
		Assert.Contains("sprite 1 BODY at=0,32 size=32,32 name=body\n", Encoding.UTF8.GetString(Animation.Encode()), StringComparison.Ordinal);
		_studio.Press(PhysicalKey.Z, RawInputModifiers.Control);
		Assert.Equal("walk.apa", Animation.Sprites[1].From);
	}

	[AvaloniaFact]
	public async Task The_field_takes_files_and_names_what_is_wrong()
	{
		await OpenAsync("run.apa");
		_studio.Click("gani.uses");
		_studio.Press(PhysicalKey.A, RawInputModifiers.Control);
		_studio.Type("walk.apa, deeper.apa");
		await _studio.WaitAsync(() => Animation.Sprites.ContainsKey(9), "the second file");
		Assert.Equal(["walk.apa", "deeper.apa"], Animation.Uses);
		_studio.Type(", old.gani");
		await _studio.ShownAsync("gani.usesProblem");
		_studio.Picture("91-shared-problem");
		Assert.Contains("use deeper.apa\n", Encoding.UTF8.GetString(Animation.Encode()), StringComparison.Ordinal);
	}

	[AvaloniaFact]
	public async Task A_change_of_the_shared_file_is_shown_at_once()
	{
		await OpenAsync("run.apa");
		for (var end = DateTime.UtcNow.AddSeconds(1.2); DateTime.UtcNow < end; await Task.Delay(50))
			_studio.Draw();
		Write("walk.apa", Walk.Replace("{0}", "128", StringComparison.Ordinal));
		await _studio.WaitAsync(() => Animation.Sprites[1].Top == 128, "the changed sprite");
		Assert.False(Doc.GaniDirty);
	}

	[AvaloniaFact]
	public async Task An_older_animation_offers_the_conversion_instead()
	{
		await OpenAsync("old.gani");
		Assert.False(_studio.Rects.ContainsKey("gani.uses"));
		_studio.Picture("92-shared-needs-apa");
		_studio.Click("gani.needsOwn.convert");
		await _studio.WaitAsync(() => File.Exists(In("old.apa")), "the converted animation");
		_studio.Draw();
		Assert.True(_studio.Rects.ContainsKey("gani.uses"));
	}
}
