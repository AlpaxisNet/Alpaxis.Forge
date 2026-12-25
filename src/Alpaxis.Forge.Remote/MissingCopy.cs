using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Enumeration;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Alpaxis.Forge.Protocol.Session;

namespace Alpaxis.Forge.Remote;

/// <summary>A file the scripts of a server name but the server does not have, with the files of this computer that have its name.</summary>
public sealed class MissingCopy
{
	/// <summary>The file as the server describes it.</summary>
	public required MissingFile File { get; init; }

	/// <summary>The files here with its name; the first one is used.</summary>
	public IReadOnlyList<string> Found { get; set; } = [];

	/// <summary>Why it cannot be uploaded, or what went wrong; empty when nothing did.</summary>
	public string Problem { get; set; } = "";

	/// <summary>Whether the problem was there before the first try, so that trying does not help.</summary>
	public bool Blocked { get; set; }

	/// <summary>Whether the user wants it uploaded.</summary>
	public bool Chosen { get; set; }

	/// <summary>Whether it is on the server now.</summary>
	public bool Done { get; set; }

	/// <summary>Whether it can be uploaded.</summary>
	public bool Ready => !Done && !Blocked && Found.Count > 0 && Place != "";

	/// <summary>Where it goes on the server; empty when the server has no folder for it.</summary>
	public string Place => File.Folder.Trim('/') is { Length: > 0 } folder && !folder.Split('/', '\\').Contains("..") && File.Name.IndexOfAny(['/', '\\']) < 0 ? folder + "/" + File.Name : "";

	/// <summary>Looks for the files in a folder and all folders in it; links to folders are not followed.</summary>
	/// <param name="root">The folder.</param>
	/// <param name="files">The files the server misses.</param>
	/// <param name="cancel">Stops the search.</param>
	/// <returns>The full paths by the name of the file, without regard to case.</returns>
	public static Task<ILookup<string, string>> SearchAsync(string root, IEnumerable<MissingFile> files, CancellationToken cancel) => Task.Run(() =>
	{
		var names = files.Select(file => file.Name).ToHashSet(StringComparer.OrdinalIgnoreCase).GetAlternateLookup<ReadOnlySpan<char>>();
		return new FileSystemEnumerable<string>(root, (ref entry) => entry.ToFullPath(), new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true, AttributesToSkip = 0 })
		{
			ShouldIncludePredicate = (ref entry) =>
			{
				cancel.ThrowIfCancellationRequested();
				return !entry.IsDirectory && names.Contains(entry.FileName);
			},
			ShouldRecursePredicate = (ref entry) => (entry.Attributes & FileAttributes.ReparsePoint) == 0,
		}.ToLookup(path => Path.GetFileName(path), StringComparer.OrdinalIgnoreCase);
	}, cancel);

	/// <summary>Puts files of one name in order: first those in a folder named after the kind, such as "heads", then those with the shortest path.</summary>
	/// <param name="kind">What the file is.</param>
	/// <param name="root">The folder that was searched.</param>
	/// <param name="paths">The files.</param>
	/// <returns>The files, the best one first.</returns>
	public static IReadOnlyList<string> Order(MissingFileKind kind, string root, IEnumerable<string> paths)
	{
		var folder = kind switch { MissingFileKind.Body => "bodies", MissingFileKind.Other => "", _ => kind.ToString().ToLowerInvariant() + "s" };
		return [.. paths.OrderByDescending(path => folder != "" && Path.GetRelativePath(root, path).Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)[..^1].Contains(folder, StringComparer.OrdinalIgnoreCase)).ThenBy(path => path.Length).ThenBy(path => path, StringComparer.Ordinal)];
	}
}
