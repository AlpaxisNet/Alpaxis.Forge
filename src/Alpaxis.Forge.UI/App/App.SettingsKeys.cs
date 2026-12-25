using System;
using System.Collections.Generic;
using System.Linq;
using Alpaxis.Forge.Geometry;
using Alpaxis.Forge.Remote;
using Alpaxis.Forge.Theme;
using Alpaxis.Forge.UI.Keys;
using Alpaxis.Forge.UI.Toolkit;

namespace Alpaxis.Forge.UI.App;

public sealed partial class ForgeEditor
{
	private readonly List<KeyStroke> _pressedKeys = [];
	private EditorCommand? _keysFor;
	private string _keysNote = "";

	/// <summary>The keys a user can choose: the usual ones, those of other editors and the own profiles.</summary>
	private static List<(string Id, string Title)> KeyChoices(SharedOptions options) => [("", "Default"), .. ProfileEditing.Bases.Skip(1), .. KeybindProfiles.Parse(options["scriptkeyprofiles"]).Select(profile => (profile.OptionValue, profile.Name))];

	private static KeybindProfile? ChosenProfile(SharedOptions options) => options.On("scriptkeybinds") ? KeybindProfiles.Parse(options["scriptkeyprofiles"]).Find(profile => profile.OptionValue == options["scriptkeymap"]) : null;

	private static void ChooseKeys(SharedOptions options, string id)
	{
		options.Set("scriptkeybinds", id != "");
		if (id != "")
			options["scriptkeymap"] = id;
	}

	private static void ChangeProfiles(SharedOptions options, Func<List<KeybindProfile>, IEnumerable<KeybindProfile>> change) => options["scriptkeyprofiles"] = KeybindProfiles.Write([.. change(KeybindProfiles.Parse(options["scriptkeyprofiles"]))]);

	private void ChangeProfile(SharedOptions options, KeybindProfile changed, string note)
	{
		ChangeProfiles(options, profiles => profiles.Select(profile => profile.Name == changed.Name ? changed : profile));
		_keysNote = note;
	}

	private void AddProfile(SharedOptions options, KeybindProfile profile, string note)
	{
		ChangeProfiles(options, profiles => profiles.Append(profile));
		ChooseKeys(options, profile.OptionValue);
		_keysNote = note;
	}

	private static string DescribeKeys(List<(string Keys, EditorCommand Command)> bindings) => string.Join(", ", bindings.Take(3).Select(binding => binding.Keys + " (" + EditorCommands.Title(binding.Command) + ")")) + (bindings.Count > 3 ? " and " + (bindings.Count - 3).ToString(System.Globalization.CultureInfo.InvariantCulture) + " more" : "");

	/// <summary>Draws the page on which the keys for scripts are chosen, and those of an own profile changed.</summary>
	private void ScriptKeySettings(UiContext c, SettingsRows rows, SharedOptions options)
	{
		var (choices, profile, map) = (KeyChoices(options), ChosenProfile(options), Keymap.For(options));
		var chosen = options.On("scriptkeybinds") ? Math.Max(0, choices.FindIndex(item => item.Id == options["scriptkeymap"])) : 0;
		rows.Choice("scriptkeymap", "Keys", choices[chosen].Title, [.. choices.Select(item => item.Title)], chosen, index =>
		{
			ChooseKeys(options, choices[index].Id);
			(_keysFor, _keysNote) = (null, "");
		});
		List<(string, string, string, Action)> buttons = [("new", "New...", "Make your own keys, starting with the chosen ones", () => NewProfile(options, profile, chosen > 0 && profile is null ? choices[chosen].Id : "vscode")), ("import", "Import...", "Add keys somebody shared as text", () => ImportProfile(options))];
		if (profile is not null)
			buttons.AddRange([("rename", "Rename...", "", () => RenameProfile(options, profile)), ("copy", "Copy as text", "Copy these keys as text, to share them", () =>
			{
				c.Frame.Keys.ClipboardOut = ProfileSharing.Export(profile);
				_keysNote = "Copied. Others add it with \"Import...\".";
			}), ("delete", "Delete", "", () => DeleteProfile(options, profile))]);
		rows.Buttons([.. buttons]);
		if (profile is not null)
		{
			var bases = ProfileEditing.Bases;
			rows.Choice("keybase", "Starts from", ProfileEditing.TitleOf(profile.Base), [.. bases.Select(item => item.Title)], bases.ToList().FindIndex(item => item.Id == profile.Base), index => ChangeProfile(options, profile with { Base = bases[index].Id }, ""));
			rows.Choice("keysfrom", "Add keys of", "Choose an editor", [.. bases.Skip(1).Where(item => item.Id != Keymap.Neovim).Select(item => item.Title)], -1, index =>
			{
				var (next, added) = ProfileEditing.AddFrom(profile, bases[index + 1].Id);
				ChangeProfile(options, next, added == 0 ? "Every key of " + bases[index + 1].Title + " is used already." : added.ToString(System.Globalization.CultureInfo.InvariantCulture) + (added == 1 ? " key" : " keys") + " of " + bases[index + 1].Title + " added.");
			});
			if (profile.Keys.Count > 0)
				rows.Buttons(("reset", "Undo my changes", "", () => AskConfirm(profile.Base == "" ? "Remove every key of \"" + profile.Name + "\"?" : "Undo every change in \"" + profile.Name + "\"? It then has the keys of " + ProfileEditing.TitleOf(profile.Base) + ".", false, () => ChangeProfile(options, profile with { Keys = new Dictionary<string, string>() }, ""))));
		}
		if (map.HasModes)
			rows.Note("Scripts have normal, insert and visual mode as in Neovim, with registers, macros, marks and the commands after \":\". The keys below work besides them.");
		var search = rows.Text("keysearch", "Find", "A command or a key").Trim();
		if (_keysNote != "")
			rows.Note(_keysNote);
		ReadPressedKeys(c, options, profile);
		var keys = map.Bindings.ToLookup(binding => binding.Command, binding => binding.Keys);
		var group = "";
		foreach (var info in EditorCommands.All)
		{
			if (search != "" && !info.Title.Contains(search, StringComparison.OrdinalIgnoreCase) && !keys[info.Command].Any(key => key.Contains(search, StringComparison.OrdinalIgnoreCase)))
				continue;
			if (info.Group != group)
				rows.Gap(group = info.Group);
			var own = profile?.Keys.Where(change => change.Value == info.Command.ToString()).Select(change => ProfileEditing.Normalize(change.Key)).ToHashSet() ?? [];
			rows.Command(info.Command.ToString(), info.Title, [.. keys[info.Command].Select(key => (key, own.Contains(key)))], profile is null ? null : key =>
			{
				var next = ProfileEditing.Unbind(profile, key);
				var back = Keymap.FromProfile(next).Bindings.FirstOrDefault(binding => binding.Keys == key);
				ChangeProfile(options, next, back.Keys is null ? "" : key + " is \"" + EditorCommands.Title(back.Command) + "\" again, as in " + ProfileEditing.TitleOf(next.Base) + ".");
			}, profile is null ? null : place => ChooseKey(options, profile, info.Command, [.. keys[info.Command]], place), _keysFor == info.Command ? _pressedKeys.Count == 0 ? "..." : string.Join(' ', _pressedKeys) : "");
			if (_keysFor == info.Command)
				rows.Note(PressedNote(profile!));
		}
		if (group == "")
			rows.Note("No command or key has \"" + search + "\".");
	}

	private string PressedNote(KeybindProfile profile)
	{
		if (_pressedKeys.Count == 0)
			return "Press one key with Ctrl or Alt, a function key, or two such keys one after the other. Escape cancels.";
		var replaced = DescribeKeys(ProfileEditing.Replaced(profile, string.Join(' ', _pressedKeys), _keysFor!.Value));
		return (replaced != "" ? "Replaces " + replaced + ". " : "") + (_pressedKeys.Count == 1 ? "Enter to use it, or press a second key to make a pair." : "Enter to use them, Backspace to start again.");
	}

	/// <summary>Offers to press a key for a command, or to take one that an editor has for it.</summary>
	private void ChooseKey(SharedOptions options, KeybindProfile profile, EditorCommand command, List<string> present, RectI place)
	{
		var others = Keymap.All.SelectMany(map => map.Value.Bindings.Where(binding => binding.Command == command && !present.Contains(binding.Keys)).Select(binding => (binding.Keys, Title: ProfileEditing.TitleOf(map.Key) + ":  " + binding.Keys))).ToList();
		OpenDropdown("settings.key:" + command, place, ["Press a key...", .. others.Select(other => other.Title)], -1, index =>
		{
			_pressedKeys.Clear();
			_keysFor = index == 0 ? command : null;
			if (index > 0)
				BindKeys(options, profile, others[index - 1].Keys, command);
		});
	}

	private void BindKeys(SharedOptions options, KeybindProfile profile, string keys, EditorCommand command)
	{
		var replaced = DescribeKeys(ProfileEditing.Replaced(profile, keys, command));
		ChangeProfile(options, ProfileEditing.Bind(profile, keys, command), replaced == "" ? "" : "Replaced " + replaced + ".");
	}

	/// <summary>Collects the keys that are pressed for a command: Enter takes them, Escape cancels, Backspace starts again.</summary>
	private void ReadPressedKeys(UiContext c, SharedOptions options, KeybindProfile? profile)
	{
		if (profile is null)
			_keysFor = null;
		if (_keysFor is not { } command)
			return;
		c.Frame.Focus(_captureTag);
		foreach (var stroke in c.Frame.Keys.TakeKeys(_captureTag).Where(key => key.Pressed).Select(KeyStroke.From))
		{
			if (stroke == new KeyStroke(KeyModifiers.None, "Backspace"))
			{
				_pressedKeys.Clear();
			}
			else if (stroke.Modifiers == KeyModifiers.None && stroke.Name is "Enter" or "Escape")
			{
				if (stroke.Name == "Enter" && _pressedKeys.Count > 0)
					BindKeys(options, profile!, string.Join(' ', _pressedKeys), command);
				_keysFor = null;
				c.Frame.Focus(null);
				c.Invalidate();
				return;
			}
			else if (stroke.CanBind)
			{
				if (_pressedKeys.Count == 2)
					_pressedKeys.Clear();
				_pressedKeys.Add(stroke);
			}
		}
	}

	private void NewProfile(SharedOptions options, KeybindProfile? source, string id)
	{
		var profiles = KeybindProfiles.Parse(options["scriptkeyprofiles"]);
		AskText(source is null ? "New keys, starting with " + ProfileEditing.TitleOf(id) : "New keys, a copy of \"" + source.Name + "\"", "Create", [("Name", ProfileSharing.FreeName("My keys", profiles))], texts =>
		{
			var problem = KeybindProfiles.NameProblem(texts[0].Trim(), profiles);
			if (problem == "")
				AddProfile(options, source is null ? new KeybindProfile(texts[0].Trim(), id, new Dictionary<string, string>()) : source with { Name = texts[0].Trim() }, "Click a key to take it away, or + to add one.");
			return problem;
		});
	}

	private void ImportProfile(SharedOptions options) => AskText("Import keys", "Import", [("The copied text", "")], texts =>
	{
		var (found, message) = ProfileSharing.Import(texts[0]);
		if (found is null)
			return message == "" ? "Paste the text first." : message;
		AddProfile(options, found with { Name = ProfileSharing.FreeName(found.Name, KeybindProfiles.Parse(options["scriptkeyprofiles"])) }, message);
		return "";
	});

	private void RenameProfile(SharedOptions options, KeybindProfile profile) => AskText("Rename keys", "Rename", [("Name", profile.Name)], texts =>
	{
		var renamed = profile with { Name = texts[0].Trim() };
		var problem = KeybindProfiles.NameProblem(renamed.Name, KeybindProfiles.Parse(options["scriptkeyprofiles"]).Where(other => other.Name != profile.Name));
		if (problem != "")
			return problem;
		ChangeProfiles(options, profiles => profiles.Select(other => other.Name == profile.Name ? renamed : other));
		ChooseKeys(options, renamed.OptionValue);
		return "";
	});

	private void DeleteProfile(SharedOptions options, KeybindProfile profile) => AskConfirm("Delete the keys \"" + profile.Name + "\"?", false, () =>
	{
		ChangeProfiles(options, profiles => profiles.Where(other => other.Name != profile.Name));
		ChooseKeys(options, profile.Base);
		(_keysFor, _keysNote) = (null, "");
	});
}
