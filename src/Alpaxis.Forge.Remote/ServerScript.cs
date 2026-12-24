using System;
using Alpaxis.Forge.Protocol.Session;

namespace Alpaxis.Forge.Remote;

/// <summary>A script on a server.</summary>
/// <param name="Kind">Weapon, class or NPC.</param>
/// <param name="Name">Its name.</param>
/// <param name="Id">The id of an NPC; 0 for the others.</param>
public sealed record ServerScript(ScriptKind Kind, string Name, int Id = 0);

/// <summary>What a script held when it was read.</summary>
/// <param name="Text">The code, with \n line ends.</param>
/// <param name="Image">The picture of a weapon.</param>
public sealed record ServerScriptText(string Text, string Image)
{
	/// <summary>Whether the code is the same but for line ends and blank lines at the end.</summary>
	/// <param name="text">The other code.</param>
	public bool Same(string text) => string.Equals(Plain(Text), Plain(text), StringComparison.Ordinal);

	private static string Plain(string text) => text.Replace("\r\n", "\n", StringComparison.Ordinal).TrimEnd();
}
