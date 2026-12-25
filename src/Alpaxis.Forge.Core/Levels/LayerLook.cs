using System;
using System.Globalization;
using System.Text;
using Alpaxis.Forge.Formats;
using Alpaxis.Forge.Text;

namespace Alpaxis.Forge.Levels;

/// <summary>The name of a layer and how it is drawn; only the Alpaxis format holds this.</summary>
public sealed record LayerLook
{
	/// <summary>A layer without a name that is drawn as it is.</summary>
	public static LayerLook Plain { get; } = new();

	/// <summary>The name; empty for none.</summary>
	public string Name { get; init; } = "";

	/// <summary>Whether the layer is drawn above players and NPCs.</summary>
	public bool Above { get; init; }

	/// <summary>Whether the layer fades out while the player stands under one of its tiles.</summary>
	public bool Fade { get; init; }

	/// <summary>How solid the layer is, from 0 (not to be seen) to 1.</summary>
	public double Opacity { get; init; } = 1;

	/// <summary>What the red of the tiles is multiplied with, from 0 to 1.</summary>
	public double Red { get; init; } = 1;

	/// <summary>What the green of the tiles is multiplied with, from 0 to 1.</summary>
	public double Green { get; init; } = 1;

	/// <summary>What the blue of the tiles is multiplied with, from 0 to 1.</summary>
	public double Blue { get; init; } = 1;

	/// <summary>The number of the tileset the layer uses; 0 for the first one of the level.</summary>
	public int Tileset { get; init; }

	/// <summary>Whether nothing differs from a layer of the older formats.</summary>
	public bool IsPlain => this == Plain;

	/// <summary>Whether the tiles are drawn in other colors than those of the tileset.</summary>
	public bool Tints => (Opacity, Red, Green, Blue) != (1, 1, 1, 1);

	/// <summary>Reads the values of a layer; what cannot be read counts as left out.</summary>
	/// <param name="element">The element.</param>
	/// <returns>The look.</returns>
	internal static LayerLook Read(ApxElement element)
	{
		static double? Part(string text) => double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var number) && number is >= 0 and <= 1 ? number : null;
		var look = new LayerLook { Name = element.Text("name"), Above = element.Text("above") == "yes", Fade = element.Text("fade") == "yes", Opacity = Part(element.Text("opacity")) ?? 1, Tileset = Math.Max(0, element.Whole("tileset")) };
		return element.Text("color").Split(',') is [var red, var green, var blue] && (Part(red), Part(green), Part(blue)) is ({ } r, { } g, { } b) ? look with { Red = r, Green = g, Blue = b } : look;
	}

	/// <summary>Writes the values that are not the usual ones.</summary>
	/// <param name="text">The text to write to.</param>
	/// <returns>The same text.</returns>
	internal StringBuilder Write(StringBuilder text) => text.Named("name", Name, "").Named("tileset", Tileset, 0).Named("above", Above ? "yes" : "no", "no").Named("opacity", Opacity, 1).Named("color", string.Join(',', GoNumber.FormatPlain(Red), GoNumber.FormatPlain(Green), GoNumber.FormatPlain(Blue)), "1,1,1").Named("fade", Fade ? "yes" : "no", "no");
}
