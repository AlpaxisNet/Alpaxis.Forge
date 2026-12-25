namespace Alpaxis.Forge.Remote.Tests;

public sealed class HotkeyTests
{
	[Theory]
	[InlineData("Ctrl+Alt+r", "Ctrl+Alt+R", 0, "")]
	[InlineData("control + SHIFT + f12", "Ctrl+Shift+F12", 0x7b, "F12")]
	[InlineData("win+page_up", "Super+Page_Up", 0x21, "Page_Up")]
	[InlineData("Alt+PageDown", "Alt+Page_Down", 0x22, "Page_Down")]
	[InlineData("ctrl+enter", "Ctrl+Return", 0x0d, "Return")]
	[InlineData("esc", "Escape", 0x1b, "Escape")]
	[InlineData("Ctrl++", "Ctrl++", 0, "")]
	[InlineData("+", "+", 0, "")]
	[InlineData("f24", "F24", 0x87, "F24")]
	public void Keys_are_read_and_written(string text, string written, int windows, string symbol)
	{
		var hotkey = Hotkey.Parse(text)!;
		Assert.Equal((written, windows, symbol, true), (hotkey.ToString(), hotkey.WindowsKey, hotkey.SymbolName, hotkey.IsKnown));
		Assert.Equal(hotkey, Hotkey.Parse(written));
	}

	[Theory]
	[InlineData("")]
	[InlineData("Ctrl+Alt")]
	[InlineData("Ctrl+")]
	public void A_text_without_a_key_is_none(string text) => Assert.Null(Hotkey.Parse(text));

	[Theory]
	[InlineData("ctrl+f25")]
	[InlineData("ctrl+up")]
	public void Other_names_are_kept_but_not_known(string text) => Assert.False(Hotkey.Parse(text)!.IsKnown);
}
