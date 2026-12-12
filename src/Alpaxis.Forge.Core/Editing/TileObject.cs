using System.Collections.Generic;

namespace Alpaxis.Forge.Editing;

/// <summary>A stamp of tiles that can be placed in a level.</summary>
public sealed class TileObject
{
	/// <summary>Width in tiles.</summary>
	public int Width { get; set; }

	/// <summary>Height in tiles.</summary>
	public int Height { get; set; }

	/// <summary>The tile indices by row; -1 is empty.</summary>
	public List<List<int>> Tiles { get; set; } = [];
}
