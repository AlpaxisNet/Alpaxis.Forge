using Alpaxis.Forge.Protocol.Session;

namespace Alpaxis.Forge.Remote.Tools;

/// <summary>The outcome of an action in the program: success, or the message the agent sees.</summary>
/// <param name="Success">Whether it worked.</param>
/// <param name="Error">Why not, or empty.</param>
internal readonly record struct McpActionResult(bool Success, string Error)
{
	/// <summary>Success.</summary>
	public static McpActionResult Ok => new(true, string.Empty);

	/// <summary>A failure with a message.</summary>
	/// <param name="error">The message.</param>
	public static McpActionResult Fail(string error) => new(false, error);
}

/// <summary>The sign-in form, without its password.</summary>
/// <param name="Visible">Whether the form is shown.</param>
/// <param name="Account">The account name in the form.</param>
/// <param name="HasPassword">Whether a password is filled in.</param>
internal sealed record McpLoginState(bool Visible, string Account, bool HasPassword);

/// <summary>An open script editor.</summary>
/// <param name="Name">What names it (such as <c>Weapon: bow</c>, <c>Class: util</c>, <c>NPC: door</c>); unique.</param>
/// <param name="Active">Whether it is the tab in front.</param>
/// <param name="Modified">Whether it has unsaved changes.</param>
/// <param name="Text">The whole text, unsaved changes included.</param>
/// <param name="Selection">The selected text, or empty.</param>
internal sealed record McpScriptEditorInfo(string Name, bool Active, bool Modified, string Text, string Selection);

/// <summary>A connected server that tools act on.</summary>
/// <param name="ServerName">The server's name as the program shows it.</param>
/// <param name="Session">The connection in use now; read on the host's context only.</param>
/// <param name="Journal">The recent events of the server.</param>
internal sealed record McpSessionTarget(string ServerName, IRcSession Session, McpSessionJournal Journal);

/// <summary>What an edit function returns to <see cref="IMcpHost.UpdateScriptEditorAsync"/>: the new text, or why it stays as it is.</summary>
/// <param name="NewText">The new text, or <c>null</c> when <paramref name="Error"/> is set.</param>
/// <param name="Error">Why nothing changes, or <c>null</c>.</param>
internal sealed record McpTextEdit(string? NewText, string? Error)
{
	/// <summary>Replaces the text by <paramref name="text"/>.</summary>
	/// <param name="text">The new text.</param>
	public static McpTextEdit Replace(string text) => new(text, null);

	/// <summary>Leaves the text and reports <paramref name="error"/>.</summary>
	/// <param name="error">The message.</param>
	public static McpTextEdit Refuse(string error) => new(null, error);
}

/// <summary>What an agent wants to do with a script, for the question to the user.</summary>
internal enum McpScriptAction
{
	/// <summary>Change an open editor and leave it unsaved.</summary>
	Edit,

	/// <summary>Save an open editor.</summary>
	SaveApply,

	/// <summary>Write a script to the server without an editor.</summary>
	Write,

	/// <summary>Delete a script on the server; asked every time.</summary>
	Delete,
}

/// <summary>The user's answer to a question.</summary>
internal enum McpApproval
{
	/// <summary>Deny.</summary>
	Deny,

	/// <summary>Allow once.</summary>
	AllowOnce,

	/// <summary>Always allow scripts of this type.</summary>
	AlwaysAllow,
}

/// <summary>What the server tools do inside the running program. Every method is called on the interface thread.</summary>
internal interface IMcpHost
{
	/// <summary>The names of the connected servers, the selected one first.</summary>
	Task<IReadOnlyList<string>> ListConnectionsAsync();

	/// <summary>The state of the sign-in form, never the password.</summary>
	Task<McpLoginState> GetLoginStateAsync();

	/// <summary>Signs in with a saved account and its saved password.</summary>
	/// <param name="account">The account, or empty for the one in the form.</param>
	/// <param name="listServer">A part of the name or address of the list server the account is kept for, or empty.</param>
	Task<McpActionResult> SubmitLoginAsync(string account, string listServer);

	/// <summary>The names of the servers of the last server list received.</summary>
	Task<IReadOnlyList<string>> ListServersAsync();

	/// <summary>Connects a server of the last server list received.</summary>
	/// <param name="server">The server name.</param>
	/// <param name="replace">Whether the present connection ends first.</param>
	Task<McpActionResult> ConnectServerAsync(string server, bool replace);

	/// <summary>The open script editors.</summary>
	Task<IReadOnlyList<McpScriptEditorInfo>> ListScriptEditorsAsync();

	/// <summary>Changes the text of an open editor as one undoable step and leaves it unsaved.</summary>
	/// <param name="editor">The editor name.</param>
	/// <param name="edit">Computes the new text from the current one.</param>
	Task<McpActionResult> UpdateScriptEditorAsync(string editor, Func<string, McpTextEdit> edit);

	/// <summary>Saves an open editor.</summary>
	/// <param name="editor">The editor name.</param>
	Task<McpActionResult> SaveScriptEditorAsync(string editor);

	/// <summary>The connected server of a name (case ignored), or the selected one when it is empty; <c>null</c> when there is none.</summary>
	/// <param name="server">The server name, or empty.</param>
	Task<McpSessionTarget?> FindSessionAsync(string server);

	/// <summary>Does what typing a line into the chat field does, the program's own commands included.</summary>
	/// <param name="target">The server.</param>
	/// <param name="text">The line.</param>
	Task<McpActionResult> EnterChatLineAsync(McpSessionTarget target, string text);

	/// <summary>Opens the editor of a weapon, class or NPC.</summary>
	/// <param name="target">The server.</param>
	/// <param name="kind"><c>weapon</c>, <c>class</c> or <c>npc</c>.</param>
	/// <param name="name">The name.</param>
	/// <param name="npcId">The NPC id, or 0.</param>
	Task<McpActionResult> OpenScriptEditorAsync(McpSessionTarget target, string kind, string name, int npcId);

	/// <summary>Claims the next answer of a kind about a key, so that the program does not show it by itself. Called before the request is sent.</summary>
	/// <param name="target">The server.</param>
	/// <param name="kind">The kind of answer: <c>account</c>, <c>rights</c>, <c>attributes</c>, <c>comments</c>, <c>profile</c>, <c>ban</c>, <c>banhistory</c>, <c>staffactivity</c>, <c>accountlist</c> or <c>localnpcs</c>.</param>
	/// <param name="key">What it is about, or <c>*</c>.</param>
	/// <returns>Dispose it when the answer arrived or the wait ended.</returns>
	IDisposable ClaimAnswer(McpSessionTarget target, string kind, string key);

	/// <summary>Asks the user whether an action is allowed.</summary>
	/// <param name="description">What the agent wants.</param>
	/// <param name="cancellationToken">Cancelled when the call was given up, which takes the question away.</param>
	Task<bool> ApproveAsync(string description, CancellationToken cancellationToken);

	/// <summary>Asks the user about a script; "always allow" is offered when <paramref name="scriptType"/> is not empty.</summary>
	/// <param name="action">What is done with it.</param>
	/// <param name="editor">The script.</param>
	/// <param name="scriptType"><c>Weapon</c>, <c>Class</c>, <c>NPC</c> or empty.</param>
	/// <param name="cancellationToken">Cancelled when the call was given up, which takes the question away.</param>
	Task<McpApproval> ApproveScriptAsync(McpScriptAction action, string editor, string scriptType, CancellationToken cancellationToken);
}
