namespace Alpaxis.Forge.Remote.Tests;

public sealed class BanRulesTests
{
	[Fact]
	public void Types_and_bans_are_read_with_quoted_and_empty_values()
	{
		Assert.Equal([new BanType("Bug, abuse", 86400), new BanType("Spam", 3600), new BanType("Other", 0)], BanRules.Types("\"Bug, abuse\",86400\nSpam,3600 \r\n\nOther\n,7"));
		var bans = BanRules.Bans("account=Bob,world=local,banned=1,bantype=Spam,releasetime=1800,\"reason=said \"\"hi\"\", twice\"\n,account=pc:77,world=all,bantype=\n");
		Assert.Equal([new BanRecord("Bob", "local", "Spam", "1800", "said \"hi\", twice"), new BanRecord("pc:77", "all", "", "", "")], bans);
		Assert.Equal([0, 3], bans.Select(ban => ban.Scope));
	}

	[Theory]
	[InlineData("1800", false, 3600, 60, "1740", false)]
	[InlineData("1800", true, 3600, 60, "3600", false)]
	[InlineData("1800", false, 3600, 1800, "3600", true)]
	[InlineData("", false, 0, 0, "", false)]
	[InlineData("100000000", false, 3600, 60, "100000000", false)]
	public void A_ban_keeps_the_time_that_is_left(string received, bool again, long type, long elapsed, string release, bool ended) => Assert.Equal((release, ended), BanRules.ToSend(received, again, type, elapsed));

	[Fact]
	public void The_time_left_is_told_in_words()
	{
		var now = DateTimeOffset.FromUnixTimeSeconds(1_800_000_000);
		Assert.Equal(["30 mins", "2 days", "unlimited", "1 hour", "-"], new[] { "1800", "1800172800", "100000000", "", "0" }.Select((release, index) => BanRules.TimeLeft(release, index == 4 ? 0 : 3600, now)));
	}

	[Fact]
	public void The_older_answer_and_histories_are_understood()
	{
		Assert.True(BanRules.IsLegacy("banned=1\nspam"));
		Assert.True(BanRules.LegacyBanned("banned=1\nspam"));
		Assert.False(BanRules.IsLegacy("account=Bob,world=local"));
		Assert.False(BanRules.IsComputer("-1"));
		Assert.False(BanRules.IsComputer("000"));
		Assert.True(BanRules.IsComputer("77"));
		Assert.Equal("2026-11-01 10:00:00 Ann:\nspam\n\n2026-11-02 10:00 UTC Ann\nfree\n", BanRules.HistoryText("2026-11-01 10:00:00 Ann:\nspam\n2026-11-02 10:00 UTC Ann\nfree"));
		Assert.Equal("(none)", BanRules.HistoryText(""));
	}
}
