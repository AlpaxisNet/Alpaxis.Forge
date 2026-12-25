using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Alpaxis.Forge.Protocol.Session;

namespace Alpaxis.Forge.Remote;

public sealed partial class ServerConnection
{
	private const int KeptMessageLines = 500;
	private const int PropertyBase = 32;
	private readonly List<Conversation> _conversations = [];
	private string[] _statuses = [];
	private readonly MessageHistory _history;

	/// <summary>The private conversations, the one with the latest message last.</summary>
	public IReadOnlyList<Conversation> Conversations => _conversations;

	/// <summary>Tells whether the user is looking at a conversation, so that its messages need no alert.</summary>
	public Func<Conversation, bool> IsWatched { get; set; } = _ => false;

	/// <summary>Raised when a private message came.</summary>
	public event Action<Conversation>? Messaged;

	/// <summary>What the server calls the status of a player, such as "away"; empty when it has not named it.</summary>
	/// <param name="player">The player.</param>
	public string StatusOf(RcPlayer player)
	{
		var at = player.StatusIcon >= PropertyBase && player.StatusIcon - PropertyBase < _statuses.Length ? player.StatusIcon - PropertyBase : player.StatusIcon;
		return at >= 0 && at < _statuses.Length ? _statuses[at] switch { "rping" => "role-playing", var name => name.Replace(' ', '-') } : "";
	}

	/// <summary>The conversation with a player, an empty one when there was none.</summary>
	/// <param name="player">The player.</param>
	public Conversation TalkTo(RcPlayer player)
	{
		var talk = TalkTo(player.Account);
		(talk.PlayerId, talk.Nickname, talk.Server) = (player.Id, player.NicknameOnServer, player.ExternalServer);
		return talk;
	}

	/// <summary>Sends a message to the player of a conversation and adds it there. Throws <see cref="IOException"/> when it cannot be sent.</summary>
	/// <param name="talk">The conversation.</param>
	/// <param name="text">The message.</param>
	public async Task SendMessageAsync(Conversation talk, string text)
	{
		var there = _session.Players.Where(player => player.Account.Equals(talk.Account, StringComparison.OrdinalIgnoreCase)).ToList();
		if (!IsOpen)
			throw new IOException(Name + " is not connected.");
		if ((there.Find(player => player.Id == talk.PlayerId) ?? there.FirstOrDefault()) is { } found)
			TalkTo(found);
		else if (talk.Server == "" || _session.Players.Any(player => player.Id == talk.PlayerId))
			throw new IOException(talk.Name + " is not online.");
		if (!await _session.SendPrivateMessageAsync(talk.PlayerId, text).ConfigureAwait(true))
			throw new IOException(_session.LastError is { Length: > 0 } error ? error : "The message was not sent.");
		Keep(talk, _account, text, true);
		Changed?.Invoke();
	}

	/// <summary>Notes that the user has seen a conversation.</summary>
	/// <param name="talk">The conversation.</param>
	public void MarkRead(Conversation talk)
	{
		if (talk.Unread == 0)
			return;
		talk.Unread = 0;
		Changed?.Invoke();
	}

	/// <summary>Reads all messages that were kept with an account, those of earlier days included; empty when there are none.</summary>
	/// <param name="account">The other account.</param>
	public Task<string> ReadHistoryAsync(string account) => _history.ReadAsync(account);

	/// <summary>Goes on with the conversations of an earlier connection to the same server.</summary>
	/// <param name="earlier">That connection.</param>
	public void Continue(ServerConnection earlier)
	{
		foreach (var talk in earlier._conversations.AsEnumerable().Reverse())
		{
			var at = _conversations.FindIndex(known => known.Account.Equals(talk.Account, StringComparison.OrdinalIgnoreCase));
			if (at < 0)
			{
				_conversations.Insert(0, talk);
				continue;
			}
			var now = _conversations[at];
			talk.Kept.AddRange(now.Kept);
			talk.Unread += now.Unread;
			(talk.PlayerId, talk.Nickname, talk.Server, talk.Kind, talk.Latest) = (now.PlayerId, now.Nickname, now.Server, now.Kind, now.Latest);
			_conversations[at] = talk;
		}
	}

	/// <summary>The conversation with an account, an empty one when there was none.</summary>
	/// <param name="account">The other account.</param>
	public Conversation TalkTo(string account)
	{
		var talk = _conversations.Find(known => known.Account.Equals(account, StringComparison.OrdinalIgnoreCase));
		if (talk is null)
			_conversations.Add(talk = new Conversation(account));
		return talk;
	}

	private void Receive(PrivateMessageEventArgs e)
	{
		if (e.Kind == PrivateMessageKind.Mass && _options.On("nomassmessages"))
			return;
		var what = e.Kind == PrivateMessageKind.Normal ? "message" : e.Kind.ToString().ToLowerInvariant() + " message";
		if (e.Account == "")
		{
			Add(OutputSource.Message, (_options.On("newpmalerts") ? "#ALERT New " + what + " from the server\n" : "The server: ") + e.Text);
			return;
		}
		var talk = _session.Players.FirstOrDefault(player => player.Id == e.PlayerId) is { } sender ? TalkTo(sender) : TalkTo(e.Account);
		(talk.PlayerId, talk.Kind) = (e.PlayerId, e.Kind);
		_conversations.Remove(talk);
		_conversations.Add(talk);
		Keep(talk, talk.Nickname == "" ? talk.Account : talk.Nickname, e.Text, false);
		if (!IsWatched(talk))
		{
			talk.Unread++;
			if (_options.On("newpmalerts"))
				Add(OutputSource.Message, "#ALERT New " + what + " from " + talk.Name);
			else if (_options.On("notificationsounds"))
				Alerted?.Invoke();
		}
		Messaged?.Invoke(talk);
		Changed?.Invoke();
	}

	/// <summary>Adds a message to a conversation and to the file of that account.</summary>
	private void Keep(Conversation talk, string sender, string text, bool own)
	{
		talk.Latest = DateTime.Now;
		_ = _history.Append(talk.Account, sender, text, talk.Latest);
		var lines = MessageText.Show(text, _options.On("nohtmlinpms"), _options.On("nohtmlimages")).Split('\n');
		for (var index = 0; index < lines.Length; index++)
			talk.Kept.Add(new OutputLine(talk.Latest, own ? OutputSource.Own : OutputSource.Talk, index == 0 ? sender + ": " + lines[0] : lines[index]) { Named = index == 0 ? sender.Length + 1 : 0 });
		if (talk.Kept.Count > KeptMessageLines)
			talk.Kept.RemoveRange(0, talk.Kept.Count - KeptMessageLines);
	}
}
