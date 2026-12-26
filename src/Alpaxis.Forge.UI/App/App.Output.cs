using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Alpaxis.Forge.Geometry;
using Alpaxis.Forge.Remote;
using Alpaxis.Forge.TextEditing;
using Alpaxis.Forge.Theme;
using Alpaxis.Forge.UI.Toolkit;

namespace Alpaxis.Forge.UI.App;

public sealed partial class ForgeEditor
{
	private static readonly (string Label, string Shows, OutputSource[] Sources)[] OutputParts = [("RC", "the staff chat and messages", [OutputSource.Rc, OutputSource.Message, OutputSource.Found]), ("NC", "the NPC server", [OutputSource.Nc])];
	private readonly InputState _command = new();
	private readonly List<string> _commandHistory = [];
	private int _commandAt;

	/// <summary>The name of the tab with the lines of the NPC server, which no channel can have.</summary>
	private const string NcTab = "NC\n";

	/// <summary>The name of the tab with the files the server found.</summary>
	private const string FoundTab = "Found\n";

	/// <summary>The name of the tab with the file transfers.</summary>
	private const string FilesTab = "Files\n";

	/// <summary>The parts of the output that are hidden.</summary>
	public HashSet<string> OutputHidden { get; } = [];

	/// <summary>Whether times are shown with 24 hours.</summary>
	public bool Clock24 { get; set; }

	/// <summary>The channels of the network chat that are joined at each connection.</summary>
	public List<string> ChatChannels { get; } = [];

	private void DrawOutput(UiContext c, RectI r, ServerConnection server)
	{
		c.MarkRect("output", r);
		c.Fill(r, c.Th.PanelDark);
		var header = _outputHead = RectI.From(r.Min.X, r.Min.Y, r.Max.X, r.Min.Y + c.Dp(24));
		c.Fill(header, c.Th.PanelHeader);
		c.Fill(RectI.From(header.Min.X, header.Max.Y - 1, header.Max.X, header.Max.Y), c.Th.Border);
		var fold = RectI.From(header.Max.X - c.Dp(30), header.Min.Y + 2, header.Max.X - 4, header.Max.Y - 3);
		if (Compact && Active < 0)
			fold = RectI.From(fold.Max.X + 3, fold.Min.Y, fold.Max.X + 3, fold.Max.Y);
		else
			c.MarkRect("output.fold", fold);
		if (!fold.IsEmpty && c.Button(Bs("outputFold"), fold, "", new ButtonOptions { Kind = ButtonKind.Toolbar, Icon = Icon(OutputFolded ? "chevron-up" : "chevron-down", c.Th.Text), IconSize = 12, Tooltip = OutputFolded ? "Show the output" : "Hide the output" }))
		{
			OutputFolded = !OutputFolded;
			SaveSettings();
		}
		var compact = DrawCompactButton(c, fold);
		var clear = RectI.From(compact.Min.X - c.Dp(29), fold.Min.Y, compact.Min.X - 3, fold.Max.Y);
		var apart = Shared.On("separatenc");
		var found = Shared.On("separatefindresults") && server.Output.Any(line => line.Source == OutputSource.Found);
		(string Name, string Label, OutputSource? Source)[] own = [("", "Output", null), .. apart ? [(NcTab, "NC", OutputSource.Nc)] : Array.Empty<(string, string, OutputSource?)>(), .. OutView.ShowsFiles ? [(FilesTab, "Files", OutputSource.Files)] : Array.Empty<(string, string, OutputSource?)>(), .. found ? [(FoundTab, "Find Results", OutputSource.Found)] : Array.Empty<(string, string, OutputSource?)>()];
		if (found && OutView.Wanted == FoundTab)
			(OutView.Tab, OutView.Wanted, OutView.Held) = (FoundTab, "", false);
		var filters = apart ? [.. OutputParts.Where(part => part.Label != "NC")] : OutputParts;
		var parts = clear.Min.X - c.Dp(8) - (filters.Length + 1) * c.Dp(45);
		if (server.Channels.FirstOrDefault(known => known.Name == OutView.Wanted) is { } wanted)
			(OutView.Tab, OutView.Wanted, OutView.Held, _status) = (wanted.Name, "", false, "Joined " + wanted.Name);
		var channel = server.Channels.FirstOrDefault(known => known.Name == OutView.Tab);
		var pinned = _tab is { } shown ? PinnedOf(shown) : [];
		var talk = pinned.Find(view => TalkTab + view.Talk.Account == OutView.Tab);
		var extensions = ExtensionTabs();
		var extension = extensions.Find(known => ExtensionTab + known.Package.Id == OutView.Tab);
		if (channel is null && talk is null && extension is null && !own.Any(tab => tab.Name == OutView.Tab))
			OutView.Tab = "";
		var whole = OutView.Tab == "";
		var only = own.FirstOrDefault(tab => tab.Name == OutView.Tab).Source;
		var tabs = (whole ? parts : clear.Min.X) - c.Dp(8);
		if (!server.IsOpen && _tab is { } lost)
		{
			var again = RectI.From(tabs - c.Dp(94), header.Min.Y + 2, tabs, header.Max.Y - 3);
			tabs = again.Min.X - c.Dp(8);
			c.MarkRect("output.reconnect", again);
			if (c.Button(Bs("outputReconnect"), again, _signBusy != "" ? "..." : "Reconnect", new ButtonOptions { Kind = ButtonKind.Toolbar, Icon = Icon("link", c.Th.Text), IconSize = 12, Active = true, Disabled = _signBusy != "", Tooltip = "Connect to " + lost.Name + " again" }))
				Reconnect(lost);
		}
		if (server.Conversations.Sum(talk => talk.Unread) is > 0 and var unread)
		{
			var mail = RectI.From(tabs - c.Dp(44), header.Min.Y + 2, tabs, header.Max.Y - 3);
			tabs = mail.Min.X - c.Dp(8);
			c.MarkRect("output.mail", mail);
			if (c.Button(Bs("outputMail"), mail, Math.Min(unread, 99).ToString(CultureInfo.InvariantCulture), new ButtonOptions { Kind = ButtonKind.Toolbar, Icon = Assets.Image("icons/players/message-normal.png"), IconSize = 14, Active = Blinks(), Tooltip = "Open the latest new message" }))
				OpenTalk(server, server.Conversations.Last(talk => talk.Unread > 0));
		}
		DrawOutputTabs(c, RectI.From(header.Min.X, header.Min.Y, tabs, header.Max.Y - 1), server, own, pinned, extensions);
		if (Folded || r.Dy <= header.Dy)
			return;
		if (talk is not null)
		{
			c.MarkRect("output.unpin", clear);
			if (c.Button(Bs("outputUnpin"), clear, "", new ButtonOptions { Kind = ButtonKind.Toolbar, Icon = Icon("map-pin", c.Th.Text), IconSize = 12, Active = true, Tooltip = "Unpin and show in its own window" }))
				UnpinTalk(c, talk, true);
			DrawTalk(c, RectI.From(r.Min.X, header.Max.Y, r.Max.X, r.Max.Y), talk, null);
			return;
		}
		if (extension is not null)
		{
			c.MarkRect("output.clear", clear);
			if (c.Button(Bs("outputClear"), clear, "", new ButtonOptions { Kind = ButtonKind.Toolbar, Icon = Icon("trash", c.Th.Text), IconSize = 12, Tooltip = "Clear" }))
				extension.Clear();
			DrawExtensionLines(c, RectI.From(r.Min.X, header.Max.Y, r.Max.X, r.Max.Y), OutView, extension);
			return;
		}
		if (channel is not null)
			channel.Unread = 0;
		for (var part = 0; part < (whole ? filters.Length : 0); part++)
		{
			var (label, shows, _) = filters[part];
			var x = parts + part * c.Dp(45);
			var button = RectI.From(x, header.Min.Y + 2, x + c.Dp(42), header.Max.Y - 3);
			var visible = !OutputHidden.Contains(label);
			c.MarkRect("output:" + label, button);
			if (c.Button(Bs("output:" + label), button, label, new ButtonOptions { Kind = ButtonKind.Toolbar, Active = visible, Tooltip = (visible ? "Hide " : "Show ") + shows }))
			{
				if (!OutputHidden.Remove(label))
					OutputHidden.Add(label);
				OutView.Held = false;
				SaveSettings();
			}
		}
		if (whole)
		{
			var x = parts + filters.Length * c.Dp(45);
			var button = RectI.From(x, header.Min.Y + 2, x + c.Dp(42), header.Max.Y - 3);
			c.MarkRect("output:Files", button);
			if (c.Button(Bs("output:Files"), button, "Files", new ButtonOptions { Kind = ButtonKind.Toolbar, Tooltip = "Open the file transfers" }))
				(OutView.ShowsFiles, OutView.Tab, OutView.Held, OutputFolded) = (true, FilesTab, false, false);
		}
		c.MarkRect("output.clear", clear);
		bool Belongs(OutputLine line) => only is not null ? line.Source == only : line.Source != OutputSource.Files && !own.Any(tab => tab.Source == line.Source);
		if (c.Button(Bs("outputClear"), clear, "", new ButtonOptions { Kind = ButtonKind.Toolbar, Icon = Icon("trash", c.Th.Text), IconSize = 12, Tooltip = "Clear" }) || OutView.Clears)
		{
			OutView.Clears = false;
			if (channel is null)
				server.ClearOutput(Belongs);
			else
				channel.Clear();
		}
		var input = RectI.From(r.Min.X, r.Max.Y - c.Dp(26), r.Max.X, r.Max.Y);
		DrawCommand(c, input, server, channel, apart ? OutView.Tab == NcTab : null);
		var hidden = OutputParts.Where(part => whole && OutputHidden.Contains(part.Label)).SelectMany(part => part.Sources).ToHashSet();
		IReadOnlyList<OutputLine> lines = channel?.Lines ?? server.Output;
		if (channel is null)
			lines = [.. lines.Where(line => Belongs(line) && !hidden.Contains(line.Source))];
		DrawChat(c, OutView, RectI.From(r.Min.X, header.Max.Y, r.Max.X, input.Min.Y), lines, typed =>
		{
			_command.Editor.Insert(typed);
			c.Frame.Focus(_command);
		}, server);
	}

	/// <summary>Draws the tabs of the output: its own ones, one for each channel and one for each pinned conversation.</summary>
	private void DrawOutputTabs(UiContext c, RectI r, ServerConnection server, (string Name, string Label, OutputSource? Source)[] own, List<TalkView> pinned, List<Extension> extensions)
	{
		var join = c.Dp(26);
		static string Label(string name, int unread) => unread > 0 ? name + " " + Math.Min(unread, 999).ToString(CultureInfo.InvariantCulture) : name;
		List<string> labels = [.. own.Select(tab => tab.Label), .. server.Channels.Select(channel => Label(channel.Name, channel.Unread)), .. pinned.Select(view => Label(view.Talk.Nickname == "" ? view.Talk.Account : view.Talk.Nickname, view.Talk.Unread)), .. extensions.Select(extension => Label(extension.Package.Name, extension.Unread))];
		var widths = labels.Select((label, index) => index < own.Length + server.Channels.Count || index >= own.Length + server.Channels.Count + pinned.Count ? c.Measure(label, c.Metrics.BodySize, c.Metrics.FontName, 1 << 20, TextAlign.Start).X + c.Dp(index < own.Length && own[index].Name != FilesTab ? 18 : 34)
			: Math.Min(c.Dp(190), c.Measure(label, c.Metrics.BodySize, c.Metrics.FontName, 1 << 20, TextAlign.Start).X + c.Dp(52))).ToList();
		var narrow = widths.Sum() > r.Dx - join ? (r.Dx - join) / widths.Count : 1 << 20;
		var x = r.Min.X;
		ChatChannel? left = null;
		TalkView? closed = null;
		Extension? ended = null;
		for (var index = 0; index < labels.Count; index++)
		{
			var channel = index < own.Length || index >= own.Length + server.Channels.Count ? null : server.Channels[index - own.Length];
			var extension = index < labels.Count - extensions.Count ? null : extensions[index - labels.Count + extensions.Count];
			var talk = index < own.Length + server.Channels.Count || extension is not null ? null : pinned[index - own.Length - server.Channels.Count];
			var name = talk is not null ? TalkTab + talk.Talk.Account : extension is not null ? ExtensionTab + extension.Package.Id : channel?.Name ?? own[index].Name;
			var closes = channel is not null || talk is not null || extension is not null || name == FilesTab;
			var news = channel is { Unread: > 0 } || talk is { Talk.Unread: > 0 } || extension is { Unread: > 0 };
			var tab = RectI.From(x, r.Min.Y, x + Math.Min(narrow, widths[index]), r.Max.Y);
			x = tab.Max.X;
			var info = Area("outputTab:" + name).Update(c.Frame, tab, PointerCursor.Pointer);
			var mark = talk is not null ? "PM:" + talk.Talk.Account : extension?.Package.Name ?? channel?.Name ?? labels[index];
			c.MarkRect("output.tab:" + mark, tab);
			var active = name == OutView.Tab;
			if (active && labels.Count > 1)
			{
				c.Fill(tab, c.Th.TabActiveBg);
				c.Fill(RectI.From(tab.Min.X, tab.Max.Y - 2, tab.Max.X, tab.Max.Y), c.Th.Accent);
			}
			else if (info.Hover)
			{
				c.Fill(tab, c.Th.TabHoverBg);
			}
			var from = tab.Min.X + c.Dp(9);
			if (talk is not null)
			{
				var player = server.PlayerOf(talk.Talk);
				if (player is not null && talk.Talk.Nickname == "")
					server.TalkTo(player);
				if (PlayerIcon(player, talk.Talk) is { } icon)
					c.WithOpacity(player is null && !news ? 0.35 : 1, () => c.DrawImage(icon, RectI.From(tab.Min.X + c.Dp(6), (tab.Min.Y + tab.Max.Y - c.Dp(14)) / 2, tab.Min.X + c.Dp(20), (tab.Min.Y + tab.Max.Y - c.Dp(14)) / 2 + c.Dp(14)), false));
				from = tab.Min.X + c.Dp(24);
			}
			OneLine(c, RectI.From(from, tab.Min.Y, tab.Max.X - c.Dp(closes ? 24 : 8), tab.Max.Y), labels[index], c.Metrics.BodySize, active ? c.Th.TabActiveText : news ? c.Th.Accent : c.Th.TabText);
			if (info.Hover && talk is { Talk.Server: not "" })
				c.Tooltip(talk.Talk.Name + " on " + talk.Talk.Server, info.Position + tab.Min);
			var close = RectI.From(tab.Max.X - c.Dp(21), tab.Min.Y + 3, tab.Max.X - c.Dp(4), tab.Max.Y - 3);
			if (closes)
				c.MarkRect("output.close:" + mark, close);
			if (closes && c.Button(Bs("output.leave:" + name), close, "", new ButtonOptions { Kind = ButtonKind.Flat, Icon = Icon("times", c.Th.TextDim), IconSize = 9, Tooltip = channel is { IsPublic: true } ? "Leave" : "Close" }))
			{
				(left, closed, ended) = (channel, talk, extension);
				OutView.ShowsFiles &= name != FilesTab;
			}
			else if (talk is not null && DragsOut(c, talk, info))
				UnpinTalk(c, talk, true, c.Frame.Router.Position);
			else if (info.Clicked)
				(OutView.Tab, OutView.Held, OutputFolded) = (name, false, false);
			if (info.Clicked && talk is not null)
				talk.WantsKeys = true;
		}
		if (left is not null)
			LeaveChannel(server, left);
		if (closed is not null)
			UnpinTalk(c, closed, false);
		if (ended is not null)
			Try(() => _extensions!.ShowInTab(ended, false));
		if (!c.Button(Bs("output.join"), RectI.From(x + 3, r.Min.Y + 2, x + join, r.Max.Y - 2), "", new ButtonOptions { Kind = ButtonKind.Flat, Icon = Icon("plus", c.Th.TextDim), IconSize = 10, Tooltip = "Join a chat channel" }))
			return;
		OutputFolded = false;
		_command.SetText("/join #");
		_command.Editor.End(false, true);
		c.Frame.Focus(_command);
	}

	/// <summary>Joins a channel and shows its tab once the server agreed.</summary>
	private void JoinChannel(string name)
	{
		if (Server is not { } server)
			return;
		name = name.Trim();
		name = server.Channels.Where(channel => channel.IsPublic).Select(channel => channel.Name).Concat(server.NamedChannels.Select(channel => channel.Name)).FirstOrDefault(known => known.Equals(name, StringComparison.OrdinalIgnoreCase))
			?? "#" + name.TrimStart('#').ToLowerInvariant();
		(OutView.Wanted, OutputFolded) = (name, false);
		if (server.Channels.Any(channel => channel.Name == name))
			return;
		_status = "Joining " + name;
		Fire(async () =>
		{
			if (!await server.JoinAsync(name).ConfigureAwait(true))
				throw new System.IO.IOException(server.Name + " is not connected.");
		});
	}

	private void LeaveChannel(ServerConnection server, ChatChannel channel)
	{
		if (ChatChannels.Remove(channel.Name))
			SaveSettings();
		Fire(() => server.LeaveAsync(channel));
	}

	/// <summary>Keeps the channels this account is in for the next connection; the server itself opens those of its staff, whose names have no <c>#</c>.</summary>
	private void KeepChannels(ServerConnection server)
	{
		var added = server.Channels.Where(channel => channel.IsPublic && channel.Name.StartsWith('#') && !ChatChannels.Contains(channel.Name)).Select(channel => channel.Name).ToList();
		if (added.Count == 0)
			return;
		ChatChannels.AddRange(added);
		SaveSettings();
	}

	/// <summary>Draws the lines of a chat, which can be scrolled, marked and copied.</summary>
	/// <param name="c">What it is drawn with.</param>
	/// <param name="chat">How the lines are shown.</param>
	/// <param name="view">Where.</param>
	/// <param name="lines">The lines.</param>
	/// <param name="type">Gets what is typed while the lines have the keys.</param>
	/// <param name="server">The server the links to files and scripts mean; null when the lines have none.</param>
	private void DrawChat(UiContext c, ChatPane chat, RectI view, IReadOnlyList<OutputLine> lines, Action<string> type, ServerConnection? server = null)
	{
		var times = Shared.On("rctimestamps");
		var stamp = times ? c.Dp(Clock24 ? 62 : 82) : c.Dp(4);
		var room = Math.Max(50, view.Dx - stamp - c.Dp(20));
		var (typeface, size) = ChatFont(c);
		if (chat.Width != room || chat.Font != (typeface, size) || chat.Wrapped.Count > lines.Count + 500)
			chat.Wrapped.Clear();
		(chat.Width, chat.Font) = (room, (typeface, size));
		var rows = new List<OutputRow>();
		for (var number = 0; number < lines.Count; number++)
		{
			var line = lines[number];
			if (!chat.Wrapped.TryGetValue(line, out var parts))
			{
				var shown = WithRoom(line).Replace('\t', ' ');
				chat.Wrapped[line] = parts = [.. c.WrapSpans(shown, size, typeface, room).Select(part => (part.At, shown.Substring(part.At, part.Length)))];
			}
			foreach (var (at, text) in parts)
				rows.Add(new OutputRow(line, number, text, at == parts[0].At, at));
		}
		var (name, alert) = (ChatColor(c, "colorchatbold", c.Th.Accent), ChatColor(c, "coloralert", c.Th.Error));
		var height = c.Dp(Math.Max(16, (int)Math.Ceiling(size) + 4));
		var drop = c.MidTop(RectI.From(0, 0, 0, height), c.Measure("A", size, typeface, 1 << 20, TextAlign.Start).Y, size, typeface);
		var limit = Math.Max(0, rows.Count * height + 6 - view.Dy);
		var pane = RectI.From(view.Min.X, view.Min.Y, view.Max.X - c.BarWidth, view.Max.Y);
		c.MarkRect(chat.Id + ".lines", pane);
		var info = Area(chat.Id + ".lines").Update(c.Frame, pane, PointerCursor.Text);
		var (delta, zoom) = Area(chat.Id + ".scroll").UpdateScrollOrZoom(c.Frame, view);
		if (chat.Top is { } top)
			(chat.Scroll.Offset, chat.Top) = (Math.Max(0, rows.FindIndex(row => row.Number >= top)) * height, null);
		if (info.Dragging && (info.Position.Y < 0 || info.Position.Y > pane.Dy))
		{
			delta += info.Position.Y < 0 ? -height : height;
			c.Invalidate();
		}
		var before = chat.Held || info.Pressed ? chat.Scroll.Offset : limit;
		chat.Scroll.Offset = Clamp(before + delta, 0, limit);
		ScrollBar(c, chat.Id + ".bar", view, chat.Scroll, rows.Count * height + 6);
		chat.Held = chat.Scroll.Offset < limit;
		if (zoom != 0)
		{
			chat.Top = chat.Held ? rows[chat.Scroll.Offset / height].Number : null;
			SizeChats(c, zoom);
		}
		PickLines(c, chat, pane, info, rows, lines, height, stamp, times, type);
		var picked = PickedLines(chat, lines);
		var mouse = info.Position + pane.Min;
		OutputLink? over = null;
		var font = c.FontOf(typeface, size);
		c.WithClip(pane, () =>
		{
			for (var index = chat.Scroll.Offset / height; index < rows.Count; index++)
			{
				var y = view.Min.Y + 3 + index * height - chat.Scroll.Offset;
				if (y >= view.Max.Y)
					break;
				var (line, number, text, first, at) = rows[index];
				var lit = picked is { } chosen && number >= chosen.From.Number && number <= chosen.To.Number;
				if (lit && picked is { } marked)
				{
					var (from, to) = (number == marked.From.Number ? marked.From.At : -1, number == marked.To.Number ? marked.To.At : int.MaxValue);
					var start = view.Min.X + (from < 0 && first ? c.Dp(4) : stamp + 4 + c.CaretX(text, from - at, font));
					var end = to < 0 ? start : view.Min.X + stamp + 4 + c.CaretX(text, to - at, font) + (to == int.MaxValue ? c.Dp(4) : 0);
					if (end > start)
						c.Fill(RectI.From(start, y, end, y + height), c.Th.SelectionBg);
				}
				if (first && times)
					c.TextMid(RectI.From(view.Min.X + 8, y, view.Min.X + stamp, y + height), TimeOf(line), c.Metrics.SmallSize, lit ? c.Th.Text : c.Th.TextFaint, TextAlign.Start);
				var color = line.Alert ? alert : line.Source switch
				{
					OutputSource.Studio => c.Th.Accent,
					OutputSource.Nc or OutputSource.Extension => line.Text.Contains("error", StringComparison.OrdinalIgnoreCase) || line.Text.Contains("not found", StringComparison.OrdinalIgnoreCase) ? c.Th.Error : c.Th.Text,
					OutputSource.Files => c.Th.TextDim,
					OutputSource.Message => c.Th.Warning,
					OutputSource.Channel when line.Text.StartsWith("* ", StringComparison.Ordinal) => c.Th.TextDim,
					_ => c.Th.Text,
				};
				var left = view.Min.X + stamp + 4;
				var named = color == c.Th.Text ? Math.Min(text.Length, line.NameLength - at) : 0;
				for (var from = 0; from < text.Length;)
				{
					var link = line.Links.FirstOrDefault(link => link.At + link.Length > at + from && (link.Kind != OutputLinkKind.Emote || !line.Alert));
					var inside = link is not null && link.At <= at + from;
					var to = Math.Min(text.Length, link is null ? text.Length : (inside ? link.At + link.Length : link.At) - at);
					if (!inside && from < named)
						to = Math.Min(to, named);
					var width = c.Measure(text[from..to], size, typeface, 1 << 20, TextAlign.Start).X;
					var place = RectI.From(left, y, left + width, y + height);
					if (inside && link!.Kind == OutputLinkKind.Emote && link.At == at + from && link.Length == to - from && Assets.Image("icons/" + EmoteFiles[link.Target]) is { } emote)
					{
						var (wide, high) = (emote.Width * Math.Min(height, emote.Height) / emote.Height, Math.Min(height, emote.Height));
						var spot = new PointI(left + (width - wide) / 2, y + (height - high) / 2);
						c.MarkRect("emote:" + link.Target, place);
						c.DrawImage(emote, RectI.From(spot.X, spot.Y, spot.X + wide, spot.Y + high), high == emote.Height);
						(left, from) = (left + width, to);
						continue;
					}
					inside = inside && link!.Kind != OutputLinkKind.Emote;
					var shade = lit ? c.Th.Text : inside ? c.Th.Accent : from >= named ? color : line.Source == OutputSource.Own ? c.Th.Success : name;
					c.TextFont(RectI.From(left, y + drop, view.Max.X, y + height + drop), text[from..to], size, typeface, shade, TextAlign.Start);
					if (inside)
						c.MarkRect("link:" + link!.Target, place);
					if (inside && info.Hover)
					{
						c.Frame.SetCursor(place, PointerCursor.Pointer);
						if (mouse.In(place))
						{
							over = link;
							c.Fill(RectI.From(place.Min.X, place.Max.Y - 2, place.Max.X, place.Max.Y - 1), shade);
						}
					}
					(left, from) = (left + width, to);
				}
			}
		});
		if (over is not null && info.Clicked && picked is null)
			Follow(over, server);
		if (info.RightClick)
			OpenChatMenu(c, chat, mouse, lines, over, server);
	}

	/// <summary>Opens what a link in the output leads to.</summary>
	/// <param name="link">The link.</param>
	/// <param name="server">The server its line came from.</param>
	private void Follow(OutputLink link, ServerConnection? server)
	{
		if (link.Kind == OutputLinkKind.Web)
			Fire(() => Host.OpenLinkAsync(new Uri(link.Target), Browsers()));
		else if (link.Kind == OutputLinkKind.File && server is not null)
			OpenStudioFile(ServerPath.Of(server.Name, link.Target));
		else if (server?.Scripts(link.Script).FirstOrDefault(script => script.Name.Equals(link.Target, StringComparison.OrdinalIgnoreCase)) is { } script)
			OpenServerScript(script, opened => ShowLine(opened, link), server);
		else
			_status = link.Target + " is not in the list of scripts.";
	}

	private static void ShowLine(ScriptDoc sd, OutputLink link)
	{
		if (link.Line == 0)
			return;
		var editor = sd.Editor.Editor;
		var line = link.LineIn(editor.Text);
		ShowPart(sd, editor.LineStarts[line - 1], line < editor.LineCount ? editor.LineStarts[line] - 1 : editor.Text.Length);
	}

	/// <summary>The browsers set in Remote Control; its first setting names ones that are not meant.</summary>
	private string[] Browsers() => Logins?.Option("webbrowsers") is { Length: > 0 } set && set != "firefox,mozilla,konqueror,netscape" ? set.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries) : [];

	private string TimeOf(OutputLine line) => line.At.ToString(Clock24 ? "HH:mm:ss" : "hh:mm:ss tt", CultureInfo.InvariantCulture);

	/// <summary>Marks text of a chat with the pointer and copies it with the usual keys; other typing goes to the line below.</summary>
	private void PickLines(UiContext c, ChatPane chat, RectI pane, ClickInfo info, List<OutputRow> rows, IReadOnlyList<OutputLine> lines, int height, int stamp, bool times, Action<string> type)
	{
		if (chat.TakesKeys)
		{
			chat.TakesKeys = false;
			c.Frame.Focus(chat.Pick);
		}
		if (rows.Count > 0 && (info.Started || info.Dragging))
		{
			var row = rows[Clamp((info.Position.Y - 3 + chat.Scroll.Offset) / height, 0, rows.Count - 1)];
			var x = info.Position.X - stamp - 4;
			var place = (row.Line, row.First && times && x < -4 ? -1 : row.At + c.IndexAt(row.Text, c.FontOf(chat.Font.Name, chat.Font.Size), x));
			if (info.Started)
				c.Frame.Focus(chat.Pick);
			if (info.Started && info.Double)
			{
				var words = new TextEditorModel();
				words.SetText(row.Line.Text);
				words.SelectWordAt(Math.Max(0, place.Item2));
				(chat.Pick.From, chat.Pick.To, chat.Pick.Word) = ((row.Line, words.SelectionStart), (row.Line, words.SelectionEnd), true);
			}
			else if (info.Started)
			{
				(chat.Pick.From, chat.Pick.To, chat.Pick.Word) = (info.Shift ? chat.Pick.From ?? place : place, place, false);
			}
			else if (!chat.Pick.Word || info.DragDelta != default)
			{
				(chat.Pick.To, chat.Pick.Word) = (place, false);
			}
		}
		foreach (var key in c.Frame.Keys.TakeKeys(chat.Pick))
		{
			if (!key.Pressed)
				continue;
			var ctrl = (key.Modifiers & KeyModifiers.Ctrl) != 0;
			if (ctrl && key.Name == "C")
				c.Frame.Keys.ClipboardOut = MarkedText(chat, lines) ?? c.Frame.Keys.ClipboardOut;
			else if (ctrl && key.Name == "A")
				PickAllLines(chat, lines);
			else if (key.Name == KeyNames.Escape)
				(chat.Pick.From, chat.Pick.To) = (null, null);
		}
		foreach (var typed in c.Frame.Keys.TakeTyped(chat.Pick).Concat(c.Frame.Keys.TakePasted(chat.Pick)))
			type(typed);
	}

	private static void PickAllLines(ChatPane chat, IReadOnlyList<OutputLine> lines)
	{
		if (lines.Count > 0)
			(chat.Pick.From, chat.Pick.To) = ((lines[0], -1), (lines[^1], lines[^1].Text.Length));
	}

	/// <summary>The marked part of the lines in reading order; null when nothing is marked or its lines are gone.</summary>
	private static ((int Number, int At) From, (int Number, int At) To)? PickedLines(ChatPane chat, IReadOnlyList<OutputLine> lines)
	{
		if (chat.Pick is not { From: { } from, To: { } to })
			return null;
		var (first, last) = (-1, -1);
		for (var number = 0; number < lines.Count; number++)
		{
			if (ReferenceEquals(lines[number], from.Line))
				first = number;
			if (ReferenceEquals(lines[number], to.Line))
				last = number;
		}
		if (first < 0 || last < 0 || (first, from.At) == (last, to.At))
			return null;
		return (first, from.At).CompareTo((last, to.At)) < 0 ? ((first, from.At), (last, to.At)) : ((last, to.At), (first, from.At));
	}

	/// <summary>The marked text of a chat; null when nothing is marked.</summary>
	private string? MarkedText(ChatPane chat, IReadOnlyList<OutputLine> lines)
	{
		if (PickedLines(chat, lines) is not { } picked)
			return null;
		var times = Shared.On("rctimestamps");
		return string.Join('\n', Enumerable.Range(picked.From.Number, picked.To.Number - picked.From.Number + 1).Select(number =>
		{
			var line = lines[number];
			var (from, to) = (number == picked.From.Number ? picked.From.At : -1, number == picked.To.Number ? picked.To.At : line.Text.Length);
			return to < 0 ? "" : (from < 0 && times ? TimeOf(line) + " " : "") + line.Text[Math.Max(0, from)..to];
		}));
	}

	private void OpenChatMenu(UiContext c, ChatPane chat, PointI at, IReadOnlyList<OutputLine> lines, OutputLink? link, ServerConnection? server)
	{
		_explorerItems.Clear();
		if (link is not null)
		{
			AddItem(link.Kind switch { OutputLinkKind.Web => "Open Link", OutputLinkKind.File => "Open File", _ => "Open Script" }, () => Follow(link, server));
			AddItem(link.Kind switch { OutputLinkKind.Web => "Copy Link", OutputLinkKind.File => "Copy Path", _ => "Copy Name" }, () => CopyOut(link.Target));
			AddLine();
		}
		if (MarkedText(chat, lines) is { } marked)
			AddItem("Copy", () => CopyOut(marked));
		if (lines.Count > 0)
			AddItem("Select All", () =>
			{
				PickAllLines(chat, lines);
				chat.TakesKeys = true;
			});
		ShowItems(c, at);
	}

	/// <summary>One drawn row of the output: a line, its number, the part of it the row shows and where that part starts.</summary>
	private readonly record struct OutputRow(OutputLine Line, int Number, string Text, bool First, int At);

	/// <summary>How the lines of a chat are shown: how far they are scrolled, how they are wrapped and what is marked.</summary>
	/// <param name="id">What the names of its parts start with.</param>
	private class ChatPane(string id)
	{
		public string Id => id;
		public ScrollState Scroll { get; } = new();
		public bool Held { get; set; }
		public int? Top { get; set; }
		public OutputPick Pick { get; } = new();
		public bool TakesKeys { get; set; }
		public bool Clears { get; set; }
		public Dictionary<OutputLine, List<(int At, string Text)>> Wrapped { get; } = [];
		public int Width { get; set; }
		public (string Name, double Size) Font { get; set; } = ("", 0);
	}

	/// <summary>The font of the chats: the one of the program unless another one or another size than 9 points is set.</summary>
	private (string Name, double Size) ChatFont(UiContext c)
	{
		var (family, points) = (Shared["chatfontfamily"].Trim(), Shared.Number("chatfontsize", 6, 48));
		return (family == "" || family.Equals("Sans", StringComparison.OrdinalIgnoreCase) ? c.Metrics.FontName : family, points == 9 ? c.Metrics.BodySize : Math.Round(points * 4 / 3.0));
	}

	/// <summary>Makes the text of the chats larger or smaller; 9 points is left out when it means another size.</summary>
	private void SizeChats(UiContext c, int steps)
	{
		var points = Clamp((int)Math.Round(ChatFont(c).Size * 0.75) + steps, 6, 48);
		KeepOption("chatfontsize", (points == 9 && c.Metrics.BodySize != 12 ? 9 + Math.Sign(steps) : points).ToString(CultureInfo.InvariantCulture));
		c.Invalidate();
	}

	/// <summary>What is marked in a chat: from where to where, each a line and a place in it, -1 being before its time.</summary>
	private sealed class OutputPick
	{
		public (OutputLine Line, int At)? From { get; set; }
		public (OutputLine Line, int At)? To { get; set; }
		public bool Word { get; set; }
	}

	/// <summary>A chat colour as set in Remote Control, unless it would be hard to read here.</summary>
	private Rgba ChatColor(UiContext c, string option, Rgba otherwise)
	{
		static int Light(Rgba color) => (color.R * 3 + color.G * 6 + color.B) / 10;
		return ParseHexColor(Logins?.Option(option) ?? "", out var color) && Math.Abs(Light(color) - Light(c.Th.PanelDark)) > 70 ? color : otherwise;
	}

	/// <summary>Draws the line to type in.</summary>
	/// <param name="c">What it is drawn with.</param>
	/// <param name="r">Where.</param>
	/// <param name="server">The server.</param>
	/// <param name="channel">The channel that is shown; null for the output.</param>
	/// <param name="scripts">Whether the line goes to the NPC server; null when the user chooses.</param>
	private void DrawCommand(UiContext c, RectI r, ServerConnection server, ChatChannel? channel, bool? scripts)
	{
		var choose = channel is null && scripts is null;
		var nc = channel is null && (scripts ?? OutView.ToNc);
		c.Fill(r, c.Th.PanelHeader);
		var target = RectI.From(r.Min.X + 3, r.Min.Y + 2, r.Min.X + (choose ? c.Dp(40) : 0), r.Max.Y - 2);
		c.MarkRect("output.target", target);
		if (choose && c.Button(Bs("commandTarget"), target, OutView.ToNc ? "NC" : "RC", new ButtonOptions { Kind = ButtonKind.Toolbar, Tooltip = "Where the line goes: the staff chat (RC) or the NPC server (NC)" }))
			OutView.ToNc = !OutView.ToNc;
		var field = RectI.From(r.Min.X + (choose ? c.Dp(40) : 0) + 3, r.Min.Y + 2, r.Max.X - c.Dp(28) - 3, r.Max.Y - 2);
		c.MarkRect("output.command", field);
		_command.KeyHook ??= ProposalKey;
		c.Input(_command, field, "", channel is not null ? "Message to " + channel.Name : nc ? "Message to the NPC server" : "Message to the staff chat, or a command such as /help");
		if (_command.Arrow != 0 && _commandHistory.Count > 0)
		{
			_commandAt = Clamp(_commandAt + _command.Arrow, 0, _commandHistory.Count);
			_command.SetText(_commandAt < _commandHistory.Count ? _commandHistory[_commandAt] : "");
			_command.Editor.End(false, true);
			CloseProposals();
		}
		_command.Arrow = 0;
		FindProposals(c, field, server, channel is null && !nc);
		EmojiButton(c, RectI.From(field.Max.X + 3, r.Min.Y + 2, r.Max.X - 3, r.Max.Y - 2));
		if (!_command.Submitted)
			return;
		_command.Submitted = false;
		var text = _command.Text.Trim();
		if (text == "")
			return;
		_commandHistory.Remove(text);
		_commandHistory.Add(text);
		_commandAt = _commandHistory.Count;
		_command.SetText("");
		CloseProposals();
		OutView.Held = false;
		if (text.StartsWith("/join ", StringComparison.OrdinalIgnoreCase))
		{
			JoinChannel(text[6..]);
			return;
		}
		if (channel is not null && text.Equals("/part", StringComparison.OrdinalIgnoreCase))
		{
			LeaveChannel(server, channel);
			return;
		}
		if (RunCommand(c, server, text))
			return;
		if (channel is null)
			text = ChatSuggestions.WithAccount(text, server.Account);
		Fire(async () =>
		{
			if (!await (channel is not null ? server.SendToChannelAsync(channel, text) : nc && !text.StartsWith("/nc ", StringComparison.OrdinalIgnoreCase) ? server.SendNcAsync(text) : server.EnterAsync(text)).ConfigureAwait(true))
				throw new System.IO.IOException("The line was not sent: " + (nc ? "the NPC server" : server.Name) + " is not connected.");
		});
	}
}
