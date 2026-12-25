using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using Alpaxis.Forge.Geometry;
using Alpaxis.Forge.Mcp;
using Alpaxis.Forge.Protocol.Session;
using Alpaxis.Forge.Remote;
using Alpaxis.Forge.Remote.Tools;
using Alpaxis.Forge.Scripts;
using Alpaxis.Forge.UI.Toolkit;

namespace Alpaxis.Forge.UI.App;

public sealed partial class ForgeEditor
{
	private const int ServerToolTimeout = 16 * 60 * 1000;
	private static readonly TimeSpan SignInWait = TimeSpan.FromSeconds(60);
	private static readonly TimeSpan QuestionRest = TimeSpan.FromMilliseconds(400);
	private static readonly (string Option, McpToolGroup Group)[] ToolGroups =
	[
		("mcpread", McpToolGroup.Read), ("mcpwrite", McpToolGroup.Write), ("mcpserver", McpToolGroup.Server), ("mcplogin", McpToolGroup.Login), ("mcpwindows", McpToolGroup.Windows), ("mcpadmin", McpToolGroup.Admin),
	];
	private readonly Dictionary<string, McpSessionJournal> _journals = [];
	private readonly Queue<ToolQuestion> _questions = new();
	private readonly ScrollState _questionScroll = new();
	private McpToolRunner? _serverTools;
	private McpToolOptions _toolOptions = new();

	/// <summary>A change an agent asked for that waits for the user's answer.</summary>
	private sealed record ToolQuestion(string Title, string Text, string Type, TaskCompletionSource<McpApproval> Answer)
	{
		/// <summary>When it was first shown, so that a click meant for what was there before does not answer it.</summary>
		public DateTime? Shown { get; set; }
	}

	/// <summary>Whether the server tools go to a running Remote Control, because the studio itself is not connected.</summary>
	private bool RelaysServerTools => _servers.Count == 0 && McpServerOfHost?.Config().RemoteControl.Enabled == true;

	private McpToolOptions ReadToolOptions()
	{
		Logins?.LoadOptions();
		return _toolOptions = Logins is { } logins ? McpToolOptions.Read(logins.FindOption) : new McpToolOptions();
	}

	private void RegisterServerTools(McpRegistry registry)
	{
		if (Logins is not { } logins)
			return;
		var services = new McpToolServices(new McpBackupStore(Path.Combine(logins.Folder, "mcp-backups")), Path.Combine(logins.Folder, "mcp-files"), type => KeepToolOption("mcpapprove" + type.ToLowerInvariant(), true),
			Environment.ProcessId, Path.Combine(AppContext.BaseDirectory, "gs2-reference"), new McpScriptApi(Path.Combine(logins.Folder, "cache", "studio-scriptapi.json")));
		_serverTools = new McpToolRunner(new ServerToolHost(this), ReadToolOptions, services, Path.Combine(logins.Folder, "mcp-audit.log"));
		ReadToolOptions();
		registry.Offered = name => !McpTools.TryGet(name, out var tool) || McpTools.Allowed(tool.Group, _toolOptions);
		foreach (var tool in McpTools.All)
		{
			var definition = JsonNode.Parse(tool.Json)!;
			var name = tool.Name;
			registry.Define(name, name, definition["description"]!.GetValue<string>(), definition["inputSchema"]!.ToJsonString(), async (args, ct) =>
			{
				if (RelaysServerTools)
					return new McpResult { Raw = (await McpRc(name, args.Json.DeepClone()).ConfigureAwait(true)).Raw };
				var answer = await RunServerToolAsync(name, args.Json, ct).ConfigureAwait(true);
				return answer.Failed ? throw new McpToolError(answer.Text) : answer.Text;
			}, true, ServerToolTimeout, definition["annotations"]!.ToJsonString(), true);
		}
	}

	/// <summary>Runs a server tool on the studio's own connection, on the interface thread.</summary>
	private async Task<McpAnswer> RunServerToolAsync(string tool, JsonNode? arguments, CancellationToken ct)
	{
		if (_serverTools is not { } runner)
			return new McpAnswer("The server tools are not available here.", McpToolRunner.TurnedOff, true);
		using var given = JsonDocument.Parse((arguments ?? new JsonObject()).ToJsonString());
		McpAnswer? answer = null;
		async Task Work() => answer = await runner.RunAsync(tool, given.RootElement, ct).ConfigureAwait(true);
		await (McpRegistryOfHost?.Guard is { } guard ? guard(Work) : Work()).ConfigureAwait(true);
		return answer!;
	}

	private McpRemoteStatus OwnServerTools() => new() { Enabled = true, Connected = _serverTools is not null, Tools = _serverTools?.Allowed() ?? [], Error = _serverTools is null ? "the server tools are not available here" : "" };

	private bool KeepToolOption(string name, bool on) => KeepToolOption(name, on ? "true" : "false");

	/// <summary>Changes an option of the server tools and offers agents the tools it allows.</summary>
	private bool KeepToolOption(string name, string value)
	{
		try
		{
			Logins?.SetOption(name, value);
		}
		catch (IOException failure)
		{
			_status = failure.Message;
			return false;
		}
		ReadToolOptions();
		if (_mcpHost is { } host)
			host.McpRegistry.Serve(host.McpServer);
		return true;
	}

	private void AllowToolGroup(McpToolGroup group, string option, bool on)
	{
		if (_toolOptions.McpFullControl)
		{
			foreach (var (other, _) in ToolGroups)
				if (other != option && !KeepToolOption(other, true))
					return;
			if (!KeepToolOption("mcpfullcontrol", false))
				return;
		}
		KeepToolOption(option, on);
	}

	private async Task<McpApproval> AskUser(string title, string text, string type, CancellationToken ct)
	{
		var question = new ToolQuestion(title, text, type, new TaskCompletionSource<McpApproval>(TaskCreationOptions.RunContinuationsAsynchronously));
		_questions.Enqueue(question);
		Host.RequestFrame();
		using var given = ct.Register(() =>
		{
			question.Answer.TrySetCanceled(ct);
			Host.RequestFrame();
		});
		return await question.Answer.Task.ConfigureAwait(true);
	}

	/// <summary>Draws the change an agent waits to make, whole, with the answers the user can give.</summary>
	private void DrawToolQuestion(UiContext c, RectI window)
	{
		while (_questions.TryPeek(out var given) && given.Answer.Task.IsCompleted)
			_questions.Dequeue();
		if (!_questions.TryPeek(out var question))
			return;
		question.Shown ??= DateTime.UtcNow;
		ModalBlockOnly(c, window);
		var lineH = c.Dp(17);
		var width = Math.Min(c.Dp(640), window.Dx - c.Dp(40));
		var rows = c.WrapFast(question.Text.Replace("\t", "  ", StringComparison.Ordinal), 12, "monospace", width - c.Dp(56));
		var textH = Math.Min(rows.Count * lineH + c.Dp(16), window.Dy - c.Dp(170));
		var r = Centered(window, width, textH + c.Dp(108));
		c.MarkRect("toolQuestion", r);
		c.Fill(r, c.Th.DialogBg);
		c.Stroke(r, 1, c.Th.BorderHover);
		var from = _servers.Count == 1 ? "An agent asks — " + _servers[0].Name : "An agent asks";
		c.TextMid(RectI.From(r.Min.X + c.Dp(16), r.Min.Y + c.Dp(6), r.Max.X - c.Dp(16), r.Min.Y + c.Dp(26)), from, 11, c.Th.TextDim, TextAlign.Start);
		c.TextMid(RectI.From(r.Min.X + c.Dp(16), r.Min.Y + c.Dp(24), r.Max.X - c.Dp(16), r.Min.Y + c.Dp(48)), question.Title, 13, c.Th.Text, TextAlign.Start);
		var body = RectI.From(r.Min.X + c.Dp(14), r.Min.Y + c.Dp(52), r.Max.X - c.Dp(14), r.Min.Y + c.Dp(52) + textH);
		c.Fill(body, c.Th.PanelDark);
		var content = rows.Count * lineH + c.Dp(16);
		_questionScroll.Offset = Clamp(_questionScroll.Offset + Area("toolQuestion.text").UpdateScroll(c.Frame, body), 0, Math.Max(0, content - body.Dy));
		c.WithClip(body, () =>
		{
			for (var row = Math.Max(0, (_questionScroll.Offset - c.Dp(8)) / lineH); row < rows.Count; row++)
			{
				var y = body.Min.Y + c.Dp(8) + row * lineH - _questionScroll.Offset;
				if (y > body.Max.Y)
					break;
				c.TextFont(RectI.From(body.Min.X + c.Dp(8), y, body.Max.X, y + lineH), rows[row], 12, "monospace", c.Th.Text, TextAlign.Start);
			}
		});
		ScrollBar(c, "toolQuestion.bar", body, _questionScroll, content, false);
		var x = r.Max.X - c.Dp(14);
		void Answer(string id, string label, McpApproval answer)
		{
			var wide = c.Measure(label, c.Metrics.BodySize, c.Metrics.FontName, 1 << 20, TextAlign.Start).X + c.Dp(28);
			var place = RectI.From(x - wide, r.Max.Y - c.Dp(40), x, r.Max.Y - c.Dp(12));
			x = place.Min.X - c.Dp(8);
			c.MarkRect(id, place);
			if (!c.Button(Bs(id), place, label, new ButtonOptions { Kind = ButtonKind.Dialog }) || DateTime.UtcNow - question.Shown < QuestionRest)
				return;
			_questionScroll.Offset = 0;
			question.Answer.TrySetResult(answer);
			c.Invalidate();
		}
		Answer("toolQuestion.deny", "Deny", McpApproval.Deny);
		Answer("toolQuestion.allow", "Allow once", McpApproval.AllowOnce);
		if (question.Type != "")
			Answer("toolQuestion.always", "Always allow " + question.Type.ToLowerInvariant() switch { "class" => "classes", "npc" => "NPC scripts", _ => "weapons" }, McpApproval.AlwaysAllow);
	}

	private Doc? ScriptDocOf(string editor) => Docs.FirstOrDefault(doc => doc.Script is not null && EditorName(doc) == editor);

	/// <summary>The name agents use for an open script; one that is open from several servers also names its server, and equal names get a number.</summary>
	private string EditorName(Doc doc)
	{
		string Plain(Doc of) => of.Script!.Remote?.Kind switch
		{
			ScriptKind.Weapon => "Weapon: ",
			ScriptKind.Class => "Class: ",
			ScriptKind.Npc => "NPC: ",
			_ => "",
		} + NameOf(of) + (of.Script.Server != "" && Docs.Any(other => other.Script is { Remote: { } remote } script && script.Server != of.Script.Server && (remote.Kind, NameOf(other)) == (of.Script.Remote?.Kind, NameOf(of))) ? " on " + of.Script.Server : "");
		var name = Plain(doc);
		var before = Docs.TakeWhile(other => other != doc).Count(other => other.Script is not null && Plain(other) == name);
		return before == 0 ? name : name + " (" + (before + 1).ToString(System.Globalization.CultureInfo.InvariantCulture) + ")";
	}

	/// <summary>Registers the tools that act on a server.</summary>
	private sealed class ServerToolSet(ForgeEditor editor) : IMcpToolSet
	{
		public void Register(McpRegistry registry) => editor.RegisterServerTools(registry);
	}

	/// <summary>Does what the server tools ask of the studio.</summary>
	private sealed class ServerToolHost(ForgeEditor app) : IMcpHost
	{
		public Task<IReadOnlyList<string>> ListConnectionsAsync() => Task.FromResult<IReadOnlyList<string>>([.. app._servers.Where(tab => tab.Connection.IsOpen).OrderBy(tab => tab != app._tab).Select(tab => tab.Name)]);

		public Task<McpLoginState> GetLoginStateAsync() => Task.FromResult(new McpLoginState(app.ShowSignIn, app._account, app._password != ""));

		public Task<IReadOnlyList<string>> ListServersAsync() => Task.FromResult<IReadOnlyList<string>>([.. app._signServers.Select(server => server.DisplayName)]);

		public async Task<McpActionResult> SubmitLoginAsync(string account, string listServer)
		{
			var logins = app.Logins!;
			logins.Load();
			var chosen = logins.Selected?.Id;
			var found = logins.Accounts.Where(saved => saved.HasPassword && (account == "" ? listServer != "" || saved.Id == chosen : saved.Name.Equals(account, StringComparison.OrdinalIgnoreCase)))
				.FirstOrDefault(saved => listServer == "" || logins.PlaceOf(saved).Label.Contains(listServer, StringComparison.OrdinalIgnoreCase));
			if (found is null)
				return McpActionResult.Fail(logins.Problem != "" ? logins.Problem : "No saved account with a password fits. The user signs in once with \"Remember\" ticked.");
			app.UseAccount(found);
			return await EndAsync().ConfigureAwait(true);
		}

		public async Task<McpActionResult> ConnectServerAsync(string server, bool replace)
		{
			if (app._signServers.FirstOrDefault(known => known.DisplayName.Equals(server, StringComparison.OrdinalIgnoreCase) || known.Name.Equals(server, StringComparison.OrdinalIgnoreCase)) is not { } info)
				return McpActionResult.Fail("The server is not in the last server list: " + server + (app._signServers.Count == 0 ? " (rc_submit_login receives it)." : " (rc_list_servers names them)."));
			if (app.ServerNamed(info.DisplayName) is { IsOpen: true })
				return McpActionResult.Fail("The studio is already connected to " + info.DisplayName + ".");
			var before = replace ? app._tab : null;
			app.ConnectTo(info, true);
			var end = await EndAsync().ConfigureAwait(true);
			if (end.Success && before is not null && before.Name != info.DisplayName)
				app.CloseServer(before);
			return end;
		}

		private async Task<McpActionResult> EndAsync()
		{
			var end = DateTime.UtcNow + SignInWait;
			while (app._signBusy != "" && DateTime.UtcNow < end)
				await Task.Delay(50).ConfigureAwait(true);
			return app._signBusy != "" ? McpActionResult.Fail("There was no answer within a minute.") : app._signError != "" ? McpActionResult.Fail(app._signError) : McpActionResult.Ok;
		}

		public Task<IReadOnlyList<McpScriptEditorInfo>> ListScriptEditorsAsync() => Task.FromResult<IReadOnlyList<McpScriptEditorInfo>>(
			[.. app.Docs.Where(doc => doc.Script is not null).Select(doc => new McpScriptEditorInfo(app.EditorName(doc), app.Active >= 0 && app.Active < app.Docs.Count && app.Docs[app.Active] == doc, doc.Script!.Dirty, doc.Script.Editor.Text, doc.Script.Editor.Editor.SelectedText))]);

		public Task<McpActionResult> UpdateScriptEditorAsync(string editor, Func<string, McpTextEdit> edit)
		{
			if (app.ScriptDocOf(editor) is not { } doc)
				return Task.FromResult(McpActionResult.Fail("Script editor is not open: " + editor));
			var state = doc.Script!.Editor;
			var change = edit(state.Text);
			if (change.Error is not null)
				return Task.FromResult(McpActionResult.Fail(change.Error));
			var text = change.NewText!.Replace("\r\n", "\n", StringComparison.Ordinal);
			if (text == state.Text)
				return Task.FromResult(McpActionResult.Ok);
			state.Editor.Replace(0, state.Text.Length, text, false);
			state.Tokens = doc.Script.Plain ? TextColors(doc.Script.Path, text) : ScriptHighlighter.Highlight(text);
			doc.Script.Dirty = true;
			doc.Title = "*" + NameOf(doc);
			app.Host.RequestFrame();
			return Task.FromResult(McpActionResult.Ok);
		}

		public async Task<McpActionResult> SaveScriptEditorAsync(string editor)
		{
			if (app.ScriptDocOf(editor) is not { } doc)
				return McpActionResult.Fail("Script editor is not open: " + editor);
			if (ServerPath.TryParse(doc.Script!.Path, out _, out var file) && ServerTexts.Is(file))
				return McpActionResult.Fail(file + " is saved by the user, or written with rc_write_server_text or rc_npc_action.");
			try
			{
				if (doc.Script!.Owner is not null)
					app.SaveScriptDoc(doc, doc.Script);
				else
					await app.SaveTextAsync(doc, doc.Script, false).ConfigureAwait(true);
				return McpActionResult.Ok;
			}
			catch (Exception failure) when (failure is IOException or UnauthorizedAccessException)
			{
				return McpActionResult.Fail(failure.Message);
			}
		}

		public Task<McpSessionTarget?> FindSessionAsync(string server) =>
			Task.FromResult((server == "" ? app.Server : app._servers.Find(tab => tab.Name.Equals(server, StringComparison.OrdinalIgnoreCase))?.Connection) is { IsOpen: true } open ? open.Tools : null);

		public async Task<McpActionResult> EnterChatLineAsync(McpSessionTarget target, string text) =>
			app.ServerNamed(target.ServerName) is { } open && open.Tools == target && await open.EnterAsync(text).ConfigureAwait(true) ? McpActionResult.Ok : McpActionResult.Fail("The line was not sent.");

		public Task<McpActionResult> OpenScriptEditorAsync(McpSessionTarget target, string kind, string name, int npcId)
		{
			var wanted = kind switch { "weapon" => ScriptKind.Weapon, "class" => ScriptKind.Class, _ => ScriptKind.Npc };
			if (app.ServerNamed(target.ServerName) is not { } open || open.Scripts(wanted).FirstOrDefault(script => wanted == ScriptKind.Npc ? script.Id == npcId : script.Name == name) is not { } found)
				return Task.FromResult(McpActionResult.Fail("The server has no such script: " + name));
			app.OpenServerScript(found, null, open);
			return Task.FromResult(McpActionResult.Ok);
		}

		public IDisposable ClaimAnswer(McpSessionTarget target, string kind, string key) => app.ServerNamed(target.ServerName) is { } open && open.Tools == target ? open.Claims.Claim(kind, key) : new Claim();

		public async Task<bool> ApproveAsync(string description, CancellationToken cancellationToken) => await app.AskUser("Allow this?", description, "", cancellationToken).ConfigureAwait(true) != McpApproval.Deny;

		public Task<McpApproval> ApproveScriptAsync(McpScriptAction action, string editor, string scriptType, CancellationToken cancellationToken) => app.AskUser(action switch
		{
			McpScriptAction.Edit => "Edit this open script without saving it?",
			McpScriptAction.SaveApply => "Save this open script?",
			McpScriptAction.Write => "Write this script to the server?",
			_ => "Delete this script on the server?",
		}, editor, scriptType, cancellationToken);

		private sealed class Claim : IDisposable
		{
			public void Dispose()
			{
			}
		}
	}
}
