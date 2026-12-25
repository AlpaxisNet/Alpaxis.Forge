using System;
using System.Collections.Generic;
using System.Diagnostics;
using Alpaxis.Forge.UI.Toolkit;

namespace Alpaxis.Forge.UI.Keys;

// Macros (q and @) and marks (m, ' and `). A macro is the keys and the text as they came from the keyboard, given to the editor again.
internal sealed partial class VimMode
{
	// A macro may go on for long, but not so long that the program seems to hang.
	private static readonly TimeSpan LongestMacro = TimeSpan.FromSeconds(5);

	// As the registers: a macro of one script window works in the next.
	private static readonly Dictionary<char, IReadOnlyList<Input>> Macros = [];
	private static char lastMacro;

	private readonly Stack<Frame> _frames = [];
	private readonly Dictionary<char, VimMark> _marks = [];
	private List<Input>? _recording;
	private char _recordingTo;
	private bool _playing;
	private bool _failed;
	private int _insertRecorded;
	private bool _insertCompleted;
	private (VimMark Anchor, VimMark Cursor, Mode Mode, bool ToLineEnds)? _visual;
	private VimMark? _jump;
	private VimMark? _edited;

	/// <summary>A key was pressed in the text; a macro being recorded gets it.</summary>
	/// <param name="key">The key.</param>
	public void Record(KeyEventData key)
	{
		if (_recording is null || _playing) return;
		_recording.Add(new Input(null, key));
		// What is pasted is kept, not the key: the clipboard is another one when the macro runs.
		if (_mode == Mode.Insert && key.Name == "V" && (key.Modifiers & KeyModifiers.Ctrl) != 0) _insertCompleted = true;
	}

	/// <summary>A suggestion was accepted: a macro keeps the text it wrote, because the list may show something else when it runs.</summary>
	public void OnCompleted() => _insertCompleted = true;

	private void Record(string text)
	{
		if (_recording is not null && !_playing) _recording.Add(new Input(text));
	}

	// The keys of an insertion become its text when the keys alone would not write it again.
	private void RecordInserted(string inserted)
	{
		if (_recording is null || _playing || !_insertCompleted || inserted.Length == 0 || _insertRecorded >= _recording.Count) return;
		var leave = _recording[^1];
		_recording.RemoveRange(_insertRecorded, _recording.Count - _insertRecorded);
		_recording.Add(new Input(inserted, Written: true));
		_recording.Add(leave);
	}

	private Verdict Macro(string keys, int at, int count)
	{
		if (keys[at] == 'q' && _recording is { } recorded)
		{
			// Without the q that ends it.
			if (recorded.Count > 0 && recorded[^1].Text is not null) recorded.RemoveAt(recorded.Count - 1);
			if (recorded.Count > 0 && recorded[^1] is { Text: null, Key.Name: "Q" }) recorded.RemoveAt(recorded.Count - 1);
			var name = char.ToLowerInvariant(_recordingTo);
			// A capital letter adds to the macro there is.
			Macros[name] = name != _recordingTo && Macros.TryGetValue(name, out IReadOnlyList<Input>? before) ? [.. before, .. recorded] : recorded;
			_recording = null;
			return Verdict.Done;
		}
		if (at + 1 >= keys.Length) return Verdict.Incomplete;
		var register = keys[at + 1];
		if (keys[at] == 'q')
		{
			// One that runs records nothing: it would write down what is not typed.
			if (!char.IsAsciiLetterOrDigit(register) || _playing) return Verdict.Invalid;
			_recording = [];
			_recordingTo = register;
			return Verdict.Done;
		}
		if (register == ':') return CommandAgain(Math.Max(1, count));
		register = register == '@' ? lastMacro : char.ToLowerInvariant(register);
		if (!Macros.TryGetValue(register, out IReadOnlyList<Input>? macro))
		{
			Say(register == '\0' ? "No macro was used yet." : "There is no macro " + register + ".");
			return Verdict.Invalid;
		}
		lastMacro = register;
		if (macro.Count > 0) _frames.Push(new Frame(macro, Math.Max(1, count)));
		return Verdict.Done;
	}

	// Gives the keys of the macros to the editor, until they end or a command fails. A macro in a macro goes before the rest of it, so one
	// that ends by calling itself needs no more room the longer it runs.
	private void Play()
	{
		if (_playing) return;
		_playing = true;
		_failed = false;
		var stopped = false;
		var before = Print.Of(Text);
		var watch = Stopwatch.StartNew();
		try
		{
			_editor.AsOneStep(() =>
			{
				while (_frames.Count > 0 && !_failed)
				{
					if (watch.Elapsed > LongestMacro)
					{
						stopped = true;
						break;
					}
					var frame = _frames.Peek();
					var input = frame.Inputs[frame.At++];
					if (frame.At == frame.Inputs.Count)
					{
						frame.At = 0;
						if (--frame.Times == 0) _frames.Pop();
					}
					_editor.HidePopups();
					Give(input);
				}
			});
		}
		finally
		{
			_frames.Clear();
			_playing = false;
		}
		_editor.HidePopups();
		if (stopped)
		{
			// It was in the middle of something, which is not where the user is.
			_pending = "";
			if (_mode != Mode.Normal) Escape();
			Say("The macro was stopped after " + (int)LongestMacro.TotalSeconds + " seconds.");
		}
		// One u takes back all of it.
		RememberSession(before);
		_editor.Follow();
		ShowStatus();
	}

	private void Give(Input input)
	{
		if (input.Written)
		{
			if (CanEdit()) Write(input.Text!);
		}
		else if (input.Text is { } text) _editor.State.Type?.Invoke(text);
		else _editor.State.Press?.Invoke(input.Key);
	}

	private void RememberSession(Print before)
	{
		var after = Print.Of(Text);
		if (after == before) return;
		_sessions.Add((before, after));
		if (_sessions.Count > MaximumSessions) _sessions.RemoveAt(0);
	}

	private VimMark MarkAt(int offset) => new(Math.Clamp(offset, 0, _editor.Text.Length));

	private Verdict SetMark(char name, int offset)
	{
		if (name is '\'' or '`') _jump = MarkAt(offset);
		else if (char.IsAsciiLetter(name)) _marks[name] = MarkAt(offset);
		else return Verdict.Invalid;
		return Verdict.Done;
	}

	private int? MarkOffset(char name) => name switch
	{
		'\'' or '`' => _jump?.Offset ?? 0,
		'.' => _edited?.Offset,
		'<' => _visual is { } visual ? Math.Min(visual.Anchor.Offset, visual.Cursor.Offset) : null,
		'>' => _visual is { } visual ? Math.Max(visual.Anchor.Offset, visual.Cursor.Offset) : null,
		_ => _marks.TryGetValue(name, out VimMark? mark) ? mark.Offset : null,
	};

	// The movements that '' comes back from.
	private static bool IsJump(string keys, int at) => keys[at] switch
	{
		'G' or 'n' or 'N' or '*' or '#' or '%' or '{' or '}' or 'H' or 'M' or 'L' or '\'' or '`' => true,
		'g' => keys[at + 1] == 'g',
		_ => false,
	};

	private void RememberVisual() => _visual = (MarkAt(_anchor), MarkAt(_cursor), _mode, _toLineEnds);

	// gv: what was selected last.
	private Verdict VisualAgain()
	{
		if (_visual is not { } visual) return Verdict.Invalid;
		_anchor = visual.Anchor.Offset;
		_cursor = visual.Cursor.Offset;
		_rectangle = null;
		_toLineEnds = visual.ToLineEnds;
		SetMode(visual.Mode);
		ShowVisual();
		return Verdict.Done;
	}

	// Text, or a key; Written is text that goes into the script as it is.
	private sealed record Input(string? Text, KeyEventData Key = default, bool Written = false);

	private sealed class Frame(IReadOnlyList<Input> inputs, int times)
	{
		public IReadOnlyList<Input> Inputs { get; } = inputs;

		public int Times { get; set; } = times;

		public int At { get; set; }
	}
}
