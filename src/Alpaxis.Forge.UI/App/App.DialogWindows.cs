using System;
using System.Linq;
using Alpaxis.Forge.Geometry;
using Alpaxis.Forge.UI.Toolkit;

namespace Alpaxis.Forge.UI.App;

public sealed partial class ForgeEditor
{
	/// <summary>A dialog; it has a window of its own where windows can be opened.</summary>
	/// <param name="Title">The title of its window.</param>
	/// <param name="IsOpen">Whether it is open.</param>
	/// <param name="Draw">Draws it in the middle of an area.</param>
	/// <param name="Close">Closes it without keeping anything.</param>
	/// <param name="Tutorial">The tutorial about it.</param>
	private sealed record Dialog(string Title, Func<bool> IsOpen, Action<UiContext, RectI> Draw, Action Close, string Tutorial = "");

	private Dialog[]? _dialogs;

	/// <summary>The dialogs in the order they stack.</summary>
	private Dialog[] Dialogs => _dialogs ??=
	[
		new("About Forge", () => ShowAbout, DrawAbout, () => ShowAbout = false),
		new("Settings", () => ShowSettings, DrawSettings, () => ShowSettings = false, "mcp"),
		new("New File", () => ShowNewFile, DrawNewFile, () => ShowNewFile = false),
		new("Connect to a server", () => ShowSignIn, DrawSignIn, () => ShowSignIn = false),
		new("Open Default", () => ShowDefaults, DrawOpenDefault, () => ShowDefaults = false),
		new("Level Object", () => ShowObject, DrawObjectDialog, () => ShowObject = false),
		new("Script", () => NpcModal is not null, DrawNpcDialog, () => NpcModal = null, "npc"),
		new("Tile Objects", () => _tileDlg != TileDlgNone, DrawTileObjectDialog, () => _tileDlg = TileDlgNone),
		new("Map Gen", () => ShowMapGen, DrawMapGenDialog, () => ShowMapGen = false, "map"),
		new("GameScript Reference", () => _ref.Open, DrawReference, () => _ref.Open = false, "reference"),
		new("Export Animation", () => ShowGaniExport, DrawGaniExport, () => ShowGaniExport = false),
		new("Import Sprites from an Animation", () => ShowGaniImport, DrawGaniImport, () => ShowGaniImport = false),
		new("Workspace Images", () => ShowGaniImages, DrawGaniImages, () => ShowGaniImages = false),
		new("Export Particle Animation", () => ShowParticleExport, DrawParticleExport, () => ShowParticleExport = false),
		new("Screenshot Options", () => _shotOpen, DrawScreenshotDialog, () => _shotOpen = false),
		new("Tilesets", () => _tsDlg is not null, DrawTilesetDialog, () => _tsDlg = null),
		new("Custom CSS", () => _cssEditor is not null, DrawCssDialog, () => _cssEditor = null),
		new("Player Settings", () => ShowPlayer, DrawPlayerSettings, () => ((Player, TerrainPlayer), ShowPlayer) = ((_playerBackup, _terrainBackup), false), "player"),
		new("Name", () => ShowPrompt, DrawPrompt, () => ShowPrompt = false),
		new("Confirm", () => ShowConfirm, DrawConfirm, RefuseConfirm),
		new("An agent asks", () => _questions.Count > 0, DrawToolQuestion, () => { }),
		new("Color", () => _colorDlg is not null, DrawColorDialog, () => _colorDlg = null),
		new("Check for Updates", () => _update is not null, DrawUpdateDialog, () => _update = null),
	];

	/// <summary>Whether the tutorial that is due belongs to the window that is drawn.</summary>
	private bool TutorialIsHere => _view?.Float is Dialog dialog ? dialog.Tutorial != "" && dialog.Tutorial == ToolWindow() : _view is null && (ToolWindow() == "" || !Host.CanOpenWindows);

	/// <summary>Draws the open dialogs, or opens the windows of those that have none yet.</summary>
	private void ShowDialogs(UiContext c, RectI body)
	{
		foreach (var dialog in Dialogs)
			if (!dialog.IsOpen())
				continue;
			else if (!Host.CanOpenWindows)
				dialog.Draw(c, body);
			else if (!_views.Exists(view => ReferenceEquals(view.Float, dialog) && !view.Ends))
				OpenDialog(c, dialog);
	}

	/// <summary>Draws a dialog and returns the place it took.</summary>
	private RectI DrawDialog(UiContext c, Dialog dialog, RectI room)
	{
		var taken = default(RectI);
		_ref.Placed = false;
		c.ShadowTaker = place => taken = taken.Union(place);
		try
		{
			dialog.Draw(c, room);
		}
		finally
		{
			c.ShadowTaker = null;
		}
		return taken;
	}

	private void OpenDialog(UiContext c, Dialog dialog)
	{
		var room = RectI.From(0, 0, Math.Max(_winW, c.Dp(1000)), Math.Max(_winH, c.Dp(720)));
		var (focus, taken) = (c.Frame.Keys.Focus, default(RectI));
		c.WithClip(RectI.From(0, 0, 1, 1), () => taken = DrawDialog(c, dialog, room));
		if (taken.IsEmpty || !dialog.IsOpen())
			return;
		var size = new PointI(taken.Dx, taken.Dy);
		var view = new EditorView(this) { Float = dialog, Home = HomeOf(_view), Room = room.Add(default(PointI) - taken.Min), Extent = size, Keys = c.Frame.Keys.Focus };
		c.Frame.Focus(focus);
		_views.Add(view);
		_front = view;
		var place = PlaceOf(_view) + new PointI((_winW - size.X) / 2, (_winH - size.Y) / 2);
		view.Window = Host.OpenWindow(new WindowContent(view, place, size, () => EndView(view), _ => { }, new PointI(c.Dp(80), c.Dp(40)), _ => { }, true));
		Host.RequestFrame();
	}

	/// <summary>Draws a dialog as all there is in its window, which gets the size of the dialog and is moved by its top.</summary>
	private void DrawDialogWindow(UiContext c, EditorView view, Dialog dialog)
	{
		if (view.Keys is { } keys)
		{
			view.Keys = null;
			c.Frame.Focus(keys);
		}
		var taken = DrawDialog(c, dialog, view.Room);
		if (taken.IsEmpty)
			return;
		if (taken.Min != default)
		{
			view.Room = view.Room.Add(default(PointI) - taken.Min);
			c.Invalidate();
		}
		if (new PointI(taken.Dx, taken.Dy) is var size && size != view.Extent)
		{
			view.Extent = size;
			view.Window?.SetPlace(new RectI(PlaceOf(view), PlaceOf(view) + size));
		}
		var router = c.Frame.Router;
		if (router.PressedThisFrame && router.Buttons == PointerButtons.Primary && router.Position.Y < c.Dp(32) && router.Cursor is PointerCursor.Default or PointerCursor.Move && _front == view && Menu == "" && DropdownId == "")
			view.Window?.BeginMove();
	}

	/// <summary>Closes the windows of dialogs that are no longer open.</summary>
	private void EndDialogs()
	{
		foreach (var view in _views.Where(view => view is { Float: Dialog dialog, Ends: false } && !dialog.IsOpen()).ToList())
		{
			view.Ends = true;
			LeaveDialog(view);
			view.Window?.Close();
			Host.RequestFrame();
		}
	}

	/// <summary>Goes back from a dialog to the one below it, or to the window it was opened from.</summary>
	private void LeaveDialog(EditorView view)
	{
		if (_front == view)
			_front = _views.FindLast(other => other != view && other is { Float: Dialog, Ends: false }) ?? (view.Float is null ? null : HomeOf(view));
	}
}
