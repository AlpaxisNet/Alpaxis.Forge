using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Alpaxis.Forge.Editing;
using Alpaxis.Forge.Gani;
using Alpaxis.Forge.Geometry;
using Alpaxis.Forge.Levels;
using Alpaxis.Forge.Theme;
using Alpaxis.Forge.UI.Toolkit;

namespace Alpaxis.Forge.UI.App;

public sealed partial class ForgeEditor
{
	/// <summary>The color of each tile type wherever types are shown.</summary>
	private static readonly Dictionary<int, uint> TileTypeColors = new() { [0] = 0xa0a0a0, [2] = 0xff30d0, [3] = 0x9a48ff, [4] = 0x50f8e0, [5] = 0x00a090, [6] = 0x1f9a38, [7] = 0x9a5a20, [8] = 0x80c8ff, [9] = 0xffb488, [10] = 0x8a88c8, [11] = 0x1860ff, [12] = 0xff8000, [20] = 0xffe600, [21] = 0x90ff20, [22] = 0xe81010 };

	/// <summary>Draws the collision overlay and the mouse tile; returns the text they add to the debug line.</summary>
	private string DrawPlayDebug(UiContext c, RectI r, LevelDocument level, double zoom)
	{
		var extra = "";
		var mouse = c.Frame.Router.Position;
		var mousePoint = new PointI((int)mouse.X, (int)mouse.Y);
		var hover = mousePoint.In(r.Add(c.Frame.Origin));
		var mouseLocal = mousePoint - r.Min - c.Frame.Origin;
		c.WithClip(r, () =>
		{
			var origin = new PointI(r.Min.X + level.PanX, r.Min.Y + level.PanY);
			RectI At(double x0, double y0, double x1, double y1) => RectI.From((int)(x0 * zoom), (int)(y0 * zoom), (int)(x1 * zoom), (int)(y1 * zoom)).Add(origin);
			void Box(RectI rect, uint rgb, byte fill, byte line)
			{
				var color = Rgba.Rgb(rgb);
				c.Fill(rect, color.WithAlpha(fill));
				c.Stroke(rect, 1, color.WithAlpha(line));
			}
			if (_playColDebug)
			{
				var step = LevelDocument.Scaled(16, zoom);
				var x0 = Math.Max(0, -level.PanX / step - 1);
				var y0 = Math.Max(0, -level.PanY / step - 1);
				for (var ty = y0; ty <= Math.Min(level.Level.Height - 1, y0 + r.Dy / step + 3); ty++)
				{
					for (var tx = x0; tx <= Math.Min(level.Level.Width - 1, x0 + r.Dx / step + 3); tx++)
					{
						var has = false;
						for (var layer = 0; layer < level.Level.Layers.Count; layer++)
							has = has || level.Level.GetTile(layer, tx, ty) >= 0;
						if (!has)
							continue;
						var kind = level.TileTypeAt(tx * 16, ty * 16);
						var rgb = TileTypeColors.GetValueOrDefault(kind, 0xc8c8c8u);
						var cell = At(tx * 16, ty * 16, tx * 16 + 16, ty * 16 + 16);
						Box(cell, rgb, 64, 204);
						var size = Math.Max(6, 16 * 0.55) * zoom;
						var label = kind.ToString(CultureInfo.InvariantCulture);
						c.TextMid(cell.Add(new PointI(1, 1)), label, size, new Rgba(0, 0, 0, 178), TextAlign.Center);
						c.TextMid(cell, label, size, new Rgba(255, 255, 255), TextAlign.Center);
					}
				}
				foreach (var source in level.Level.Objects)
				{
					var item = level.Placed(source);
					var ox = item.X * 16;
					var oy = item.Y * 16;
					void Solid(double x, double y, double w, double h) => Box(At(x, y, x + w, y + h), 0xa000ff, 51, 230);
					switch (item.Type)
					{
						case LevelObjectKind.Chest:
							Solid(ox, oy, 32, 32);
							break;
						case LevelObjectKind.Npc:
							var shape = ParseNpcShape(item.Code);
							if (shape.Kind == 2)
							{
								for (var ty = 0; ty < shape.Height; ty++)
									for (var tx = 0; tx < shape.Width; tx++)
										if (ty * shape.Width + tx is var index && index < shape.Tiles.Count && shape.Tiles[index] != 0)
											Solid(ox + tx * 16, oy + ty * 16, 16, 16);
							}
							else if (shape.Kind == 1)
							{
								Solid(ox, oy, shape.Width, shape.Height);
							}
							else if (item.Code.Contains("showcharacter", StringComparison.OrdinalIgnoreCase))
							{
								Solid(ox + 8, oy + 2, 32, 46);
							}
							else
							{
								var (w, h) = NpcSize(item);
								Solid(ox, oy, w, h);
							}
							break;
						case LevelObjectKind.Link:
							Box(At(ox, oy, ox + Math.Max(item.Width, 1) * 16, oy + Math.Max(item.Height, 1) * 16), 0xffdc00, 38, 230);
							break;
						case LevelObjectKind.Area:
							Box(At(ox, oy, ox + item.Width * 16, oy + item.Height * 16), 0x7de08a, 26, 230);
							break;
					}
				}
				c.Stroke(At(PlayX - 16, PlayY - 9, PlayX + 16, PlayY + 23), 1, new Rgba(0, 255, 0, 230));
				if (PlayGaniAnim() is { } playing && _playFrame >= 0 && _playFrame < playing.Frames.Count)
					foreach (var mark in playing.MarksAt(_playFrame, _playDir).Where(mark => mark.Kind == FrameMarkKind.Hit))
						c.Stroke(At(PlayX - 24 + mark.X, PlayY - 25 + mark.Y, PlayX - 24 + mark.X + mark.Width, PlayY - 25 + mark.Y + mark.Height), 1, MarkColor(mark));
			}
			foreach (var item in level.Level.Objects)
			{
				if (item.Type == LevelObjectKind.Link && PlayX + 8 > item.X * 16 && PlayX - 8 < (item.X + Math.Max(item.Width, 1)) * 16 && PlayY + 14 > item.Y * 16 && PlayY < (item.Y + Math.Max(item.Height, 1)) * 16)
				{
					extra = "  LINK:" + (item.NextLevel == "" ? "?" : item.NextLevel);
					break;
				}
			}
			if (string.Join(", ", PlayAreas(level)) is { Length: > 0 } areas)
				extra += "  AREA:" + areas;
			if (_playEventTimer > 0)
				extra += "  EVENT:" + _playEvent;
			if (_playMouseTile && hover)
			{
				var wx = (mouseLocal.X - level.PanX) / zoom;
				var wy = (mouseLocal.Y - level.PanY) / zoom;
				var tx = (int)wx / 16 * 16;
				var ty = (int)wy / 16 * 16;
				c.Stroke(At(tx, ty, tx + 16, ty + 16), 1, new Rgba(255, 255, 0));
				extra += string.Create(CultureInfo.InvariantCulture, $"  mouse tile:{level.TileTypeAt(wx, wy)} ({wx / 16:F2},{wy / 16:F2})");
			}
		});
		return extra;
	}
}
