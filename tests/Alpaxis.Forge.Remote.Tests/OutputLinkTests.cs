using Alpaxis.Forge.Protocol.Session;

namespace Alpaxis.Forge.Remote.Tests;

public sealed class OutputLinkTests
{
	[Theory]
	[InlineData(OutputSource.Rc, "Bob: Kappa https://example.org/Kappa :v", "5+5 11+25 37+2")]
	[InlineData(OutputSource.Rc, "Kappa: Kappas x:value", "")]
	[InlineData(OutputSource.Nc, "Bob: Kappa", "")]
	public void Words_stand_for_pictures(OutputSource source, string text, string expected) => Assert.Equal(expected, string.Join(' ', OutputLink.Find(source, text).Select(link => link.At + "+" + link.Length)));

	[Theory]
	[InlineData("Bob: see https://example.org/a_(b), or www.example.org/x?y=1.", "https://example.org/a_(b) https://www.example.org/x?y=1")]
	[InlineData("(http://example.org:8080/news) \"https://example.org\"", "http://example.org:8080/news https://example.org")]
	[InlineData("Awww.that is xhttps://no.link and www. and https:// too", "")]
	[InlineData("javascript:alert(1) file:///c:/x.exe", "")]
	public void Web_addresses_are_links(string text, string targets)
	{
		var links = OutputLine.Read(DateTime.Now, OutputSource.Rc, text).Links;
		Assert.Equal(targets, string.Join(' ', links.Select(link => link.Target)));
		Assert.All(links, link => Assert.EndsWith(text.Substring(link.At, link.Length), link.Target, StringComparison.Ordinal));
	}

	[Fact]
	public void A_found_file_is_a_link()
	{
		var line = OutputLine.Read(DateTime.Now, OutputSource.Rc, "Server: File found (*.png): levels/images/a [b].png [image]");
		var link = Assert.Single(line.Links);
		Assert.Equal((OutputSource.Found, OutputLinkKind.File, "levels/images/a [b].png"), (line.Source, link.Kind, link.Target));
		Assert.Equal(OutputSource.Found, OutputLine.Read(DateTime.Now, OutputSource.Rc, "Server: No files found matching: x").Source);
		Assert.Equal(OutputSource.Nc, OutputLine.Read(DateTime.Now, OutputSource.Nc, "Server: No files found matching: x").Source);
	}

	[Theory]
	[InlineData("Script compiler output for Weapon -Shop/Main:", ScriptKind.Weapon, "-Shop/Main")]
	[InlineData("Script compiler output for Script shop_tools:", ScriptKind.Class, "shop_tools")]
	[InlineData("Script: Function foo not found in function onCreated in script of Npc Door Keeper", ScriptKind.Npc, "Door Keeper")]
	[InlineData("Script: slow event onTimeout of weapon -Shop took 2.5 seconds (it stops everything that waits for scripts)", ScriptKind.Weapon, "-Shop")]
	[InlineData("Script: tell is a client-only function, called in function onCreated in script of class shop; it does nothing on the server", ScriptKind.Class, "shop")]
	public void A_named_script_is_a_link(string text, ScriptKind kind, string name)
	{
		var link = Assert.Single(OutputLine.Read(DateTime.Now, OutputSource.Nc, text).Links);
		Assert.Equal((OutputLinkKind.Script, kind, name, 0), (link.Kind, link.Script, link.Target, link.Line));
		Assert.Equal(name, text.Substring(link.At, link.Length));
	}

	[Theory]
	[InlineData("error: malformed input at line 2: }", 2)]
	[InlineData("error: malformed input at line 1: foo(", 6)]
	[InlineData("error: malformed input at line 2: a line that is l...", 7)]
	[InlineData("warning: line 5: remove the tag", 5)]
	[InlineData("error: malformed input at line 99: gone", 8)]
	public void A_message_of_the_compiler_leads_to_its_line(string message, int line)
	{
		var script = OutputLine.Read(DateTime.Now, OutputSource.Nc, "Script compiler output for Weapon -Shop:").Links[0];
		var link = OutputLink.InScript(message, script);
		Assert.NotNull(link);
		Assert.StartsWith("line ", message.Substring(link.At, link.Length), StringComparison.Ordinal);
		Assert.Equal(line, link.LineIn("function onCreated() {\n}\n//#CLIENTSIDE\r\n\r\n\nfoo(\n  a line that is longer than the server tells\n"));
	}

	[Fact]
	public void A_message_without_a_line_is_no_link() => Assert.Null(OutputLink.InScript("error: compiler failed", new OutputLink(0, 1, OutputLinkKind.Script, "x")));
}
