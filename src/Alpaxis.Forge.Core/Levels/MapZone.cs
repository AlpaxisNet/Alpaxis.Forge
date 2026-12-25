using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using Alpaxis.Forge.Formats;

namespace Alpaxis.Forge.Levels;

/// <summary>A block of levels of a map with a name and settings.</summary>
/// <param name="Name">The name, which players can be shown.</param>
/// <param name="Left">The first column, counted from 1.</param>
/// <param name="Top">The first row, counted from 1.</param>
/// <param name="Right">The last column.</param>
/// <param name="Bottom">The last row.</param>
/// <param name="Settings">What the levels in it take over.</param>
public sealed record MapZone(string Name, int Left, int Top, int Right, int Bottom, LevelSettings Settings)
{
	/// <summary>Whether a level is in the zone.</summary>
	/// <param name="column">Its column, counted from 0.</param>
	/// <param name="row">Its row, counted from 0.</param>
	/// <returns>True when it is.</returns>
	public bool Has(int column, int row) => column + 1 >= Left && column + 1 <= Right && row + 1 >= Top && row + 1 <= Bottom;

	/// <summary>The zone a level is in; where zones overlap the last one counts.</summary>
	/// <param name="zones">The zones of the map.</param>
	/// <param name="column">The column of the level, counted from 0.</param>
	/// <param name="row">The row of the level, counted from 0.</param>
	/// <returns>The zone, or null.</returns>
	public static MapZone? At(List<MapZone> zones, int column, int row) => zones.FindLast(zone => zone.Has(column, row));

	/// <summary>Reads a zone; null when its place cannot be read.</summary>
	/// <param name="element">The element.</param>
	/// <returns>The zone.</returns>
	internal static MapZone? Read(ApxElement element)
	{
		var (from, to) = (element.Numbers("from", 2), element.Numbers("to", 2));
		var (left, top, right, bottom) = ((int)Math.Min(from[0], to[0]), (int)Math.Min(from[1], to[1]), (int)Math.Max(from[0], to[0]), (int)Math.Max(from[1], to[1]));
		return left < 1 || top < 1 ? null : new MapZone(element.Value(0), left, top, right, bottom, LevelSettings.Read(element));
	}

	/// <summary>Writes the zone as a line.</summary>
	/// <param name="text">The text to write to.</param>
	internal void Write(StringBuilder text) => Settings.Write(text.Append("zone").Value(Name).Append(CultureInfo.InvariantCulture, $" from={Left},{Top} to={Right},{Bottom}")).Append('\n');
}
