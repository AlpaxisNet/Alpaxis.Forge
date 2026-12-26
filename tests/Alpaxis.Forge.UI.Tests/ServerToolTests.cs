using System.Net;
using System.Net.Http.Headers;
using System.Net.Sockets;
using System.Text;
using System.Text.Json.Nodes;
using Alpaxis.Forge.Mcp;
using Alpaxis.Forge.UI.App;
using Avalonia.Headless.XUnit;
using Avalonia.Input;

namespace Alpaxis.Forge.UI.Tests;

public sealed partial class ServerTests
{
	private const string Token = "test-token";

	private void StartAgents(params string[] allowed)
	{
		using var free = new TcpListener(IPAddress.Loopback, 0);
		free.Start();
		var port = ((IPEndPoint)free.LocalEndpoint).Port;
		free.Stop();
		_studio.Host.McpFolder = Path.Combine(_folder, "mcp");
		Directory.CreateDirectory(_studio.Host.McpFolder);
		File.WriteAllText(Path.Combine(_studio.Host.McpFolder, "mcp.json"), $$"""{"enabled":true,"port":{{port}},"token":"{{Token}}"}""");
		foreach (var option in allowed)
			_studio.Editor.Logins!.SetOption(option, "true");
		_studio.Editor.StartMcp();
		Assert.Equal("", _studio.Host.McpServer.Status().Error);
	}

	/// <summary>Sends a request the way an agent does.</summary>
	private async Task<JsonNode> AskAsync(string method, JsonObject parameters)
	{
		using var client = new HttpClient();
		client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", Token);
		client.DefaultRequestHeaders.Accept.ParseAdd("application/json, text/event-stream");
		using var body = new StringContent(new JsonObject { ["jsonrpc"] = "2.0", ["id"] = 1, ["method"] = method, ["params"] = parameters }.ToJsonString(), Encoding.UTF8, "application/json");
		var sent = client.PostAsync(_studio.Host.McpServer.Status().Url, body);
		await _studio.WaitAsync(() => sent.IsCompleted, "the answer to " + method);
		using var answer = await sent;
		var text = await answer.Content.ReadAsStringAsync();
		return JsonNode.Parse(text.StartsWith('{') ? text : text[text.IndexOf('{')..])!["result"] ?? throw new InvalidOperationException(text);
	}

	private async Task<HashSet<string>> OfferedAsync() => [.. (await AskAsync("tools/list", []))["tools"]!.AsArray().Select(tool => tool!["name"]!.GetValue<string>())];

	private Task<McpResult> Call(string tool, string arguments = "{}", CancellationToken ct = default) => _studio.Host.McpRegistry.CallAsync(tool, JsonNode.Parse(arguments), ct);

	private async Task<string> AnswerAsync(Task<McpResult> call, bool failed = false)
	{
		await _studio.WaitAsync(() => call.IsCompleted, "the answer of the tool");
		var result = await call;
		var text = string.Concat(result.Content.Select(part => part.Text));
		Assert.True(result.IsError == failed, text);
		return text;
	}

	private async Task AskedAsync(Task<McpResult> call)
	{
		await _studio.WaitAsync(() => call.IsCompleted || _studio.Rects.ContainsKey("toolQuestion"), "the question");
		if (call.IsCompleted)
			Assert.Fail("The tool did not ask: " + string.Concat((await call).Content.Select(part => part.Text)));
	}

	private async Task AnswerQuestionAsync(string button)
	{
		await _studio.ShownAsync(button);
		await Task.Delay(450);
		_studio.Click(button);
	}

	[AvaloniaFact]
	public async Task Agents_get_the_server_tools_the_user_ticks()
	{
		StartAgents();
		await ConnectAsync();
		var offered = await OfferedAsync();
		Assert.Contains("rc_read_script", offered);
		Assert.DoesNotContain("rc_write_script", offered);
		Assert.Contains("turned off", await AnswerAsync(Call("rc_write_script", """{"kind":"weapon","name":"-Shop","script":"//"}"""), true), StringComparison.OrdinalIgnoreCase);
		(_studio.Editor.ShowSettings, _studio.Editor.SettingsTab) = (true, 5);
		await _studio.ShownAsync("mcp.body");
		_studio.Picture("20-agents");
		for (var turn = 0; turn < 20 && _studio.Rects["mcp.mcpwrite"].Max.Y > _studio.Rects["mcp.body"].Max.Y; turn++)
			_studio.Wheel("mcp.body", 1);
		_studio.Click("mcp.mcpwrite");
		Assert.Equal("true", _studio.Editor.Logins!.Option("mcpwrite"));
		Assert.Contains("rc_write_script", await OfferedAsync());
		var read = await AskAsync("tools/call", new JsonObject { ["name"] = "rc_read_script", ["arguments"] = new JsonObject { ["kind"] = "weapon", ["name"] = "-Shop" } });
		Assert.Contains("this.price = 5;", read["content"]![0]!["text"]!.GetValue<string>(), StringComparison.Ordinal);
	}

	[AvaloniaFact]
	public async Task An_agent_writes_a_script_only_after_the_user_allows_it()
	{
		StartAgents("mcpwrite");
		await OpenWeaponAsync("-Shop", Shop);
		var before = Script.Editor.Text;
		var write = Call("rc_write_script", """{"kind":"weapon","name":"-Shop","script":"function onCreated() {\n  this.price = 7;\n}\n"}""");
		await AskedAsync(write);
		_studio.Picture("21-question");
		Assert.Equal(Shop, _nc.Weapons["-Shop"].Script);
		await AnswerAsync(Call("app_get_state"));
		_studio.Type("typed");
		_studio.Press(PhysicalKey.Enter);
		_studio.Press(PhysicalKey.Escape);
		Assert.Equal(before, Script.Editor.Text);
		Assert.False(write.IsCompleted);
		await AnswerQuestionAsync("toolQuestion.deny");
		await AnswerAsync(write, true);
		Assert.Equal(Shop, _nc.Weapons["-Shop"].Script);
		write = Call("rc_write_script", """{"kind":"weapon","name":"-Shop","script":"function onCreated() {\n  this.price = 7;\n}\n"}""");
		await AnswerQuestionAsync("toolQuestion.always");
		await AnswerAsync(write);
		Assert.Contains("this.price = 7;", _nc.Weapons["-Shop"].Script, StringComparison.Ordinal);
		Assert.Contains("-Shop", await AnswerAsync(Call("rc_backups")), StringComparison.Ordinal);
		await AnswerAsync(Call("rc_write_script", """{"kind":"weapon","name":"-Shop","script":"// again\n"}"""));
		Assert.False(_studio.Rects.ContainsKey("toolQuestion"));
		_studio.Type("x");
		Assert.Contains('x', Script.Editor.Text);
	}

	[AvaloniaFact]
	public async Task A_question_goes_away_with_its_call()
	{
		StartAgents("mcpwrite");
		await ConnectAsync();
		await _studio.WaitAsync(() => _studio.Editor.Output.Any(line => line.Text.StartsWith("Connected to the NPC server", StringComparison.Ordinal)), "the script server");
		using var stop = new CancellationTokenSource();
		var write = Call("rc_write_script", """{"kind":"class","name":"npc_guard","script":"//"}""", stop.Token);
		await AskedAsync(write);
		await stop.CancelAsync();
		await AnswerAsync(write, true);
		Assert.False(_studio.Rects.ContainsKey("toolQuestion"));
		Assert.Contains("Halt!", _nc.Classes["npc_guard"], StringComparison.Ordinal);
	}

	[AvaloniaFact]
	public async Task An_agent_signs_in_with_a_saved_account_and_works_in_the_editor()
	{
		StartAgents("mcpwrite", "mcplogin", "mcpwindows", "mcpserver");
		_studio.Editor.Logins!.SetOption("mcpapprove", "false");
		Assert.Contains("password", await AnswerAsync(Call("rc_submit_login"), true), StringComparison.Ordinal);
		_studio.Editor.Logins.Save(1, "Staff", "secret", _studio.Editor.Logins.Places[1]);
		Assert.DoesNotContain("secret", await AnswerAsync(Call("rc_submit_login")), StringComparison.Ordinal);
		Assert.Contains("Test Land", await AnswerAsync(Call("rc_list_servers")), StringComparison.Ordinal);
		await AnswerAsync(Call("rc_connect_server", """{"server":"Test Land"}"""));
		Assert.Equal("Test Land", _studio.Editor.ServerName);
		await _studio.ShownAsync("explorer:Weapons");
		await AnswerAsync(Call("rc_nc_connect"));
		await AnswerAsync(Call("rc_open_script_editor", """{"kind":"weapon","name":"-Shop"}"""));
		await _studio.ShownAsync("script.editor");
		Assert.Contains("Weapon: -Shop", await AnswerAsync(Call("rc_list_script_editors")), StringComparison.Ordinal);
		await AnswerAsync(Call("rc_write_script_editor", """{"editor":"Weapon: -Shop","text":"// by an agent\n"}"""));
		Assert.True(Script.Dirty);
		await AnswerAsync(Call("rc_save_script_editor", """{"editor":"Weapon: -Shop"}"""));
		Assert.StartsWith("// by an agent", _nc.Weapons["-Shop"].Script, StringComparison.Ordinal);
		Assert.False(Script.Dirty);
		await AnswerAsync(Call("rc_nc_connect", """{"connect":false}"""));
		Assert.Contains("NC disconnected", await AnswerAsync(Call("rc_read_events")), StringComparison.Ordinal);
	}

	[AvaloniaFact]
	public async Task Closing_keeps_unsaved_scripts_and_does_not_ask()
	{
		await OpenWeaponAsync("-Shop", Shop);
		_studio.Press(PhysicalKey.Home, RawInputModifiers.Control);
		_studio.Type("// unsaved\n");
		_studio.Click("winClose");
		Assert.False(_studio.Editor.ShowConfirm);
		Assert.True(_studio.Host.Closed);
		using var next = new Studio(session: _studio.Host.Stored["session.json"]);
		await next.WaitAsync(() => next.Editor.Docs.Any(doc => doc.Script is not null), "the script of the last time");
		var script = next.Editor.Docs[next.Editor.Active].Script!;
		Assert.StartsWith("// unsaved\nfunction onCreated", script.Editor.Text, StringComparison.Ordinal);
		Assert.True(script.Dirty);
		Assert.Equal(("Test Land", "-Shop", Shop, "sword1.png"), (script.Server, script.Remote!.Name, script.Opened!.Text, script.Opened.Image));
	}
}
