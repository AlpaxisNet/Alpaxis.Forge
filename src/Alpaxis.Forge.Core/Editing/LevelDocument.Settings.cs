using System.Collections.Generic;
using System.Linq;
using Alpaxis.Forge.Formats;
using Alpaxis.Forge.Levels;

namespace Alpaxis.Forge.Editing;

/// <summary>What settings belong to.</summary>
public enum SettingsOwner
{
	/// <summary>The level.</summary>
	Level,

	/// <summary>Every level of the map.</summary>
	Map,

	/// <summary>A zone of the map.</summary>
	Zone,

	/// <summary>A level of the map.</summary>
	Member,

	/// <summary>A mark on the map; it has a place and a name, but no settings.</summary>
	Mark,
}

public sealed partial class LevelDocument
{
	/// <summary>Everything in the document that can be set: a level only itself; a map itself, its zones, its marks and its loaded levels.</summary>
	/// <returns>The owners, with the index among the zones or levels.</returns>
	public IEnumerable<(SettingsOwner Owner, int Index)> SettingsOwners() => GMap is null
		? [(SettingsOwner.Level, 0)]
		: [(SettingsOwner.Map, 0), .. Enumerable.Range(0, GMap.Zones.Count).Select(index => (SettingsOwner.Zone, index)), .. Enumerable.Range(0, GMap.Marks.Count).Select(index => (SettingsOwner.Mark, index)), .. Enumerable.Range(0, Members.Count).Where(index => Members[index].Level is not null).Select(index => (SettingsOwner.Member, index))];

	/// <summary>Whether the format of an owner can hold settings.</summary>
	/// <param name="owner">The kind of owner.</param>
	/// <param name="index">Which one of its kind.</param>
	/// <returns>True for the Alpaxis formats.</returns>
	public bool HoldsSettings(SettingsOwner owner, int index) => owner switch { SettingsOwner.Level => Level.Own, SettingsOwner.Member => index < Members.Count && Members[index].Level is { Own: true }, SettingsOwner.Mark => false, _ => GMap is { Own: true } };

	/// <summary>The settings an owner sets itself.</summary>
	/// <param name="owner">The kind of owner.</param>
	/// <param name="index">Which one of its kind.</param>
	/// <returns>The settings.</returns>
	public LevelSettings SettingsOf(SettingsOwner owner, int index) => owner switch
	{
		SettingsOwner.Level => Level.Settings,
		SettingsOwner.Member => index < Members.Count && Members[index].Level is { } member ? member.Settings : LevelSettings.None,
		SettingsOwner.Zone => GMap is { } map && index < map.Zones.Count ? map.Zones[index].Settings : LevelSettings.None,
		SettingsOwner.Mark => LevelSettings.None,
		_ => GMap?.Defaults ?? LevelSettings.None,
	};

	/// <summary>What an owner takes over where it sets nothing itself.</summary>
	/// <param name="owner">The kind of owner.</param>
	/// <param name="index">Which one of its kind.</param>
	/// <returns>The settings of its zone and its map together.</returns>
	public LevelSettings SettingsBelow(SettingsOwner owner, int index) => GMap is not { } map ? LevelSettings.None : owner switch
	{
		SettingsOwner.Zone => map.Defaults,
		SettingsOwner.Member when index < Members.Count => (MapZone.At(map.Zones, Members[index].X, Members[index].Y)?.Settings ?? LevelSettings.None).Over(map.Defaults),
		_ => LevelSettings.None,
	};

	/// <summary>The settings in force at a tile; a level in an older format has none.</summary>
	/// <param name="x">The tile, horizontally.</param>
	/// <param name="y">The tile, vertically.</param>
	/// <returns>The settings of the level there, with what it takes over.</returns>
	public LevelSettings SettingsAt(double x, double y) => GMap is null ? Level.Settings : MemberAt(x, y) is >= 0 and var index && Members[index].Level!.Own ? SettingsOf(SettingsOwner.Member, index).Over(SettingsBelow(SettingsOwner.Member, index)) : LevelSettings.None;

	/// <summary>What the file of an owner says about itself.</summary>
	/// <param name="owner">The kind of owner.</param>
	/// <param name="index">Which one of its kind.</param>
	/// <returns>The author and the text; nothing for a zone or a mark, which have no file.</returns>
	public FileAbout AboutOf(SettingsOwner owner, int index) => owner switch { SettingsOwner.Level => Level.About, SettingsOwner.Member when index < Members.Count && Members[index].Level is { } member => member.About, SettingsOwner.Map when GMap is { } map => map.About, _ => FileAbout.None };

	/// <summary>Changes what the file of an owner says about itself.</summary>
	/// <param name="owner">The kind of owner.</param>
	/// <param name="index">Which one of its kind.</param>
	/// <param name="about">The new author and text.</param>
	public void SetAbout(SettingsOwner owner, int index, FileAbout about)
	{
		if (!HoldsSettings(owner, index) || owner is SettingsOwner.Zone or SettingsOwner.Mark || AboutOf(owner, index) == about)
			return;
		if (owner == SettingsOwner.Level)
			Level.About = about;
		else if (owner == SettingsOwner.Member)
			Members[index].Level!.About = about;
		else
			GMap!.About = about;
		Dirty = true;
		Touch();
	}

	/// <summary>Changes the settings of an owner.</summary>
	/// <param name="owner">The kind of owner.</param>
	/// <param name="index">Which one of its kind.</param>
	/// <param name="settings">The new settings.</param>
	public void SetSettings(SettingsOwner owner, int index, LevelSettings settings)
	{
		if (!HoldsSettings(owner, index) || SettingsOf(owner, index) == settings)
			return;
		if (owner == SettingsOwner.Level)
			Level.Settings = settings;
		else if (owner == SettingsOwner.Member)
			Members[index].Level!.Settings = settings;
		else if (owner == SettingsOwner.Zone)
			GMap!.Zones[index] = GMap.Zones[index] with { Settings = settings };
		else
			GMap!.Defaults = settings;
		Dirty = true;
		Touch();
	}
}
