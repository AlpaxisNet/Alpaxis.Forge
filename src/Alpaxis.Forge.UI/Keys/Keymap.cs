using System;
using System.Collections.Generic;
using System.Linq;
using Alpaxis.Forge.Remote;
using Alpaxis.Forge.UI.Toolkit;

namespace Alpaxis.Forge.UI.Keys;

/// <summary>One press of a key with its modifiers.</summary>
/// <param name="Modifiers">Ctrl, Shift and Alt.</param>
/// <param name="Name">The key: a letter or digit, one of <c>/ [ ] \ + -</c>, or the name of a key such as <c>Up</c>.</param>
internal readonly record struct KeyStroke(KeyModifiers Modifiers, string Name)
{
	private static readonly Dictionary<string, string> Names = new()
	{
		[KeyNames.UpArrow] = "Up",
		[KeyNames.DownArrow] = "Down",
		[KeyNames.LeftArrow] = "Left",
		[KeyNames.RightArrow] = "Right",
		[KeyNames.Return] = "Enter",
		[KeyNames.Enter] = "Enter",
		[KeyNames.DeleteBackward] = "Backspace",
		[KeyNames.DeleteForward] = "Delete",
		[KeyNames.Home] = "Home",
		[KeyNames.End] = "End",
		[KeyNames.PageUp] = "PageUp",
		[KeyNames.PageDown] = "PageDown",
		[KeyNames.Escape] = "Escape",
		["="] = "+",
	};

	/// <summary>Reads a stroke written as <c>Ctrl+Shift+K</c>.</summary>
	/// <param name="text">The text.</param>
	/// <returns>The stroke.</returns>
	public static KeyStroke Parse(string text)
	{
		var modifiers = KeyModifiers.None;
		for (var round = 0; round < 3; round++)
			foreach (var (prefix, modifier) in new[] { ("Ctrl+", KeyModifiers.Ctrl), ("Shift+", KeyModifiers.Shift), ("Alt+", KeyModifiers.Alt) })
				if (text.StartsWith(prefix, StringComparison.Ordinal))
					(modifiers, text) = (modifiers | modifier, text[prefix.Length..]);
		return new KeyStroke(modifiers, text);
	}

	/// <summary>The stroke of a key press.</summary>
	/// <param name="key">The key press.</param>
	/// <returns>The stroke.</returns>
	public static KeyStroke From(KeyEventData key) => new(key.Modifiers & (KeyModifiers.Ctrl | KeyModifiers.Shift | KeyModifiers.Alt), Names.GetValueOrDefault(key.Name, key.Name));

	/// <summary>
	/// Whether the stroke can be given to a command: with Ctrl or Alt, a function key, or Shift with a key that types nothing of its own.
	/// Any other key writes, moves the caret or belongs to the lists and bars of the editor.
	/// </summary>
	public bool CanBind => (Modifiers & (KeyModifiers.Ctrl | KeyModifiers.Alt)) != 0
		? this != new KeyStroke(KeyModifiers.Alt, "F4")
		: (Name.Length is 2 or 3 && Name[0] == 'F' && Name.AsSpan(1).IndexOfAnyExceptInRange('0', '9') < 0) || (Modifiers == KeyModifiers.Shift && Name is "Enter" or "Delete" or "Insert" or "Backspace");

	/// <inheritdoc/>
	public override string ToString() => ((Modifiers & KeyModifiers.Ctrl) != 0 ? "Ctrl+" : "") + ((Modifiers & KeyModifiers.Shift) != 0 ? "Shift+" : "") + ((Modifiers & KeyModifiers.Alt) != 0 ? "Alt+" : "") + Name;
}

/// <summary>
/// The keys of another code editor for scripts (option <c>scriptkeymap</c>, used while <c>scriptkeybinds</c> is on). A binding is one
/// stroke, or two pressed one after the other (<c>Ctrl+K Ctrl+C</c>).
/// </summary>
internal sealed class Keymap
{
	private static (string Value, string Name, Keymap? Map) chosen = ("", "", null);
	private readonly Dictionary<KeyStroke, EditorCommand> _single = [];
	private readonly Dictionary<KeyStroke, Dictionary<KeyStroke, EditorCommand>> _chords = [];

	private Keymap(string id, params (string Keys, EditorCommand Command)[] bindings) : this(id, id == Neovim, bindings)
	{
	}

	private Keymap(string id, bool hasModes, (string Keys, EditorCommand Command)[] bindings)
	{
		(Id, HasModes) = (id, hasModes);
		foreach (var (keys, command) in bindings)
		{
			var strokes = keys.Split(' ');
			var first = KeyStroke.Parse(strokes[0]);
			if (strokes.Length == 1)
			{
				_single.Add(first, command);
				continue;
			}
			if (!_chords.TryGetValue(first, out var seconds))
				_chords.Add(first, seconds = []);
			seconds.Add(KeyStroke.Parse(strokes[1]), command);
		}
	}

	/// <summary>The id of the keys of Neovim, which has modes besides bindings (<see cref="VimMode"/>).</summary>
	public const string Neovim = "nvim";

	/// <summary>Whether keys that no binding uses go to the modes of Neovim.</summary>
	public bool HasModes { get; }

	/// <summary>The built-in keymaps by their id.</summary>
	public static IReadOnlyDictionary<string, Keymap> All { get; } = BuiltIn();

	/// <summary>The id, as the option <c>scriptkeymap</c> holds it.</summary>
	public string Id { get; }

	/// <summary>Makes the built-in keymaps; the others get the keys of VS Code for finding, going to places, formatting and folding, where they do not use them for something else.</summary>
	private static Dictionary<string, Keymap> BuiltIn()
	{
		var code = VsCode();
		var usual = code.Bindings.Where(binding => binding.Command is EditorCommand.Find or EditorCommand.Replace or EditorCommand.FindNext or EditorCommand.FindPrevious or EditorCommand.GoToLine or EditorCommand.GoToDefinition or EditorCommand.ShowUsages or EditorCommand.Format or EditorCommand.Fold or EditorCommand.Unfold).ToList();
		Keymap Complete(Keymap map) => new(map.Id, [.. map.Bindings, .. usual.Where(binding => !map.Bindings.Any(own => ProfileEditing.Collide(own.Keys, binding.Keys)))]);
		return new[] { code, Complete(JetBrains()), Complete(Sublime()), new Keymap(Neovim, [.. usual.Where(binding => binding.Keys != "Ctrl+F")]) }.ToDictionary(map => map.Id, StringComparer.Ordinal);
	}

	/// <summary>The keymap the options choose: a built-in one or a profile of the user; that of VS Code when they are off or choose one that is not there.</summary>
	/// <param name="options">The options.</param>
	/// <returns>The keymap; the same object as long as the options that make it are the same.</returns>
	public static Keymap For(SharedOptions options)
	{
		var name = options.On("scriptkeybinds") ? options["scriptkeymap"] : "";
		if (All.TryGetValue(name, out var map))
			return map;
		var profiles = options["scriptkeyprofiles"];
		if (chosen.Value != profiles || chosen.Name != name)
			chosen = (profiles, name, KeybindProfiles.Parse(profiles).FirstOrDefault(profile => profile.OptionValue == name) is { } profile ? FromProfile(profile) : null);
		return chosen.Map ?? All["vscode"];
	}

	/// <summary>The keys of a profile: those it inherits with what the user changed.</summary>
	/// <param name="profile">The profile.</param>
	/// <returns>The keymap.</returns>
	public static Keymap FromProfile(KeybindProfile profile)
	{
		var bindings = All.GetValueOrDefault(profile.Base)?.Bindings.ToList() ?? [];
		foreach (var (written, name) in profile.Keys)
		{
			if (ProfileEditing.Normalize(written) is not { } keys)
				continue;
			if (name == "")
			{
				bindings.RemoveAll(binding => binding.Keys == keys);
			}
			else if (EditorCommands.Find(name) is { } command)
			{
				bindings.RemoveAll(binding => ProfileEditing.Collide(binding.Keys, keys));
				bindings.Add((keys, command));
			}
		}
		return new Keymap(profile.OptionValue, profile.Base == Neovim, [.. bindings]);
	}

	/// <summary>The bindings: the keys as text, with their command.</summary>
	public IEnumerable<(string Keys, EditorCommand Command)> Bindings => _single.Select(item => (item.Key.ToString(), item.Value)).Concat(_chords.SelectMany(first => first.Value.Select(second => (first.Key + " " + second.Key, second.Value))));

	/// <summary>The command of one stroke.</summary>
	/// <param name="stroke">The stroke.</param>
	/// <returns>The command, or null.</returns>
	public EditorCommand? Find(KeyStroke stroke) => _single.TryGetValue(stroke, out var command) ? command : null;

	/// <summary>The command of two strokes.</summary>
	/// <param name="first">The first.</param>
	/// <param name="second">The second.</param>
	/// <returns>The command, or null.</returns>
	public EditorCommand? Find(KeyStroke first, KeyStroke second) => _chords.TryGetValue(first, out var seconds) && seconds.TryGetValue(second, out var command) ? command : null;

	/// <summary>Whether a stroke is the first of two.</summary>
	/// <param name="stroke">The stroke.</param>
	/// <returns>Whether another has to follow.</returns>
	public bool StartsChord(KeyStroke stroke) => _chords.ContainsKey(stroke);

	private static Keymap VsCode() => new("vscode",
		("Alt+Up", EditorCommand.MoveLinesUp),
		("Alt+Down", EditorCommand.MoveLinesDown),
		("Shift+Alt+Up", EditorCommand.CopyLinesUp),
		("Shift+Alt+Down", EditorCommand.CopyLinesDown),
		("Ctrl+Shift+K", EditorCommand.DeleteLines),
		("Ctrl+Enter", EditorCommand.InsertLineBelow),
		("Ctrl+Shift+Enter", EditorCommand.InsertLineAbove),
		("Ctrl+]", EditorCommand.IndentLines),
		("Ctrl+[", EditorCommand.OutdentLines),
		("Ctrl+/", EditorCommand.ToggleLineComment),
		("Ctrl+K Ctrl+C", EditorCommand.AddLineComment),
		("Ctrl+K Ctrl+U", EditorCommand.RemoveLineComment),
		("Shift+Alt+A", EditorCommand.ToggleBlockComment),
		("Ctrl+Shift+Z", EditorCommand.Redo),
		("Shift+Alt+F", EditorCommand.Format),
		("Ctrl+L", EditorCommand.SelectLines),
		("Ctrl+D", EditorCommand.SelectNextOccurrence),
		("Ctrl+Shift+L", EditorCommand.SelectAllOccurrences),
		("Ctrl+F2", EditorCommand.SelectAllOccurrences),
		("Ctrl+Alt+Up", EditorCommand.AddCaretAbove),
		("Ctrl+Alt+Down", EditorCommand.AddCaretBelow),
		("Shift+Alt+I", EditorCommand.CaretsAtLineEnds),
		("Shift+Alt+Right", EditorCommand.ExpandSelection),
		("Shift+Alt+Left", EditorCommand.ShrinkSelection),
		("Ctrl+Shift+\\", EditorCommand.GoToBracket),
		("Ctrl+G", EditorCommand.GoToLine),
		("F12", EditorCommand.GoToDefinition),
		("Shift+F12", EditorCommand.ShowUsages),
		("Ctrl+K Ctrl+I", EditorCommand.ShowHover),
		("Ctrl+F", EditorCommand.Find),
		("Ctrl+H", EditorCommand.Replace),
		("F3", EditorCommand.FindNext),
		("Shift+F3", EditorCommand.FindPrevious),
		("Ctrl+Shift+[", EditorCommand.Fold),
		("Ctrl+Shift+]", EditorCommand.Unfold),
		("Ctrl+K Ctrl+0", EditorCommand.FoldAll),
		("Ctrl+K Ctrl+J", EditorCommand.UnfoldAll));

	private static Keymap JetBrains() => new("jetbrains",
		("Shift+Alt+Up", EditorCommand.MoveLinesUp),
		("Shift+Alt+Down", EditorCommand.MoveLinesDown),
		("Ctrl+Shift+Up", EditorCommand.MoveLinesUp),
		("Ctrl+Shift+Down", EditorCommand.MoveLinesDown),
		("Ctrl+D", EditorCommand.Duplicate),
		("Ctrl+Y", EditorCommand.DeleteLines),
		("Shift+Enter", EditorCommand.InsertLineBelow),
		("Ctrl+Alt+Enter", EditorCommand.InsertLineAbove),
		("Ctrl+Shift+J", EditorCommand.JoinLines),
		("Ctrl+/", EditorCommand.ToggleLineComment),
		("Ctrl+Shift+/", EditorCommand.ToggleBlockComment),
		("Ctrl+Shift+U", EditorCommand.ToggleCase),
		("Ctrl+Shift+Z", EditorCommand.Redo),
		("Ctrl+Alt+L", EditorCommand.Format),
		("Ctrl+W", EditorCommand.ExpandSelection),
		("Ctrl+Shift+W", EditorCommand.ShrinkSelection),
		("Alt+J", EditorCommand.SelectNextOccurrence),
		("Shift+Alt+J", EditorCommand.DropLastOccurrence),
		("Ctrl+Shift+Alt+J", EditorCommand.SelectAllOccurrences),
		("Shift+Alt+G", EditorCommand.CaretsAtLineEnds),
		("Ctrl+Shift+M", EditorCommand.GoToBracket),
		("Alt+Up", EditorCommand.PreviousFunction),
		("Alt+Down", EditorCommand.NextFunction),
		("Ctrl+G", EditorCommand.GoToLine),
		("Ctrl+B", EditorCommand.GoToDefinition),
		("Alt+F7", EditorCommand.ShowUsages),
		("Ctrl+Alt+F7", EditorCommand.ShowUsages),
		("Ctrl+Q", EditorCommand.ShowHover),
		("Ctrl+F", EditorCommand.Find),
		("Ctrl+R", EditorCommand.Replace),
		("F3", EditorCommand.FindNext),
		("Ctrl+L", EditorCommand.FindNext),
		("Shift+F3", EditorCommand.FindPrevious),
		("Ctrl+Shift+L", EditorCommand.FindPrevious),
		("Ctrl+-", EditorCommand.Fold),
		("Ctrl++", EditorCommand.Unfold),
		("Ctrl+Shift+-", EditorCommand.FoldAll),
		("Ctrl+Shift++", EditorCommand.UnfoldAll));

	private static Keymap Sublime() => new("sublime",
		("Ctrl+Shift+Up", EditorCommand.MoveLinesUp),
		("Ctrl+Shift+Down", EditorCommand.MoveLinesDown),
		("Ctrl+Shift+D", EditorCommand.Duplicate),
		("Ctrl+Shift+K", EditorCommand.DeleteLines),
		("Ctrl+Enter", EditorCommand.InsertLineBelow),
		("Ctrl+Shift+Enter", EditorCommand.InsertLineAbove),
		("Ctrl+J", EditorCommand.JoinLines),
		("Ctrl+]", EditorCommand.IndentLines),
		("Ctrl+[", EditorCommand.OutdentLines),
		("Ctrl+/", EditorCommand.ToggleLineComment),
		("Ctrl+Shift+/", EditorCommand.ToggleBlockComment),
		("Ctrl+K Ctrl+U", EditorCommand.UpperCase),
		("Ctrl+K Ctrl+L", EditorCommand.LowerCase),
		("Ctrl+K Ctrl+K", EditorCommand.DeleteToLineEnd),
		("Ctrl+K Ctrl+Backspace", EditorCommand.DeleteToLineStart),
		("Ctrl+Shift+Z", EditorCommand.Redo),
		("Ctrl+L", EditorCommand.SelectLines),
		("Ctrl+D", EditorCommand.SelectNextOccurrence),
		("Alt+F3", EditorCommand.SelectAllOccurrences),
		("Ctrl+Alt+Up", EditorCommand.AddCaretAbove),
		("Ctrl+Alt+Down", EditorCommand.AddCaretBelow),
		("Ctrl+Shift+L", EditorCommand.SplitIntoLines),
		("Ctrl+Shift+A", EditorCommand.ExpandSelection),
		("Ctrl+Shift+Space", EditorCommand.ExpandSelection),
		("Ctrl+M", EditorCommand.GoToBracket),
		("Ctrl+G", EditorCommand.GoToLine),
		("F12", EditorCommand.GoToDefinition),
		("Shift+F12", EditorCommand.ShowUsages),
		("Ctrl+F", EditorCommand.Find),
		("Ctrl+H", EditorCommand.Replace),
		("F3", EditorCommand.FindNext),
		("Shift+F3", EditorCommand.FindPrevious),
		("Ctrl+Shift+[", EditorCommand.Fold),
		("Ctrl+Shift+]", EditorCommand.Unfold),
		("Ctrl+K Ctrl+1", EditorCommand.FoldAll),
		("Ctrl+K Ctrl+J", EditorCommand.UnfoldAll));
}
