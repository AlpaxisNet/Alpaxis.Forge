using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Alpaxis.Forge.Geometry;
using Alpaxis.Forge.Remote;
using Alpaxis.Forge.Scripting;
using Alpaxis.Forge.Scripts;
using Alpaxis.Forge.UI.Toolkit;

namespace Alpaxis.Forge.UI.App;

public sealed partial class ForgeEditor
{
	private const double PointsToText = 1.2;
	private static readonly TimeSpan AlertPause = TimeSpan.FromSeconds(1);
	private static readonly TimeSpan ComparePause = TimeSpan.FromMilliseconds(250);
	private static readonly byte[] AlertSound = MakeAlertSound();
	private readonly Dictionary<string, string> _ownOptions = [];
	private SavedLogins? _logins;
	private SharedOptions? _shared;
	private SharedOptions? _sharedDraft;
	private DateTime _lastInput = DateTime.UtcNow;
	private DateTime _lastAlert;
	private bool _showSettings;
	private (bool Grid, bool Snap, bool Fade) _canvasBefore;

	/// <summary>The saved accounts and list servers; null where none can be kept.</summary>
	public SavedLogins? Logins
	{
		get => _logins;
		set => (_logins, _shared) = (value, null);
	}

	/// <summary>Whether the settings dialog is open.</summary>
	public bool ShowSettings
	{
		get => _showSettings;
		set
		{
			if (value && !_showSettings)
				BeginSettings();
			_showSettings = value;
		}
	}

	/// <summary>The options that Remote Control uses too.</summary>
	private SharedOptions Shared => _shared ??= ReadShared();

	private SharedOptions ReadShared()
	{
		if (Logins is not { } logins)
			return SharedOptions.Read(_ownOptions.GetValueOrDefault);
		logins.LoadOptions();
		return SharedOptions.Read(logins.FindOption);
	}

	private void BeginSettings()
	{
		_shared = null;
		_sharedDraft = Shared.Copy();
		_canvasBefore = (ShowGrid, SnapGrid, FadeLayers);
		ForgetFields("settings.option:");
		OpenMcpPage();
	}

	/// <summary>Makes text fields show their value again instead of what was typed.</summary>
	private void ForgetFields(string prefix)
	{
		foreach (var id in _inputs.Keys.Where(id => id.StartsWith(prefix, StringComparison.Ordinal)).ToList())
			_inputs.Remove(id);
	}

	/// <summary>Stores the options that were changed in the settings and uses them.</summary>
	private void KeepShared()
	{
		if (_sharedDraft is not { } draft)
			return;
		_sharedDraft = null;
		var changed = draft.Differences(Shared);
		try
		{
			foreach (var name in changed)
			{
				if (Logins is { } logins)
					logins.SetOption(name, draft[name]);
				else
					_ownOptions[name] = draft[name];
			}
		}
		catch (IOException failure)
		{
			_status = failure.Message;
		}
		if (changed.Contains("autocompletesource"))
			(_ref.Api, _ref.Failed) = (null, false);
		UseShared();
		if (changed.Contains("syncenabled"))
			UseSyncOption(Shared.On("syncenabled"));
		UseExtensions();
		if (changed.Contains("globalhotkey"))
			UseHotkey();
		if (!Shared.On("attachaway"))
			foreach (var tab in _servers)
				ComeBack(tab.Connection);
	}

	/// <summary>Stores one option outside the settings dialog and uses it.</summary>
	private void KeepOption(string name, string value)
	{
		try
		{
			if (Logins is { } logins)
				logins.SetOption(name, value);
			else
				_ownOptions[name] = value;
		}
		catch (IOException failure)
		{
			_status = failure.Message;
		}
		if (_sharedDraft is { } draft)
			draft[name] = value;
		UseShared();
	}

	private void UseShared()
	{
		_shared = null;
		foreach (var tab in _servers)
			tab.Connection.Use(Shared, OptionFolder);
		_helpVersion++;
		Host.RequestFrame();
	}

	/// <summary>The folder a relative path in the options starts in.</summary>
	private string OptionFolder => Logins?.Folder ?? "";

	/// <summary>Gives a script editor the options of the user.</summary>
	private void FitScriptEditor(CodeEditorState state)
	{
		var options = Shared;
		state.Editor.TabWidth = options.Number("scripttabwidth", 1, 16);
		state.Editor.SoftTab = !options.On("scriptusetabs");
		state.Editor.SmartHome = options.On("smarthomeend");
		state.AutoIndent = options.On("autoindenting");
		state.Highlight = options.On("syntaxhighlighting");
		state.LineNumbers = options.On("showlinenumbers");
		state.Font = options["scriptfontfamily"].Trim() is { Length: > 0 } font && !font.Equals("monospace", StringComparison.OrdinalIgnoreCase) ? font : "monospace";
		state.Size = options.Number("scriptfontsize", 6, 48) * PointsToText;
	}

	/// <summary>Frames the brackets at the caret and marks the lines that were changed since the script was read or saved.</summary>
	private void MarkScript(UiContext c, ScriptDoc sd)
	{
		var (assist, state) = (sd.Assist, sd.Editor);
		var editor = state.Editor;
		state.Folding = !sd.Plain && Shared.On("scriptfolding") && !EditorLimits.IsLargeContent(editor.Text);
		if (state.Folding && assist.Folded != editor.Version)
			(assist.Folded, state.Blocks) = (editor.Version, [.. Gs2Folding.Regions(editor.Text).Select(region => new CodeBlock(region.Start, region.End))]);
		if (sd.Plain || !Shared.On("showbrackets") || EditorLimits.IsLargeContent(editor.Text))
		{
			(assist.Paired, state.Pair) = ((-1, -1), null);
		}
		else if (assist.Paired != (editor.Version, editor.Caret))
		{
			assist.Paired = (editor.Version, editor.Caret);
			var pairs = CodePairs.Find(editor.Text).Where(pair => pair.Kind is '(' or '[' or '{').ToList();
			(int, int)? At(int offset) => pairs.FindIndex(pair => pair.Open == offset || pair.Close == offset) is >= 0 and var found ? (pairs[found].Open, pairs[found].Close) : null;
			state.Pair = At(editor.Caret) ?? At(editor.Caret - 1);
		}
		if ((sd.Original ?? sd.Opened?.Text) is not { } original || !Shared.On("highlightchanges"))
		{
			(assist.Compared, state.ChangedLines) = ((-1, ""), null);
			return;
		}
		if (assist.Compared == (editor.Version, original))
			return;
		if (c.Frame.Now < assist.CompareDue)
		{
			c.InvalidateIn(assist.CompareDue - c.Frame.Now);
			return;
		}
		assist.Compared = (editor.Version, original);
		assist.CompareDue = c.Frame.Now + ComparePause;
		state.ChangedLines = ChangedLines.Compute(original, editor.Text)?.Lines;
	}

	/// <summary>Lays a script out anew as the format settings say; undo brings the old text back.</summary>
	private void FormatScript(Doc? doc, ScriptDoc sd)
	{
		var options = Shared;
		var state = sd.Editor;
		var text = Gs2Formatter.Format(ScriptFormatter.Beautify(state.Text, "2"), new FormatterOptions
		{
			IndentWidth = options.Number("formatindentwidth", 1, 16),
			UseTabs = options.On("formatusetabs"),
			TrimTrailingWhitespace = options.On("formattrimtrailing"),
			RemoveLineComments = options.On("removelinecomments"),
			RemoveBlockComments = options.On("removeblockcomments"),
			PreserveClientside = options.On("preserveclientside"),
		}).Replace("\r\n", "\n", StringComparison.Ordinal);
		if (text == state.Text)
			return;
		var line = state.Editor.LineOf(state.Editor.Caret);
		state.Editor.Replace(0, state.Text.Length, text, false);
		state.Editor.SetCaret(state.Editor.LineStarts[Math.Min(line, state.Editor.LineCount - 1)], false);
		state.Tokens = ScriptHighlighter.Highlight(text);
		sd.Dirty = true;
		if (doc is not null)
			doc.Title = "*" + NameOf(doc);
	}

	private void PlayAlert()
	{
		if (DateTime.UtcNow - _lastAlert < AlertPause)
			return;
		_lastAlert = DateTime.UtcNow;
		Host.PlaySound(AlertSound, 1);
	}

	/// <summary>Makes two short tones as a sound file.</summary>
	private static byte[] MakeAlertSound()
	{
		const int Rate = 22050;
		const int Tone = Rate / 10;
		using var buffer = new MemoryStream();
		using var writer = new BinaryWriter(buffer);
		writer.Write("RIFF"u8);
		writer.Write(36 + Tone * 4);
		writer.Write("WAVEfmt "u8);
		writer.Write(16);
		writer.Write((short)1);
		writer.Write((short)1);
		writer.Write(Rate);
		writer.Write(Rate * 2);
		writer.Write((short)2);
		writer.Write((short)16);
		writer.Write("data"u8);
		writer.Write(Tone * 4);
		foreach (var pitch in new[] { 880.0, 1175.0 })
			for (var sample = 0; sample < Tone; sample++)
				writer.Write((short)(Math.Sin(2 * Math.PI * pitch * sample / Rate) * 6000 * (1 - (double)sample / Tone)));
		writer.Flush();
		return buffer.ToArray();
	}
}
