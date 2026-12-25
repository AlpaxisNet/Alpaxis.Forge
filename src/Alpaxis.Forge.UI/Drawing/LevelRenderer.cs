using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Runtime.CompilerServices;
using Alpaxis.Forge.Assets;
using Alpaxis.Forge.Editing;
using Alpaxis.Forge.Geometry;
using Alpaxis.Forge.Gani;
using Alpaxis.Forge.Imaging;
using Alpaxis.Forge.Levels;
using Alpaxis.Forge.Numerics;
using Alpaxis.Forge.Theme;
using Alpaxis.Forge.UI.Toolkit;

namespace Alpaxis.Forge.UI.Drawing;

/// <summary>Draws a level, its terrain, its objects and the selection.</summary>
/// <param name="assets">The program's pictures.</param>
/// <param name="art">What objects look like.</param>
/// <param name="gani">Draws animations.</param>
public sealed class LevelRenderer(AssetCatalog assets, LevelArt art, GaniDrawer gani)
{
	private const int LabelSize = 11;
	private const int NoteLine = 15;
	private const int NoteLines = 4;
	private const int NoteWidth = 190;
	private static readonly Rgba LabelBack = new(0, 0, 0, 170);

	/// <summary>The colour of spots.</summary>
	public static Rgba SpotColor { get; } = new(0x4f, 0xd1, 0xff);

	/// <summary>The colour of notes.</summary>
	public static Rgba NoteColor { get; } = new(0xff, 0xe0, 0x6e);

	/// <summary>The colour of areas.</summary>
	public static Rgba AreaColor { get; } = new(0x7d, 0xe0, 0x8a);

	private const int ChunkTiles = 64;

	private readonly ConditionalWeakTable<LevelDocument, Dictionary<(PointI At, int Pass, bool Moving), Chunk>> _chunks = [];
	private readonly Dictionary<string, PixelImage?> _characterAnimations = [];

	/// <summary>Draws the viewport of a level into a rectangle; the caller handles the input.</summary>
	public void Render(UiContext c, RectI r, LevelDocument doc, RenderOptions option)
	{
		if (r.IsEmpty)
			return;
		var zoom = doc.Scale;
		var step = LevelDocument.Scaled(16, zoom);
		var voidColor = option.Void.A != 0 ? option.Void : c.Th.CanvasVoid;
		var pass = option.AbovePlayers is null ? LevelDocument.EveryLayer : LevelDocument.BelowPlayers;
		c.WithClip(r, () =>
		{
			c.Fill(r, voidColor);
			var levelRect = RectI.From(0, 0, doc.Level.Width * step, doc.Level.Height * step).Add(new PointI(r.Min.X + doc.PanX, r.Min.Y + doc.PanY));
			var terrain = doc.Terrain();
			var minX = Math.Max(0, -doc.PanX / step);
			var minY = Math.Max(0, -doc.PanY / step);
			var maxX = Math.Min(doc.Level.Width - 1, (r.Dx - doc.PanX) / step);
			var maxY = Math.Min(doc.Level.Height - 1, (r.Dy - doc.PanY) / step);
			if (terrain is not null)
			{
				DrawTerrain(c, r, doc, terrain, zoom, option.Smooth);
				for (var layer = 1; layer < doc.Level.Layers.Count; layer++)
					DrawLayer(c, r, doc, layer, minX, minY, maxX, maxY, zoom, pass, option.TileTime);
			}
			else
			{
				c.Fill(levelRect, new Rgba(0, 0x64, 0));
				DrawTiles(c, doc, r, levelRect.Min, zoom, !option.Smooth, pass, option.TileTime);
			}
			if (option.PlayFlowers)
				DrawPlayFlowers(c, r, doc, option.FlowerTime, zoom, option.Smooth);
			if (option.ShowGrid && step >= 6)
				DrawGrid(c, r, doc, levelRect, step);
			DrawObjects(c, r, doc, zoom, option);
			for (var layer = 1; option.AbovePlayers is { } solid && layer < doc.Level.Layers.Count; layer++)
			{
				var above = layer;
				if (doc.AnyAbove(above) && solid(above) is > 0 and var opacity)
					c.WithOpacity(opacity, () =>
					{
						if (terrain is null)
							DrawTiles(c, doc, r, levelRect.Min, zoom, !option.Smooth, above, option.TileTime);
						else
							DrawLayer(c, r, doc, above, minX, minY, maxX, maxY, zoom, above, option.TileTime);
					});
			}
			if (option.ShowHover)
				DrawHover(c, r, doc, option, step, zoom);
			option.BelowSelection?.Invoke();
			if (option.Selection.Active)
				DrawSelection(c, r, doc, option, zoom);
		});
	}

	/// <summary>Draws the tiles of an area of the level, in level pixels, at full size without terrain.</summary>
	public void DrawTilesAt(UiContext c, LevelDocument doc, RectI area)
	{
		var shifted = RectI.From(0, 0, doc.Level.Width * 16, doc.Level.Height * 16);
		c.Fill(shifted, new Rgba(0, 0x64, 0));
		var saved = (doc.PanX, doc.PanY, doc.Zoom);
		doc.PanX = 0;
		doc.PanY = 0;
		doc.Zoom = 1;
		try
		{
			DrawTiles(c, doc, area, new PointI(0, 0), 1, true, LevelDocument.EveryLayer);
		}
		finally
		{
			(doc.PanX, doc.PanY, doc.Zoom) = saved;
		}
	}

	private void DrawSpot(UiContext c, RectI r, LevelObject item)
	{
		c.Fill(r, SpotColor.WithAlpha(40));
		c.Stroke(r, 2, SpotColor);
		var size = Math.Min(32, r.Dx * 2 / 3);
		var icon = RectI.From(0, 0, size, size).Add(new PointI(r.Min.X + (r.Dx - size) / 2, r.Min.Y + (r.Dy - size) / 2));
		if (assets.IconTinted(item.Direction == "" ? "map-pin" : "arrow-" + item.Direction, 64, SpotColor) is { } picture)
			c.DrawIcon(picture, icon);
		DrawLabel(c, r.Min.X + r.Dx / 2, r.Max.Y + 2, item.Spot, SpotColor);
	}

	private static void DrawArea(UiContext c, RectI r, LevelObject item)
	{
		c.Fill(r, AreaColor.WithAlpha(26));
		c.Stroke(r, 2, AreaColor);
		DrawLabel(c, r.Min.X + r.Dx / 2, r.Min.Y + 4, item.Name, AreaColor);
	}

	private static void DrawLabel(UiContext c, int middle, int top, string text, Rgba color)
	{
		var width = c.Measure(text, LabelSize, c.Metrics.FontName, 1 << 20, TextAlign.Start).X + 8;
		var label = RectI.From(0, 0, width, 16).Add(new PointI(middle - width / 2, top));
		c.Fill(label, LabelBack);
		c.TextMid(label, text, LabelSize, color, TextAlign.Center);
	}

	private void DrawNote(UiContext c, RectI r, LevelObject item)
	{
		if (assets.IconTinted("note", 64, NoteColor) is { } picture)
			c.DrawIcon(picture, r);
		var lines = c.WrapFast(item.Text, LabelSize, c.Metrics.FontName, NoteWidth);
		if (item.Text == "" || lines.Count == 0)
			return;
		if (lines.Count > NoteLines)
		{
			lines = lines.GetRange(0, NoteLines);
			lines[^1] += " ...";
		}
		var width = lines.Max(line => c.Measure(line, LabelSize, c.Metrics.FontName, 1 << 20, TextAlign.Start).X) + 10;
		var label = RectI.From(r.Max.X + 2, r.Min.Y, r.Max.X + 2 + width, r.Min.Y + lines.Count * NoteLine + 4);
		c.Fill(label, LabelBack);
		for (var index = 0; index < lines.Count; index++)
			c.TextMid(RectI.From(label.Min.X + 5, label.Min.Y + 2 + index * NoteLine, label.Max.X, label.Min.Y + 2 + (index + 1) * NoteLine), lines[index], LabelSize, NoteColor, TextAlign.Start);
	}

	/// <summary>Draws one object with its position anchored at a screen point.</summary>
	public void DrawObject(UiContext c, PointI at, LevelObject item, double zoom, RenderOptions option)
	{
		RectI Box(RectI rect) => LevelDocument.ScaledRect(rect, zoom).Add(at);
		void Area(Rgba color)
		{
			var rect = Box(art.ObjectBounds(item));
			c.Fill(rect, color.WithAlpha(51));
			c.Stroke(rect, 2, color);
		}
		switch (item.Type)
		{
			case LevelObjectKind.Link:
				if (option.ShowLinks)
					Area(new Rgba(255, 215, 0));
				break;
			case LevelObjectKind.Sign:
				if (option.ShowSigns)
					Area(new Rgba(255, 0, 0));
				break;
			case LevelObjectKind.Spot:
				if (option.ShowSpots)
					DrawSpot(c, Box(art.ObjectBounds(item)), item);
				break;
			case LevelObjectKind.Area:
				if (option.ShowSpots)
					DrawArea(c, Box(art.ObjectBounds(item)), item);
				break;
			case LevelObjectKind.Note:
				if (option.ShowSpots)
					DrawNote(c, Box(art.ObjectBounds(item)), item);
				break;
			case LevelObjectKind.Chest:
				var chestName = option.Opened?.Invoke(item) == true ? "chestopen.png" : "chest.png";
				if ((assets.Image(chestName) ?? assets.Image("images/" + chestName)) is { } chest && !option.HideChests)
					c.DrawImage(chest, Box(RectI.From(0, 0, 32, 32)), !option.Smooth);
				break;
			case LevelObjectKind.Baddy:
				if (art.TryBaddy(item.BaddyType, out var sheet, out var sprite) && option.ShowNpcs)
					c.DrawSubImage(sheet, sprite, Box(sprite.Sub(sprite.Min)), !option.Smooth);
				break;
			case LevelObjectKind.Npc:
				if (!option.ShowNpcs)
					return;
				var (picture, path, source) = art.NpcImage(item);
				if (picture is not null)
				{
					if (option.GifAnimations && AssetCatalog.IsGif(path) && assets.Gif(path) is { } animation)
						picture = animation.Frames[animation.FrameAt(option.GifTime * 1000)];
					var destination = Box(source.Sub(source.Min));
					if (source == picture.Bounds)
						c.DrawImage(picture, destination, !option.Smooth);
					else
						c.DrawSubImage(picture, source, destination, !option.Smooth);
				}
				else if (art.IsCharacter(item.Code) && !option.HideCharacters)
				{
					DrawCharacter(c, at, art.ParseCharacter(item.Code), zoom, option);
				}
				else if (assets.Image("images/npc.png") is { } placeholder && option.ShowPlaceholders)
				{
					c.DrawImage(placeholder, Box(RectI.From(0, 0, 48, 48)), !option.Smooth);
				}
				if (option.ShowSpots && item.Name != "")
					DrawLabel(c, Box(art.ObjectBounds(item)) is var body ? body.Min.X + body.Dx / 2 : 0, body.Min.Y - 18, item.Name, new Rgba(0xff, 0xff, 0xff));
				break;
		}
	}

	private void DrawCharacter(UiContext c, PointI at, CharacterLook look, double zoom, RenderOptions option)
	{
		if (look.Ani is null)
			return;
		var (frame, part) = (0, 0.0);
		if (option.GifAnimations && look.Ani.Frames.Count > 1)
		{
			var time = (int)(option.GifTime * 1000 % look.Ani.TotalDuration());
			(frame, part) = (look.Ani.FrameAt(time), look.Ani.PartAt(time));
			c.Invalidate();
		}
		gani.RenderAt(c, at.X, at.Y, look.Ani, frame, look.Dir, zoom, look.Skip, part);
		var bounds = look.Bounds();
		var center = at.X + LevelDocument.Scaled(bounds.Min.X + bounds.Max.X, zoom) / 2;
		void Label(string text, int size, int y)
		{
			if (text == "")
				return;
			var pixels = Math.Max(LevelDocument.Scaled(size, zoom), 8);
			var rect = RectI.From(center - 600, y, center + 600, y + pixels * 2);
			c.TextFont(rect.Add(new PointI(2, 2)), text, pixels, "Tempus Sans ITC", new Rgba(20, 40, 200), TextAlign.Center);
			c.TextFont(rect, text, pixels, "Tempus Sans ITC", new Rgba(255, 255, 255), TextAlign.Center);
		}
		Label(look.Chat, option.ChatSize, at.Y + LevelDocument.Scaled(bounds.Min.Y, zoom) - 16 - Math.Max(LevelDocument.Scaled(option.ChatSize, zoom), 8));
		Label(look.Nick, option.NickSize, at.Y + LevelDocument.Scaled(bounds.Max.Y, zoom) - 4);
	}

	/// <summary>Draws one tile, turned as it says, in the colors of a layer.</summary>
	/// <param name="c">The context.</param>
	/// <param name="doc">The level.</param>
	/// <param name="tile">The tile.</param>
	/// <param name="picture">The tileset picture.</param>
	/// <param name="look">The look of the layer.</param>
	/// <param name="to">Where on the screen.</param>
	/// <param name="nearest">Whether the pixels stay sharp.</param>
	public static void DrawTile(UiContext c, LevelDocument doc, int tile, PixelImage picture, LayerLook look, RectI to, bool nearest = true)
	{
		if (TileTurn.Of(tile) != 0)
			c.DrawImage(doc.TurnedTile(tile, picture, look), to, nearest);
		else
			c.DrawSubImage(look.Tints ? doc.TileSheet(1, look, picture) : picture, doc.TileRect(tile, picture), to, nearest);
	}

	private void DrawTiles(UiContext c, LevelDocument doc, RectI view, PointI origin, double zoom, bool nearest, int pass, long? time = null)
	{
		var area = view.Sub(origin).Intersect(RectI.From(0, 0, LevelDocument.Scaled(doc.Level.Width * 16, zoom), LevelDocument.Scaled(doc.Level.Height * 16, zoom)));
		if (doc.MainTileset is null || area.IsEmpty)
			return;
		var size = LevelDocument.Scaled(ChunkTiles * 16, zoom);
		var detail = 1 << (BitOperations.Log2((uint)Math.Max(1, Math.Min(16, (int)(1 / zoom)))));
		var shown = RectI.From(area.Min.X / size, area.Min.Y / size, (area.Max.X - 1) / size + 1, (area.Max.Y - 1) / size + 1);
		var chunks = _chunks.GetValue(doc, _ => []);
		if (chunks.Count > shown.Dx * shown.Dy + 32)
			foreach (var key in chunks.Keys.Where(key => !key.At.In(shown)).ToList())
				chunks.Remove(key);
		for (var cy = shown.Min.Y; cy < shown.Max.Y; cy++)
		{
			for (var cx = shown.Min.X; cx < shown.Max.X; cx++)
			{
				var at = new PointI(cx, cy);
				if (pass > LevelDocument.BelowPlayers && !doc.LookAt(pass, cx * ChunkTiles, cy * ChunkTiles).Above)
					continue;
				var moving = time is null ? 0 : doc.MovingKey(cx * ChunkTiles, cy * ChunkTiles);
				var found = chunks.TryGetValue((at, pass, moving != 0), out var chunk) && chunk.Moving == moving;
				if (!found || chunk!.Revision != doc.Revision || chunk.Detail != detail)
				{
					var tiles = RectI.From(cx * ChunkTiles, cy * ChunkTiles, (cx + 1) * ChunkTiles, (cy + 1) * ChunkTiles).Intersect(RectI.From(0, 0, doc.Level.Width, doc.Level.Height));
					var sum = doc.TileSum(tiles, pass);
					if (!found || chunk!.Sum != sum || chunk.Detail != detail || !ReferenceEquals(chunk.Tileset, doc.MainTileset))
					{
						var places = moving == 0 ? null : doc.MovingPlaces(tiles, pass);
						var image = doc.Bitmap(tiles, detail, pass, places);
						image.Retained = true;
						chunk = new Chunk(doc.Revision, detail, sum, doc.MainTileset, image, moving, places);
					}
					else
					{
						chunk = chunk with { Revision = doc.Revision };
					}
					chunks[(at, pass, moving != 0)] = chunk;
				}
				var bounds = chunk!.Image.Bounds;
				c.DrawImageRect(chunk.Image, bounds, LevelDocument.ScaledRect(bounds, detail * zoom).Add(origin).Add(new PointI(at.X * size, at.Y * size)), nearest);
				foreach (var place in chunk.Places ?? [])
					if (LevelDocument.ScaledRect(RectI.From(place.X * 16, place.Y * 16, (place.X + 1) * 16, (place.Y + 1) * 16), zoom) is var cell && cell.Overlaps(area))
						DrawMovingPlace(c, doc, place, cell.Add(origin), nearest, pass, time ?? 0);
			}
		}
	}

	/// <summary>Draws all layers at a place where a tile moves.</summary>
	private static void DrawMovingPlace(UiContext c, LevelDocument doc, PointI place, RectI to, bool nearest, int pass, long time)
	{
		for (var layer = 0; layer < doc.Level.Layers.Count; layer++)
		{
			var look = doc.LookAt(layer, place.X, place.Y);
			var tile = doc.Level.GetTile(layer, place.X, place.Y);
			if (!doc.Draws(layer, look, pass) || (tile < 0 && layer != 0) || doc.PictureAt(layer, place.X, place.Y) is not { } picture)
				continue;
			tile = LevelDocument.Moved(Math.Max(0, tile), doc.AnimationAt(layer, place.X, place.Y), time);
			var source = doc.TileRect(tile, picture);
			if (source.Max.X <= picture.Width && source.Max.Y <= picture.Height)
				DrawTile(c, doc, tile, picture, look, to, nearest);
		}
	}

	private void DrawTerrain(UiContext c, RectI r, LevelDocument doc, GMap map, double zoom, bool smooth)
	{
		if (doc.MainTileset is null || doc.Level.Layers.Count == 0 || !doc.Visible[0])
			return;
		var (low, high) = map.Extents();
		var reach = (int)Math.Ceiling(Math.Max(Math.Abs(low), Math.Abs(high)) * 16) + 32;
		var size = LevelDocument.MemberSize * 16;
		for (var my = 0; my < map.Height; my++)
		{
			for (var mx = 0; mx < map.Width; mx++)
			{
				var origin = r.Min + new PointI(doc.PanX + mx * LevelDocument.Scaled(size, zoom), doc.PanY + my * LevelDocument.Scaled(size, zoom));
				if (!LevelDocument.ScaledRect(RectI.From(0, -reach, size, size + reach), zoom).Add(origin).Overlaps(r))
					continue;
				var member = doc.MemberTerrain(map, mx, my);
				var bounds = member.Image.Bounds;
				c.DrawImageRect(member.Image, bounds, LevelDocument.ScaledRect(bounds.Sub(new PointI(0, member.Top)), zoom).Add(origin), !smooth);
			}
		}
	}

	private void DrawLayer(UiContext c, RectI r, LevelDocument doc, int layer, int minX, int minY, int maxX, int maxY, double zoom, int pass, long? time = null)
	{
		if (layer < 0 || layer >= doc.Level.Layers.Count || doc.MainTileset is null)
			return;
		var step = LevelDocument.Scaled(16, zoom);
		var tiles = doc.Level.Layers[layer].Tiles;
		var sheets = new Dictionary<(int, int), (PixelImage? Picture, LayerLook Look)>();
		for (var ty = minY; ty <= maxY; ty++)
		{
			for (var tx = minX; tx <= maxX; tx++)
			{
				if (!sheets.TryGetValue((tx / ChunkTiles, ty / ChunkTiles), out var sheet))
				{
					var look = doc.LookAt(layer, tx, ty);
					sheets[(tx / ChunkTiles, ty / ChunkTiles)] = sheet = (doc.Draws(layer, look, pass) ? doc.PictureAt(layer, tx, ty) : null, look);
				}
				var index = tiles[ty * doc.Level.Width + tx];
				if (sheet.Picture is not { } picture)
					continue;
				if (index < 0)
				{
					if (layer != 0)
						continue;
					index = 0;
				}
				if (time is { } now)
					index = LevelDocument.Moved(index, doc.AnimationAt(layer, tx, ty), now);
				var source = doc.TileRect(index, picture);
				if (source.Max.X > picture.Bounds.Max.X || source.Max.Y > picture.Bounds.Max.Y)
				{
					if (layer == 0)
						continue;
					index = 0;
				}
				var sx = r.Min.X + doc.PanX + tx * step;
				var sy = r.Min.Y + doc.PanY + ty * step;
				var destination = RectI.From(sx, sy, sx + step, sy + step);
				if (destination.Overlaps(r))
					DrawTile(c, doc, index, picture, sheet.Look, destination);
			}
		}
	}

	private void DrawPlayFlowers(UiContext c, RectI r, LevelDocument doc, double time, double zoom, bool smooth)
	{
		if (doc.MainTileset is not { } tileset || zoom <= 0)
			return;
		var step = LevelDocument.Scaled(16, zoom);
		var minX = Math.Max(0, -doc.PanX / step);
		var minY = Math.Max(0, -doc.PanY / step);
		var maxX = Math.Min(doc.Level.Width - 1, (r.Dx - doc.PanX) / step);
		var maxY = Math.Min(doc.Level.Height - 1, (r.Dy - doc.PanY) / step);
		int[] frames = [128, 453, 454, 455];
		for (var layerIndex = 0; layerIndex < doc.Level.Layers.Count; layerIndex++)
		{
			if (layerIndex < doc.Visible.Length && !doc.Visible[layerIndex])
				continue;
			var tiles = doc.Level.Layers[layerIndex].Tiles;
			for (var ty = minY; ty <= maxY; ty++)
			{
				for (var tx = minX; tx <= maxX; tx++)
				{
					var index = tiles[ty * doc.Level.Width + tx];
					if (TileTurn.Index(index) is not (128 or 453 or 454 or 455))
						continue;
					var look = doc.LookAt(layerIndex, tx, ty);
					var rules = doc.RulesAt(layerIndex, tx, ty);
					if ((look.Above && layerIndex > 0) || (look.Tileset != 0 && rules is null) || rules is { Like: null } || rules?.Animations.Exists(animation => LevelDocument.PlaceOf(index).In(animation.Area)) == true)
						continue;
					var sheet = rules is null ? tileset : doc.PictureAt(layerIndex, tx, ty) ?? tileset;
					var frameTime = 0.14 + (tx * 17 + ty * 31) % 7 * 0.018;
					var offset = (tx * 43 + ty * 19) % 23 * 0.037;
					var frame = TileTurn.With(frames[(int)((time + offset) / frameTime) % 4], TileTurn.Of(index));
					var source = doc.TileRect(frame, sheet);
					if (source.Max.X > sheet.Bounds.Max.X || source.Max.Y > sheet.Bounds.Max.Y)
						continue;
					var sx = r.Min.X + doc.PanX + tx * step;
					var sy = r.Min.Y + doc.PanY + ty * step;
					DrawTile(c, doc, frame, sheet, look, RectI.From(sx, sy, sx + step, sy + step), !smooth);
				}
			}
		}
	}

	private static void DrawGrid(UiContext c, RectI r, LevelDocument doc, RectI levelRect, int step)
	{
		var color = new Rgba(160, 240, 180, 50);
		var gx0 = Math.Max(r.Min.X, levelRect.Min.X);
		var gx1 = Math.Min(r.Max.X, levelRect.Max.X);
		var gy0 = Math.Max(r.Min.Y, levelRect.Min.Y);
		var gy1 = Math.Min(r.Max.Y, levelRect.Max.Y);
		for (var x = 0; x <= doc.Level.Width; x++)
		{
			var sx = r.Min.X + doc.PanX + x * step;
			if (sx >= gx0 && sx <= gx1)
			{
				if (sx == gx1)
					sx--;
				c.Fill(RectI.From(sx, gy0, sx + 1, gy1), color);
			}
		}
		for (var y = 0; y <= doc.Level.Height; y++)
		{
			var sy = r.Min.Y + doc.PanY + y * step;
			if (sy >= gy0 && sy <= gy1)
			{
				if (sy == gy1)
					sy--;
				c.Fill(RectI.From(gx0, sy, gx1, sy + 1), color);
			}
		}
	}

	private static void DrawHover(UiContext c, RectI r, LevelDocument doc, RenderOptions option, int step, double zoom)
	{
		var tx = option.HoverX;
		var ty = option.HoverY;
		if (tx < 0 || ty < 0 || tx >= doc.Level.Width || ty >= doc.Level.Height)
			return;
		var corner = doc.SurfacePoint(tx, ty, tx + 0.5, ty + 0.5);
		var sx = r.Min.X + doc.PanX + corner.X;
		var sy = r.Min.Y + doc.PanY + corner.Y;
		var width = Math.Max(1, doc.BrushW);
		var height = Math.Max(1, doc.BrushH);
		c.Stroke(RectI.From(sx, sy, sx + width * step, sy + height * step), Math.Max(1, (int)(zoom / 2)), new Rgba(255, 255, 255, 200));
	}

	private static void DrawSelection(UiContext c, RectI r, LevelDocument doc, RenderOptions option, double zoom)
	{
		var (x1, y1, x2, y2) = option.Selection.Normalized();
		var origin = r.Min + new PointI(doc.PanX, doc.PanY);
		PointI At(double x, double y) => origin + doc.SurfacePoint(x, y, x, y);
		double left = x1, top = y1, right = x2 + 1, bottom = y2 + 1;
		var pink = new Rgba(255, 105, 180);
		var fill = new Rgba(255, 105, 180, 64);
		if (doc.Terrain() is null)
		{
			var rect = RectI.From(At(left, top).X, At(left, top).Y, At(right, bottom).X, At(right, bottom).Y);
			c.Fill(rect, fill);
			c.Stroke(rect, 1, pink);
		}
		else
		{
			var points = new List<(double X, double Y)>();
			void Line(double x, double y)
			{
				var p = At(x, y);
				points.Add((p.X, p.Y));
			}
			Line(left, top);
			for (var x = left + 1; x <= right; x++)
				Line(x, top);
			for (var y = top + 1; y <= bottom; y++)
				Line(right, y);
			for (var x = right - 1; x >= left; x--)
				Line(x, bottom);
			for (var y = bottom - 1; y >= top; y--)
				Line(left, y);
			c.Painter.FillPolygon(points.ToArray(), c.Map(fill));
			points.Add(points[0]);
			c.Painter.StrokePolyline(points.ToArray(), 1.5, c.Map(pink));
		}
		if (!option.SelectionHandles)
			return;
		var size = Math.Max(LevelDocument.Scaled(3, zoom), 5);
		var mx = (left + right) / 2;
		var my = (top + bottom) / 2;
		PointI[] handles = [At(left, top), At(mx, top), At(right, top), At(right, my), At(right, bottom), At(mx, bottom), At(left, bottom), At(left, my)];
		foreach (var p in handles)
		{
			var rect = RectI.From(p.X - size / 2, p.Y - size / 2, p.X - size / 2 + size, p.Y - size / 2 + size);
			c.Fill(rect, new Rgba(255, 255, 255));
			c.Stroke(rect, 1, pink);
		}
	}

	private void DrawObjects(UiContext c, RectI r, LevelDocument doc, double zoom, RenderOptions option)
	{
		var reach = Inset(r, -LevelDocument.Scaled(2048, zoom));
		var near = Inset(r, -LevelDocument.Scaled(128, zoom));
		(PointI At, bool Visible) Visible(LevelObject item)
		{
			var at = doc.ObjectOrigin(item, r.Min, zoom);
			return (at, at.In(reach) && (at.In(near) || LevelDocument.ScaledRect(art.ObjectBounds(item), zoom).Add(at).Overlaps(r)));
		}
		void Draw(LevelObject item)
		{
			var (at, visible) = Visible(item);
			if (visible)
				DrawObject(c, at, item, zoom, option);
		}
		IEnumerable<LevelObject> Items()
		{
			var objects = option.Hides is { } hides ? doc.Level.Objects.Where(item => !hides(item)) : doc.Level.Objects;
			if (option.NpcOverride is null)
				return objects;
			var area = option.NpcOverrideArea;
			return objects.Where(item => item.Type != LevelObjectKind.Npc || !new PointI((int)item.X, (int)item.Y).In(area)).Concat(option.NpcOverride);
		}
		if (option.Actor is null)
		{
			foreach (var item in Items())
				Draw(item);
			return;
		}
		var sorted = new List<(double X, double Depth, Action Draw)>();
		foreach (var item in Items())
		{
			if (Visible(item).Visible && item.Type is LevelObjectKind.Npc or LevelObjectKind.Baddy)
				sorted.Add((item.X, art.ObjectDepth(doc.Placed(item)), () => Draw(item)));
			else
				Draw(item);
		}
		foreach (var (depth, draw) in option.Live ?? [])
			sorted.Add((0, depth, draw));
		var actor = option.Actor;
		foreach (var (_, depth, draw) in sorted.OrderBy(entry => entry.Depth).ThenBy(entry => entry.X))
		{
			if (actor is not null && depth > option.ActorDepth)
			{
				actor();
				actor = null;
			}
			draw();
		}
		actor?.Invoke();
	}

	private static RectI Inset(RectI rect, int n) => n >= 0 ? rect.Inset(n) : RectI.From(rect.Min.X + n, rect.Min.Y + n, rect.Max.X - n, rect.Max.Y - n);

	private sealed record Chunk(int Revision, int Detail, ulong Sum, PixelImage? Tileset, PixelImage Image, int Moving, HashSet<PointI>? Places);
}
