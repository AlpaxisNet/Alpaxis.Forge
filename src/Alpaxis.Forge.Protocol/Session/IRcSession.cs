using Alpaxis.Forge.Protocol.ListServer;
using Alpaxis.Forge.Protocol.Text;

namespace Alpaxis.Forge.Protocol.Session;

/// <summary>
/// A Remote Control session: the RC connection to one game server and its optional NC connection, with the caches the server's
/// packets fill. Every event is raised, and every cache changes, on the context the session was given (the UI thread in the
/// program); members may be called from any thread and never block it. A session is used once: after <see cref="Disconnected"/>
/// (or <see cref="IDisposable.Dispose"/>) it raises nothing more and every method returns <c>false</c> (or <c>null</c>) without
/// throwing. A method that sends returns <c>true</c> when its packets were written; a packet too large for a frame, or a text too
/// long for its field, is refused: the method returns <c>false</c> and <see cref="LastError"/> and <see cref="ProtocolError"/> say why.
/// </summary>
public interface IRcSession : IDisposable
{
    // ---- State -----------------------------------------------------------------------------------------------------------

    /// <summary>The account the session logs in with.</summary>
    string Account { get; }

    /// <summary>The server connected to (or being connected to).</summary>
    ServerInfo? Server { get; }

    /// <summary>Whether the RC socket is connected.</summary>
    bool IsConnected { get; }

    /// <summary>Whether the server accepted the login.</summary>
    bool IsAuthenticated { get; }

    /// <summary>Whether the NC socket is connected.</summary>
    bool IsNcConnected { get; }

    /// <summary>Whether the NC server answered the NC login.</summary>
    bool IsNcAuthenticated { get; }

    /// <summary>Whether the server told the address of its NC server.</summary>
    bool HasNcServer { get; }

    /// <summary>The NC server's <c>"host,port"</c>, or <c>null</c>.</summary>
    string? NcServerAddress { get; }

    /// <summary>Whether ban requests use the lister texts.</summary>
    bool UseNewBanProtocol { get; set; }

    /// <summary>The last error (a refused send, a failed connect, the disconnect reason).</summary>
    string? LastError { get; }

    // ---- Caches ----------------------------------------------------------------------------------------------------------

    /// <summary>The players of the player list that are not channels.</summary>
    IReadOnlyList<RcPlayer> Players { get; }

    /// <summary>The channel entries of the player list.</summary>
    IReadOnlyList<RcChannel> Channels { get; }

    /// <summary>The NC weapon list.</summary>
    IReadOnlyList<RcWeapon> Weapons { get; }

    /// <summary>The NC class list.</summary>
    IReadOnlyList<RcClass> Classes { get; }

    /// <summary>The NC NPC list.</summary>
    IReadOnlyList<RcNpc> Npcs { get; }

    /// <summary>The NC level list, from the last <see cref="RequestLevelListAsync"/>.</summary>
    IReadOnlyList<RcLevel> Levels { get; }

    /// <summary>The private-message servers.</summary>
    IReadOnlyList<string> PmServers { get; }

    /// <summary>The private-message guilds.</summary>
    IReadOnlyList<string> PmGuilds { get; }

    /// <summary>The NPC flags received, by NPC id.</summary>
    IReadOnlyDictionary<int, string> NpcFlags { get; }

    /// <summary>The server options last received.</summary>
    string ServerOptions { get; }

    /// <summary>The server flags last received, one per line with a trailing newline.</summary>
    string ServerFlags { get; }

    /// <summary>The folder configuration last received.</summary>
    string FolderConfig { get; }

    /// <summary>The upload limit the server announced, in bytes, or 0.</summary>
    long MaxUploadFileSize { get; }

    /// <summary>
    /// The account's own rights, as the server last answered <see cref="RequestMyRightsAsync"/> on this connection; <c>null</c> until an
    /// answer arrived (a server that does not know the request never answers). A new session (a reconnect) starts with <c>null</c>.
    /// </summary>
    RcMyRights? MyRights { get; }

    /// <summary>The list server's simple server list, from the last <see cref="RequestServerListAsync"/>.</summary>
    IReadOnlyList<SimpleServerEntry> GameServers { get; }

    /// <summary>The windows' view of the file browser.</summary>
    IRcFileBrowser FileBrowser { get; }

    /// <summary>The folder synchroniser's view of the file browser (the older library's <c>rc_sync_*</c> functions).</summary>
    IRcFileBrowser SyncFileBrowser { get; }

    /// <summary>The server backup's view of the file browser: its listings and downloads never reach the windows or the synchroniser.</summary>
    IRcFileBrowser BackupFileBrowser { get; }

    /// <summary>
    /// The MCP server's view of the file browser: what an MCP client lists, downloads and uploads never moves the windows' view. Unlike the
    /// others it never hands out a file its listing shows as empty without asking the server.
    /// </summary>
    IRcFileBrowser McpFileBrowser { get; }

    // ---- Connection events -------------------------------------------------------------------------------------------------

    /// <summary>The server accepted the login.</summary>
    event EventHandler? Connected;

    /// <summary>The session ended; it is the last event the session raises.</summary>
    event EventHandler<DisconnectedEventArgs>? Disconnected;

    /// <summary>The NC server answered the NC login.</summary>
    event EventHandler? NcConnected;

    /// <summary>The NC connection ended; the RC connection stays.</summary>
    event EventHandler<DisconnectedEventArgs>? NcDisconnected;

    /// <summary>A send was refused or a packet could not be read; the text says what.</summary>
    event EventHandler<TextEventArgs>? ProtocolError;

    /// <summary>Any packet arrived, on either connection.</summary>
    event EventHandler<RawPacketEventArgs>? RawPacketReceived;

    // ---- Chat and messages -----------------------------------------------------------------------------------------------

    /// <summary>An RC chat line.</summary>
    event EventHandler<TextEventArgs>? RcChatReceived;

    /// <summary>A chat line of the NC connection.</summary>
    event EventHandler<TextEventArgs>? NcChatReceived;

    /// <summary>A private message.</summary>
    event EventHandler<PrivateMessageEventArgs>? PrivateMessageReceived;

    /// <summary>An admin message.</summary>
    event EventHandler<TextEventArgs>? AdminMessageReceived;

    /// <summary>A to-all message, <c>"nick: text"</c>.</summary>
    event EventHandler<TextEventArgs>? ToAllReceived;

    /// <summary>A line for an IRC channel.</summary>
    event EventHandler<IrcMessageEventArgs>? IrcMessageReceived;

    /// <summary>A server text nothing else handled.</summary>
    event EventHandler<TextEventArgs>? ServerTextReceived;

    /// <summary>
    /// The server's answer to <see cref="RequestMissingFilesAsync"/>: raised once, on the session's context, when the last part has
    /// arrived (the list) or when the server refused (<see cref="MissingFilesEventArgs.Error"/>).
    /// </summary>
    event EventHandler<MissingFilesEventArgs>? MissingFilesReceived;

    /// <summary>
    /// The server's first signs of life for <see cref="RequestMissingFilesAsync"/>, raised on the session's context: <c>searching</c> (sent at
    /// once when the server took the request; the result follows when the search is done, however long that takes) and every part of the
    /// result that is accepted before the last. <see cref="MissingFilesReceived"/> comes after them.
    /// </summary>
    event EventHandler<MissingFilesProgressEventArgs>? MissingFilesProgress;

    /// <summary>Other server data the older library reported through <c>on_server_data</c> (bomb add, board packet, status list, staff guilds, deprecated account packets ...).</summary>
    event EventHandler<ServerDataEventArgs>? ServerDataReceived;

    /// <summary>The world time.</summary>
    event EventHandler<ValueEventArgs<int>>? WorldTimeReceived;

    // ---- Players ---------------------------------------------------------------------------------------------------------

    /// <summary>A player joined the list.</summary>
    event EventHandler<PlayerEventArgs>? PlayerJoined;

    /// <summary>A known player was sent again (level change, nickname).</summary>
    event EventHandler<PlayerEventArgs>? PlayerUpdated;

    /// <summary>A player left the list.</summary>
    event EventHandler<PlayerEventArgs>? PlayerLeft;

    /// <summary>The channel list changed.</summary>
    event EventHandler? ChannelsChanged;

    /// <summary>One property of a player changed.</summary>
    event EventHandler<PlayerPropertyChangedEventArgs>? PlayerPropertyChanged;

    /// <summary>A player's raw property stream arrived.</summary>
    event EventHandler<PlayerPropertiesChangedEventArgs>? PlayerPropertiesChanged;

    /// <summary>A player's attributes arrived.</summary>
    event EventHandler<PlayerAttributesEventArgs>? PlayerAttributesReceived;

    /// <summary>A player's rights arrived.</summary>
    event EventHandler<PlayerRightsEventArgs>? PlayerRightsReceived;

    /// <summary>A player's comments arrived.</summary>
    event EventHandler<AccountTextEventArgs>? PlayerCommentsReceived;

    /// <summary>An account arrived.</summary>
    event EventHandler<AccountDataEventArgs>? AccountReceived;

    /// <summary>A profile arrived.</summary>
    event EventHandler<ProfileEventArgs>? ProfileReceived;

    /// <summary>The account list arrived.</summary>
    event EventHandler<AccountListEventArgs>? AccountListReceived;

    /// <summary>Ban data arrived.</summary>
    event EventHandler<BanDataEventArgs>? BanDataReceived;

    /// <summary>Ban types, ban history or staff activity arrived.</summary>
    event EventHandler<BanListEventArgs>? BanListReceived;

    // ---- Private-message servers -----------------------------------------------------------------------------------------

    /// <summary>The PM server list changed.</summary>
    event EventHandler<ValueEventArgs<int>>? PmServersUpdated;

    /// <summary>The PM guild list changed.</summary>
    event EventHandler<ValueEventArgs<int>>? PmGuildsUpdated;

    /// <summary>The players of a PM server arrived as a server text.</summary>
    event EventHandler<PmServerPlayersEventArgs>? PmServerPlayersReceived;

    /// <summary>The simple server list arrived (the answer to <see cref="RequestServerListAsync"/>).</summary>
    event EventHandler? GameServersUpdated;

    // ---- Server settings -------------------------------------------------------------------------------------------------

    /// <summary>The server options arrived; both the editor and the synchroniser may listen.</summary>
    event EventHandler<TextEventArgs>? ServerOptionsReceived;

    /// <summary>The server flags arrived.</summary>
    event EventHandler<TextEventArgs>? ServerFlagsReceived;

    /// <summary>The folder configuration arrived.</summary>
    event EventHandler<TextEventArgs>? FolderConfigReceived;

    /// <summary>The upload limit arrived.</summary>
    event EventHandler<ValueEventArgs<long>>? MaxUploadFileSizeReceived;

    /// <summary>
    /// The account's own rights arrived, on the RC connection: the answer to <see cref="RequestMyRightsAsync"/>, or the server's push
    /// when the account's rights changed. <see cref="MyRights"/> holds them before the event is raised.
    /// </summary>
    event EventHandler<MyRightsEventArgs>? MyRightsReceived;

    /// <summary>A file-browser message.</summary>
    event EventHandler<TextEventArgs>? FileBrowserMessageReceived;

    // ---- NC ----------------------------------------------------------------------------------------------------------------

    /// <summary>The weapon list arrived.</summary>
    event EventHandler<ValueEventArgs<int>>? WeaponListReceived;

    /// <summary>A class was added.</summary>
    event EventHandler<ValueEventArgs<string>>? ClassAdded;

    /// <summary>A class was deleted.</summary>
    event EventHandler<ValueEventArgs<string>>? ClassDeleted;

    /// <summary>An NPC was added.</summary>
    event EventHandler<NpcEventArgs>? NpcAdded;

    /// <summary>An NPC was deleted.</summary>
    event EventHandler<NpcEventArgs>? NpcDeleted;

    /// <summary>NPC attributes arrived.</summary>
    event EventHandler<NpcTextEventArgs>? NpcAttributesReceived;

    /// <summary>NPC flags arrived.</summary>
    event EventHandler<NpcTextEventArgs>? NpcFlagsReceived;

    /// <summary>A weapon, class or NPC script arrived.</summary>
    event EventHandler<ScriptReceivedEventArgs>? ScriptReceived;

    /// <summary>A level's local NPCs arrived.</summary>
    event EventHandler<LocalNpcsEventArgs>? LocalNpcsReceived;

    /// <summary>The NC level list arrived.</summary>
    event EventHandler<TextEventArgs>? LevelListReceived;

    // ---- Connecting --------------------------------------------------------------------------------------------------------

    /// <summary>Connects to a server of the list and logs in; completes when the server accepted or refused the login.</summary>
    /// <param name="server">The server.</param>
    /// <param name="cancellationToken">Cancels the connect.</param>
    /// <returns>The result.</returns>
    Task<ConnectResult> ConnectAsync(ServerInfo server, CancellationToken cancellationToken = default);

    /// <summary>Connects to a game server by host and port.</summary>
    /// <param name="host">The host.</param>
    /// <param name="port">The port.</param>
    /// <param name="cancellationToken">Cancels the connect.</param>
    /// <returns>The result.</returns>
    Task<ConnectResult> ConnectAsync(string host, int port, CancellationToken cancellationToken = default);

    /// <summary>Connects the NC; completes when the NC server answered.</summary>
    /// <param name="cancellationToken">Cancels the connect.</param>
    /// <returns>Whether the NC is connected and answered.</returns>
    Task<bool> ConnectNcAsync(CancellationToken cancellationToken = default);

    /// <summary>Closes the NC connection.</summary>
    /// <returns>Whether anything was open.</returns>
    bool DisconnectNc();

    /// <summary>Closes the session; <see cref="Disconnected"/> is raised once with <see cref="DisconnectedEventArgs.Requested"/> set.</summary>
    void Disconnect();

    // ---- RC chat and messages ----------------------------------------------------------------------------------------------

    /// <summary>Sends an RC chat line or command; each line of a multi-line text is its own packet.</summary>
    /// <param name="text">The text.</param>
    /// <param name="alsoOnNc">Also send it on the NC connection, as the older library always did when the NC was connected.</param>
    /// <returns>Whether it was sent.</returns>
    Task<bool> SendRcChatAsync(string text, bool alsoOnNc = false);

    /// <summary>Sends a chat line on the NC connection.</summary>
    /// <param name="text">The text.</param>
    /// <returns>Whether it was sent.</returns>
    Task<bool> SendNcChatAsync(string text);

    /// <summary>Sends a message to everyone.</summary>
    /// <param name="message">The message.</param>
    /// <returns>Whether it was sent.</returns>
    Task<bool> SendToAllAsync(string message);

    /// <summary>Sends a private message.</summary>
    /// <param name="playerId">The recipient.</param>
    /// <param name="message">The message (line breaks are kept).</param>
    /// <returns>Whether it was sent.</returns>
    Task<bool> SendPrivateMessageAsync(int playerId, string message);

    /// <summary>Sends one private message to several players.</summary>
    /// <param name="playerIds">The recipients (at most 0x6FFF).</param>
    /// <param name="message">The message.</param>
    /// <returns>Whether it was sent.</returns>
    Task<bool> SendMassPrivateMessageAsync(IReadOnlyList<int> playerIds, string message);

    /// <summary>Sends an admin message to one player.</summary>
    /// <param name="playerId">The player.</param>
    /// <param name="message">The message.</param>
    /// <returns>Whether it was sent.</returns>
    Task<bool> SendAdminMessageAsync(int playerId, string message);

    /// <summary>Sends an admin message to everyone.</summary>
    /// <param name="message">The message.</param>
    /// <returns>Whether it was sent.</returns>
    Task<bool> SendAdminMessageToAllAsync(string message);

    /// <summary>Sets the RC's nickname.</summary>
    /// <param name="nickname">The nickname.</param>
    /// <returns>Whether it was sent.</returns>
    Task<bool> SetNicknameAsync(string nickname);

    // ---- Players -----------------------------------------------------------------------------------------------------------

    /// <summary>Warps a player.</summary>
    /// <param name="playerId">The player.</param>
    /// <param name="level">The level.</param>
    /// <param name="x">X in tiles.</param>
    /// <param name="y">Y in tiles.</param>
    /// <returns>Whether it was sent.</returns>
    Task<bool> WarpPlayerAsync(int playerId, string level, double x, double y);

    /// <summary>Disconnects a player.</summary>
    /// <param name="playerId">The player.</param>
    /// <param name="reason">The reason shown to the player.</param>
    /// <returns>Whether it was sent.</returns>
    Task<bool> DisconnectPlayerAsync(int playerId, string reason);

    /// <summary>Requests a player's rights.</summary>
    /// <param name="account">The account.</param>
    /// <returns>Whether it was sent.</returns>
    Task<bool> RequestPlayerRightsAsync(string account);

    /// <summary>Sets a player's rights.</summary>
    /// <param name="account">The account.</param>
    /// <param name="rights">The rights.</param>
    /// <returns>Whether it was sent.</returns>
    Task<bool> SetPlayerRightsAsync(string account, PlayerRights rights);

    /// <summary>Requests a player's attributes by account.</summary>
    /// <param name="account">The account.</param>
    /// <returns>Whether it was sent.</returns>
    Task<bool> RequestPlayerAttributesAsync(string account);

    /// <summary>Requests a player's attributes by player id.</summary>
    /// <param name="playerId">The player.</param>
    /// <returns>Whether it was sent.</returns>
    Task<bool> RequestPlayerAttributesAsync(int playerId);

    /// <summary>Sets a player's attributes.</summary>
    /// <param name="account">The account.</param>
    /// <param name="attributes">The attributes; <c>null</c> properties are not sent.</param>
    /// <returns>Whether it was sent.</returns>
    Task<bool> SetPlayerAttributesAsync(string account, PlayerAttributes attributes);

    /// <summary>Resets a player's attributes.</summary>
    /// <param name="account">The account.</param>
    /// <returns>Whether it was sent.</returns>
    Task<bool> ResetPlayerAsync(string account);

    /// <summary>Requests an account.</summary>
    /// <param name="account">The account.</param>
    /// <returns>Whether it was sent.</returns>
    Task<bool> RequestAccountAsync(string account);

    /// <summary>Changes an account.</summary>
    /// <param name="account">The account to change.</param>
    /// <param name="data">The new values (its <see cref="AccountData.Account"/> wins when set).</param>
    /// <returns>Whether it was sent.</returns>
    Task<bool> SetAccountAsync(string account, AccountData data);

    /// <summary>Creates an account.</summary>
    /// <param name="data">The account.</param>
    /// <returns>Whether it was sent.</returns>
    Task<bool> AddAccountAsync(AccountData data);

    /// <summary>Requests the account list.</summary>
    /// <param name="accountFilter">The account wildcard.</param>
    /// <param name="conditions">The conditions.</param>
    /// <returns>Whether it was sent.</returns>
    Task<bool> RequestAccountListAsync(string accountFilter, string conditions);

    /// <summary>Requests a player's comments.</summary>
    /// <param name="account">The account.</param>
    /// <returns>Whether it was sent.</returns>
    Task<bool> RequestPlayerCommentsAsync(string account);

    /// <summary>Sets a player's comments.</summary>
    /// <param name="account">The account.</param>
    /// <param name="comments">The comments.</param>
    /// <returns>Whether it was sent.</returns>
    Task<bool> SetPlayerCommentsAsync(string account, string comments);

    /// <summary>Requests a profile.</summary>
    /// <param name="account">The account.</param>
    /// <returns>Whether it was sent.</returns>
    Task<bool> RequestProfileAsync(string account);

    /// <summary>Sets a profile.</summary>
    /// <param name="account">The account.</param>
    /// <param name="fields">Fields 1 to 10 (see <see cref="ProfileText"/>).</param>
    /// <returns>Whether it was sent.</returns>
    Task<bool> SetProfileAsync(string account, IReadOnlyList<string> fields);

    // ---- Bans --------------------------------------------------------------------------------------------------------------

    /// <summary>Requests ban data with the lister texts or the legacy packet, as <see cref="UseNewBanProtocol"/> says.</summary>
    /// <param name="account">The account.</param>
    /// <param name="playerId">The player id, or -1.</param>
    /// <returns>Whether it was sent.</returns>
    Task<bool> RequestPlayerBanAsync(string account, int playerId = -1);

    /// <summary>Requests ban data with the lister text <c>getbanbyid</c> (id ≥ 0) or <c>getban</c>.</summary>
    /// <param name="account">The account.</param>
    /// <param name="playerId">The player id, or -1.</param>
    /// <returns>Whether it was sent.</returns>
    Task<bool> RequestNewPlayerBanAsync(string account, int playerId = -1);

    /// <summary>Requests ban data with PLI_RC_PLAYERBANGET.</summary>
    /// <param name="account">The account.</param>
    /// <returns>Whether it was sent.</returns>
    Task<bool> RequestLegacyPlayerBanAsync(string account);

    /// <summary>Requests ban data by account with the lister text.</summary>
    /// <param name="account">The account.</param>
    /// <returns>Whether it was sent.</returns>
    Task<bool> RequestPlayerBanByAccountAsync(string account);

    /// <summary>Requests the ban types.</summary>
    /// <returns>Whether it was sent.</returns>
    Task<bool> RequestBanTypesAsync();

    /// <summary>
    /// Asks the game server for the files its NPCs, weapons, classes and animations name and it does not have (the search of the chat
    /// command <c>/findmissing</c>, with the same right), each with the folder it belongs in. The answer arrives as one
    /// <see cref="MissingFilesReceived"/>; a server that does not know the request (an older one) never answers it, a server that does answers
    /// at once with <see cref="MissingFilesProgress"/> (<c>searching</c>).
    /// </summary>
    /// <returns>Whether it was sent.</returns>
    Task<bool> RequestMissingFilesAsync();

    /// <summary>Requests an account's ban history.</summary>
    /// <param name="account">The account.</param>
    /// <returns>Whether it was sent.</returns>
    Task<bool> RequestBanHistoryAsync(string account);

    /// <summary>Requests a staff member's activity.</summary>
    /// <param name="account">The account.</param>
    /// <returns>Whether it was sent.</returns>
    Task<bool> RequestStaffActivityAsync(string account);

    /// <summary>Sets a ban with the lister text <c>setban</c>.</summary>
    /// <param name="target">The account or computer id.</param>
    /// <param name="world">The world.</param>
    /// <param name="banned">Ban or unban.</param>
    /// <param name="banType">The ban type.</param>
    /// <param name="releaseTime">
    /// <c>releasetime</c>: the ban's length in seconds from now, as Alpaxis reads it (0 is a ban without an end, 100000000 or more
    /// too), or empty to leave it out: Alpaxis then takes the length of the ban's type, and bans nothing when it does not know the
    /// type (before 2026-11-19 a missing value was a ban without an end).
    /// </param>
    /// <param name="reason">The reason.</param>
    /// <returns>Whether it was sent.</returns>
    Task<bool> SetBanAsync(string target, string world, bool banned, string banType, string releaseTime, string reason);

    /// <summary>Sets a ban with PLI_RC_PLAYERBANSET.</summary>
    /// <param name="account">The account.</param>
    /// <param name="banned">Ban or unban.</param>
    /// <param name="reason">The reason.</param>
    /// <returns>Whether it was sent.</returns>
    Task<bool> SetLegacyPlayerBanAsync(string account, bool banned, string reason);

    // ---- Server settings ---------------------------------------------------------------------------------------------------

    /// <summary>Requests the server options.</summary>
    /// <returns>Whether it was sent.</returns>
    Task<bool> RequestServerOptionsAsync();

    /// <summary>
    /// Asks the game server for the account's own rights: the text <c>\u0047raalEngine,getmyrights</c> (needs no right). The session sends it
    /// by itself once its login is complete; the answer arrives as <see cref="MyRightsReceived"/>, and after the first request the server
    /// pushes the rights again whenever they change. An older server never answers.
    /// </summary>
    /// <returns>Whether it was sent.</returns>
    Task<bool> RequestMyRightsAsync();

    /// <summary>Uploads the server options.</summary>
    /// <param name="content">The options text.</param>
    /// <returns>Whether it was sent.</returns>
    Task<bool> UploadServerOptionsAsync(string content);

    /// <summary>Requests the server flags.</summary>
    /// <returns>Whether it was sent.</returns>
    Task<bool> RequestServerFlagsAsync();

    /// <summary>Uploads the server flags; blank lines are skipped.</summary>
    /// <param name="content">One flag per line.</param>
    /// <returns>Whether it was sent.</returns>
    Task<bool> UploadServerFlagsAsync(string content);

    /// <summary>Requests the folder configuration.</summary>
    /// <returns>Whether it was sent.</returns>
    Task<bool> RequestFolderConfigAsync();

    /// <summary>Uploads the folder configuration.</summary>
    /// <param name="content">The text.</param>
    /// <returns>Whether it was sent.</returns>
    Task<bool> UploadFolderConfigAsync(string content);

    /// <summary>Asks the server to reload a level.</summary>
    /// <param name="level">The level.</param>
    /// <returns>Whether it was sent.</returns>
    Task<bool> UpdateLevelAsync(string level);

    /// <summary>Asks the server to reload levels.</summary>
    /// <param name="levels">The levels (at most 0x6FFF).</param>
    /// <returns>Whether it was sent.</returns>
    Task<bool> UpdateLevelsAsync(IReadOnlyList<string> levels);

    /// <summary>Uploads a level into the folder of its path.</summary>
    /// <param name="levelPath"><c>folder/name</c> or a bare name.</param>
    /// <param name="content">The bytes.</param>
    /// <returns>Whether it was written.</returns>
    Task<bool> UploadLevelAsync(string levelPath, ReadOnlyMemory<byte> content);

    /// <summary>Downloads a level through the windows' file-browser view.</summary>
    /// <param name="levelPath"><c>folder/name</c> or a bare name.</param>
    /// <param name="cancellationToken">Cancels the wait.</param>
    /// <returns>The bytes, or <c>null</c>.</returns>
    Task<byte[]?> DownloadLevelAsync(string levelPath, CancellationToken cancellationToken = default);

    // ---- Private-message servers, IRC, server list ---------------------------------------------------------------------------

    /// <summary>Requests the simple server list from the list server through the game server.</summary>
    /// <returns>Whether it was sent.</returns>
    Task<bool> RequestServerListAsync();

    /// <summary>Requests the PM server list.</summary>
    /// <returns>Whether it was sent.</returns>
    Task<bool> RequestPmServerListAsync();

    /// <summary>Requests the PM guild list.</summary>
    /// <returns>Whether it was sent.</returns>
    Task<bool> RequestPmGuildListAsync();

    /// <summary>Asks for the players of a PM server.</summary>
    /// <param name="server">The server.</param>
    /// <returns>Whether it was sent.</returns>
    Task<bool> RequestPmServerPlayersAsync(string server);

    /// <summary>Stops listing a PM server's players.</summary>
    /// <param name="server">The server.</param>
    /// <returns>Whether it was sent.</returns>
    Task<bool> UnmapPmServerAsync(string server);

    /// <summary>Sends an IRC command.</summary>
    /// <param name="command">The command (<c>login</c>, <c>join</c>, <c>part</c>, <c>privmsg</c> ...).</param>
    /// <param name="parameters">Up to three parameters.</param>
    /// <returns>Whether it was sent.</returns>
    Task<bool> SendIrcTextAsync(string command, params string[] parameters);

    /// <summary>Logs in to IRC.</summary>
    /// <returns>Whether it was sent.</returns>
    Task<bool> IrcLoginAsync();

    /// <summary>Joins an IRC channel.</summary>
    /// <param name="channel">The channel.</param>
    /// <returns>Whether it was sent.</returns>
    Task<bool> IrcJoinAsync(string channel);

    /// <summary>Leaves an IRC channel.</summary>
    /// <param name="channel">The channel.</param>
    /// <returns>Whether it was sent.</returns>
    Task<bool> IrcPartAsync(string channel);

    // ---- NC: weapons, classes, NPCs, levels ---------------------------------------------------------------------------------

    /// <summary>Requests the weapon list.</summary>
    /// <returns>Whether it was sent.</returns>
    Task<bool> RequestWeaponListAsync();

    /// <summary>Requests a weapon's script.</summary>
    /// <param name="name">The weapon.</param>
    /// <returns>Whether it was sent.</returns>
    Task<bool> RequestWeaponScriptAsync(string name);

    /// <summary>Adds a weapon.</summary>
    /// <param name="name">The weapon.</param>
    /// <param name="image">The image.</param>
    /// <param name="script">The script.</param>
    /// <returns>Whether it was sent.</returns>
    Task<bool> AddWeaponAsync(string name, string image, string script);

    /// <summary>Saves a weapon.</summary>
    /// <param name="name">The weapon.</param>
    /// <param name="image">The image.</param>
    /// <param name="script">The script.</param>
    /// <returns>Whether it was sent.</returns>
    Task<bool> UpdateWeaponAsync(string name, string image, string script);

    /// <summary>Deletes a weapon.</summary>
    /// <param name="name">The weapon.</param>
    /// <returns>Whether it was sent.</returns>
    Task<bool> DeleteWeaponAsync(string name);

    /// <summary>Requests a class's script.</summary>
    /// <param name="name">The class.</param>
    /// <returns>Whether it was sent.</returns>
    Task<bool> RequestClassScriptAsync(string name);

    /// <summary>Adds a class.</summary>
    /// <param name="name">The class.</param>
    /// <param name="script">The script.</param>
    /// <returns>Whether it was sent.</returns>
    Task<bool> AddClassAsync(string name, string script);

    /// <summary>Saves a class.</summary>
    /// <param name="name">The class.</param>
    /// <param name="script">The script.</param>
    /// <returns>Whether it was sent.</returns>
    Task<bool> UpdateClassAsync(string name, string script);

    /// <summary>Deletes a class.</summary>
    /// <param name="name">The class.</param>
    /// <returns>Whether it was sent.</returns>
    Task<bool> DeleteClassAsync(string name);

    /// <summary>Requests an NPC's script.</summary>
    /// <param name="npcId">The NPC.</param>
    /// <returns>Whether it was sent.</returns>
    Task<bool> RequestNpcScriptAsync(int npcId);

    /// <summary>Saves an NPC's script.</summary>
    /// <param name="npcId">The NPC.</param>
    /// <param name="script">The script.</param>
    /// <returns>Whether it was sent.</returns>
    Task<bool> UpdateNpcScriptAsync(int npcId, string script);

    /// <summary>Requests an NPC's attributes.</summary>
    /// <param name="npcId">The NPC.</param>
    /// <returns>Whether it was sent.</returns>
    Task<bool> RequestNpcAttributesAsync(int npcId);

    /// <summary>Requests an NPC's flags.</summary>
    /// <param name="npcId">The NPC.</param>
    /// <returns>Whether it was sent.</returns>
    Task<bool> RequestNpcFlagsAsync(int npcId);

    /// <summary>Sets an NPC's flags.</summary>
    /// <param name="npcId">The NPC.</param>
    /// <param name="flags">One flag per line.</param>
    /// <returns>Whether it was sent.</returns>
    Task<bool> SetNpcFlagsAsync(int npcId, string flags);

    /// <summary>Resets an NPC.</summary>
    /// <param name="npcId">The NPC.</param>
    /// <returns>Whether it was sent.</returns>
    Task<bool> ResetNpcAsync(int npcId);

    /// <summary>Warps an NPC.</summary>
    /// <param name="npcId">The NPC.</param>
    /// <param name="x">X in tiles.</param>
    /// <param name="y">Y in tiles.</param>
    /// <param name="level">The level.</param>
    /// <returns>Whether it was sent.</returns>
    Task<bool> WarpNpcAsync(int npcId, double x, double y, string level);

    /// <summary>Deletes an NPC.</summary>
    /// <param name="npcId">The NPC.</param>
    /// <returns>Whether it was sent.</returns>
    Task<bool> DeleteNpcAsync(int npcId);

    /// <summary>Creates a database NPC.</summary>
    /// <returns>Whether it was sent.</returns>
    Task<bool> CreateNpcAsync(string name, int npcId, string type, string scripter, string level, string x, string y);

    /// <summary>Requests a level's local NPCs.</summary>
    /// <param name="level">The level.</param>
    /// <returns>Whether it was sent.</returns>
    Task<bool> RequestLocalNpcsAsync(string level);

    /// <summary>Requests the NC level list.</summary>
    /// <returns>Whether it was sent.</returns>
    Task<bool> RequestLevelListAsync();

    // ---- Raw ---------------------------------------------------------------------------------------------------------------

    /// <summary>Sends any packet on the RC connection.</summary>
    /// <param name="packetId">The id.</param>
    /// <param name="payload">The bytes after the id (no newline).</param>
    /// <returns>Whether it was sent.</returns>
    Task<bool> SendRawPacketAsync(int packetId, ReadOnlyMemory<byte> payload);

    /// <summary>Sends any packet on the NC connection.</summary>
    /// <param name="packetId">The id.</param>
    /// <param name="payload">The bytes after the id (no newline).</param>
    /// <returns>Whether it was sent.</returns>
    Task<bool> SendNcPacketAsync(int packetId, ReadOnlyMemory<byte> payload);
}
