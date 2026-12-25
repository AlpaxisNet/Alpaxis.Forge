using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Alpaxis.Forge.Protocol.Session;
using Alpaxis.Forge.Protocol.Wire;

namespace Alpaxis.Forge.Remote;

public sealed partial class ServerConnection
{
	private readonly Dictionary<string, IReadOnlyList<RcPlayer>> _elsewhere = new(StringComparer.OrdinalIgnoreCase);
	private readonly HashSet<string> _followed = new(StringComparer.OrdinalIgnoreCase);

	/// <summary>How this account is shown to others: 0 online, 1 away, 2 offline.</summary>
	public int Status { get; private set; }

	/// <summary>The guilds the server told about.</summary>
	public IReadOnlyList<string> Guilds => [.. _session.PmGuilds.Order(StringComparer.OrdinalIgnoreCase)];

	/// <summary>The other servers whose players can get messages.</summary>
	public IReadOnlyList<string> OtherServers => [.. _session.PmServers.Union(_followed, StringComparer.OrdinalIgnoreCase).Order(StringComparer.OrdinalIgnoreCase)];

	/// <summary>Whether the players of another server are listed.</summary>
	/// <param name="server">The name of the server.</param>
	public bool Follows(string server) => _followed.Contains(server);

	/// <summary>The players of another server, once they were asked for.</summary>
	/// <param name="server">The name of the server.</param>
	public IReadOnlyList<RcPlayer> PlayersOn(string server)
	{
		var here = _session.Players.Where(player => !player.IsChannel && player.ExternalServer.Equals(server, StringComparison.OrdinalIgnoreCase)).ToList();
		return [.. here.Concat((_elsewhere.GetValueOrDefault(server) ?? []).Where(player => here.TrueForAll(known => known.Id != player.Id)))];
	}

	/// <summary>The player of a conversation, here or on their own server; null when they are listed nowhere.</summary>
	/// <param name="talk">The conversation.</param>
	public RcPlayer? PlayerOf(Conversation talk)
	{
		ArgumentNullException.ThrowIfNull(talk);
		bool Same(RcPlayer player) => player.Account.Equals(talk.Account, StringComparison.OrdinalIgnoreCase);
		return _session.Players.FirstOrDefault(Same) ?? (talk.Server == "" ? null : PlayersOn(talk.Server).FirstOrDefault(Same));
	}

	/// <summary>Starts or stops listing the players of another server.</summary>
	/// <param name="server">The name of the server.</param>
	/// <param name="on">Whether to list them.</param>
	public async Task FollowAsync(string server, bool on)
	{
		if (!IsOpen)
			throw new IOException(Name + " is not connected.");
		if (on)
			_followed.Add(server);
		else
		{
			_followed.Remove(server);
			_elsewhere.Remove(server);
		}
		Changed?.Invoke();
		await (on ? _session.RequestPmServerPlayersAsync(server) : _session.UnmapPmServerAsync(server)).ConfigureAwait(true);
	}

	/// <summary>Asks for the guilds, the other servers and the players that are listed there.</summary>
	public async Task RefreshPlayersAsync()
	{
		if (!IsOpen)
			throw new IOException(Name + " is not connected.");
		await _session.RequestPmServerListAsync().ConfigureAwait(true);
		await _session.RequestPmGuildListAsync().ConfigureAwait(true);
		foreach (var server in _followed.ToList())
			await _session.RequestPmServerPlayersAsync(server).ConfigureAwait(true);
	}

	/// <summary>Changes how this account is shown to others.</summary>
	/// <param name="status">0 online, 1 away, 2 offline.</param>
	public Task SetStatusAsync(int status)
	{
		Status = status;
		return SendStatusAsync();
	}

	private Task SendStatusAsync() => _session.SendRawPacketAsync((int)ClientPacketId.PlayerProps, new[] { (byte)'U', (byte)(PropertyBase + (_away && Status == 0 ? 1 : Status)) });

	/// <summary>Reads the players of another server: a line each with number, account, nickname and level.</summary>
	private void Receive(PmServerPlayersEventArgs e)
	{
		if (e.Server == "")
			return;
		var players = new List<RcPlayer>();
		foreach (var line in e.Players.ReplaceLineEndings("\n").Split('\n').Where(line => line != ""))
		{
			var fields = line.Split('\t');
			string Of(int index) => index < fields.Length ? fields[index] : "";
			var numbered = int.TryParse(fields[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out var id);
			var name = !numbered ? line : Of(2) == "" ? Of(1) : Of(2);
			players.Add(new RcPlayer(id, Of(1), name + " (on " + e.Server + ")", Of(3), PlayerListCategory.External, 0, "", ReadOnlyDictionary<int, string>.Empty));
		}
		_elsewhere[e.Server] = players;
		Changed?.Invoke();
	}
}
