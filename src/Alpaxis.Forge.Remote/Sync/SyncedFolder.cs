namespace Alpaxis.Forge.Remote.Sync;

/// <summary>A folder of this computer that a server is synced to.</summary>
/// <param name="Server">The server, by the name of its folder.</param>
/// <param name="Place">The full path of the folder.</param>
public sealed record SyncedFolder(string Server, string Place)
{
	/// <summary>Whether it is the folder of a server.</summary>
	/// <param name="serverName">The server name.</param>
	/// <returns>True when the folder has its name.</returns>
	public bool IsOf(string serverName) => Server.Equals(SyncNames.FolderName(serverName), StringComparison.OrdinalIgnoreCase);

	/// <summary>Whether a file or folder lies in it.</summary>
	/// <param name="path">The full path.</param>
	/// <returns>True for the folder itself too.</returns>
	public bool Holds(string path)
	{
		string place = Place.Replace('\\', '/');
		return path.Length >= place.Length && path.Replace('\\', '/').StartsWith(place, StringComparison.OrdinalIgnoreCase) && (path.Length == place.Length || path[place.Length] is '/' or '\\');
	}

	/// <summary>Finds the folders of all servers that were synced with the settings of a user; reads only.</summary>
	/// <param name="userDirectory">The user folder.</param>
	/// <returns>The folders, by server name.</returns>
	public static IReadOnlyList<SyncedFolder> Find(string userDirectory)
	{
		string settings = Path.Combine(userDirectory, "sync");
		if (!Directory.Exists(settings)) return [];
		string? shared = RootOf(userDirectory, ReadText(Path.Combine(settings, "workspace.root")));
		var roots = Directory.EnumerateFiles(settings, "*.conf").ToDictionary(file => file, file => ReadText(file) is { } text && SyncSettingsFile.TryParse(text, out SyncSettings own, out _) ? RootOf(userDirectory, own.Workspace) ?? shared : null, StringComparer.OrdinalIgnoreCase);
		var found = new List<SyncedFolder>();
		foreach (string root in roots.Values.Append(shared).OfType<string>().Distinct(StringComparer.OrdinalIgnoreCase))
		{
			foreach (string place in Folders(root))
			{
				string name = Path.GetFileName(place);
				bool moved = roots.TryGetValue(SyncSettingsFile.PathFor(userDirectory, name), out string? own) && own is not null && !own.Equals(root, StringComparison.OrdinalIgnoreCase);
				if (!moved && Directory.Exists(Path.Combine(place, SyncNames.MetadataFolder))) found.Add(new SyncedFolder(name, place));
			}
		}

		return [.. found.OrderBy(folder => folder.Server, StringComparer.OrdinalIgnoreCase)];
	}

	private static string? RootOf(string userDirectory, string? workspace)
	{
		if (string.IsNullOrWhiteSpace(workspace)) return null;
		try
		{
			return Path.TrimEndingDirectorySeparator(Path.GetFullPath(Path.Combine(userDirectory, workspace.Trim())));
		}
		catch (Exception exception) when (exception is ArgumentException or NotSupportedException or PathTooLongException)
		{
			return null;
		}
	}

	private static string? ReadText(string path)
	{
		try
		{
			return File.Exists(path) ? File.ReadAllText(path) : null;
		}
		catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
		{
			return null;
		}
	}

	private static string[] Folders(string root)
	{
		try
		{
			return Directory.Exists(root) ? Directory.GetDirectories(root) : [];
		}
		catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
		{
			return [];
		}
	}
}
