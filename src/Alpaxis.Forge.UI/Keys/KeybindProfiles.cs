using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;

namespace Alpaxis.Forge.UI.Keys;

/// <summary>
/// A profile of script keys the user made. It inherits the keys of a built-in editor and holds only what was changed, so a later
/// correction of the built-in keys reaches the profile as well.
/// </summary>
/// <param name="Name">The name, which no other profile has.</param>
/// <param name="Base">The editor whose keys it inherits, as <c>scriptkeymap</c> names it (<c>vscode</c>), or empty for none.</param>
/// <param name="Keys">What was changed: the keys (<c>Ctrl+K Ctrl+C</c>) with the name of their command, or with an empty text when they are not used.</param>
internal sealed record KeybindProfile(string Name, string Base, IReadOnlyDictionary<string, string> Keys)
{
	/// <summary>The value of the option <c>scriptkeymap</c> that chooses this profile.</summary>
	public string OptionValue => "custom:" + Name;
}

/// <summary>Reads and writes the option <c>scriptkeyprofiles</c>: the profiles as one line of JSON.</summary>
internal static class KeybindProfiles
{
	/// <summary>The longest name of a profile.</summary>
	public const int MaximumNameLength = 40;

	private static readonly JsonWriterOptions Relaxed = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

	/// <summary>Reads the profiles; what is not a profile is left out, so a damaged value costs no more than what is damaged.</summary>
	/// <param name="value">The option's value.</param>
	/// <returns>The profiles in their order.</returns>
	public static List<KeybindProfile> Parse(string value)
	{
		var profiles = new List<KeybindProfile>();
		if (string.IsNullOrWhiteSpace(value))
			return profiles;
		try
		{
			using var document = JsonDocument.Parse(value);
			if (document.RootElement.ValueKind != JsonValueKind.Array)
				return profiles;
			foreach (var item in document.RootElement.EnumerateArray())
			{
				if (item.ValueKind != JsonValueKind.Object || Text(item, "name").Trim() is var name && NameProblem(name, profiles) != "")
					continue;
				var keys = new Dictionary<string, string>(StringComparer.Ordinal);
				if (item.TryGetProperty("keys", out var entries) && entries.ValueKind == JsonValueKind.Object)
					foreach (var entry in entries.EnumerateObject().Where(entry => entry.Value.ValueKind == JsonValueKind.String))
						keys[entry.Name] = entry.Value.GetString()!;
				profiles.Add(new KeybindProfile(name, Text(item, "base"), keys));
			}
		}
		catch (Exception exception) when (exception is JsonException or InvalidOperationException)
		{
		}
		return profiles;
	}

	/// <summary>Writes profiles as the option holds them.</summary>
	/// <param name="profiles">The profiles.</param>
	/// <returns>One line; empty without profiles.</returns>
	public static string Write(IReadOnlyCollection<KeybindProfile> profiles)
	{
		if (profiles.Count == 0)
			return "";
		using var stream = new MemoryStream();
		using (var writer = new Utf8JsonWriter(stream, Relaxed))
		{
			writer.WriteStartArray();
			foreach (var profile in profiles)
			{
				writer.WriteStartObject();
				writer.WriteString("name", profile.Name);
				writer.WriteString("base", profile.Base);
				writer.WriteStartObject("keys");
				foreach (var (keys, command) in profile.Keys)
					writer.WriteString(keys, command);
				writer.WriteEndObject();
				writer.WriteEndObject();
			}
			writer.WriteEndArray();
		}
		return Encoding.UTF8.GetString(stream.ToArray());
	}

	/// <summary>Why a profile cannot have a name.</summary>
	/// <param name="name">The name, without spaces around it.</param>
	/// <param name="others">The other profiles.</param>
	/// <returns>A sentence, or an empty text when it can.</returns>
	public static string NameProblem(string name, IEnumerable<KeybindProfile> others) => name.Length switch
	{
		0 => "Give the profile a name.",
		> MaximumNameLength => string.Create(CultureInfo.InvariantCulture, $"The name can have at most {MaximumNameLength} characters."),
		_ when name.Any(char.IsControl) => "The name has a character that cannot be used.",
		_ => others.Any(other => other.Name.Equals(name, StringComparison.OrdinalIgnoreCase)) ? "There is a profile with this name already." : "",
	};

	private static string Text(JsonElement item, string property) => item.TryGetProperty(property, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString()! : "";
}
