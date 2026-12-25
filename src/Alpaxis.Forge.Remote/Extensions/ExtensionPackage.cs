using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using Alpaxis.Forge.Remote.Tools;

namespace Alpaxis.Forge.Remote;

/// <summary>A button an extension adds to the script editor.</summary>
/// <param name="Id">What the extension knows it by.</param>
/// <param name="Label">Its text.</param>
/// <param name="Below">Whether it is under the script instead of above it.</param>
/// <param name="Picture">The path of its picture; empty when it has none that can be shown.</param>
public sealed record ExtensionAction(string Id, string Label, bool Below, string Picture);

/// <summary>An installed extension, as the file in its folder describes it.</summary>
public sealed record ExtensionPackage
{
	private const string ScriptEditor = "script-editor";
	private const int LargestFile = 1024 * 1024;
	private static readonly string[] FileNames = ["extension.json", "extension.ini", "manifest.ini"];
	private static readonly JsonDocumentOptions Lenient = new() { AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip };

	/// <summary>Its folder.</summary>
	public required string Folder { get; init; }

	/// <summary>The name it is known by, which no other extension has.</summary>
	public string Id { get; init; } = "";

	/// <summary>The name that is shown.</summary>
	public string Name { get; init; } = "";

	/// <summary>Its version.</summary>
	public string Version { get; init; } = "";

	/// <summary>Who made it.</summary>
	public string Publisher { get; init; } = "";

	/// <summary>The program that runs the entry; empty when the entry is a program itself.</summary>
	public string Runtime { get; init; } = "";

	/// <summary>The file that is run, as it was written.</summary>
	public string Entry { get; init; } = "";

	/// <summary>The full path of that file; empty when the runtime finds its files itself.</summary>
	public string EntryPath { get; init; } = "";

	/// <summary>Whether the runtime finds its files itself.</summary>
	public bool FindsFiles { get; init; }

	/// <summary>The version of the messages it understands.</summary>
	public int Api { get; init; } = 1;

	/// <summary>What it says it needs.</summary>
	public IReadOnlyList<string> Needs { get; init; } = [];

	/// <summary>Whether it asks for a tab for its output.</summary>
	public bool WantsTab { get; init; }

	/// <summary>Its buttons.</summary>
	public IReadOnlyList<ExtensionAction> Actions { get; init; } = [];

	/// <summary>Why it cannot be used; empty when it can.</summary>
	public string Problem { get; init; } = "";

	/// <summary>Whether it is a library that only runs inside Remote Control.</summary>
	public bool IsLibrary => Runtime == "dotnet-plugin";

	/// <summary>Whether it is run by the script engine that lies in its folder.</summary>
	internal bool HasEngine => Runtime == "gs2engine-stdio";

	/// <summary>Finds the extensions in several folders, sorted by name; one of a later folder replaces that of an earlier one.</summary>
	/// <param name="roots">The folders, each with one folder per extension.</param>
	public static IReadOnlyList<ExtensionPackage> Find(IEnumerable<string> roots)
	{
		var found = new Dictionary<string, ExtensionPackage>(StringComparer.Ordinal);
		foreach (var folder in roots.Where(Directory.Exists).SelectMany(Directory.EnumerateDirectories))
			if (FileNames.Select(name => Path.Combine(folder, name)).FirstOrDefault(File.Exists) is { } file && Read(file) is var package)
				found[package.Id] = package;
		return [.. found.Values.OrderBy(package => package.Name, StringComparer.OrdinalIgnoreCase).ThenBy(package => package.Id, StringComparer.Ordinal)];
	}

	/// <summary>Reads the file that describes an extension; one that is wrong gives an extension with a problem.</summary>
	/// <param name="path">The file.</param>
	public static ExtensionPackage Read(string path)
	{
		var empty = new ExtensionPackage { Folder = Path.GetDirectoryName(Path.GetFullPath(path))! };
		try
		{
			if (new FileInfo(path).Length > LargestFile)
				return Refused(empty, "Its description is larger than 1 MB");
			var text = File.ReadAllText(path);
			return Checked(Path.GetExtension(path).Equals(".json", StringComparison.OrdinalIgnoreCase) ? FromJson(empty, text) : FromLines(empty, text));
		}
		catch (JsonException failure)
		{
			return Refused(empty, "Its description is no valid JSON: " + failure.Message);
		}
		catch (Exception failure) when (failure is IOException or UnauthorizedAccessException)
		{
			return Refused(empty, "Its description cannot be read: " + failure.Message);
		}
	}

	private static ExtensionPackage FromJson(ExtensionPackage package, string text)
	{
		using var document = JsonDocument.Parse(text, Lenient);
		var root = document.RootElement;
		if (root.ValueKind != JsonValueKind.Object)
			return package with { Problem = "Its description is no JSON object" };
		static string Text(JsonElement from, string name) => from.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString()!.Trim() : "";
		static IEnumerable<JsonElement> Items(JsonElement from, string name) => from.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Array ? value.EnumerateArray() : [];
		IReadOnlyList<string> Texts(string name) => [.. Items(root, name).Where(item => item.ValueKind == JsonValueKind.String).Select(item => item.GetString()!).Where(item => item != "")];
		return Described(package, name => Text(root, name), Texts, [.. Items(root, "windowActions").Where(item => item.ValueKind == JsonValueKind.Object)
			.Select(item => (Text(item, "kind"), Text(item, "id"), Text(item, "label"), Text(item, "placement") == "bottom", Text(item, "icon")))]) with
		{
			Api = root.TryGetProperty("api", out var api) && api.ValueKind == JsonValueKind.Number && api.TryGetInt32(out var number) ? number : 1,
			FindsFiles = (root.TryGetProperty("autoDiscover", out var finds) && finds.ValueKind == JsonValueKind.True) || FindsBy(Text(root, "mode")) || FindsBy(Text(root, "entryMode")),
		};
	}

	private static ExtensionPackage FromLines(ExtensionPackage package, string text)
	{
		var values = new Dictionary<string, string>(StringComparer.Ordinal);
		foreach (var line in text.Split('\n').Select(line => line.Trim()).Where(line => line != "" && line[0] is not ('#' or ';')))
			if (line.IndexOf('=', StringComparison.Ordinal) is >= 0 and var at)
				values[line[..at].Trim()] = line[(at + 1)..].Trim();
		string Text(string name) => values.GetValueOrDefault(name, "");
		IReadOnlyList<string> Texts(string name) => Text(name).Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
		return Described(package, Text, Texts, [.. Texts("windowActions").Select(action => action.Split(':', 3, StringSplitOptions.TrimEntries))
			.Select(parts => parts.Length == 1 ? ("", parts[0], "", false, "") : (parts[0], parts[1], parts.Length > 2 ? parts[2] : "", false, ""))]) with
		{
			FindsFiles = Text("autoDiscover") is "1" or "true" || FindsBy(Text("mode")) || FindsBy(Text("entryMode")),
		};
	}

	private static bool FindsBy(string mode) => mode is "auto" or "discover";

	private static ExtensionPackage Described(ExtensionPackage package, Func<string, string> text, Func<string, IReadOnlyList<string>> texts, IEnumerable<(string Kind, string Id, string Label, bool Below, string Picture)> actions) => package with
	{
		Id = text("id"),
		Name = text("name"),
		Version = text("version"),
		Publisher = text("publisher"),
		Runtime = text("runtime"),
		Entry = text("entry"),
		Needs = texts("capabilities") is { Count: > 0 } needs ? needs : texts("requestedCapabilities"),
		WantsTab = texts("ui").Concat(texts("uiContributions")).Contains("output-tab"),
		Actions = [.. actions.Where(action => action.Id != "" && action.Kind is "" or ScriptEditor)
			.Select(action => new ExtensionAction(action.Id, action.Label == "" ? action.Id : action.Label, action.Below, PictureOf(package.Folder, action.Picture)))],
	};

	/// <summary>Finds a picture in the folder of an extension or in its folder <c>images</c>; empty when it is not there or lies elsewhere.</summary>
	private static string PictureOf(string folder, string named)
	{
		if (named == "" || named.StartsWith("gtk:", StringComparison.Ordinal))
			return "";
		var name = named.StartsWith("file:", StringComparison.Ordinal) ? named[5..] : named;
		foreach (var place in new[] { folder, Path.Combine(folder, "images") })
			if (SafePath.TryCombine(place, name, out var path, out _) && File.Exists(path))
				return path;
		return "";
	}

	private static ExtensionPackage Checked(ExtensionPackage package)
	{
		if (package.Problem != "")
			return Refused(package, package.Problem);
		var missing = new[] { ("id", package.Id), ("name", package.Name), ("version", package.Version), ("entry", package.FindsFiles ? "-" : package.Entry) }.Where(part => part.Item2 == "").Select(part => part.Item1).ToList();
		if (missing.Count > 0)
			return Refused(package, "Its description has no " + string.Join(", ", missing));
		if (package.Id.Any(char.IsWhiteSpace))
			return Refused(package, "Its id has a space in it");
		if (package.FindsFiles && package.Runtime == "")
			return Refused(package, "Its description has no runtime");
		if (package.Entry == "")
			return package;
		return SafePath.TryCombine(package.Folder, package.Entry, out var entry, out var reason) ? package with { EntryPath = entry } : Refused(package, "Its entry is not in its folder: " + reason);
	}

	private static ExtensionPackage Refused(ExtensionPackage package, string problem)
	{
		var id = package.Id == "" ? Path.GetFileName(package.Folder) : package.Id;
		return package with { Problem = problem, Id = id, Name = package.Name == "" ? id : package.Name, EntryPath = "" };
	}
}
