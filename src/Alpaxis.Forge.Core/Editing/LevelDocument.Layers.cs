using System;
using System.Collections.Generic;
using System.Linq;
using Alpaxis.Forge.Geometry;
using Alpaxis.Forge.Imaging;
using Alpaxis.Forge.Levels;

namespace Alpaxis.Forge.Editing;

public sealed partial class LevelDocument
{
	/// <summary>A picture of all layers.</summary>
	public const int EveryLayer = -1;

	/// <summary>A picture of the layers that players walk over.</summary>
	public const int BelowPlayers = 0;

	private const int TintedSheets = 12;
	private readonly Dictionary<(PixelImage Picture, int Detail, double Opacity, double Red, double Green, double Blue), PixelImage> _tinted = [];

	/// <summary>How a layer looks at a tile; on a map the level there decides.</summary>
	/// <param name="layer">The layer.</param>
	/// <param name="x">The tile, horizontally.</param>
	/// <param name="y">The tile, vertically.</param>
	/// <returns>The look; the plain one where there is no such layer.</returns>
	public LayerLook LookAt(int layer, double x, double y) => LookIn(GMap is null ? Level : MemberAt(x, y) is >= 0 and var index ? Members[index].Level : null, layer);

	/// <summary>How a layer looks; on a map as in the first level that gives it a look.</summary>
	/// <param name="layer">The layer.</param>
	/// <returns>The look.</returns>
	public LayerLook LookOf(int layer) => GMap is null ? LookIn(Level, layer) : Members.Select(member => LookIn(member.Level, layer)).FirstOrDefault(look => !look.IsPlain, LayerLook.Plain);

	/// <summary>Whether a layer lies above players anywhere. The ground never does.</summary>
	/// <param name="layer">The layer.</param>
	/// <returns>True when it does.</returns>
	public bool AnyAbove(int layer) => layer > 0 && (GMap is null ? LookIn(Level, layer).Above : Members.Exists(member => LookIn(member.Level, layer).Above));

	/// <summary>Whether a layer is part of a picture.</summary>
	/// <param name="layer">The layer.</param>
	/// <param name="look">Its look there.</param>
	/// <param name="pass">What the picture shows: every layer, what lies below players, or the number of one layer above them.</param>
	/// <returns>True when it is drawn.</returns>
	public bool Draws(int layer, LayerLook look, int pass) => (layer >= Visible.Length || Visible[layer]) && (pass == EveryLayer || pass == (look.Above && layer > 0 ? layer : BelowPlayers));

	/// <summary>Changes the look of a layer; on a map in every level that can hold it.</summary>
	/// <param name="layer">The layer.</param>
	/// <param name="change">Makes the new look out of the old one.</param>
	public void SetLook(int layer, Func<LayerLook, LayerLook> change)
	{
		foreach (var level in Layered().Where(level => level.Own))
		{
			level.EnsureLayer(layer);
			var look = level.Layers[layer].Look;
			level.Layers[layer].Look = change(look) with { Tileset = look.Tileset };
		}
		Dirty = true;
		Touch();
	}

	/// <summary>Exchanges two layers with their looks.</summary>
	/// <param name="layer">A layer.</param>
	/// <param name="other">The other one.</param>
	public void SwapLayers(int layer, int other)
	{
		foreach (var level in Layered())
		{
			level.EnsureLayer(Math.Max(layer, other));
			(level.Layers[layer], level.Layers[other]) = (level.Layers[other], level.Layers[layer]);
		}
	}

	/// <summary>Moves a layer with its look; the layers between move by one.</summary>
	/// <param name="layer">The layer.</param>
	/// <param name="to">Its new number.</param>
	public void MoveLayer(int layer, int to)
	{
		foreach (var level in Layered())
		{
			level.EnsureLayer(Math.Max(layer, to));
			var moved = level.Layers[layer];
			level.Layers.RemoveAt(layer);
			level.Layers.Insert(to, moved);
		}
	}

	/// <summary>Removes a layer with its look.</summary>
	/// <param name="layer">The layer.</param>
	public void RemoveLayer(int layer)
	{
		foreach (var level in Layered().Where(level => layer < level.Layers.Count))
			level.Layers.RemoveAt(layer);
	}

	/// <summary>The level itself and, on a map, the levels the looks belong to.</summary>
	private IEnumerable<Level> Layered() => GMap is null ? [Level] : [Level, .. Members.Where(member => member.Level is not null).Select(member => member.Level!)];

	private static LayerLook LookIn(Level? level, int layer) => level is { Own: true } && layer >= 0 && layer < level.Layers.Count ? level.Layers[layer].Look : LayerLook.Plain;

	/// <summary>The tileset in the colors of a layer, shrunk by a detail factor.</summary>
	/// <param name="detail">The factor.</param>
	/// <param name="look">The look of the layer.</param>
	/// <param name="picture">The picture of the tileset.</param>
	/// <returns>The picture.</returns>
	public PixelImage TileSheet(int detail, LayerLook look, PixelImage picture)
	{
		var plain = TileSheet(detail, picture);
		if (!look.Tints)
			return plain;
		var key = (picture, detail, look.Opacity, look.Red, look.Green, look.Blue);
		if (_tinted.TryGetValue(key, out var known))
			return known;
		if (_tinted.Count >= TintedSheets)
			_tinted.Clear();
		var pixels = (byte[])plain.Pixels.Clone();
		var parts = new[] { look.Red * look.Opacity, look.Green * look.Opacity, look.Blue * look.Opacity, look.Opacity };
		var tables = parts.Select(part => Enumerable.Range(0, 256).Select(value => (byte)Math.Round(value * part)).ToArray()).ToArray();
		for (var at = 0; at < pixels.Length; at++)
			pixels[at] = tables[at & 3][pixels[at]];
		return _tinted[key] = new PixelImage(plain.Width, plain.Height, pixels, true) { Retained = true };
	}
}
