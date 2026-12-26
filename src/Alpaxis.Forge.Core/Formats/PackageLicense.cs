using System;
using System.Collections.Generic;
using System.Linq;
using Alpaxis.Forge.Text;

namespace Alpaxis.Forge.Formats;

/// <summary>The rules for license files that update packages hand out with their files.</summary>
public static class PackageLicense
{
	/// <summary>The size a license may have in bytes.</summary>
	public const int MaxSize = 256 * 1024;

	private const int MaxPath = 200;

	/// <summary>The names found by themselves in a folder; the first one counts.</summary>
	private static readonly string[] Names = ["LICENSE", "LICENSE.txt", "LICENSE.md", "COPYING", "COPYING.txt"];

	/// <summary>Whether a file is taken as the license of its folder.</summary>
	/// <param name="name">Its name.</param>
	/// <returns>Whether it is.</returns>
	public static bool Is(string name) => Names.Contains(name, StringComparer.OrdinalIgnoreCase);

	/// <summary>Finds the license for a folder: the one in it, or in the nearest folder above.</summary>
	/// <param name="licenses">The paths of the license files.</param>
	/// <param name="folder">The folder.</param>
	/// <returns>The path; empty when there is none.</returns>
	public static string For(IReadOnlyCollection<string> licenses, string folder) => licenses.Where(path => FolderOf(path) is var place && (place == "" || (folder + "/").StartsWith(place + "/", StringComparison.OrdinalIgnoreCase)))
		.OrderByDescending(path => FolderOf(path).Length).ThenBy(path => Array.FindIndex(Names, name => name.Equals(GoPath.Base(path), StringComparison.OrdinalIgnoreCase))).FirstOrDefault("");

	/// <summary>Tells what clients and servers refuse about the path of a license.</summary>
	/// <param name="path">The path on the server.</param>
	/// <returns>A sentence; empty when it is fine.</returns>
	public static string PathProblem(string path)
	{
		var name = path[(path.LastIndexOf('/') + 1)..];
		return !path.StartsWith("levels/", StringComparison.Ordinal) ? "The path of a license begins with levels/."
			: path.Length > MaxPath ? $"The path of a license may have {MaxPath} characters."
			: path.Any(letter => letter is < ' ' or > '~' or '\\' or ':' or '*' or '?' or '"' or '<' or '>' or '|') ? "The path of a license may only have plain letters, digits and signs, without \\ : * ? \" < > |."
			: path.Split('/').Any(part => part == "" || part[0] == ' ' || part[^1] is ' ' or '.') ? "No folder or name in the path of a license may be empty, begin with a blank or end with a blank or a dot."
			: !(GoPath.Ext(name).ToLowerInvariant() is ".txt" or ".md" || name.ToUpperInvariant() is "LICENSE" or "COPYING") ? "A license is a .txt or .md file, or is named LICENSE or COPYING." : "";
	}

	/// <summary>Tells why servers do not send a license.</summary>
	/// <param name="data">What the file holds.</param>
	/// <returns>The reason, to follow its name; empty when it is fine.</returns>
	public static string ContentProblem(ReadOnlySpan<byte> data)
	{
		if (data.IsEmpty)
			return "is empty";
		if (data.Length > MaxSize)
			return "is larger than 256 KB";
		return data.Contains((byte)0) || !System.Text.Unicode.Utf8.IsValid(data) ? "is not plain UTF-8 text" : "";
	}

	private static string FolderOf(string path) => path[..Math.Max(path.LastIndexOf('/'), 0)];
}
