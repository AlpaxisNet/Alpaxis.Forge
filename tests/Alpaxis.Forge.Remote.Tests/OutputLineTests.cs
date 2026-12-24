using System;
using Alpaxis.Forge.Remote;
using Xunit;

namespace Alpaxis.Forge.Remote.Tests;

public sealed class OutputLineTests
{
	[Theory]
	[InlineData("New RC: Bob", 7)]
	[InlineData("Bob: see http://a.test", 4)]
	[InlineData("see http://a.test", 0)]
	[InlineData(":v", 0)]
	[InlineData("Welcome", 0)]
	[InlineData("#ALERT Bob: help", 0)]
	public void The_name_ends_at_the_first_colon(string text, int length) => Assert.Equal(length, OutputLine.Read(DateTime.Now, OutputSource.Rc, text).NameLength);

	[Theory]
	[InlineData("#ALERT Restart", "Restart", true)]
	[InlineData("#ALERTSP Restart", "Restart", true)]
	[InlineData("no #ALERT", "no #ALERT", false)]
	public void An_alert_mark_is_taken_off(string text, string shown, bool alert)
	{
		var line = OutputLine.Read(DateTime.Now, OutputSource.Rc, text);
		Assert.Equal((shown, alert), (line.Text, line.Alert));
	}
}
