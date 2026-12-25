using Avalonia;
using Avalonia.Headless.XUnit;

namespace Alpaxis.Forge.UI.Tests;

public sealed class SettingsWindowTests : IDisposable
{
	private readonly Studio _studio = new();

	public void Dispose() => _studio.Dispose();

	[AvaloniaFact]
	public void The_settings_window_is_dragged_by_its_title_and_stays_inside()
	{
		if (_studio.Rects.ContainsKey("confirm.no"))
			_studio.Click("confirm.no");
		_studio.Editor.ShowSettings = true;
		_studio.Draw();
		var before = _studio.Rects["settings.box"];
		_studio.Picture("212-settings-shadow");
		void Move(int right, int down)
		{
			var title = _studio.Rects["settings.title"];
			var from = new Point(title.Min.X + 60, title.Min.Y + 12);
			_studio.Drag(from, from + new Point(right, down));
		}
		Move(-70, 25);
		var after = _studio.Rects["settings.box"];
		Assert.Equal((before.Min.X - 70, before.Min.Y + 25, before.Dx, before.Dy), (after.Min.X, after.Min.Y, after.Dx, after.Dy));
		Move(-3000, 0);
		Assert.InRange(_studio.Rects["settings.box"].Min.X, 0, 4);
		_studio.Click("settings.tab:Script");
		_studio.Click("settingsCancel");
		Assert.False(_studio.Editor.ShowSettings);
		_studio.Editor.ShowSettings = true;
		_studio.Draw();
		Assert.InRange(_studio.Rects["settings.box"].Min.X, 0, 4);
	}
}
