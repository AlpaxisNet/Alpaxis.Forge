using System;
using System.Collections.Generic;
using Alpaxis.Forge.Geometry;
using Alpaxis.Forge.Theme;
using Alpaxis.Forge.UI.Toolkit;

namespace Alpaxis.Forge.UI.App;

public sealed partial class ForgeEditor
{
	private bool AnyModal() => AnyDialogOpen() || _shotOpen || UpdateOpen;



	/// <summary>The x position of the player in play mode.</summary>
	public double PlayX { get; set; }

	/// <summary>The y position of the player in play mode.</summary>
	public double PlayY { get; set; }

	partial void DrawParticle(UiContext c, RectI r);

	private static List<UtilityButton> McpButtons() => [];
}
