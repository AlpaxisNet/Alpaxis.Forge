namespace Alpaxis.Forge.Gani;

/// <summary>What a mark in a frame of an animation is.</summary>
public enum FrameMarkKind
{
	/// <summary>A box that hits or can be hit.</summary>
	Hit,

	/// <summary>A place where other things are put.</summary>
	Point,

	/// <summary>A message to scripts at the moment the frame begins.</summary>
	Event,
}
