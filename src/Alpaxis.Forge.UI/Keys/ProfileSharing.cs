using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.Json;

namespace Alpaxis.Forge.UI.Keys;

/// <summary>What was found in a shared text.</summary>
/// <param name="Profile">The profile with the keys this version knows, or null when the text is none.</param>
/// <param name="Message">What was wrong with the text, or what was left out of the profile; empty when everything was read.</param>
internal sealed record ProfileImport(KeybindProfile? Profile, string Message);

/// <summary>
/// Profiles as text to give to others: the JSON of one profile in a code block, so that a chat shows it as it is. A text can come from
/// anyone, so only what this version knows is taken from it: a name, one of the built-in editors, and keys with a command.
/// </summary>
internal static class ProfileSharing
{
	private const int MaximumLength = 100_000;
	private const int MaximumKeys = 1000;
	private const string NoProfile = "This is no profile. Copy the whole text that \"Copy as text\" gives.";

	/// <summary>Writes a profile to share.</summary>
	/// <param name="profile">The profile.</param>
	/// <returns>The text.</returns>
	public static string Export(KeybindProfile profile) => "```json\n" + KeybindProfiles.Write([profile])[1..^1] + "\n```";

	/// <summary>Reads a shared profile, with or without the text of the message around it.</summary>
	/// <param name="text">The text.</param>
	/// <returns>The profile and what there is to say about it.</returns>
	public static ProfileImport Import(string text)
	{
		var (start, end) = (text.IndexOf('{', StringComparison.Ordinal), text.LastIndexOf('}'));
		if (text.Length > MaximumLength || end < start || start < 0)
			return new ProfileImport(null, string.IsNullOrWhiteSpace(text) ? "" : text.Length > MaximumLength ? "This text is too long for a profile." : NoProfile);
		try
		{
			using var document = JsonDocument.Parse(text.AsMemory(start, end - start + 1));
			var root = document.RootElement;
			if (!root.TryGetProperty("name", out var name) || name.ValueKind != JsonValueKind.String || !root.TryGetProperty("base", out var from) || from.ValueKind != JsonValueKind.String || !root.TryGetProperty("keys", out var entries) || entries.ValueKind != JsonValueKind.Object)
				return new ProfileImport(null, NoProfile);
			var id = from.GetString()!;
			if (ProfileEditing.Bases.All(item => item.Id != id))
				return new ProfileImport(null, "It inherits the keys of \"" + Shown(id) + "\", which this version does not know.");
			var keys = new Dictionary<string, string>(StringComparer.Ordinal);
			var unknown = new List<string>();
			foreach (var entry in entries.EnumerateObject())
			{
				if (keys.Count + unknown.Count >= MaximumKeys)
					return new ProfileImport(null, "It has too many keys for a profile.");
				var command = entry.Value.ValueKind == JsonValueKind.String ? entry.Value.GetString() : null;
				if (ProfileEditing.Normalize(entry.Name) is { } known && command is not null && (command == "" || EditorCommands.Find(command) is not null))
					keys[known] = command;
				else
					unknown.Add(Shown(entry.Name) + (command is { Length: > 0 } ? " (" + Shown(command) + ")" : ""));
			}
			var left = unknown.Count == 0 ? "" : "Left out, because this version does not know " + (unknown.Count == 1 ? "it: " : "them: ") + string.Join(", ", unknown.Take(3)) + (unknown.Count > 3 ? string.Create(CultureInfo.InvariantCulture, $" and {unknown.Count - 3} more") : "") + ".";
			var clean = Cut(Visible(name.GetString()!).Trim(), KeybindProfiles.MaximumNameLength).Trim();
			return new ProfileImport(new KeybindProfile(clean != "" ? clean : "Imported keys", id, keys), left);
		}
		catch (Exception exception) when (exception is JsonException or InvalidOperationException)
		{
			return new ProfileImport(null, "This profile is damaged or not complete. Copy the whole text again.");
		}
	}

	/// <summary>A name no profile has: the one asked for, or that one with a number.</summary>
	/// <param name="name">The name.</param>
	/// <param name="profiles">The profiles there are.</param>
	/// <returns>The name.</returns>
	public static string FreeName(string name, IReadOnlyCollection<KeybindProfile> profiles)
	{
		var free = name;
		for (var number = 2; profiles.Any(profile => profile.Name.Equals(free, StringComparison.OrdinalIgnoreCase)); number++)
		{
			var end = " " + number.ToString(CultureInfo.InvariantCulture);
			free = Cut(name, KeybindProfiles.MaximumNameLength - end.Length).TrimEnd() + end;
		}
		return free;
	}

	private static string Shown(string text) => Visible(text) is { Length: > 40 } visible ? Cut(visible, 40) + "..." : Visible(text);

	private static string Visible(string text) => string.Concat(text.Where(character => char.GetUnicodeCategory(character) is not (UnicodeCategory.Control or UnicodeCategory.Format or UnicodeCategory.LineSeparator or UnicodeCategory.ParagraphSeparator)));

	private static string Cut(string text, int length) => text.Length <= length ? text : text[..(char.IsHighSurrogate(text[length - 1]) ? length - 1 : length)];
}
