using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using Alpaxis.Forge.Geometry;
using Alpaxis.Forge.Remote;
using Alpaxis.Forge.Theme;
using Alpaxis.Forge.UI.Toolkit;

namespace Alpaxis.Forge.UI.App;

public sealed partial class ForgeEditor
{
	private static readonly Dictionary<string, string[]> PageOptions = new()
	{
		["Server"] = ["afkenabled", "afktimeout", "attachaway", "globalhotkey", "nomassmessages", "nomassifclienton", "globalpms", "buddytracking", "nohtmlinpms", "nohtmlimages", "usenewbantype", "newpmalerts", "notificationsounds", "autoreconnectnc", "syncenabled", "closetotray", "closetotrayalone", "separatenc", "separatefindresults", "rctimestamps", "logrcchat", "chatlogfile", "chatfontfamily", "chatfontsize", "filebrowserhoverpreview", "downloadfolder", "checkforupdates"],
		["Script"] =
		[
			"syntaxhighlighting", "autoindenting", "smarthomeend", "showbrackets", "highlightchanges", "showlinenumbers", "scriptdiagnostics", "lsp", "lspcontext", "lspfinders", "lsphover", "lspsignature", "lspclasses", "lsplivetext",
			"lspreferences", "lspdefinition", "lspusages", "lspusageranking", "lspdetails", "scriptusetabs", "scripttabwidth", "scriptfontfamily", "scriptfontsize", "autocompletesource",
			"scriptfolding", "minimap", "lspparamhints", "externaleditorscope", "externaleditorcommand", "externaleditorworkspace", "extensionsenabled",
		],
		["Script Keys"] = ["scriptkeybinds", "scriptkeymap"],
		["Format"] = ["formatindentwidth", "formatusetabs", "formattrimtrailing", "removelinecomments", "removeblockcomments", "preserveclientside"],
	};

	private readonly ScrollState _settingsPageScroll = new();

	/// <summary>Puts the options of a page back to what they are when none was set.</summary>
	private void ResetPage(string page)
	{
		var defaults = new SharedOptions();
		foreach (var name in PageOptions[page])
			_sharedDraft![name] = defaults[name];
		ForgetFields("settings.option:");
	}

	private void DrawSettingsPage(UiContext c, RectI panel, string page)
	{
		var draft = _sharedDraft ??= Shared.Copy();
		var rows = new SettingsRows(this, c, RectI.From(panel.Min.X, panel.Min.Y, panel.Max.X - c.Dp(18), panel.Max.Y), panel.Min.Y + c.Dp(14) - _settingsPageScroll.Offset, draft);
		c.WithClip(panel, () =>
		{
			switch (page)
			{
				case "Server":
					ServerSettings(c, rows);
					break;
				case "Script":
					ScriptSettings(rows);
					break;
				case "Script Keys":
					ScriptKeySettings(c, rows, draft);
					break;
				default:
					FormatSettings(rows);
					break;
			}
		});
		var height = rows.End() + _settingsPageScroll.Offset + c.Dp(10) - panel.Min.Y;
		_settingsPageScroll.Offset = Clamp(_settingsPageScroll.Offset + Area("settings.page:" + page).UpdateScroll(c.Frame, panel), 0, Math.Max(0, height - panel.Dy));
		ScrollBar(c, "settings.page.bar", panel, _settingsPageScroll, height);
	}

	private void ServerSettings(UiContext c, SettingsRows rows)
	{
		rows.Field("nickname", "Nickname", "your account name");
		rows.Options(("afkenabled", "Show me as away when I am inactive"), ("attachaway", "Away while the player list is closed"));
		rows.Number("afktimeout", "Away after", "minutes", 1, 1440);
		rows.Gap("Messages");
		rows.Options(("newpmalerts", "Alert for new messages"), ("notificationsounds", "Play a sound for alerts"), ("nomassmessages", "Ignore mass messages"), ("nomassifclienton", "Ignore them if my client is on"),
			("globalpms", "Allow messages from other servers"), ("buddytracking", "Show me on other buddy lists"),
			("nohtmlinpms", "Show HTML in messages as typed"), ("nohtmlimages", "Leave out images in messages"));
		rows.Gap("Connection");
		rows.Options(("autoreconnectnc", "Reconnect to the NPC server"), ("usenewbantype", "Use the new ban types"), ("syncenabled", "Sync and git backups"));
		if (Host.HasTray)
			rows.Options(("closetotray", "Close to the tray while connected"), ("closetotrayalone", "Close to the tray while not connected"));
		rows.Check("staffserversonly", "List only servers I am staff on", StaffServersOnly, on => StaffServersOnly = on);
		rows.Gap("Output");
		rows.Options(("rctimestamps", "Show times"));
		rows.Check("clock24", "24 hour clock", Clock24, on => Clock24 = on);
		rows.Options(("separatenc", "NPC server in its own tab"), ("separatefindresults", "Results of /find in their own tab"), ("logrcchat", "Write the chat to a file"));
		rows.Field("chatlogfile", "Chat log file", "logs/log.txt");
		rows.Field("chatfontfamily", "Chat font", "Sans");
		rows.Number("chatfontsize", "Chat font size", "pt, 9 is the size of the program", 6, 48);
		rows.Gap("Files");
		rows.Options(("filebrowserhoverpreview", "Show pictures under the pointer"));
		if (Host.CanChooseFolder && Logins is not null)
			FolderRow(rows, "downloadfolder", "Downloads");
		if (Host.HasGlobalHotkey)
			HotkeySettings(c, rows, _sharedDraft!);
		if (Host.CanCheckForUpdates)
		{
			rows.Gap("Updates");
			rows.Options(("checkforupdates", "Look for a new version at the start"));
		}
	}

	private void ScriptSettings(SettingsRows rows)
	{
		rows.Theme("Colors");
		rows.Field("scriptfontfamily", "Font", "Monospace");
		rows.Number("scriptfontsize", "Font size", "pt", 6, 48);
		rows.Number("scripttabwidth", "Tab width", "spaces", 1, 16);
		rows.Options(("scriptusetabs", "Indent with real tabs"), ("autoindenting", "Auto indent new lines"), ("syntaxhighlighting", "Syntax colors"), ("showlinenumbers", "Line numbers"), ("showbrackets", "Show matching brackets"),
			("highlightchanges", "Mark changed lines"), ("smarthomeend", "Smart Home key"), ("scriptdiagnostics", "Check scripts for mistakes"), ("scriptfolding", "Fold blocks"), ("minimap", "Minimap"));
		rows.Gap("Suggestions and help");
		rows.Options(("lsp", "Suggest while typing"), ("lspcontext", "Suggest what fits the place"), ("lspdetails", "Describe the suggestion"), ("lspusageranking", "Often used ones first"), ("lspfinders", "Names of players, NPCs and levels"),
			("lsphover", "Help under the pointer by context"), ("lspsignature", "Parameter help by context"), ("lspdefinition", "Go to definition (F12)"), ("lspusages", "Find uses (Shift+F12)"), ("lspreferences", "Warn about unknown references"),
			("lspclasses", "Read the server's scripts for this"), ("lsplivetext", "Use the text of open scripts"), ("lspparamhints", "Names of parameters in calls"));
		rows.Field("autocompletesource", "Function list", ReferenceApi);
		if (!Host.CanChooseFolder)
			return;
		ExternalSettings(rows, _sharedDraft!);
		rows.Gap("Extensions");
		rows.Options(("extensionsenabled", "Run extensions"));
		rows.Buttons(("extensions", "Manage Extensions...", "Keeps the settings and shows the installed extensions", () =>
		{
			KeepSettings();
			OpenExtensions();
		}));
		rows.Note("Programs of yours or others that add buttons to the script editor. They run with your rights, so install only what you trust.");
	}

	/// <summary>Draws the folder an option names, which starts in the one of the options when it is relative.</summary>
	private void FolderRow(SettingsRows rows, string option, string label)
	{
		var draft = _sharedDraft!;
		rows.Place(option, label, draft[option].StartsWith('~') ? draft[option] : Path.Combine(OptionFolder, draft[option]), "", ("Choose...", true, () => Fire(async () =>
		{
			if (await Host.PickFolderAsync().ConfigureAwait(true) is { Length: > 0 } picked)
				draft[option] = picked;
		})));
	}

	private void ExternalSettings(SettingsRows rows, SharedOptions draft)
	{
		rows.Gap("External editor");
		var scope = Math.Max(0, Array.IndexOf(ExternalScopes, draft["externaleditorscope"]));
		rows.Choice("externaleditorscope", "Open there", ExternalScopeNames[scope], ExternalScopeNames, scope, index => draft["externaleditorscope"] = ExternalScopes[index]);
		rows.Field("externaleditorcommand", "Program", "code {file}");
		if (Logins is not null)
			FolderRow(rows, "externaleditorworkspace", "Folder");
		rows.Note("What you save there is saved to the server at once. Without a program the one your system uses for the file opens it. The menu of a tab has it too: Open in External Editor.");
	}

	private static void FormatSettings(SettingsRows rows)
	{
		rows.Number("formatindentwidth", "Indent width", "spaces", 1, 16);
		rows.Options(("formatusetabs", "Indent with tabs"), ("formattrimtrailing", "Remove spaces at line ends"), ("removelinecomments", "Remove // comments"), ("removeblockcomments", "Remove /* */ comments"),
			("preserveclientside", "Keep a line with only //#CLIENTSIDE"));
		rows.Note("Used by Beautify in the toolbar of a script (Shift+Alt+F).");
	}

	/// <summary>Places the rows of a settings page one below the other.</summary>
	private sealed class SettingsRows(ForgeEditor app, UiContext c, RectI area, int top, SharedOptions options)
	{
		private static readonly Rgba Ink = new(0xe0, 0xe0, 0xe0);
		private int _column;

		private int Y { get; set; } = top;

		/// <summary>Where the last row ends.</summary>
		public int End()
		{
			Wrap();
			return Y;
		}

		/// <summary>Draws a line and what the rows below it are about.</summary>
		public void Gap(string about)
		{
			Wrap();
			c.Fill(RectI.From(area.Min.X, Y + c.Dp(6), area.Max.X, Y + c.Dp(7)), new Rgba(0x0a, 0x0a, 0x0a));
			c.TextMid(RectI.From(area.Min.X, Y + c.Dp(14), area.Max.X, Y + c.Dp(32)), about, 12, c.Th.TextDim, TextAlign.Start);
			Y += c.Dp(38);
		}

		/// <summary>Draws a text over the whole width.</summary>
		public void Note(string text)
		{
			Wrap();
			Y += c.Dp(6);
			foreach (var line in c.WrapFast(text, 12, c.Metrics.FontName, area.Dx))
			{
				c.TextMid(RectI.From(area.Min.X, Y, area.Max.X, Y + c.Dp(18)), line, 12, c.Th.TextDim, TextAlign.Start);
				Y += c.Dp(18);
			}
			Y += c.Dp(6);
		}

		/// <summary>Draws a box to tick, two in a row.</summary>
		public void Check(string id, string label, bool value, Action<bool> set)
		{
			var half = (area.Dx + c.Dp(10)) / 2;
			var x = area.Min.X + _column * half;
			var row = RectI.From(x, Y, x + half - c.Dp(10), Y + c.Dp(24));
			c.MarkRect("settings.option:" + id, row);
			var info = app.Area("settings.option:" + id).Update(c.Frame, row, PointerCursor.Pointer);
			var side = c.Dp(16);
			var box = RectI.From(x, Y + (row.Dy - side) / 2, x + side, Y + (row.Dy - side) / 2 + side);
			c.Fill(box, value ? new Rgba(0x4a, 0x9e, 0xff) : c.Th.InputBg);
			if (value)
				c.CheckMark(box, IconWhite);
			else
				c.Stroke(box, 1, info.Hover ? c.Th.Text : c.Th.BorderHover);
			OneLine(c, RectI.From(box.Max.X + c.Dp(8), row.Min.Y, row.Max.X, row.Max.Y), label, 12, Ink);
			if (info.Clicked)
				set(!value);
			_column++;
			if (_column == 2)
				Wrap();
		}

		/// <summary>Draws a box to tick for each option.</summary>
		public void Options(params (string Name, string Label)[] boxes)
		{
			foreach (var (name, label) in boxes)
				Check(name, label, options.On(name), on => options.Set(name, on));
		}

		/// <summary>Draws a text field for an option.</summary>
		public void Field(string name, string label, string hint) => options[name] = Input(name, hint, options[name], RectI.From(Label(label), Y, area.Max.X, Y + c.Dp(24))).Replace('\n', ' ').Replace('\r', ' ');

		/// <summary>Draws a field for an option that is a whole number.</summary>
		public void Number(string name, string label, string unit, int low, int high)
		{
			var x = Label(label);
			var field = RectI.From(x, Y, x + c.Dp(60), Y + c.Dp(24));
			c.TextMid(RectI.From(field.Max.X + c.Dp(8), Y, area.Max.X, Y + c.Dp(24)), unit, 12, c.Th.TextDim, TextAlign.Start);
			var typed = Input(name, "", options[name], field).Trim();
			if (typed != options[name] && int.TryParse(typed, NumberStyles.None, CultureInfo.InvariantCulture, out var number) && number >= low && number <= high)
				options[name] = number.ToString(CultureInfo.InvariantCulture);
		}

		/// <summary>Draws a list to choose from.</summary>
		public void Choice(string id, string label, string value, IReadOnlyList<string> items, int selected, Action<int> pick)
		{
			app.DropdownButton(c, "settings.option:" + id, RectI.From(Label(label), Y, area.Max.X, Y + c.Dp(24)), value, items, selected, pick);
			Y += c.Dp(30);
		}

		/// <summary>Draws the button that opens the themes, with the name of the one in use.</summary>
		public void Theme(string label)
		{
			var place = RectI.From(Label(label), Y, area.Max.X, Y + c.Dp(24));
			app.DrawThemeButton(c, place);
			Y += c.Dp(30);
		}

		/// <summary>Draws a text field that is no option and returns what is in it.</summary>
		public string Text(string name, string label, string hint) => Input(name, hint, app.Input("settings.option:" + name).Text, RectI.From(Label(label), Y, area.Max.X, Y + c.Dp(24)));

		/// <summary>Draws a text field that keeps its own text.</summary>
		public void Typed(InputState state, string id, string label, string hint)
		{
			var field = RectI.From(Label(label), Y, area.Max.X, Y + c.Dp(24));
			c.MarkRect("settings.option:" + id, field);
			c.InputSized(state, field, "", hint, 12, 8);
			Y += c.Dp(30);
		}

		/// <summary>Draws a text that can only be changed with the buttons behind it.</summary>
		public void Place(string id, string label, string text, string hint, params (string Label, bool On, Action Run)[] buttons)
		{
			var (left, right) = (Label(label), area.Max.X);
			foreach (var (name, on, run) in buttons)
			{
				var place = RectI.From(right - c.Measure(name, c.Metrics.BodySize, c.Metrics.FontName, 1 << 20, TextAlign.Start).X - c.Dp(20), Y, right, Y + c.Dp(24));
				c.MarkRect("settings.button:" + id + ":" + name, place);
				if (c.Button(app.Bs("settings.button:" + id + ":" + name), place, name, new ButtonOptions { Kind = ButtonKind.Small, Disabled = !on }))
					run();
				right = place.Min.X - c.Dp(6);
			}
			var field = RectI.From(left, Y, right, Y + c.Dp(24));
			c.MarkRect("settings.option:" + id, field);
			c.Fill(field, c.Th.PanelDark);
			c.Stroke(field, 1, c.Th.Border);
			OneLine(c, RectI.From(field.Min.X + 8, field.Min.Y, field.Max.X - 8, field.Max.Y), text == "" ? hint : text, 12, text == "" ? c.Th.Placeholder : c.Th.Text);
			Y += c.Dp(30);
		}

		/// <summary>Draws what is going on, how far it is and a line below that.</summary>
		public void Progress(string state, int percent, string left, string below)
		{
			Wrap();
			var line = RectI.From(area.Min.X, Y, area.Max.X, Y + c.Dp(20));
			var told = percent < 0 ? "" : percent.ToString(CultureInfo.InvariantCulture) + "%" + (left == "" ? "" : ", " + left);
			var wide = told == "" ? 0 : c.Measure(told, c.Metrics.SmallSize, c.Metrics.FontName, 1 << 20, TextAlign.Start).X + 4;
			OneLine(c, RectI.From(line.Min.X, line.Min.Y, line.Max.X - wide - c.Dp(8), line.Max.Y), state, c.Metrics.BodySize, c.Th.Text);
			c.TextMid(RectI.From(line.Max.X - wide, line.Min.Y, line.Max.X, line.Max.Y), told, c.Metrics.SmallSize, c.Th.TextDim, TextAlign.End);
			var bar = RectI.From(area.Min.X, line.Max.Y + c.Dp(4), area.Max.X, line.Max.Y + c.Dp(10));
			c.Fill(bar, c.Th.PanelDark);
			if (percent > 0)
				c.Fill(RectI.From(bar.Min.X, bar.Min.Y, bar.Min.X + bar.Dx * Math.Min(percent, 100) / 100, bar.Max.Y), c.Th.Accent);
			OneLine(c, RectI.From(area.Min.X, bar.Max.Y + c.Dp(4), area.Max.X, bar.Max.Y + c.Dp(22)), below, c.Metrics.SmallSize, c.Th.TextDim);
			Y = bar.Max.Y + c.Dp(32);
		}

		/// <summary>Draws buttons beside each other.</summary>
		public void Buttons(params (string Id, string Label, string Tip, Action Run)[] buttons)
		{
			var x = Label("");
			foreach (var (id, label, tip, run) in buttons)
			{
				var width = c.Measure(label, c.Metrics.BodySize, c.Metrics.FontName, 1 << 20, TextAlign.Start).X + c.Dp(20);
				if (x + width > area.Max.X)
					(x, Y) = (area.Min.X + c.Dp(110), Y + c.Dp(28));
				var place = RectI.From(x, Y, x + width, Y + c.Dp(22));
				c.MarkRect("settings.button:" + id, place);
				if (c.Button(app.Bs("settings.button:" + id), place, label, new ButtonOptions { Kind = ButtonKind.Small, Tooltip = tip }))
					run();
				x = place.Max.X + c.Dp(6);
			}
			Y += c.Dp(30);
		}

		/// <summary>Draws a command with its keys; those the user added have a border in the accent colour.</summary>
		public void Command(string id, string title, IReadOnlyList<(string Text, bool Own)> keys, Action<string>? remove, Action<RectI>? add, string pressed)
		{
			Wrap();
			c.TextMid(RectI.From(area.Min.X, Y, area.Min.X + c.Dp(210), Y + c.Dp(22)), title, 12, Ink, TextAlign.Start);
			var (left, right) = (area.Min.X + c.Dp(214), area.Max.X - c.Dp(28));
			var x = left;
			foreach (var (text, own) in pressed != "" ? keys.Append((pressed, true)) : keys)
			{
				var width = c.Measure(text, c.Metrics.SmallSize, c.Metrics.FontName, 1 << 20, TextAlign.Start).X + c.Dp(12);
				if (x > left && x + width > right)
					(x, Y) = (left, Y + c.Dp(24));
				var place = RectI.From(x, Y + c.Dp(1), x + width, Y + c.Dp(21));
				var waiting = pressed != "" && text == pressed && own;
				c.MarkRect((waiting ? "settings.pressed:" : "settings.key:") + id + ":" + text, place);
				var info = app.Area("settings.key:" + id + ":" + text).Update(c.Frame, place, remove is null || waiting ? PointerCursor.Default : PointerCursor.Pointer);
				c.Fill(place, waiting ? c.Th.PanelDark : c.Th.InputBg);
				c.Stroke(place, 1, own ? c.Th.Accent : c.Th.BorderHover);
				c.TextMid(place, text, c.Metrics.SmallSize, info.Hover && remove is not null && !waiting ? c.Th.Error : c.Th.Text, TextAlign.Center);
				if (info.Hover && remove is not null && !waiting)
					c.Tooltip("Click to take it away", place.Min + info.Position);
				if (info.Clicked && !waiting)
					remove?.Invoke(text);
				x = place.Max.X + c.Dp(4);
			}
			if (add is not null)
			{
				var more = RectI.From(area.Max.X - c.Dp(24), Y, area.Max.X, Y + c.Dp(22));
				c.MarkRect("settings.addkey:" + id, more);
				if (c.Button(app.Bs("settings.addkey:" + id), more, "+", new ButtonOptions { Kind = ButtonKind.Small, Tooltip = "Add a key" }))
					add(RectI.From(area.Max.X - c.Dp(230), more.Min.Y, area.Max.X, more.Max.Y));
			}
			Y += c.Dp(26);
		}

		private string Input(string name, string hint, string value, RectI field)
		{
			c.MarkRect("settings.option:" + name, field);
			var text = c.InputSized(app.Input("settings.option:" + name), field, value, hint, 12, 8).Text;
			Y += c.Dp(30);
			return text;
		}

		private int Label(string label)
		{
			Wrap();
			c.TextMid(RectI.From(area.Min.X, Y, area.Max.X, Y + c.Dp(24)), label, 12, Ink, TextAlign.Start);
			return area.Min.X + c.Dp(110);
		}

		private void Wrap()
		{
			if (_column == 0)
				return;
			_column = 0;
			Y += c.Dp(26);
		}
	}
}
