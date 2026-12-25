namespace Alpaxis.Forge.Levels;

/// <summary>A further tileset of a level, for the layers that name it.</summary>
/// <param name="Id">The number layers name it by, from 1.</param>
/// <param name="Name">The file name of its picture.</param>
/// <param name="Type">Which table tells its walls and water, as for the first tileset.</param>
public sealed record ExtraTileset(int Id, string Name, int Type);
