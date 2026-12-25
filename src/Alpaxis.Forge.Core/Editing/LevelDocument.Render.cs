using System;
using System.Collections.Generic;
using Alpaxis.Forge.Geometry;
using Alpaxis.Forge.Imaging;
using Alpaxis.Forge.Levels;
using Alpaxis.Forge.Theme;

namespace Alpaxis.Forge.Editing;

public sealed partial class LevelDocument
{
	private const int KeptSheets = 24;
	private readonly Dictionary<(PixelImage Picture, int Detail), PixelImage> _sheets = [];

	/// <summary>Fingerprints the visible tiles inside a tile rectangle.</summary>
	/// <param name="tiles">The rectangle; on a map within one level.</param>
	/// <param name="pass">What is shown: <see cref="EveryLayer"/>, <see cref="BelowPlayers"/> or the number of a layer above them.</param>
	/// <returns>The fingerprint.</returns>
	public ulong TileSum(RectI tiles, int pass = EveryLayer)
	{
		var sum = 14695981039346656037UL;
		for (var layerIndex = 0; layerIndex < Level.Layers.Count; layerIndex++)
		{
			var look = LookAt(layerIndex, tiles.Min.X, tiles.Min.Y);
			if (!Draws(layerIndex, look, pass))
				continue;
			sum = unchecked((sum ^ (ulong)(layerIndex + 1)) * 1099511628211UL);
			if (look.Tileset != 0 || ((GMap is not null || _loads.Count > 0) && RulesNameAt(tiles.Min.X, tiles.Min.Y) != ""))
				sum = unchecked((sum ^ (ulong)(PictureAt(layerIndex, tiles.Min.X, tiles.Min.Y)?.Id ?? 0)) * 1099511628211UL);
			if (look.Tints)
				sum = unchecked((sum ^ (uint)HashCode.Combine(look.Opacity, look.Red, look.Green, look.Blue)) * 1099511628211UL);
			var layer = Level.Layers[layerIndex];
			for (var y = tiles.Min.Y; y < tiles.Max.Y; y++)
				for (var x = tiles.Min.X; x < tiles.Max.X; x++)
					sum = unchecked((sum ^ (uint)layer.Tiles[y * Level.Width + x]) * 1099511628211UL);
		}
		return sum;
	}

	/// <summary>Composites the visible tile layers inside a tile rectangle, shrunk by a detail factor.</summary>
	/// <param name="tiles">The rectangle; on a map within one level.</param>
	/// <param name="detail">The factor.</param>
	/// <param name="pass">What is shown: <see cref="EveryLayer"/>, <see cref="BelowPlayers"/> or the number of a layer above them.</param>
	/// <param name="without">Places that stay empty.</param>
	/// <returns>The picture.</returns>
	public PixelImage Bitmap(RectI tiles, int detail, int pass = EveryLayer, HashSet<PointI>? without = null)
	{
		var size = 16 / detail;
		var image = new PixelImage(tiles.Dx * size, tiles.Dy * size, new byte[tiles.Dx * size * tiles.Dy * size * 4], true);
		for (var layerIndex = 0; layerIndex < Level.Layers.Count; layerIndex++)
		{
			var look = LookAt(layerIndex, tiles.Min.X, tiles.Min.Y);
			if (!Draws(layerIndex, look, pass) || PictureAt(layerIndex, tiles.Min.X, tiles.Min.Y) is not { } picture)
				continue;
			var bounds = picture.Bounds;
			var sheet = TileSheet(detail, look, picture);
			var layer = Level.Layers[layerIndex];
			for (var y = tiles.Min.Y; y < tiles.Max.Y; y++)
			{
				for (var x = tiles.Min.X; x < tiles.Max.X; x++)
				{
					var index = layer.Tiles[y * Level.Width + x];
					if (without?.Contains(new PointI(x, y)) == true)
						continue;
					if (index < 0)
					{
						if (layerIndex != 0)
							continue;
						index = 0;
					}
					var source = TileRect(index, picture);
					if (source.Max.X > bounds.Max.X || source.Max.Y > bounds.Max.Y)
						continue;
					var at = new PointI((x - tiles.Min.X) * size, (y - tiles.Min.Y) * size);
					if (TileTurn.Of(index) != 0)
						Compositor.DrawOver(image, RectI.From(at.X, at.Y, at.X + size, at.Y + size), TurnedTile(index, picture, look, detail), default);
					else
						Compositor.DrawOver(image, RectI.From(at.X, at.Y, at.X + size, at.Y + size), sheet, new PointI((source.Min.X - bounds.Min.X) / detail, (source.Min.Y - bounds.Min.Y) / detail));
				}
			}
		}
		return image;
	}

	/// <summary>Renders one whole layer into a 64 pixel square preview.</summary>
	public PixelImage LayerThumb(int layer)
	{
		var image = new PixelImage(64, 64, new byte[64 * 64 * 4], true);
		Compositor.FillSource(image, image.Bounds, new Rgba(0x11, 0x11, 0x11));
		var width = Level.Width;
		var height = Level.Height;
		if (_mainTileset is null || layer < 0 || layer >= Level.Layers.Count || width <= 0 || height <= 0)
			return image;
		var scale = Math.Min(60.0 / (width * 16), 60.0 / (height * 16));
		var imageWidth = (int)(width * 16 * scale);
		var imageHeight = (int)(height * 16 * scale);
		var originX = (64 - imageWidth) / 2;
		var originY = (64 - imageHeight) / 2;
		var d = Math.Max(1, (int)Math.Ceiling(16 * scale));
		var pictures = new Dictionary<(int, int), PixelImage>();
		for (var y = 0; y < height; y++)
		{
			for (var x = 0; x < width; x++)
			{
				var index = Level.Layers[layer].Tiles[y * width + x];
				if (index < 0)
				{
					if (layer != 0)
						continue;
					index = 0;
				}
				if (!pictures.TryGetValue((x / MemberSize, y / MemberSize), out var picture))
					pictures[(x / MemberSize, y / MemberSize)] = picture = PictureAt(layer, x, y)!;
				var source = TileRect(index, picture);
				if (!(source.Min.X >= 0 && source.Min.Y >= 0 && source.Max.X <= picture.Width && source.Max.Y <= picture.Height))
					continue;
				var at = new PointI(originX + (int)(x * 16 * scale), originY + (int)(y * 16 * scale));
				for (var py = 0; py < d; py++)
				{
					for (var px = 0; px < d; px++)
					{
						var (column, line) = TileTurn.Source((2 * px + 1) * 8 / d, (2 * py + 1) * 8 / d, 16, TileTurn.Of(index));
						var (_, _, _, alpha) = picture.At16(source.Min.X + column, source.Min.Y + line);
						if (alpha != 0)
							image.Set(at.X + px, at.Y + py, picture.At(source.Min.X + column, source.Min.Y + line));
					}
				}
			}
		}
		var edge = new Rgba(0x44, 0x44, 0x44);
		foreach (var rect in new[] { RectI.From(originX - 1, originY - 1, originX + imageWidth + 1, originY), RectI.From(originX - 1, originY + imageHeight, originX + imageWidth + 1, originY + imageHeight + 1), RectI.From(originX - 1, originY, originX, originY + imageHeight), RectI.From(originX + imageWidth, originY, originX + imageWidth + 1, originY + imageHeight) })
			Compositor.FillSource(image, rect, edge);
		return image;
	}

	private PixelImage TileSheet(int detail, PixelImage picture)
	{
		if (_sheets.TryGetValue((picture, detail), out var cached))
			return cached;
		if (_sheets.Count >= KeptSheets)
		{
			_sheets.Clear();
			_tinted.Clear();
			_turned.Clear();
		}
		var bounds = picture.Bounds;
		var sheet = new PixelImage(bounds.Dx / detail, bounds.Dy / detail, new byte[bounds.Dx / detail * (bounds.Dy / detail) * 4], true);
		if (detail == 1)
		{
			Compositor.DrawSource(sheet, sheet.Bounds, picture, bounds.Min);
		}
		else
		{
			var full = TileSheet(1, picture);
			var scaled = Alpaxis.Forge.Assets.AssetCatalog.ScaleNearest(full, RectI.From(0, 0, sheet.Width * detail, sheet.Height * detail), sheet.Width, sheet.Height);
			Compositor.DrawSource(sheet, sheet.Bounds, scaled, scaled.Bounds.Min);
		}
		_sheets[(picture, detail)] = sheet;
		return sheet;
	}
}
