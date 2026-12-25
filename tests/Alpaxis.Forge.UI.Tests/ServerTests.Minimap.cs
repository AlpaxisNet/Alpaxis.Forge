using Alpaxis.Forge.Geometry;
using Avalonia;
using Avalonia.Headless.XUnit;

namespace Alpaxis.Forge.UI.Tests;

public sealed partial class ServerTests
{
	private static readonly string Long = string.Concat(Enumerable.Range(0, 150).Select(number => $"function onAction{number}() {{\n  this.count = {number};\n  // note\n}}\n")) + "temp.x = (5;\n";

	private RectI Minimap => _studio.Rects[Script.Window + "minimap"];

	[AvaloniaFact]
	public async Task The_minimap_scrolls_a_script_and_goes_to_its_mistakes()
	{
		File.WriteAllText(OptionFile, "minimap=true\r\n");
		await OpenWeaponAsync("-Shop", Long);
		var editor = Script.Editor;
		_studio.Draw();
		var map = Minimap;
		Assert.Equal(map.Min.Y, editor.MapView.Min.Y);
		Assert.InRange(editor.MapView.Dy, 8, map.Dy / 2);
		_studio.Wheel(Script.Window + "minimap", 3);
		_studio.Draw();
		Assert.InRange(editor.ScrollY, 1, editor.ScrollRoom - 1);
		_studio.Drag(new Point(map.Min.X + 40, map.Min.Y + 200), new Point(map.Min.X + 40, map.Max.Y - 2));
		_studio.Draw();
		Assert.Equal(editor.ScrollRoom, editor.ScrollY);
		Assert.Equal(map.Max.Y, editor.MapView.Max.Y);
		_studio.Drag(new Point(map.Min.X + 40, map.Max.Y - 20), new Point(map.Min.X + 40, map.Min.Y + 1));
		_studio.Draw();
		Assert.Equal(0, editor.ScrollY);
		editor.Editor.SetCaret(0, false);
		_studio.Type(" ");
		await _studio.WaitAsync(() => editor.Marks.Count > 0, "the check");
		_studio.Picture("247-minimap");
		_studio.Click("minimap.mark0");
		_studio.Draw();
		Assert.Equal(600, editor.Editor.LineOf(editor.Editor.Caret));
		Assert.InRange(editor.ScrollY, 1, editor.ScrollRoom);
		_studio.Picture("248-minimap-mistake");
	}

	[AvaloniaFact]
	public async Task Scripts_have_no_minimap_unless_it_is_switched_on()
	{
		await OpenWeaponAsync("-Shop", Long);
		_studio.Draw();
		Assert.False(_studio.Rects.ContainsKey(Script.Window + "minimap"));
	}
}
