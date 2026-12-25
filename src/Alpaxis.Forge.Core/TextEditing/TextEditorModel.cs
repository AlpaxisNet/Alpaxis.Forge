using System;
using System.Collections.Generic;
using System.Text;

namespace Alpaxis.Forge.TextEditing;

/// <summary>One change of a text.</summary>
/// <param name="Start">Where it is.</param>
/// <param name="Removed">How many characters were taken away there.</param>
/// <param name="Added">How many characters were put there.</param>
public readonly record struct TextChange(int Start, int Removed, int Added);

/// <summary>The text of an editor with its caret, selection and undo history; it knows nothing of how the text is drawn.</summary>
public sealed class TextEditorModel
{
	private readonly List<Edit> _undo = [];
	private readonly List<Edit> _redo = [];
	private List<int>? _lineStarts;
	private int _groups;
	private int _lowest;
	private bool _whole;
	private int _group;
	private string _text = "";

	/// <summary>Whether the text is one line: line breaks are not accepted.</summary>
	public bool SingleLine { get; set; }

	/// <summary>The width of a tab stop in characters.</summary>
	public int TabWidth { get; set; } = 4;

	/// <summary>Whether a tab key inserts spaces up to the next tab stop.</summary>
	public bool SoftTab { get; set; } = true;

	/// <summary>Whether Home goes to the first character of a line that is no space before it goes to its start.</summary>
	public bool SmartHome { get; set; } = true;

	/// <summary>The text.</summary>
	public string Text => _text;

	/// <summary>The caret position, from 0 to the length.</summary>
	public int Caret { get; private set; }

	/// <summary>The other end of the selection; equal to the caret when nothing is selected.</summary>
	public int Anchor { get; private set; }

	/// <summary>A number that changes whenever the text changes.</summary>
	public int Version { get; private set; }

	/// <summary>Whether there is a change to undo.</summary>
	public bool CanUndo => _undo.Count > 0;

	/// <summary>Whether there is an undone change to redo.</summary>
	public bool CanRedo => _redo.Count > 0;

	/// <summary>Is told of every change of the text; null stands for another text in its place.</summary>
	public Action<TextChange?>? Edited { get; set; }

	/// <summary>Whether some text is selected.</summary>
	public bool HasSelection => Caret != Anchor;

	/// <summary>The start of the selection.</summary>
	public int SelectionStart => Math.Min(Caret, Anchor);

	/// <summary>The end of the selection.</summary>
	public int SelectionEnd => Math.Max(Caret, Anchor);

	/// <summary>The selected text.</summary>
	public string SelectedText => _text[SelectionStart..SelectionEnd];

	/// <summary>The index of the first character of each line.</summary>
	public IReadOnlyList<int> LineStarts
	{
		get
		{
			if (_lineStarts is null)
			{
				_lineStarts = [0];
				for (var index = 0; index < _text.Length; index++)
					if (_text[index] == '\n')
						_lineStarts.Add(index + 1);
			}
			return _lineStarts;
		}
	}

	/// <summary>The number of lines.</summary>
	public int LineCount => LineStarts.Count;

	/// <summary>Replaces the text and clears the history.</summary>
	public void SetText(string text)
	{
		_text = SingleLine ? text.Replace("\r", "", StringComparison.Ordinal).Replace("\n", "", StringComparison.Ordinal) : text.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n');
		Caret = Anchor = Math.Min(Caret, _text.Length);
		_undo.Clear();
		_redo.Clear();
		Changed();
		Edited?.Invoke(null);
	}

	/// <summary>Moves the caret and, unless extending, drops the selection.</summary>
	public void SetCaret(int index, bool extend)
	{
		Caret = index > Caret ? Characters.EndOf(_text, index) : Characters.StartOf(_text, index);
		if (!extend)
			Anchor = Caret;
	}

	/// <summary>Selects a range.</summary>
	public void Select(int anchor, int caret)
	{
		Anchor = Math.Max(0, Math.Min(_text.Length, anchor));
		Caret = Math.Max(0, Math.Min(_text.Length, caret));
	}

	/// <summary>Selects everything.</summary>
	public void SelectAll() => Select(0, _text.Length);

	/// <summary>The line a position is on.</summary>
	public int LineOf(int index)
	{
		var starts = LineStarts;
		var low = 0;
		var high = starts.Count - 1;
		while (low < high)
		{
			var middle = (low + high + 1) / 2;
			if (starts[middle] <= index)
				low = middle;
			else
				high = middle - 1;
		}
		return low;
	}

	/// <summary>The position of a column on a line, clamped to the line.</summary>
	public int IndexOf(int line, int column)
	{
		line = Math.Max(0, Math.Min(LineCount - 1, line));
		var start = LineStarts[line];
		var end = line + 1 < LineCount ? LineStarts[line + 1] - 1 : _text.Length;
		return Math.Max(start, Math.Min(end, start + Math.Max(0, column)));
	}

	/// <summary>The text of a line without its line break.</summary>
	public string Line(int line)
	{
		var start = LineStarts[line];
		var end = line + 1 < LineCount ? LineStarts[line + 1] - 1 : _text.Length;
		return _text[start..end];
	}

	/// <summary>Types text over the selection.</summary>
	public void Insert(string text)
	{
		if (SingleLine)
			text = text.Replace("\r", "", StringComparison.Ordinal).Replace("\n", "", StringComparison.Ordinal);
		else
			text = text.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n');
		if (text == "" && !HasSelection)
			return;
		Replace(SelectionStart, SelectionEnd, text, text.Length == 1 && text[0] != '\n');
	}

	/// <summary>Deletes the selection, or the character before the caret.</summary>
	public void Backspace()
	{
		if (HasSelection)
			Replace(SelectionStart, SelectionEnd, "", false);
		else if (Caret > 0)
			Replace(Characters.Before(_text, Caret), Caret, "", true);
	}

	/// <summary>Deletes the selection, or the character after the caret.</summary>
	public void DeleteForward()
	{
		if (HasSelection)
			Replace(SelectionStart, SelectionEnd, "", false);
		else if (Caret < _text.Length)
			Replace(Caret, Characters.After(_text, Caret), "", true);
	}

	/// <summary>Deletes the word before the caret.</summary>
	public void DeleteWordBackward()
	{
		if (HasSelection)
			Replace(SelectionStart, SelectionEnd, "", false);
		else if (Caret > 0)
			Replace(WordStart(Caret), Caret, "", false);
	}

	/// <summary>Deletes the word after the caret.</summary>
	public void DeleteWordForward()
	{
		if (HasSelection)
			Replace(SelectionStart, SelectionEnd, "", false);
		else if (Caret < _text.Length)
			Replace(Caret, WordEnd(Caret), "", false);
	}

	/// <summary>Inserts a tab: spaces up to the next stop, or a tab character; with a selection of several lines every line is indented.</summary>
	public void Tab(bool backwards)
	{
		if (SingleLine)
			return;
		if (HasSelection && _text[SelectionStart..SelectionEnd].Contains('\n', StringComparison.Ordinal) || backwards)
		{
			IndentLines(backwards);
			return;
		}
		if (!SoftTab)
		{
			Insert("\t");
			return;
		}
		var line = LineOf(Caret);
		var column = Caret - LineStarts[line];
		Insert(new string(' ', TabWidth - column % TabWidth));
	}

	/// <summary>Moves the caret one character left.</summary>
	public void MoveLeft(bool extend, bool word)
	{
		if (!extend && HasSelection)
		{
			SetCaret(SelectionStart, false);
			return;
		}
		SetCaret(word ? WordStart(Caret) : Characters.Before(_text, Caret), extend);
	}

	/// <summary>Moves the caret one character right.</summary>
	public void MoveRight(bool extend, bool word)
	{
		if (!extend && HasSelection)
		{
			SetCaret(SelectionEnd, false);
			return;
		}
		SetCaret(word ? WordEnd(Caret) : Characters.After(_text, Caret), extend);
	}

	/// <summary>Moves the caret up or down by lines, keeping the column; a column of -1 uses the caret's own.</summary>
	public void MoveLines(int lines, bool extend, int column = -1)
	{
		var line = LineOf(Caret);
		if (column < 0)
			column = Caret - LineStarts[line];
		var target = line + lines;
		if (target < 0)
		{
			SetCaret(0, extend);
			return;
		}
		if (target >= LineCount)
		{
			SetCaret(_text.Length, extend);
			return;
		}
		SetCaret(IndexOf(target, column), extend);
	}

	/// <summary>Moves the caret to the start of its line; pressed twice it goes to the first non-blank character first.</summary>
	public void Home(bool extend, bool document)
	{
		if (document)
		{
			SetCaret(0, extend);
			return;
		}
		var start = LineStarts[LineOf(Caret)];
		if (!SmartHome)
		{
			SetCaret(start, extend);
			return;
		}
		var indent = start;
		while (indent < _text.Length && _text[indent] is ' ' or '\t')
			indent++;
		SetCaret(Caret == indent || Caret > indent && indent == start ? start : indent, extend);
	}

	/// <summary>Moves the caret to the end of its line.</summary>
	public void End(bool extend, bool document)
	{
		if (document)
		{
			SetCaret(_text.Length, extend);
			return;
		}
		var line = LineOf(Caret);
		SetCaret(line + 1 < LineCount ? LineStarts[line + 1] - 1 : _text.Length, extend);
	}

	/// <summary>Selects the word at a position.</summary>
	public void SelectWordAt(int index)
	{
		index = Math.Max(0, Math.Min(_text.Length, index));
		Select(WordStart(index == _text.Length || !IsWord(_text[index]) ? index : index + 1), WordEnd(index == 0 || !IsWord(_text[index - 1]) ? index : index - 1));
	}

	/// <summary>Selects the line at a position.</summary>
	public void SelectLineAt(int index)
	{
		var line = LineOf(index);
		Select(LineStarts[line], line + 1 < LineCount ? LineStarts[line + 1] - 1 : _text.Length);
	}

	/// <summary>Cuts the selection and returns its text.</summary>
	public string Cut()
	{
		var selected = SelectedText;
		if (selected != "")
			Replace(SelectionStart, SelectionEnd, "", false);
		return selected;
	}

	/// <summary>Undoes the latest change; false when there is none.</summary>
	public bool Undo()
	{
		if (_undo.Count == 0)
			return false;
		var edit = _undo[^1];
		_undo.RemoveAt(_undo.Count - 1);
		_lowest = Math.Min(_lowest, _undo.Count);
		_text = _text[..edit.Start] + edit.Removed + _text[(edit.Start + edit.Added.Length)..];
		Caret = Anchor = edit.CaretBefore;
		_redo.Add(edit);
		Changed();
		Edited?.Invoke(new TextChange(edit.Start, edit.Added.Length, edit.Removed.Length));
		return edit.Group == 0 || _undo.Count == 0 || _undo[^1].Group != edit.Group || Undo();
	}

	/// <summary>Redoes an undone change; false when there is none.</summary>
	public bool Redo()
	{
		if (_redo.Count == 0)
			return false;
		var edit = _redo[^1];
		_redo.RemoveAt(_redo.Count - 1);
		_text = _text[..edit.Start] + edit.Added + _text[(edit.Start + edit.Removed.Length)..];
		Caret = Anchor = edit.Start + edit.Added.Length;
		_undo.Add(edit);
		Changed();
		Edited?.Invoke(new TextChange(edit.Start, edit.Removed.Length, edit.Added.Length));
		return edit.Group == 0 || _redo.Count == 0 || _redo[^1].Group != edit.Group || Redo();
	}

	/// <summary>Ends the step that typing goes on with, so that what is typed next is undone on its own.</summary>
	public void EndStep()
	{
		if (_undo.Count > 0 && _undo[^1].Joinable)
			_undo[^1] = _undo[^1] with { Joinable = false };
	}

	/// <summary>Makes all that an action does one undo step, also when it undoes and redoes steps of its own; one that undoes more than that leaves the steps as they are.</summary>
	/// <param name="action">The action.</param>
	public void AsOneStep(Action action)
	{
		ArgumentNullException.ThrowIfNull(action);
		if (_whole || _group != 0)
		{
			action();
			return;
		}
		EndStep();
		var (before, caret, depth) = (_text, Caret, _undo.Count);
		(_whole, _lowest) = (true, depth);
		try
		{
			action();
		}
		finally
		{
			_whole = false;
			if (_lowest == depth && _undo.Count > depth)
			{
				_undo.RemoveRange(depth, _undo.Count - depth);
				var start = before.AsSpan().CommonPrefixLength(_text);
				var end = 0;
				while (end < Math.Min(before.Length, _text.Length) - start && before[^(end + 1)] == _text[^(end + 1)])
					end++;
				if (before != _text)
					_undo.Add(new Edit(start, before[start..^end], _text[start..^end], caret, false, 0));
			}
		}
	}

	/// <summary>Makes every change of an action one undo step.</summary>
	/// <param name="edits">What changes the text.</param>
	public void Group(Action edits)
	{
		ArgumentNullException.ThrowIfNull(edits);
		var outer = _group;
		if (outer == 0)
			_group = ++_groups;
		try
		{
			edits();
		}
		finally
		{
			_group = outer;
		}
	}

	/// <summary>Replaces a range, recording the change; consecutive single character edits join into one step.</summary>
	public void Replace(int start, int end, string text, bool joinable)
	{
		start = Math.Max(0, Math.Min(_text.Length, start));
		end = Math.Max(start, Math.Min(_text.Length, end));
		var removed = _text[start..end];
		if (removed == "" && text == "")
			return;
		var edit = new Edit(start, removed, text, Caret, joinable && _group == 0, _group);
		if (edit.Joinable && _undo.Count > 0 && _undo[^1] is { Joinable: true } last && last.Start + last.Added.Length == start && removed == "" && last.Removed == "")
			_undo[^1] = last with { Added = last.Added + text };
		else
			_undo.Add(edit);
		while (!_whole && _undo.Count > 1000 && _undo[0].Group != _undo[^1].Group)
			_undo.RemoveAt(0);
		if (!_whole && _undo.Count > 1000 && _group == 0)
			_undo.RemoveAt(0);
		_redo.Clear();
		_text = _text[..start] + text + _text[end..];
		Caret = Anchor = start + text.Length;
		Changed();
		Edited?.Invoke(new TextChange(start, removed.Length, text.Length));
	}

	private void IndentLines(bool backwards)
	{
		var first = LineOf(SelectionStart);
		var last = LineOf(HasSelection && SelectionEnd > 0 && _text[SelectionEnd - 1] == '\n' ? SelectionEnd - 1 : SelectionEnd);
		var unit = SoftTab ? new string(' ', TabWidth) : "\t";
		var builder = new StringBuilder();
		for (var line = first; line <= last; line++)
		{
			var text = Line(line);
			if (backwards)
			{
				if (text.StartsWith(unit, StringComparison.Ordinal))
					text = text[unit.Length..];
				else if (text.StartsWith('\t'))
					text = text[1..];
				else
					text = text.TrimStart(' ');
			}
			else
			{
				text = unit + text;
			}
			builder.Append(text);
			if (line < last)
				builder.Append('\n');
		}
		var start = LineStarts[first];
		var end = last + 1 < LineCount ? LineStarts[last + 1] - 1 : _text.Length;
		var anchorIsStart = Anchor <= Caret;
		Replace(start, end, builder.ToString(), false);
		Select(anchorIsStart ? start : start + builder.Length, anchorIsStart ? start + builder.Length : start);
	}

	private static bool IsWord(char c) => char.IsLetterOrDigit(c) || c == '_';

	private int WordStart(int index)
	{
		while (index > 0 && !IsWord(_text[index - 1]) && _text[index - 1] != '\n')
			index--;
		while (index > 0 && IsWord(_text[index - 1]))
			index--;
		return index;
	}

	private int WordEnd(int index)
	{
		while (index < _text.Length && !IsWord(_text[index]) && _text[index] != '\n')
			index++;
		while (index < _text.Length && IsWord(_text[index]))
			index++;
		return index;
	}

	private void Changed()
	{
		_lineStarts = null;
		Version++;
	}

	private sealed record Edit(int Start, string Removed, string Added, int CaretBefore, bool Joinable, int Group);
}
