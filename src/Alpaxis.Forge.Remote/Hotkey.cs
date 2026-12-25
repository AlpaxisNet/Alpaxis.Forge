using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace Alpaxis.Forge.Remote;

/// <summary>A key combination that works in every program, as the option <c>globalhotkey</c> holds it: <c>Ctrl+Alt+R</c>, <c>F9</c>.</summary>
/// <param name="Ctrl">Whether Ctrl is held.</param>
/// <param name="Alt">Whether Alt is held.</param>
/// <param name="Shift">Whether Shift is held.</param>
/// <param name="Super">Whether the Windows key is held.</param>
/// <param name="Key">The key in small letters: one character, <c>f1</c> to <c>f24</c>, or a name such as <c>page_up</c>.</param>
public sealed record Hotkey(bool Ctrl, bool Alt, bool Shift, bool Super, string Key)
{
	private static readonly Dictionary<string, (int Windows, string X11)> Named = new(StringComparer.Ordinal)
	{
		["space"] = (0x20, "space"),
		["tab"] = (0x09, "Tab"),
		["escape"] = (0x1b, "Escape"),
		["return"] = (0x0d, "Return"),
		["home"] = (0x24, "Home"),
		["end"] = (0x23, "End"),
		["page_up"] = (0x21, "Page_Up"),
		["page_down"] = (0x22, "Page_Down"),
		["insert"] = (0x2d, "Insert"),
		["delete"] = (0x2e, "Delete"),
	};

	/// <summary>The number of the function key, or 0.</summary>
	public int Function => Key.Length is 2 or 3 && Key[0] == 'f' && int.TryParse(Key.AsSpan(1), NumberStyles.None, CultureInfo.InvariantCulture, out var number) && number is >= 1 and <= 24 ? number : 0;

	/// <summary>The virtual key on Windows, or 0 for a character and for a name that is not known.</summary>
	public int WindowsKey => Function > 0 ? 0x6f + Function : Named.GetValueOrDefault(Key).Windows;

	/// <summary>The name of the key symbol of X11, empty for a character.</summary>
	public string SymbolName => Function > 0 ? Key.ToUpperInvariant() : Key.Length == 1 ? "" : Named.TryGetValue(Key, out var named) ? named.X11 : Key;

	/// <summary>Whether the key is one that every system has.</summary>
	public bool IsKnown => Key.Length == 1 || WindowsKey > 0;

	/// <summary>Reads a combination.</summary>
	/// <param name="text">The text, with <c>+</c> between the keys; small and capital letters are the same.</param>
	/// <returns>The combination, or null when no key is named.</returns>
	public static Hotkey? Parse(string text)
	{
		var parts = text.Split('+', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Select(part => part.ToLowerInvariant()).ToList();
		bool Takes(params string[] names) => parts.RemoveAll(names.Contains) > 0;
		var (ctrl, alt, shift, super) = (Takes("ctrl", "control"), Takes("alt"), Takes("shift"), Takes("super", "meta", "win"));
		var key = parts.Count > 0 ? parts[^1] : text.TrimEnd() is "+" || text.TrimEnd().EndsWith("++", StringComparison.Ordinal) ? "+" : "";
		return key == "" ? null : new Hotkey(ctrl, alt, shift, super, key switch { "esc" => "escape", "enter" => "return", "pageup" => "page_up", "pagedown" => "page_down", _ => key });
	}

	/// <inheritdoc/>
	public override string ToString() => (Ctrl ? "Ctrl+" : "") + (Alt ? "Alt+" : "") + (Shift ? "Shift+" : "") + (Super ? "Super+" : "") + CultureInfo.InvariantCulture.TextInfo.ToTitleCase(Key);
}
