using System;
using System.Collections.Generic;
using Alpaxis.Forge.Geometry;
using Alpaxis.Forge.Theme;
using Alpaxis.Forge.UI.Toolkit;

namespace Alpaxis.Forge.UI.App;

public sealed partial class ForgeEditor
{
	private bool AnyModal() => ShowNewFile || ShowDefaults || ShowSettings || ShowAbout || ShowGmap || ShowGaniExport || UpdateOpen;

	partial void ExportNpc();

	partial void ExportScreenshot();

	partial void OpenTilesetOrderDialog(Alpaxis.Forge.Editing.LevelDocument level);

	partial void RefreshTileset(Alpaxis.Forge.Editing.LevelDocument level);

	partial void AddTilesetFile(Alpaxis.Forge.Editing.LevelDocument level, string name, byte[] content);

	partial void DeleteTileset(Alpaxis.Forge.Editing.LevelDocument level);

	partial void OpenTileDefinitions(Alpaxis.Forge.Editing.LevelDocument level);

	partial void DrawTileObjectsPanel(UiContext c, RectI r, Alpaxis.Forge.Editing.LevelDocument level);

	partial void DrawBuiltInPanel(UiContext c, RectI r, Alpaxis.Forge.Editing.LevelDocument level);

	partial void DrawLayersPanel(UiContext c, RectI r, Alpaxis.Forge.Editing.LevelDocument level);

	private bool LinkPickDragging => false;

	private bool LinkPickOwnedBy(int document) => false;

	private bool RightPressLevel(Alpaxis.Forge.Editing.LevelDocument level, RectI canvas, ClickInfo info) => false;

	partial void HandleLinkPickCanvas(Alpaxis.Forge.Editing.LevelDocument level, RectI canvas, ClickInfo info);

	partial void DrawLinkDrag(UiContext c, RectI canvas, Alpaxis.Forge.Editing.LevelDocument level);

	partial void TerrainInput(Alpaxis.Forge.Editing.LevelDocument level, ClickInfo info);

	partial void DrawTerrainControls(UiContext c, RectI canvas, Alpaxis.Forge.Editing.LevelDocument level);

	partial void StepPlay(UiContext c, Alpaxis.Forge.Editing.LevelDocument level);

	partial void DrawPlayPlayer(UiContext c, RectI canvas, Alpaxis.Forge.Editing.LevelDocument level, double zoom);

	partial void DrawPlayEffects(UiContext c, RectI canvas, Alpaxis.Forge.Editing.LevelDocument level, double zoom);

	partial void DrawPlayStatus(UiContext c, RectI canvas, Alpaxis.Forge.Editing.LevelDocument level, double zoom);

	partial void OpenNpcEditor(Doc doc, int index);

	partial void OpenObjectEditor(Alpaxis.Forge.Editing.LevelDocument level, int tileX, int tileY);

	partial void OpenObjectEditorAt(Alpaxis.Forge.Editing.LevelDocument level, int index);

	private bool OpenNpcScriptAt(Alpaxis.Forge.Editing.LevelDocument level, int tileX, int tileY) => false;

	/// <summary>The x position of the player in play mode.</summary>
	public double PlayX { get; set; }

	/// <summary>The y position of the player in play mode.</summary>
	public double PlayY { get; set; }

	partial void DrawGani(UiContext c, RectI r);

	partial void DrawScript(UiContext c, RectI r);

	partial void DrawPlay(UiContext c, RectI r);

	partial void DrawParticle(UiContext c, RectI r);

	partial void DrawLevelGen(UiContext c, RectI r);

	partial void DrawGmapGen(UiContext c, RectI r);

	partial void DrawSetshape(UiContext c, RectI r);

	partial void DrawBeautify(UiContext c, RectI r);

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
