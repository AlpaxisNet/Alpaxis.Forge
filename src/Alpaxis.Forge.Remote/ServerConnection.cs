using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Alpaxis.Forge.Protocol.ListServer;
using Alpaxis.Forge.Protocol.Session;
using Alpaxis.Forge.Remote.Intelligence;
using Alpaxis.Forge.Remote.Tools;

namespace Alpaxis.Forge.Remote;

/// <summary>A game server the user is signed in to: its files, scripts, players and messages. Events come on the context it was made for.</summary>
public sealed class ServerConnection : IDisposable
{
	private const int KeptLines = 5000;
	private static readonly TimeSpan Answer = TimeSpan.FromSeconds(30);

	private readonly RcSession _session;
	private readonly List<OutputLine> _output = [];
	private readonly List<ChatChannel> _channels = [];
	private readonly string _account;
	private readonly SemaphoreSlim _scripts = new(1, 1);
	private readonly CancellationTokenSource _closing = new();
	private volatile bool _scriptsOff;

	private ServerConnection(string name, string account, RcSession session)
	{
		Name = name;
		_account = account;
		_session = session;
		Files = new ServerStorage(session, session.FileBrowser);
		Names = new SessionGameNames(() => session);
		Tools = new McpSessionTarget(name, session, new McpSessionJournal());
		Tools.Journal.Attach(session);
		Classes = new ServerClassIndex(() => session, OpenScripts, () => DateTime.UtcNow, ServerClassIndexOptions.Default);
		session.RcChatReceived += (_, e) => Add(OutputSource.Rc, e.Text);
		session.NcChatReceived += (_, e) => Add(OutputSource.Nc, e.Text);
		session.AdminMessageReceived += (_, e) => Add(OutputSource.Message, e.Text);
		session.PrivateMessageReceived += (_, e) => Add(OutputSource.Message, e.Text);
		session.IrcMessageReceived += (_, e) => Hear(e.Channel, e.Line);
		session.ChannelsChanged += (_, _) => Changed?.Invoke();
		session.FileBrowserMessageReceived += (_, e) =>
		{
			if (!e.Text.StartsWith("Folder changed to ", StringComparison.Ordinal) && !(BackingUp && e.Text.StartsWith("Downloaded file ", StringComparison.Ordinal)))
				Add(OutputSource.Files, e.Text);
		};
		session.NcConnected += (_, _) =>
		{
			Add(OutputSource.Studio, "Connected to the scripts of " + name);
			_ = session.RequestWeaponListAsync();
		};
		session.NcDisconnected += (_, e) => Add(OutputSource.Studio, "The scripts are disconnected: " + e.Reason);
		session.Disconnected += (_, e) =>
		{
			Add(OutputSource.Studio, "Disconnected: " + e.Reason);
			Ended?.Invoke(e.Reason);
		};
		session.WeaponListReceived += (_, _) => Changed?.Invoke();
		session.ClassAdded += (_, _) => Changed?.Invoke();
		session.ClassDeleted += (_, _) => Changed?.Invoke();
		session.NpcAdded += (_, _) => Changed?.Invoke();
		session.NpcDeleted += (_, _) => Changed?.Invoke();
		session.PlayerJoined += (_, _) => Changed?.Invoke();
		session.PlayerUpdated += (_, _) => Changed?.Invoke();
		session.PlayerLeft += (_, _) => Changed?.Invoke();
	}

	/// <summary>The server's name.</summary>
	public string Name { get; }

	/// <summary>Whether the files are being backed up; the many downloads are then not reported one by one.</summary>
	public bool BackingUp { get; set; }

	/// <summary>Its files.</summary>
	public ServerStorage Files { get; }

	/// <summary>Whether it is still connected.</summary>
	public bool IsOpen => _session.IsAuthenticated;

	/// <summary>Whether weapons, classes and NPCs can be read and saved.</summary>
	public bool HasScripts => _session.IsNcAuthenticated;

	/// <summary>Whether the server has named an NPC server, which holds the scripts.</summary>
	public bool NamesScripts => _session.HasNcServer;

	/// <summary>The last messages, oldest first.</summary>
	public IReadOnlyList<OutputLine> Output => _output;

	/// <summary>The channels this account is in and its private chats, in the order they were opened.</summary>
	public IReadOnlyList<ChatChannel> Channels => _channels;

	/// <summary>The channels the server names, with how many are in each.</summary>
	public IReadOnlyList<RcChannel> NamedChannels => [.. _session.Channels.OrderBy(channel => channel.Name, StringComparer.OrdinalIgnoreCase)];

	/// <summary>The weapons, classes and NPCs of a kind, by name.</summary>
	/// <param name="kind">The kind.</param>
	public IReadOnlyList<ServerScript> Scripts(ScriptKind kind) =>
	[
		.. (kind switch
		{
			ScriptKind.Weapon => _session.Weapons.Select(weapon => new ServerScript(kind, weapon.Name)),
			ScriptKind.Class => _session.Classes.Select(item => new ServerScript(kind, item.Name)),
			_ => _session.Npcs.Select(npc => new ServerScript(kind, npc.Name, npc.Id)),
		}).OrderBy(script => script.Name, StringComparer.OrdinalIgnoreCase).ThenBy(script => script.Id),
	];

	/// <summary>The players on this server, by name.</summary>
	public IReadOnlyList<RcPlayer> Players => [.. _session.Players.Where(player => !player.IsExternal && !player.IsChannel && !player.IsNpcServer).OrderBy(player => player.Account, StringComparer.OrdinalIgnoreCase)];

	/// <summary>The scripts open in the editor, as they are being edited.</summary>
	internal OpenScriptRegistry OpenScripts { get; } = new();

	/// <summary>What the scripts of the server offer to a script that refers to them.</summary>
	internal ServerClassIndex Classes { get; }

	/// <summary>The names of the players, scripts and levels of the server.</summary>
	internal SessionGameNames Names { get; }

	/// <summary>Raised when a list or the output changed.</summary>
	public event Action? Changed;

	/// <summary>Raised once when the connection ended, with the reason.</summary>
	public event Action<string>? Ended;

	/// <summary>Signs in at the list server and returns its servers. Throws <see cref="IOException"/> when that fails.</summary>
	/// <param name="host">The list server.</param>
	/// <param name="port">Its port.</param>
	/// <param name="account">The account.</param>
	/// <param name="password">The password.</param>
	/// <param name="staffOnly">Whether only the servers the account is staff on are returned.</param>
	/// <param name="cancel">Ends the wait.</param>
	public static async Task<IReadOnlyList<ServerInfo>> SignInAsync(string host, int port, string account, string password, bool staffOnly, CancellationToken cancel = default)
	{
		var result = await ListServerClient.LoginAsync(host, port, account, password, null, cancel, staffOnly).ConfigureAwait(false);
		return result.Success ? result.Servers : throw new IOException(result.Error ?? "The sign-in failed.");
	}

	/// <summary>Connects to a server. Throws <see cref="IOException"/> when that fails.</summary>
	/// <param name="server">The server.</param>
	/// <param name="account">The account.</param>
	/// <param name="password">The password.</param>
	/// <param name="context">The context events come on; null for one of its own.</param>
	/// <param name="cancel">Ends the wait.</param>
	public static async Task<ServerConnection> ConnectAsync(ServerInfo server, string account, string password, SynchronizationContext? context, CancellationToken cancel = default)
	{
		var connection = new ServerConnection(server.DisplayName, account, new RcSession(new RcSessionOptions { Account = account, Password = password, SynchronizationContext = context }));
		try
		{
			var result = await connection._session.ConnectAsync(server, cancel).ConfigureAwait(false);
			if (!result.Success)
				throw new IOException(result.Error ?? "The server refused the connection.");
		}
		catch
		{
			connection.Dispose();
			throw;
		}
		_ = connection._session.IrcLoginAsync();
		_ = connection.KeepScriptsConnectedAsync(connection._closing.Token);
		return connection;
	}

	/// <summary>Reads a script. Throws <see cref="IOException"/> when the server does not send it.</summary>
	/// <param name="script">The script.</param>
	/// <param name="cancel">Ends the wait.</param>
	public async Task<ServerScriptText> ReadScriptAsync(ServerScript script, CancellationToken cancel = default)
	{
		await _scripts.WaitAsync(cancel).ConfigureAwait(false);
		try
		{
			return await FetchAsync(script, cancel).ConfigureAwait(false);
		}
		finally
		{
			_scripts.Release();
		}
	}

	/// <summary>
	///     Saves a script and returns what the server then holds. Throws <see cref="ServerFileChangedException"/> when someone else changed
	///     it after it was read, and <see cref="IOException"/> when the server did not keep it.
	/// </summary>
	/// <param name="script">The script.</param>
	/// <param name="opened">What it held when it was read.</param>
	/// <param name="text">The new code.</param>
	/// <param name="overwrite">Whether a change by someone else is replaced.</param>
	/// <param name="cancel">Ends the wait.</param>
	public async Task<ServerScriptText> WriteScriptAsync(ServerScript script, ServerScriptText opened, string text, bool overwrite, CancellationToken cancel = default)
	{
		await _scripts.WaitAsync(cancel).ConfigureAwait(false);
		try
		{
			var current = await FetchAsync(script, cancel).ConfigureAwait(false);
			if (!overwrite && !current.Same(opened.Text))
				throw new ServerFileChangedException(script.Name, false);
			var sent = await (script.Kind switch
			{
				ScriptKind.Weapon => _session.UpdateWeaponAsync(script.Name, current.Image, text),
				ScriptKind.Class => _session.UpdateClassAsync(script.Name, text),
				_ => _session.UpdateNpcScriptAsync(script.Id, text),
			}).ConfigureAwait(false);
			if (!sent)
				throw new IOException($"{script.Name} could not be sent.");
			var stored = await FetchAsync(script, cancel).ConfigureAwait(false);
			return stored.Same(text) ? stored : throw new IOException($"The server did not keep the change to {script.Name}. Look at the output for its reason.");
		}
		finally
		{
			_scripts.Release();
		}
	}

	/// <summary>Sends a line to the game server's staff chat, where commands start with a slash.</summary>
	/// <param name="text">The line.</param>
	public Task<bool> SendRcAsync(string text) => _session.SendRcChatAsync(text);

	/// <summary>Sends a line to the NPC server's chat.</summary>
	/// <param name="text">The line.</param>
	public Task<bool> SendNcAsync(string text) => _session.SendNcChatAsync(text);

	/// <summary>Asks to be let into a channel; it is in <see cref="Channels"/> once the server agreed.</summary>
	/// <param name="channel">The channel.</param>
	public Task<bool> JoinAsync(string channel) => _session.IrcJoinAsync(channel);

	/// <summary>Leaves a channel or closes a private chat.</summary>
	/// <param name="channel">The channel.</param>
	public Task<bool> LeaveAsync(ChatChannel channel)
	{
		_channels.Remove(channel);
		Changed?.Invoke();
		return channel.IsPublic ? _session.IrcPartAsync(channel.Name) : Task.FromResult(true);
	}

	/// <summary>Sends a line to a channel, which repeats it to everyone in it, or to a private chat.</summary>
	/// <param name="channel">The channel.</param>
	/// <param name="text">The line.</param>
	public Task<bool> SendToChannelAsync(ChatChannel channel, string text)
	{
		if (!channel.IsPublic && IsOpen)
			Append(channel.Kept, OutputSource.Channel, $"<{_account}>: {text}");
		return _session.SendIrcTextAsync("privmsg", channel.Name, text);
	}

	/// <summary>Makes the server load a level again, so that players see the saved one.</summary>
	/// <param name="level">The file name of the level.</param>
	public Task<bool> UpdateLevelAsync(string level) => _session.UpdateLevelAsync(level);

	/// <summary>Adds a line of this program to the output.</summary>
	/// <param name="text">The line.</param>
	public void Report(string text) => Add(OutputSource.Studio, text);

	/// <summary>Empties the output, or a channel.</summary>
	/// <param name="channel">The channel; null for the output.</param>
	public void ClearOutput(ChatChannel? channel = null) => (channel?.Kept ?? _output).Clear();

	/// <summary>The connection as the tools of agents use it.</summary>
	internal McpSessionTarget Tools { get; }

	/// <summary>Sends a line to the staff chat, or does what it says when it is a command of the program: "/nc connect" and "/nc disconnect". Returns whether that worked.</summary>
	/// <param name="line">The line.</param>
	public async Task<bool> EnterAsync(string line)
	{
		switch (line.Trim().ToLowerInvariant())
		{
			case "/nc connect":
				_scriptsOff = false;
				return _session.IsNcConnected || await _session.ConnectNcAsync(_closing.Token).ConfigureAwait(true);
			case "/nc disconnect":
				_scriptsOff = true;
				return _session.DisconnectNc();
			default:
				return await SendRcAsync(line).ConfigureAwait(true);
		}
	}

	/// <summary>Ends the connection.</summary>
	public void Dispose()
	{
		if (_closing.IsCancellationRequested)
			return;
		_closing.Cancel();
		Classes.Dispose();
		_session.Dispose();
	}

	private void Add(OutputSource source, string text)
	{
		Append(_output, source, text);
		Changed?.Invoke();
	}

	private static void Append(List<OutputLine> lines, OutputSource source, string text)
	{
		foreach (var line in text.Split('\n'))
			lines.Add(OutputLine.Read(DateTime.Now, source, line.TrimEnd('\r')));
		if (lines.Count > KeptLines)
			lines.RemoveRange(0, lines.Count - KeptLines);
	}

	/// <summary>Puts a line of the network chat in the channel it was said in, or in the private chat with who said it.</summary>
	private void Hear(string channel, string line)
	{
		if (line == "* Left " + channel)
		{
			_channels.RemoveAll(known => known.Name.Equals(channel, StringComparison.OrdinalIgnoreCase));
			Changed?.Invoke();
			return;
		}
		var end = line.StartsWith('<') ? line.IndexOf("> ", StringComparison.Ordinal) : -1;
		var isPublic = channel != "" && !channel.Equals(_account, StringComparison.OrdinalIgnoreCase);
		var place = isPublic ? channel : end > 1 ? line[1..end] : "";
		if (place == "")
		{
			Add(OutputSource.Message, line);
			return;
		}
		var chat = _channels.Find(known => known.IsPublic == isPublic && known.Name.Equals(place, StringComparison.OrdinalIgnoreCase));
		if (chat is null)
			_channels.Add(chat = new ChatChannel(place, isPublic));
		Append(chat.Kept, OutputSource.Channel, end > 1 ? line.Insert(end + 1, ":") : line);
		if (line != "* Joined " + channel)
			chat.Unread++;
		Changed?.Invoke();
	}

	/// <summary>Connects to the NPC server once the game server has named it, and again when that connection was lost.</summary>
	private async Task KeepScriptsConnectedAsync(CancellationToken closing)
	{
		try
		{
			while (!closing.IsCancellationRequested)
			{
				var wait = TimeSpan.FromMilliseconds(250);
				if (_session.IsNcConnected || _scriptsOff)
					wait = TimeSpan.FromSeconds(2);
				else if (_session.HasNcServer && !await _session.ConnectNcAsync(closing).ConfigureAwait(false))
					wait = TimeSpan.FromSeconds(15);
				await Task.Delay(wait, closing).ConfigureAwait(false);
			}
		}
		catch (OperationCanceledException)
		{
			return;
		}
	}

	private async Task<ServerScriptText> FetchAsync(ServerScript script, CancellationToken cancel)
	{
		if (!HasScripts)
			throw new IOException($"The scripts of {Name} are not connected.");
		var answer = new TaskCompletionSource<ServerScriptText>(TaskCreationOptions.RunContinuationsAsynchronously);
		void Received(object? sender, ScriptReceivedEventArgs e)
		{
			if (e.Kind == script.Kind && (script.Kind == ScriptKind.Npc ? e.Id == script.Id : e.Name == script.Name))
				answer.TrySetResult(new ServerScriptText(e.Script, e.Image));
		}
		void Lost(object? sender, DisconnectedEventArgs e) => answer.TrySetException(new IOException($"The connection ended before {script.Name} arrived: {e.Reason}"));
		_session.ScriptReceived += Received;
		_session.NcDisconnected += Lost;
		_session.Disconnected += Lost;
		try
		{
			var sent = await (script.Kind switch
			{
				ScriptKind.Weapon => _session.RequestWeaponScriptAsync(script.Name),
				ScriptKind.Class => _session.RequestClassScriptAsync(script.Name),
				_ => _session.RequestNpcScriptAsync(script.Id),
			}).ConfigureAwait(false);
			if (!sent)
				throw new IOException($"{script.Name} could not be requested.");
			return await answer.Task.WaitAsync(Answer, cancel).ConfigureAwait(false);
		}
		catch (TimeoutException)
		{
			throw new IOException($"The server did not send {script.Name}.");
		}
		finally
		{
			_session.ScriptReceived -= Received;
			_session.NcDisconnected -= Lost;
			_session.Disconnected -= Lost;
		}
	}
}
