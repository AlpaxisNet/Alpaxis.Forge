using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using Alpaxis.Forge.Scripting;

namespace Alpaxis.Forge.UI.Keys;

// The line that : / and ? open, the range before a command (:%s, :1,5s, :'<,'>s), and :s with its question for every match (flag c).
internal sealed partial class VimMode
{
	private static string? lastCommand;
	private static string? lastSubstitution;
	private static string? lastPattern;

	private Confirmation? _confirm;

	private void RunPrompt()
	{
		var kind = _prompt[0];
		var command = _prompt[1..];
		SetMode(_promptFrom);
		if (kind != ':')
		{
			if (command.Length > 0) SearchFor(new Search(command, false, kind == '?'));
			else if (lastSearch is not null) lastSearch = lastSearch with { Backwards = kind == '?' };
			if (lastSearch is not null) Feed('n');
			return;
		}
		// The commands are about lines: a selection ends.
		if (IsVisual) Escape();
		command = command.Trim();
		if (command.Length > 0) lastCommand = command;
		RunCommandLine(command);
		if (_mode == Mode.Normal) Clamp();
	}

	// The last search is also the pattern of :s//new/: the same plain text, with capitals that count only when it has one.
	private static void SearchFor(Search search)
	{
		lastSearch = search;
		var plain = search.Query.Replace("\\", "\\\\", StringComparison.Ordinal).Replace("^", "\\^", StringComparison.Ordinal).Replace("$", "\\$", StringComparison.Ordinal);
		lastPattern = "\\V" + (search.Whole ? "\\<" + plain + "\\>" : search.Query.Any(char.IsUpper) ? plain : "\\c" + plain);
	}

	private Verdict CommandAgain(int times)
	{
		if (lastCommand is not { } command) return Verdict.Invalid;
		if (IsVisual) Escape();
		for (var time = 0; time < times && !_failed && _mode == Mode.Normal; time++) RunCommandLine(command);
		return Verdict.Done;
	}

	private void RunCommandLine(string command)
	{
		var at = 0;
		if (!ReadRange(command, ref at, out (int First, int Last)? range)) return;
		var name = command[at..].TrimStart();
		switch (name)
		{
			case "":
				if (range is { } lines)
				{
					_jump = MarkAt(_editor.Caret);
					_editor.SetCaret(FirstOfLine(Text, lines.Last));
					_editor.Follow();
				}
				return;
			case "w" or "write" or "w!": _editor.Run(EditorCommand.Save); return;
			case "q" or "quit" or "q!": _editor.Close(false); return;
			case "wq" or "x" or "wq!" or "x!": _editor.Close(true); return;
			case "noh" or "nohlsearch": Say(""); return;
		}
		if (name.StartsWith("substitute", StringComparison.Ordinal)) name = "s" + name["substitute".Length..];
		if (name[0] == 's' && (name.Length == 1 || !char.IsLetterOrDigit(name[1])))
		{
			var current = _editor.LineAt(_editor.Caret).LineNumber;
			Substitute(name[1..], range ?? (current, current));
			return;
		}
		Fail("Not an editor command: " + command);
	}

	private void Fail(string message)
	{
		_failed = true;
		Say(message);
	}

	// The lines before a command, null when it has none; false (and a message) when they cannot be read.
	private bool ReadRange(string command, ref int at, out (int First, int Last)? range)
	{
		range = null;
		if (command.StartsWith('%'))
		{
			at = 1;
			range = (1, _editor.LineCount);
			return true;
		}
		var start = at;
		if (!ReadLine(command, ref at, out int? first)) return false;
		if (at >= command.Length || command[at] is not (',' or ';'))
		{
			if (at > start) range = (first!.Value, first.Value);
			return true;
		}
		at++;
		if (!ReadLine(command, ref at, out int? last)) return false;
		var current = _editor.LineAt(_editor.Caret).LineNumber;
		var (one, other) = (first ?? current, last ?? current);
		range = (Math.Min(one, other), Math.Max(one, other));
		return true;
	}

	// A line: a number, . $ or a mark, with +n and -n after it.
	private bool ReadLine(string command, ref int at, out int? line)
	{
		line = null;
		while (at < command.Length && command[at] == ' ') at++;
		if (at >= command.Length) return true;
		if (char.IsAsciiDigit(command[at])) line = Digits(command, ref at);
		else if (command[at] is '.' or '$') line = command[at++] == '$' ? _editor.LineCount : _editor.LineAt(_editor.Caret).LineNumber;
		else if (command[at] == '\'')
		{
			var name = at + 1 < command.Length ? command[at + 1] : ' ';
			if (MarkOffset(name) is not { } mark)
			{
				Fail("There is no mark " + name + ".");
				return false;
			}
			at += 2;
			line = _editor.LineAt(mark).LineNumber;
		}
		while (at < command.Length && command[at] is '+' or '-')
		{
			var sign = command[at++] == '+' ? 1 : -1;
			var by = at < command.Length && char.IsAsciiDigit(command[at]) ? Digits(command, ref at) : 1;
			line = (line ?? _editor.LineAt(_editor.Caret).LineNumber) + sign * by;
		}
		if (line is { } number) line = Math.Clamp(number, 1, _editor.LineCount);
		return true;
	}

	private static int Digits(string command, ref int at)
	{
		var start = at;
		while (at < command.Length && char.IsAsciiDigit(command[at])) at++;
		return int.TryParse(command.AsSpan(start, at - start), NumberStyles.None, CultureInfo.InvariantCulture, out int number) ? Math.Min(number, 100_000_000) : 100_000_000;
	}

	private void Substitute(string arguments, (int First, int Last) lines)
	{
		// :s alone is the last one again, on this line.
		if (arguments.Length == 0)
		{
			if (lastSubstitution is null)
			{
				Fail("There is no substitution yet.");
				return;
			}
			arguments = lastSubstitution;
		}
		if (VimSubstitution.Parse(arguments, lastPattern, out string problem) is not { } substitution)
		{
			Fail(problem);
			return;
		}
		lastSubstitution = arguments;
		lastPattern = substitution.Pattern;
		VimSubstitutionResult found;
		try
		{
			found = substitution.Find(Text, _editor.Line(lines.First).Offset, _editor.Line(lines.Last).Offset);
		}
		catch (RegexMatchTimeoutException)
		{
			Fail("The pattern takes too long on this text: " + substitution.Pattern);
			return;
		}
		if (found.Edits.Count == 0)
		{
			if (!substitution.Quiet) Fail("Pattern not found: " + substitution.Pattern);
			return;
		}
		if (substitution.CountOnly)
		{
			Say(Counted(found.Edits.Count, "match", "matches", found.Lines));
			return;
		}
		if (!CanEdit()) return;
		if (substitution.Confirm)
		{
			_confirm = new Confirmation(found.Edits, _editor.Version, Print.Of(Text));
			Ask();
			return;
		}
		_editor.Apply(found.Edits);
		var last = found.Edits[^1];
		var moved = 0;
		for (var index = 0; index < found.Edits.Count - 1; index++) moved += found.Edits[index].Text.Length - found.Edits[index].Length;
		_editor.SetCaret(VimText.FirstNonBlank(Text, last.Offset + moved + last.Text.Length));
		_edited = MarkAt(_editor.Caret);
		_editor.Follow();
		Say(Counted(found.Edits.Count, "substitution", "substitutions", found.Lines));
	}

	private static string Counted(int count, string one, string many, int lines) => count + " " + (count == 1 ? one : many) + " on " + lines + (lines == 1 ? " line" : " lines");

	// Shows the next match and asks for it.
	private void Ask()
	{
		var confirm = _confirm!;
		var edit = confirm.Edits[confirm.At];
		var start = edit.Offset + confirm.Moved;
		if (edit.Length > 0) _editor.Select(start, start + edit.Length, start);
		else _editor.SetCaret(start);
		_editor.Follow();
		var with = edit.Text.ReplaceLineEndings(" ");
		confirm.Question = "Replace with \"" + (with.Length > 30 ? with[..30] + "..." : with) + "\"? y n a q l";
		SetMode(Mode.Confirm);
	}

	// y this one, n not this one, a all that are left, q no more, l this one and no more.
	private void Answer(char key)
	{
		if (_confirm is not { } confirm || !(confirm.Version == _editor.Version))
		{
			// The text is another one than what was asked about.
			EndConfirm();
			return;
		}
		if (key is not ('y' or 'n' or 'a' or 'q' or 'l')) return;
		if (key is 'y' or 'a' or 'l')
		{
			var until = key == 'a' ? confirm.Edits.Count : confirm.At + 1;
			TextEdit[] edits = confirm.Edits.Skip(confirm.At).Take(until - confirm.At).Select(edit => edit with { Offset = edit.Offset + confirm.Moved }).ToArray();
			_editor.Apply(edits);
			confirm.Moved += edits.Sum(edit => edit.Text.Length - edit.Length);
			confirm.Made += edits.Length;
			confirm.Version = _editor.Version;
			confirm.At = until;
		}
		else confirm.At++;
		if (key is 'y' or 'n' && confirm.At < confirm.Edits.Count) Ask();
		else EndConfirm();
	}

	private void EndConfirm()
	{
		Confirmation? confirm = _confirm;
		_confirm = null;
		var caret = _editor.State.CaretShown;
		SetMode(Mode.Normal);
		_editor.SetCaret(caret);
		Clamp();
		if (confirm is null) return;
		// One u takes back all that was said yes to.
		RememberSession(confirm.Before);
		if (confirm.Made > 0) _edited = MarkAt(_editor.Caret);
		Say(confirm.Made + (confirm.Made == 1 ? " substitution" : " substitutions"));
	}

	private sealed class Confirmation(IReadOnlyList<TextEdit> edits, int version, Print before)
	{
		public IReadOnlyList<TextEdit> Edits { get; } = edits;

		public int Version { get; set; } = version;

		public Print Before { get; } = before;

		public string Question { get; set; } = "";

		public int At { get; set; }

		public int Moved { get; set; }

		public int Made { get; set; }
	}
}
