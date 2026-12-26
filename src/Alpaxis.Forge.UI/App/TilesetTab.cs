using System;
using System.Collections.Generic;
using Alpaxis.Forge.Geometry;
using Alpaxis.Forge.Imaging;
using Alpaxis.Forge.Levels;

namespace Alpaxis.Forge.UI.App;

/// <summary>What the panel beside a sheet changes.</summary>
public enum TilesetPart
{
	/// <summary>The type of each tile.</summary>
	Types,

	/// <summary>The tiles that move.</summary>
	Moving,

	/// <summary>The things that break or can be lifted.</summary>
	Breaking,
}

/// <summary>What the pointer does on the sheet while types are painted.</summary>
public enum TilesetTool
{
	/// <summary>Paints tile by tile.</summary>
	Brush,

	/// <summary>Paints a rectangle.</summary>
	Rectangle,

	/// <summary>Paints all tiles of the same type that touch each other.</summary>
	Fill,

	/// <summary>Takes the type of a tile.</summary>
	Pipette,

	/// <summary>Chooses the tile that is shown where there is no level.</summary>
	Outside,
}

/// <summary>An open tileset with its view and its steps to undo.</summary>
/// <param name="path">The file; empty when it is not saved yet.</param>
/// <param name="rules">What the file says.</param>
public sealed class TilesetTab(string path, TilesetRules rules)
{
	private const int KeptSteps = 200;
	private readonly List<TilesetRules> _undo = [];
	private readonly List<TilesetRules> _redo = [];
	private TilesetRules? _before;
	private string _key = "";

	/// <summary>The file; empty when it is not saved yet.</summary>
	public string Path { get; set; } = path;

	/// <summary>The tileset.</summary>
	public TilesetRules Rules { get; private set; } = rules;

	/// <summary>The tileset as the file has it.</summary>
	public TilesetRules Saved { get; set; } = rules.Clone();

	/// <summary>Whether it has unsaved changes.</summary>
	public bool Dirty { get; set; }

	/// <summary>Counts the changes.</summary>
	public int Revision { get; private set; }

	/// <summary>How large the sheet is shown.</summary>
	public double Zoom { get; set; } = 1;

	/// <summary>How far the sheet is scrolled to the right.</summary>
	public int ScrollX { get; set; }

	/// <summary>How far the sheet is scrolled down.</summary>
	public int ScrollY { get; set; }

	/// <summary>How strong the colors over the tiles are, from 0 to 1.</summary>
	public double Strength { get; set; } = 0.5;

	/// <summary>Whether lines are drawn between the tiles.</summary>
	public bool Grid { get; set; } = true;

	/// <summary>What the panel changes.</summary>
	public TilesetPart Part { get; set; }

	/// <summary>What the pointer does.</summary>
	public TilesetTool Tool { get; set; }

	/// <summary>The type that is painted.</summary>
	public string Type { get; set; } = TilesetRules.BuiltIn[22];

	/// <summary>The chosen moving tiles; -1 for none.</summary>
	public int Animation { get; set; } = -1;

	/// <summary>The chosen thing; -1 for none.</summary>
	public int Thing { get; set; } = -1;

	/// <summary>Whether the next click says where the leftover of the chosen thing is.</summary>
	public bool AsksLeft { get; set; }

	/// <summary>The tile a drag began at.</summary>
	public PointI? From { get; set; }

	/// <summary>The tile the pointer is over.</summary>
	public PointI? Over { get; set; }

	/// <summary>The step of the moving tiles that is dragged; 0 for none.</summary>
	public int Step { get; set; }

	/// <summary>The colors over the sheet, a pixel for each tile, and the change and strength they were made for.</summary>
	internal (int Revision, double Strength, string Shown, PixelImage Picture)? Colors { get; set; }

	/// <summary>The outlines and numbers of the types on the sheet, and what they were made for.</summary>
	internal ((int Revision, double Strength, string Shown, int Cell, int Scale) Key, Dictionary<string, List<(RectI Tiles, int Side)>> Edges, List<(RectI Tiles, string Number)> Numbers)? Marks { get; set; }

	/// <summary>The type the pointer is on in the list, which is shown alone; empty for none.</summary>
	public string Shown { get; internal set; } = "";

	/// <summary>Begins a step to undo that takes all changes up to the next one.</summary>
	public void Begin() => (_before, _key) = (Rules.Clone(), "");

	/// <summary>Changes something within the step that began last.</summary>
	/// <param name="change">The change; it says whether anything is different.</param>
	/// <returns>Whether anything is different.</returns>
	public bool Change(Func<TilesetRules, bool> change)
	{
		if (!change(Rules))
			return false;
		if (_before is not null)
		{
			_undo.Add(_before);
			if (_undo.Count > KeptSteps)
				_undo.RemoveAt(0);
			_redo.Clear();
			_before = null;
		}
		(Dirty, Revision) = (true, Revision + 1);
		return true;
	}

	/// <summary>Changes something as a step of its own; changes with the same key one after the other are one step.</summary>
	/// <param name="key">What is changed; empty for a step of its own.</param>
	/// <param name="change">The change.</param>
	public void Once(string key, Action<TilesetRules> change)
	{
		if (key == "" || key != _key)
			Begin();
		_key = key;
		Change(rules =>
		{
			change(rules);
			return true;
		});
	}

	/// <summary>Goes a step back or forward.</summary>
	/// <param name="back">Whether back.</param>
	/// <returns>Whether there was a step.</returns>
	public bool Undo(bool back)
	{
		var (from, to) = back ? (_undo, _redo) : (_redo, _undo);
		if (from.Count == 0)
			return false;
		to.Add(Rules);
		Rules = from[^1];
		from.RemoveAt(from.Count - 1);
		(_before, _key, From, Step, AsksLeft) = (null, "", null, 0, false);
		(Animation, Thing) = (Math.Min(Animation, Rules.Animations.Count - 1), Math.Min(Thing, Rules.Things.Count - 1));
		if (Rules.OwnType(Type) is null && TilesetRules.BuiltInNumber(Type) < 0)
			Type = TilesetRules.BuiltIn[22];
		(Dirty, Revision) = (true, Revision + 1);
		return true;
	}

	/// <summary>Shows the file as it is now, as a step to undo.</summary>
	/// <param name="fresh">The tileset of the file.</param>
	public void Reload(TilesetRules fresh)
	{
		_undo.Add(Rules);
		_redo.Clear();
		(Rules, Saved, Dirty, Revision, _before) = (fresh, fresh.Clone(), false, Revision + 1, null);
		(Animation, Thing) = (Math.Min(Animation, Rules.Animations.Count - 1), Math.Min(Thing, Rules.Things.Count - 1));
	}
}
