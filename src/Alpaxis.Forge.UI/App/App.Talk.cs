using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Alpaxis.Forge.Geometry;
using Alpaxis.Forge.Imaging;
using Alpaxis.Forge.Protocol.Session;
using Alpaxis.Forge.Remote;
using Alpaxis.Forge.Scripts;
using Alpaxis.Forge.Text;
using Alpaxis.Forge.UI.Toolkit;

namespace Alpaxis.Forge.UI.App;

public sealed partial class ForgeEditor
{
	private static readonly TimeSpan Blink = TimeSpan.FromMilliseconds(500);
	private bool _blinkQueued;

	/// <summary>The window of a private conversation: what was said, and the reply below it.</summary>
	private sealed class TalkView(string server, Conversation talk) : ChatPane("talk:" + talk.Account)
	{
		public string Server => server;
		public Conversation Talk => talk;
		public CodeEditorState Reply { get; } = new() { LineNumbers = false, GutterGap = 3, Wrap = true, Highlight = false, AutoIndent = false, LineHeight = 1.25 };
		public ButtonState Edge { get; } = new();
		public int ReplyHeight { get; set; }
		public bool Sends { get; set; }
		public string Problem { get; set; } = "";

		/// <summary>Whether the reply gets the keys when the conversation is drawn as a tab.</summary>
		public bool WantsKeys { get; set; }
	}

	/// <summary>A window with a long text that can be searched.</summary>
	private sealed class TextView(string id)
	{
		public string Id => id;
		public CodeEditorState Text { get; } = new() { LineNumbers = false, GutterGap = 4, ReadOnly = true, LineHeight = 1.3 };
		public InputState Search { get; } = new();
		public string Note { get; set; } = "";
	}

	[GeneratedRegex(@"^.+ \([A-Z][a-z]{2} [A-Z][a-z]{2} \d\d \d\d:\d\d:\d\d \d{4}\):$", RegexOptions.Multiline)]
	private static partial Regex HistoryHeader();

	/// <summary>Whether what waits for the user is lit right now; asks for the frame in which that changes.</summary>
	private bool Blinks()
	{
		if (!_blinkQueued)
		{
			_blinkQueued = true;
			Fire(async () =>
			{
				await Task.Delay(Blink).ConfigureAwait(true);
				_blinkQueued = false;
			});
		}
		return Environment.TickCount64 / (long)Blink.TotalMilliseconds % 2 == 0;
	}

	private void OpenTalk(ServerConnection server, Conversation talk)
	{
		if (FloatOf(talk) is { } open)
		{
			OpenFloat(open);
			return;
		}
		if (TabNamed(server.Name) is { } tab && PinnedOf(tab).Find(pinned => pinned.Talk == talk) is { } known)
			ShowTalkTab(tab, known);
		else
			OpenFloat(TalkWindow(server, new TalkView(server.Name, talk)));
	}

	private FloatWindow TalkWindow(ServerConnection server, TalkView view)
	{
		var talk = view.Talk;
		FloatWindow window = null!;
		return window = new FloatWindow
		{
			Kind = "talk",
			Id = WindowId(server, "talk:" + talk.Account),
			Server = server.Name,
			Talk = view,
			Title = () => "PM: " + talk.Name + (talk.Server != "" ? " (on " + talk.Server + ")" : _servers.Count > 1 ? " - " + server.Name : ""),
			Size = new PointI(400, 320),
			Least = new PointI(240, 180),
			Field = view.Reply,
			Draw = (c, r) => DrawTalk(c, r, view, window),
		};
	}

	/// <summary>Draws a conversation in its window, or as a tab of the output when it has none.</summary>
	private void DrawTalk(UiContext c, RectI r, TalkView view, FloatWindow? window)
	{
		if (ServerNamed(view.Server) is not { } server)
			return;
		server.MarkRead(view.Talk);
		var here = server.PlayerOf(view.Talk) is not null;
		var (note, color) = view.Problem != "" ? (view.Problem, c.Th.Error) : !server.IsOpen ? ("Not connected", c.Th.Error) : here ? ("", c.Th.TextDim) : ("Offline", c.Th.TextDim);
		var (gap, least) = (c.Dp(6), c.Dp(window is null ? 23 : 30));
		var row = RectI.From(r.Min.X + gap, r.Max.Y - c.Dp(27), r.Max.X - gap, r.Max.Y - c.Dp(4));
		var send = RectI.From(row.Max.X - c.Dp(64), row.Min.Y, row.Max.X, row.Max.Y);
		var past = RectI.From(window is null ? send.Min.X - c.Dp(68) : row.Min.X, row.Min.Y, window is null ? send.Min.X - c.Dp(4) : row.Min.X + c.Dp(64), row.Max.Y);
		var says = window is not null ? RectI.From(past.Max.X + c.Dp(8), row.Min.Y, send.Min.X - c.Dp(8), row.Max.Y)
			: RectI.From(past.Min.X - gap - (note == "" ? 0 : Math.Min(c.Dp(170), c.Measure(note, c.Metrics.SmallSize, c.Metrics.FontName, 1 << 20, TextAlign.Start).X + 2)), row.Min.Y, past.Min.X - gap, row.Max.Y);
		if (view.ReplyHeight == 0)
			view.ReplyHeight = c.Dp(window is null ? 23 : 58);
		var low = window is null ? row.Max.Y : r.Max.Y - c.Dp(32);
		view.ReplyHeight = Clamp(view.ReplyHeight, least, Math.Max(least, low - r.Min.Y - c.Dp(window is null ? 30 : 60)));
		var reply = RectI.From(row.Min.X, low - view.ReplyHeight, window is null ? says.Min.X - (note == "" ? 0 : gap) : row.Max.X, low);
		var edge = RectI.From(r.Min.X, reply.Min.Y - c.Dp(6), r.Max.X, reply.Min.Y - c.Dp(3));
		var lines = RectI.From(r.Min.X, r.Min.Y, r.Max.X, edge.Min.Y);
		c.Fill(lines, c.Th.PanelDark);
		DrawChat(c, view, lines, view.Talk.Lines, typed =>
		{
			view.Reply.Editor.Insert(typed);
			c.Frame.Focus(view.Reply);
		});
		if (c.Splitter(view.Edge, edge, false) is not 0 and var moved)
			view.ReplyHeight -= moved;
		c.MarkRect("talk.reply:" + view.Talk.Account, reply);
		DrawReply(c, reply, view, window);
		c.MarkRect("talk.history:" + view.Talk.Account, past);
		if (c.Button(Bs("talk.history:" + view.Talk.Account), past, "History", new ButtonOptions { Kind = ButtonKind.Toolbar, Tooltip = "Show all messages with " + view.Talk.Account }))
			OpenHistory(server, view.Talk.Account);
		c.MarkRect("talk.send:" + view.Talk.Account, send);
		if (c.Button(Bs("talk.send:" + view.Talk.Account), send, view.Sends ? "..." : "Send", new ButtonOptions { Kind = ButtonKind.Toolbar, Disabled = view.Sends || view.Reply.Text.Trim() == "", Tooltip = "Enter sends, Ctrl+Enter starts a new line" }))
			SendReply(server, view);
		OneLine(c, says, note, c.Metrics.SmallSize, color);
		if (window is not null || !view.WantsKeys || KeysHeld)
			return;
		view.WantsKeys = false;
		c.Frame.Focus(view.Reply);
	}

	private void DrawReply(UiContext c, RectI r, TalkView view, FloatWindow? window)
	{
		var state = view.Reply;
		c.Fill(r, c.Th.InputBg);
		c.Stroke(r, 1, c.Frame.IsFocused(state) ? c.Th.InputFocus : c.Th.InputBorder);
		(state.Font, state.Size) = (c.Metrics.FontName, c.Metrics.BodySize);
		(state.Colors.Background, state.Colors.Foreground, state.Colors.Selection, state.Colors.Line) = (c.Th.InputBg, c.Th.InputText, c.Th.SelectionBg, c.Th.InputBg);
		state.KeyHook = key =>
		{
			if (key.Name == KeyNames.Escape)
			{
				if (window is not null)
					CloseFloat(c, window);
				return true;
			}
			if (key.Name is not (KeyNames.Return or KeyNames.Enter))
				return false;
			if ((key.Modifiers & (KeyModifiers.Ctrl | KeyModifiers.Shift)) != 0)
				state.Editor.Insert("\n");
			else if (ServerNamed(view.Server) is { } server)
				SendReply(server, view);
			return true;
		};
		var inner = r.Inset(c.Dp(3));
		c.CodeEditor(state, inner);
		if (state.Text == "")
			c.Text(RectI.From(inner.Min.X + c.Dp(6), inner.Min.Y + 1, inner.Max.X, inner.Min.Y + c.Dp(18)), "Message to " + (view.Talk.Nickname == "" ? view.Talk.Account : view.Talk.Nickname) + (view.Talk.Server == "" ? "" : " on " + view.Talk.Server), c.Metrics.BodySize, c.Th.Placeholder, TextAlign.Start);
	}

	private void SendReply(ServerConnection server, TalkView view)
	{
		var text = view.Reply.Text.TrimEnd();
		if (view.Sends || text.Trim() == "")
			return;
		(view.Sends, view.Problem) = (true, "");
		Fire(async () =>
		{
			try
			{
				await server.SendMessageAsync(view.Talk, text).ConfigureAwait(true);
				view.Held = false;
				if (view.Reply.Text.TrimEnd() == text)
					view.Reply.SetText("");
			}
			catch (IOException failure)
			{
				view.Problem = failure.Message;
			}
			finally
			{
				view.Sends = false;
			}
		});
	}

	/// <summary>Shows all messages that were kept with an account, the latest ones first in view.</summary>
	private void OpenHistory(ServerConnection server, string account) => Fire(async () =>
	{
		var text = await server.ReadHistoryAsync(account).ConfigureAwait(true);
		OpenText(server, "history:" + account, "Messages with " + account, text == "" ? "There are no messages with " + account + "." : text, HistoryHeader(), true);
	});

	/// <summary>Opens a window with a long text.</summary>
	/// <param name="server">The server it is about; null for none.</param>
	/// <param name="id">Names the window; an open one with the same name gets the new text.</param>
	/// <param name="title">The title.</param>
	/// <param name="text">The text.</param>
	/// <param name="headers">Finds the parts that stand out.</param>
	/// <param name="atEnd">Whether the end is in view first.</param>
	private void OpenText(ServerConnection? server, string id, string title, string text, Regex headers, bool atEnd)
	{
		id = server is null ? id : WindowId(server, id);
		var view = new TextView(id);
		view.Text.SetText(text);
		view.Text.Tokens = [.. headers.Matches(text).Select(match => new SyntaxToken(match.Index, match.Index + match.Length, "header"))];
		if (atEnd)
			view.Text.Editor.SetCaret(text.Length, false);
		_floats.RemoveAll(window => window.Id == id && window.Server == (server?.Name ?? ""));
		OpenFloat(new FloatWindow
		{
			Kind = "text",
			Id = id,
			Server = server?.Name ?? "",
			Title = () => title,
			Size = new PointI(560, 420),
			Least = new PointI(260, 160),
			Field = view.Text,
			Draw = (c, r) => DrawText(c, r, view),
		});
	}

	private void DrawText(UiContext c, RectI r, TextView view)
	{
		var foot = RectI.From(r.Min.X, r.Max.Y - c.Dp(32), r.Max.X, r.Max.Y);
		var state = view.Text;
		var colors = state.Colors;
		(state.Font, state.Size) = (c.Metrics.FontName, c.Metrics.BodySize);
		(colors.Background, colors.Foreground, colors.Selection, colors.Line, colors.Scopes["header"]) = (c.Th.PanelDark, c.Th.Text, c.Th.SelectionBg, c.Th.PanelDark, c.Th.Accent);
		var pane = RectI.From(r.Min.X, r.Min.Y, r.Max.X, foot.Min.Y);
		c.MarkRect("text:" + view.Id, pane);
		c.CodeEditor(state, pane);
		var field = RectI.From(foot.Min.X + c.Dp(6), foot.Min.Y + c.Dp(5), Math.Min(foot.Max.X - c.Dp(6), foot.Min.X + c.Dp(240)), foot.Max.Y - c.Dp(4));
		c.MarkRect("text.search:" + view.Id, field);
		var (wanted, _) = c.Input(view.Search, field, "", "Search");
		OneLine(c, RectI.From(field.Max.X + c.Dp(8), foot.Min.Y, foot.Max.X - c.Dp(6), foot.Max.Y), view.Note, c.Metrics.SmallSize, c.Th.TextDim);
		if (!view.Search.Submitted)
			return;
		view.Search.Submitted = false;
		var at = wanted == "" ? -1 : state.Text.IndexOf(wanted, state.Editor.SelectionEnd, StringComparison.OrdinalIgnoreCase);
		if (at < 0 && wanted != "")
			at = state.Text.IndexOf(wanted, StringComparison.OrdinalIgnoreCase);
		view.Note = at >= 0 || wanted == "" ? "" : "Not found";
		if (at < 0)
			return;
		state.Editor.SetCaret(at, false);
		state.Editor.SetCaret(at + wanted.Length, true);
		c.Frame.Focus(view.Search);
	}

	/// <summary>The icon of a player: the status, in turn with the kind of a message that was not read yet.</summary>
	private PixelImage? PlayerIcon(RcPlayer? player, Conversation? talk)
	{
		if (talk is { Unread: > 0 } && Blinks())
			return Assets.Image("icons/players/message-" + talk.Kind.ToString().ToLowerInvariant() + ".png");
		var status = player is null || Server is not { } server ? "" : server.StatusOf(player);
		return (status == "" ? null : Assets.Image("icons/players/" + status + ".png")) ?? Assets.Image("icons/players/online.png");
	}

	/// <summary>The rows of the players of another server.</summary>
	private static IEnumerable<ExplorerNode> PlayerNodesOn(ServerConnection server, string other)
	{
		var talks = server.Conversations.ToDictionary(talk => talk.Account, StringComparer.OrdinalIgnoreCase);
		return server.PlayersOn(other).Select(player => new ExplorerNode { Kind = NodeKind.Player, Label = player.Account == "" ? player.NicknameOnServer : player.Account, Id = "player:" + player.Id.ToString(CultureInfo.InvariantCulture), Note = player.Level, Player = player, Talk = talks.GetValueOrDefault(player.Account) });
	}

	/// <summary>The rows of the players: who is here, then who left or is elsewhere and has a message waiting.</summary>
	private static IEnumerable<ExplorerNode> PlayerNodes(ServerConnection server)
	{
		var players = server.Players;
		var talks = server.Conversations.ToDictionary(talk => talk.Account, StringComparer.OrdinalIgnoreCase);
		return players.Select(player => new ExplorerNode { Kind = NodeKind.Player, Label = player.Account, Id = "player:" + player.Id.ToString(CultureInfo.InvariantCulture), Note = player.Level, Player = player, Talk = talks.GetValueOrDefault(player.Account) })
			.Concat(server.Conversations.Where(talk => talk.Unread > 0 && !players.Any(player => player.Account.Equals(talk.Account, StringComparison.OrdinalIgnoreCase)))
				.Select(talk => new ExplorerNode { Kind = NodeKind.Player, Label = talk.Account, Id = "talk:" + talk.Account, Note = talk.Server == "" ? "Offline" : talk.Server, Talk = talk }));
	}
}
