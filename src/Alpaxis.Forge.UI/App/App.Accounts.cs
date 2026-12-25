using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using Alpaxis.Forge.Geometry;
using Alpaxis.Forge.Protocol.Session;
using Alpaxis.Forge.Protocol.Text;
using Alpaxis.Forge.Protocol.Wire;
using Alpaxis.Forge.Remote;
using Alpaxis.Forge.UI.Toolkit;

namespace Alpaxis.Forge.UI.App;

public sealed partial class ForgeEditor
{
	/// <summary>The accounts of a server that were asked for.</summary>
	private sealed class AccountsView
	{
		public InputState Name { get; } = new();
		public InputState Conditions { get; } = new();
		public ScrollState Scroll { get; } = new();
		public IReadOnlyList<string> Accounts { get; set; } = [];
		public string Marked { get; set; } = "";
		public string Note { get; set; } = "";
	}

	private readonly Dictionary<string, AccountsView> _accountLists = new(StringComparer.OrdinalIgnoreCase);

	private AccountsView AccountsOf(string server) => _accountLists.TryGetValue(server, out var view) ? view : _accountLists[server] = new AccountsView();

	private void ShowAccounts(ServerConnection server, IReadOnlyList<string> accounts)
	{
		var view = AccountsOf(server.Name);
		view.Accounts = [.. accounts.Where(account => account != "")];
		view.Note = view.Accounts.Count.ToString(CultureInfo.InvariantCulture) + (view.Accounts.Count == 1 ? " account" : " accounts");
		view.Scroll.Offset = 0;
		OpenAccounts(server);
	}

	private void OpenAccounts(ServerConnection server)
	{
		var view = AccountsOf(server.Name);
		OpenFloat(new FloatWindow
		{
			Kind = "accounts",
			Id = WindowId(server, "accounts"),
			Server = server.Name,
			Title = () => _servers.Count > 1 ? "Accounts - " + server.Name : "Accounts",
			Size = new PointI(420, 380),
			Least = new PointI(320, 220),
			Field = view.Name,
			Draw = (c, r) => DrawAccounts(c, r, view, server.Name),
		});
	}

	private void DrawAccounts(UiContext c, RectI r, AccountsView view, string server)
	{
		var (y, gap) = (r.Min.Y + c.Dp(8), c.Dp(8));
		void Field(string id, string label, InputState state, string hint)
		{
			var row = RectI.From(r.Min.X + gap, y, r.Max.X - gap, y + c.Dp(24));
			c.TextMid(row, label, c.Metrics.BodySize, c.Th.Text, TextAlign.Start);
			var field = RectI.From(row.Min.X + c.Dp(84), row.Min.Y, row.Max.X, row.Max.Y);
			c.MarkRect(id, field);
			c.Input(state, field, "", hint);
			y = row.Max.Y + c.Dp(4);
		}
		(view.Name.Next, view.Conditions.Next) = (view.Conditions, view.Name);
		Field("accounts.name", "Name", view.Name, "Stef%");
		Field("accounts.conditions", "Conditions", view.Conditions, "adminlevel>0, adminworlds like '%all%', blocked=1");
		var foot = RectI.From(r.Min.X, r.Max.Y - c.Dp(34), r.Max.X, r.Max.Y);
		var list = RectI.From(r.Min.X + gap, y + c.Dp(2), r.Max.X - gap, foot.Min.Y);
		c.Fill(list, c.Th.InputBg);
		c.Stroke(list, 1, c.Th.InputBorder);
		var inside = list.Inset(1);
		var height = c.Dp(20);
		view.Scroll.Offset = Clamp(view.Scroll.Offset + Area("accounts.scroll:" + server).UpdateScroll(c.Frame, inside), 0, Math.Max(0, view.Accounts.Count * height - inside.Dy));
		c.WithClip(inside, () =>
		{
			for (var index = view.Scroll.Offset / height; index < view.Accounts.Count && index * height - view.Scroll.Offset < inside.Dy; index++)
			{
				var account = view.Accounts[index];
				var row = RectI.From(inside.Min.X, inside.Min.Y + index * height - view.Scroll.Offset, inside.Max.X - c.Dp(12), inside.Min.Y + (index + 1) * height - view.Scroll.Offset);
				var info = Area("account:" + server + ":" + account).Update(c.Frame, row.Intersect(inside), PointerCursor.Pointer);
				c.MarkRect("account:" + account, row);
				if (account == view.Marked || info.Hover)
					c.Fill(row, account == view.Marked ? c.Th.SelectionBg : c.Th.PanelRaised);
				OneLine(c, RectI.From(row.Min.X + c.Dp(6), row.Min.Y, row.Max.X, row.Max.Y), account, c.Metrics.BodySize, c.Th.Text);
				if (info.Started || info.RightClick)
					view.Marked = account;
				if (info.Double && info.Started)
					AskAccount(server, account);
				if (info.RightClick)
					OpenAccountMenu(c, server, account, info.Position);
			}
		});
		ScrollBar(c, "accounts.bar:" + server, inside, view.Scroll, view.Accounts.Count * height);
		var get = RectI.From(foot.Max.X - gap - c.Dp(90), foot.Min.Y + c.Dp(5), foot.Max.X - gap, foot.Max.Y - c.Dp(5));
		c.MarkRect("accounts.get", get);
		var asks = c.Button(Bs("accounts.get:" + server), get, "Get Accounts", new ButtonOptions { Kind = ButtonKind.Dialog });
		if (asks || view.Name.Submitted || view.Conditions.Submitted)
		{
			view.Name.Submitted = view.Conditions.Submitted = false;
			view.Note = "Asking...";
			Ask(server, session => session.RequestAccountListAsync(view.Name.Text, view.Conditions.Text), "Asked for the accounts");
		}
		var add = RectI.From(foot.Min.X + gap, get.Min.Y, foot.Min.X + gap + c.Dp(90), get.Max.Y);
		c.MarkRect("accounts.add", add);
		if (c.Button(Bs("accounts.add:" + server), add, "New Account", new ButtonOptions { Kind = ButtonKind.Toolbar }) && ServerNamed(server) is { } open)
			OpenAccount(open, null);
		OneLine(c, RectI.From(add.Max.X + gap, foot.Min.Y, get.Min.X - gap, foot.Max.Y), view.Note, c.Metrics.SmallSize, c.Th.TextDim);
	}

	private void AskAccount(string server, string account) => Ask(server, session => session.RequestAccountAsync(account), "Asked for the account " + account);

	private void Ask(string server, Func<IRcSession, Task<bool>> request, string done)
	{
		_menuServer = ServerNamed(server);
		Request(request, done);
	}

	private void OpenAccountMenu(UiContext c, string server, string account, PointI at)
	{
		if (ServerNamed(server) is not { } open)
			return;
		_menuServer = open;
		_explorerItems.Clear();
		AddPlayerItems(account, open.Players.Where(player => player.Account.Equals(account, StringComparison.OrdinalIgnoreCase)).MaxBy(player => player.Level != ""), null, AddItem, AddLine);
		AddLine();
		AddItem("Delete...", () => AskConfirm("Do you really want to delete the account " + account + "?", false, () => Ask(server, session => session.SendRawPacketAsync((int)ClientPacketId.AccountDelete, RcText.GetBytes(account)), "Deleted the account " + account)), true);
		ShowItems(c, at);
	}

	/// <summary>Opens the window for an account, or for a new one.</summary>
	private void OpenAccount(ServerConnection server, AccountData? account)
	{
		var name = account?.Account ?? "";
		FormView form = null!;
		form = new FormView(WindowId(server, "account:" + name), rows =>
		{
			rows.Field("name", "Account name");
			rows.Field("password", "Password");
			rows.Field("email", "E-mail");
			rows.Pair("level", "Admin level", "worlds", "Admin worlds");
			rows.Checks(2, ("banned", "Banned"), ("guest", "Guest"));
			rows.Field("time", "Ban time");
			rows.Caption("Reason of the ban, comments");
			rows.Box("reason", 50);
		})
		{
			Accept = account is null ? "Add" : "Apply",
			Done = account is null ? "Added." : "Saved.",
			Send = session =>
			{
				if (form["name"].Trim() == "")
					throw new FormatException("Name the account.");
				if (!int.TryParse(form["level"].Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var level))
					throw new FormatException("The admin level is a number.");
				var data = new AccountData
				{
					Account = form["name"].Trim(), Password = form["password"], Email = form["email"].Trim(), AdminLevel = Math.Clamp(level, 0, 223), AdminWorlds = form["worlds"].Trim(),
					Banned = form.Checks["banned"], Guest = form.Checks["guest"], BanLength = account?.BanLength ?? "", BanReason = form["reason"].ReplaceLineEndings("\n"),
				};
				return account is null ? session.AddAccountAsync(data) : session.SetAccountAsync(name, data);
			},
		};
		form.Field("password", true);
		form["name"] = name;
		form["password"] = account?.Password ?? "";
		form["email"] = account?.Email ?? "";
		form["level"] = (account?.AdminLevel ?? 0).ToString(CultureInfo.InvariantCulture);
		form["worlds"] = account?.AdminWorlds is { Length: > 0 } worlds ? worlds : "all";
		form.Fix("time", account?.BanLength ?? "");
		(form.Checks["banned"], form.Checks["guest"]) = (account?.Banned ?? false, account?.Guest ?? false);
		form.Box("reason", account?.BanReason ?? "", true);
		OpenForm(server, "account", account is null ? "New Account" : "Edit Account of " + name, new PointI(460, 330), new PointI(400, 270), form, account is null ? form.Field("name") : null);
	}
}
