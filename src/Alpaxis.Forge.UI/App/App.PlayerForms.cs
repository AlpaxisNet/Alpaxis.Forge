using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Alpaxis.Forge.Formats;
using Alpaxis.Forge.Geometry;
using Alpaxis.Forge.Protocol.Session;
using Alpaxis.Forge.Protocol.Text;
using Alpaxis.Forge.Remote;
using Alpaxis.Forge.Text;
using Alpaxis.Forge.UI.Toolkit;

namespace Alpaxis.Forge.UI.App;

public sealed partial class ForgeEditor
{
	private const int KnownRights = (1 << 20) - 1;
	private const int UnnamedRight = 13;
	private static readonly int[] RightPresets = [0b111, 0b1110_1111, (1 << 15) - 1, KnownRights];
	private static readonly (int Bit, string Label)[] RightLabels =
	[
		(0, "Warpto XY"), (15, "Set server flags"), (1, "Warpto player"), (10, "Change rights"), (2, "Warp players"), (11, "Ban players"), (3, "Update level"), (12, "Change comments"), (4, "Disconnect players"), (14, "Change staff accounts"),
		(5, "View player attributes"), (16, "Change server options"), (6, "Set player attributes"), (17, "Edit folder configuration"), (7, "Set the own attributes"), (18, "Edit folder rights"), (8, "Reset attributes"), (19, "NPC-Control"), (9, "Admin message"),
	];
	private static readonly string[] AttributeStats = ["Account", "Last IP", "Kills", "Deaths", "Online Seconds", "Rating", "Rating Deviation"];
	private static readonly string[] AttributeLook = ["Head Image", "Body Image", "Animation", "Skin Color", "Coat Color", "Sleeves Color", "Shoes Color", "Belt Color"];
	private static readonly string[] AttributeBasics = ["Level", "X", "Y", "Hearts", "Full Hearts", "AP", "MP", "Gralats", "Glove", "Bombs", "Arrows", "Sword Power", "Sword Image", "Shield Power", "Shield Image"];
	private static readonly string[] AttributeChecks = ["Male", "Weapons Enabled", "Spin Attack"];
	private static readonly string[] AttributeStates = ["Paused", "Hidden", "Dead", "Hide sword"];
	private static readonly string[] ProfileLabels = ["Real name", "Age", "Sex", "Country", "Messenger", "E-mail", "Homepage", "Fav. hangout"];
	private static readonly string[] ProfileNames = ["Real Name", "Age", "Sex", "Country", "Messenger", "E-Mail", "Homepage", "Fav. Hangout"];
	private static readonly string[] ProfileStats = ["Kills", "Deaths", "Maxpower", "Rating", "Alignment", "Gralat", "Swordpower", "Spin"];

	[GeneratedRegex(@"^\d{4}-\d\d-\d\d \d\d:\d\d(:\d\d| UTC ).*$", RegexOptions.Multiline)]
	private static partial Regex ListHeader();

	/// <summary>Shows what a server answers about players in windows, unless a tool of an agent asked for it.</summary>
	private void FollowPlayers(ServerConnection server)
	{
		var session = server.Session;
		session.PlayerRightsReceived += (_, e) => Show("rights", e.Account, () => OpenRights(server, e.Account, e.Rights));
		session.PlayerCommentsReceived += (_, e) => Show("comments", e.Account, () => OpenComments(server, e.Account, e.Text));
		session.ProfileReceived += (_, e) => Show("profile", e.Account, () => OpenProfile(server, e.Account, e.Fields));
		session.PlayerAttributesReceived += (_, e) =>
		{
			if (!server.Claims.TryTake("attributes", "#" + e.Attributes.PlayerId.ToString(CultureInfo.InvariantCulture)))
				Show("attributes", e.Account, () => OpenAttributes(server, e.Attributes, e.EditorText is { Length: > 0 } text ? text : e.Attributes.ToEditorText()));
		};
		session.AccountReceived += (_, e) => Show("account", e.Account.Account, () => OpenAccount(server, e.Account));
		session.AccountListReceived += (_, e) =>
		{
			if (!server.Claims.TryTake("accountlist", "*"))
				ShowAccounts(server, e.Accounts);
		};
		session.BanDataReceived += (_, e) => Show("ban", e.Account, () => OpenAccess(server, e.Account, e.ComputerId, e.Details));
		session.BanListReceived += (_, e) =>
		{
			if (e.Kind == "bantypes")
				server.BanTypes = BanRules.Types(e.Content);
			else if (e.Kind is "banhistory" or "staffactivity")
				Show(e.Kind, e.Account, () => OpenText(server, e.Kind + ":" + e.Account, (e.Kind == "banhistory" ? "Ban History of " : "Staff Activity of ") + e.Account, BanRules.HistoryText(e.Content), ListHeader(), false));
		};
		void Show(string kind, string account, Action open)
		{
			if (account != "" && !server.Claims.TryTake(kind, account))
				open();
		}
	}

	/// <summary>Lists what can be done with an account.</summary>
	/// <param name="name">The account.</param>
	/// <param name="player">The player who is online with it.</param>
	/// <param name="talk">The conversation with somebody who is not on this server.</param>
	/// <param name="add">Adds an entry.</param>
	/// <param name="line">Adds a line.</param>
	private void AddPlayerItems(string name, RcPlayer? player, Conversation? talk, Action<string, Action, bool> add, Action line)
	{
		void Add(string label, Action run) => add(label, run, false);
		if (player is not null || talk is { PlayerId: > 0 })
			Add("Private Message", () => OpenTalk(_menuServer!, player is null ? talk! : _menuServer!.TalkTo(player)));
		Add("Message History", () => OpenHistory(_menuServer!, name));
		Add("Ban History", () => Request(session => session.RequestBanHistoryAsync(name), "Asked for the ban history of " + name));
		Add("Staff Activity", () => Request(session => session.RequestStaffActivityAsync(name), "Asked for the staff activity of " + name));
		if (player is { IsExternal: true } || player is null && talk is { Server: not "" })
		{
			line();
			Add("Copy Account", () => CopyOut(name));
			return;
		}
		Add("Profile", () => Request(session => session.RequestProfileAsync(name), "Asked for the profile of " + name));
		line();
		Add("Edit Account", () => Request(session => session.RequestAccountAsync(name), "Asked for the account " + name));
		Add("Edit Attributes", () => Request(session => player is null ? session.RequestPlayerAttributesAsync(name) : session.RequestPlayerAttributesAsync(player.Id), "Asked for the attributes of " + name));
		Add("Edit Rights", () => Request(session => session.RequestPlayerRightsAsync(name), "Asked for the rights of " + name));
		Add("Edit Comments", () => Request(session => session.RequestPlayerCommentsAsync(name), "Asked for the comments of " + name));
		Add("Edit Access", () => Request(session => RequestAccess(session, name, player?.Id ?? -1), "Asked for the bans of " + name));
		if (player is not null)
		{
			line();
			Add("Admin Message...", () => OpenMessage(_menuServer!, "Admin Message to " + name, "Send", session => text => session.SendAdminMessageAsync(player.Id, text)));
			if (player.Level != "")
				Add("Warp...", () => AskText("Warp " + name, "Warp", [("Level", player.Level), ("X", "30"), ("Y", "30")], texts => Place(texts, (session, x, y) => session.WarpPlayerAsync(player.Id, texts[0], x, y), "Warped " + name)));
			if (FileTypes.IsLevel(player.Level))
				Add("Update Their Level", () => UpdateLevels(_menuServer, [player.Level]));
		}
		line();
		if (player is not null)
			add("Disconnect...", () => OpenMessage(_menuServer!, "Disconnect " + name, "Disconnect", session => text => session.DisconnectPlayerAsync(player.Id, text)), true);
		add("Reset...", () => AskConfirm("Do you really want to reset the attributes of " + name + "?", false, () => Request(session => session.ResetPlayerAsync(name), "Reset " + name)), true);
		line();
		Add("Copy Account", () => CopyOut(name));
		if (player is { Nickname: not "" })
			Add("Copy Nickname", () => CopyOut(player.Nickname));
		if (player is { Level: not "" })
			Add("Copy Level", () => CopyOut(player.Level));
	}

	/// <summary>Opens a window for a text of several lines that is sent once.</summary>
	private void OpenMessage(ServerConnection server, string title, string accept, Func<IRcSession, Func<string, Task<bool>>> send)
	{
		FormView form = null!;
		form = new FormView(WindowId(server, "message:" + title), rows => rows.Box("text"))
		{
			Accept = accept,
			Send = session => form["text"].Trim() is { Length: > 0 } text ? send(session)(text) : throw new FormatException("Write something first."),
		};
		OpenForm(server, "message", title, new PointI(360, 200), new PointI(240, 140), form, form.Box("text", "", true));
	}

	private static void ColorFolderRights(UiContext c, CodeEditorState box)
	{
		(box.Highlight, box.Tokens) = (true, FolderRightsText.Tokens(box.Text));
		foreach (var (scope, color) in new[] { ("read", c.Th.Success), ("write", c.Th.Warning), ("wildcard", c.Th.Accent), ("mark", c.Th.TextDim), ("wrong", c.Th.Error) })
			box.Colors.Scopes[scope] = color;
	}

	/// <summary>Says which line of the folder rights the server does not use, and returns where the note ends.</summary>
	private static int DrawFolderRightsNote(UiContext c, RectI r, FormView form)
	{
		if (form.Note != "" || FolderRightsText.WrongLine(form["folders"]) is not { } line)
			return r.Min.X;
		OneLine(c, r, "Line " + line.ToString(CultureInfo.InvariantCulture) + " is not used: write it like rw levels/*", c.Metrics.SmallSize, c.Th.Error);
		return r.Max.X;
	}

	private void OpenRights(ServerConnection server, string account, PlayerRights rights)
	{
		FormView form = null!;
		void Set(int bits)
		{
			for (var bit = 0; bit < 20; bit++)
				form.Checks["right" + bit.ToString(CultureInfo.InvariantCulture)] = (bits & (1 << bit)) != 0;
		}
		form = new FormView(WindowId(server, "rights:" + account), rows =>
		{
			if (rows.Tab == 1)
			{
				ColorFolderRights(rows.Context, form.Box("folders"));
				rows.Box("folders");
				return;
			}
			rows.Field("ip", "IP range(s)");
			rows.Checks(2, [.. RightLabels.Select(right => ("right" + right.Bit.ToString(CultureInfo.InvariantCulture), right.Label))]);
		})
		{
			Tabs = ["Rights", "Folder Rights"],
			Send = session => session.SetPlayerRightsAsync(account, new PlayerRights(
				(rights.Rights & ~KnownRights) | Enumerable.Range(0, 20).Where(bit => form.Checks["right" + bit.ToString(CultureInfo.InvariantCulture)]).Aggregate(0, (bits, bit) => bits | (1 << bit)), form["ip"], form["folders"])),
			Foot = (c, r) => form.Tab == 1 ? DrawFolderRightsNote(c, r, form) : DrawButtons(c, r, [("rights.preset:0", "Clear", "Take all rights away", () => Set(0)),
				.. RightPresets.Select((bits, index) => (index + 1).ToString(CultureInfo.InvariantCulture)).Select((name, index) => ("rights.preset:" + name, name, "Set the rights of staff group " + name, (Action)(() => Set(RightPresets[index]))))]),
		};
		form["ip"] = rights.IpRange;
		form.Box("folders", rights.Folders);
		Set(rights.Rights);
		OpenForm(server, "rights", "Edit Rights of " + account, new PointI(420, 370), new PointI(360, 220), form);
	}

	private void OpenComments(ServerConnection server, string account, string text)
	{
		FormView form = null!;
		form = new FormView(WindowId(server, "comments:" + account), rows => rows.Box("text")) { Accept = "Save", Done = "Saved.", Copy = ("comments", account, () => form["text"]), Send = session => session.SetPlayerCommentsAsync(account, form["text"]) };
		var field = form.Box("text", text, true);
		OpenForm(server, "comments", "Edit Comments of " + account, new PointI(420, 300), new PointI(240, 150), form, field);
	}

	private void OpenProfile(ServerConnection server, string account, IReadOnlyList<string> fields)
	{
		string Of(int index) => index < fields.Count ? fields[index] : "";
		static string Line(string text) => text.ReplaceLineEndings(" ").Trim();
		FormView form = null!;
		string Compose() => string.Concat(ProfileNames.Select((name, index) => name + ": " + Line(form[index.ToString(CultureInfo.InvariantCulture)]) + "\n")) + "Favourite Quote: " + Line(form["8"]) + "\nOnline Time: " + Of(9) + "\n";
		form = new FormView(WindowId(server, "profile:" + account), rows =>
		{
			var (c, top, left, right) = (rows.Context, rows.Y, rows.Left, rows.Right);
			rows.Labels = c.Dp(88);
			rows.Right = left + (right - left) * 3 / 5;
			for (var index = 0; index < ProfileLabels.Length; index++)
				if (index == 2)
					rows.Choice("2", ProfileLabels[index], ["unknown", "male", "female"]);
				else
					rows.Field(index.ToString(CultureInfo.InvariantCulture), ProfileLabels[index]);
			rows.Caption("Favourite quote");
			rows.Box("8", 40);
			var bottom = rows.Y;
			(rows.Y, rows.Left, rows.Right) = (top, rows.Right + c.Dp(16), right);
			rows.Field("level", "Level");
			rows.Field("online", "Online time");
			for (var index = 0; index < ProfileStats.Length && index + 11 < fields.Count; index++)
				rows.Text(ProfileStats[index] + ": " + fields[index + 11], c.Th.TextDim);
			rows.Y = Math.Max(bottom, rows.Y);
		})
		{
			Copy = ("profile", account, Compose),
			Send = session => session.SetProfileAsync(account, ProfileText.Parse(Compose())),
		};
		for (var index = 0; index < ProfileLabels.Length; index++)
			form[index.ToString(CultureInfo.InvariantCulture)] = Of(index);
		form.Box("8", Of(8), true);
		form.Fix("online", Of(9));
		form.Fix("level", Of(10));
		OpenForm(server, "profile", "Profile of " + account, new PointI(560, 370), new PointI(420, 260), form);
	}

	private void OpenAttributes(ServerConnection server, PlayerAttributes attributes, string text)
	{
		var account = attributes.Account;
		var values = new Dictionary<string, string>(StringComparer.Ordinal);
		var parts = new Dictionary<string, List<string>>(StringComparer.Ordinal) { ["Chests"] = [], ["Weapons"] = [], ["Script Flags"] = [] };
		var part = "";
		foreach (var line in text.ReplaceLineEndings("\n").Split('\n'))
		{
			if (line.StartsWith('[') && line.EndsWith(']'))
				part = line[1..^1];
			else if (parts.TryGetValue(part, out var lines) && line != "")
				lines.Add(line);
			else if (line.IndexOf(':', StringComparison.Ordinal) is >= 0 and var colon)
				values.TryAdd(line[..colon], line[(colon + 1)..] is ['\u0020', ..] value ? value[1..] : line[(colon + 1)..]);
		}
		string Of(string key) => values.GetValueOrDefault(key) ?? "";
		bool Is(string key) => Of(key).Contains("true", StringComparison.Ordinal);
		static string Yes(bool on) => on ? "true" : "false";
		var chests = parts["Chests"];
		var marked = new HashSet<int>();
		FormView form = null!;
		string Compose()
		{
			var result = new StringBuilder();
			void Section(string name, string[] keys)
			{
				result.Append('[').Append(name).Append("]\n");
				foreach (var key in keys)
					result.Append(key).Append(": ").Append(form[key]).Append('\n');
			}
			void Lines(string name, IEnumerable<string> lines)
			{
				result.Append('[').Append(name).Append("]\n");
				foreach (var line in lines.Where(line => line.Trim() != ""))
					result.Append(line).Append('\n');
				result.Append('\n');
			}
			Section("Stats", AttributeStats);
			Section("Look", AttributeLook);
			Section("Basic Attributes", AttributeBasics);
			foreach (var key in AttributeChecks)
				result.Append(key).Append(": ").Append(Yes(form.Checks[key])).Append('\n');
			foreach (var key in AttributeStates)
				result.Append(key).Append(": ").Append(Yes(Is(key))).Append('\n');
			Lines("Chests", chests);
			Lines("Weapons", form["Weapons"].Split('\n'));
			Lines("Script Flags", form["Script Flags"].Split('\n'));
			return result.ToString();
		}
		form = new FormView(WindowId(server, "attributes:" + account), rows =>
		{
			switch (rows.Tab)
			{
				case 0:
					foreach (var key in AttributeStats)
						rows.Field(key, key);
					break;
				case 1:
					foreach (var key in AttributeLook)
						if (key.EndsWith(" Color", StringComparison.Ordinal))
							rows.Choice(key, key, ColorNames.All);
						else
							rows.Field(key, key);
					break;
				case 2:
					rows.Labels = rows.Context.Dp(80);
					rows.Field("Level", "Level");
					rows.Pair("X", "X", "Y", "Y");
					rows.Pair("Hearts", "Hearts", "Full Hearts", "Full hearts");
					rows.Pair("AP", "AP", "MP", "MP");
					rows.Pair("Gralats", "Gralats", "Glove", "Glove");
					rows.Pair("Bombs", "Bombs", "Arrows", "Arrows");
					rows.Pair("Sword Power", "Sword", "Sword Image", "Image");
					rows.Pair("Shield Power", "Shield", "Shield Image", "Image");
					rows.Checks(3, ("Male", "Male"), ("Weapons Enabled", "Weapons enabled"), ("Spin Attack", "Spin attack"));
					break;
				case 3:
					rows.Caption(chests.Count == 0 ? "No chest was opened yet." : "Opened chests:");
					rows.List("chests", [.. chests.Select(chest => chest.Split(':', 3) is [_, _, var place] ? place : chest)], marked);
					break;
				default:
					rows.Box(rows.Tab == 4 ? "Weapons" : "Script Flags");
					break;
			}
		})
		{
			Tabs = ["Stats", "Look", "Basic Attributes", "Chests", "Weapons", "Script Flags"],
			Copy = ("attributes", account, Compose),
			Send = session =>
			{
				var changed = PlayerAttributesText.Parse(Compose());
				(changed.Account, changed.World, changed.PlayerId) = (account, attributes.World, attributes.PlayerId);
				return session.SetPlayerAttributesAsync(account, changed);
			},
			Foot = (c, r) =>
			{
				if (form.Tab != 3 || chests.Count == 0)
					return r.Min.X;
				var fill = RectI.From(r.Min.X, r.Min.Y, r.Min.X + c.Dp(130), r.Max.Y);
				c.MarkRect("attributes.fill", fill);
				if (c.Button(Bs("attributes.fill"), fill, "Fill selected chests", new ButtonOptions { Kind = ButtonKind.Toolbar, Disabled = marked.Count == 0, Tooltip = "The player can open them again" }))
				{
					foreach (var index in marked.OrderDescending())
						chests.RemoveAt(index);
					marked.Clear();
				}
				return fill.Max.X;
			},
		};
		foreach (var key in AttributeStats)
			form.Fix(key, Of(key));
		foreach (var key in AttributeLook.Concat(AttributeBasics))
			form[key] = Of(key);
		foreach (var key in AttributeChecks)
			form.Checks[key] = Is(key);
		form.Box("Weapons", string.Join('\n', parts["Weapons"]));
		form.Box("Script Flags", string.Join('\n', parts["Script Flags"]));
		OpenForm(server, "attributes", "Edit Attributes of " + account, new PointI(470, 350), new PointI(430, 200), form);
	}
}
