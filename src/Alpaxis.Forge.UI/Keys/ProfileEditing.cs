using System;
using System.Collections.Generic;
using System.Linq;

namespace Alpaxis.Forge.UI.Keys;

/// <summary>
/// The changes to a <see cref="KeybindProfile"/>. A key has one command: giving it to another takes it from the one that had it. The
/// first key of a pair (<c>Ctrl+K Ctrl+C</c>) cannot have a command of its own, so one takes the place of the other.
/// </summary>
internal static class ProfileEditing
{
	/// <summary>The built-in editors a profile can inherit from; the first inherits nothing.</summary>
	public static IReadOnlyList<(string Id, string Title)> Bases { get; } = [("", "Nothing"), ("vscode", "VS Code"), ("jetbrains", "JetBrains"), ("sublime", "Sublime Text"), (Keymap.Neovim, "Neovim")];

	/// <summary>The name of a built-in editor.</summary>
	/// <param name="id">The id.</param>
	/// <returns>Its title, or the id of one this version does not know.</returns>
	public static string TitleOf(string id) => Bases.FirstOrDefault(item => item.Id == id).Title ?? id;

	/// <summary>Writes keys in the one way they are compared.</summary>
	/// <param name="keys">One stroke, or two with a space between them.</param>
	/// <returns>The keys, or null when they cannot be given to a command.</returns>
	public static string? Normalize(string keys)
	{
		var strokes = keys.Split(' ').Select(KeyStroke.Parse).ToList();
		return strokes.Count <= 2 && strokes.TrueForAll(stroke => stroke.Name != "" && stroke.CanBind) ? string.Join(' ', strokes) : null;
	}

	/// <summary>Whether two bindings cannot both be there: the same keys, or one is the first key of the other.</summary>
	/// <param name="one">The keys of one.</param>
	/// <param name="other">The keys of the other.</param>
	/// <returns>Whether they collide.</returns>
	public static bool Collide(string one, string other) => one == other || one.StartsWith(other + " ", StringComparison.Ordinal) || other.StartsWith(one + " ", StringComparison.Ordinal);

	/// <summary>The bindings that go away when keys are given to a command.</summary>
	/// <param name="profile">The profile.</param>
	/// <param name="keys">The keys.</param>
	/// <param name="command">The command that gets them.</param>
	/// <returns>The bindings, without the one that is already as asked.</returns>
	public static List<(string Keys, EditorCommand Command)> Replaced(KeybindProfile profile, string keys, EditorCommand command) => [.. Keymap.FromProfile(profile).Bindings.Where(binding => Collide(binding.Keys, keys) && binding != (keys, command))];

	/// <summary>Gives keys to a command; what the profile inherits is not written down, so that it goes on following its editor.</summary>
	/// <param name="profile">The profile.</param>
	/// <param name="keys">The keys, as <see cref="Normalize"/> writes them.</param>
	/// <param name="command">The command.</param>
	/// <returns>The changed profile.</returns>
	public static KeybindProfile Bind(KeybindProfile profile, string keys, EditorCommand command)
	{
		var changes = Changes(profile);
		foreach (var other in changes.Keys.Where(other => Collide(other, keys)).ToList())
			changes.Remove(other);
		var next = profile with { Keys = changes };
		if (!Has(next, keys, command))
			changes[keys] = command.ToString();
		return next;
	}

	/// <summary>Takes keys from their command; keys that were given to it by hand do again what they do in the inherited keymap.</summary>
	/// <param name="profile">The profile.</param>
	/// <param name="keys">The keys.</param>
	/// <returns>The changed profile.</returns>
	public static KeybindProfile Unbind(KeybindProfile profile, string keys)
	{
		var changes = Changes(profile);
		if (!changes.Remove(keys))
			changes[keys] = "";
		return profile with { Keys = changes };
	}

	/// <summary>Adds the keys of a built-in editor that do nothing in the profile yet; keys taken out of the profile are not brought back.</summary>
	/// <param name="profile">The profile.</param>
	/// <param name="id">The editor.</param>
	/// <returns>The changed profile and how many keys were added.</returns>
	public static (KeybindProfile Profile, int Added) AddFrom(KeybindProfile profile, string id)
	{
		var added = 0;
		foreach (var (keys, command) in Keymap.All[id].Bindings)
		{
			if (profile.Keys.ContainsKey(keys) || Has(profile, keys, command) || Replaced(profile, keys, command).Count > 0)
				continue;
			(profile, added) = (Bind(profile, keys, command), added + 1);
		}
		return (profile, added);
	}

	private static bool Has(KeybindProfile profile, string keys, EditorCommand command) => Keymap.FromProfile(profile).Bindings.Contains((keys, command));

	private static Dictionary<string, string> Changes(KeybindProfile profile)
	{
		var changes = new Dictionary<string, string>(StringComparer.Ordinal);
		foreach (var (keys, command) in profile.Keys)
			changes[Normalize(keys) ?? keys] = command;
		return changes;
	}
}
