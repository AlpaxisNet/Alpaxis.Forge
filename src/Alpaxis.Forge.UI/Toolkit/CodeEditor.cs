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
public readonly record struct CodeMark(int Start, int End, Rgba Color);

/// <summary>The state of a multi-line code editor: text, syntax colours and scroll position.</summary>
public sealed class CodeEditorState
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

	/// <summary>Looks at each key press before the editor does; returning true keeps the editor from acting on it.</summary>
	public Func<KeyEventData, bool>? KeyHook { get; set; }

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

	internal (int Version, int Width, bool Wrap, int Font) RowsKey { get; set; } = (-1, 0, false, 0);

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

	private static void BuildRows(CodeEditorState state, int width, Func<char, double> advance, double space)
	{
		var editor = state.Editor;
		var key = (editor.Version, width, state.Wrap, (int)(space * 100));
		if (state.RowsKey == key && state.Rows.Count > 0)
			return;
		state.RowsKey = key;
		var rows = new List<(int Line, int From, int To)>();
		var first = new List<int>(editor.LineCount);
		for (var line = 0; line < editor.LineCount; line++)
		{
			first.Add(rows.Count);
			var text = editor.Line(line);
			if (!state.Wrap || text.Length == 0)
			{
				rows.Add((line, 0, text.Length));
				continue;
			}
			var from = 0;
			var x = 0.0;
			var lastSpace = -1;
			for (var index = 0; index < text.Length; index++)
			{
				var step = text[index] == '\t' ? editor.TabWidth * space : advance(text[index]);
				if (x + step > width && index > from)
				{
					var cut = lastSpace > from ? lastSpace + 1 : index;
					rows.Add((line, from, cut));
					from = cut;
					x = 0;
					lastSpace = -1;
					for (var again = from; again < index; again++)
					{
						x += text[again] == '\t' ? editor.TabWidth * space : advance(text[again]);
						if (text[again] == ' ')
							lastSpace = again;
					}
				}
				x += step;
				if (text[index] == ' ')
					lastSpace = index;
			}
			rows.Add((line, from, text.Length));
		}
		state.Rows = rows;
		state.LineFirstRow = first;
	}

	private static int RowOfIndex(CodeEditorState state, int index)
	{
		var editor = state.Editor;
		var line = editor.LineOf(index);
		var column = index - editor.LineStarts[line];
		var row = state.LineFirstRow[line];
		while (row + 1 < state.Rows.Count && state.Rows[row + 1].Line == line && column >= state.Rows[row].To)
			row++;
		return row;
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
		var gutter = state.LineNumbers ? (int)Math.Ceiling(digits * Painter.Advance('0', font)) + Dp(state.GutterGap) * 2 : Dp(state.GutterGap);
		var content = RectI.From(rect.Min.X + gutter, rect.Min.Y, rect.Max.X, rect.Max.Y);
		var focused = Frame.IsFocused(state);
		state.ScrollY += info.Scroll.Y;
		state.ScrollX += info.Scroll.X;
		if (state.Wrap)
			state.ScrollX = 0;
		if (info.Started)
			Frame.Focus(state);
		var typed = "";
		if (focused)
			typed = ReadEditorKeys(state, Math.Max(1, rect.Dy / lineHeight), lineHeight);
		BuildRows(state, Math.Max(1, content.Dx - 8), character => Painter.Advance(character, font), space);
		var rows = state.Rows;
		int ColumnX(string text, int column)
		{
			var x = 0.0;
			for (var index = 0; index < column && index < text.Length; index++)
				x += text[index] == '\t' ? editor.TabWidth * space : Painter.Advance(text[index], font);
			return (int)Math.Round(x);
		}
		int IndexAtX(string text, int x)
		{
			var previous = 0;
			for (var index = 1; index <= text.Length; index++)
			{
				var width = ColumnX(text, index);
				if (x < (previous + width) / 2)
					return index - 1;
				previous = width;
			}
			return text.Length;
		}
		int IndexAt(PointI position, out bool onText)
		{
			var row = rows[Math.Max(0, Math.Min(rows.Count - 1, (position.Y + state.ScrollY) / lineHeight))];
			var text = editor.Line(row.Line)[row.From..row.To];
			var x = position.X - gutter + state.ScrollX;
			onText = position.Y + state.ScrollY >= 0 && (position.Y + state.ScrollY) / lineHeight < rows.Count && x >= 0 && x < ColumnX(text, text.Length);
			return editor.LineStarts[row.Line] + row.From + IndexAtX(text, x);
		}
		var linked = -1;
		if (info.Started || info.Dragging)
		{
			var at = IndexAt(info.Position, out var onWord);
			if (info.Started && info.Ctrl && onWord)
				linked = at;
			if (info.Started && info.Double)
				editor.SelectWordAt(at);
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
		var caretRow = RowOfIndex(state, editor.Caret);
		var caretText = editor.Line(rows[caretRow].Line)[rows[caretRow].From..rows[caretRow].To];
		var caretColumn = editor.Caret - editor.LineStarts[rows[caretRow].Line] - rows[caretRow].From;
		var caretX = ColumnX(caretText, caretColumn);
		var contentHeight = rows.Count * lineHeight + (rows.Count * lineHeight <= rect.Dy ? 0 : lineHeight);
		var maxScrollY = Math.Max(0, contentHeight - rect.Dy);
		state.SetScrollRoom(maxScrollY);
		if (state.Followed != (editor.Caret, editor.Version))
		{
			state.Followed = (editor.Caret, editor.Version);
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
		state.Publish(typed, RectI.From(caretLeft, caretTop, caretLeft + 1, caretTop + lineHeight), pointer, linked, contentHeight);
		Frame.WithClip(rect, () =>
		{
			Painter.Fill(rect, Map(colors.Background));
			var first = state.ScrollY / lineHeight;
			var last = Math.Min(rows.Count - 1, (state.ScrollY + rect.Dy) / lineHeight);
			var tokenIndex = 0;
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
					var left = content.Min.X - state.ScrollX + ColumnX(text, Math.Max(0, state.Found[at].Start - start));
					Painter.Fill(RectI.From(Math.Max(content.Min.X, left), top, content.Min.X - state.ScrollX + ColumnX(text, Math.Min(text.Length, state.Found[at].End - start)), top + lineHeight), Map(Th.Warning.WithAlpha(0x50)));
				}
				if (editor.HasSelection)
				{
					var rowFrom = Math.Max(editor.SelectionStart, start);
					var rowTo = Math.Min(editor.SelectionEnd, start + text.Length + (lastRow ? 1 : 0));
					if (rowFrom < rowTo || (lastRow && editor.SelectionStart <= start && editor.SelectionEnd > start + text.Length))
					{
						var left = ColumnX(text, rowFrom - start);
						var right = ColumnX(text, Math.Min(text.Length, rowTo - start)) + (lastRow && rowTo > start + text.Length ? (int)space : 0);
						Painter.Fill(RectI.From(content.Min.X - state.ScrollX + left, top, content.Min.X - state.ScrollX + right, top + lineHeight), Map(colors.Selection));
					}
				}
				Frame.WithClip(content, () =>
				{
					DrawLineText(state, text, start, top, content.Min.X - state.ScrollX, lineHeight, ColumnX, ref tokenIndex);
					foreach (var at in state.Pair is { } pair ? new[] { pair.Open, pair.Close } : [])
						if (at >= start && at < start + text.Length)
							Stroke(RectI.From(content.Min.X - state.ScrollX + ColumnX(text, at - start) - 1, top, content.Min.X - state.ScrollX + ColumnX(text, at - start + 1) + 1, top + lineHeight), 1, colors.Foreground.WithAlpha(0xa0));
					foreach (var mark in state.Marks)
					{
						if (mark.Start > start + text.Length || mark.End <= start)
							continue;
						var left = content.Min.X - state.ScrollX + ColumnX(text, Math.Max(0, mark.Start - start));
						var right = Math.Max(left + (int)space, content.Min.X - state.ScrollX + ColumnX(text, Math.Min(text.Length, mark.End - start)));
						var step = Math.Max(2, Dp(2));
						for (var x = left; x < right; x += step)
							Painter.Fill(RectI.From(x, top + lineHeight - Dp(3) + ((x - left) / step % 2 == 0 ? Dp(1) : 0), Math.Min(right, x + step), top + lineHeight - Dp(3) + ((x - left) / step % 2 == 0 ? Dp(1) : 0) + Math.Max(1, Dp(1))), Map(mark.Color));
					}
				});
				if (state.ChangedLines?.Contains(line) == true)
					Painter.Fill(RectI.From(rect.Min.X, top, rect.Min.X + Dp(3), top + lineHeight), Map(Th.Accent));
				if (state.LineNumbers && from == 0)
				{
					var number = (line + 1).ToString(System.Globalization.CultureInfo.InvariantCulture);
					var width = (int)Math.Ceiling(number.Length * Painter.Advance('0', font));
					var x = rect.Min.X + gutter - Dp(state.GutterGap) - width;
					Frame.WithOffset(x, top, () => Painter.DrawText(number, font, Map(colors.LineNumber), 1 << 20, TextAlign.Start));
				}
			}
			if (focused)
				Painter.Fill(state.CaretRect, Map(colors.Foreground));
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

	private void DrawLineText(CodeEditorState state, string text, int start, int top, int left, int lineHeight, Func<string, int, int> columnX, ref int tokenIndex)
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
			var piece = text[from..to].Replace("\t", new string(' ', state.Editor.TabWidth), StringComparison.Ordinal);
			var x = left + columnX(text, from);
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
	}

	private string ReadEditorKeys(CodeEditorState state, int pageLines, int lineHeight)
	{
		var editor = state.Editor;
		var typedText = new System.Text.StringBuilder();
		var readOnly = state.ReadOnly;
		foreach (var key in Frame.Keys.TakeKeys(state))
		{
			if (!key.Pressed)
				continue;
			if (state.KeyHook?.Invoke(key) == true)
				continue;
			var ctrl = (key.Modifiers & KeyModifiers.Ctrl) != 0;
			var shift = (key.Modifiers & KeyModifiers.Shift) != 0;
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
				case "A" when ctrl:
					editor.SelectAll();
					break;
				case "C" when ctrl:
					if (editor.HasSelection)
						Frame.Keys.ClipboardOut = editor.SelectedText;
					break;
				case "X" when ctrl && !readOnly:
					if (editor.HasSelection)
						Frame.Keys.ClipboardOut = editor.Cut();
					break;
				case "Z" when ctrl && !readOnly:
					if (shift)
						editor.Redo();
					else
						editor.Undo();
					break;
				case "Y" when ctrl && !readOnly:
					editor.Redo();
					break;
			}
		}
		foreach (var typed in Frame.Keys.TakeTyped(state))
		{
			if (typed == "\t" || readOnly)
				continue;
			editor.Insert(typed);
			typedText.Append(typed);
		}
		foreach (var pasted in Frame.Keys.TakePasted(state))
			if (!readOnly)
				editor.Insert(pasted);
		return typedText.ToString();
	}
}
