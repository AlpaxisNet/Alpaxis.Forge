using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Alpaxis.Forge.Editing;
using Alpaxis.Forge.Formats;
using Alpaxis.Forge.Geometry;
using Alpaxis.Forge.Levels;
using Alpaxis.Forge.Text;
using Alpaxis.Forge.Theme;
using Alpaxis.Forge.UI.Toolkit;

namespace Alpaxis.Forge.UI.App;

public sealed partial class ForgeEditor
{
	private const double FadeSeconds = 0.25;
	private readonly Dictionary<int, double> _layerFades = [];
	private DateTime _layerFadesAt;
	private (LevelDocument? Level, int Layer) _lookShown;

	/// <summary>Draws the name and the look of the chosen layer at the bottom of the layers panel.</summary>
	/// <returns>The area that is left for the list.</returns>
	private RectI DrawLayerLook(UiContext c, RectI r, LevelDocument level)
	{
		var layer = level.Layer;
		if (layer < 0 || layer >= level.Level.Layers.Count)
			return r;
		if (_lookShown != (level, layer))
		{
			(_lookShown, _settingsEdited) = ((level, layer), "");
			_levelFields.Clear();
		}
		var rowHeight = c.Dp(29);
		var rows = level.AnyOwn ? layer == 0 ? 4 : 6 : 1;
		var panel = RectI.From(r.Min.X, Math.Max(r.Min.Y, r.Max.Y - rows * rowHeight - c.Dp(9)), r.Max.X, r.Max.Y);
		c.MarkRect("look.panel", panel);
		c.Fill(panel, c.Th.PanelHeader);
		c.Fill(RectI.From(panel.Min.X, panel.Min.Y, panel.Max.X, panel.Min.Y + 1), c.Th.Border);
		var y = panel.Min.Y + c.Dp(7);
		RectI Row(string label)
		{
			var row = RectI.From(panel.Min.X + c.Dp(8), y, panel.Max.X - c.Dp(8), y + c.Dp(24));
			y += rowHeight;
			if (label == "")
				return row;
			c.TextMid(row, label, c.Metrics.BodySize, c.Th.Text, TextAlign.Start);
			return RectI.From(row.Min.X + c.Dp(60), row.Min.Y, row.Max.X, row.Max.Y);
		}
		var left = RectI.From(r.Min.X, r.Min.Y, r.Max.X, panel.Min.Y);
		if (!level.AnyOwn)
		{
			DrawNeedsOwn(c, "look.needsOwn", Row(""), ApxFormat.Extension);
			return left;
		}
		var look = level.LookOf(layer);
		void Change(string key, Func<LayerLook, LayerLook> change)
		{
			if (change(look) != look)
				ChangeSettings(level, key, () => level.SetLook(layer, change));
		}
		LevelField(c, "look.name", Row("Name"), look.Name, "Layer " + layer.ToString(CultureInfo.InvariantCulture), text => () => Change("look.name", old => old with { Name = text.Trim() }));
		LevelField(c, "look.opacity", Row("Opacity"), GoNumber.FormatPlain(look.Opacity), "0 to 1", text => double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var number) && number is >= 0 and <= 1 ? () => Change("look.opacity", old => old with { Opacity = number }) : null);
		var extra = level.ExtraOf(layer);
		List<string> tilesets = ["as the level", .. TilesetNames()];
		DropdownButton(c, "look.tileset", Row("Tileset"), extra?.Name ?? tilesets[0], tilesets, extra is null ? 0 : tilesets.IndexOf(extra.Name), at => ChangeLayerTileset(level, layer, at == 0 ? "" : tilesets[at], extra?.Type ?? level.TilesetType));
		var tint = Row("Tint");
		var swatch = RectI.From(tint.Min.X, tint.Min.Y, tint.Min.X + c.Dp(46), tint.Max.Y);
		var color = new Rgba(Channel(look.Red), Channel(look.Green), Channel(look.Blue));
		c.MarkRect("look.tint", swatch);
		c.Fill(swatch, color);
		c.Stroke(swatch, 1, c.Th.BorderHover);
		if (Area("look.tint").Update(c.Frame, swatch, PointerCursor.Pointer).Clicked)
			OpenColorDialog("Tint of the Layer", color, picked => Change("look.tint" + picked.ToString(), old => old with { Red = Part(picked.R), Green = Part(picked.G), Blue = Part(picked.B) }));
		if (color != new Rgba(255, 255, 255))
			DrawButtons(c, RectI.From(swatch.Max.X + c.Dp(6), tint.Min.Y, tint.Max.X, tint.Max.Y), ("look.noTint", "No Tint", "", () => Change("look.noTint", old => old with { Red = 1, Green = 1, Blue = 1 })));
		if (layer == 0)
			return left;
		var above = c.Checkbox(Bs("look.above"), Row(""), "Drawn above players (play mode)", look.Above);
		if (above != look.Above)
			Change("look.above" + above.ToString(), old => old with { Above = above, Fade = above && old.Fade });
		var fade = c.Checkbox(Bs("look.fade"), Row(""), "Fades out over the player", look.Fade);
		if (fade != look.Fade)
			Change("look.fade" + fade.ToString(), old => old with { Fade = fade, Above = fade || old.Above });
		return left;
	}

	private static byte Channel(double part) => (byte)Math.Round(part * 255);

	private static double Part(byte channel) => Math.Round(channel / 255.0, 2);

	/// <summary>Names a layer, and says in a second line what is special about it.</summary>
	private static (string Name, string About) LayerLabel(LevelDocument level, int layer)
	{
		var number = layer.ToString(CultureInfo.InvariantCulture);
		var look = level.LookOf(layer);
		return (look.Name == "" ? "Layer " + number : number + " " + look.Name, string.Join(", ", new[] { look.Fade ? "above, fades" : look.Above ? "above" : "", look.Opacity < 1 ? GoNumber.FormatPlain(Math.Round(look.Opacity * 100)) + "%" : "", (look.Red, look.Green, look.Blue) == (1, 1, 1) ? "" : "tinted", level.ExtraOf(layer)?.Name ?? "" }.Where(word => word != "")));
	}

	/// <summary>How solid a layer above the player is drawn while playing.</summary>
	/// <param name="layer">The layer.</param>
	/// <returns>From 0 (faded out) to 1.</returns>
	public double LayerSolid(int layer) => _layerFades.GetValueOrDefault(layer, 1);

	/// <summary>Fades the layers above the player in and out while playing.</summary>
	private void StepLayerFades(UiContext c, LevelDocument level)
	{
		var step = Math.Clamp((c.Frame.Now - _layerFadesAt).TotalSeconds, 0, 0.1) / FadeSeconds;
		_layerFadesAt = c.Frame.Now;
		var (x, y) = ((int)Math.Floor(PlayX / 16), (int)Math.Floor((PlayY + PlayFeet) / 16));
		for (var layer = 1; layer < level.Level.Layers.Count; layer++)
		{
			var hides = level.LookAt(layer, x, y) is { Above: true, Fade: true } && level.Level.GetTile(layer, x, y) >= 0;
			var now = _layerFades.GetValueOrDefault(layer, 1);
			var next = Math.Clamp(now + (hides ? -step : step), 0, 1);
			_layerFades[layer] = next;
			if (next != now)
				Host.RequestFrame();
		}
	}
}
