using System;
using System.Globalization;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Alpaxis.Forge.Protocol.Session;
using Alpaxis.Forge.Remote.Tools;

namespace Alpaxis.Forge.Remote;

/// <summary>Copies of scripts and server texts as they were when they were opened and as they were sent last, in the folder Remote Control keeps its own in.</summary>
/// <param name="folder">The folder with the settings of Remote Control.</param>
public sealed class EditorCopies(string folder)
{
	private static readonly SemaphoreSlim Turn = new(1, 1);

	/// <summary>Where the copy of a script is.</summary>
	/// <param name="server">The server.</param>
	/// <param name="script">The script.</param>
	/// <param name="sent">Whether the script as it was sent last is meant, not as it was opened.</param>
	public string PathOf(string server, ServerScript script, bool sent)
	{
		ArgumentNullException.ThrowIfNull(script);
		return script.Kind switch
		{
			ScriptKind.Weapon => PathOf(server, "weapon", script.Name, sent),
			ScriptKind.Class => PathOf(server, "class", script.Name, sent),
			_ => PathOf(server, "npcscript", script.Name != "" ? "npc" + script.Name : script.Id.ToString(CultureInfo.InvariantCulture), sent),
		};
	}

	/// <summary>Where the copy of one of the <see cref="ServerTexts"/> is.</summary>
	/// <param name="server">The server.</param>
	/// <param name="text">The name of the text.</param>
	/// <param name="sent">Whether the text as it was sent last is meant, not as it was opened.</param>
	/// <returns>The file; empty for texts that can only be read.</returns>
	public string PathOf(string server, string text, bool sent) => text switch
	{
		ServerTexts.Options => PathOf(server, "serveroptions", "serveroptions", sent),
		ServerTexts.Flags => PathOf(server, "serverflags", "serverflags", sent),
		ServerTexts.Folders => PathOf(server, "folderconfig", "folderconfig", sent),
		_ => ServerTexts.NpcOf(text) is { } npc ? PathOf(server, "npcflags", npc.ToString(CultureInfo.InvariantCulture), sent) : "",
	};

	/// <summary>Where a copy is.</summary>
	/// <param name="server">The server.</param>
	/// <param name="kind">What the text is, such as "comments".</param>
	/// <param name="name">Whose text it is, such as an account.</param>
	/// <param name="sent">Whether the text as it was sent last is meant, not as it was opened.</param>
	public string PathOf(string server, string kind, string name, bool sent) => Path.Combine(folder, "cache", "backups", SafePath.EscapeFileName(server), sent ? "modified" : "original", kind, SafePath.EscapeFileName(name) + ".txt");

	/// <summary>Writes a copy and replaces the one before; copies are written in the order they are asked for.</summary>
	/// <param name="path">Where it goes.</param>
	/// <param name="text">The text.</param>
	public static async Task KeepAsync(string path, string text)
	{
		await Turn.WaitAsync().ConfigureAwait(false);
		var fresh = string.Create(CultureInfo.InvariantCulture, $"{path}.{Environment.ProcessId}.new");
		try
		{
			Directory.CreateDirectory(Path.GetDirectoryName(path)!);
			await File.WriteAllTextAsync(fresh, text).ConfigureAwait(false);
			File.Move(fresh, path, true);
		}
		catch (Exception failure) when (failure is IOException or UnauthorizedAccessException)
		{
			File.Delete(fresh);
			throw;
		}
		finally
		{
			Turn.Release();
		}
	}
}
