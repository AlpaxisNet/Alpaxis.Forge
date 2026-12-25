using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using Alpaxis.Forge.Geometry;
using Alpaxis.Forge.Protocol.Session;
using Alpaxis.Forge.Remote;
using Alpaxis.Forge.UI.Toolkit;

namespace Alpaxis.Forge.UI.App;

public sealed partial class ForgeEditor
{
	private static readonly string[] BanScopes = ["Local Ban", "Global Ban", "Computer Ban", "Global Computer Ban"];

	/// <summary>What the access window knows about one kind of ban.</summary>
	/// <param name="index">Its place in <see cref="BanScopes"/>.</param>
	/// <param name="target">The account or computer it bans.</param>
	/// <param name="ban">The ban that is in force.</param>
	private sealed class BanScope(int index, string target, BanRecord? ban)
	{
		public string Key => "ban" + index.ToString(CultureInfo.InvariantCulture);
		public string Title => BanScopes[index];
		public string World => (index & 1) == 0 ? "local" : "all";
		public string Target => target;
		public string Release => ban?.Release ?? "";

		/// <summary>The name of the chosen type; the first type of the server until one is chosen.</summary>
		public string? Type { get; set; } = ban?.Type;

		/// <summary>The types to choose from; the one of the ban comes first when the server does not offer it.</summary>
		public IReadOnlyList<BanType> Types(IReadOnlyList<BanType> offered) =>
			ban is not null && offered.All(type => type.Name != ban.Type) ? [new BanType(ban.Type, 0) { Unlisted = true }, .. offered] : offered;

		public BanType? Chosen(IReadOnlyList<BanType> offered) => Types(offered) is { Count: > 0 } types ? types.FirstOrDefault(type => type.Name == Type) ?? types[0] : null;
	}

	/// <summary>Asks a server for the bans of an account; the answer opens the window.</summary>
	private static async Task<bool> RequestAccess(IRcSession session, string account, int player) =>
		session.UseNewBanProtocol ? await session.RequestBanTypesAsync().ConfigureAwait(true) & await session.RequestNewPlayerBanAsync(account, player).ConfigureAwait(true) : await session.RequestLegacyPlayerBanAsync(account).ConfigureAwait(true);

	private void OpenAccess(ServerConnection server, string account, string computerId, string details)
	{
		var loaded = DateTimeOffset.UtcNow;
		var legacy = !server.Session.UseNewBanProtocol || BanRules.IsLegacy(details);
		var guest = !legacy && account.StartsWith("pc:", StringComparison.Ordinal) && BanRules.IsComputer(account[3..]);
		var computer = BanRules.IsComputer(computerId) ? computerId : guest ? account[3..] : "";
		var bans = legacy ? [] : BanRules.Bans(details);
		var scopes = new List<BanScope>();
		for (var index = 0; index < BanScopes.Length; index++)
		{
			var target = index < 2 ? (guest ? "" : account) : computer == "" ? "" : "pc:" + computer;
			if (target != "" && (!legacy || index == 0))
				scopes.Add(new BanScope(index, target, bans.LastOrDefault(ban => ban.Scope == index)));
		}
		long Elapsed() => (long)(DateTimeOffset.UtcNow - loaded).TotalSeconds;
		FormView form = null!;
		form = new FormView(WindowId(server, "access:" + account), rows =>
		{
			var (c, scope) = (rows.Context, scopes[rows.Tab]);
			rows.Labels = c.Dp(120);
			rows.Checks(1, (scope.Key + ".banned", "Banned"));
			if (!legacy)
			{
				var types = scope.Types(server.BanTypes);
				var chosen = scope.Chosen(server.BanTypes);
				var again = form.Checks.GetValueOrDefault(scope.Key + ".again");
				var (left, ended) = BanRules.Remaining(scope.Release, Elapsed());
				rows.Pick(scope.Key + ".type", "Type of ban", [.. types.Select(type => type.Label)], chosen is null ? -1 : types.ToList().FindIndex(type => type.Name == chosen.Name), index => scope.Type = types[index].Name);
				rows.Text("Ban time left: " + (form.Checks[scope.Key + ".banned"] ? BanRules.TimeLeft(again || ended ? "" : left, chosen?.Seconds ?? 0, DateTimeOffset.UtcNow) : "-"), c.Th.TextDim);
				rows.Checks(1, (scope.Key + ".again", "Reset ban time"));
			}
			rows.Field(scope.Key + ".reason", "Reason for update");
		})
		{
			Tabs = scopes.Count > 1 ? [.. scopes.Select(scope => scope.Title)] : [],
			Send = session => SendBan(session, server, form, scopes[form.Tab], legacy, Elapsed()),
			Foot = (c, r) => DrawButtons(c, r, ("access.history", "Ban History", "", () => Ask(server.Name, session => session.RequestBanHistoryAsync(account), "Asked for the ban history of " + account)), ("access.activity", "Staff Activity", "", () => Ask(server.Name, session => session.RequestStaffActivityAsync(account), "Asked for the staff activity of " + account))),
		};
		foreach (var scope in scopes)
		{
			var ban = bans.LastOrDefault(ban => ban.Target == scope.Target && ban.World == "all" == (scope.World == "all"));
			form.Checks[scope.Key + ".banned"] = legacy ? BanRules.LegacyBanned(details) : ban is not null;
			form[scope.Key + ".reason"] = ban?.Reason ?? "";
		}
		if (scopes.Count > 0)
			OpenForm(server, "access", "Edit Access of " + account + (computer == "" || guest ? "" : " (computer " + computer + ")"), new PointI(450, 230), new PointI(400, 200), form);
	}

	/// <summary>Sends a ban or takes one back; a length that is not known and a ban that has ended meanwhile are asked about first.</summary>
	private async Task<bool> SendBan(IRcSession session, ServerConnection server, FormView form, BanScope scope, bool legacy, long elapsed)
	{
		var banned = form.Checks[scope.Key + ".banned"];
		var reason = form[scope.Key + ".reason"];
		if (legacy)
			return await session.SetLegacyPlayerBanAsync(scope.Target, banned, reason).ConfigureAwait(true);
		var type = scope.Chosen(server.BanTypes);
		var again = form.Checks.GetValueOrDefault(scope.Key + ".again");
		var release = again ? "" : scope.Release;
		if (banned)
		{
			(release, var ended) = BanRules.ToSend(scope.Release, again, type?.Seconds ?? 0, elapsed);
			if (ended && !await AskFirst("The ban of " + scope.Target + " has ended since this window showed it. Ban " + scope.Target + " again for " + (type?.Label ?? "(no type)") + "?").ConfigureAwait(true))
				throw new FormatException("Nothing was sent.");
			if (release == "")
			{
				if (!await AskFirst("The length of the ban type \"" + (type is { Name: not "" } ? type.Name : "(none)") + "\" is not known. Ban " + scope.Target + " without an end?").ConfigureAwait(true))
					throw new FormatException("Nothing was sent.");
				release = BanRules.NoEnd;
			}
		}
		return await session.SetBanAsync(scope.Target, scope.World, banned, type?.Name ?? "", release, reason).ConfigureAwait(true);
	}

	private Task<bool> AskFirst(string question)
	{
		var answer = new TaskCompletionSource<bool>();
		AskConfirm(question, false, () => answer.TrySetResult(true), () => answer.TrySetResult(false));
		return answer.Task;
	}
}
