using System;
using System.Collections.Generic;
using System.Linq;

namespace Alpaxis.Forge.UI.Toolkit;

/// <summary>A text shown before a character that is not part of the text itself.</summary>
/// <param name="Offset">The character it stands before.</param>
/// <param name="Text">What is shown.</param>
public readonly record struct CodeHint(int Offset, string Text);

/// <summary>A block that can be folded to its first line.</summary>
/// <param name="Start">Its first character.</param>
/// <param name="End">The position behind its last character.</param>
public readonly record struct CodeBlock(int Start, int End);

public sealed partial class CodeEditorState
{
	private string _followed = "";
	private List<CodeHint> _hints = [];
	private List<CodeBlock> _blocks = [];
	private readonly HashSet<int> _folded = [];
	private readonly HashSet<int> _hidden = [];

	/// <summary>The texts shown between the characters, in order.</summary>
	public IReadOnlyList<CodeHint> Hints
	{
		get => _hints;
		set
		{
			FollowText();
			_hints = [.. value.Where(hint => hint.Text != "").OrderBy(hint => hint.Offset)];
			LayoutVersion++;
		}
	}

	/// <summary>The blocks that can be folded, in order.</summary>
	public IReadOnlyList<CodeBlock> Blocks
	{
		get => _blocks;
		set
		{
			FollowText();
			_blocks = [.. value.OrderBy(block => block.Start)];
			_folded.IntersectWith(_blocks.Select(block => block.Start));
			LayoutVersion++;
		}
	}

	/// <summary>Whether blocks can be folded.</summary>
	public bool Folding { get; set; }

	/// <summary>Counts up whenever hints or folded blocks change.</summary>
	internal int LayoutVersion { get; private set; }

	/// <summary>The lines that are not shown, because their block is folded.</summary>
	public IReadOnlySet<int> Hidden => _hidden;

	/// <summary>The lines a block starts on, with whether it is folded.</summary>
	internal Dictionary<int, bool> Heads { get; } = [];

	/// <summary>Folds or unfolds the block that starts on a line.</summary>
	/// <param name="line">The line.</param>
	/// <param name="fold">Whether it is folded afterwards; null to switch.</param>
	public void Fold(int line, bool? fold)
	{
		foreach (var block in _blocks.Where(block => Editor.LineOf(block.Start) == line && Folds(block)))
		{
			LayoutVersion++;
			if (!(fold ?? !_folded.Contains(block.Start)))
			{
				_folded.Remove(block.Start);
				continue;
			}
			_folded.Add(block.Start);
			if (Editor.LineOf(Editor.Caret) is var caret && caret > line && caret < Editor.LineOf(block.End - 1))
				Editor.SetCaret(LineEnd(line), false);
		}
	}

	/// <summary>Folds the smallest block around the caret that is still open, or unfolds the one the caret stands before.</summary>
	/// <param name="fold">Whether to fold.</param>
	public void FoldAtCaret(bool fold)
	{
		var caret = Editor.LineOf(Editor.Caret);
		var around = _blocks.Where(block => Folds(block) && Editor.LineOf(block.Start) <= caret && Editor.LineOf(block.End - 1) >= caret && _folded.Contains(block.Start) != fold).ToList();
		if (around.Count > 0)
			Fold(Editor.LineOf(around.MaxBy(block => block.Start).Start), fold);
	}

	/// <summary>Folds or unfolds every block.</summary>
	/// <param name="fold">Whether to fold.</param>
	public void FoldAll(bool fold)
	{
		_folded.Clear();
		if (fold)
		{
			_folded.UnionWith(_blocks.Where(Folds).Select(block => block.Start));
			var outer = _blocks.Where(block => Folds(block) && Editor.LineOf(block.Start) < Editor.LineOf(Editor.Caret) && Editor.LineOf(block.End - 1) > Editor.LineOf(Editor.Caret)).ToList();
			if (outer.Count > 0)
				Editor.SetCaret(LineEnd(Editor.LineOf(outer[0].Start)), false);
		}
		LayoutVersion++;
	}

	/// <summary>Whether the button was pressed on an arrow, so that dragging on selects nothing.</summary>
	internal bool Toggling { get; set; }

	/// <summary>How wide the hints are in a font.</summary>
	internal Dictionary<(string Text, FontSpec Font), int> HintWidths { get; } = [];

	private int LineEnd(int line) => Editor.LineStarts[line] + Editor.Line(line).Length;

	private bool Folds(CodeBlock block) => Editor.LineOf(Math.Max(block.Start, block.End - 1)) - Editor.LineOf(block.Start) > 1;

	/// <summary>Moves hints and blocks along with the text around them after an edit.</summary>
	internal void FollowText()
	{
		var text = Editor.Text;
		if (ReferenceEquals(text, _followed))
			return;
		var before = _followed;
		_followed = text;
		if (_hints.Count == 0 && _blocks.Count == 0)
			return;
		var same = before.AsSpan().CommonPrefixLength(text);
		var most = Math.Min(before.Length, text.Length) - same;
		var tail = 0;
		while (tail < most && before[^(tail + 1)] == text[^(tail + 1)])
			tail++;
		var (behind, delta) = (before.Length - tail, text.Length - before.Length);
		int Moved(int offset) => offset < same ? offset : offset >= behind ? offset + delta : -1;
		_hints = [.. _hints.Select(hint => hint with { Offset = Moved(hint.Offset) }).Where(hint => hint.Offset >= 0)];
		var folded = _folded.Select(Moved).Where(offset => offset >= 0).ToList();
		_blocks = [.. _blocks.Select(block => new CodeBlock(Moved(block.Start), Moved(block.End - 1) + 1)).Where(block => block.Start >= 0 && block.End > block.Start)];
		_folded.Clear();
		_folded.UnionWith(folded);
		_folded.IntersectWith(_blocks.Select(block => block.Start));
		LayoutVersion++;
	}

	/// <summary>Works out which lines are hidden and unfolds what hides the caret.</summary>
	internal void Arrange()
	{
		FollowText();
		_hidden.Clear();
		Heads.Clear();
		if (!Folding)
			return;
		var caret = Editor.LineOf(Editor.Caret);
		foreach (var block in _blocks.Where(Folds))
		{
			var (first, last) = (Editor.LineOf(block.Start), Editor.LineOf(block.End - 1));
			if (_folded.Contains(block.Start) && caret > first && caret < last)
			{
				_folded.Remove(block.Start);
				LayoutVersion++;
			}
			var folded = _folded.Contains(block.Start);
			Heads[first] = folded || Heads.GetValueOrDefault(first);
			if (!folded)
				continue;
			for (var line = first + 1; line < last; line++)
				_hidden.Add(line);
		}
	}

	/// <summary>The first hint at or behind a character.</summary>
	internal int FirstHint(int offset)
	{
		var (low, high) = (0, _hints.Count);
		while (low < high)
		{
			var middle = (low + high) / 2;
			(low, high) = _hints[middle].Offset < offset ? (middle + 1, high) : (low, middle);
		}
		return low;
	}

	/// <summary>Takes the caret out of folded lines, on in the direction it went.</summary>
	/// <param name="before">Where the caret was.</param>
	/// <param name="extend">Whether the selection is kept.</param>
	/// <param name="lines">Whether it went up or down and keeps its column.</param>
	internal void SkipHidden(int before, bool extend, bool lines)
	{
		if (!Folding || Hidden.Count == 0 || Editor.Caret == before)
			return;
		var (step, column) = (Editor.Caret > before ? 1 : -1, before - Editor.LineStarts[Editor.LineOf(before)]);
		var line = Editor.LineOf(Editor.Caret);
		while (Hidden.Contains(line) && line + step >= 0 && line + step < Editor.LineCount)
			line += step;
		if (line != Editor.LineOf(Editor.Caret))
			Editor.SetCaret(lines ? Editor.IndexOf(line, column) : step > 0 ? Editor.LineStarts[line] : LineEnd(line), extend);
	}
}
