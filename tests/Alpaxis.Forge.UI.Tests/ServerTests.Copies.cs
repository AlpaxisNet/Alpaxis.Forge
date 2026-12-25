using Alpaxis.Forge.Protocol.Wire;
using Avalonia.Headless.XUnit;
using Avalonia.Input;

namespace Alpaxis.Forge.UI.Tests;

public sealed partial class ServerTests
{
	private string Copy(bool sent, string kind, string name) => Path.Combine(_folder, "cache", "backups", "Test%032Land", sent ? "modified" : "original", kind, name + ".txt");

	private Task CopiedAsync(bool sent, string kind, string name, string start) => _studio.WaitAsync(() => File.Exists(Copy(sent, kind, name)) && File.ReadAllText(Copy(sent, kind, name)).StartsWith(start, StringComparison.Ordinal), "the copy");

	[AvaloniaFact]
	public async Task A_script_is_compared_with_the_server_and_with_how_it_was_opened()
	{
		await ConnectAsync();
		_studio.Click("explorer:Weapons");
		await _studio.ShownAsync("explorer:-Shop");
		_studio.Open("explorer:-Shop");
		await _studio.ShownAsync("script.editor");
		await CopiedAsync(false, "weapon", "%045Shop", "function onCreated() {");
		TypeAtTop("// mine\n");
		_studio.Click("tab:" + _studio.Editor.Active, MouseButton.Right);
		_studio.Click("menu:Show Changes");
		await _studio.ShownAsync("change:0");
		_studio.Picture("239-script-changes");
		_studio.Drag("float.title:changes:-Shop", 10, 330);
		_studio.Click("script.editor");
		_studio.Press(PhysicalKey.S, RawInputModifiers.Control);
		await _studio.WaitAsync(() => _nc.Weapons["-Shop"].Script.StartsWith("// mine\n", StringComparison.Ordinal), "the saved weapon");
		await CopiedAsync(true, "weapon", "%045Shop", "// mine\n");
		_studio.Click("changes.again");
		await _studio.WaitAsync(() => !_studio.Rects.ContainsKey("change:0"), "no differences");
		_studio.Click("dd:changes.against");
		_studio.Click("dropdown:As you opened it");
		await _studio.ShownAsync("change:0");
		Assert.StartsWith("function onCreated() {", File.ReadAllText(Copy(false, "weapon", "%045Shop")), StringComparison.Ordinal);
	}

	[AvaloniaFact]
	public async Task Comments_and_options_are_kept_before_they_are_changed()
	{
		_game.ServerOptions = "maxplayers=64";
		var client = await OpenPlayersAsync();
		await PickAsync("Bob", "Edit Comments");
		await client.WaitForPacketAsync(ClientPacketId.PlayerCommentsGet);
		await client.SendAsync(ServerPacketId.PlayerComments, new PacketWriter().WriteGString("Bob").WriteText(CommaText.Tokenize("Builds the north.")));
		await CopiedAsync(false, "comments", "Bob", "Builds the north.");
		await _studio.ShownAsync("form:comments:Bob.text");
		_studio.Type("Good: ");
		_studio.Click("form.send:comments:Bob");
		await CopiedAsync(true, "comments", "Bob", "Good: Builds the north.");
		await OpenTextAsync("Server Options");
		await CopiedAsync(false, "serveroptions", "serveroptions", "maxplayers=64");
	}
}
