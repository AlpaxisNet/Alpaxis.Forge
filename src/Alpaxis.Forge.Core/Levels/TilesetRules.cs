using System;
using System.Collections.Generic;
using System.Linq;
using Alpaxis.Forge.Editing;
using Alpaxis.Forge.Formats;
using Alpaxis.Forge.Geometry;
using Alpaxis.Forge.Theme;

namespace Alpaxis.Forge.Levels;

/// <summary>A type of tile that a tileset defines itself.</summary>
/// <param name="Name">Its name.</param>
/// <param name="Like">The number of the built-in type it works as.</param>
/// <param name="Speed">What the walking speed on it is multiplied with.</param>
/// <param name="Color">Its color in the editor; null when the file has none.</param>
public sealed record OwnTileType(string Name, int Like, double Speed = 1, Rgba? Color = null);

/// <summary>Tiles of a sheet that take turns.</summary>
/// <param name="Area">The tiles of the first step, in tiles of the sheet.</param>
/// <param name="Steps">How many steps there are.</param>
/// <param name="Step">How far each step is from the one before.</param>
/// <param name="Time">How long each step is shown, in milliseconds.</param>
public sealed record TileAnimation(RectI Area, int Steps, PointI Step, int Time)
{
	/// <summary>Whether it has steps that are all on the sheet and are shown for a time.</summary>
	public bool Fits => Steps > 0 && Time > 0 && TilesetRules.Has(Area) && Step.X is > -TilesetRules.Columns and < TilesetRules.Columns && Step.Y is > -TilesetRules.Rows and < TilesetRules.Rows && Steps <= TilesetRules.Columns * TilesetRules.Rows && TilesetRules.Has(At(Steps - 1));

	/// <summary>The tiles of a step.</summary>
	/// <param name="step">The step, from 0.</param>
	/// <returns>Its place on the sheet.</returns>
	public RectI At(int step) => Area.Add(new PointI(Step.X * step, Step.Y * step));
}

/// <summary>What works on a thing that breaks.</summary>
[Flags]
public enum BreakBy
{
	/// <summary>Nothing.</summary>
	None = 0,

	/// <summary>A sword.</summary>
	Sword = 1,

	/// <summary>A bomb.</summary>
	Bomb = 2,

	/// <summary>Lifting it.</summary>
	Lift = 4,

	/// <summary>A horse that runs over it.</summary>
	Horse = 8,
}

/// <summary>A thing on a sheet that can break or be lifted.</summary>
/// <param name="Name">Its name.</param>
/// <param name="Area">Its tiles on the sheet.</param>
/// <param name="Left">The upper left tile of what is left of it.</param>
/// <param name="By">What works on it.</param>
/// <param name="Glove">The strength that lifting it needs.</param>
/// <param name="Carry">The sprite that is carried.</param>
/// <param name="Leaps">The effect when it breaks.</param>
public sealed record BreakableThing(string Name, RectI Area, PointI Left, BreakBy By, int Glove = 1, int Carry = 261, int Leaps = 0);

/// <summary>A breakable thing as it lies in a level.</summary>
/// <param name="Thing">What the .apt says of it.</param>
/// <param name="Area">Where it lies, in tiles.</param>
/// <param name="Tiles">Its tiles, row by row.</param>
/// <param name="Remains">The tiles that are left of it, row by row and turned as it is.</param>
public sealed record PlacedThing(BreakableThing Thing, RectI Area, int[] Tiles, int[] Remains);

/// <summary>What the tiles of a sheet do: the contents of an .apt file.</summary>
public sealed class TilesetRules
{
	/// <summary>The columns of a sheet, in tiles.</summary>
	public const int Columns = 128;

	/// <summary>The rows of a sheet, in tiles.</summary>
	public const int Rows = 32;

	/// <summary>The names of the built-in types, by their numbers.</summary>
	public static IReadOnlyDictionary<int, string> BuiltIn { get; } = new SortedDictionary<int, string>
	{
		[0] = "walkable", [2] = "hurt", [3] = "chair", [4] = "bed_top", [5] = "bed", [6] = "swamp", [7] = "lava_swamp", [8] = "near_water", [9] = "near_lava",
		[10] = "type10", [11] = "water", [12] = "lava", [20] = "throw_through", [21] = "jump_stone", [22] = "blocking",
	};

	/// <summary>The file name of the picture.</summary>
	public string Image { get; set; } = "";

	/// <summary>The built-in table everything starts with; null when every tile starts as walkable.</summary>
	public int? Like { get; set; }

	/// <summary>The tile that is shown where there is no level.</summary>
	public PointI Outside { get; set; }

	/// <summary>The types the file defines.</summary>
	public List<OwnTileType> Types { get; } = [];

	/// <summary>The type each tile was given, row by row; null where the start counts.</summary>
	public string?[] Painted { get; private init; } = new string?[Columns * Rows];

	/// <summary>The tiles that move.</summary>
	public List<TileAnimation> Animations { get; } = [];

	/// <summary>The things that break or can be lifted.</summary>
	public List<BreakableThing> Things { get; } = [];

	/// <summary>The lines that give tiles a type nobody defined; they do nothing and are kept.</summary>
	internal List<ApxElement> Undefined { get; } = [];

	/// <summary>The names of types that are used and not defined.</summary>
	public IReadOnlyList<string> UndefinedTypes => [.. Undefined.Select(element => element.Value(0)).Distinct(StringComparer.OrdinalIgnoreCase)];

	/// <summary>The number of a built-in type.</summary>
	/// <param name="type">Its name in any case, or its number as text.</param>
	/// <returns>The number; -1 when there is none.</returns>
	public static int BuiltInNumber(string type)
	{
		foreach (var (number, name) in BuiltIn)
			if (name.Equals(type, StringComparison.OrdinalIgnoreCase) || number.ToString(System.Globalization.CultureInfo.InvariantCulture) == type)
				return number;
		return -1;
	}

	/// <summary>Whether a tile is on the sheet.</summary>
	/// <param name="tile">Its column and row.</param>
	/// <returns>Whether it is.</returns>
	public static bool Has(PointI tile) => tile.X is >= 0 and < Columns && tile.Y is >= 0 and < Rows;

	/// <summary>Whether all tiles of an area are on the sheet.</summary>
	/// <param name="area">The area.</param>
	/// <returns>Whether they are.</returns>
	public static bool Has(RectI area) => area.Min.X >= 0 && area.Min.Y >= 0 && area.Max.X <= Columns && area.Max.Y <= Rows && area.Max.X > area.Min.X && area.Max.Y > area.Min.Y;

	/// <summary>The number of a tile as level files write it.</summary>
	/// <param name="tile">Its column and row.</param>
	/// <returns>The number.</returns>
	public static int FileNumber(PointI tile) => tile.X / 16 * 512 + tile.X % 16 + tile.Y * 16;

	/// <summary>The place of a tile on the sheet.</summary>
	/// <param name="number">Its number as level files write it.</param>
	/// <returns>Its column and row.</returns>
	public static PointI Place(int number) => new(number / 512 * 16 + number % 16, number / 16 % Rows);

	/// <summary>The name of the type of a tile.</summary>
	/// <param name="tile">Its column and row.</param>
	/// <returns>The name of an own or built-in type.</returns>
	public string TypeName(PointI tile) => !Has(tile) ? BuiltIn[0] : Painted[tile.Y * Columns + tile.X] ?? BuiltIn.GetValueOrDefault(StartOf(tile), BuiltIn[0]);

	/// <summary>The type a name stands for.</summary>
	/// <param name="name">The name, in any case.</param>
	/// <returns>The own type; null for a built-in one.</returns>
	public OwnTileType? OwnType(string name) => Types.Find(type => type.Name.Equals(name, StringComparison.OrdinalIgnoreCase));

	/// <summary>The number that says how a tile works.</summary>
	/// <param name="tile">Its column and row.</param>
	/// <returns>The number of a built-in type.</returns>
	public int TypeAt(PointI tile) => !Has(tile) ? 0 : Painted[tile.Y * Columns + tile.X] is { } name ? NumberOf(name) : StartOf(tile);

	/// <summary>The number of the built-in type that a type works as.</summary>
	/// <param name="name">The name of an own or built-in type.</param>
	/// <returns>The number.</returns>
	public int NumberOf(string name) => OwnType(name)?.Like ?? Math.Max(0, BuiltInNumber(name));

	/// <summary>The highest number the walking speed can be multiplied with.</summary>
	public const double FastestWalk = 10;

	/// <summary>What the walking speed on a tile is multiplied with.</summary>
	/// <param name="tile">Its column and row.</param>
	/// <returns>The factor.</returns>
	public double SpeedAt(PointI tile) => Has(tile) && Painted[tile.Y * Columns + tile.X] is { } name ? Math.Min(FastestWalk, OwnType(name)?.Speed ?? 1) : 1;

	/// <summary>Gives the tiles of an area a type.</summary>
	/// <param name="area">The tiles; what is outside the sheet is left out.</param>
	/// <param name="type">The name of an own or built-in type; null takes back what was painted.</param>
	/// <returns>Whether anything changed.</returns>
	public bool Paint(RectI area, string? type)
	{
		var changed = false;
		for (var y = Math.Max(0, area.Min.Y); y < Math.Min(Rows, area.Max.Y); y++)
			for (var x = Math.Max(0, area.Min.X); x < Math.Min(Columns, area.Max.X); x++)
				if (Painted[y * Columns + x] != type)
					(Painted[y * Columns + x], changed) = (type, true);
		return changed;
	}

	/// <summary>Adds an own type, or changes the one with that name, and gives it to the tiles that wait for it.</summary>
	/// <param name="type">The type.</param>
	public void Define(OwnTileType type)
	{
		if (Types.FindIndex(other => other.Name.Equals(type.Name, StringComparison.OrdinalIgnoreCase)) is >= 0 and var index)
			Types[index] = type;
		else
			Types.Add(type);
		foreach (var element in Undefined.Where(element => element.Value(0).Equals(type.Name, StringComparison.OrdinalIgnoreCase)).ToList())
		{
			Undefined.Remove(element);
			AptFormat.Paint(this, element);
		}
	}

	/// <summary>Renames an own type and everything that uses it.</summary>
	/// <param name="name">Its name.</param>
	/// <param name="type">What it becomes.</param>
	public void Change(string name, OwnTileType type)
	{
		if (Types.FindIndex(other => other.Name == name) is not (>= 0 and var index))
			return;
		Types[index] = type;
		for (var cell = 0; cell < Painted.Length; cell++)
			if (Painted[cell] == name)
				Painted[cell] = type.Name;
	}

	/// <summary>Removes an own type; its tiles go back to what they start as.</summary>
	/// <param name="name">Its name.</param>
	public void Remove(string name)
	{
		Types.RemoveAll(type => type.Name == name);
		for (var cell = 0; cell < Painted.Length; cell++)
			if (Painted[cell] == name)
				Painted[cell] = null;
	}

	/// <summary>Copies everything.</summary>
	/// <returns>The copy.</returns>
	public TilesetRules Clone()
	{
		var copy = new TilesetRules { Image = Image, Like = Like, Outside = Outside, Painted = [.. Painted] };
		copy.Types.AddRange(Types);
		copy.Animations.AddRange(Animations);
		copy.Things.AddRange(Things);
		copy.Undefined.AddRange(Undefined);
		return copy;
	}

	/// <summary>What a tile is before anything is painted.</summary>
	/// <param name="tile">Its column and row.</param>
	/// <returns>The number of a built-in type.</returns>
	internal int StartOf(PointI tile) => Like is { } like ? LevelDocument.TileType(FileNumber(tile), like) : 0;
}
