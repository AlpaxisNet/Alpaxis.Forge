using Alpaxis.Forge.Geometry;
using Alpaxis.Forge.UI.Toolkit;

namespace Alpaxis.Forge.UI.App;

public sealed partial class ForgeEditor
{
	/// <summary>Draws the dialogs and menus on top of everything.</summary>
	private void DrawOverlays(UiContext c, RectI window)
	{
		if (PlayMode)
			DrawPlayOverlays(c, window);
		if (_shotOpen)
			DrawScreenshotDialog(c, window);
		if (_tileDlg != TileDlgNone)
			DrawTileObjectDialog(c, window);
		DrawDropdownOverlay(c, window);
	}
}
