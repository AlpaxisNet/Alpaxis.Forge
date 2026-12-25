using Alpaxis.Forge.Geometry;
using Alpaxis.Forge.UI.App;
using Avalonia.Headless.XUnit;

namespace Alpaxis.Forge.UI.Tests;

/// <summary>The shadow that sets dialogs and menus apart from what lies under them.</summary>
public sealed class ShadowTests : IDisposable
{
	private readonly Studio _studio = new();

	public ShadowTests()
	{
		if (_studio.Editor.ShowConfirm)
			_studio.Click("confirm.no");
	}

	public void Dispose() => _studio.Dispose();

	private static readonly Dictionary<string, Action<ForgeEditor, bool>> Dialogs = new()
	{
		["about.box"] = (editor, on) => editor.ShowAbout = on, ["backup"] = (editor, on) => editor.ShowBackup = on, ["convert"] = (editor, on) => editor.ShowConvert = on,
		["mcp.dialog"] = (editor, on) => editor.McpOpen = on, ["mapgen.dialog"] = (editor, on) => editor.ShowMapGen = on, ["ganiImportDialog"] = (editor, on) => editor.ShowGaniImport = on,
		["ganiImagesDialog"] = (editor, on) => editor.ShowGaniImages = on, ["settings.box"] = (editor, on) => editor.ShowSettings = on,
	};

	public static TheoryData<string> Boxes => [.. Dialogs.Keys];

	[AvaloniaTheory]
	[MemberData(nameof(Boxes))]
	public void A_dialog_casts_a_shadow(string box)
	{
		Dialogs[box](_studio.Editor, true);
		_studio.Draw();
		_studio.Picture("350-shadow-" + box);
		var place = _studio.Rects[box];
		RectI[] sides = [RectI.From(place.Min.X + 20, place.Max.Y + 2, place.Max.X - 20, place.Max.Y + 6), RectI.From(place.Max.X + 2, place.Min.Y + 40, place.Max.X + 6, place.Max.Y - 40), RectI.From(place.Min.X - 6, place.Min.Y + 40, place.Min.X - 2, place.Max.Y - 40)];
		var with = sides.Select(_studio.Light).ToList();
		Dialogs[box](_studio.Editor, false);
		Assert.All(sides.Zip(with), side => Assert.True(side.Second < _studio.Light(side.First) * 0.9, $"{box}: {side.Second} at {side.First}"));
	}

	[AvaloniaFact]
	public void A_menu_casts_a_shadow()
	{
		_studio.Click("mainToolbar:convert");
		var place = _studio.Rects["popupMenu.menu"];
		_studio.Picture("351-shadow-menu");
		var below = RectI.From(place.Min.X + 10, place.Max.Y + 1, place.Max.X - 10, place.Max.Y + 4);
		var with = _studio.Light(below);
		_studio.Editor.Menu = "";
		Assert.True(with < _studio.Light(below) * 0.95, $"{with}");
	}
}
