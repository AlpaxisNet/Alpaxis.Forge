using System;
using System.Collections.Generic;
using System.Linq;
using Alpaxis.Forge.Geometry;
using Alpaxis.Forge.Scripts;
using Alpaxis.Forge.TextEditing;
using Alpaxis.Forge.Theme;

namespace Alpaxis.Forge.UI.Toolkit;

/// <summary>The colours of a code editor.</summary>
public sealed class CodeColors
{
	/// <summary>The background.</summary>
	public Rgba Background { get; set; }

	/// <summary>The text.</summary>
	public Rgba Foreground { get; set; }

	/// <summary>The selection.</summary>
	public Rgba Selection { get; set; }

	/// <summary>The line the caret is on.</summary>
	public Rgba Line { get; set; }

	/// <summary>The line numbers.</summary>
	public Rgba LineNumber { get; set; }

	/// <summary>The colour of each kind of token, by scope.</summary>
	public Dictionary<string, Rgba> Scopes { get; set; } = [];
}

/// <summary>A part of the text with a wavy line under it.</summary>
/// <param name="Start">Its first character.</param>
/// <param name="End">The position behind its last character.</param>
/// <param name="Color">The colour of the line.</param>
/// <param name="Weight">How serious it is; the minimap shows the most serious of marks close together.</param>
/// <param name="Note">What the minimap tells about it.</param>
public readonly record struct CodeMark(int Start, int End, Rgba Color, int Weight = 0, string Note = "");

/// <summary>The state of a multi-line code editor: text, syntax colours and scroll position.</summary>
public sealed partial class CodeEditorState
{
	/// <summary>The text, caret and history.</summary>
	public TextEditorModel Editor { get; } = new() { TabWidth = 2, SoftTab = true };

	/// <summary>The syntax tokens, in order; the owner refreshes them when the text changes.</summary>
	public List<SyntaxToken> Tokens { get; set; } = [];

	/// <summary>The parts with a wavy line under them.</summary>
	public IReadOnlyList<CodeMark> Marks { get; set; } = [];

	/// <summary>The colours.</summary>
	public CodeColors Colors { get; set; } = new();

	/// <summary>The matches of a search, in order; they are shown with a background.</summary>
	public List<(int Start, int End)> Found { get; set; } = [];

	/// <summary>The font; the stock ones stand for the font of the interface.</summary>
	public string Font { get; set; } = "monospace";

	/// <summary>The font size in sp.</summary>
	public double Size { get; set; } = 12;

	/// <summary>The line height as a multiple of the font size.</summary>
	public double LineHeight { get; set; } = 1.35;

	/// <summary>Whether line numbers are shown.</summary>
	public bool LineNumbers { get; set; } = true;

	/// <summary>Whether the tokens are drawn in their colours.</summary>
	public bool Highlight { get; set; } = true;

	/// <summary>Whether a new line starts with the spaces of the one before.</summary>
	public bool AutoIndent { get; set; } = true;

	/// <summary>The brackets that belong together and are framed; null for none.</summary>
	public (int Open, int Close)? Pair { get; set; }

	/// <summary>The lines with a mark beside them because they were changed, counted from 0.</summary>
	public IReadOnlySet<int>? ChangedLines { get; set; }

	/// <summary>The gap after the line numbers, in dp.</summary>
	public double GutterGap { get; set; } = 10;

	/// <summary>The vertical scroll in pixels.</summary>
	public int ScrollY { get; set; }

	/// <summary>How far the text could be scrolled down in the latest frame, in pixels; 0 when all of it is in view.</summary>
	public int ScrollRoom { get; private set; }

	internal void SetScrollRoom(int room) => ScrollRoom = room;

	/// <summary>The state of the vertical scrollbar.</summary>
	public ButtonState Bar { get; } = new();

	/// <summary>The horizontal scroll in pixels.</summary>
	public int ScrollX { get; set; }

	/// <summary>The pointer area.</summary>
	public PointerArea Area { get; } = new();

	/// <summary>Whether long lines continue on the next row instead of scrolling sideways.</summary>
	public bool Wrap { get; set; }

	/// <summary>Whether the text can only be read, selected and copied.</summary>
	public bool ReadOnly { get; set; }

	/// <summary>Gets the steps the wheel turned with Ctrl held, up being positive; without it they scroll.</summary>
	public Action<int>? ZoomHook { get; set; }

	/// <summary>Looks at each key press before the editor does; returning true keeps the editor from acting on it.</summary>
	public Func<KeyEventData, bool>? KeyHook { get; set; }

	/// <summary>Looks at typed text before the editor writes it; returning true keeps it out of the text.</summary>
	public Func<string, bool>? TypeHook { get; set; }

	/// <summary>Looks at pasted text before the editor writes it; returning true keeps it out of the text.</summary>
	public Func<string, bool>? PasteHook { get; set; }

	/// <summary>Does what pressing a key does, once the editor has had the focus.</summary>
	internal Action<KeyEventData>? Press { get; set; }

	/// <summary>Does what typing text does, once the editor has had the focus.</summary>
	internal Action<string>? Type { get; set; }

	/// <summary>The text typed during the latest frame; empty when none.</summary>
	public string Typed { get; private set; } = "";

	/// <summary>Where the caret was drawn in the latest frame, in window pixels.</summary>
	public RectI CaretRect { get; private set; }

	/// <summary>The index of the character under the pointer in the latest frame; -1 when it is not over text.</summary>
	public int PointerIndex { get; private set; } = -1;

	/// <summary>The index of the character that was clicked with Control held in the latest frame; -1 when none was.</summary>
	public int Linked { get; private set; } = -1;

	/// <summary>The height of all rows plus one, in pixels, as of the latest frame.</summary>
	public int ContentHeight { get; private set; }

	/// <summary>The text.</summary>
	public string Text => Editor.Text;

	/// <summary>Replaces the text.</summary>
	public void SetText(string text) => Editor.SetText(text);

	internal List<(int Line, int From, int To)> Rows { get; set; } = [];

	internal List<int> LineFirstRow { get; set; } = [];

	internal (int Version, int Width, bool Wrap, int Font, int Layout, bool Folding) RowsKey { get; set; } = (-1, 0, false, 0, 0, false);

	internal (int Caret, int Version) Followed { get; set; } = (-1, -1);

	internal void Publish(string typed, RectI caret, int pointer, int linked, int content)
	{
		Linked = linked;
		Typed = typed;
		CaretRect = caret;
		PointerIndex = pointer;
		ContentHeight = content;
	}
}

public sealed partial class UiContext
{
	private FontSpec CodeFont(CodeEditorState state) => state.Font is "monospace" or "chevyray" ? FieldFont(state.Size) : new FontSpec(state.Font, Math.Max(1, Sp(state.Size)));

	/// <summary>How wide the character at a place is, and how many places it takes.</summary>
	private (double Width, int Places) CharacterAt(string text, int at, FontSpec font, double tab)
	{
		var places = Characters.After(text, at) - at;
		return (text[at] == '\t' ? tab : places == 1 ? Painter.Advance(text[at], font) : Painter.MeasureText(text.Substring(at, places), font, 1 << 20, TextAlign.Start).X, places);
	}

	private void BuildRows(CodeEditorState state, int width, FontSpec font, double space)
	{
		var editor = state.Editor;
		var key = (editor.Version, width, state.Wrap, (int)(space * 100), state.LayoutVersion, state.Folding);
		if (state.RowsKey == key && state.Rows.Count > 0 && !state.Hidden.Contains(editor.LineOf(editor.Caret)))
			return;
		state.Arrange();
		state.RowsKey = key with { LayoutVersion = state.LayoutVersion };
		var rows = new List<(int Line, int From, int To)>();
		var first = new List<int>(editor.LineCount);
		for (var line = 0; line < editor.LineCount; line++)
		{
			first.Add(state.Hidden.Contains(line) ? rows.Count - 1 : rows.Count);
			if (state.Hidden.Contains(line))
				continue;
			var text = editor.Line(line);
			var hint = state.FirstHint(editor.LineStarts[line]);
			if (!state.Wrap || text.Length == 0)
			{
				rows.Add((line, 0, text.Length));
				continue;
			}
			var from = 0;
			var x = 0.0;
			var lastSpace = -1;
			for (var index = 0; index < text.Length;)
			{
				var (step, places) = CharacterAt(text, index, font, editor.TabWidth * space);
				for (; hint < state.Hints.Count && state.Hints[hint].Offset == editor.LineStarts[line] + index; hint++)
					step += HintWidth(state, state.Hints[hint]);
				if (x + step > width && index > from)
				{
					var cut = lastSpace > from ? lastSpace + 1 : index;
					rows.Add((line, from, cut));
					from = cut;
					x = 0;
					lastSpace = -1;
					for (var again = from; again < index;)
					{
						var (wide, taken) = CharacterAt(text, again, font, editor.TabWidth * space);
						x += wide;
						if (text[again] == ' ')
							lastSpace = again;
						again += taken;
					}
				}
				x += step;
				if (text[index] == ' ')
					lastSpace = index;
				index += places;
			}
			rows.Add((line, from, text.Length));
		}
		state.Rows = rows;
		state.LineFirstRow = first;
	}

	/// <summary>How wide a hint is with the space around it.</summary>
	private int HintWidth(CodeEditorState state, CodeHint hint)
	{
		var key = (hint.Text, HintFont(state));
		if (!state.HintWidths.TryGetValue(key, out var width))
			state.HintWidths[key] = width = Painter.MeasureText(hint.Text, key.Item2, 1 << 20, TextAlign.Start).X;
		return width + Dp(10);
	}

	private FontSpec HintFont(CodeEditorState state)
	{
		var font = CodeFont(state);
		return font with { Pixels = Math.Max(1, (int)(font.Pixels * 0.85)) };
	}

	/// <summary>Draws a code editor in a rectangle and reads its input.</summary>
	public void CodeEditor(CodeEditorState state, RectI rect)
	{
		var editor = state.Editor;
		var colors = state.Colors;
		var info = state.Area.Update(Frame, rect, PointerCursor.Text);
		var font = CodeFont(state);
		var lineHeight = Math.Max(1, GoMathRound(Sp(state.Size) * state.LineHeight));
		var space = Painter.Advance(' ', font);
		var digits = Math.Max(2, editor.LineCount.ToString(System.Globalization.CultureInfo.InvariantCulture).Length);
		var arrows = state.Folding ? Dp(12) : 0;
		var gutter = (state.LineNumbers ? (int)Math.Ceiling(digits * Painter.Advance('0', font)) + Dp(state.GutterGap) * 2 : Dp(state.GutterGap)) + arrows;
		var content = RectI.From(rect.Min.X + gutter, rect.Min.Y, rect.Max.X, rect.Max.Y);
		var focused = Frame.IsFocused(state);
		if (state.RowHeight > 0 && state.RowHeight != lineHeight)
			state.ScrollY = (int)((long)state.ScrollY * lineHeight / state.RowHeight);
		(state.RowHeight, state.ViewHeight) = (lineHeight, rect.Dy);
		if (info.Ctrl && info.ScrollSteps != 0 && state.ZoomHook is { } zoom)
			zoom(-info.ScrollSteps);
		else
			(state.ScrollX, state.ScrollY) = (state.ScrollX + info.Scroll.X, state.ScrollY + info.Scroll.Y);
		if (state.Wrap)
			state.ScrollX = 0;
		if (info.Started)
			Frame.Focus(state);
		var typed = "";
		if (focused)
			typed = ReadEditorKeys(state, Math.Max(1, rect.Dy / lineHeight), lineHeight);
		BuildRows(state, Math.Max(1, content.Dx - 8), font, space);
		var rows = state.Rows;
		int ColumnX(string text, int start, int column, bool end = false)
		{
			var x = 0.0;
			for (var index = 0; index < column && index < text.Length;)
			{
				var (width, places) = CharacterAt(text, index, font, editor.TabWidth * space);
				(x, index) = (x + width, index + places);
			}
			for (var hint = state.FirstHint(start); hint < state.Hints.Count && state.Hints[hint].Offset <= start + column - (end ? 1 : 0); hint++)
				x += HintWidth(state, state.Hints[hint]);
			return (int)Math.Round(x);
		}
		int IndexAtX(string text, int start, int x)
		{
			var left = 0.0;
			var hint = state.FirstHint(start);
			for (var index = 0; index < text.Length;)
			{
				for (; hint < state.Hints.Count && state.Hints[hint].Offset == start + index; hint++)
					left += HintWidth(state, state.Hints[hint]);
				var (width, places) = CharacterAt(text, index, font, editor.TabWidth * space);
				if (x < left + width / 2)
					return index;
				(left, index) = (left + width, index + places);
			}
			return text.Length;
		}
		int IndexAt(PointI position, out bool onText)
		{
			var row = rows[Math.Max(0, Math.Min(rows.Count - 1, (position.Y + state.ScrollY) / lineHeight))];
			var text = editor.Line(row.Line)[row.From..row.To];
			var x = position.X - gutter + state.ScrollX;
			var start = editor.LineStarts[row.Line] + row.From;
			onText = position.Y + state.ScrollY >= 0 && (position.Y + state.ScrollY) / lineHeight < rows.Count && x >= 0 && x < ColumnX(text, start, text.Length, true);
			return start + IndexAtX(text, start, x);
		}
		var linked = -1;
		var aimed = info.Hover || info.Started ? (info.Position.Y + state.ScrollY) / lineHeight : -1;
		var arrow = -1;
		if (aimed >= 0 && aimed < rows.Count && state.Heads.TryGetValue(rows[aimed].Line, out var closed))
		{
			var (line, from, to) = rows[aimed];
			var end = gutter - state.ScrollX + ColumnX(editor.Line(line)[from..to], editor.LineStarts[line] + from, to - from, true);
			if ((info.Position.X < gutter && info.Position.X >= gutter - arrows - Dp(4)) || (closed && to == editor.Line(line).Length && info.Position.X >= end && info.Position.X < end + Dp(28)))
				arrow = line;
		}
		if (info.Started)
			state.Toggling = arrow >= 0;
		if (info.Started && arrow >= 0)
		{
			state.Fold(arrow, null);
			BuildRows(state, Math.Max(1, content.Dx - 8), font, space);
			rows = state.Rows;
		}
		else if ((info.Started || info.Dragging) && !state.Toggling)
		{
			var at = IndexAt(info.Position, out var onWord);
			if (info.Started && info.Ctrl && onWord)
				linked = at;
			if (info.Started && info.Double)
				editor.SelectWordAt(at);
			else if (info.Started && info.Alt)
				state.ToggleCaret(at);
			else if (!info.Started && info.Alt && state.More.Count > 0)
				state.SetCarets([(editor.Anchor, at), .. state.More]);
			else
				editor.SetCaret(at, !info.Started || info.Shift);
		}
		var pointer = -1;
		if (info.Hover)
		{
			var at = IndexAt(info.Position, out var onText);
			if (onText)
				pointer = at;
		}
		var shown = state.CaretShown;
		var caretRow = state.RowOf(shown);
		var caretText = editor.Line(rows[caretRow].Line)[rows[caretRow].From..rows[caretRow].To];
		var caretColumn = shown - editor.LineStarts[rows[caretRow].Line] - rows[caretRow].From;
		var caretX = ColumnX(caretText, editor.LineStarts[rows[caretRow].Line] + rows[caretRow].From, caretColumn);
		var contentHeight = rows.Count * lineHeight + (rows.Count * lineHeight <= rect.Dy ? 0 : lineHeight);
		var maxScrollY = Math.Max(0, contentHeight - rect.Dy);
		state.SetScrollRoom(maxScrollY);
		if (state.Followed != (shown, editor.Version))
		{
			state.Followed = (shown, editor.Version);
			if (caretRow * lineHeight < state.ScrollY)
				state.ScrollY = caretRow * lineHeight;
			if ((caretRow + 1) * lineHeight > state.ScrollY + rect.Dy)
				state.ScrollY = (caretRow + 1) * lineHeight - rect.Dy;
			if (!state.Wrap)
			{
				if (caretX < state.ScrollX)
					state.ScrollX = caretX;
				if (caretX > state.ScrollX + content.Dx - 8)
					state.ScrollX = caretX - content.Dx + 8;
			}
		}
		state.ScrollY = Math.Max(0, Math.Min(maxScrollY, state.ScrollY));
		state.ScrollX = Math.Max(0, state.ScrollX);
		var caretLeft = content.Min.X - state.ScrollX + caretX;
		var caretTop = rect.Min.Y + caretRow * lineHeight - state.ScrollY;
		int BlockWidth(string text, int start, int column) => Math.Max(Dp(4), column < text.Length ? ColumnX(text, start, column + 1, true) - ColumnX(text, start, column) : (int)space);
		state.Publish(typed, RectI.From(caretLeft, caretTop, caretLeft + 1, caretTop + lineHeight), pointer, linked, contentHeight);
		Frame.WithClip(rect, () =>
		{
			Painter.Fill(rect, Map(colors.Background));
			var first = state.ScrollY / lineHeight;
			var last = Math.Min(rows.Count - 1, (state.ScrollY + rect.Dy) / lineHeight);
			var tokenIndex = 0;
			var carets = state.Carets;
			for (var rowIndex = first; rowIndex <= last && rowIndex < rows.Count; rowIndex++)
			{
				var (line, from, to) = rows[rowIndex];
				var top = rect.Min.Y + rowIndex * lineHeight - state.ScrollY;
				var lineStart = editor.LineStarts[line];
				var full = editor.Line(line);
				var text = full[from..to];
				var start = lineStart + from;
				var lastRow = to == full.Length;
				if (rowIndex == caretRow && focused)
					Painter.Fill(RectI.From(rect.Min.X, top, rect.Max.X, top + lineHeight), Map(colors.Line.WithAlpha(0x90)));
				for (var at = FirstFound(state.Found, start); at < state.Found.Count && state.Found[at].Start < start + text.Length; at++)
				{
					var left = content.Min.X - state.ScrollX + ColumnX(text, start, Math.Max(0, state.Found[at].Start - start));
					Painter.Fill(RectI.From(Math.Max(content.Min.X, left), top, content.Min.X - state.ScrollX + ColumnX(text, start, Math.Min(text.Length, state.Found[at].End - start), true), top + lineHeight), Map(Th.Warning.WithAlpha(0x50)));
				}
				foreach (var (anchor, caret) in carets)
				{
					var (chosen, until) = (Math.Min(anchor, caret), Math.Max(anchor, caret));
					if (chosen == until)
						continue;
					var rowFrom = Math.Max(chosen, start);
					var rowTo = Math.Min(until, start + text.Length + (lastRow ? 1 : 0));
					if (rowFrom < rowTo || (lastRow && chosen <= start && until > start + text.Length))
					{
						var left = ColumnX(text, start, rowFrom - start);
						var right = ColumnX(text, start, Math.Min(text.Length, rowTo - start), true) + (lastRow && rowTo > start + text.Length ? (int)space : 0);
						Painter.Fill(RectI.From(content.Min.X - state.ScrollX + left, top, content.Min.X - state.ScrollX + right, top + lineHeight), Map(colors.Selection));
					}
				}
				Frame.WithClip(content, () =>
				{
					DrawLineText(state, text, start, top, content.Min.X - state.ScrollX, lineHeight, ColumnX, ref tokenIndex);
					foreach (var at in state.Pair is { } pair ? new[] { pair.Open, pair.Close } : [])
						if (at >= start && at < start + text.Length)
							Stroke(RectI.From(content.Min.X - state.ScrollX + ColumnX(text, start, at - start) - 1, top, content.Min.X - state.ScrollX + ColumnX(text, start, at - start + 1, true) + 1, top + lineHeight), 1, colors.Foreground.WithAlpha(0xa0));
					foreach (var mark in state.Marks)
					{
						if (mark.Start > start + text.Length || mark.End <= start)
							continue;
						var left = content.Min.X - state.ScrollX + ColumnX(text, start, Math.Max(0, mark.Start - start));
						var right = Math.Max(left + (int)space, content.Min.X - state.ScrollX + ColumnX(text, start, Math.Min(text.Length, mark.End - start), true));
						var step = Math.Max(2, Dp(2));
						for (var x = left; x < right; x += step)
							Painter.Fill(RectI.From(x, top + lineHeight - Dp(3) + ((x - left) / step % 2 == 0 ? Dp(1) : 0), Math.Min(right, x + step), top + lineHeight - Dp(3) + ((x - left) / step % 2 == 0 ? Dp(1) : 0) + Math.Max(1, Dp(1))), Map(mark.Color));
					}
				});
				if (state.ChangedLines?.Contains(line) == true)
					Painter.Fill(RectI.From(rect.Min.X, top, rect.Min.X + Dp(3), top + lineHeight), Map(Th.Accent));
				if (state.Heads.TryGetValue(line, out var shut))
				{
					var (x, middle) = (rect.Min.X + gutter - arrows - Dp(2), top + lineHeight / 2.0);
					if (from == 0)
						Painter.StrokePolyline(shut ? [(x + Dp(2), middle - Dp(4)), (x + Dp(6), middle), (x + Dp(2), middle + Dp(4))] : [(x, middle - Dp(2)), (x + Dp(4), middle + Dp(2)), (x + Dp(8), middle - Dp(2))], 1.5, Map(colors.LineNumber));
					if (shut && lastRow)
					{
						var dots = content.Min.X - state.ScrollX + ColumnX(text, start, text.Length, true) + Dp(6);
						Stroke(RectI.From(dots, top + Dp(2), dots + Dp(20), top + lineHeight - Dp(2)), 1, colors.LineNumber);
						for (var dot = 0; dot < 3; dot++)
							Painter.Fill(RectI.From(dots + Dp(5 + dot * 4), top + lineHeight / 2, dots + Dp(5 + dot * 4) + Dp(2), top + lineHeight / 2 + Dp(2)), Map(colors.LineNumber));
					}
				}
				if (state.LineNumbers && from == 0)
				{
					var number = (line + 1).ToString(System.Globalization.CultureInfo.InvariantCulture);
					var width = (int)Math.Ceiling(number.Length * Painter.Advance('0', font));
					var x = rect.Min.X + gutter - arrows - Dp(state.GutterGap) - width;
					Frame.WithOffset(x, top, () => Painter.DrawText(number, font, Map(colors.LineNumber), 1 << 20, TextAlign.Start));
				}
			}
			if (focused)
				Painter.Fill(state.BlockCaret ? RectI.From(caretLeft, caretTop, caretLeft + BlockWidth(caretText, editor.LineStarts[rows[caretRow].Line] + rows[caretRow].From, caretColumn), caretTop + lineHeight) : state.CaretRect, Map(state.BlockCaret ? colors.Foreground.WithAlpha(0x90) : colors.Foreground));
			foreach (var (anchor, caret) in state.More)
			{
				var at = state.RowOf(caret);
				if (!focused || at < first || at > last || (state.BlockCaret && anchor != caret))
					continue;
				var start = editor.LineStarts[rows[at].Line] + rows[at].From;
				var x = content.Min.X - state.ScrollX + ColumnX(editor.Line(rows[at].Line)[rows[at].From..rows[at].To], start, caret - start);
				if (x >= content.Min.X)
					Painter.Fill(RectI.From(x, rect.Min.Y + at * lineHeight - state.ScrollY, x + 1, rect.Min.Y + (at + 1) * lineHeight - state.ScrollY), Map(colors.Foreground));
			}
		});
		if (maxScrollY > 0)
			state.ScrollY = Math.Max(0, Math.Min(maxScrollY, Scrollbar(state.Bar, RectI.From(rect.Max.X - BarWidth, rect.Min.Y, rect.Max.X, rect.Max.Y), state.ScrollY, contentHeight, rect.Dy)));
	}

	private static int GoMathRound(double value) => (int)Math.Round(value, MidpointRounding.AwayFromZero);

	/// <summary>The first match that ends behind a position.</summary>
	private static int FirstFound(List<(int Start, int End)> found, int position)
	{
		var (low, high) = (0, found.Count);
		while (low < high)
		{
			var middle = (low + high) / 2;
			(low, high) = found[middle].End <= position ? (middle + 1, high) : (low, middle);
		}
		return low;
	}

	private static int FirstToken(List<SyntaxToken> tokens, int position)
	{
		var low = 0;
		var high = tokens.Count;
		while (low < high)
		{
			var middle = (low + high) / 2;
			if (tokens[middle].End <= position)
				low = middle + 1;
			else
				high = middle;
		}
		return low;
	}

	private void DrawLineText(CodeEditorState state, string text, int start, int top, int left, int lineHeight, Func<string, int, int, bool, int> columnX, ref int tokenIndex)
	{
		var colors = state.Colors;
		var font = CodeFont(state);
		var tokens = state.Highlight ? state.Tokens : [];
		var index = FirstToken(tokens, start);
		var drawn = 0;
		var lineEnd = start + text.Length;
		var offsetY = top + Math.Max(0, (lineHeight - Math.Max(1, Sp(state.Size))) / 2);
		void Segment(int from, int to, Rgba color)
		{
			if (to <= from)
				return;
			var hint = state.FirstHint(start + from + 1);
			if (hint < state.Hints.Count && state.Hints[hint].Offset < start + to)
			{
				Segment(from, state.Hints[hint].Offset - start, color);
				Segment(state.Hints[hint].Offset - start, to, color);
				return;
			}
			var piece = text[from..to].Replace("\t", new string(' ', state.Editor.TabWidth), StringComparison.Ordinal);
			var x = left + columnX(text, start, from, false);
			Frame.WithOffset(x, offsetY, () => Painter.DrawText(piece, font, Map(color), 1 << 20, TextAlign.Start));
		}
		for (; index < tokens.Count && tokens[index].Start < lineEnd; index++)
		{
			var token = tokens[index];
			var from = Math.Max(token.Start, start) - start;
			var to = Math.Min(token.End, lineEnd) - start;
			Segment(drawn, from, colors.Foreground);
			Segment(from, to, colors.Scopes.TryGetValue(token.Scope, out var color) ? color : colors.Foreground);
			drawn = Math.Max(drawn, to);
		}
		Segment(drawn, text.Length, colors.Foreground);
		tokenIndex = index;
		var small = HintFont(state);
		for (var hint = state.FirstHint(start); hint < state.Hints.Count && state.Hints[hint].Offset < lineEnd; hint++)
		{
			var (offset, name) = state.Hints[hint];
			var right = left + columnX(text, start, offset - start, false);
			var place = RectI.From(right - HintWidth(state, state.Hints[hint]) + Dp(1), top + Dp(1), right - Dp(3), top + lineHeight - Dp(1));
			Painter.Fill(place, Map(colors.LineNumber.WithAlpha(0x28)));
			Frame.WithOffset(place.Min.X + Dp(3), top + Math.Max(0, (lineHeight - small.Pixels) / 2), () => Painter.DrawText(name, small, Map(colors.Foreground.WithAlpha(0x90)), 1 << 20, TextAlign.Start));
		}
	}

	private string ReadEditorKeys(CodeEditorState state, int pageLines, int lineHeight)
	{
		var typedText = new System.Text.StringBuilder();
		(state.Press, state.Type) = (key => PressKey(state, key, pageLines), text => TypeText(state, text));
		var (keys, texts, after) = (Frame.Keys.TakeKeys(state), Frame.Keys.TakeTyped(state), Frame.Keys.TypedAfter);
		var next = 0;
		void TypeUntil(int pressed)
		{
			for (; next < texts.Count && (next >= after.Count || after[next] <= pressed); next++)
				if (TypeText(state, texts[next]))
					typedText.Append(texts[next]);
		}
		for (var pressed = 0; pressed < keys.Count; pressed++)
		{
			TypeUntil(pressed);
			if (keys[pressed].Pressed)
				PressKey(state, keys[pressed], pageLines);
		}
		TypeUntil(int.MaxValue);
		foreach (var pasted in Frame.Keys.TakePasted(state))
		{
			if (state.PasteHook?.Invoke(pasted) == true || state.ReadOnly)
				continue;
			var lines = pasted.ReplaceLineEndings("\n").Split('\n');
			var apart = state.More.Count > 0 && lines.Length == state.More.Count + 1;
			state.AtCarets(number => state.Editor.Insert(apart ? lines[number] : pasted));
		}
		return typedText.ToString();
	}

	/// <summary>Does what a key press does at the carets.</summary>
	private void PressKey(CodeEditorState state, KeyEventData key, int pageLines)
	{
		if (state.KeyHook?.Invoke(key) == true)
			return;
		var (editor, readOnly) = (state.Editor, state.ReadOnly);
		var ctrl = (key.Modifiers & KeyModifiers.Ctrl) != 0;
		switch (key.Name)
		{
			case "A" when ctrl:
				editor.SelectAll();
				break;
			case "C" when ctrl:
				if (editor.HasSelection)
					Frame.Keys.ClipboardOut = Chosen(state);
				break;
			case "X" when ctrl && !readOnly:
				if (editor.HasSelection)
				{
					Frame.Keys.ClipboardOut = Chosen(state);
					state.AtCarets(_ => editor.Cut());
				}
				break;
			case "Z" when ctrl && !readOnly:
				if ((key.Modifiers & KeyModifiers.Shift) != 0)
					editor.Redo();
				else
					editor.Undo();
				break;
			case "Y" when ctrl && !readOnly:
				editor.Redo();
				break;
			case KeyNames.Escape when state.More.Count > 0:
				editor.SetCaret(editor.Caret, false);
				state.SetCarets([(editor.Caret, editor.Caret)]);
				break;
			default:
				state.AtCarets(_ => MoveOrErase(state, key, pageLines));
				break;
		}
	}

	/// <summary>Writes typed text at the carets, over the text that is there when the editor is set to it; false when it was not written.</summary>
	private static bool TypeText(CodeEditorState state, string text)
	{
		if (text == "\t" || state.TypeHook?.Invoke(text) == true || state.ReadOnly)
			return false;
		state.AtCarets(_ =>
		{
			var editor = state.Editor;
			if (state.Overwrite && !editor.HasSelection)
				editor.Replace(editor.Caret, Math.Min(editor.Caret + text.Length, editor.LineStarts[editor.LineOf(editor.Caret)] + editor.Line(editor.LineOf(editor.Caret)).Length), text, false);
			else
				editor.Insert(text);
		});
		return true;
	}

	/// <summary>What is selected at every caret, one below the other.</summary>
	private static string Chosen(CodeEditorState state) => string.Join('\n', state.Carets.Select(caret => (Start: Math.Min(caret.Anchor, caret.Caret), End: Math.Max(caret.Anchor, caret.Caret))).OrderBy(range => range.Start).Select(range => state.Editor.Text[range.Start..range.End]));

	/// <summary>Moves one caret or erases at it.</summary>
	private static void MoveOrErase(CodeEditorState state, KeyEventData key, int pageLines)
	{
		var (editor, readOnly) = (state.Editor, state.ReadOnly);
		var ctrl = (key.Modifiers & KeyModifiers.Ctrl) != 0;
		var shift = (key.Modifiers & KeyModifiers.Shift) != 0;
		var before = editor.Caret;
		switch (key.Name)
		{
			case KeyNames.LeftArrow:
				editor.MoveLeft(shift, ctrl);
				break;
			case KeyNames.RightArrow:
				editor.MoveRight(shift, ctrl);
				break;
			case KeyNames.UpArrow:
				editor.MoveLines(-1, shift);
				break;
			case KeyNames.DownArrow:
				editor.MoveLines(1, shift);
				break;
			case KeyNames.PageUp:
				editor.MoveLines(-pageLines, shift);
				break;
			case KeyNames.PageDown:
				editor.MoveLines(pageLines, shift);
				break;
			case KeyNames.Home:
				editor.Home(shift, ctrl);
				break;
			case KeyNames.End:
				editor.End(shift, ctrl);
				break;
			case KeyNames.DeleteBackward when !readOnly:
				if (ctrl)
					editor.DeleteWordBackward();
				else
					editor.Backspace();
				break;
			case KeyNames.DeleteForward when !readOnly:
				if (ctrl)
					editor.DeleteWordForward();
				else
					editor.DeleteForward();
				break;
			case KeyNames.Return or KeyNames.Enter when !readOnly:
				var line = editor.Line(editor.LineOf(editor.Caret));
				var indent = state.AutoIndent ? line[..(line.Length - line.TrimStart(' ', '\t').Length)] : "";
				editor.Insert("\n" + indent);
				break;
			case KeyNames.Tab when !readOnly:
				editor.Tab(shift);
				break;
		}
		if (key.Name is KeyNames.LeftArrow or KeyNames.RightArrow or KeyNames.UpArrow or KeyNames.DownArrow or KeyNames.PageUp or KeyNames.PageDown)
			state.SkipHidden(before, shift, key.Name is not (KeyNames.LeftArrow or KeyNames.RightArrow));
	}
}
