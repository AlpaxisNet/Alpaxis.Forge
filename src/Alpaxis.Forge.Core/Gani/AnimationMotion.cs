using System;
using System.Collections.Generic;
using System.Linq;
using Alpaxis.Forge.Geometry;
using Alpaxis.Forge.Numerics;

namespace Alpaxis.Forge.Gani;

/// <summary>Where sprites and points of an animation are between two frames; without <see cref="Animation.Smooth"/> they stay until the next frame.</summary>
public static class AnimationMotion
{
	/// <summary>How far a time lies between the frame shown then and the next one.</summary>
	/// <param name="animation">The animation.</param>
	/// <param name="milliseconds">The time since the start.</param>
	/// <returns>From 0 up to 1; always 0 without smooth movement.</returns>
	public static double PartAt(this Animation animation, int milliseconds)
	{
		if (!animation.Smooth)
			return 0;
		if (animation.Loop)
			milliseconds %= animation.TotalDuration();
		foreach (var frame in animation.Frames)
		{
			if (milliseconds < frame.Duration)
				return (double)milliseconds / frame.Duration;
			milliseconds -= frame.Duration;
		}
		return 0;
	}

	/// <summary>The sprites of a frame, on their way to the next frame. A sprite goes to the place of the same sprite there, the second one of a number to the second one and so on; one that is missing there stays where it is.</summary>
	/// <param name="animation">The animation.</param>
	/// <param name="frame">The frame.</param>
	/// <param name="direction">The direction.</param>
	/// <param name="part">How far the time is between this frame and the next one.</param>
	/// <returns>The pieces in drawing order.</returns>
	public static List<Piece> PiecesAt(this Animation animation, int frame, int direction, double part = 0)
	{
		direction = animation.SingleDir ? 0 : direction;
		var pieces = animation.Frames[frame].Dirs[direction];
		if (part <= 0 || Next(animation, frame) is not { } next)
			return pieces;
		var targets = next.Dirs[direction].GroupBy(piece => (piece.SpriteIndex, piece.SpriteName)).ToDictionary(group => group.Key, group => new Queue<Piece>(group));
		return [.. pieces.Select(piece =>
		{
			if (!targets.TryGetValue((piece.SpriteIndex, piece.SpriteName), out var queue) || !queue.TryDequeue(out var target))
				return piece;
			var moved = piece.Clone();
			(moved.XOffset, moved.YOffset) = (Between(piece.XOffset, target.XOffset, part), Between(piece.YOffset, target.YOffset, part));
			return moved;
		})];
	}

	/// <summary>The marks of a frame that count for a direction.</summary>
	/// <param name="animation">The animation.</param>
	/// <param name="frame">The frame.</param>
	/// <param name="direction">The direction.</param>
	/// <returns>The marks in file order.</returns>
	public static IEnumerable<FrameMark> MarksAt(this Animation animation, int frame, int direction) => animation.Frames[frame].Marks.Where(mark => mark.Direction < 0 || mark.Direction == (animation.SingleDir ? 0 : direction));

	/// <summary>The place of a named point. A frame without the point keeps the place of the last frame that has it.</summary>
	/// <param name="animation">The animation.</param>
	/// <param name="name">The name of the point.</param>
	/// <param name="frame">The frame.</param>
	/// <param name="direction">The direction.</param>
	/// <param name="part">How far the time is between this frame and the next one.</param>
	/// <returns>The place in pixels from the origin; null when no frame up to this one has the point.</returns>
	public static PointI? PointAt(this Animation animation, string name, int frame, int direction, double part = 0)
	{
		FrameMark? In(int index) => animation.MarksAt(index, direction).LastOrDefault(mark => mark.Kind == FrameMarkKind.Point && mark.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
		for (var index = Math.Min(frame, animation.Frames.Count - 1); index >= 0; index--)
		{
			if (In(index) is not { } point)
				continue;
			var next = part > 0 && Next(animation, frame) is { } after ? In(animation.Frames.IndexOf(after)) ?? point : point;
			return new PointI(Between(point.X, next.X, part), Between(point.Y, next.Y, part));
		}
		return null;
	}

	/// <summary>Cuts the frames of an animation with smooth movement into steps, for pictures that are shown one after the other.</summary>
	/// <param name="animation">The animation.</param>
	/// <param name="milliseconds">The shortest step.</param>
	/// <returns>A copy without smooth movement that looks the same, or the animation itself when it has none.</returns>
	public static Animation InSteps(this Animation animation, int milliseconds)
	{
		if (!animation.Smooth)
			return animation;
		var copy = animation.Clone();
		(copy.Smooth, copy.Frames) = (false, []);
		for (var index = 0; index < animation.Frames.Count; index++)
		{
			var length = animation.Frames[index].Duration;
			var steps = Math.Max(1, length / milliseconds);
			for (var step = 0; step < steps; step++)
			{
				var frame = animation.Frames[index].Clone();
				frame.Duration = length * (step + 1) / steps - length * step / steps;
				for (var direction = 0; direction < (animation.SingleDir ? 1 : 4); direction++)
					frame.Dirs[direction] = [.. animation.PiecesAt(index, direction, (double)step / steps).Select(piece => piece.Clone())];
				if (step > 0)
					(frame.Sounds, frame.Marks) = ([], []);
				copy.Frames.Add(frame);
			}
		}
		return copy;
	}

	private static Frame? Next(Animation animation, int frame) => !animation.Smooth ? null : frame + 1 < animation.Frames.Count ? animation.Frames[frame + 1] : animation.Loop && animation.Frames.Count > 1 ? animation.Frames[0] : null;

	private static int Between(int from, int to, double part) => from + GoMath.RoundToInt((to - from) * part);
}
