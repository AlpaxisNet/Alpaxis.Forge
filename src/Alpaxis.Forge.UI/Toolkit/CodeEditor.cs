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

/// <summary>The state of a multi-line code editor: text, syntax colours and scroll position.</summary>
public sealed class CodeEditorState
{
	/// <summary>The text, caret and history.</summary>
	public TextEditorModel Editor { get; } = new() { TabWidth = 2, SoftTab = true };

	/// <summary>The syntax tokens, in order; the owner refreshes them when the text changes.</summary>
	public List<SyntaxToken> Tokens { get; set; } = [];

	/// <summary>The colours.</summary>
	public CodeColors Colors { get; set; } = new();

	/// <summary>The font alias.</summary>
	public string Font { get; set; } = "monospace";

	/// <summary>The font size in sp.</summary>
	public double Size { get; set; } = 12;

	/// <summary>The line height as a multiple of the font size.</summary>
	public double LineHeight { get; set; } = 1.35;

	/// <summary>Whether line numbers are shown.</summary>
	public bool LineNumbers { get; set; } = true;

	/// <summary>The gap after the line numbers, in dp.</summary>
	public double GutterGap { get; set; } = 10;

	/// <summary>The vertical scroll in pixels.</summary>
	public int ScrollY { get; set; }

	/// <summary>The horizontal scroll in pixels.</summary>
	public int ScrollX { get; set; }

	/// <summary>The pointer area.</summary>
	public PointerArea Area { get; } = new();

	/// <summary>The text.</summary>
	public string Text => Editor.Text;

	/// <summary>Replaces the text.</summary>
	public void SetText(string text) => Editor.SetText(text);
}

public sealed partial class UiContext
{
	/// <summary>Draws a code editor in a rectangle and reads its input.</summary>
	public void CodeEditor(CodeEditorState state, RectI rect)
	{
		var editor = state.Editor;
		var colors = state.Colors;
		var info = state.Area.Update(Frame, rect, PointerCursor.Text);
		var font = FieldFont(state.Size);
		var lineHeight = Math.Max(1, GoMathRound(Sp(state.Size) * state.LineHeight));
		var space = Painter.Advance(' ', font);
		var digits = Math.Max(2, editor.LineCount.ToString(System.Globalization.CultureInfo.InvariantCulture).Length);
		var gutter = state.LineNumbers ? (int)Math.Ceiling(digits * Painter.Advance('0', font)) + Dp(state.GutterGap) * 2 : Dp(state.GutterGap);
		var content = RectI.From(rect.Min.X + gutter, rect.Min.Y, rect.Max.X, rect.Max.Y);
		var focused = Frame.IsFocused(state);
		state.ScrollY -= info.Scroll.Y;
		state.ScrollX -= info.Scroll.X;
		if (info.Started)
			Frame.Focus(state);
		if (focused)
			ReadEditorKeys(state, Math.Max(1, rect.Dy / lineHeight), lineHeight);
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
		if (info.Started || info.Dragging)
		{
			var line = Math.Max(0, Math.Min(editor.LineCount - 1, (info.Position.Y + state.ScrollY) / lineHeight));
			var column = IndexAtX(editor.Line(line), info.Position.X - gutter + state.ScrollX);
			var at = editor.IndexOf(line, column);
			if (info.Started && info.Double)
				editor.SelectWordAt(at);
			else
				editor.SetCaret(at, !info.Started || info.Shift);
		}
		var caretLine = editor.LineOf(editor.Caret);
		var caretText = editor.Line(caretLine);
		var caretColumn = editor.Caret - editor.LineStarts[caretLine];
		var caretX = ColumnX(caretText, caretColumn);
		var maxScrollY = Math.Max(0, editor.LineCount * lineHeight - rect.Dy + lineHeight);
		if (focused)
		{
			if (caretLine * lineHeight < state.ScrollY)
				state.ScrollY = caretLine * lineHeight;
			if ((caretLine + 1) * lineHeight > state.ScrollY + rect.Dy)
				state.ScrollY = (caretLine + 1) * lineHeight - rect.Dy;
			if (caretX < state.ScrollX)
				state.ScrollX = caretX;
			if (caretX > state.ScrollX + content.Dx - 8)
				state.ScrollX = caretX - content.Dx + 8;
		}
		state.ScrollY = Math.Max(0, Math.Min(maxScrollY, state.ScrollY));
		state.ScrollX = Math.Max(0, state.ScrollX);
		Frame.WithClip(rect, () =>
		{
			Painter.Fill(rect, Map(colors.Background));
			var first = state.ScrollY / lineHeight;
			var last = Math.Min(editor.LineCount - 1, (state.ScrollY + rect.Dy) / lineHeight);
			var tokenIndex = FirstToken(state.Tokens, editor.LineStarts[Math.Min(first, editor.LineCount - 1)]);
			for (var line = first; line <= last && line < editor.LineCount; line++)
			{
				var top = rect.Min.Y + line * lineHeight - state.ScrollY;
				var start = editor.LineStarts[line];
				var text = editor.Line(line);
				if (line == caretLine && focused)
					Painter.Fill(RectI.From(rect.Min.X, top, rect.Max.X, top + lineHeight), Map(colors.Line.WithAlpha(0x90)));
				if (editor.HasSelection)
				{
					var from = Math.Max(editor.SelectionStart, start);
					var to = Math.Min(editor.SelectionEnd, start + text.Length + 1);
					if (from < to || (editor.SelectionStart <= start && editor.SelectionEnd > start + text.Length))
					{
						var left = ColumnX(text, from - start);
						var right = ColumnX(text, Math.Min(text.Length, to - start)) + (to > start + text.Length ? (int)space : 0);
						Painter.Fill(RectI.From(content.Min.X - state.ScrollX + left, top, content.Min.X - state.ScrollX + right, top + lineHeight), Map(colors.Selection));
					}
				}
				Frame.WithClip(content, () => DrawLineText(state, text, start, top, content.Min.X - state.ScrollX, lineHeight, ColumnX, ref tokenIndex));
				if (state.LineNumbers)
				{
					var number = (line + 1).ToString(System.Globalization.CultureInfo.InvariantCulture);
					var width = (int)Math.Ceiling(number.Length * Painter.Advance('0', font));
					var x = rect.Min.X + gutter - Dp(state.GutterGap) - width;
					Frame.WithOffset(x, top, () => Painter.DrawText(number, font, Map(colors.LineNumber), 1 << 20, TextAlign.Start));
				}
			}
			if (focused)
				Painter.Fill(RectI.From(content.Min.X - state.ScrollX + caretX, rect.Min.Y + caretLine * lineHeight - state.ScrollY, content.Min.X - state.ScrollX + caretX + 1, rect.Min.Y + (caretLine + 1) * lineHeight - state.ScrollY), Map(colors.Foreground));
		});
	}

	private static int GoMathRound(double value) => (int)Math.Round(value, MidpointRounding.AwayFromZero);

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
		var font = FieldFont(state.Size);
		var tokens = state.Tokens;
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

	private void ReadEditorKeys(CodeEditorState state, int pageLines, int lineHeight)
	{
		var editor = state.Editor;
		foreach (var key in Frame.Keys.TakeKeys(state))
		{
			if (!key.Pressed)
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
				case KeyNames.DeleteBackward:
					if (ctrl)
						editor.DeleteWordBackward();
					else
						editor.Backspace();
					break;
				case KeyNames.DeleteForward:
					if (ctrl)
						editor.DeleteWordForward();
					else
						editor.DeleteForward();
					break;
				case KeyNames.Return or KeyNames.Enter:
					var line = editor.Line(editor.LineOf(editor.Caret));
					var indent = line[..(line.Length - line.TrimStart(' ', '\t').Length)];
					editor.Insert("\n" + indent);
					break;
				case KeyNames.Tab:
					editor.Tab(shift);
					break;
				case "A" when ctrl:
					editor.SelectAll();
					break;
				case "C" when ctrl:
					if (editor.HasSelection)
						Frame.Keys.ClipboardOut = editor.SelectedText;
					break;
				case "X" when ctrl:
					if (editor.HasSelection)
						Frame.Keys.ClipboardOut = editor.Cut();
					break;
				case "Z" when ctrl:
					if (shift)
						editor.Redo();
					else
						editor.Undo();
					break;
				case "Y" when ctrl:
					editor.Redo();
					break;
			}
		}
		foreach (var typed in Frame.Keys.TakeTyped(state))
			if (typed != "\t")
				editor.Insert(typed);
		foreach (var pasted in Frame.Keys.TakePasted(state))
			editor.Insert(pasted);
	}
}
