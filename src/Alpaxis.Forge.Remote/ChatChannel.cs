using System.Collections.Generic;

namespace Alpaxis.Forge.Remote;

/// <summary>A channel of the network chat this account is in, or a private chat with someone.</summary>
/// <param name="name">The channel, or the other account.</param>
/// <param name="isPublic">Whether it is a channel, not a private chat.</param>
public sealed class ChatChannel(string name, bool isPublic)
{
	/// <summary>The name.</summary>
	public string Name => name;

	/// <summary>Whether it is a channel, not a private chat.</summary>
	public bool IsPublic => isPublic;

	/// <summary>The last lines, oldest first.</summary>
	public IReadOnlyList<OutputLine> Lines => Kept;

	/// <summary>How many lines came since it was last looked at.</summary>
	public int Unread { get; set; }

	internal List<OutputLine> Kept { get; } = [];

	/// <summary>Forgets the lines.</summary>
	public void Clear() => Kept.Clear();
}
