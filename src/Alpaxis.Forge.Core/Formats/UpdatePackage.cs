using System;
using System.Collections.Generic;
using System.Linq;
using Alpaxis.Forge.Text;

namespace Alpaxis.Forge.Formats;

/// <summary>A file of an update package.</summary>
/// <param name="Folder">Its folder on the server; empty for none.</param>
/// <param name="Name">Its name; empty for a game program whose package only names a version.</param>
/// <param name="Readable">Whether players can open it on their disk.</param>
/// <param name="Signature">The signature of the game program; null for any other file.</param>
/// <param name="License">The path of the license players get with it; empty for none.</param>
public sealed record PackageFile(string Folder, string Name, bool Readable = false, string? Signature = null, string License = "")
{
	/// <summary>The folder and the name.</summary>
	public string Path => Folder == "" ? Name : Folder + "/" + Name;

	/// <summary>Makes a file of a path.</summary>
	/// <param name="path">The path on the server.</param>
	/// <param name="readable">Whether players can open it on their disk.</param>
	/// <param name="signature">The signature of the game program; null for any other file.</param>
	/// <returns>The file.</returns>
	public static PackageFile At(string path, bool readable = false, string? signature = null)
	{
		path = path.Replace('\\', '/').Trim();
		var cut = path.LastIndexOf('/');
		return new PackageFile(path[..Math.Max(cut, 0)], path[(cut + 1)..].Trim(), readable, signature);
	}
}

/// <summary>Files a server offers to the clients of its players.</summary>
public sealed record UpdatePackage
{
	/// <summary>The mode readers assume.</summary>
	public const string Optional = "optional";

	/// <summary>The platform readers assume.</summary>
	public const string AnyPlatform = "any";

	/// <summary>What a package can be for a player.</summary>
	public static IReadOnlyList<string> Modes { get; } = [Optional, "required", "base"];

	private static readonly string[] Programs = [".exe", ".lexe", ".bat", ".com"];

	/// <summary>The name players see.</summary>
	public string Name { get; init; } = "";

	/// <summary>The version; clients fetch the files again when it is higher than theirs.</summary>
	public double Version { get; init; }

	/// <summary>Whether players choose it.</summary>
	public string Mode { get; init; } = Optional;

	/// <summary>The platform it is for.</summary>
	public string Platform { get; init; } = AnyPlatform;

	/// <summary>Whether the contents of files are compared instead of their times.</summary>
	public bool ByContents { get; init; }

	/// <summary>What it is, for players.</summary>
	public string Description { get; init; } = "";

	/// <summary>The files, in the order client and server number them.</summary>
	public IReadOnlyList<PackageFile> Files { get; init; } = [];

	/// <summary>The packages that belong to it.</summary>
	public IReadOnlyList<string> Includes { get; init; } = [];

	/// <summary>The accounts it is meant for; none for everyone.</summary>
	public IReadOnlyList<string> Accounts { get; init; } = [];

	/// <summary>The values for scripts.</summary>
	public IReadOnlyList<(string Key, string Value)> Flags { get; init; } = [];

	/// <summary>The elements of the file this program does not know; they are written back as they were.</summary>
	internal IReadOnlyList<ApxElement> Others { get; init; } = [];

	/// <summary>Whether players only get what differs from another state of the package with a higher version.</summary>
	/// <param name="other">The other state.</param>
	/// <returns>Whether files or how they are kept differ.</returns>
	public bool HasOtherFiles(UpdatePackage other) => !Files.SequenceEqual(other.Files);

	/// <summary>Adds files behind those of the same folder; a name that is in the package already is left out, because servers find files by name.</summary>
	/// <param name="files">The files.</param>
	/// <param name="added">How many were added.</param>
	/// <returns>The package with them.</returns>
	public UpdatePackage With(IEnumerable<PackageFile> files, out int added)
	{
		var known = Files.Select(file => file.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
		var fresh = files.Where(file => file.Name != "" && !FileTypes.IsPackage(file.Name) && known.Add(file.Name)).ToList();
		var result = Files.ToList();
		foreach (var group in fresh.GroupBy(file => file.Folder))
		{
			var last = result.FindLastIndex(file => file.Folder == group.Key && file.Signature is null);
			result.InsertRange(last < 0 ? result.Count : last + 1, last < 0 ? group : group.Select(file => file with { Readable = result[last].Readable, License = file.License == "" ? result[last].License : file.License }));
		}
		added = fresh.Count;
		return this with { Files = result };
	}

	/// <summary>Adds files, where the license files among them become the licenses of the files in and below their folders.</summary>
	/// <param name="files">The files.</param>
	/// <param name="added">How many were added.</param>
	/// <param name="licenses">How many license files are used.</param>
	/// <returns>The package with them.</returns>
	public UpdatePackage WithLicensed(IReadOnlyList<PackageFile> files, out int added, out int licenses)
	{
		var found = files.Where(file => PackageLicense.Is(file.Name)).Select(file => file.Path).ToList();
		PackageFile Licensed(PackageFile file) => file.License != "" || file.Signature is not null ? file : file with { License = PackageLicense.For(found, file.Folder) };
		var next = (this with { Files = [.. Files.Select(Licensed)] }).With(files.Where(file => !PackageLicense.Is(file.Name)).Select(Licensed), out added);
		var unused = files.Where(file => PackageLicense.Is(file.Name) && !next.Files.Any(other => other.License == file.Path)).ToList();
		licenses = found.Count - unused.Count;
		next = next.With(unused, out var plain);
		added += plain;
		return next;
	}

	/// <summary>Finds what does not work, without looking for the files.</summary>
	/// <param name="file">The name of the package file; empty when it has none yet.</param>
	/// <returns>A sentence for each.</returns>
	public List<string> Problems(string file)
	{
		var found = new List<string>();
		if (file != "" && !(GoPath.Ext(file) == FileTypes.Package && file[..^FileTypes.Package.Length] is { Length: > 0 } name && name.All(letter => char.IsAsciiLetterLower(letter) || char.IsAsciiDigit(letter) || letter is '_' or '-')))
			found.Add($"The file name {file} may only have lower-case letters, digits, _ and - before {FileTypes.Package}.");
		if (Name == "")
			found.Add("The package has no name.");
		if (Files.Count == 0 && Includes.Count == 0)
			found.Add("The package has no files.");
		if (!Modes.Contains(Mode))
			found.Add($"There is no mode {Mode}.");
		found.AddRange(Files.Where(entry => entry.Name != "").GroupBy(entry => entry.Name, StringComparer.OrdinalIgnoreCase).Where(same => same.Count() > 1).Select(same => $"{same.Key} is in the package more than once: {string.Join(", ", same.Select(entry => entry.Folder == "" ? "no folder" : entry.Folder))}. Servers find files by name."));
		foreach (var entry in Files.Where(entry => entry.Signature is null))
			if (Programs.Contains(GoPath.Ext(entry.Name).ToLowerInvariant()))
				found.Add($"{entry.Name} is a program, and clients refuse those.");
			else if (FileTypes.IsPackage(entry.Name))
				found.Add($"{entry.Name} is a package. It belongs to the included packages, not to the files.");
		found.AddRange(Files.Select(entry => entry.Folder).Distinct().Where(folder => !folder.All(letter => char.IsAsciiLetterOrDigit(letter) || letter is '_' or '-' or '/' or '%')).Select(folder => $"Clients refuse the folder {folder}: a folder may only have letters, digits, _ and -."));
		found.AddRange(Files.Select(entry => entry.License).Where(license => license != "").Distinct().Select(license => (Path: license, Problem: PackageLicense.PathProblem(license))).Where(license => license.Problem != "").Select(license => $"The license {license.Path} is refused. {license.Problem}"));
		if (Files.Count(entry => entry.Signature is not null) > 1)
			found.Add("The package has more than one game program.");
		found.AddRange(Includes.Where(include => !FileTypes.IsPackage(include)).Select(include => $"The included {include} is not a package."));
		return found;
	}
}
