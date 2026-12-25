using System;
using System.Collections.Generic;
using System.Linq;
using Alpaxis.Forge.Scripting;

namespace Alpaxis.Forge.UI.Keys;

// Visual block mode (Ctrl+V): the same columns of several lines. What it shows and types with are the carets of multi-caret editing, one
// for each line, so text inserted beside a block appears on every line while it is typed.
internal sealed partial class VimMode
{
	private bool _toLineEnds;
	private Rectangle? _rectangle;
	private (TextSelection Main, int Extra)? _blockShown;

	private int TabWidth => Math.Max(1, _editor.TabWidth);

	private static Mode ModeOf(char key) => key switch
	{
		'v' => Mode.Visual,
		'V' => Mode.VisualLine,
		_ => Mode.VisualBlock,
	};

	private void StartVisual(char key)
	{
		_toLineEnds = false;
		_rectangle = null;
		SetMode(ModeOf(key));
	}

	// The column on the screen, where a tab goes to its next stop.
	private int ColumnOf(string text, int offset)
	{
		var column = 0;
		for (var at = VimText.LineStart(text, offset); at < offset; at++) column += WidthOf(text[at], column);
		return column;
	}

	// The character of a line that is at a column, or its last one.
	private int AtColumn(string text, VimLine line, int column)
	{
		var at = line.Offset;
		var reached = 0;
		while (at < line.EndOffset - 1 && reached + WidthOf(text[at], reached) <= column) reached += WidthOf(text[at++], reached);
		return at;
	}

	private int WidthOf(char c, int column) => c == '\t' ? TabWidth - column % TabWidth : 1;

	private Rectangle Block()
	{
		if (_rectangle is { } same) return same;
		var text = Text;
		var anchor = Math.Clamp(_anchor, 0, text.Length);
		var cursor = Math.Clamp(_cursor, 0, text.Length);
		var one = _editor.LineAt(anchor).LineNumber;
		var other = _editor.LineAt(cursor).LineNumber;
		var (from, to) = (ColumnOf(text, anchor), ColumnOf(text, cursor));
		var right = _toLineEnds ? int.MaxValue : Math.Max(from + Width(anchor, from), to + Width(cursor, to)) - 1;
		return new Rectangle(Math.Min(one, other), Math.Max(one, other), Math.Min(from, to), right);

		int Width(int offset, int column) => offset < text.Length ? WidthOf(text[offset], column) : 1;
	}

	// What each line has of the block. A line that ends before it has an empty piece at its end, and is Missing.
	private List<Segment> Segments(string text, Rectangle block)
	{
		var segments = new List<Segment>(block.Last - block.First + 1);
		for (var number = block.First; number <= Math.Min(block.Last, _editor.LineCount); number++)
		{
			var line = _editor.Line(number);
			var at = line.Offset;
			var column = 0;
			while (at < line.EndOffset && column + WidthOf(text[at], column) <= block.Left) column += WidthOf(text[at++], column);
			var start = at;
			var missing = at == line.EndOffset;
			while (at < line.EndOffset && column <= block.Right) column += WidthOf(text[at++], column);
			segments.Add(new Segment(start, at, line.EndOffset, column, missing));
		}
		return segments;
	}

	private void ShowBlock()
	{
		var block = Block();
		var segments = Segments(Text, block);
		var cursorLine = _editor.LineAt(Math.Clamp(_cursor, 0, _editor.Text.Length)).LineNumber - block.First;
		var carets = new List<TextSelection>(segments.Count) { Of(segments[Math.Clamp(cursorLine, 0, segments.Count - 1)]) };
		for (var index = 0; index < segments.Count; index++)
			if (index != cursorLine && !segments[index].Missing) carets.Add(Of(segments[index]));
		_editor.SetCarets(carets);
		_editor.State.ShowCaretAt(Math.Clamp(_cursor, 0, _editor.Text.Length));
		_blockShown = (_editor.Selection, _editor.More);

		static TextSelection Of(Segment segment) => new(segment.Start, segment.End);
	}

	// After $ the block reaches to the end of every line, until the cursor goes sideways.
	private void KeepBlockColumn(string keys, int at)
	{
		if (keys[at] is '$' or End) _toLineEnds = true;
		else if (keys[at] is not ('j' or 'k' or Down or Up)) _toLineEnds = false;
		var text = Text;
		_cursor = Math.Min(_cursor, Math.Max(VimText.LineStart(text, _cursor), VimText.LineEnd(text, _cursor) - 1));
	}

	private void SwapBlockSides()
	{
		var text = Text;
		var anchor = ColumnOf(text, _anchor);
		var cursor = ColumnOf(text, _cursor);
		(_anchor, _cursor) = (AtColumn(text, _editor.LineAt(_anchor), cursor), AtColumn(text, _editor.LineAt(_cursor), anchor));
		_toLineEnds = false;
	}

	private void RepeatBlock(string text, Span span)
	{
		var first = _editor.LineAt(_anchor).LineNumber;
		var left = ColumnOf(text, _anchor);
		_cursor = LineAfter(text, _anchor, span.Lines);
		_rectangle = new Rectangle(first, first + span.Lines, left, span.Block == int.MaxValue ? int.MaxValue : left + span.Block - 1);
	}

	// The commands that are about the columns of a block; null for those that take its whole lines.
	private Verdict? BlockCommand(string keys, int at, int times, char register)
	{
		var key = keys[at];
		var name = key switch
		{
			'x' or 'X' or 'D' => "d",
			's' or 'C' => "c",
			'Y' => "y",
			'P' => "P",
			'~' => "g~",
			'u' => "gu",
			'U' => "gU",
			'g' when keys[at + 1] is '~' or 'u' or 'U' => keys.Substring(at, 2),
			'd' or 'c' or 'y' or 'I' or 'A' or '>' or '<' or 'r' or 'p' => key.ToString(),
			_ => "",
		};
		if (name.Length == 0) return null;
		var text = Text;
		var block = Block();
		if (key is 'D' or 'C') block = block with { Right = int.MaxValue };
		var segments = Segments(text, block);
		_span = new Span(false, block.Last - block.First, 0, block.Right == int.MaxValue ? int.MaxValue : block.Right - block.Left + 1);
		_rectangle = null;
		SetMode(Mode.Normal);
		_editor.OneCaret();
		var corner = segments[0].Start;
		_editor.SetCaret(corner);
		if (name == "y")
		{
			StoreBlock(register, text, segments, block, true);
			return Verdict.Done;
		}
		if (!CanEdit()) return Verdict.Done;
		switch (name)
		{
			case "d":
				StoreBlock(register, text, segments, block, false);
				Rewrite(segments, _ => "");
				_editor.SetCaret(corner);
				return Changed();
			case "c":
				StoreBlock(register, text, segments, block, false);
				Rewrite(segments, _ => "");
				return InsertAt(Moved(segments.Where(segment => !segment.Missing || block.Right == int.MaxValue), segment => segment.Start, segment => segment.Start - segment.End), null);
			case "I": return InsertAt(segments.Where(segment => !segment.Missing).Select(segment => segment.Start).ToList(), corner);
			case "A":
				if (block.Right == int.MaxValue) return InsertAt(segments.Select(segment => segment.LineEnd).ToList(), corner);
				// Lines that end before the block are filled with spaces up to it, as in Vim.
				int Padding(Segment segment) => segment.End == segment.LineEnd ? Math.Max(0, block.Right + 1 - segment.Column) : 0;
				_editor.Group(() =>
				{
					foreach (var segment in segments.AsEnumerable().Reverse())
						if (Padding(segment) > 0) _editor.Insert(segment.End, new string(' ', Padding(segment)));
				});
				return InsertAt(Moved(segments, segment => segment.End + Padding(segment), Padding), corner);
			case ">":
				var indent = string.Concat(Enumerable.Repeat(_editor.IndentUnit, Math.Min(times, 100)));
				Rewrite(segments.Where(segment => !segment.Missing).Select(segment => segment with { End = segment.Start }), _ => indent);
				break;
			case "<":
				Rewrite(segments.Select(segment =>
				{
					var end = segment.Start;
					while (end < segment.LineEnd && end - segment.Start < TabWidth * times && text[end] is ' ' or '\t') end++;
					return segment with { End = end };
				}), _ => "");
				break;
			case "r":
				var with = keys[at + 1];
				if (with is < ' ' or >= Left) return Verdict.Invalid;
				Rewrite(segments, segment => new string(with, segment.End - segment.Start));
				break;
			case "p" or "P": return PasteOverBlock(text, segments, block, times, register, name == "p");
			default:
				TextSelection[] parts = segments.Where(segment => segment.End > segment.Start).Select(segment => new TextSelection(segment.Start, segment.End)).ToArray();
				if (parts.Length > 0) _editor.Edit(before => LineEditing.ChangeCase(before, parts, name == "gu" ? CaseChange.Lower : name == "gU" ? CaseChange.Upper : CaseChange.Swap));
				break;
		}
		_editor.OneCaret();
		_editor.SetCaret(corner);
		return Changed();
	}

	// Puts other text in place of the pieces, as one step.
	private void Rewrite(IEnumerable<Segment> segments, Func<Segment, string> with) =>
		_editor.Apply([.. segments.Select(segment => new TextEdit(segment.Start, segment.End - segment.Start, with(segment))).Where(edit => edit.Length > 0 || edit.Text.Length > 0)]);

	// Where places are after every piece before them changed its length.
	private static List<int> Moved(IEnumerable<Segment> segments, Func<Segment, int> place, Func<Segment, int> growth)
	{
		var places = new List<int>();
		var moved = 0;
		foreach (var segment in segments)
		{
			places.Add(place(segment) + moved);
			moved += growth(segment);
		}
		return places;
	}

	private Verdict InsertAt(List<int> places, int? comeBackTo)
	{
		if (places.Count == 0) return Verdict.Invalid;
		Insert(places[0], 1);
		_editor.SetCarets(places.Select(place => new TextSelection(place, place)).ToArray());
		_insertReturn = comeBackTo;
		return Verdict.Done;
	}

	private void StoreBlock(char register, string text, List<Segment> segments, Rectangle block, bool yank)
	{
		string[] rows = segments.Select(segment => text[segment.Start..segment.End]).ToArray();
		var width = block.Right == int.MaxValue ? rows.Max(row => row.Length) : block.Right - block.Left + 1;
		Store(register, new Register(string.Join("\n", rows), false, rows, width), yank);
	}

	// Puts the rows of a block one below the other: spaces fill what is missing before them, and lines are added at the end of the text.
	private void PutBlock(Register stored, int caret, bool after, int times)
	{
		var text = Text;
		var newLine = "\n";
		var first = _editor.LineAt(caret).LineNumber;
		var column = ColumnOf(text, caret);
		if (after && caret < VimText.LineEnd(text, caret)) column += WidthOf(text[caret], column);
		times = Math.Min(times, Math.Max(1, 1_000_000 / Math.Max(1, stored.Width * stored.Rows!.Length)));
		var corner = caret;
		_editor.Group(() =>
		{
			for (var index = 0; index < stored.Rows.Length; index++)
			{
				if (first + index > _editor.LineCount) _editor.Insert(_editor.Text.Length, newLine);
				var line = _editor.Line(first + index);
				var content = _editor.Text.Substring(line.Offset, line.Length);
				var at = 0;
				var reached = 0;
				while (at < content.Length && reached < column) reached += WidthOf(content[at++], reached);
				var row = stored.Rows[index];
				var padded = row.PadRight(stored.Width);
				// Nothing follows on the line: then no spaces are left at its end.
				var put = string.Concat(Enumerable.Repeat(padded, times - 1)) + (at == content.Length ? row : padded);
				if (put.Length > 0) put = new string(' ', Math.Max(0, column - reached)) + put;
				_editor.Insert(line.Offset + at, put);
				if (index == 0) corner = line.Offset + at + (put.Length > 0 ? Math.Max(0, column - reached) : 0);
			}
		});
		_editor.SetCaret(corner);
	}

	private Verdict PasteOverBlock(string text, List<Segment> segments, Rectangle block, int times, char register, bool keep) => WithRegister(register, stored =>
	{
		// One piece of a line is put on every line of the block.
		var everywhere = stored is { Rows: null, Linewise: false } && !stored.Text.Contains('\n');
		var corner = segments[0].Start;
		var pasted = string.Concat(Enumerable.Repeat(stored.Text, Math.Min(times, Math.Max(1, 100_000 / Math.Max(1, stored.Text.Length)))));
		if (keep) StoreBlock('\0', text, segments, block, false);
		_editor.Group(() =>
		{
			if (everywhere) Rewrite(segments.Where(segment => !segment.Missing), _ => pasted);
			else
			{
				Rewrite(segments, _ => "");
				if (stored.Rows is not null) PutBlock(stored, corner, false, times);
				else if (!stored.Linewise) _editor.Insert(corner, pasted);
				else
				{
					// Whole lines go below the block.
					var last = _editor.Line(Math.Min(block.Last, _editor.LineCount));
					corner = last.EndOffset + "\n".Length;
					_editor.Insert(last.EndOffset, "\n" + pasted.TrimEnd('\n'));
				}
			}
		});
		_editor.SetCaret(corner);
	});

	// The first and last line, and the first and last column on the screen (counted from 0).
	private readonly record struct Rectangle(int First, int Last, int Left, int Right);

	// The offsets a line has in a block, where the line ends, the column at End, and whether the line ends before the block.
	private readonly record struct Segment(int Start, int End, int LineEnd, int Column, bool Missing);
}
