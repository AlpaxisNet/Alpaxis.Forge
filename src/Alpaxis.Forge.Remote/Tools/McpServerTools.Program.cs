using System.Text.Json;

namespace Alpaxis.Forge.Remote.Tools;

internal static partial class McpServerTools
{
	public static async Task<string> StatusAsync(McpToolContext c)
	{
		IReadOnlyList<string> connected = await c.Host.ListConnectionsAsync().ConfigureAwait(true);
		McpLocalFiles local = c.Services.LocalFiles(c.Options);
		return JsonText.Write(writer =>
		{
			writer.WriteStartObject();
			writer.WriteNumber("processId", c.Services.ProcessId);
			writer.WriteBoolean("serverConnected", connected.Count > 0);
			McpJson.Text(writer, "server", connected.Count > 0 ? connected[0] : string.Empty);
			McpJson.Text(writer, "serverScope", c.Options.McpServerScope);
			McpJson.Text(writer, "workspace", local.Workspace);
			McpJson.Strings(writer, "localRoots", local.Roots);
			McpJson.Text(writer, "backups", c.Services.Backups.Root);
			writer.WriteBoolean("approvals", c.AsksApproval);
			writer.WriteBoolean("bypass", c.Options.McpBypass);
			writer.WriteEndObject();
		});
	}

	public static async Task<string> ListConnectionsAsync(McpToolContext c) => Names(await c.Host.ListConnectionsAsync().ConfigureAwait(true));

	public static async Task<string> ListServersAsync(McpToolContext c) => Names(await c.Host.ListServersAsync().ConfigureAwait(true));

	public static async Task<string> LoginStatusAsync(McpToolContext c)
	{
		McpLoginState login = await c.Host.GetLoginStateAsync().ConfigureAwait(true);
		return JsonText.Write(writer =>
		{
			writer.WriteStartObject();
			writer.WriteBoolean("visible", login.Visible);
			McpJson.Text(writer, "account", login.Account);
			writer.WriteBoolean("hasPassword", login.HasPassword);
			writer.WriteEndObject();
		});
	}

	public static async Task<string> SubmitLoginAsync(McpToolContext c)
	{
		await c.ApproveAsync("Sign in with a saved account" + (c.Args.String("account") is { Length: > 0 } account ? ": " + account : string.Empty)).ConfigureAwait(true);
		return Done(await c.Host.SubmitLoginAsync(c.Args.String("account"), c.Args.String("listServer")).ConfigureAwait(true), "Signed in; rc_list_servers names the servers.");
	}

	public static async Task<string> ConnectServerAsync(McpToolContext c)
	{
		string server = c.Args.RequiredString("server");
		if (c.Options.McpServerScope.Length > 0 && !string.Equals(server, c.Options.McpServerScope, StringComparison.OrdinalIgnoreCase)) throw new McpScopeException();
		bool replace = string.Equals(c.Args.String("mode"), "replace", StringComparison.OrdinalIgnoreCase);
		await c.ApproveAsync((replace ? "Switch the connection to " : "Connect to ") + server).ConfigureAwait(true);
		return Done(await c.Host.ConnectServerAsync(server, replace).ConfigureAwait(true), "Connected to " + server + ".");
	}

	public static async Task<string> SendChatAsync(McpToolContext c)
	{
		string text = c.Args.RequiredString("text");
		c.RequireRc();
		await c.ApproveAsync("Send to the staff chat of " + c.Server + ":\n" + McpToolContext.Whole(text)).ConfigureAwait(true);
		McpToolContext.Sent(await c.Session.SendRcChatAsync(text).ConfigureAwait(true), c.Session, "The staff chat");
		return Status("Sent.");
	}

	public static async Task<string> ListScriptEditorsAsync(McpToolContext c) => Editors(await c.Host.ListScriptEditorsAsync().ConfigureAwait(true), false);

	public static async Task<string> ReadScriptEditorAsync(McpToolContext c) => Editors([await FindEditorAsync(c).ConfigureAwait(true)], true);

	public static async Task<string> ReadScriptLinesAsync(McpToolContext c)
	{
		McpScriptEditorInfo editor = await FindEditorAsync(c).ConfigureAwait(true);
		return McpEditorText.EditorLineRange(editor.Text, c.Args.Int("start", 1), c.Args.Int("end", 200));
	}

	public static async Task<string> SearchScriptEditorAsync(McpToolContext c)
	{
		McpScriptEditorInfo editor = await FindEditorAsync(c).ConfigureAwait(true);
		return McpEditorText.EditorSearch(editor.Text, c.Args.RequiredString("query"), c.Args.Bool("caseSensitive", false), c.Args.Int("contextLines", 0));
	}

	public static async Task<string> ReplaceScriptTextAsync(McpToolContext c)
	{
		string expected = c.Args.RequiredString("expected");
		if (!c.Args.TryString("replacement", out string replacement)) throw new McpToolException("The argument \"replacement\" is required (a string).");
		McpScriptEditorInfo editor = await FindEditorAsync(c).ConfigureAwait(true);
		await ApproveEditorAsync(c, McpScriptAction.Edit, editor.Name).ConfigureAwait(true);
		return Done(await c.Host.UpdateScriptEditorAsync(editor.Name, current => McpEditorText.TryGuardedReplace(current, expected, replacement, out string edited, out string error) ? McpTextEdit.Replace(edited) : McpTextEdit.Refuse(error)).ConfigureAwait(true), "Edited; the change is not saved.");
	}

	public static async Task<string> WriteScriptEditorAsync(McpToolContext c)
	{
		if (!c.Args.TryString("text", out string text)) throw new McpToolException("The argument \"text\" is required (a string).");
		McpScriptEditorInfo editor = await FindEditorAsync(c).ConfigureAwait(true);
		await ApproveEditorAsync(c, McpScriptAction.Edit, editor.Name).ConfigureAwait(true);
		return Done(await c.Host.UpdateScriptEditorAsync(editor.Name, _ => McpTextEdit.Replace(text)).ConfigureAwait(true), "Edited; the change is not saved.");
	}

	public static async Task<string> SaveScriptEditorAsync(McpToolContext c)
	{
		McpScriptEditorInfo editor = await FindEditorAsync(c).ConfigureAwait(true);
		await ApproveEditorAsync(c, McpScriptAction.SaveApply, editor.Name).ConfigureAwait(true);
		return Done(await c.Host.SaveScriptEditorAsync(editor.Name).ConfigureAwait(true), "Saved.");
	}

	private static Task ApproveEditorAsync(McpToolContext c, McpScriptAction action, string editor)
	{
		string type = McpEditorText.ScriptTypeOf(editor);
		return c.ApproveScriptAsync(action, type, type.Length > 0 ? editor[(type.Length + 2)..] : editor);
	}

	private static async Task<McpScriptEditorInfo> FindEditorAsync(McpToolContext c)
	{
		string name = c.Args.RequiredString("editor");
		return (await c.Host.ListScriptEditorsAsync().ConfigureAwait(true)).FirstOrDefault(editor => string.Equals(editor.Name, name, StringComparison.Ordinal))
			?? throw new McpToolException("Script editor is not open: " + name + " (rc_list_script_editors lists them).");
	}

	private static string Done(McpActionResult result, string success) => result.Success ? Status(success) : throw new McpToolException(result.Error);

	private static string Names(IReadOnlyList<string> values) => JsonText.Write(writer =>
	{
		writer.WriteStartArray();
		foreach (string value in values) writer.WriteStringValue(JsonText.Clean(value));
		writer.WriteEndArray();
	});

	private static string Editors(IReadOnlyList<McpScriptEditorInfo> editors, bool text) => JsonText.Write(writer =>
	{
		writer.WriteStartArray();
		foreach (McpScriptEditorInfo editor in editors)
		{
			writer.WriteStartObject();
			McpJson.Text(writer, "name", editor.Name);
			writer.WriteBoolean("active", editor.Active);
			writer.WriteBoolean("modified", editor.Modified);
			writer.WriteNumber("length", editor.Text.Length);
			if (text) McpJson.Text(writer, "text", editor.Text);
			if (text) McpJson.Text(writer, "selection", editor.Selection);
			writer.WriteEndObject();
		}
		writer.WriteEndArray();
	});
}
