using System;
using System.Collections.Generic;
using Alpaxis.Forge.Geometry;
using Alpaxis.Forge.UI.Toolkit;

namespace Alpaxis.Forge.UI.App;

/// <summary>A window beside the main one.</summary>
public interface IForgeWindow
{
	/// <summary>Where its content begins on the screen, in device pixels.</summary>
	PointI Place { get; }

	/// <summary>Whether it can be resized by dragging its edges.</summary>
	bool CanResize { get; }

	/// <summary>Moves it on the screen.</summary>
	void MoveTo(PointI place);

	/// <summary>Sets its size in device pixels.</summary>
	void Resize(int width, int height);

	/// <summary>Names it.</summary>
	void SetTitle(string title);

	/// <summary>Brings it to the front.</summary>
	void Activate();

	/// <summary>Starts moving it with the pointer.</summary>
	void BeginMove();

	/// <summary>Minimizes it.</summary>
	void Minimize();

	/// <summary>Maximizes it, or restores it when it is maximized.</summary>
	void ToggleMaximize();

	/// <summary>Closes it.</summary>
	void Close();
}

/// <summary>What a new window shows and whom it tells.</summary>
/// <param name="Screen">What it draws.</param>
/// <param name="Place">Where it opens on the screen, in device pixels.</param>
/// <param name="Size">Its size in device pixels.</param>
/// <param name="Closed">Runs once it is closed.</param>
/// <param name="Dropped">Gets the files dropped on it.</param>
public sealed record WindowContent(IForgeScreen Screen, PointI Place, PointI Size, Action Closed, Action<IReadOnlyList<string>> Dropped);
