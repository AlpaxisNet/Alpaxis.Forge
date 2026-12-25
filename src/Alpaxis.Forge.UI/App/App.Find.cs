using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Alpaxis.Forge.Geometry;
using Alpaxis.Forge.Scripting;
using Alpaxis.Forge.UI.Toolkit;

namespace Alpaxis.Forge.UI.App;

public sealed partial class ForgeEditor
{
	private enum FindMode
	{
		Find,
		Replace,
		Line,
	}

	/// <summary>The bar over a script or text that finds, replaces and goes to a line.</summary>
	private sealed class FindBar
	{
		/// <summary>The text the bar is open for; null while it is closed.</summary>
		public ScriptDoc? For { get; set; }

		public FindMode Mode { get; set; }

		public InputState Query { get; } = new();

		public InputState Replacement { get; } = new();

		public InputState Line { get; } = new();

		public FindOptions Options { get; set; } = new();

		public string Note { get; set; } = "";

		/// <summary>Whether the field gets the keyboard when it is drawn next.</summary>
		public bool Focus { get; set; }

		/// <summary>What was looked for when the caret last went to a match.</summary>
		public (string Query, FindOptions Options) Asked { get; set; } = ("", new());

		/// <summary>What the marked matches were found for.</summary>
		public (ScriptDoc? Doc, int Version, string Query, FindOptions Options) Marked { get; set; } = (null, -1, "", new());
	}

	private readonly FindBar _find = new();

	private void OpenFind(ScriptDoc sd, FindMode mode, bool take)
	{
		var editor = sd.Editor.Editor;
		if (mode == FindMode.Line)
			_find.Line.SetText((editor.LineOf(editor.Caret) + 1).ToString(CultureInfo.InvariantCulture));
		else if (take && editor.HasSelection && !editor.SelectedText.Contains('\n', StringComparison.Ordinal))
			_find.Query.SetText(editor.SelectedText);
		(_find.For, _find.Mode, _find.Note, _find.Focus) = (sd, mode == FindMode.Replace && sd.Editor.ReadOnly ? FindMode.Find : mode, "", true);
		_find.Asked = (_find.Query.Text, _find.Options);
		(mode == FindMode.Line ? _find.Line : _find.Query).Editor.SelectAll();
	}

	/// <summary>Reads the keys that find and go to a line, which work in the text and in the bar.</summary>
	private bool FindKey(ScriptDoc sd, KeyEventData key, bool inBar)
	{
		var ctrl = (key.Modifiers & (KeyModifiers.Ctrl | KeyModifiers.Alt)) == KeyModifiers.Ctrl;
		switch (key.Name)
		{
			case "F" when ctrl:
				OpenFind(sd, FindMode.Find, !inBar);
				return true;
			case "H" when ctrl:
				OpenFind(sd, FindMode.Replace, !inBar);
				return true;
			case "G" when ctrl:
				OpenFind(sd, FindMode.Line, false);
				return true;
			case "F3":
				FindNext(sd, (key.Modifiers & KeyModifiers.Shift) != 0);
				return true;
		}
		return false;
	}

	private void FindNext(ScriptDoc sd, bool backwards)
	{
		var (editor, query) = (sd.Editor.Editor, _find.Query.Text);
		if (query == "")
		{
			OpenFind(sd, FindMode.Find, true);
			return;
		}
		var found = backwards ? TextSearch.FindPrevious(editor.Text, query, editor.SelectionStart, _find.Options) : TextSearch.FindNext(editor.Text, query, editor.SelectionEnd, _find.Options);
		_find.Note = "";
		if (found is { } range)
			editor.Select(range.Start, range.End);
	}

	private void ReplaceNext(ScriptDoc sd)
	{
		var editor = sd.Editor.Editor;
		if (sd.Editor.ReadOnly || _find.Query.Text == "")
			return;
		var before = editor.Text;
		var result = TextSearch.Replace(before, _find.Query.Text, _find.Replacement.Text, new TextRange(editor.SelectionStart, editor.SelectionEnd - editor.SelectionStart), _find.Options);
		_find.Note = "";
		if (result.Replaced is { } replaced)
			editor.Replace(replaced.Start, replaced.End + before.Length - result.Text.Length, result.Text[replaced.Start..replaced.End], false);
		if (result.NextMatch is { } next)
			editor.Select(next.Start, next.End);
	}

	private void ReplaceAll(ScriptDoc sd)
	{
		var editor = sd.Editor.Editor;
		if (sd.Editor.ReadOnly || _find.Query.Text == "")
			return;
		var result = TextSearch.ReplaceAll(editor.Text, _find.Query.Text, _find.Replacement.Text, editor.Caret, _find.Options);
		if (result.Count > 0)
		{
			editor.Replace(0, editor.Text.Length, result.Text, false);
			editor.SetCaret(result.Caret, false);
		}
		_find.Note = result.Count == 1 ? "1 replaced" : string.Create(CultureInfo.InvariantCulture, $"{result.Count} replaced");
	}

	private void CloseFind(UiContext c, ScriptDoc sd)
	{
		_find.For = null;
		c.Frame.Focus(sd.Editor);
	}

	private void GoToTypedLine(UiContext c, ScriptDoc sd)
	{
		var editor = sd.Editor.Editor;
		editor.SetCaret(editor.LineStarts[GoToLine.Parse(_find.Line.Text, editor.LineCount) - 1], false);
		CloseFind(c, sd);
	}

	/// <summary>Draws the bar when it is open for a text and returns what is left for the text.</summary>
	private RectI DrawFind(UiContext c, RectI area, ScriptDoc sd)
	{
		if (_find.For != sd || _find.Mode == FindMode.Line)
		{
			sd.Editor.Found = [];
			if (_find.Marked.Doc == sd)
				_find.Marked = (null, -1, "", _find.Options);
		}
		if (_find.For != sd)
			return area;
		var (row, gap, high) = (c.Dp(30), c.Dp(4), c.Dp(22));
		var bar = RectI.From(area.Min.X, area.Min.Y, area.Max.X, area.Min.Y + (_find.Mode == FindMode.Replace ? 2 * row - gap : row));
		c.MarkRect("find", bar);
		c.Fill(bar, c.Th.PanelHeader);
		c.Fill(RectI.From(bar.Min.X, bar.Max.Y - 1, bar.Max.X, bar.Max.Y), c.Th.Border);
		var top = bar.Min.Y + gap;
		var x = bar.Min.X + c.Dp(8);
		var field = RectI.From(x, top, x + (_find.Mode == FindMode.Line ? c.Dp(90) : Math.Clamp(bar.Dx - c.Dp(350), c.Dp(90), c.Dp(300))), top + high);
		var close = RectI.From(bar.Max.X - c.Dp(6) - high, top, bar.Max.X - c.Dp(6), top + high);
		var input = _find.Mode == FindMode.Line ? _find.Line : _find.Query;
		if (_find.Focus)
		{
			_find.Focus = false;
			c.Frame.Focus(input);
		}
		x = field.Max.X + gap;
		bool Tool(string id, string label, string icon, string tip, int width, bool active, bool disabled)
		{
			var place = RectI.From(x, top, x + c.Dp(width), top + high);
			c.MarkRect("find." + id, place);
			x = place.Max.X + gap;
			return c.Button(Bs("find." + id), place, label, new ButtonOptions { Kind = ButtonKind.Small, Icon = icon == "" ? null : Icon(icon, c.Th.Text), IconSize = 12, Active = active, Disabled = disabled, Tooltip = tip });
		}
		void Field(string id, InputState state, RectI place, string hint, Action<bool> enter)
		{
			state.KeyHook = key =>
			{
				if (key.Name == KeyNames.Escape)
					CloseFind(c, sd);
				else if (key.Name is KeyNames.Return or KeyNames.Enter)
					enter((key.Modifiers & KeyModifiers.Shift) != 0);
				else
					return FindKey(sd, key, true);
				return true;
			};
			c.MarkRect("find." + id, place);
			c.Input(state, place, "", hint);
		}
		if (_find.Mode == FindMode.Line)
		{
			Field("line", input, field, "Line", _ => GoToTypedLine(c, sd));
			if (Tool("go", "Go", "", "Go to this line (Enter)", 40, false, false))
				GoToTypedLine(c, sd);
			c.TextMid(RectI.From(x + gap, top, close.Min.X, top + high), string.Create(CultureInfo.InvariantCulture, $"of {sd.Editor.Editor.LineCount} lines"), c.Metrics.SmallSize, c.Th.TextDim, TextAlign.Start);
		}
		else
		{
			Field("query", input, field, "Find", backwards => FindNext(sd, backwards));
			var options = _find.Options;
			if (Tool("case", "Aa", "", "Match upper and lower case", 34, options.CaseSensitive, false))
				_find.Options = options with { CaseSensitive = !options.CaseSensitive };
			if (Tool("word", "W", "", "Whole words only", 34, options.WholeWord, false))
				_find.Options = options with { WholeWord = !options.WholeWord };
			if (Tool("regex", ".*", "", "Regular expression", 34, options.UseRegex, false))
				_find.Options = options with { UseRegex = !options.UseRegex };
			if (_find.Asked != (_find.Query.Text, _find.Options))
				FindAsTyped(sd);
			MarkFound(sd);
			var none = sd.Editor.Found.Count == 0;
			if (Tool("previous", "", "chevron-up", "Previous match (Shift+F3)", 26, false, none))
				FindNext(sd, true);
			if (Tool("next", "", "chevron-down", "Next match (F3)", 26, false, none))
				FindNext(sd, false);
			OneLine(c, RectI.From(x + gap, top, close.Min.X - gap, top + high), FindNote(sd), c.Metrics.SmallSize, none && _find.Query.Text != "" && _find.Note == "" ? c.Th.Warning : c.Th.TextDim);
			if (_find.Mode == FindMode.Replace)
			{
				(top, x) = (top + row - gap, field.Max.X + gap);
				var second = RectI.From(field.Min.X, top, field.Max.X, top + high);
				(_find.Query.Next, _find.Replacement.Next) = (_find.Replacement, _find.Query);
				Field("replacement", _find.Replacement, second, "Replace with", _ => ReplaceNext(sd));
				if (Tool("replace", "Replace", "", "Replace this match and go to the next (Enter)", 62, false, none))
					ReplaceNext(sd);
				if (Tool("all", "All", "", "Replace every match", 40, false, none))
					ReplaceAll(sd);
				MarkFound(sd);
			}
			else
			{
				_find.Query.Next = null;
			}
		}
		c.MarkRect("find.close", close);
		if (c.Button(Bs("find.close"), close, "", new ButtonOptions { Kind = ButtonKind.Flat, Icon = Icon("times", c.Th.Text), IconSize = 12, Tooltip = "Close (Escape)" }))
			CloseFind(c, sd);
		return RectI.From(area.Min.X, bar.Max.Y, area.Max.X, area.Max.Y);
	}

	/// <summary>Goes to the first match from the selection on while the text to find is typed.</summary>
	private void FindAsTyped(ScriptDoc sd)
	{
		var editor = sd.Editor.Editor;
		(_find.Asked, _find.Note) = ((_find.Query.Text, _find.Options), "");
		if (TextSearch.FindNext(editor.Text, _find.Query.Text, editor.SelectionStart, _find.Options) is { } range)
			editor.Select(range.Start, range.End);
	}

	private void MarkFound(ScriptDoc sd)
	{
		var key = (sd, sd.Editor.Editor.Version, _find.Query.Text, _find.Options);
		if (_find.Marked == key)
			return;
		_find.Marked = key;
		sd.Editor.Found = [.. TextSearch.FindAll(sd.Editor.Text, _find.Query.Text, _find.Options).Select(range => (range.Start, range.End))];
	}

	private string FindNote(ScriptDoc sd)
	{
		var (found, editor) = (sd.Editor.Found, sd.Editor.Editor);
		if (_find.Note != "" || _find.Query.Text == "")
			return _find.Note;
		if (found.Count == 0)
			return "Not found";
		var current = found.BinarySearch((editor.SelectionStart, editor.SelectionEnd));
		return current >= 0 ? string.Create(CultureInfo.InvariantCulture, $"{current + 1} of {found.Count}") : string.Create(CultureInfo.InvariantCulture, $"{found.Count} found");
	}

	/// <summary>Selects the word at the caret, or adds a caret at the next place the selected text is at.</summary>
	private static void NextOccurrence(CodeEditorState state)
	{
		var editor = state.Editor;
		if (!editor.HasSelection)
		{
			if (LineEditing.WordAt(editor.Text, editor.Caret) is { } word)
				editor.Select(word.Start, word.End);
			return;
		}
		var (text, sought, carets) = (editor.Text, editor.SelectedText, state.Carets);
		var taken = carets.Select(caret => Math.Min(caret.Anchor, caret.Caret)).ToHashSet();
		var from = editor.SelectionEnd;
		for (var tries = 0; tries <= taken.Count; tries++)
		{
			var found = text.IndexOf(sought, from, StringComparison.Ordinal) is >= 0 and var ahead ? ahead : text.IndexOf(sought, StringComparison.Ordinal);
			if (!taken.Contains(found))
			{
				state.SetCarets([(found, found + sought.Length), .. carets]);
				return;
			}
			from = found + sought.Length;
		}
	}

	/// <summary>Adds a caret on the line above the first or below the last one.</summary>
	private static void CaretBeside(CodeEditorState state, int step)
	{
		var (editor, carets) = (state.Editor, state.Carets);
		var outer = step < 0 ? carets.Min(caret => caret.Caret) : carets.Max(caret => caret.Caret);
		var line = editor.LineOf(outer);
		if (line + step < 0 || line + step >= editor.LineCount)
			return;
		var at = editor.IndexOf(line + step, editor.Caret - editor.LineStarts[editor.LineOf(editor.Caret)]);
		state.SetCarets([(at, at), .. carets]);
	}

	/// <summary>Reads the keys that change whole lines, grow the selection or add carets.</summary>
	private static bool LineKey(ScriptDoc sd, KeyEventData key)
	{
		var (state, editor) = (sd.Editor, sd.Editor.Editor);
		var ctrl = (key.Modifiers & KeyModifiers.Ctrl) != 0;
		var shift = (key.Modifiers & KeyModifiers.Shift) != 0;
		var alt = (key.Modifiers & KeyModifiers.Alt) != 0;
		TextSelection now = new(editor.Anchor, editor.Caret);
		IReadOnlyList<TextSelection> all = [.. state.Carets.Select(caret => new TextSelection(caret.Anchor, caret.Caret))];
		switch (key.Name)
		{
			case "L" when ctrl && !shift && !alt:
				SelectAll(LineEditing.SelectLines(editor.Text, all));
				return true;
			case "L" when ctrl && shift && !alt:
				SelectAll(LineEditing.AllOccurrences(editor.Text, now));
				return true;
			case "D" when ctrl && !shift && !alt:
				NextOccurrence(state);
				return true;
			case "I" when alt && shift && !ctrl:
				SelectAll(LineEditing.SplitIntoLines(editor.Text, all, false));
				return true;
			case KeyNames.UpArrow or KeyNames.DownArrow when ctrl && alt && !shift:
				CaretBeside(state, key.Name == KeyNames.UpArrow ? -1 : 1);
				return true;
			case "\\" when ctrl && shift && !alt:
				if (CodePairs.Partner(editor.Text, editor.Caret) is { } partner)
					editor.SetCaret(partner, false);
				return true;
			case "[" or "]" when ctrl && shift && !alt:
				state.FoldAtCaret(key.Name == "[");
				return true;
			case KeyNames.RightArrow when alt && shift && !ctrl:
				var larger = LineEditing.Expand(editor.Text, now);
				if (sd.Assist.Grown.Count == 0 || sd.Assist.Grown[^1].To != now)
					sd.Assist.Grown.Clear();
				if (larger != now)
					sd.Assist.Grown.Add((now, larger));
				Select(larger);
				return true;
			case KeyNames.LeftArrow when alt && shift && !ctrl:
				if (sd.Assist.Grown.Count > 0 && sd.Assist.Grown[^1].To == now)
				{
					Select(sd.Assist.Grown[^1].From);
					sd.Assist.Grown.RemoveAt(sd.Assist.Grown.Count - 1);
				}
				return true;
		}
		Func<string, IReadOnlyList<TextSelection>, LineEditResult>? edit = (key.Name, ctrl, shift, alt) switch
		{
			(KeyNames.UpArrow, false, false, true) => (text, at) => LineEditing.MoveLines(text, at, -1),
			(KeyNames.DownArrow, false, false, true) => (text, at) => LineEditing.MoveLines(text, at, 1),
			(KeyNames.UpArrow, false, true, true) => (text, at) => LineEditing.CopyLines(text, at, -1),
			(KeyNames.DownArrow, false, true, true) => (text, at) => LineEditing.CopyLines(text, at, 1),
			("K", true, true, false) => LineEditing.DeleteLines,
			(KeyNames.Return or KeyNames.Enter, true, _, false) => (text, at) => LineEditing.InsertLine(text, at, shift, state.AutoIndent),
			("]", true, false, false) => (text, at) => LineEditing.Indent(text, at, editor.SoftTab ? new string(' ', editor.TabWidth) : "\t"),
			("[", true, false, false) => (text, at) => LineEditing.Outdent(text, at, editor.TabWidth),
			("/", true, false, false) => (text, at) => LineEditing.CommentLines(text, at, sd.Plain ? "#" : "//", CommentChange.Toggle),
			("A", false, true, true) when !sd.Plain => LineEditing.ToggleBlockComment,
			_ => null,
		};
		if (edit is null)
			return false;
		if (state.ReadOnly)
			return true;
		var before = editor.Text;
		var result = edit(before, all);
		if (result.Edits.Count > 0)
		{
			var (from, to) = (result.Edits.Min(change => change.Offset), result.Edits.Max(change => change.Offset + change.Length));
			var after = LineEditing.Apply(before, result.Edits);
			editor.Replace(from, to, after[from..(after.Length - before.Length + to)], false);
		}
		SelectAll(result.Selections);
		return true;
		void SelectAll(IReadOnlyList<TextSelection> selections) => state.SetCarets([.. selections.Select(selection => (selection.Anchor, selection.Caret))]);
		void Select(TextSelection selection) => editor.Select(selection.Anchor, selection.Caret);
	}
}
