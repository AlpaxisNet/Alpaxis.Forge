using Alpaxis.Forge.Protocol.Session;

namespace Alpaxis.Forge.Remote.Tests;

public sealed class ChatSuggestionsTests
{
	private static readonly RcPlayer[] Players = [Player("Bob", "Bobby"), Player("ann", "Ann the Bold"), Player("Bob", "Bobby on RC"), Player("Staff", "Me"), Player("irc:#help", "#help"), Player("(npcserver)", "Bob (Server)")];

	[Theory]
	[InlineData("/nc", "/nc connect|/nc disconnect")]
	[InlineData("/nc d", "/nc disconnect")]
	[InlineData("/openr", "/openrights")]
	[InlineData("/OPENRIGHTS ", "ann|Bob")]
	[InlineData("/openrights bol", "ann")]
	[InlineData("/disconnect Bob be", "")]
	[InlineData("hello @bo", "ann|Bob")]
	[InlineData("hello bo", "")]
	[InlineData("", "")]
	[InlineData("/nothing", "")]
	public void What_fits_the_typed_word_is_proposed(string line, string expected) => Assert.Equal(expected, string.Join('|', ChatSuggestions.For(line, line.Length, Players, "staff").Select(suggestion => suggestion.Insert)));

	[Theory]
	[InlineData("/openr", 6, "/openrights", "/openrights |12")]
	[InlineData("/sta", 4, "/stats", "/stats|6")]
	[InlineData("/openrights b", 13, "Bob", "/openrights Bob |16")]
	[InlineData("hi @b, you", 5, "Bob", "hi @Bob , you|8")]
	public void A_suggestion_takes_the_place_of_the_typed_word(string line, int caret, string insert, string expected)
	{
		var (text, at) = ChatSuggestions.Put(line, caret, ChatSuggestions.For(line, caret, Players, "staff").Single(suggestion => suggestion.Insert == insert));
		Assert.Equal(expected, text + "|" + at.ToString(System.Globalization.CultureInfo.InvariantCulture));
	}

	[Theory]
	[InlineData("/openrights", "/openrights Staff")]
	[InlineData("/openrights Bob", "/openrights Bob")]
	[InlineData("/disconnect", "/disconnect")]
	public void A_command_without_an_account_means_the_own_one(string line, string expected) => Assert.Equal(expected, ChatSuggestions.WithAccount(line, "Staff"));

	private static RcPlayer Player(string account, string nickname) => new(1, account, nickname, "", PlayerListCategory.None, 0, "", new Dictionary<int, string>());
}
