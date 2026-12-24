using System;

namespace Alpaxis.Forge.Remote;

/// <summary>What a server said about an upload.</summary>
/// <param name="Accepted">Whether it took the file.</param>
/// <param name="Message">Its message.</param>
internal sealed record UploadAnswer(bool Accepted, string Message)
{
	private const string Refused = "Could not upload ";
	private const string FolderRefused = "Folder ";
	private const string NotInRights = " is not in your folder rights";
	private static readonly string[] Taken = ["Uploaded large file ", "Uploaded file "];

	/// <summary>Reads a message of the file browser; null when it is not about this upload.</summary>
	/// <param name="folder">The folder the file goes to, ending in a slash.</param>
	/// <param name="name">The bare file name.</param>
	/// <param name="text">The message.</param>
	public static UploadAnswer? Read(string folder, string name, string text)
	{
		var line = text.Trim();
		foreach (var start in Taken)
			if (line.StartsWith(start, StringComparison.Ordinal))
				return Same(line[start.Length..], name) ? new(true, line) : null;
		if (line.StartsWith(FolderRefused, StringComparison.Ordinal) && line.EndsWith(NotInRights, StringComparison.Ordinal))
			return Same(line[FolderRefused.Length..^NotInRights.Length].Trim('/'), folder.Trim('/')) ? new(false, line) : null;
		if (!line.StartsWith(Refused, StringComparison.Ordinal) || line.IndexOf(": ", StringComparison.Ordinal) is not (> 0 and var end))
			return null;
		var path = line[Refused.Length..end];
		return Same(path, folder + name) || Same(path, name) ? new(false, line) : null;
	}

	private static bool Same(string left, string right) => string.Equals(left, right, StringComparison.OrdinalIgnoreCase);
}
