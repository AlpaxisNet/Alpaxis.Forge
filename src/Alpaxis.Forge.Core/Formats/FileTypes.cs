using System;
using System.Collections.Generic;
using System.Linq;
using Alpaxis.Forge.Levels;
using Alpaxis.Forge.Text;

namespace Alpaxis.Forge.Formats;

/// <summary>Tells the kinds of files apart by their names. New files get the Alpaxis extensions; the older ones are still read and written.</summary>
public static class FileTypes
{
	/// <summary>The extension of Alpaxis animations.</summary>
	public const string Animation = ".apa";

	/// <summary>The extension of older animations.</summary>
	public const string OldAnimation = ".gani";

	/// <summary>The extension of Alpaxis maps.</summary>
	public const string Map = ".apm";

	/// <summary>The extension of older maps.</summary>
	public const string OldMap = ".gmap";

	/// <summary>The extension of older text levels.</summary>
	public const string OldLevel = ".nw";

	/// <summary>The extension of update packages.</summary>
	public const string Package = ".apu";

	/// <summary>The extension of older update packages.</summary>
	public const string OldPackage = ".gupd";

	/// <summary>Every extension of a level, the Alpaxis one first.</summary>
	public static string[] Levels { get; } = [ApxFormat.Extension, OldLevel, LegacyFormat.ClassicExtension, ".zelda"];

	/// <summary>Every extension the editors open.</summary>
	public static string[] All { get; } = [.. Levels, Map, OldMap, Animation, OldAnimation, AptFormat.Extension, Package];

	/// <summary>Tells whether a file is a level.</summary>
	/// <param name="name">Its name or path.</param>
	/// <returns>True for a level.</returns>
	public static bool IsLevel(string name) => Levels.Contains(GoPath.Ext(name), StringComparer.OrdinalIgnoreCase);

	/// <summary>Tells whether a file is an update package.</summary>
	/// <param name="name">Its name or path.</param>
	/// <returns>True for a package.</returns>
	public static bool IsPackage(string name) => GoPath.Ext(name).Equals(Package, StringComparison.OrdinalIgnoreCase) || IsOldPackage(name);

	/// <summary>Tells whether a file is an older update package.</summary>
	/// <param name="name">Its name or path.</param>
	/// <returns>True for an older package.</returns>
	public static bool IsOldPackage(string name) => GoPath.Ext(name).Equals(OldPackage, StringComparison.OrdinalIgnoreCase);

	/// <summary>Tells whether a file is a map of levels.</summary>
	/// <param name="name">Its name or path.</param>
	/// <returns>True for a map.</returns>
	public static bool IsMap(string name) => GoPath.Ext(name) is var extension && (extension.Equals(Map, StringComparison.OrdinalIgnoreCase) || extension.Equals(OldMap, StringComparison.OrdinalIgnoreCase));

	/// <summary>Tells whether a file is an animation.</summary>
	/// <param name="name">Its name or path.</param>
	/// <returns>True for an animation.</returns>
	public static bool IsAnimation(string name) => GoPath.Ext(name) is var extension && (extension.Equals(Animation, StringComparison.OrdinalIgnoreCase) || extension.Equals(OldAnimation, StringComparison.OrdinalIgnoreCase));

	/// <summary>The files an animation's name in a script may mean, whatever its extension; the first that exists counts.</summary>
	/// <param name="name">The name, with or without an extension.</param>
	/// <returns>The file names.</returns>
	public static string[] AnimationFiles(string name) => [AnimationName(name) + Animation, AnimationName(name) + OldAnimation];

	/// <summary>The name of an animation as scripts write it, without its extension.</summary>
	/// <param name="name">The file name.</param>
	/// <returns>The name.</returns>
	public static string AnimationName(string name) => IsAnimation(name) ? name[..^GoPath.Ext(name).Length] : name;

	/// <summary>The file types a file can be saved as, the one it has now first; none for files of other kinds.</summary>
	/// <param name="name">The name it would be saved under.</param>
	/// <returns>What each type is called, and its extension.</returns>
	public static IReadOnlyList<(string Label, string Extension)> SaveChoices(string name)
	{
		(string Label, string Extension)[] choices = IsAnimation(name) ? [("Alpaxis animation", Animation), ("Older animation", OldAnimation)] : IsMap(name) ? [("Alpaxis map", Map), ("Older map", OldMap)] : IsLevel(name) ? [("Alpaxis level", ApxFormat.Extension), ("Older level", OldLevel)] : [];
		return [.. choices.OrderBy(choice => !choice.Extension.Equals(GoPath.Ext(name), StringComparison.OrdinalIgnoreCase))];
	}

	/// <summary>The format a level is written in under a name.</summary>
	/// <param name="name">The name or path of the file.</param>
	/// <param name="other">The format for a name that says nothing.</param>
	/// <returns>The name of the format.</returns>
	public static string LevelFormatOf(string name, string other) => IsLevel(name) ? GoPath.Ext(name)[1..].ToLowerInvariant() : other;
}
