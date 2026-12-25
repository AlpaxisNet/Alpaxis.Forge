using System;
using System.Collections.Generic;
using System.Linq;
using Alpaxis.Forge.Geometry;
using Alpaxis.Forge.Scripting;
using Alpaxis.Forge.Scripting.Intelligence;
using Alpaxis.Forge.Scripting.Semantics;
using Alpaxis.Forge.UI.Keys;
using Alpaxis.Forge.UI.Toolkit;

namespace Alpaxis.Forge.UI.App;

public sealed partial class ForgeEditor
{
	/// <summary>Runs the command that the chosen keys have for a key press.</summary>
	/// <param name="sd">The script or text.</param>
	/// <param name="key">The key press.</param>
	/// <param name="inBar">Whether it was made in the bar over the text, where only few commands work.</param>
	/// <returns>Whether the key press was used.</returns>
	private bool MappedKey(ScriptDoc sd, KeyEventData key, bool inBar)
	{
		var (assist, map, stroke) = (sd.Assist, Keymap.For(Shared), KeyStroke.From(key));
		(assist.DropsText, assist.Closing) = (false, false);
		var vim = inBar || (assist.UsesOpen && key.Name is KeyNames.UpArrow or KeyNames.DownArrow or KeyNames.Return or KeyNames.Enter or KeyNames.Escape) ? null : VimOf(sd);
		vim?.Record(key);
		if (vim is { IsPrompting: true })
			return vim.OnKey(key);
		if (!inBar && assist.Chord is { } first)
		{
			(assist.Chord, assist.DropsText) = (null, true);
			if (map.Find(first, stroke) is { } chosen)
				RunCommand(sd, chosen);
			vim?.OnCommand();
			return true;
		}
		if (!inBar && map.StartsChord(stroke))
		{
			assist.Chord = stroke;
			return true;
		}
		if (map.Find(stroke) is not { } command || (inBar && command is not (EditorCommand.Find or EditorCommand.Replace or EditorCommand.FindNext or EditorCommand.FindPrevious or EditorCommand.GoToLine or EditorCommand.Save)))
			return vim?.OnKey(key) == true;
		assist.DropsText = !inBar && stroke == new KeyStroke(KeyModifiers.Ctrl, "V");
		RunCommand(sd, command, !inBar);
		vim?.OnCommand();
		return true;
	}

	/// <summary>The modes of a script while the chosen keys have some; null with other keys.</summary>
	private VimMode? VimOf(ScriptDoc sd)
	{
		var assist = sd.Assist;
		if (Keymap.For(Shared).HasModes == assist.Vim is not null)
			return assist.Vim;
		assist.Vim?.Leave();
		return assist.Vim = assist.Vim is not null ? null : new VimMode(new VimEditor(sd.Editor)
		{
			Comment = sd.Plain ? "#" : "//",
			Run = command => RunCommand(sd, command),
			Close = save => CloseScript(sd, save),
			HidePopups = () => (assist.Found, assist.Hover, assist.Call, assist.Calling) = (null, null, null, false),
		});
	}

	/// <summary>Selects a part of a script to show it; with the Neovim keys that does not start visual mode.</summary>
	private static void ShowPart(ScriptDoc sd, int start, int end)
	{
		sd.Editor.Editor.Select(start, end);
		sd.Assist.Vim?.OnShown();
	}

	/// <summary>Closes a script, after saving it when asked to; what is not saved is asked about.</summary>
	private void CloseScript(ScriptDoc sd, bool save)
	{
		var window = NpcModal?.Script == sd;
		if (save)
			SaveScript(sd);
		else if (window)
			NpcModal = null;
		if (window)
			return;
		if (save && sd.Dirty)
			sd.Assist.Closing = true;
		else if (Docs.Find(doc => doc.Script == sd) is { } open)
			CloseDocs([open]);
	}

	/// <summary>Runs a command at the carets of a script or text.</summary>
	/// <param name="sd">The script or text.</param>
	/// <param name="command">The command.</param>
	/// <param name="take">Whether the bar takes over the selected text as what to find.</param>
	private void RunCommand(ScriptDoc sd, EditorCommand command, bool take = true)
	{
		var (assist, state, editor) = (sd.Assist, sd.Editor, sd.Editor.Editor);
		(assist.Found, assist.Hover, assist.UsesOpen) = (null, null, false);
		var (mark, step) = (sd.Plain ? "#" : "//", editor.SoftTab ? new string(' ', editor.TabWidth) : "\t");
		switch (command)
		{
			case EditorCommand.MoveLinesUp or EditorCommand.MoveLinesDown:
				EditLines(state, (text, at) => LineEditing.MoveLines(text, at, command == EditorCommand.MoveLinesUp ? -1 : 1));
				break;
			case EditorCommand.CopyLinesUp or EditorCommand.CopyLinesDown:
				EditLines(state, (text, at) => LineEditing.CopyLines(text, at, command == EditorCommand.CopyLinesUp ? -1 : 1));
				break;
			case EditorCommand.Duplicate:
				EditLines(state, LineEditing.Duplicate);
				break;
			case EditorCommand.DeleteLines:
				EditLines(state, LineEditing.DeleteLines);
				break;
			case EditorCommand.InsertLineBelow or EditorCommand.InsertLineAbove:
				EditLines(state, (text, at) => LineEditing.InsertLine(text, at, command == EditorCommand.InsertLineAbove, state.AutoIndent));
				break;
			case EditorCommand.JoinLines:
				EditLines(state, LineEditing.JoinLines);
				break;
			case EditorCommand.IndentLines:
				EditLines(state, (text, at) => LineEditing.Indent(text, at, step));
				break;
			case EditorCommand.OutdentLines:
				EditLines(state, (text, at) => LineEditing.Outdent(text, at, editor.TabWidth));
				break;
			case EditorCommand.ToggleLineComment or EditorCommand.AddLineComment or EditorCommand.RemoveLineComment:
				EditLines(state, (text, at) => LineEditing.CommentLines(text, at, mark, command switch { EditorCommand.AddLineComment => CommentChange.Add, EditorCommand.RemoveLineComment => CommentChange.Remove, _ => CommentChange.Toggle }));
				break;
			case EditorCommand.ToggleBlockComment when !sd.Plain:
				EditLines(state, LineEditing.ToggleBlockComment);
				break;
			case EditorCommand.UpperCase or EditorCommand.LowerCase or EditorCommand.ToggleCase:
				EditLines(state, (text, at) => LineEditing.ChangeCase(text, at, command switch { EditorCommand.UpperCase => CaseChange.Upper, EditorCommand.LowerCase => CaseChange.Lower, _ => CaseChange.Toggle }));
				break;
			case EditorCommand.DeleteToLineEnd or EditorCommand.DeleteToLineStart:
				EditLines(state, (text, at) => LineEditing.DeleteToLineEdge(text, at, command == EditorCommand.DeleteToLineStart));
				break;
			case EditorCommand.Undo when !state.ReadOnly:
				editor.Undo();
				break;
			case EditorCommand.Redo when !state.ReadOnly:
				editor.Redo();
				break;
			case EditorCommand.Format when !sd.Plain && !state.ReadOnly:
				FormatScript(ActiveScript(out var doc) == sd ? doc : null, sd);
				break;
			case EditorCommand.SelectLines:
				SelectAll(state, LineEditing.SelectLines(editor.Text, Selections(state)));
				break;
			case EditorCommand.SelectNextOccurrence:
				NextOccurrence(state);
				break;
			case EditorCommand.DropLastOccurrence when state.More.Count > 0:
				state.SetCarets([.. state.More]);
				break;
			case EditorCommand.SelectAllOccurrences:
				SelectAll(state, LineEditing.AllOccurrences(editor.Text, new TextSelection(editor.Anchor, editor.Caret)));
				break;
			case EditorCommand.AddCaretAbove or EditorCommand.AddCaretBelow:
				CaretBeside(state, command == EditorCommand.AddCaretAbove ? -1 : 1);
				break;
			case EditorCommand.SplitIntoLines or EditorCommand.CaretsAtLineEnds:
				SelectAll(state, LineEditing.SplitIntoLines(editor.Text, Selections(state), command == EditorCommand.SplitIntoLines));
				break;
			case EditorCommand.ExpandSelection or EditorCommand.ShrinkSelection:
				GrowSelection(sd, command == EditorCommand.ExpandSelection);
				break;
			case EditorCommand.GoToBracket when CodePairs.Partner(editor.Text, editor.Caret) is { } partner:
				editor.SetCaret(partner, false);
				break;
			case EditorCommand.PreviousFunction or EditorCommand.NextFunction when !sd.Plain:
				GoToFunction(sd, command == EditorCommand.NextFunction);
				break;
			case EditorCommand.GoToLine:
				OpenFind(sd, FindMode.Line, false);
				break;
			case EditorCommand.GoToDefinition when !sd.Plain:
				GoToDefinition(sd, editor.Caret, DateTime.UtcNow);
				break;
			case EditorCommand.ShowUsages when !sd.Plain:
				FindUses(sd);
				break;
			case EditorCommand.ShowHover when !sd.Plain:
				assist.Hover = HelpAt(sd, editor.Caret);
				(assist.Anchor, assist.Pointed) = (state.CaretRect.Min, state.Area.LastPos);
				break;
			case EditorCommand.ShowCompletion when !sd.Plain:
				Suggest(sd, CompletionTrigger.UserRequested, false);
				break;
			case EditorCommand.Find or EditorCommand.Replace:
				OpenFind(sd, command == EditorCommand.Find ? FindMode.Find : FindMode.Replace, take);
				break;
			case EditorCommand.FindNext or EditorCommand.FindPrevious:
				FindNext(sd, command == EditorCommand.FindPrevious);
				break;
			case EditorCommand.Fold or EditorCommand.Unfold:
				state.FoldAtCaret(command == EditorCommand.Fold);
				break;
			case EditorCommand.FoldAll or EditorCommand.UnfoldAll:
				state.FoldAll(command == EditorCommand.FoldAll);
				break;
			case EditorCommand.Save:
				SaveScript(sd);
				break;
			case EditorCommand.Close when ActiveScript(out var open) == sd && open is not null:
				CloseDocs([open]);
				break;
		}
	}

	private void SaveScript(ScriptDoc sd)
	{
		if (NpcModal is { } window && window.Script == sd)
			SaveNpcEditor(window);
		else
			SaveActive();
	}

	private static List<TextSelection> Selections(CodeEditorState state) => [.. state.Carets.Select(caret => new TextSelection(caret.Anchor, caret.Caret))];

	private static void SelectAll(CodeEditorState state, IReadOnlyList<TextSelection> selections)
	{
		if (selections.Count > 0)
			state.SetCarets([.. selections.Select(selection => (selection.Anchor, selection.Caret))]);
	}

	/// <summary>Changes the text at every caret as one step to undo.</summary>
	private static void EditLines(CodeEditorState state, Func<string, IReadOnlyList<TextSelection>, LineEditResult> edit)
	{
		if (state.ReadOnly)
			return;
		var before = state.Editor.Text;
		var result = edit(before, Selections(state));
		if (result.Edits.Count > 0)
		{
			var (from, to) = (result.Edits.Min(change => change.Offset), result.Edits.Max(change => change.Offset + change.Length));
			var after = LineEditing.Apply(before, result.Edits);
			state.Editor.Replace(from, to, after[from..(after.Length - before.Length + to)], false);
		}
		SelectAll(state, result.Selections);
	}

	/// <summary>Grows the selection by one step, or takes back the last step.</summary>
	private static void GrowSelection(ScriptDoc sd, bool larger)
	{
		var (editor, grown) = (sd.Editor.Editor, sd.Assist.Grown);
		TextSelection now = new(editor.Anchor, editor.Caret);
		if (grown.Count > 0 && grown[^1].To != now)
			grown.Clear();
		var next = larger ? LineEditing.Expand(editor.Text, now) : grown.Count > 0 ? grown[^1].From : now;
		if (next == now)
			return;
		if (larger)
			grown.Add((now, next));
		else
			grown.RemoveAt(grown.Count - 1);
		editor.Select(next.Anchor, next.Caret);
	}

	private static void GoToFunction(ScriptDoc sd, bool forwards)
	{
		var editor = sd.Editor.Editor;
		if (EditorLimits.IsLargeContent(editor.Text))
			return;
		var names = ScriptModel.Build(editor.Text).Functions.Select(function => function.NameStart).Order().ToList();
		var target = forwards ? names.Find(name => name > editor.Caret) : names.FindLast(name => name < editor.Caret);
		if (names.Contains(target) && target != editor.Caret)
			editor.SetCaret(target, false);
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
}
