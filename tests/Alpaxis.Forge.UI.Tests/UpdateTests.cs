using System.Text;
using Alpaxis.Forge.UI.App;
using Avalonia.Headless.XUnit;

namespace Alpaxis.Forge.UI.Tests;

/// <summary>The button that looks for a new version, and its window.</summary>
public sealed class UpdateTests : IDisposable
{
	private readonly MemoryStorage _files = new();
	private readonly Studio _studio;

	public UpdateTests()
	{
		foreach (var (name, text) in new[] { ("yard.apx", "APXLEVEL 1\n"), ("walk.apa", "APXANI 1\nsprite 1 SPRITES 0 0 24 12 shadow\nframe:\n\t1 0 0\nend\n"), ("notes.txt", "one\n") })
			_files.Files["w/" + name] = Encoding.UTF8.GetBytes(text);
		_studio = new Studio(_files);
		_studio.Host.CanCheckForUpdates = true;
		if (_studio.Editor.ShowConfirm)
			_studio.Click("confirm.no");
	}

	public void Dispose() => _studio.Dispose();

	[AvaloniaTheory]
	[InlineData("")]
	[InlineData("yard.apx")]
	[InlineData("walk.apa")]
	[InlineData("notes.txt")]
	public async Task The_button_can_be_clicked_in_every_view_and_window_size(string file)
	{
		if (file == "")
			_studio.Click("mainToolbar:closeAll");
		else
			_studio.Editor.OpenStudioFile("w/" + file);
		await _studio.WaitAsync(() => file == "" ? _studio.Editor.Docs.Count == 0 : _studio.Editor.Docs[_studio.Editor.Active].Title == file, "the view");
		foreach (var explorer in new[] { true, false })
			foreach (var (width, height) in new[] { (1500, 900), (1280, 800), (1165, 700), (1150, 700), (900, 600) })
			{
				_studio.Editor.ShowExplorer = explorer;
				_studio.Resize(width, height);
				_studio.Picture($"340-update-{(file == "" ? "start" : file)}-{width}-{(explorer ? "explorer" : "alone")}");
				var buttons = _studio.Rects.Where(rect => rect.Key.StartsWith("mainToolbar:", StringComparison.Ordinal)).OrderBy(rect => rect.Value.Min.X).ToList();
				Assert.All(buttons.Zip(buttons.Skip(1)), pair => Assert.True(pair.First.Value.Max.X <= pair.Second.Value.Min.X, $"{pair.First.Key} reaches under {pair.Second.Key} at {width} x {height}, explorer {explorer}"));
				var end = buttons.FindIndex(button => button.Key is "mainToolbar:player" or "mainToolbar:movieMode");
				var motion = _studio.Rects["mainToolbar:new"].Dx + 4;
				Assert.True(buttons[^1].Value.Max.X + (end < 0 ? motion : 0) <= _studio.Rects["toolbar"].Max.X, $"{buttons[^1].Key} is cut off at {width} x {height}, explorer {explorer}");
				Assert.True(end < 0 || buttons[end - 1].Value.Max.X + motion <= buttons[end].Value.Min.X, $"no room for Import Motion at {width} x {height}, explorer {explorer}");
				_studio.Click("mainToolbar:update");
				Assert.True(_studio.Rects.ContainsKey("updateClose"), $"the button does nothing at {width} x {height}, explorer {explorer}");
				_studio.Click("updateClose");
			}
	}

	[AvaloniaFact]
	public async Task A_newer_version_is_offered_and_installed()
	{
		_studio.Host.Offer = new UpdateOffer("99.0.0", ["A note"]);
		_studio.Click("mainToolbar:update");
		await _studio.ShownAsync("update.notes");
		_studio.Picture("341-update-offer");
		_studio.Click("updateNow");
		Assert.Equal(1, _studio.Host.Installed);
	}
}
