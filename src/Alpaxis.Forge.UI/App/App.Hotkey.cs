using System;
using System.Linq;
using Alpaxis.Forge.Remote;
using Alpaxis.Forge.UI.Keys;
using Alpaxis.Forge.UI.Toolkit;

namespace Alpaxis.Forge.UI.App;

public sealed partial class ForgeEditor
{
	private bool _hotkeyWanted;
	private string _hotkeyNote = "";

	/// <summary>Takes the keys that show and hide the window from any program, as the option says.</summary>
	public void UseHotkey() => Fire(async () =>
	{
		var keys = Shared["globalhotkey"].Trim();
		if (await Host.UseGlobalHotkeyAsync(keys).ConfigureAwait(true) is { Length: > 0 } problem)
			_status = keys + " does not show and hide the window: " + problem;
	});

	private void HotkeySettings(UiContext c, SettingsRows rows, SharedOptions options)
	{
		rows.Gap("Window");
		if (_hotkeyWanted && !c.Frame.IsFocused(_captureTag))
			_hotkeyWanted = false;
		if (_hotkeyWanted)
			ReadHotkey(c, options);
		var keys = options["globalhotkey"].Trim();
		rows.Place("globalhotkey", "Show and hide", _hotkeyWanted ? "Press the keys..." : keys, "No keys", ("Clear", keys != "" && !_hotkeyWanted, () => (options["globalhotkey"], _hotkeyNote) = ("", "")), (_hotkeyWanted ? "Cancel" : "Record...", true, () =>
		{
			(_hotkeyWanted, _hotkeyNote) = (!_hotkeyWanted, "");
			c.Frame.Focus(_hotkeyWanted ? _captureTag : null);
		}));
		rows.Note(_hotkeyNote != "" ? _hotkeyNote : "These keys work in every program: they bring this window to the front, or minimize it when it is there. Remote Control uses the same option, and only one program can have the keys at a time.");
	}

	/// <summary>Takes the first keys pressed that can be used; Escape cancels.</summary>
	private void ReadHotkey(UiContext c, SharedOptions options)
	{
		foreach (var stroke in c.Frame.Keys.TakeKeys(_captureTag).Where(key => key.Pressed).Select(KeyStroke.From))
		{
			var cancels = stroke == new KeyStroke(KeyModifiers.None, "Escape");
			if (!cancels && (Hotkey.Parse(stroke.ToString()) is not { IsKnown: true } hotkey || !stroke.CanBind || (hotkey.Function == 0 && !hotkey.Ctrl && !hotkey.Alt)))
			{
				_hotkeyNote = stroke + " can not be used. Press a key together with Ctrl or Alt, or a function key.";
				continue;
			}
			if (!cancels)
				(options["globalhotkey"], _hotkeyNote) = (Hotkey.Parse(stroke.ToString())!.ToString(), "");
			_hotkeyWanted = false;
			c.Frame.Focus(null);
			c.Invalidate();
			return;
		}
	}
}
