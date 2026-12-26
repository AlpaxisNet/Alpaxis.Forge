using System;
using System.Collections.Generic;
using System.Linq;
using Alpaxis.Forge.Formats;
using Alpaxis.Forge.UI.Toolkit;

namespace Alpaxis.Forge.UI.App;

/// <summary>An open update package with its view and its steps to undo.</summary>
/// <param name="path">The file; empty when it is not saved yet.</param>
/// <param name="package">What the file says.</param>
public sealed class PackageTab(string path, UpdatePackage package)
{
	private const int KeptSteps = 200;
	private readonly List<UpdatePackage> _undo = [];
	private readonly List<UpdatePackage> _redo = [];
	private string _key = "";

	/// <summary>The file; empty when it is not saved yet.</summary>
	public string Path { get; set; } = path;

	/// <summary>The package.</summary>
	public UpdatePackage Package { get; private set; } = package;

	/// <summary>The package as the file has it.</summary>
	public UpdatePackage Saved { get; set; } = package;

	/// <summary>The package players may have already; null for a new one.</summary>
	public UpdatePackage? Published { get; set; } = path == "" ? null : package;

	/// <summary>Whether it has unsaved changes.</summary>
	public bool Dirty { get; set; }

	/// <summary>Whether no file is encrypted; files that are added follow it.</summary>
	public bool Readable
	{
		get => Package.Files.Any(file => file.Signature is null) ? Package.Files.All(file => file.Readable || file.Signature is not null) : field;
		set
		{
			field = value;
			if (Package.Files.Any(file => file.Signature is null))
				Change("", Package with { Files = [.. Package.Files.Select(file => file with { Readable = value && file.Signature is null })] });
		}
	}

	/// <summary>Counts the changes.</summary>
	public int Revision { get; private set; }

	/// <summary>The marked files.</summary>
	public HashSet<int> Marked { get; } = [];

	/// <summary>The file a marked range begins at.</summary>
	public int Anchor { get; set; }

	internal ScrollState Scroll { get; } = new();
	internal ScrollState Side { get; } = new();
	internal CodeEditorState Description { get; } = Box(true);
	internal CodeEditorState Flags { get; } = Box(false);

	private static CodeEditorState Box(bool wrap) => new() { LineNumbers = false, GutterGap = 3, Highlight = false, AutoIndent = false, LineHeight = 1.25, Wrap = wrap };

	/// <summary>Changes the package; changes with the same key one after the other are one step to undo.</summary>
	/// <param name="key">What is changed; empty for a step of its own.</param>
	/// <param name="next">The package after the change.</param>
	public void Change(string key, UpdatePackage next)
	{
		if (key == "" || key != _key)
			_undo.Add(Package);
		if (_undo.Count > KeptSteps)
			_undo.RemoveAt(0);
		_redo.Clear();
		_key = key;
		Show(next, true);
	}

	/// <summary>Goes a step back or forward.</summary>
	/// <param name="back">Whether back.</param>
	/// <returns>Whether there was a step.</returns>
	public bool Undo(bool back)
	{
		var (from, to) = back ? (_undo, _redo) : (_redo, _undo);
		if (from.Count == 0)
			return false;
		to.Add(Package);
		var next = from[^1];
		from.RemoveAt(from.Count - 1);
		_key = "";
		Show(next, true);
		return true;
	}

	/// <summary>Shows the file as it is now, as a step to undo.</summary>
	/// <param name="fresh">The package of the file.</param>
	public void Reload(UpdatePackage fresh)
	{
		_undo.Add(Package);
		_redo.Clear();
		(_key, Saved, Published) = ("", fresh, fresh);
		Show(fresh, false);
	}

	private void Show(UpdatePackage next, bool dirty)
	{
		if (!next.Files.Select(file => file.Path).SequenceEqual(Package.Files.Select(file => file.Path)))
		{
			Marked.Clear();
			Anchor = 0;
		}
		(Package, Dirty, Revision) = (next, dirty, Revision + 1);
	}
}
