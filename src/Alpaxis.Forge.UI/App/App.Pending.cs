using System;
using System.Collections.Generic;
using Alpaxis.Forge.Geometry;
using Alpaxis.Forge.Theme;
using Alpaxis.Forge.UI.Toolkit;

namespace Alpaxis.Forge.UI.App;

public sealed partial class ForgeEditor
{
	partial void DrawLevel(UiContext c, RectI r);

	partial void DrawGani(UiContext c, RectI r);

	partial void DrawScript(UiContext c, RectI r);

	partial void DrawPlay(UiContext c, RectI r);

	partial void DrawParticle(UiContext c, RectI r);

	partial void DrawLevelGen(UiContext c, RectI r);

	partial void DrawGmapGen(UiContext c, RectI r);

	partial void DrawSetshape(UiContext c, RectI r);

	partial void DrawBeautify(UiContext c, RectI r);

	partial void DrawOverlays(UiContext c, RectI window);

	partial void SyncDocTitles();

	partial void OpenNativeFile();

	partial void SaveActive();

	partial void SaveAsActive();

	partial void SaveAll();

	partial void ChooseWorkingDirectory();

	partial void OpenColorDialog(string title, Rgba color, Action<Rgba> apply);

	partial void SaveSettings();

	partial void CheckUpdate(bool manual, TimeSpan delay);

	partial void OpenGaniExport();

	partial void TogglePlay();

	partial void OpenPlayerSettings();

	partial void GaniMoviePrompt(Doc doc);

	partial void ResetGani(Doc doc);

	partial void OpenReference();

	private static List<UtilityButton> McpButtons() => [];
}
