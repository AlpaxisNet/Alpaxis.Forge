namespace Alpaxis.Forge.Gani;

/// <summary>A hit box, a named point or an event of a frame; only the Alpaxis format holds them.</summary>
public sealed class FrameMark
{
	/// <summary>The hit box where someone can be hit; every other box hits.</summary>
	public const string Body = "body";

	/// <summary>What the mark is.</summary>
	public FrameMarkKind Kind { get; set; }

	/// <summary>The name of the box, point or event.</summary>
	public string Name { get; set; } = "";

	/// <summary>The direction it counts for: up, left, down, right; -1 for all of them. An event has none.</summary>
	public int Direction { get; set; } = -1;

	/// <summary>The left edge of a box or the place of a point, in pixels from the origin of the animation.</summary>
	public int X { get; set; }

	/// <summary>The top edge of a box or the place of a point, in pixels from the origin of the animation.</summary>
	public int Y { get; set; }

	/// <summary>The width of a box.</summary>
	public int Width { get; set; }

	/// <summary>The height of a box.</summary>
	public int Height { get; set; }

	/// <summary>Whether another mark is the same thing in another frame.</summary>
	/// <param name="other">The other mark.</param>
	/// <returns>True when kind, name and direction are equal.</returns>
	public bool Same(FrameMark other) => (Kind, Name, Direction) == (other.Kind, other.Name, other.Direction);

	/// <summary>Makes an independent copy.</summary>
	/// <returns>The copy.</returns>
	public FrameMark Clone() => (FrameMark)MemberwiseClone();
}
