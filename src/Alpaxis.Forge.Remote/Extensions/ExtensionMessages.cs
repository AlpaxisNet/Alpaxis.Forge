using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using Alpaxis.Forge.Remote.Tools;

namespace Alpaxis.Forge.Remote;

/// <summary>The script a button of an extension was pressed in.</summary>
/// <param name="Kind">What kind of script it is: <c>weapons</c>, <c>classes</c>, <c>npcs</c> or <c>text</c>.</param>
/// <param name="Name">Its name.</param>
/// <param name="Title">The title of its editor.</param>
/// <param name="Text">Its text as it is in the editor.</param>
/// <param name="Selection">The part that is selected; empty when there is none.</param>
public sealed record ExtensionScript(string Kind, string Name, string Title, string Text, string Selection);

/// <summary>The lines that go to an extension and come from it, each a JSON object.</summary>
internal static class ExtensionMessages
{
	/// <summary>The first line an extension gets.</summary>
	public const string Start = "{\"type\":\"start\",\"protocol\":\"json-lines\"}";

	private const int Deepest = 32;
	private static readonly string[] Silent = ["ready", "status", "response"];
	private static long pressed;

	/// <summary>The lines that ask an extension to end.</summary>
	/// <param name="package">The extension.</param>
	public static IReadOnlyList<string> Stop(ExtensionPackage package) => package.HasEngine ? ["{\"id\":\"2\",\"method\":\"stop\"}", "{\"id\":\"3\",\"method\":\"shutdown\"}"] : ["{\"type\":\"stop\"}"];

	/// <summary>The line that tells the script engine what to run.</summary>
	/// <param name="package">The extension.</param>
	public static string StartEngine(ExtensionPackage package) => JsonText.Write(json =>
	{
		json.WriteStartObject();
		json.WriteString("id", "1");
		json.WriteString("method", "start");
		json.WriteStartObject("params");
		json.WriteString("extensionId", JsonText.Clean(package.Id));
		json.WriteString(package.FindsFiles ? "packageRoot" : "entry", JsonText.Clean(package.FindsFiles ? package.Folder : package.EntryPath));
		json.WriteEndObject();
		json.WriteEndObject();
	});

	/// <summary>The line that says a button was pressed.</summary>
	/// <param name="action">The button.</param>
	/// <param name="script">The script it was pressed in.</param>
	public static string Pressed(ExtensionAction action, ExtensionScript script) => JsonText.Write(json =>
	{
		json.WriteStartObject();
		json.WriteString("id", "window-action-" + Interlocked.Increment(ref pressed).ToString(CultureInfo.InvariantCulture));
		json.WriteString("method", "window/action");
		json.WriteStartObject("params");
		json.WriteString("action", JsonText.Clean(action.Id));
		json.WriteStartObject("context");
		json.WriteString("windowId", JsonText.Clean(script.Kind + ":" + script.Name));
		json.WriteString("kind", "script-editor");
		json.WriteString("title", JsonText.Clean(script.Title));
		json.WriteString("scriptType", script.Kind);
		json.WriteString("scriptName", JsonText.Clean(script.Name));
		json.WriteString("text", JsonText.Clean(script.Text));
		json.WriteString("selection", JsonText.Clean(script.Selection));
		json.WriteEndObject();
		json.WriteEndObject();
		json.WriteEndObject();
	});

	/// <summary>Whether a line says that the script engine is ready.</summary>
	/// <param name="line">The line.</param>
	public static bool IsReady(string line)
	{
		using var document = Parse(line);
		return document is not null && TypeOf(document.RootElement) == "ready";
	}

	/// <summary>What is shown of a line: the text a JSON object names, its values when it names none, or the line itself.</summary>
	/// <param name="line">The line.</param>
	/// <returns>The text; empty for a message that is not for the user.</returns>
	public static string Shown(string line)
	{
		using var document = Parse(line);
		if (document is null)
			return line;
		var root = document.RootElement;
		foreach (var name in new[] { "display", "text", "message" })
			if (Find(root, name, 0) is { } text)
				return text;
		return Silent.Contains(TypeOf(root)) ? "" : Values(root, 0) is { Length: > 0 } values ? values : line;
	}

	private static JsonDocument? Parse(string line)
	{
		if (!line.StartsWith('{'))
			return null;
		try
		{
			return JsonDocument.Parse(line);
		}
		catch (JsonException)
		{
			return null;
		}
	}

	private static string TypeOf(JsonElement root) => root.TryGetProperty("type", out var type) && type.ValueKind == JsonValueKind.String ? type.GetString()! : "";

	private static string? Find(JsonElement element, string name, int depth)
	{
		if (depth > Deepest)
			return null;
		if (element.ValueKind == JsonValueKind.Array)
			return element.EnumerateArray().Select(item => Find(item, name, depth + 1)).FirstOrDefault(found => found is not null);
		if (element.ValueKind != JsonValueKind.Object)
			return null;
		foreach (var part in element.EnumerateObject())
		{
			if (part.NameEquals(name) && part.Value.ValueKind == JsonValueKind.String && part.Value.GetString() is { Length: > 0 } text)
				return text;
			if (Find(part.Value, name, depth + 1) is { } inner)
				return inner;
		}
		return null;
	}

	private static string Values(JsonElement element, int depth) => string.Join(", ", element.EnumerateObject().Select(part => (part.Name, Text: part.Value.ValueKind switch
	{
		JsonValueKind.String => part.Value.GetString()!,
		JsonValueKind.Object when depth < 2 => "{" + Values(part.Value, depth + 1) + "}",
		_ => part.Value.GetRawText(),
	})).Where(part => part.Name != "" && part.Text != "").Select(part => part.Name + "=" + part.Text));
}
