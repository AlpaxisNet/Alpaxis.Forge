using System;
using System.Collections.Generic;
using Alpaxis.Forge.Protocol.Session;

namespace Alpaxis.Forge.Remote;

/// <summary>The private messages exchanged with someone since this account connected.</summary>
/// <param name="account">The other account.</param>
public sealed class Conversation(string account)
{
	/// <summary>The other account.</summary>
	public string Account => account;

	/// <summary>The player the messages go to; it changes when they come back under another number.</summary>
	public int PlayerId { get; internal set; }

	/// <summary>Their nickname; empty when it is not known.</summary>
	public string Nickname { get; internal set; } = "";

	/// <summary>The other server they are on; empty for this one.</summary>
	public string Server { get; internal set; } = "";

	/// <summary>Their nickname with the account, or the account alone when it is the same.</summary>
	public string Name => Nickname == "" || Nickname == account ? account : $"{Nickname} ({account})";

	/// <summary>The last lines, oldest first.</summary>
	public IReadOnlyList<OutputLine> Lines => Kept;

	/// <summary>How many messages came since it was last looked at.</summary>
	public int Unread { get; internal set; }

	/// <summary>The kind of the latest message.</summary>
	public PrivateMessageKind Kind { get; internal set; }

	/// <summary>When the latest message came.</summary>
	public DateTime Latest { get; internal set; }

	internal List<OutputLine> Kept { get; } = [];
}
