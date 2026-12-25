using System;
using System.Collections.Generic;
using System.Linq;
using Alpaxis.Forge.Scripting;
using Alpaxis.Forge.TextEditing;
using Alpaxis.Forge.UI.Toolkit;

namespace Alpaxis.Forge.UI.Keys;

/// <summary>A line of the text.</summary>
/// <param name="LineNumber">Its number, from 1.</param>
/// <param name="Offset">Where it starts.</param>
/// <param name="EndOffset">Where it ends, before its line end.</param>
internal readonly record struct VimLine(int LineNumber, int Offset, int EndOffset)
{
	/// <summary>How many characters it has.</summary>
	public int Length => EndOffset - Offset;
}

/// <summary>A place in the text that moves with it.</summary>
/// <param name="offset">Where it is.</param>
/// <param name="stays">Whether it stays before text that is written at it.</param>
internal sealed class VimMark(int offset, bool stays = false)
{
	/// <summary>Where it is now.</summary>
	public int Offset { get; private set; } = offset;

	/// <summary>Moves it with a change of the text.</summary>
	/// <param name="change">The change.</param>
	public void Follow(TextChange change)
	{
		if (Offset >= change.Start + change.Removed && (Offset > change.Start || !stays)) Offset += change.Added - change.Removed;
		else if (Offset > change.Start) Offset = change.Start;
	}
}

/// <summary>A script editor as <see cref="VimMode"/> works on it: the text by offsets and lines from 1, the carets, the view, and what the program does for it.</summary>
/// <param name="state">The editor.</param>
internal sealed class VimEditor(CodeEditorState state)
{
	private const int ManyEdits = 500;

	/// <summary>The editor.</summary>
	public CodeEditorState State { get; } = state;

	/// <summary>What starts a comment.</summary>
	public string Comment { get; init; } = "//";

	/// <summary>Runs a command of the editor.</summary>
	public required Action<EditorCommand> Run { get; init; }

	/// <summary>Closes the script, after saving it when asked to.</summary>
	public required Action<bool> Close { get; init; }

	/// <summary>Closes the lists and help over the text.</summary>
	public required Action HidePopups { get; init; }

	/// <summary>The keyboard, for the clipboard.</summary>
	public KeyInput? Keys { get; set; }

	/// <summary>The text.</summary>
	public string Text => Model.Text;

	/// <summary>A number that changes with the text.</summary>
	public int Version => Model.Version;

	/// <summary>How many lines there are.</summary>
	public int LineCount => Model.LineCount;

	/// <summary>Whether the text cannot be changed.</summary>
	public bool ReadOnly => State.ReadOnly;

	/// <summary>Whether a new line is indented as the one before.</summary>
	public bool AutoIndent => State.AutoIndent;

	/// <summary>How wide a tab is.</summary>
	public int TabWidth => Model.TabWidth;

	/// <summary>What one step of indentation is.</summary>
	public string IndentUnit => Model.SoftTab ? new string(' ', TabWidth) : "\t";

	/// <summary>The character the caret is shown on; setting it ends the selection.</summary>
	public int Caret
	{
		get => State.CaretShown;
		set => SetCaret(value);
	}

	/// <summary>The selection of the first caret.</summary>
	public TextSelection Selection => new(Model.Anchor, Model.Caret);

	/// <summary>How many carets there are besides the first.</summary>
	public int More => State.More.Count;

	/// <summary>Whether the caret is a block over a character.</summary>
	public bool Block
	{
		get => State.BlockCaret;
		set => State.BlockCaret = value;
	}

	/// <summary>Whether typed text goes over the text that is there.</summary>
	public bool Overwrite
	{
		get => State.Overwrite;
		set => State.Overwrite = value;
	}

	/// <summary>How many lines fit in the view.</summary>
	public int PageLines => Math.Max(1, State.ViewHeight / Math.Max(1, State.RowHeight));

	private TextEditorModel Model => State.Editor;

	/// <summary>The line an offset is in.</summary>
	/// <param name="offset">The offset.</param>
	/// <returns>The line.</returns>
	public VimLine LineAt(int offset) => Line(Model.LineOf(Math.Clamp(offset, 0, Text.Length)) + 1);

	/// <summary>A line.</summary>
	/// <param name="number">Its number, from 1.</param>
	/// <returns>The line.</returns>
	public VimLine Line(int number) => new(number, Model.LineStarts[number - 1], number < LineCount ? Model.LineStarts[number] - 1 : Text.Length);

	/// <summary>Leaves one caret without a selection, at an offset.</summary>
	/// <param name="offset">The offset.</param>
	public void SetCaret(int offset)
	{
		offset = offset > Caret ? Characters.EndOf(Model.Text, offset) : Characters.StartOf(Model.Text, offset);
		State.SetCarets([(offset, offset)]);
	}

	/// <summary>Leaves only the first caret, with its selection.</summary>
	public void OneCaret()
	{
		if (More > 0) State.SetCarets([(Model.Anchor, Model.Caret)]);
	}

	/// <summary>Ends the selection where the caret is.</summary>
	public void ClearSelection()
	{
		if (Model.HasSelection) SetCaret(Caret);
	}

	/// <summary>Sets several carets.</summary>
	/// <param name="carets">The carets; the view follows the first.</param>
	public void SetCarets(IReadOnlyList<TextSelection> carets) => State.SetCarets([.. carets.Select(caret => (caret.Anchor, caret.Caret))]);

	/// <summary>Selects a part of the text and shows the caret on a character of it.</summary>
	/// <param name="start">The first offset.</param>
	/// <param name="end">The offset after the last one.</param>
	/// <param name="cursor">The character the caret is shown on.</param>
	public void Select(int start, int end, int cursor)
	{
		var backwards = State.Hidden.Contains(Model.LineOf(end)) || cursor - start < end - 1 - cursor;
		State.SetCarets([backwards ? (end, start) : (start, end)]);
		State.ShowCaretAt(cursor);
	}

	/// <summary>Puts text in place of a part; the caret stays where it is in the text.</summary>
	/// <param name="start">Where the part starts.</param>
	/// <param name="length">How long it is.</param>
	/// <param name="text">The text.</param>
	public void Replace(int start, int length, string text)
	{
		var (anchor, caret, shown) = (new VimMark(Model.Anchor), new VimMark(Model.Caret), Caret == Model.Caret ? null : new VimMark(Caret));
		var end = Characters.EndOf(Model.Text, start + length);
		start = Characters.StartOf(Model.Text, start);
		length = end - start;
		var change = new TextChange(start, length, text.Length);
		Model.Replace(start, start + length, text, false);
		anchor.Follow(change);
		caret.Follow(change);
		Model.Select(anchor.Offset, caret.Offset);
		if (shown is null) return;
		shown.Follow(change);
		State.ShowCaretAt(shown.Offset);
	}

	/// <summary>Puts text at an offset.</summary>
	/// <param name="offset">The offset.</param>
	/// <param name="text">The text.</param>
	public void Insert(int offset, string text) => Replace(offset, 0, text);

	/// <summary>Takes a part of the text away.</summary>
	/// <param name="start">Where it starts.</param>
	/// <param name="length">How long it is.</param>
	public void Remove(int start, int length) => Replace(start, length, "");

	/// <summary>Writes at every caret.</summary>
	/// <param name="text">The text.</param>
	public void Write(string text) => State.AtCarets(_ => Model.Insert(text));

	/// <summary>Deletes from every caret back to an offset that is found for it.</summary>
	/// <param name="start">Finds the offset for a caret.</param>
	public void DeleteBack(Func<string, int, int> start) => State.AtCarets(_ => Model.Replace(start(Text, Model.Caret), Model.Caret, "", false));

	/// <summary>Makes edits as one step to undo.</summary>
	/// <param name="edits">The edits, in ascending order.</param>
	public void Apply(IReadOnlyList<TextEdit> edits)
	{
		if (edits.Count == 0) return;
		if (edits.Count > ManyEdits)
		{
			var (start, end) = (edits[0].Offset, edits[^1].Offset + edits[^1].Length);
			Replace(start, end - start, LineEditing.Apply(Text[start..end], [.. edits.Select(edit => edit with { Offset = edit.Offset - start })]));
			return;
		}
		Group(() =>
		{
			for (var index = edits.Count - 1; index >= 0; index--) Replace(edits[index].Offset, edits[index].Length, edits[index].Text);
		});
	}

	/// <summary>Changes lines and puts the carets where the change has them.</summary>
	/// <param name="edit">The change.</param>
	/// <returns>Whether anything changed.</returns>
	public bool Edit(Func<string, LineEditResult> edit)
	{
		var result = edit(Text);
		Apply(result.Edits);
		if (result.Selections.Count > 0) SetCarets(result.Selections);
		return result.Edits.Count > 0;
	}

	/// <summary>Makes every change of an action one step to undo.</summary>
	/// <param name="change">The action.</param>
	public void Group(Action change) => Model.Group(change);

	/// <summary>Makes all that an action does, with the steps it undoes and redoes, one step to undo.</summary>
	/// <param name="action">The action.</param>
	public void AsOneStep(Action action) => Model.AsOneStep(action);

	/// <summary>Makes what is typed next a step of its own.</summary>
	public void EndStep() => Model.EndStep();

	/// <summary>Whether a step can be undone or redone.</summary>
	/// <param name="forward">Whether it is about redoing.</param>
	/// <returns>Whether there is one.</returns>
	public bool CanTravel(bool forward) => forward ? Model.CanRedo : Model.CanUndo;

	/// <summary>Undoes or redoes a step.</summary>
	/// <param name="forward">Whether to redo.</param>
	/// <returns>Whether there was one.</returns>
	public bool Travel(bool forward) => forward ? Model.Redo() : Model.Undo();

	/// <summary>Moves the view.</summary>
	/// <param name="lines">By how many lines.</param>
	public void Scroll(int lines) => State.ScrollY = Math.Clamp(State.ScrollY + lines * State.RowHeight, 0, State.ScrollRoom);

	/// <summary>Moves the view so that the caret is at a place of it.</summary>
	/// <param name="where">0 for the top, 0.5 for the middle, 1 for the bottom.</param>
	public void ScrollCaretTo(double where) => State.ScrollY = Math.Clamp((int)(State.RowOf(State.CaretShown) * State.RowHeight - where * (State.ViewHeight - State.RowHeight)), 0, State.ScrollRoom);

	/// <summary>Moves the view to the caret when it is out of it.</summary>
	public void Follow() => State.FollowCaret();

	/// <summary>The first and the last line that is in the view as a whole.</summary>
	/// <returns>Their numbers, from 1.</returns>
	public (int First, int Last) Shown()
	{
		var (rows, height) = (State.Rows, Math.Max(1, State.RowHeight));
		if (rows.Count == 0) return (1, LineCount);
		var first = Math.Clamp((State.ScrollY + height - 1) / height, 0, rows.Count - 1);
		var last = Math.Clamp((State.ScrollY + State.ViewHeight) / height - 1, first, rows.Count - 1);
		return (Math.Min(LineCount, rows[first].Line + 1), Math.Min(LineCount, rows[last].Line + 1));
	}

	/// <summary>The next line that is not folded away.</summary>
	/// <param name="number">The first line that is looked at.</param>
	/// <param name="direction">1 for down, -1 for up.</param>
	/// <returns>Its number; outside the text when there is none.</returns>
	public int ShownLine(int number, int direction)
	{
		while (number >= 1 && number <= LineCount && State.Hidden.Contains(number - 1)) number += direction;
		return number;
	}

	/// <summary>Unfolds the block that is folded at the caret, or folds the one around it.</summary>
	public void SwitchFold() => Run(State.Heads.TryGetValue(Model.LineOf(Caret), out var folded) && folded ? EditorCommand.Unfold : EditorCommand.Fold);

	/// <summary>Puts text on the clipboard.</summary>
	/// <param name="text">The text.</param>
	public void Copy(string text)
	{
		if (Keys is { } keys) keys.ClipboardOut = text;
	}

	/// <summary>Asks for the text of the clipboard; it comes as pasted text.</summary>
	public void AskForPaste()
	{
		if (Keys is { } keys) keys.PasteWanted = true;
	}
}
