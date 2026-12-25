using System.Text;
using Alpaxis.Forge.Formats;
using Alpaxis.Forge.Text;

namespace Alpaxis.Forge.Levels;

/// <summary>A place that is shown on the map screen of players.</summary>
/// <param name="Name">The text beside it.</param>
/// <param name="Level">The file name of the level it is in.</param>
/// <param name="X">Its column in the level, in tiles.</param>
/// <param name="Y">Its row in the level, in tiles.</param>
/// <param name="Icon">The picture; empty for the usual one.</param>
public sealed record MapMark(string Name, string Level, double X, double Y, string Icon)
{
	/// <summary>Reads a mark; null when it names no level.</summary>
	/// <param name="element">The element.</param>
	/// <returns>The mark.</returns>
	internal static MapMark? Read(ApxElement element) => element.Text("level") is { Length: > 0 } level ? new MapMark(element.Value(0), level, element.Number("x"), element.Number("y"), element.Text("icon")) : null;

	/// <summary>Writes the mark as a line.</summary>
	/// <param name="text">The text to write to.</param>
	internal void Write(StringBuilder text) => text.Append("mark").Value(Name).Named("level", Level).Append(" x=").Append(GoNumber.FormatCoordinate(X)).Append(" y=").Append(GoNumber.FormatCoordinate(Y)).Named("icon", Icon, "").Append('\n');
}
