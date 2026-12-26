using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Alpaxis.Forge.Protocol.ListServer;
using Alpaxis.Forge.Protocol.Session;
using Alpaxis.Forge.Protocol.Wire;
using Alpaxis.Forge.Remote.Intelligence;
using Alpaxis.Forge.Remote.Tools;

namespace Alpaxis.Forge.Remote;

/// <summary>A game server the user is signed in to: its files, scripts, players and messages. Events come on the context it was made for.</summary>
public sealed partial class ServerConnection : IDisposable
{
	private const int KeptLines = 5000;
	private static readonly TimeSpan Answer = TimeSpan.FromSeconds(30);
	private static readonly string[] AwayWords = ["away", "dnd", "do not disturb", "busy"];

	private readonly RcSession _session;
	private readonly List<OutputLine> _output = [];
	private readonly List<ChatChannel> _channels = [];
	private readonly string _account;
	private readonly SemaphoreSlim _scripts = new(1, 1);
	private readonly CancellationTokenSource _closing = new();
	private readonly ChatLog _log;
	private volatile bool _scriptsOff;
	private volatile bool _scriptsLost;
	private SharedOptions _options;
	private string _logFile = "";
	private string _nickname = "";
	private bool _greeted;
	private bool _away;
	private bool? _playing;

	private ServerConnection(string name, string account, RcSession session, SynchronizationContext? context, SharedOptions options, string folder)
	{
		Name = name;
		_account = account;
		_session = session;
		_options = options;
		_log = new ChatLog(text =>
		{
			if (context is null)
				Report(text);
			else
				context.Post(_ => Report(text), null);
		});
		_history = new MessageHistory(_log);
		Use(options, folder);
		Files = new ServerStorage(session, session.FileBrowser);
		Names = new SessionGameNames(() => session);
		Tools = new McpSessionTarget(name, session, new McpSessionJournal());
		Tools.Journal.Attach(session);
		Classes = new ServerClassIndex(() => session, OpenScripts, () => DateTime.UtcNow, ServerClassIndexOptions.Default);
		session.RcChatReceived += (_, e) =>
		{
			Add(OutputSource.Rc, e.Text);
			if (!NamesOwnRights(e.Text))
				return;
			Files.ForgetFolders();
			RightsChanged?.Invoke();
		};
		session.NcChatReceived += (_, e) => Add(OutputSource.Nc, e.Text);
		session.AdminMessageReceived += (_, e) => Add(OutputSource.Message, e.Text);
		session.ToAllReceived += (_, e) => Add(OutputSource.Message, "Toall from " + e.Text);
		session.PrivateMessageReceived += (_, e) => Receive(e);
		session.PmServerPlayersReceived += (_, e) => Receive(e);
		session.PmServersUpdated += (_, _) => Changed?.Invoke();
		session.PmGuildsUpdated += (_, _) => Changed?.Invoke();
		session.ServerDataReceived += (_, e) =>
		{
			if (e.Kind == "statuslist")
				_statuses = [.. e.Content.Split(',').Select(status => status.Trim().ToLowerInvariant()).Where(status => status != "")];
		};
		session.PlayerPropertiesChanged += (_, e) => Follow(e);
		session.IrcMessageReceived += (_, e) => Hear(e.Channel, e.Line);
		session.ChannelsChanged += (_, _) => Changed?.Invoke();
		session.FileBrowserMessageReceived += (_, e) =>
		{
			if (!e.Text.StartsWith("Folder changed to ", StringComparison.Ordinal) && !((BackingUp || Synchronizing) && e.Text.StartsWith("Downloaded file ", StringComparison.Ordinal)))
				Add(OutputSource.Files, e.Text);
		};
		session.NcConnected += (_, _) =>
		{
			_scriptsLost = false;
			Add(OutputSource.Studio, "Connected to the NPC server of " + name);
			_ = session.RequestWeaponListAsync();
		};
		session.NcDisconnected += (_, e) =>
		{
			_scriptsLost = true;
			Add(OutputSource.Studio, "NC disconnected: " + e.Reason);
		};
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

	/// <summary>Whether a line of the staff chat says that the rights of this account were set.</summary>
	private bool NamesOwnRights(string line)
	{
		const string Words = " has set rights of ";
		var at = line.IndexOf(Words, StringComparison.Ordinal);
		return at > 0 && line[(at + Words.Length)..].Split([' ', '(', ')', '.', ','], StringSplitOptions.RemoveEmptyEntries).Contains(_account, StringComparer.OrdinalIgnoreCase);
	}

	/// <summary>Asks for the list of weapons again.</summary>
	public Task<bool> RefreshWeaponsAsync() => _session.RequestWeaponListAsync();

	/// <summary>Signs in to the NPC server again, which is when it lists the classes and NPCs.</summary>
	public async Task RefreshScriptsAsync()
	{
		_scriptsOff = _scriptsLost = false;
		_session.DisconnectNc();
		if (!await _session.ConnectNcAsync(_closing.Token).ConfigureAwait(true))
			throw new IOException("The NPC server of " + Name + " did not answer.");
	}

	/// <summary>The server's name.</summary>
	public string Name { get; }

	/// <summary>Whether the files are being backed up; the many downloads are then not reported one by one.</summary>
	public bool BackingUp { get; set; }

	/// <summary>Whether the files of the server are being synchronised; each download is then not told in the output.</summary>
	public bool Synchronizing { get; set; }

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

	/// <summary>The answers that tools of an agent wait for.</summary>
	internal ClaimedAnswers Claims { get; } = new();

	/// <summary>The types of bans the server offers, once they were asked for.</summary>
	internal IReadOnlyList<BanType> BanTypes { get; set; } = [];

	/// <summary>The scripts open in the editor, as they are being edited.</summary>
	internal OpenScriptRegistry OpenScripts { get; } = new();

	/// <summary>What the scripts of the server offer to a script that refers to them.</summary>
	internal ServerClassIndex Classes { get; }

	/// <summary>The names of the players, scripts and levels of the server.</summary>
	internal SessionGameNames Names { get; }

	/// <summary>The connection itself, for requests that need nothing from here.</summary>
	public IRcSession Session => _session;

	/// <summary>The account that is signed in.</summary>
	public string Account => _account;

	/// <summary>Raised when a list or the output changed.</summary>
	public event Action? Changed;

	/// <summary>Raised when the rights of this account were changed, and with them the folders it sees.</summary>
	public event Action? RightsChanged;

	/// <summary>Raised when something arrived that the options want to be heard: a private message or an alert of the staff chat.</summary>
	public event Action? Alerted;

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
		if (await ListServerPlace.LeadsToRefusedAsync(host, cancel).ConfigureAwait(false))
			throw new IOException("This list server cannot be used with Forge.");
		var result = await ListServerClient.LoginAsync(host, port, account, password, null, cancel, staffOnly).ConfigureAwait(false);
		return result.Success ? result.Servers : throw new IOException(result.Error ?? "The sign-in failed.");
	}

	/// <summary>Connects to a server. Throws <see cref="IOException"/> when that fails.</summary>
	/// <param name="server">The server.</param>
	/// <param name="account">The account.</param>
	/// <param name="password">The password.</param>
	/// <param name="context">The context events come on; null for one of its own.</param>
	/// <param name="options">The options of the user.</param>
	/// <param name="folder">The folder a relative path in the options starts in; empty when nothing is written.</param>
	/// <param name="name">The name of the connection; empty for the one of the server.</param>
	/// <param name="cancel">Ends the wait.</param>
	public static async Task<ServerConnection> ConnectAsync(ServerInfo server, string account, string password, SynchronizationContext? context, SharedOptions options, string folder, string name = "", CancellationToken cancel = default)
	{
		if (await ListServerPlace.LeadsToRefusedAsync(server.Host, cancel).ConfigureAwait(false))
			throw new IOException("This server cannot be used with Forge.");
		var connection = new ServerConnection(name == "" ? server.DisplayName : name, account, new RcSession(new RcSessionOptions { Account = account, Password = password, SynchronizationContext = context }), context, options, folder);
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
		_ = connection.GreetAsync();
		_ = connection.KeepScriptsConnectedAsync(connection._closing.Token);
		return connection;
	}

	/// <summary>Uses other options; the server is told what it has to know of them.</summary>
	/// <param name="options">The options of the user.</param>
	/// <param name="folder">The folder a relative path in the options starts in; empty when nothing is written.</param>
	public void Use(SharedOptions options, string folder)
	{
		var changed = options.Differences(_options);
		_options = options;
		_history.Folder = folder;
		_session.UseNewBanProtocol = options.On("usenewbantype");
		_logFile = folder != "" && options.On("logrcchat") && options["chatlogfile"].Trim() is { Length: > 0 } file ? Path.Combine(folder, file) : "";
		if (options["nickname"].Trim() is { Length: > 0 } nickname)
			_nickname = nickname;
		if (!_greeted)
			return;
		if (_away && (changed.Contains("nickname") || !options.On("afkenabled")))
			_ = ShowAwayAsync(false);
		else if (changed.Contains("nickname") && _nickname != "")
			_ = _session.SetNicknameAsync(_nickname);
		if (changed.Contains("nomassmessages") || changed.Contains("nomassifclienton"))
			_ = SendMassAcceptanceAsync();
		if (changed.Contains("globalpms") || changed.Contains("buddytracking") || changed.Contains("showbuddies"))
			_ = SendMessageOptionsAsync();
	}

	/// <summary>Shows this account as away once the program was not used for the time the options name, and as back when it is used again.</summary>
	/// <param name="unused">How long the program was not used.</param>
	public void Rest(TimeSpan unused)
	{
		var away = _options.On("afkenabled") && unused >= TimeSpan.FromMinutes(_options.Number("afktimeout", 1, 1440));
		if (away != _away && IsOpen && _nickname != "" && (!away || !AwayWords.Any(word => _nickname.Contains(word, StringComparison.OrdinalIgnoreCase))))
			_ = ShowAwayAsync(away);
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

	/// <summary>Takes lines out of the output.</summary>
	/// <param name="which">Tells whether a line goes.</param>
	public void ClearOutput(Predicate<OutputLine> which) => _output.RemoveAll(which);

	/// <summary>The connection as the tools of agents use it.</summary>
	internal McpSessionTarget Tools { get; }

	/// <summary>Sends a line to the staff chat, or does what it says when it is a command of the program: "/nc connect" and "/nc disconnect". Returns whether that worked.</summary>
	/// <param name="line">The line.</param>
	public async Task<bool> EnterAsync(string line)
	{
		switch (line.Trim().ToLowerInvariant())
		{
			case "/nc connect" or "/nc c" or "/nc rc":
				_scriptsOff = _scriptsLost = false;
				return _session.IsNcConnected || await _session.ConnectNcAsync(_closing.Token).ConfigureAwait(true);
			case "/nc disconnect" or "/nc dc":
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

	/// <summary>Tells the server who is here and which messages are wanted.</summary>
	private async Task GreetAsync()
	{
		_greeted = true;
		if (_nickname != "")
			await _session.SetNicknameAsync(_nickname).ConfigureAwait(false);
		await _session.IrcLoginAsync().ConfigureAwait(false);
		await SendMassAcceptanceAsync().ConfigureAwait(false);
		await SendMessageOptionsAsync().ConfigureAwait(false);
	}

	private Task<bool> SendMassAcceptanceAsync() =>
		_session.SendRawPacketAsync((int)ClientPacketId.PlayerProps, new[] { (byte)'A', _options.On("nomassmessages") || (_options.On("nomassifclienton") && _playing == false) ? (byte)'!' : (byte)' ' });

	private Task<bool> SendMessageOptionsAsync()
	{
		string Flag(string name) => _options.On(name) ? "true" : "false";
		return _session.SendRawPacketAsync((int)ClientPacketId.SendText, new PacketWriter().WriteText("\u0047raalEngine,lister,options,globalpms=" + Flag("globalpms") + ",buddytracking=" + Flag("buddytracking") + ",showbuddies=" + Flag("showbuddies")).ToArray());
	}

	private async Task ShowAwayAsync(bool away)
	{
		_away = away;
		await _session.SetNicknameAsync(_nickname + (away ? " - Away" : "")).ConfigureAwait(false);
		await SendStatusAsync().ConfigureAwait(false);
	}

	/// <summary>Notes whether this account has a game client on, which decides about mass messages.</summary>
	private void Follow(PlayerPropertiesChangedEventArgs e)
	{
		if (Playing(e.Properties) is not { } playing || playing == _playing || _session.Players.FirstOrDefault(player => player.Id == e.PlayerId) is not { } player || !player.Account.Equals(_account, StringComparison.OrdinalIgnoreCase))
			return;
		_playing = playing;
		_ = SendMassAcceptanceAsync();
	}

	/// <summary>Reads from the properties of a player whether a game client is on; null when they do not say.</summary>
	private static bool? Playing(byte[] properties)
	{
		bool? playing = null;
		for (var at = 0; at + 1 < properties.Length;)
		{
			var (property, next) = ((char)properties[at], properties[at + 1]);
			if (property == 'q')
				playing = ((next - 32) & 1) != 0;
			at += property is '#' or 'l' ? 4 : property is ' ' or 'R' or 'T' or 'r' || (property is >= 'V' and <= 'k') ? 2 + Math.Max(0, next - 32) : 2;
		}
		return playing;
	}

	private void Add(OutputSource source, string text)
	{
		var alert = Append(_output, source, text);
		if (alert && _options.On("notificationsounds"))
			Alerted?.Invoke();
		if (_logFile != "" && (source is OutputSource.Rc or OutputSource.Message || (source == OutputSource.Nc && !_options.On("separatenc"))))
			_ = _log.Append(_logFile, (_options.On("rctimestamps") ? DateTime.Now.ToString("[yyyy-MM-dd HH:mm:ss] ", CultureInfo.InvariantCulture) : "") + OutputLine.Read(DateTime.Now, source, text).Text);
		Changed?.Invoke();
	}

	/// <summary>Adds the lines of a text and tells whether one of them is an alert.</summary>
	private static bool Append(List<OutputLine> lines, OutputSource source, string text)
	{
		var added = text.Split('\n').Select(line => OutputLine.Read(DateTime.Now, source, line.TrimEnd('\r'))).ToList();
		if (source == OutputSource.Nc)
			LinkMessages(lines, added);
		lines.AddRange(added);
		if (lines.Count > KeptLines)
			lines.RemoveRange(0, lines.Count - KeptLines);
		return added.Exists(line => line.Alert);
	}

	/// <summary>Links the messages of the compiler to the lines of the script they are about, which the line before them names.</summary>
	private static void LinkMessages(List<OutputLine> before, List<OutputLine> added)
	{
		for (var index = 0; index < added.Count; index++)
		{
			if (!OutputLink.IsCompilerOutput(added[index].Text))
				continue;
			var head = added.Take(index).Reverse().Concat(before.AsEnumerable().Reverse()).Where(line => line.Source == OutputSource.Nc).SkipWhile(line => OutputLink.IsCompilerOutput(line.Text)).FirstOrDefault();
			if (head is { Links: [{ Kind: OutputLinkKind.Script } script] } && OutputLink.StartsCompilerOutput(head.Text) && OutputLink.InScript(added[index].Text, script) is { } link)
				added[index] = added[index] with { Links = [link] };
		}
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

	/// <summary>Connects to the NPC server once the game server has named it, and again when that connection was lost, unless the options say no.</summary>
	private async Task KeepScriptsConnectedAsync(CancellationToken closing)
	{
		try
		{
			while (!closing.IsCancellationRequested)
			{
				var wait = TimeSpan.FromMilliseconds(250);
				if (_session.IsNcConnected || _scriptsOff || (_scriptsLost && !_options.On("autoreconnectnc")))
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

	/// <summary>Asks the server which files its scripts, NPCs and weapons name although it does not have them.</summary>
	/// <param name="progress">Told when the server searches and how much of the answer is there.</param>
	/// <param name="cancel">Ends the wait.</param>
	/// <returns>The files. Throws <see cref="IOException"/> with the reason when the server gives none.</returns>
	public async Task<IReadOnlyList<MissingFile>> FindMissingAsync(Action<string> progress, CancellationToken cancel)
	{
		ArgumentNullException.ThrowIfNull(progress);
		var (first, answer) = (new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously), new TaskCompletionSource<IReadOnlyList<MissingFile>>(TaskCreationOptions.RunContinuationsAsynchronously));
		void Hears(object? sender, MissingFilesProgressEventArgs e)
		{
			first.TrySetResult();
			progress(e.Searching ? "The server searches..." : FormattableString.Invariant($"Part {e.Part} of {e.Parts} is here"));
		}
		void Received(object? sender, MissingFilesEventArgs e) => _ = e.Error is { } error ? answer.TrySetException(new IOException(error)) : answer.TrySetResult(e.Files);
		void Lost(object? sender, DisconnectedEventArgs e) => answer.TrySetException(new IOException("The connection ended: " + e.Reason));
		_session.MissingFilesProgress += Hears;
		_session.MissingFilesReceived += Received;
		_session.Disconnected += Lost;
		try
		{
			if (!await _session.RequestMissingFilesAsync().ConfigureAwait(false))
				throw new IOException("The search could not be requested.");
			await Task.WhenAny(first.Task, answer.Task).WaitAsync(Answer, cancel).ConfigureAwait(false);
			return await answer.Task.WaitAsync(cancel).ConfigureAwait(false);
		}
		catch (TimeoutException)
		{
			throw new IOException("The server did not answer; it may be too old for this search.");
		}
		finally
		{
			_session.MissingFilesProgress -= Hears;
			_session.MissingFilesReceived -= Received;
			_session.Disconnected -= Lost;
		}
	}

	private async Task<ServerScriptText> FetchAsync(ServerScript script, CancellationToken cancel)
	{
		if (!HasScripts)
			throw new IOException($"NC of {Name} is not connected.");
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
