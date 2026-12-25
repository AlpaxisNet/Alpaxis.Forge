using System.Text.Json;
using Alpaxis.Forge.Remote.Intelligence;

namespace Alpaxis.Forge.Remote.Tools;

/// <summary>What a server tool answered.</summary>
/// <param name="Text">The result, or why it failed.</param>
/// <param name="Code">0, or the error code of a refusal: turned off, denied by the user, or outside the server scope.</param>
/// <param name="Failed">Whether it failed.</param>
internal sealed record McpAnswer(string Text, int Code, bool Failed);

/// <summary>Runs the server tools: checks the permission and the server scope, runs the tool and keeps a log of the calls. Used on the interface thread.</summary>
internal sealed class McpToolRunner(IMcpHost host, Func<McpToolOptions> options, McpToolServices services, string auditFile, Func<DateTimeOffset>? clock = null)
{
	/// <summary>The tool is turned off.</summary>
	public const int TurnedOff = -32602;

	/// <summary>The user denied the action.</summary>
	public const int Denied = -32002;

	/// <summary>The server is outside the scope.</summary>
	public const int OutOfScope = -32003;

	/// <summary>The arguments cannot be read.</summary>
	public const int Malformed = -32700;

	private const long AuditLimit = 1 << 20;

	/// <summary>The names of the tools the options allow now.</summary>
	public IReadOnlyList<string> Allowed()
	{
		McpToolOptions now = options();
		return [.. McpTools.All.Where(tool => McpTools.Allowed(tool.Group, now)).Select(tool => tool.Name)];
	}

	/// <summary>Runs a tool; a failure is in the answer, not thrown.</summary>
	/// <param name="name">The tool.</param>
	/// <param name="arguments">Its arguments.</param>
	/// <param name="token">Cancelled when the caller gives up.</param>
	public async Task<McpAnswer> RunAsync(string name, JsonElement arguments, CancellationToken token)
	{
		McpToolOptions now = options();
		if (!McpTools.TryGet(name, out McpToolDefinition? tool)) return new McpAnswer("Unknown tool: " + name, TurnedOff, true);
		if (!McpTools.Allowed(tool.Group, now))
		{
			Audit(now, name, "scope-disabled");
			return new McpAnswer("The tool is turned off. Only the user can allow it, in the MCP window of the studio under \"" + McpTools.Label(tool.Group) + "\".", TurnedOff, true);
		}
		if (!McpArguments.IsWellFormed(arguments)) return new McpAnswer("The arguments hold text that is not valid Unicode.", Malformed, true);
		try
		{
			var args = new McpArguments(arguments);
			string server = args.String("server");
			McpSessionTarget? target = tool.Session == McpSessionUse.None ? null : await host.FindSessionAsync(server).ConfigureAwait(true);
			if (tool.Session == McpSessionUse.Required && target is null)
				throw new McpToolException(server.Length == 0 ? "No connected RC server session: connect one (rc_connect_server) or name it in server." : "Connected RC server session not found: " + server + " (rc_list_connections lists them).");
			if (tool.Session == McpSessionUse.Required && target is not null && now.McpServerScope.Length > 0 && !string.Equals(target.ServerName, now.McpServerScope, StringComparison.OrdinalIgnoreCase))
				throw new McpScopeException();
			string text = await tool.Run(new McpToolContext(host, args, now, target, services, token, TimeSpan.FromSeconds(tool.TimeoutSeconds))).ConfigureAwait(true);
			Audit(now, name, "ok");
			return new McpAnswer(text, 0, false);
		}
		catch (McpToolException exception)
		{
			Audit(now, name, "failed");
			return new McpAnswer(exception.Message, 0, true);
		}
		catch (McpDeniedException exception)
		{
			Audit(now, name, "approval-denied");
			return new McpAnswer(exception.Message, Denied, true);
		}
		catch (McpScopeException exception)
		{
			Audit(now, name, "server-scope-denied");
			return new McpAnswer(exception.Message, OutOfScope, true);
		}
		catch (OperationCanceledException)
		{
			Audit(now, name, "cancelled");
			return new McpAnswer("The call was cancelled.", 0, true);
		}
	}

	/// <summary>The log of the calls.</summary>
	public string AuditFile => auditFile;

	private void Audit(McpToolOptions now, string tool, string outcome)
	{
		if (!now.McpAudit || auditFile.Length == 0) return;
		string line = JsonText.Write(writer =>
		{
			writer.WriteStartObject();
			writer.WriteNumber("time", (clock?.Invoke() ?? DateTimeOffset.UtcNow).ToUnixTimeSeconds());
			writer.WriteString("method", "tools/call");
			writer.WriteString("tool", JsonText.Clean(tool));
			writer.WriteString("outcome", outcome);
			writer.WriteEndObject();
		});
		Failures.Contain(() =>
		{
			Directory.CreateDirectory(Path.GetDirectoryName(auditFile)!);
			if (File.Exists(auditFile) && new FileInfo(auditFile).Length > AuditLimit) File.Move(auditFile, auditFile + ".1", true);
			File.AppendAllText(auditFile, line + "\n");
		}, "writing the log of the server tools");
	}
}
