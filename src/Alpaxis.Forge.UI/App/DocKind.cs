namespace Alpaxis.Forge.UI.App;

/// <summary>The type of an open document.</summary>
public enum DocKind
{
	/// <summary>A level or map.</summary>
	Level,

	/// <summary>A Gani animation.</summary>
	Gani,

	/// <summary>The particle emulator.</summary>
	Particle,

	/// <summary>The level generator.</summary>
	LevelGen,

	/// <summary>The map generator.</summary>
	MapGen,

	/// <summary>The setshape editor.</summary>
	Setshape,

	/// <summary>What the tiles of a sheet do.</summary>
	Tileset,

	/// <summary>An update package.</summary>
	Package,

	/// <summary>The code beautifier.</summary>
	Beautify,

	/// <summary>A script.</summary>
	Script,

	/// <summary>The motion importer.</summary>
	Motion,

	/// <summary>A picture that is only looked at.</summary>
	Picture,

	/// <summary>The converter of older files to the Alpaxis formats.</summary>
	Convert,

	/// <summary>Something of a server that is a tab or a window: its player list, or its backup and sync.</summary>
	Panel,
}
