using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Alpaxis.Forge.Geometry;
using Alpaxis.Forge.Remote;
using Alpaxis.Forge.Theme;
using Alpaxis.Forge.UI.Toolkit;

namespace Alpaxis.Forge.UI.App;

public sealed partial class ForgeEditor
{
	private static readonly (string Label, string Shows, OutputSource[] Sources)[] OutputParts = [("RC", "the staff chat and messages", [OutputSource.Rc, OutputSource.Message]), ("NC", "the NPC server", [OutputSource.Nc]), ("Files", "file transfers", [OutputSource.Files])];
	private readonly InputState _command = new();
	private readonly ScrollState _outputScroll = new();
	private readonly List<string> _commandHistory = [];
	private readonly Dictionary<OutputLine, List<string>> _outputWrapped = [];
	private int _commandAt;
	private int _outputWidth;
	private bool _outputHeld;
	private bool _commandToNc;
	private string _outputTab = "";
	private string _channelWanted = "";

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
		var header = RectI.From(r.Min.X, r.Min.Y, r.Max.X, r.Min.Y + c.Dp(24));
		c.Fill(header, c.Th.PanelHeader);
		c.Fill(RectI.From(header.Min.X, header.Max.Y - 1, header.Max.X, header.Max.Y), c.Th.Border);
		var fold = RectI.From(header.Max.X - c.Dp(30), header.Min.Y + 2, header.Max.X - 4, header.Max.Y - 3);
		c.MarkRect("output.fold", fold);
		if (c.Button(Bs("outputFold"), fold, "", new ButtonOptions { Kind = ButtonKind.Toolbar, Icon = Icon(OutputFolded ? "chevron-up" : "chevron-down", c.Th.Text), IconSize = 12, Tooltip = OutputFolded ? "Show the output" : "Hide the output" }))
		{
			OutputFolded = !OutputFolded;
			SaveSettings();
		}
		var clear = RectI.From(fold.Min.X - c.Dp(29), fold.Min.Y, fold.Min.X - 3, fold.Max.Y);
		var parts = clear.Min.X - c.Dp(8) - OutputParts.Length * c.Dp(45);
		if (server.Channels.FirstOrDefault(known => known.Name == _channelWanted) is { } wanted)
			(_outputTab, _channelWanted, _outputHeld, _status) = (wanted.Name, "", false, "Joined " + wanted.Name);
		var channel = server.Channels.FirstOrDefault(known => known.Name == _outputTab);
		if (channel is null)
			_outputTab = "";
		DrawOutputTabs(c, RectI.From(header.Min.X, header.Min.Y, (channel is null ? parts : clear.Min.X) - c.Dp(8), header.Max.Y - 1), server);
		if (OutputFolded || r.Dy <= header.Dy)
			return;
		if (channel is not null)
			channel.Unread = 0;
		for (var part = 0; part < (channel is null ? OutputParts.Length : 0); part++)
		{
			var (label, shows, _) = OutputParts[part];
			var x = parts + part * c.Dp(45);
			var button = RectI.From(x, header.Min.Y + 2, x + c.Dp(42), header.Max.Y - 3);
			var shown = !OutputHidden.Contains(label);
			c.MarkRect("output:" + label, button);
			if (c.Button(Bs("output:" + label), button, label, new ButtonOptions { Kind = ButtonKind.Toolbar, Active = shown, Tooltip = (shown ? "Hide " : "Show ") + shows }))
			{
				if (!OutputHidden.Remove(label))
					OutputHidden.Add(label);
				_outputHeld = false;
				SaveSettings();
			}
		}
		if (c.Button(Bs("outputClear"), clear, "", new ButtonOptions { Kind = ButtonKind.Toolbar, Icon = Icon("trash", c.Th.Text), IconSize = 12, Tooltip = "Clear" }))
			server.ClearOutput(channel);
		var input = RectI.From(r.Min.X, r.Max.Y - c.Dp(26), r.Max.X, r.Max.Y);
		DrawCommand(c, input, server, channel);
		DrawOutputLines(c, RectI.From(r.Min.X, header.Max.Y, r.Max.X, input.Min.Y), channel?.Lines ?? server.Output);
	}

	/// <summary>Draws the tab of the output and one for each channel.</summary>
	private void DrawOutputTabs(UiContext c, RectI r, ServerConnection server)
	{
		var join = c.Dp(26);
		var labels = server.Channels.Select(channel => channel.Unread > 0 ? channel.Name + " " + Math.Min(channel.Unread, 999).ToString(CultureInfo.InvariantCulture) : channel.Name).Prepend("Output").ToList();
		var widths = labels.Select((label, index) => c.Measure(label, c.Metrics.BodySize, c.Metrics.FontName, 1 << 20, TextAlign.Start).X + c.Dp(index == 0 ? 18 : 34)).ToList();
		var narrow = widths.Sum() > r.Dx - join ? (r.Dx - join) / widths.Count : 1 << 20;
		var x = r.Min.X;
		ChatChannel? left = null;
		for (var index = 0; index < labels.Count; index++)
		{
			var channel = index == 0 ? null : server.Channels[index - 1];
			var name = channel?.Name ?? "";
			var tab = RectI.From(x, r.Min.Y, x + Math.Min(narrow, widths[index]), r.Max.Y);
			x = tab.Max.X;
			var info = Area("outputTab:" + name).Update(c.Frame, tab, PointerCursor.Pointer);
			c.MarkRect("output.tab:" + (channel is null ? "Output" : name), tab);
			var active = name == _outputTab;
			if (active && server.Channels.Count > 0)
			{
				c.Fill(tab, c.Th.TabActiveBg);
				c.Fill(RectI.From(tab.Min.X, tab.Max.Y - 2, tab.Max.X, tab.Max.Y), c.Th.Accent);
			}
			else if (info.Hover)
			{
				c.Fill(tab, c.Th.TabHoverBg);
			}
			OneLine(c, RectI.From(tab.Min.X + c.Dp(9), tab.Min.Y, tab.Max.X - c.Dp(channel is null ? 8 : 24), tab.Max.Y), labels[index], c.Metrics.BodySize, active ? c.Th.TabActiveText : channel is { Unread: > 0 } ? c.Th.Accent : c.Th.TabText);
			if (channel is not null && c.Button(Bs("output.leave:" + name), RectI.From(tab.Max.X - c.Dp(21), tab.Min.Y + 3, tab.Max.X - c.Dp(4), tab.Max.Y - 3), "", new ButtonOptions { Kind = ButtonKind.Flat, Icon = Icon("times", c.Th.TextDim), IconSize = 9, Tooltip = channel.IsPublic ? "Leave" : "Close" }))
				left = channel;
			else if (info.Clicked)
				(_outputTab, _outputHeld, OutputFolded) = (name, false, false);
		}
		if (left is not null)
			LeaveChannel(server, left);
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
		if (_server is not { } server)
			return;
		name = name.Trim();
		name = server.Channels.Where(channel => channel.IsPublic).Select(channel => channel.Name).Concat(server.NamedChannels.Select(channel => channel.Name)).FirstOrDefault(known => known.Equals(name, StringComparison.OrdinalIgnoreCase))
			?? "#" + name.TrimStart('#').ToLowerInvariant();
		(_channelWanted, OutputFolded) = (name, false);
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

	private void DrawOutputLines(UiContext c, RectI view, IReadOnlyList<OutputLine> lines)
	{
		var stamp = c.Dp(Clock24 ? 62 : 82);
		var room = Math.Max(50, view.Dx - stamp - c.Dp(20));
		if (_outputWidth != room || _outputWrapped.Count > lines.Count + 500)
			_outputWrapped.Clear();
		_outputWidth = room;
		var hidden = OutputParts.Where(part => OutputHidden.Contains(part.Label)).SelectMany(part => part.Sources).ToHashSet();
		var rows = new List<(OutputLine Line, string Text, bool First, int At)>();
		foreach (var line in lines)
		{
			if (hidden.Contains(line.Source))
				continue;
			if (!_outputWrapped.TryGetValue(line, out var parts))
				_outputWrapped[line] = parts = c.WrapFast(line.Text, c.Metrics.BodySize, c.Metrics.FontName, room);
			var at = 0;
			for (var part = 0; part < Math.Max(1, parts.Count); part++)
			{
				var text = part < parts.Count ? parts[part] : "";
				at = Math.Max(at, line.Text.IndexOf(text, at, StringComparison.Ordinal));
				rows.Add((line, text, part == 0, at));
				at += text.Length;
			}
		}
		var (name, alert) = (ChatColor(c, "colorchatbold", c.Th.Accent), ChatColor(c, "coloralert", c.Th.Error));
		var height = c.Dp(16);
		var limit = Math.Max(0, rows.Count * height + 6 - view.Dy);
		var delta = Area("output.scroll").UpdateScroll(c.Frame, view);
		var before = _outputHeld ? _outputScroll.Offset : limit;
		_outputScroll.Offset = Clamp(before + delta, 0, limit);
		ScrollBar(c, "output.bar", view, _outputScroll, rows.Count * height + 6);
		_outputHeld = _outputScroll.Offset < limit;
		c.WithClip(RectI.From(view.Min.X, view.Min.Y, view.Max.X - c.BarWidth, view.Max.Y), () =>
		{
			for (var index = _outputScroll.Offset / height; index < rows.Count; index++)
			{
				var y = view.Min.Y + 3 + index * height - _outputScroll.Offset;
				if (y >= view.Max.Y)
					break;
				var (line, text, first, at) = rows[index];
				if (first)
					c.TextMid(RectI.From(view.Min.X + 8, y, view.Min.X + stamp, y + height), line.At.ToString(Clock24 ? "HH:mm:ss" : "hh:mm:ss tt", CultureInfo.InvariantCulture), c.Metrics.SmallSize, c.Th.TextFaint, TextAlign.Start);
				var color = line.Alert ? alert : line.Source switch
				{
					OutputSource.Studio => c.Th.Accent,
					OutputSource.Nc => line.Text.Contains("error", StringComparison.OrdinalIgnoreCase) || line.Text.Contains("not found", StringComparison.OrdinalIgnoreCase) ? c.Th.Error : c.Th.Text,
					OutputSource.Files => c.Th.TextDim,
					OutputSource.Message => c.Th.Warning,
					OutputSource.Channel when line.Text.StartsWith("* ", StringComparison.Ordinal) => c.Th.TextDim,
					_ => c.Th.Text,
				};
				var left = view.Min.X + stamp + 4;
				var named = color == c.Th.Text ? Math.Min(text.Length, line.NameLength - at) : 0;
				if (named > 0)
				{
					c.TextMid(RectI.From(left, y, view.Max.X, y + height), text[..named], c.Metrics.BodySize, name, TextAlign.Start);
					left += c.Measure(text[..named], c.Metrics.BodySize, c.Metrics.FontName, 1 << 20, TextAlign.Start).X;
				}
				c.TextMid(RectI.From(left, y, view.Max.X, y + height), text[Math.Max(0, named)..], c.Metrics.BodySize, color, TextAlign.Start);
			}
		});
	}

	/// <summary>A chat colour as set in Remote Control, unless it would be hard to read here.</summary>
	private Rgba ChatColor(UiContext c, string option, Rgba otherwise)
	{
		static int Light(Rgba color) => (color.R * 3 + color.G * 6 + color.B) / 10;
		return ParseHexColor(Logins?.Option(option) ?? "", out var color) && Math.Abs(Light(color) - Light(c.Th.PanelDark)) > 70 ? color : otherwise;
	}

	private void DrawCommand(UiContext c, RectI r, ServerConnection server, ChatChannel? channel)
	{
		c.Fill(r, c.Th.PanelHeader);
		var target = RectI.From(r.Min.X + 3, r.Min.Y + 2, r.Min.X + (channel is null ? c.Dp(40) : 0), r.Max.Y - 2);
		c.MarkRect("output.target", target);
		if (channel is null && c.Button(Bs("commandTarget"), target, _commandToNc ? "NC" : "RC", new ButtonOptions { Kind = ButtonKind.Toolbar, Tooltip = "Where the line goes: the staff chat (RC) or the NPC server (NC)" }))
			_commandToNc = !_commandToNc;
		var field = RectI.From(r.Min.X + (channel is null ? c.Dp(40) : 0) + 3, r.Min.Y + 2, r.Max.X - 3, r.Max.Y - 2);
		c.MarkRect("output.command", field);
		c.Input(_command, field, "", channel is not null ? "Message to " + channel.Name : _commandToNc ? "Message to the NPC server" : "Message to the staff chat, or a command such as /help");
		if (_command.Arrow != 0 && _commandHistory.Count > 0)
		{
			_commandAt = Clamp(_commandAt + _command.Arrow, 0, _commandHistory.Count);
			_command.SetText(_commandAt < _commandHistory.Count ? _commandHistory[_commandAt] : "");
			_command.Editor.End(false, true);
		}
		_command.Arrow = 0;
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
		_outputHeld = false;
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
		var nc = _commandToNc && channel is null;
		Fire(async () =>
		{
			if (!await (channel is not null ? server.SendToChannelAsync(channel, text) : nc ? server.SendNcAsync(text) : server.EnterAsync(text)).ConfigureAwait(true))
				throw new System.IO.IOException("The line was not sent: " + (nc ? "the NPC server" : server.Name) + " is not connected.");
		});
	}
}
