using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using Alpaxis.Forge.Formats;
using Alpaxis.Forge.Geometry;
using Alpaxis.Forge.Text;

namespace Alpaxis.Forge.Gani;

/// <summary>The Alpaxis animation format (.apa); FORMATS.md describes it.</summary>
public static class ApaFormat
{
	/// <summary>The length of a tick in milliseconds.</summary>
	public const int Tick = 50;

	private const double HalfTurn = 3.141592653589793;
	private const int RotationDigits = 12;
	private static readonly string[] Directions = ["up", "left", "down", "right"];
	private static readonly string[] Marks = ["hit", "point", "event"];

	/// <summary>Writes an animation.</summary>
	/// <param name="animation">The animation.</param>
	/// <returns>The bytes of the file.</returns>
	public static byte[] Encode(Animation animation)
	{
		var text = animation.About.Write(ApxText.Begin(ApxText.AnimationHeader));
		foreach (var (name, on) in new[] { ("loop", animation.Loop), ("continuous", animation.Continuous), ("onedirection", animation.SingleDir && !animation.Movie), ("antialias", animation.Antialias), ("rotateprojectile", animation.RotateProjectile), ("smooth", animation.Smooth && !animation.Movie) })
			if (on)
				text.Append(name).Append('\n');
		if (animation.HasLayer)
			text.Append(CultureInfo.InvariantCulture, $"layer {animation.Layer}\n");
		if (animation.NextAni != "")
			text.Append("next").Value(animation.NextAni).Append('\n');
		foreach (var name in animation.Uses)
			text.Append("use").Value(name).Append('\n');
		foreach (var type in animation.DefaultOrder)
			if (animation.Defaults.GetValueOrDefault(type, "") is { Length: > 0 } image)
				text.Append("default").Value(type).Value(image).Append('\n');
		var sprites = animation.Order.Distinct().Where(animation.Sprites.ContainsKey).Select(index => animation.Sprites[index]).Where(sprite => sprite.From == "").ToList();
		foreach (var sprite in sprites)
			AppendSprite(text, sprite);
		foreach (var sprite in sprites)
			for (var index = 0; index < sprite.Attached.Count; index++)
				text.Append(CultureInfo.InvariantCulture, $"attach {sprite.Index} {sprite.Attached[index].Index} at={sprite.Attached[index].Offset.X},{sprite.Attached[index].Offset.Y}{(index < sprite.AttachBehind ? " behind" : "")}\n");
		if (animation.Movie)
		{
			text.Append(CultureInfo.InvariantCulture, $"movie length={Math.Max(1, animation.FrameCount != 0 ? animation.FrameCount : animation.Frames.Count != 0 ? animation.Frames.Count : 100)}\n");
			foreach (var item in animation.MovieItems)
				text.Append("actor").Value(item.Kind).Value(item.Name).Block(item.MovieFrameIds().Select(time => string.Create(CultureInfo.InvariantCulture, $"{time} {item.Frames[time]}")));
		}
		else
		{
			foreach (var frame in animation.Frames)
				(frame.Duration % Tick == 0 ? text.Append("frame").Named("wait", Math.Max(0, frame.Duration / Tick - 1), 0) : text.Append("frame").Named("time", frame.Duration)).Block(Rows(frame, animation.SingleDir));
		}
		if (animation.Script != "")
			text.Append("script").Block(ApxText.Lines(animation.Script));
		return ByteText.Encode(text.ToString());
	}

	/// <summary>Reads an animation.</summary>
	/// <param name="data">The bytes of the file.</param>
	/// <returns>The animation.</returns>
	public static Animation Decode(byte[] data)
	{
		var animation = new Animation { Raw = [.. data], Own = true };
		var elements = ApxText.Read(data, ApxText.AnimationHeader);
		animation.SingleDir = elements.Exists(element => element.Name == "onedirection");
		foreach (var element in elements)
		{
			switch (element.Name)
			{
				case FileAbout.Element:
					animation.About = FileAbout.Read(element);
					break;
				case "loop":
					animation.Loop = true;
					break;
				case "continuous":
					animation.Continuous = true;
					break;
				case "antialias":
					animation.Antialias = true;
					break;
				case "rotateprojectile":
					animation.RotateProjectile = true;
					break;
				case "smooth":
					animation.Smooth = true;
					break;
				case "layer":
					(animation.HasLayer, animation.Layer) = (true, GoNumber.Atoi(element.Value(0)));
					break;
				case "next":
					animation.NextAni = element.Value(0);
					break;
				case "use" when element.Value(0) != "" && !animation.Uses.Contains(element.Value(0), StringComparer.OrdinalIgnoreCase):
					animation.Uses.Add(element.Value(0));
					break;
				case "default" when element.Values.Count > 1:
					if (!animation.Defaults.ContainsKey(element.Values[0]))
						animation.DefaultOrder.Add(element.Values[0]);
					animation.Defaults[element.Values[0]] = element.Values[1];
					break;
				case "sprite" when element.Values.Count > 1:
					var sprite = ReadSprite(element);
					if (animation.Sprites.TryAdd(sprite.Index, sprite))
						animation.Order.Add(sprite.Index);
					break;
				case "attach" when element.Values.Count > 1 && animation.Sprites.TryGetValue(GoNumber.Atoi(element.Values[0]), out var parent):
					var attach = new Attach(GoNumber.Atoi(element.Values[1]), Point(element.Text("at")));
					if (element.Values.Contains("behind"))
						parent.Attached.Insert(parent.AttachBehind++, attach);
					else
						parent.Attached.Add(attach);
					break;
				case "movie":
					(animation.Movie, animation.FrameCount) = (true, Math.Max(1, element.Whole("length", 100)));
					break;
				case "actor" when element.Block is { } keys:
					animation.MovieItems.Add(ReadActor(element, keys, animation.MovieItems.Count));
					break;
				case "frame":
					animation.Frames.Add(ReadFrame(element));
					break;
				case "script" when element.Block is { } script:
					animation.Script = string.Join('\n', script).TrimEnd('\n');
					break;
			}
		}
		return animation;
	}

	private static void AppendSprite(StringBuilder text, Sprite sprite)
	{
		text.Append(CultureInfo.InvariantCulture, $"sprite {sprite.Index}").Value(sprite.Type == "CUSTOM" ? sprite.CustomImage : sprite.Type);
		text.Append(CultureInfo.InvariantCulture, $" at={sprite.Left},{sprite.Top} size={sprite.Width},{sprite.Height}").Named("name", sprite.Comment, "");
		foreach (var (key, value) in new[] { ("zoom", sprite.Zoom), ("stretchx", sprite.XScale), ("stretchy", sprite.YScale) })
			if (value != 0)
				text.Named(key, value, 1);
		text.Named("rotate", Math.Round(sprite.Rotation * HalfTurn / 180, RotationDigits), 0);
		if (sprite.ColorEffect is { } color)
			text.Named("color", string.Join(',', color.Select(GoNumber.FormatPlain)));
		if (sprite.Mode is { } mode)
			text.Named("mode", mode);
		text.Append('\n');
	}

	private static Sprite ReadSprite(ApxElement element)
	{
		var (at, size) = (Point(element.Text("at")), Point(element.Text("size")));
		var custom = Animation.IsCustomType(element.Values[1]);
		var sprite = new Sprite
		{
			Index = GoNumber.Atoi(element.Values[0]),
			Type = custom ? "CUSTOM" : element.Values[1],
			CustomImage = custom ? element.Values[1] : "",
			Left = at.X,
			Top = at.Y,
			Width = Math.Max(0, size.X),
			Height = Math.Max(0, size.Y),
			Comment = element.Text("name"),
			Rotation = element.Number("rotate") * 180 / HalfTurn,
		};
		if (element.Text("zoom") != "")
			sprite.Zoom = element.Number("zoom");
		if (element.Text("stretchx") != "")
			sprite.XScale = element.Number("stretchx");
		if (element.Text("stretchy") != "")
			sprite.YScale = element.Number("stretchy");
		if (element.Text("color") != "")
			sprite.ColorEffect = element.Numbers("color", 4);
		if (element.Text("mode") != "")
			sprite.Mode = element.Whole("mode");
		return sprite;
	}

	private static MovieItem ReadActor(ApxElement element, List<string> keys, int id)
	{
		var item = new MovieItem { Id = id, Kind = element.Value(0).ToUpperInvariant(), Name = element.Value(1) };
		foreach (var key in keys)
			if (key.Trim().Split(' ', 2) is { Length: 2 } parts)
				item.Frames[GoNumber.Atoi(parts[0])] = parts[1].Trim();
		return item;
	}

	private static IEnumerable<string> Rows(Frame frame, bool single)
	{
		for (var direction = 0; direction < (single ? 1 : 4); direction++)
		{
			if (frame.Dirs[direction] is not { Count: > 0 } pieces)
				continue;
			var row = new StringBuilder(single ? "all" : Directions[direction]);
			foreach (var piece in pieces)
				row.Value(piece.SpriteIndex < 0 ? piece.SpriteName : piece.SpriteIndex.ToString(CultureInfo.InvariantCulture)).Append(CultureInfo.InvariantCulture, $" {piece.XOffset},{piece.YOffset}");
			yield return row.ToString();
		}
		foreach (var sound in frame.Sounds)
			yield return new StringBuilder("sound").Value(sound.FileName).Append(" at=").Append(GoNumber.FormatPlain(sound.XOffset / 16)).Append(',').Append(GoNumber.FormatPlain(sound.YOffset / 16)).Named("after", Math.Max(1, sound.Tag) - 1, 0).ToString();
		foreach (var mark in frame.Marks.Where(mark => !single || mark.Direction <= 0))
		{
			var row = new StringBuilder(Marks[(int)mark.Kind]).Value(mark.Name);
			if (mark.Kind != FrameMarkKind.Event)
				row.Append(single || mark.Direction < 0 ? "" : " " + Directions[mark.Direction]).Append(CultureInfo.InvariantCulture, $" at={mark.X},{mark.Y}");
			if (mark.Kind == FrameMarkKind.Hit)
				row.Append(CultureInfo.InvariantCulture, $" size={mark.Width},{mark.Height}");
			yield return row.ToString();
		}
	}

	private static Frame ReadFrame(ApxElement element)
	{
		var frame = new Frame { Duration = element.Whole("time") is > 0 and var time ? time : Tick * (1 + Math.Max(0, element.Whole("wait"))) };
		for (var direction = 0; direction < 4; direction++)
			frame.Dirs[direction] = [];
		foreach (var row in element.Block ?? [])
		{
			if (ApxText.Line(row) is not { } line)
				continue;
			if (line.Name == "sound")
			{
				var at = line.Text("at") == "" ? [1.5, 2] : line.Numbers("at", 2);
				frame.Sounds.Add(new Sound { FileName = line.Value(0), XOffset = at[0] * 16, YOffset = at[1] * 16, Tag = 1 + Math.Max(0, line.Whole("after")) });
				continue;
			}
			if (Array.IndexOf(Marks, line.Name) is >= 0 and var kind)
			{
				var (place, size) = (Point(line.Text("at")), Point(line.Text("size")));
				if (line.Value(0) != "")
					frame.Marks.Add(new FrameMark { Kind = (FrameMarkKind)kind, Name = line.Value(0), Direction = Array.IndexOf(Directions, line.Value(1)), X = place.X, Y = place.Y, Width = Math.Max(0, size.X), Height = Math.Max(0, size.Y) });
				continue;
			}
			var direction = line.Name == "all" ? 0 : Array.IndexOf(Directions, line.Name);
			if (direction < 0)
				continue;
			for (var index = 0; index + 1 < line.Values.Count; index += 2)
			{
				var offset = Point(line.Values[index + 1]);
				var number = GoNumber.TryParseInteger(line.Values[index], out var sprite);
				frame.Dirs[direction].Add(new Piece { SpriteIndex = number ? sprite : -1, SpriteName = number ? "" : line.Values[index], XOffset = offset.X, YOffset = offset.Y });
			}
		}
		return frame;
	}

	private static PointI Point(string text) => text.Split(',') is { Length: > 1 } parts ? new PointI(GoNumber.Atoi(parts[0]), GoNumber.Atoi(parts[1])) : default;
}
