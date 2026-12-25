using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Alpaxis.Forge.Text;

namespace Alpaxis.Forge.Levels;

/// <summary>Named spots, and what of a level only the Alpaxis format can hold.</summary>
public static class LevelSpots
{
	private const int NamedInLoss = 4;

	/// <summary>The ways a player can look, numbered as in scripts.</summary>
	public static string[] Directions { get; } = ["up", "left", "down", "right"];

	/// <summary>Tells whether a text can name a spot: letters, digits, <c>_</c> and <c>-</c>.</summary>
	/// <param name="name">The text.</param>
	/// <returns>True when it can.</returns>
	public static bool IsName(string name) => name != "" && name.All(character => char.IsAsciiLetterOrDigit(character) || character is '_' or '-');

	/// <summary>Finds a spot by its name; the first of two equal names counts.</summary>
	/// <param name="objects">The objects of one level.</param>
	/// <param name="name">The name.</param>
	/// <returns>The spot; null when there is none.</returns>
	public static LevelObject? Find(IEnumerable<LevelObject> objects, string name) => name == "" ? null : objects.FirstOrDefault(item => item.Type == LevelObjectKind.Spot && item.Spot == name);

	/// <summary>Finds a name for a spot that no other one has.</summary>
	/// <param name="objects">The other objects of the level.</param>
	/// <param name="wish">The name to begin with; a number is added or raised when it is taken.</param>
	/// <returns>The name.</returns>
	public static string FreeName(IEnumerable<LevelObject> objects, string wish)
	{
		var taken = objects.Where(item => item.Type == LevelObjectKind.Spot).Select(item => item.Spot).ToHashSet(StringComparer.Ordinal);
		if (wish != "" && !taken.Contains(wish))
			return wish;
		var stem = wish.TrimEnd('0', '1', '2', '3', '4', '5', '6', '7', '8', '9');
		stem = stem == "" ? "spot" : stem;
		for (var number = 1; ; number++)
			if (stem + number.ToString(CultureInfo.InvariantCulture) is var name && !taken.Contains(name))
				return name;
	}

	/// <summary>Splits the name of a level and the spot behind it, as in <c>town.apx#front_door</c>; only a name of an Alpaxis level has a spot.</summary>
	/// <param name="name">The name.</param>
	/// <returns>The level and the spot, which is empty without one.</returns>
	public static (string Level, string Spot) Split(string name) => name.LastIndexOf('#') is > 0 and var at && GoPath.Ext(name[..at]).Equals(ApxFormat.Extension, StringComparison.OrdinalIgnoreCase) ? (name[..at], name[(at + 1)..]) : (name, "");

	/// <summary>Tells whether only the Alpaxis format can hold an object.</summary>
	/// <param name="item">The object.</param>
	/// <returns>True for a spot, a note and a link to a spot.</returns>
	public static bool NeedsOwn(LevelObject item) => item.Type is LevelObjectKind.Spot or LevelObjectKind.Note || item.Spot != "";

	/// <summary>Counts and names things for a message.</summary>
	/// <param name="names">Their names.</param>
	/// <param name="one">What one of them is called.</param>
	/// <param name="more">What several are called.</param>
	/// <returns>The phrase, such as "2 spots (door, well)".</returns>
	internal static string Phrase(List<string> names, string one, string more) => string.Create(CultureInfo.InvariantCulture, $"{names.Count} {(names.Count == 1 ? one : more)} ({string.Join(", ", names.Take(NamedInLoss))}{(names.Count > NamedInLoss ? ", ..." : "")})");

	/// <summary>Names what an older format would leave out.</summary>
	/// <param name="objects">The objects that are written.</param>
	/// <returns>One phrase for each kind of thing; none when nothing is lost.</returns>
	public static List<string> Lost(IEnumerable<LevelObject> objects)
	{
		var needs = objects.Where(NeedsOwn).ToList();
		var (spots, links, notes) = (needs.Where(item => item.Type == LevelObjectKind.Spot).Select(item => item.Spot).ToList(), needs.Where(item => item.Type == LevelObjectKind.Link).Select(item => item.NextLevel + "#" + item.Spot).ToList(), needs.Count(item => item.Type == LevelObjectKind.Note));
		var lost = new List<string>();
		if (spots.Count > 0)
			lost.Add(Phrase(spots, "spot", "spots"));
		if (links.Count > 0)
			lost.Add(Phrase(links, "link to a spot", "links to spots"));
		if (notes > 0)
			lost.Add(string.Create(CultureInfo.InvariantCulture, $"{notes} {(notes == 1 ? "note" : "notes")}"));
		return lost;
	}
}
