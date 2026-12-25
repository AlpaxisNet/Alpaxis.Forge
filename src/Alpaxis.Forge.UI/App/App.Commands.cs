using System;
using System.Collections.Generic;
using System.Linq;
using Alpaxis.Forge.Geometry;
using Alpaxis.Forge.Remote;
using Alpaxis.Forge.Scripting;
using Alpaxis.Forge.Theme;
using Alpaxis.Forge.UI.Toolkit;

namespace Alpaxis.Forge.UI.App;

public sealed partial class ForgeEditor
{
	private const int MostProposals = 10;
	private const int MostHelpLines = 30;
	private readonly ScrollState _proposalScroll = new();
	private IReadOnlyList<ChatSuggestion> _proposals = [];
	private int _proposal = -1;
	private int _proposalSeen = -1;
	private RectI _proposalField;
	private bool _overProposals;

	/// <summary>The line the suggestions were found for.</summary>
	private (string Line, int Caret) _proposalBase = ("", 0);

	/// <summary>The line as it was last looked at; null when it has to be looked at again.</summary>
	private string? _proposalLine = "";

	/// <summary>What is typed in the line below the output.</summary>
	public string CommandLine => _command.Text;

	private void CloseProposals() => (_proposals, _proposal, _proposalLine) = ([], -1, _command.Text);

	/// <summary>Finds the commands and players that fit what is typed in the line below the output.</summary>
	private void FindProposals(UiContext c, RectI field, ServerConnection server, bool toStaff)
	{
		_proposalField = field;
		if (!c.Focused(_command) && !_overProposals)
			CloseProposals();
		if (_command.Text == _proposalLine)
			return;
		(_proposalBase, _proposalLine, _proposal, _proposalScroll.Offset) = ((_command.Text, _command.Editor.Caret), _command.Text, -1, 0);
		_proposals = [.. ChatSuggestions.For(_command.Text, _command.Editor.Caret, server.Players, server.Account).Where(suggestion => toStaff || suggestion.IsPlayer)];
	}

	/// <summary>Chooses among the suggestions with the keys: Tab puts the next one in, the arrows mark one and Enter puts it in.</summary>
	private bool ProposalKey(KeyEventData key)
	{
		if (_proposals.Count == 0)
			return false;
		var back = (key.Modifiers & KeyModifiers.Shift) != 0;
		switch (key.Name)
		{
			case KeyNames.Tab:
				MarkProposal(back ? -1 : 1);
				PutProposal(_proposal);
				return true;
			case KeyNames.UpArrow or KeyNames.DownArrow:
				MarkProposal(key.Name == KeyNames.UpArrow ? -1 : 1);
				return true;
			case KeyNames.Escape:
				CloseProposals();
				return true;
			case KeyNames.Return or KeyNames.Enter when _proposal >= 0 && _command.Text == _proposalBase.Line:
				PutProposal(_proposal);
				_proposalLine = null;
				return true;
			default:
				return false;
		}
	}

	private void MarkProposal(int step) => _proposal = _proposal < 0 ? (step > 0 ? 0 : _proposals.Count - 1) : (_proposal + step + _proposals.Count) % _proposals.Count;

	private void PutProposal(int index)
	{
		var (line, caret) = ChatSuggestions.Put(_proposalBase.Line, _proposalBase.Caret, _proposals[index]);
		_command.SetText(line);
		_command.Editor.SetCaret(caret, false);
		_proposalLine = line;
	}

	private void DrawProposals(UiContext c)
	{
		if (_proposals.Count == 0 || _proposalField == default)
		{
			_overProposals = false;
			return;
		}
		var (field, height) = (_proposalField, c.Dp(20));
		_proposalField = default;
		var shown = Math.Min(MostProposals, _proposals.Count);
		var box = RectI.From(field.Min.X, field.Min.Y - 3 - shown * height - 2, Math.Min(field.Max.X, field.Min.X + c.Dp(560)), field.Min.Y - 3);
		c.MarkRect("proposals", box);
		c.Shadow(box);
		c.Fill(box, c.Th.MenuBg);
		c.Stroke(box, 1, c.Th.BorderHover);
		var view = box.Inset(1);
		var list = RectI.From(view.Min.X, view.Min.Y, view.Max.X - (_proposals.Count > shown ? c.BarWidth : 0), view.Max.Y);
		var info = Area("proposals").Update(c.Frame, list, PointerCursor.Pointer);
		_overProposals = info.Hover || info.Pressed;
		_proposalScroll.Offset += Area("proposals.scroll").UpdateScroll(c.Frame, view);
		if (_proposal >= 0 && _proposal != _proposalSeen)
			_proposalScroll.Offset = Clamp(_proposalScroll.Offset, (_proposal + 1) * height - view.Dy, _proposal * height);
		_proposalSeen = _proposal;
		_proposalScroll.Clamp(Math.Max(0, _proposals.Count * height - view.Dy));
		ScrollBar(c, "proposals.bar", view, _proposalScroll, _proposals.Count * height);
		var clicked = -1;
		c.WithClip(list, () =>
		{
			for (var index = _proposalScroll.Offset / height; index < _proposals.Count; index++)
			{
				var top = view.Min.Y + index * height - _proposalScroll.Offset;
				if (top >= view.Max.Y)
					break;
				var suggestion = _proposals[index];
				var row = RectI.From(list.Min.X, top, list.Max.X, top + height);
				c.MarkRect("proposal:" + suggestion.Insert, row);
				var hover = info.Hover && (info.Position + list.Min).In(row);
				if (index == _proposal || hover)
					c.Fill(row, index == _proposal ? c.Th.SelectionBg : c.Th.MenuHover);
				if (hover && info.Clicked)
					clicked = index;
				DrawProposal(c, row, suggestion, index == _proposal);
			}
		});
		if (clicked < 0)
			return;
		PutProposal(clicked);
		_proposalLine = null;
		c.Frame.Focus(_command);
		c.Invalidate();
	}

	private static void DrawProposal(UiContext c, RectI row, ChatSuggestion suggestion, bool marked)
	{
		var x = row.Min.X + c.Dp(8);
		var name = c.Measure(suggestion.Insert, c.Metrics.BodySize, c.Metrics.FontName, 1 << 20, TextAlign.Start).X;
		var about = c.Measure(suggestion.About, c.Metrics.SmallSize, c.Metrics.FontName, 1 << 20, TextAlign.Start).X;
		var dim = marked ? c.Th.Text : c.Th.TextDim;
		c.TextMid(RectI.From(x, row.Min.Y, row.Max.X, row.Max.Y), suggestion.Insert, c.Metrics.BodySize, c.Th.Text, TextAlign.Start);
		var end = Math.Max(x + name + c.Dp(8), row.Max.X - c.Dp(8) - about);
		OneLine(c, RectI.From(x + name + c.Dp(8), row.Min.Y, end - c.Dp(8), row.Max.Y), suggestion.Takes, c.Metrics.SmallSize, marked ? c.Th.Text : c.Th.Accent);
		OneLine(c, RectI.From(end, row.Min.Y, row.Max.X - c.Dp(6), row.Max.Y), suggestion.About, c.Metrics.SmallSize, dim);
	}

	/// <summary>Does what a line says when it is a command of this program; false when it has to be sent.</summary>
	private bool RunCommand(UiContext c, ServerConnection server, string text)
	{
		var command = text.ToLowerInvariant();
		switch (command)
		{
			case "/clear":
				OutView.Clears = true;
				c.Invalidate();
				return true;
			case "/clear all":
				server.ClearOutput(_ => true);
				foreach (var channel in server.Channels)
					channel.Clear();
				return true;
			case "/reconnect" or "/rc":
				if (_servers.Find(tab => tab.Connection == server) is { } tab)
				{
					server.Dispose();
					Reconnect(tab);
				}
				return true;
			case "/rchelp":
				foreach (var line in OwnCommands)
					server.Report(line);
				return true;
			case "/help":
				server.Report("/rchelp lists the commands of this program.");
				return false;
		}
		if (command.StartsWith("/scripthelp2", StringComparison.Ordinal) && (text.Length == 12 || text[12] == ' '))
		{
			foreach (var line in HelpOn(text[12..].Trim()))
				server.Report(line);
			return true;
		}
		if (command.StartsWith("/openban ", StringComparison.Ordinal) || command == "/openban")
		{
			var account = text.Length > 9 ? text[9..].Trim() : server.Account;
			Fire(async () => _status = await server.Session.RequestBanHistoryAsync(account).ConfigureAwait(true) ? "Asked for the ban history of " + account : server.Name + " is not connected.");
			return true;
		}
		if (command.StartsWith("/find ", StringComparison.Ordinal) && Shared.On("separatefindresults"))
		{
			server.ClearOutput(line => line.Source == OutputSource.Found);
			OutView.Wanted = FoundTab;
		}
		return false;
	}

	private static readonly string[] OwnCommands =
	[
		"/clear empties the output, /clear all the channels too.",
		"/nc connect and /nc disconnect (or /nc c and /nc dc) connect to the NPC server and disconnect from it.",
		"/reconnect (or /rc) connects to the server again.",
		"/scripthelp2 text searches the script functions this program knows.",
		"/join #channel joins a channel, /part leaves the one that is shown.",
	];

	/// <summary>The script functions with a text in their name, or all about the one with that name.</summary>
	private IEnumerable<string> HelpOn(string wanted)
	{
		static string Head(ApiDefinition definition) => definition.Signature + (definition.Scope == "" ? "" : " [" + definition.Scope.ToUpperInvariant() + "]");
		var found = _api.Definitions.Where(definition => definition.Name.Contains(wanted, StringComparison.OrdinalIgnoreCase)).ToList();
		if (found.Count == 0)
			return ["There is no script function with \"" + wanted + "\" in its name."];
		if (found.Find(definition => definition.Name.Equals(wanted, StringComparison.OrdinalIgnoreCase)) is { } exact)
			return new[] { Head(exact), exact.Returns == "" ? "" : "Returns: " + exact.Returns, exact.Description, exact.Example == "" ? "" : "Example: " + exact.Example }.Where(line => line != "");
		return found.Take(MostHelpLines).Select(definition => Head(definition) + (definition.Description == "" ? "" : " - " + definition.Description)).Concat(found.Count > MostHelpLines ? ["... and " + (found.Count - MostHelpLines).ToString(System.Globalization.CultureInfo.InvariantCulture) + " more. Write more of the name to see fewer."] : []);
	}
}
