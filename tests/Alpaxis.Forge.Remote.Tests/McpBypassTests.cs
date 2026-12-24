using System.Text.Json;
using Alpaxis.Forge.Protocol.Session;
using Alpaxis.Forge.Remote.Tools;

namespace Alpaxis.Forge.Remote.Tests;

/// <summary>The option <c>mcpbypass</c>, and the commands <c>rc_command</c> runs without asking.</summary>
public sealed class McpBypassTests
{
	/// <summary>No permission group and approvals on: only the bypass lets anything through.</summary>
	private static McpToolOptions Bypassed(McpToolOptions options) => options with
	{
		McpRead = false, McpWrite = false, McpServer = false, McpLogin = false, McpWindows = false, McpAdmin = false,
		McpFullControl = false, McpApprove = true, McpBypass = true,
	};

	[Fact]
	public async Task The_bypass_allows_every_tool_and_asks_nothing()
	{
		await using var rig = new ServerRig(Bypassed);
		// A question, if one were asked, would be denied.
		rig.Setup.Host.Approve = false;
		rig.Setup.Host.ScriptApproval = McpApproval.Deny;

		Assert.Equal(McpTools.All.Count, rig.Setup.Runner.Allowed().Count);

		JsonElement command = await rig.OkAsync("rc_command", """{"text":"/restartserver","collectMilliseconds":0}""");
		Assert.True(command.GetProperty("sent").GetBoolean());
		Assert.Equal("/restartserver", rig.Fake.LastCall(nameof(IRcSession.SendRcChatAsync))!.Argument<string>(0));

		// What approvals ask every time is not asked either: a ban on every server, a script delete.
		await rig.OkAsync("rc_set_ban", """{"target":"bob","world":"all","noEnd":true,"collectMilliseconds":0}""");
		Assert.True(rig.Fake.WasCalled(nameof(IRcSession.SetBanAsync)));
		rig.Nc.Weapons["bow"] = ("", "a\n");
		rig.Nc.Publish();
		await rig.OkAsync("rc_delete_script", """{"kind":"weapon","name":"bow","collectMilliseconds":0}""");
		Assert.False(rig.Nc.Weapons.ContainsKey("bow"));
		// The program's own tools too.
		await rig.OkAsync("rc_send_chat", """{"text":"hello"}""");

		Assert.Equal(0, rig.Setup.Host.ApprovalQuestions);
		// Backups are still kept.
		Assert.NotEmpty(rig.BackupFiles());
		JsonElement status = await rig.OkAsync("rc_status");
		Assert.False(status.GetProperty("approvals").GetBoolean());
		Assert.True(status.GetProperty("bypass").GetBoolean());
		Assert.Equal(0, rig.WrongThread);
	}

	[Fact]
	public async Task Without_the_bypass_the_groups_and_approvals_apply_as_before()
	{
		await using var rig = new ServerRig(o => Bypassed(o) with { McpBypass = false, McpRead = true });
		Assert.True(rig.Setup.Runner.Allowed().Count < McpTools.All.Count);
		Assert.Equal(-32602, BridgeSetup.ErrorOf(await rig.CallAsync("rc_command", """{"text":"/find *.nw"}""")).Code);
		JsonElement status = await rig.OkAsync("rc_status");
		Assert.True(status.GetProperty("approvals").GetBoolean());
		Assert.False(status.GetProperty("bypass").GetBoolean());
	}

	[Theory]
	[InlineData("/find *.nw", "rc", true)]
	[InlineData("  /FIND levels/*.nw  ", "rc", true)]
	[InlineData("/find", "program", true)]
	[InlineData("/stats", "rc", true)]
	[InlineData("/playerinfo bob", "rc", true)]
	[InlineData("/scriptscan all onCreated", "rc", true)]
	[InlineData("/version", "rc", true)]
	[InlineData("/find *.nw", "nc", false)]
	[InlineData("/find *.nw\n/restartserver", "rc", false)]
	[InlineData("/findmissing", "rc", false)]
	[InlineData("/finder", "rc", false)]
	[InlineData("/open bob", "rc", false)]
	[InlineData("/restartserver", "rc", false)]
	[InlineData("find *.nw", "rc", false)]
	[InlineData("hello", "rc", false)]
	[InlineData("", "rc", false)]
	public void Commands_that_only_answer_are_told_apart(string text, string connection, bool readOnly) =>
		Assert.Equal(readOnly, McpServerTools.IsReadOnlyCommand(text, connection));

	[Fact]
	public async Task A_find_is_not_asked_while_a_change_is()
	{
		await using var rig = new ServerRig(o => o with { McpFullControl = true, McpApprove = true });
		rig.Setup.Host.Approve = false;
		rig.Answer(nameof(IRcSession.SendRcChatAsync), call => rig.Fake.RaiseRcChat("Found: levels/" + call.Argument<string>(0)[6..]));

		JsonElement found = await rig.OkAsync("rc_command", """{"text":"/find start.nw","collectMilliseconds":50}""");
		Assert.Contains(found.GetProperty("events").EnumerateArray(), item => item.GetProperty("text").GetString() == "Found: levels/start.nw");
		await rig.OkAsync("rc_command", """{"text":"/stats","connection":"program","collectMilliseconds":0}""");
		Assert.Equal(0, rig.Setup.Host.ApprovalQuestions);

		Assert.Equal((-32002, "Mutation denied by user"), BridgeSetup.ErrorOf(await rig.CallAsync("rc_command", """{"text":"/updatelevelall"}""")));
		Assert.Equal((-32002, "Mutation denied by user"), BridgeSetup.ErrorOf(await rig.CallAsync("rc_command", """{"text":"/find a\n/restartserver"}""")));
		Assert.Equal(2, rig.Setup.Host.ApprovalQuestions);
		Assert.DoesNotContain(rig.Fake.Calls, call => call.Method == nameof(IRcSession.SendRcChatAsync) && call.Argument<string>(0).Contains("/restartserver", StringComparison.Ordinal));
	}
}
