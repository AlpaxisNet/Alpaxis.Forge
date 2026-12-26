using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Alpaxis.Forge.Geometry;
using Alpaxis.Forge.Protocol.ListServer;
using Alpaxis.Forge.Remote;
using Alpaxis.Forge.Theme;
using Alpaxis.Forge.UI.Toolkit;

namespace Alpaxis.Forge.UI.App;

public sealed partial class ForgeEditor
{
	private enum SignPage { Servers, Account, Places, About }

	private readonly InputState _signAccount = new();
	private readonly InputState _signPassword = new() { Secret = true };
	private readonly InputState _signFilter = new();
	private readonly InputState _placeName = new();
	private readonly InputState _placeHost = new();
	private readonly InputState _placePort = new();
	private readonly ScrollState _signScroll = new();
	private readonly ScrollState _serverAboutScroll = new();
	private readonly ScrollState _accountScroll = new();
	private readonly ScrollState _placeScroll = new();
	private IReadOnlyList<ServerInfo> _signServers = [];
	private ServerInfo? _signPicked;
	private ListServerPlace _signPlace = ListServerPlace.Main;
	private SignPage _signPage;
	private SignPage _signBack;
	private ulong _signId;
	private bool _signDirect;
	private bool _signRemember = true;
	private bool _signFocus;
	private string _signKind = "";
	private bool _staffServersOnly = true;
	private int _signAttempt;
	private string _placeEdited = "";
	private string _signError = "";
	private string _signBusy = "";
	private string _account = "";
	private string _password = "";

	/// <summary>Whether the sign-in dialog is open.</summary>
	public bool ShowSignIn { get; set; }

	/// <summary>The server that was used last; it comes first in the list.</summary>
	public string LastServer { get; set; } = "";

	/// <summary>Whether only the servers the account is staff on are listed.</summary>
	public bool StaffServersOnly
	{
		get => Logins?.StaffOnly ?? _staffServersOnly;
		set
		{
			_staffServersOnly = value;
			SaveSettings();
			Keep(() => Logins?.SetStaffOnly(value));
		}
	}

	/// <summary>The width of the accounts beside the server list; 0 until it was changed.</summary>
	public int SignInWidth { get; private set; }

	private const int SignSideLeast = 150, SignSideStrip = 52;
	private readonly ButtonState _signSplitter = new();
	private bool _signSizes;

	private IReadOnlyList<ListServerPlace> Places => Logins?.Places ?? [ListServerPlace.Main];

	private SavedLogin? SignedAccount => Logins?.Accounts.FirstOrDefault(account => account.Id == _signId);

	private void OpenSignIn()
	{
		Logins?.Load();
		ShowSignIn = true;
		if (Logins?.Selected is { } account)
			UseAccount(account);
		else
			EditAccount(null);
		if (Logins is { Problem: not "" } logins)
			_signError = logins.Problem;
	}

	/// <summary>Signs in with a saved account, or asks for its password when that is not saved.</summary>
	private void UseAccount(SavedLogin account)
	{
		if (!account.HasPassword)
		{
			EditAccount(account);
			return;
		}
		(_signPage, _signId, _signPlace, _signDirect) = (SignPage.Servers, account.Id, Logins!.PlaceOf(account), account.Direct);
		(_account, _password) = (account.Name, Logins.Password(account.Id));
		FetchServers(() => _signId == Logins.Selected?.Id ? _signId : Selected(account.Id));
	}

	private ulong Selected(ulong id)
	{
		Logins!.Select(id);
		return id;
	}

	/// <summary>Shows the fields of a saved account, or empty ones for a new account.</summary>
	private void EditAccount(SavedLogin? account)
	{
		_signAttempt++;
		(_signPage, _signBusy, _signError, _signFocus) = (SignPage.Account, "", "", true);
		(_signId, _signDirect, _signRemember) = (account?.Id ?? 0, account is { Direct: true }, account is null ? !Shared.On("dontsavepassword") : account.HasPassword);
		_signPlace = account is null ? _signPlace : Logins!.PlaceOf(account);
		_signAccount.SetText(account?.Name ?? "");
		_signPassword.SetText("");
	}

	private void EditPlace(ListServerPlace? place)
	{
		if (_signPage != SignPage.Places)
			_signBack = _signPage;
		(_signPage, _signError, _signFocus) = (SignPage.Places, "", true);
		_placeEdited = place?.Name ?? "";
		_placeName.SetText(place?.Name ?? "");
		_placeHost.SetText(place?.Host ?? "");
		_placePort.SetText((place ?? ListServerPlace.Main).Port.ToString(CultureInfo.InvariantCulture));
	}

	private void DrawSignIn(UiContext c, RectI window)
	{
		var r = Centered(window, c.Dp(740), c.Dp(460));
		c.MarkRect("signin.box", r);
		c.Fill(window, new Rgba(0, 0, 0, 110));
		c.DropShadow(r);
		c.Fill(r, c.Th.DialogBg);
		c.Stroke(r, 1, c.Th.BorderLight);
		var title = RectI.From(r.Min.X, r.Min.Y, r.Max.X, r.Min.Y + c.Dp(30));
		c.Fill(title, c.Th.DialogTitle);
		c.TextMid(RectI.From(title.Min.X + 12, title.Min.Y, title.Max.X - 40, title.Max.Y), "Connect to a server", c.Metrics.BodySize, c.Th.Text, TextAlign.Start);
		if (c.Button(Bs("signinClose"), RectI.From(title.Max.X - c.Dp(28), title.Min.Y + 3, title.Max.X - 4, title.Max.Y - 3), "", new ButtonOptions { Kind = ButtonKind.Toolbar, Icon = Icon("times", c.Th.Text), IconSize = 12 }))
			ShowSignIn = false;
		var wide = SignInWidth > 0 ? Math.Min(SignInWidth, Math.Max(c.Dp(SignSideLeast), r.Dx - c.Dp(400))) : c.Dp(168);
		var narrow = wide < c.Dp(SignSideLeast) * 4 / 5;
		var side = RectI.From(r.Min.X + 1, title.Max.Y, r.Min.X + (narrow ? c.Dp(SignSideStrip) : Math.Max(wide, c.Dp(SignSideLeast))), r.Max.Y - 1);
		if (narrow)
			DrawAccountStrip(c, side);
		else
			DrawAccounts(c, side);
		var edge = RectI.From(side.Max.X, side.Min.Y, side.Max.X + c.Dp(4), side.Max.Y);
		c.MarkRect("signin.edge", edge);
		var moved = c.Splitter(_signSplitter, edge, true);
		if (moved != 0)
			SignInWidth = Math.Max(c.Dp(SignSideStrip), wide + moved);
		if (_signSplitter.Area.IsHeld)
			_signSizes = true;
		else if (_signSizes)
		{
			_signSizes = false;
			SignInWidth = narrow ? c.Dp(SignSideStrip) : SignInWidth;
			SaveSettings();
		}
		var inner = RectI.From(side.Max.X + c.Dp(14), title.Max.Y + c.Dp(10), r.Max.X - c.Dp(10), r.Max.Y - c.Dp(10));
		var footer = RectI.From(inner.Min.X, inner.Max.Y - c.Dp(28), inner.Max.X, inner.Max.Y);
		var page = RectI.From(inner.Min.X, inner.Min.Y, inner.Max.X, footer.Min.Y - c.Dp(10));
		if (_signPage == SignPage.About && _signPicked is null)
			_signPage = SignPage.Servers;
		var submit = _signPage switch
		{
			SignPage.Account => DrawAccount(c, page),
			SignPage.Places => DrawPlaces(c, page),
			SignPage.About => DrawServerAbout(c, page, _signPicked!),
			_ => DrawServers(c, page),
		};
		var button = RectI.From(footer.Max.X - c.Dp(120), footer.Min.Y, footer.Max.X, footer.Max.Y);
		var ready = _signBusy == "" && (_signPage is SignPage.Account or SignPage.Places || _signPicked is not null);
		var label = _signPage switch { SignPage.Account => "Sign In", SignPage.Places => _placeEdited == "" ? "Add" : "Save", _ => "Connect" };
		submit |= FormButton(c, "signin.go", button, label, _signPage is SignPage.Servers or SignPage.About ? "link" : null, true, ready);
		var about = _signPage == SignPage.Servers && _signPicked is not null && footer.Dx >= c.Dp(300);
		if (about && FormButton(c, "signin.about", RectI.From(button.Min.X - c.Dp(128), footer.Min.Y, button.Min.X - c.Dp(8), footer.Max.Y), "Description", "circle-info", false, true))
			ShowAboutServer(_signPicked!);
		if (_signPage is SignPage.Places or SignPage.About && FormButton(c, "signin.back", RectI.From(button.Min.X - c.Dp(98), footer.Min.Y, button.Min.X - c.Dp(8), footer.Max.Y), "Back", null, false, true))
			(_signPage, _signError, _signFocus) = (_signPage == SignPage.About ? SignPage.Servers : _signBack, "", true);
		var note = RectI.From(footer.Min.X, footer.Min.Y, button.Min.X - c.Dp(about ? 136 : _signPage is SignPage.Places or SignPage.About ? 106 : 12), footer.Max.Y);
		if (_signBusy != "" || _signError != "")
		{
			var lines = c.WrapFast(_signBusy != "" ? _signBusy : _signError, c.Metrics.SmallSize, c.Metrics.FontName, note.Dx);
			var top = note.Min.Y + (note.Dy - Math.Min(2, lines.Count) * c.Dp(14)) / 2;
			for (var line = 0; line < Math.Min(2, lines.Count); line++)
				c.Text(RectI.From(note.Min.X, top + line * c.Dp(14), note.Max.X, top + (line + 1) * c.Dp(14)), lines[line], c.Metrics.SmallSize, _signBusy != "" ? c.Th.TextDim : c.Th.Error, TextAlign.Start);
		}
		if (submit && ready)
			SubmitSignIn();
	}

	private void ShowAboutServer(ServerInfo server)
	{
		(_signPicked, _signPage, _signError) = (server, SignPage.About, "");
		_serverAboutScroll.Offset = 0;
	}

	/// <summary>Shows everything the list says about a server; it never submits.</summary>
	private bool DrawServerAbout(UiContext c, RectI r, ServerInfo server)
	{
		var (kind, color) = KindOf(server);
		DrawKind(c, server, new PointI(r.Min.X, r.Min.Y + c.Dp(3)));
		OneLine(c, RectI.From(r.Min.X + c.Dp(22), r.Min.Y, r.Max.X, r.Min.Y + c.Dp(22)), server.DisplayName, c.Metrics.BodySize + 2, c.Th.Text);
		var facts = string.Join("   ", new[] { kind, server.Players == 1 ? "1 player" : string.Create(CultureInfo.InvariantCulture, $"{server.Players} players"), server.Language, server.Version, server.Homepage }.Where(fact => fact.Trim() != ""));
		OneLine(c, RectI.From(r.Min.X, r.Min.Y + c.Dp(24), r.Max.X, r.Min.Y + c.Dp(42)), facts, c.Metrics.SmallSize, color.Mix(new Rgba(0xff, 0xff, 0xff), 0.35f));
		var view = RectI.From(r.Min.X, r.Min.Y + c.Dp(50), r.Max.X, r.Max.Y);
		c.MarkRect("signin.aboutText", view);
		c.Fill(view, c.Th.PanelDark);
		c.Stroke(view, 1, c.Th.Border);
		var text = view.Inset(c.Dp(8));
		var lines = (server.Description.Trim() == "" ? "No description" : server.Description.Trim()).ReplaceLineEndings("\n").Split('\n').SelectMany(line => line == "" ? (IEnumerable<string>)[""] : c.WrapFast(line, c.Metrics.BodySize, c.Metrics.FontName, text.Dx - c.BarWidth)).ToList();
		var height = c.Dp(18);
		_serverAboutScroll.Offset += Area("signin.aboutScroll").UpdateScroll(c.Frame, view);
		_serverAboutScroll.Clamp(Math.Max(0, lines.Count * height - text.Dy));
		c.WithClip(text, () =>
		{
			for (var line = 0; line < lines.Count; line++)
				if (text.Min.Y + line * height - _serverAboutScroll.Offset is var top && top + height > text.Min.Y && top < text.Max.Y)
					OneLine(c, RectI.From(text.Min.X, top, text.Max.X - c.BarWidth, top + height), lines[line], c.Metrics.BodySize, c.Th.Text);
		});
		ScrollBar(c, "signin.aboutBar", RectI.From(view.Min.X, text.Min.Y, view.Max.X - 1, text.Max.Y), _serverAboutScroll, lines.Count * height);
		return false;
	}

	/// <summary>Shows the description of a server beside the pointer.</summary>
	private void HintServer(UiContext c, ServerInfo server, PointI at)
	{
		var about = OneLineOf(server.Description);
		if (about != "" && Menu == "")
			c.Tooltip(about.Length > 400 ? about[..400].TrimEnd() + "..." : about, at);
	}

	/// <summary>Draws the accounts as badges only, with their names as hints.</summary>
	private void DrawAccountStrip(UiContext c, RectI r)
	{
		c.Fill(r, c.Th.PanelDark);
		c.Fill(RectI.From(r.Max.X - 1, r.Min.Y, r.Max.X, r.Max.Y), c.Th.Border);
		var left = r.Min.X + (r.Dx - c.Dp(32)) / 2;
		var add = RectI.From(left, r.Min.Y + c.Dp(8), left + c.Dp(32), r.Min.Y + c.Dp(34));
		c.MarkRect("signin.add", add);
		if (c.Button(Bs("signin.add"), add, "", new ButtonOptions { Kind = ButtonKind.Flat, Icon = Icon("plus", c.Th.Text), IconSize = 12, Tooltip = "Add an account" }))
			EditAccount(null);
		var bottom = RectI.From(left, r.Max.Y - c.Dp(44), left + c.Dp(32), r.Max.Y - c.Dp(14));
		c.MarkRect("signin.places", bottom);
		if (Logins is not null && c.Button(Bs("signin.placesIcon"), bottom, "", new ButtonOptions { Kind = ButtonKind.Toolbar, Icon = Icon("gear", c.Th.Text), IconSize = 14, Active = _signPage == SignPage.Places, Tooltip = "List Servers" }))
			EditPlace(null);
		var list = RectI.From(r.Min.X, add.Max.Y + c.Dp(6), r.Max.X - 1, bottom.Min.Y - c.Dp(10));
		var row = c.Dp(42);
		var accounts = Logins?.Accounts ?? [];
		c.WithClip(list, () =>
		{
			for (var index = 0; index < accounts.Count; index++)
			{
				var account = accounts[index];
				var top = list.Min.Y + index * row - _accountScroll.Offset;
				if (top + row <= list.Min.Y || top >= list.Max.Y)
					continue;
				var rect = RectI.From(list.Min.X, top, list.Max.X, top + row);
				var info = Area("signin.account:" + account.Id.ToString(CultureInfo.InvariantCulture)).Update(c.Frame, rect.Intersect(list), PointerCursor.Pointer);
				c.MarkRect("signin.account:" + account.Name, rect);
				var badge = RectI.From(left, top + c.Dp(5), left + c.Dp(32), top + c.Dp(37));
				var active = account.Id == _signId && _signPage != SignPage.Places;
				if (active || info.Hover)
					c.Stroke(badge.Inset(-c.Dp(3)), c.Dp(active ? 2 : 1), active ? c.Th.Accent : c.Th.BorderHover);
				DrawBadge(c, badge, account.Name, PlaceColor(Logins!.PlaceOf(account)));
				if (info.Hover && Menu == "")
					c.Tooltip(account.Name + " - " + (account.Direct ? Logins.PlaceOf(account).Address : Logins.PlaceOf(account).Name), info.Position + rect.Min);
				if (info.RightClick)
					OpenLoginMenu(c, account, info.Position + rect.Min);
				else if (info.Clicked && !(active && _signPage == SignPage.Servers))
					UseAccount(account);
			}
		});
		WheelOnly(c, "signin.accountsWheel", list, _accountScroll, accounts.Count * row);
	}

	private void OpenLoginMenu(UiContext c, SavedLogin account, PointI at)
	{
		_explorerItems.Clear();
		AddItem("Edit", () => EditAccount(account));
		AddItem("Remove", () => AskRemoveLogin(account), true);
		ShowItems(c, at);
	}

	private void AskRemoveLogin(SavedLogin account) => AskConfirm($"Remove the saved account {account.Name}? Remote Control uses the same list.", false, () =>
	{
		Keep(() => Logins!.Remove(account.Id));
		EditAccount(null);
	});

	private void DrawAccounts(UiContext c, RectI r)
	{
		c.Fill(r, c.Th.PanelDark);
		c.Fill(RectI.From(r.Max.X - 1, r.Min.Y, r.Max.X, r.Max.Y), c.Th.Border);
		var header = RectI.From(r.Min.X + c.Dp(12), r.Min.Y + c.Dp(8), r.Max.X - c.Dp(8), r.Min.Y + c.Dp(34));
		c.TextMid(header, "Accounts", c.Metrics.SmallSize, c.Th.TextDim, TextAlign.Start);
		if (c.Button(Bs("signin.add"), RectI.From(header.Max.X - c.Dp(26), header.Min.Y, header.Max.X, header.Max.Y), "", new ButtonOptions { Kind = ButtonKind.Flat, Icon = Icon("plus", c.Th.Text), IconSize = 12, Tooltip = "Add an account" }))
			EditAccount(null);
		var bottom = RectI.From(r.Min.X + c.Dp(8), r.Max.Y - c.Dp(44), r.Max.X - c.Dp(8), r.Max.Y - c.Dp(14));
		if (Logins is not null && FormButton(c, "signin.places", bottom, "List Servers", "gear", _signPage == SignPage.Places, true))
			EditPlace(null);
		var list = RectI.From(r.Min.X + 1, header.Max.Y + c.Dp(6), r.Max.X - 1, bottom.Min.Y - c.Dp(10));
		var row = c.Dp(50);
		_accountScroll.Offset += Area("signin.accounts").UpdateScroll(c.Frame, list);
		var accounts = Logins?.Accounts ?? [];
		c.WithClip(list, () =>
		{
			for (var index = 0; index < accounts.Count; index++)
			{
				var top = list.Min.Y + index * row - _accountScroll.Offset;
				if (top + row > list.Min.Y && top < list.Max.Y)
					DrawAccountRow(c, RectI.From(list.Min.X, top, list.Max.X - (accounts.Count * row > list.Dy ? c.BarWidth - c.Dp(4) : 0), top + row), list, accounts[index]);
			}
		});
		ScrollBar(c, "signin.accountBar", list, _accountScroll, accounts.Count * row);
	}

	private void DrawAccountRow(UiContext c, RectI rect, RectI view, SavedLogin account)
	{
		var id = account.Id.ToString(CultureInfo.InvariantCulture);
		var active = account.Id == _signId && _signPage != SignPage.Places;
		var info = Area("signin.account:" + id).Update(c.Frame, rect.Intersect(view), PointerCursor.Pointer);
		c.MarkRect("signin.account:" + account.Name, rect);
		var plate = RectI.From(rect.Min.X + c.Dp(6), rect.Min.Y + c.Dp(2), rect.Max.X - c.Dp(6), rect.Max.Y - c.Dp(2));
		if (active || info.Hover)
			c.Fill(plate, active ? c.Th.PanelDark.Mix(c.Th.Accent, 0.28f) : c.Th.PanelRaised);
		if (active)
			c.Stroke(plate, 1, c.Th.Accent);
		var place = Logins!.PlaceOf(account);
		DrawBadge(c, RectI.From(rect.Min.X + c.Dp(13), rect.Min.Y + c.Dp(9), rect.Min.X + c.Dp(45), rect.Min.Y + c.Dp(41)), account.Name, PlaceColor(place));
		var right = rect.Max.X - c.Dp(active ? 64 : 12);
		OneLine(c, RectI.From(rect.Min.X + c.Dp(54), rect.Min.Y + c.Dp(8), right, rect.Min.Y + c.Dp(26)), account.Name, c.Metrics.BodySize, c.Th.Text);
		OneLine(c, RectI.From(rect.Min.X + c.Dp(54), rect.Min.Y + c.Dp(25), right, rect.Max.Y - c.Dp(8)), account.Direct ? place.Address : place.Name, c.Metrics.SmallSize, active ? c.Th.TextOn : c.Th.TextDim);
		if (active)
		{
			var y = rect.Min.Y + (rect.Dy - c.Dp(24)) / 2;
			if (c.Button(Bs("signin.edit"), RectI.From(rect.Max.X - c.Dp(62), y, rect.Max.X - c.Dp(38), y + c.Dp(24)), "", new ButtonOptions { Kind = ButtonKind.Flat, Icon = Icon("pencil", c.Th.Text), IconSize = 12, Tooltip = "Edit" }))
			{
				EditAccount(account);
				return;
			}
			if (c.Button(Bs("signin.remove"), RectI.From(rect.Max.X - c.Dp(37), y, rect.Max.X - c.Dp(13), y + c.Dp(24)), "", new ButtonOptions { Kind = ButtonKind.Flat, Icon = Icon("trash", c.Th.Text), IconSize = 12, Tooltip = "Remove" }))
			{
				AskRemoveLogin(account);
				return;
			}
		}
		if (info.RightClick)
			OpenLoginMenu(c, account, info.Position + rect.Min);
		else if (info.Clicked && !(active && _signPage == SignPage.Servers))
			UseAccount(account);
	}

	/// <summary>Draws the fields of an account and tells whether Enter was pressed in one.</summary>
	private bool DrawAccount(UiContext c, RectI r)
	{
		_signAccount.Next = _signPassword;
		_signPassword.Next = _signAccount;
		if (_signFocus)
			c.Frame.Focus(_signAccount.Text == "" ? _signAccount : _signPassword);
		_signFocus = false;
		var wide = Math.Min(c.Dp(340), r.Dx);
		var form = RectI.From(r.Min.X + (r.Dx - wide) / 2, r.Min.Y + Math.Clamp((r.Dy - c.Dp(200)) / 2, 0, c.Dp(70)), r.Min.X + (r.Dx + wide) / 2, r.Max.Y);
		var saved = SignedAccount is { HasPassword: true } account && account.Name == _signAccount.Text.Trim();
		var y = Field(c, form, form.Min.Y, "Account", "signin.account", _signAccount, "");
		y = Field(c, form, y, "Password", "signin.password", _signPassword, saved ? "Saved" : "");
		c.Text(RectI.From(form.Min.X, y, form.Max.X, y + c.Dp(18)), _signDirect ? "Game Server" : "List Server", c.Metrics.SmallSize, c.Th.TextDim, TextAlign.Start);
		var choice = RectI.From(form.Min.X, y + c.Dp(18), form.Max.X, y + c.Dp(46));
		if (_signDirect)
			c.TextMid(choice, _signPlace.Address, c.Metrics.BodySize, c.Th.Text, TextAlign.Start);
		else
			DropdownButton(c, "signin.place", choice, _signPlace.Name, [.. Places.Select(place => place.Name)], Places.ToList().IndexOf(_signPlace), index => _signPlace = Places[index]);
		if (Logins is { Problem: "" })
			_signRemember = c.Checkbox(Bs("signin.remember"), RectI.From(form.Min.X, choice.Max.Y + c.Dp(12), form.Max.X, choice.Max.Y + c.Dp(34)), "Remember password", _signRemember);
		var submit = _signAccount.Submitted || _signPassword.Submitted;
		_signAccount.Submitted = _signPassword.Submitted = false;
		return submit;
	}

	private static int Field(UiContext c, RectI r, int y, string label, string id, InputState state, string hint)
	{
		c.Text(RectI.From(r.Min.X, y, r.Max.X, y + c.Dp(18)), label, c.Metrics.SmallSize, c.Th.TextDim, TextAlign.Start);
		var rect = RectI.From(r.Min.X, y + c.Dp(18), r.Max.X, y + c.Dp(46));
		c.MarkRect(id, rect);
		c.Input(state, rect, "", hint);
		return rect.Max.Y + c.Dp(12);
	}

	private bool DrawPlaces(UiContext c, RectI r)
	{
		(_placeName.Next, _placeHost.Next, _placePort.Next) = (_placeHost, _placePort, _placeName);
		if (_signFocus)
			c.Frame.Focus(_placeName);
		_signFocus = false;
		var fields = r.Max.Y - c.Dp(46);
		var list = RectI.From(r.Min.X, r.Min.Y, r.Max.X, fields - c.Dp(14));
		c.Fill(list, c.Th.PanelDark);
		c.Stroke(list, 1, c.Th.Border);
		var view = RectI.From(list.Min.X + 1, list.Min.Y + 1, list.Max.X - 1, list.Max.Y - 1);
		_placeScroll.Offset += Area("signin.placeScroll").UpdateScroll(c.Frame, view);
		var row = c.Dp(34);
		var places = Places;
		c.WithClip(view, () =>
		{
			for (var index = 0; index < places.Count; index++)
			{
				var place = places[index];
				var own = place != ListServerPlace.Main;
				var rect = RectI.From(view.Min.X, view.Min.Y + index * row - _placeScroll.Offset, view.Max.X, view.Min.Y + (index + 1) * row - _placeScroll.Offset);
				if (rect.Max.Y <= view.Min.Y || rect.Min.Y >= view.Max.Y)
					continue;
				var info = Area("signin.placeRow:" + place.Name).Update(c.Frame, rect.Intersect(view), own ? PointerCursor.Pointer : PointerCursor.Default);
				c.MarkRect("signin.place:" + place.Name, rect);
				if (own && place.Name == _placeEdited)
					c.Fill(rect, c.Th.SelectionBg);
				else if (own && info.Hover)
					c.Fill(rect, c.Th.PanelRaised);
				OneLine(c, RectI.From(rect.Min.X + c.Dp(12), rect.Min.Y, rect.Min.X + Math.Min(c.Dp(190), rect.Dx * 2 / 5), rect.Max.Y), place.Name, c.Metrics.BodySize, c.Th.Text);
				OneLine(c, RectI.From(rect.Min.X + Math.Min(c.Dp(200), rect.Dx * 2 / 5 + c.Dp(10)), rect.Min.Y, rect.Max.X - c.Dp(44), rect.Max.Y), place.Address, c.Metrics.BodySize, c.Th.TextDim);
				if (own && c.Button(Bs("signin.placeRemove:" + place.Name), RectI.From(rect.Max.X - c.Dp(38), rect.Min.Y + c.Dp(5), rect.Max.X - c.Dp(14), rect.Max.Y - c.Dp(5)), "", new ButtonOptions { Kind = ButtonKind.Flat, Icon = Icon("trash", c.Th.Text), IconSize = 12, Tooltip = "Remove" }))
					AskConfirm($"Remove the list server {place.Name}? Remote Control uses the same list.", false, () =>
					{
						Keep(() => Logins!.RemovePlace(place.Name));
						EditPlace(null);
					});
				else if (own && info.Clicked)
					EditPlace(place.Name == _placeEdited ? null : place);
			}
		});
		ScrollBar(c, "signin.placeBar", view, _placeScroll, places.Count * row);
		var x = r.Min.X;
		var fit = Math.Min(1, (r.Dx - c.Dp(24)) / (double)c.Dp(590));
		foreach (var (label, id, state, width) in new[] { ("Name", "signin.placeName", _placeName, 190), ("Host", "signin.placeHost", _placeHost, 300), ("Port", "signin.placePort", _placePort, 100) })
		{
			var column = RectI.From(x, fields, Math.Min(r.Max.X, x + c.Dp(width * fit)), r.Max.Y);
			Field(c, column, fields, label, id, state, "");
			x = column.Max.X + c.Dp(12);
		}
		var submit = _placeName.Submitted || _placeHost.Submitted || _placePort.Submitted;
		_placeName.Submitted = _placeHost.Submitted = _placePort.Submitted = false;
		return submit;
	}

	/// <summary>Draws the servers as cards and tells whether one was chosen.</summary>
	/// <summary>Whether the servers are listed in rows with columns instead of cards.</summary>
	public bool ServerRows { get; private set; }

	private string _signSort = "Players";
	private bool _signDown = true;

	private bool DrawServers(UiContext c, RectI r)
	{
		if (_signFocus)
			c.Frame.Focus(_signFilter);
		_signFocus = false;
		var bar = RectI.From(r.Min.X, r.Min.Y, r.Max.X, r.Min.Y + c.Dp(28));
		var again = RectI.From(bar.Max.X - c.Dp(30), bar.Min.Y, bar.Max.X, bar.Max.Y);
		var look = RectI.From(again.Min.X - c.Dp(34), bar.Min.Y, again.Min.X - c.Dp(4), bar.Max.Y);
		var narrow = r.Dx < c.Dp(460);
		var staff = RectI.From(look.Min.X - c.Dp(narrow ? 104 : 190), bar.Min.Y, look.Min.X - c.Dp(8), bar.Max.Y);
		var search = RectI.From(bar.Min.X, bar.Min.Y, staff.Min.X - c.Dp(14), bar.Max.Y);
		c.MarkRect("signin.search", search);
		var (filter, _) = c.InputSized(_signFilter, search, "", "Search", c.Metrics.BodySize, c.Dp(28));
		c.DrawIconSmooth(Icon("search", c.Th.TextDim), RectI.From(search.Min.X + c.Dp(9), search.Min.Y + c.Dp(8), search.Min.X + c.Dp(21), search.Min.Y + c.Dp(20)));
		c.MarkRect("signin.look", look);
		if (c.Button(Bs("signin.look"), look, "", new ButtonOptions { Kind = ButtonKind.Toolbar, Icon = Icon(ServerRows ? "th" : "list", c.Th.Text), IconSize = 14, Tooltip = ServerRows ? "Show cards" : "Show a detail list" }))
		{
			(ServerRows, _signScroll.Offset) = (!ServerRows, 0);
			SaveSettings();
		}
		if (!_signDirect)
		{
			var only = c.Checkbox(Bs("signin.staff"), staff, narrow ? "Staff only" : "Only where I am staff", StaffServersOnly);
			if (only != StaffServersOnly)
			{
				StaffServersOnly = only;
				FetchServers(null);
			}
			if (c.Button(Bs("signin.again"), again, "", new ButtonOptions { Kind = ButtonKind.Toolbar, Icon = Icon("sync", c.Th.Text), IconSize = 14, Tooltip = "Refresh the list" }))
				FetchServers(null);
		}
		var kinds = _signServers.GroupBy(server => KindOf(server).Label).OrderByDescending(kind => kind.Count()).ToList();
		if (!kinds.Exists(kind => kind.Key == _signKind))
			_signKind = "";
		var top = bar.Max.Y + c.Dp(12);
		if (kinds.Count > 1)
		{
			var x = r.Min.X;
			foreach (var (kind, count) in kinds.Select(kind => (kind.Key, kind.Count())).Prepend(("", _signServers.Count)))
			{
				var label = kind == "" ? "All" : kind;
				if (x > r.Min.X && x + ChipWidth(c, label, count) > r.Max.X)
					(x, top) = (r.Min.X, top + c.Dp(28));
				x += Chip(c, "signin.kind:" + label, new PointI(x, top), label, count, kind == _signKind, () => _signKind = kind) + c.Dp(6);
			}
			top += c.Dp(34);
		}
		var shown = _signServers.Where(server => _signKind == "" || KindOf(server).Label == _signKind).Where(server => filter == "" || server.DisplayName.Contains(filter, StringComparison.OrdinalIgnoreCase) || server.Description.Contains(filter, StringComparison.OrdinalIgnoreCase))
			.OrderByDescending(server => server.Name == LastServer).ThenByDescending(server => server.Players).ThenBy(server => server.DisplayName, StringComparer.OrdinalIgnoreCase).ToList();
		if (ServerRows)
			shown = SortServers(shown);
		if (_signPicked is null || !shown.Contains(_signPicked))
			_signPicked = shown.Count > 0 ? shown[0] : null;
		var columns = ServerColumns(c, r);
		if (ServerRows)
			top = DrawServerHead(c, columns, top);
		var view = RectI.From(r.Min.X, top, r.Max.X, r.Max.Y);
		c.MarkRect("signin.list", view);
		_signScroll.Offset += Area("signin.scroll").UpdateScroll(c.Frame, view);
		var connect = _signFilter.Submitted && _signPicked is not null;
		_signFilter.Submitted = false;
		var across = ServerRows || r.Dx < c.Dp(420) ? 1 : 2;
		var gap = ServerRows ? 0 : c.Dp(10);
		var width = (view.Dx - gap - c.BarWidth - c.Dp(6)) / across;
		var height = c.Dp(ServerRows ? 24 : 104);
		c.WithClip(view, () =>
		{
			for (var index = 0; index < shown.Count; index++)
			{
				var at = new PointI(view.Min.X + index % across * (width + gap), view.Min.Y + index / across * (height + gap) - _signScroll.Offset);
				var card = RectI.From(at.X, at.Y, at.X + width, at.Y + height);
				if (card.Max.Y > view.Min.Y && card.Min.Y < view.Max.Y)
					connect |= ServerRows ? DrawServerRow(c, card, view, shown[index], columns) : DrawServerCard(c, card, view, shown[index]);
			}
		});
		if (shown.Count == 0 && _signBusy == "")
			c.TextMid(view, _signServers.Count > 0 ? "No server matches the search." : StaffServersOnly ? "This account is not staff on a server of this list." : "This list server has no servers.", c.Metrics.BodySize, c.Th.TextDim, TextAlign.Center);
		ScrollBar(c, "signin.bar", view, _signScroll, (shown.Count + across - 1) / across * (height + gap) - gap);
		return connect;
	}

	/// <summary>The servers in the order of the chosen column; those that are equal stay as they were.</summary>
	private List<ServerInfo> SortServers(List<ServerInfo> servers)
	{
		if (_signSort == "Players")
			return [.. _signDown ? servers.OrderByDescending(server => server.Players) : servers.OrderBy(server => server.Players)];
		string Key(ServerInfo server) => _signSort switch { "Name" => server.DisplayName, "Type" => KindOf(server).Label, "Language" => server.Language, _ => OneLineOf(server.Description) };
		return [.. _signDown ? servers.OrderByDescending(Key, StringComparer.OrdinalIgnoreCase) : servers.OrderBy(Key, StringComparer.OrdinalIgnoreCase)];
	}

	private static string OneLineOf(string text) => string.Join(' ', text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));

	/// <summary>The columns of the detail list with their left and right edges.</summary>
	private List<(string Name, int Left, int Right)> ServerColumns(UiContext c, RectI r)
	{
		var columns = new List<(string Name, int Left, int Right)>();
		var x = r.Min.X;
		var right = r.Max.X - c.BarWidth - c.Dp(6);
		var all = new List<(string Name, int Width)> { ("Name", r.Dx < c.Dp(460) ? 130 : 170), ("Players", 78), ("Type", 70), ("Language", 88), ("Description", 0) };
		foreach (var least in new[] { "Language", "Type", "Description" })
			if (all.Sum(column => c.Dp(column.Width == 0 ? 110 : column.Width)) > right - x)
				all.RemoveAll(column => column.Name == least);
		foreach (var (name, width) in all)
		{
			var end = name == all[^1].Name ? Math.Max(x, right) : x + c.Dp(width);
			columns.Add((name, x, end));
			x = end;
		}
		return columns;
	}

	/// <summary>Draws the headings, which sort the list, and returns where the rows begin.</summary>
	private int DrawServerHead(UiContext c, List<(string Name, int Left, int Right)> columns, int top)
	{
		var bottom = top + c.Dp(24);
		c.Fill(RectI.From(columns[0].Left, top, columns[^1].Right, bottom), c.Th.PanelRaised);
		foreach (var (name, left, right) in columns)
		{
			var place = RectI.From(left, top, right, bottom);
			var info = Area("signin.sort:" + name).Update(c.Frame, place, PointerCursor.Pointer);
			c.MarkRect("signin.sort:" + name, place);
			OneLine(c, RectI.From(left + c.Dp(8), top, right - c.Dp(16), bottom), name, c.Metrics.SmallSize, info.Hover || _signSort == name ? c.Th.Text : c.Th.TextDim);
			if (_signSort == name)
				c.DrawIconSmooth(Icon(_signDown ? "chevron-down" : "chevron-up", c.Th.Text), RectI.From(right - c.Dp(15), top + c.Dp(8), right - c.Dp(7), top + c.Dp(16)));
			if (info.Clicked)
				(_signDown, _signSort) = (_signSort == name ? !_signDown : name == "Players", name);
		}
		return bottom;
	}

	/// <summary>Draws a server as a row and tells whether it was double-clicked.</summary>
	private bool DrawServerRow(UiContext c, RectI row, RectI view, ServerInfo server, List<(string Name, int Left, int Right)> columns)
	{
		var info = Area("signin.card:" + server.Name).Update(c.Frame, row.Intersect(view), PointerCursor.Pointer);
		c.MarkRect("signin.server:" + server.DisplayName, row);
		if (info.Started)
			_signPicked = server;
		if (info.RightClick)
			OpenServerMenu(c, info.Position + row.Intersect(view).Min, _signPicked = server);
		if (server == _signPicked || info.Hover)
			c.Fill(row, server == _signPicked ? c.Th.SelectionBg : c.Th.PanelRaised);
		var (kind, color) = KindOf(server);
		var connected = ConnectedAs(server);
		(string Name, string Text, Rgba Ink)[] cells =
		[
			("Name", server.DisplayName, c.Th.Text),
			("Players", _signDirect ? "" : server.Players.ToString(CultureInfo.InvariantCulture), server.Players > 0 ? c.Th.Success : c.Th.TextFaint),
			("Type", _signDirect ? "" : kind, color.Mix(new Rgba(0xff, 0xff, 0xff), 0.35f)),
			("Language", server.Language, c.Th.TextDim),
			("Description", connected != "" ? connected : _signDirect ? _signPlace.Address : OneLineOf(server.Description), connected != "" ? c.Th.Success : c.Th.TextDim),
		];
		foreach (var (name, left, right) in columns)
		{
			var cell = Array.Find(cells, cell => cell.Name == name);
			var from = left + c.Dp(8);
			if (name == "Name" && !_signDirect)
			{
				DrawKind(c, server, new PointI(from, row.Min.Y + (row.Dy - c.Dp(16)) / 2));
				from += c.Dp(22);
			}
			if (name == "Name" && ServerIcon(server) is { } icon)
			{
				DrawServerIcon(c, icon, RectI.From(from, row.Min.Y + (row.Dy - c.Dp(16)) / 2, from + c.Dp(16), row.Min.Y + (row.Dy + c.Dp(16)) / 2));
				from += c.Dp(22);
			}
			OneLine(c, RectI.From(from, row.Min.Y, right - c.Dp(6), row.Max.Y), cell.Text, name == "Name" ? c.Metrics.BodySize : c.Metrics.SmallSize, cell.Ink);
		}
		if (info.Hover && info.Position.X + row.Min.X >= columns[^1].Left)
			HintServer(c, server, info.Position + row.Intersect(view).Min);
		return info.Double;
	}

	/// <summary>What to say about an open connection to a server; empty for none.</summary>
	private string ConnectedAs(ServerInfo server)
	{
		var open = _servers.Where(tab => tab.Connection.IsOpen && (tab.Info.DisplayName, tab.Info.Host, tab.Info.Port) == (server.DisplayName, server.Host, server.Port)).ToList();
		return open.Count == 0 ? "" : open.Exists(tab => tab.Connection.Account.Equals(_account, StringComparison.OrdinalIgnoreCase)) ? "Connected" : "Connected as " + open[0].Connection.Account;
	}

	/// <summary>Draws a server and tells whether it was double-clicked.</summary>
	private bool DrawServerCard(UiContext c, RectI card, RectI view, ServerInfo server)
	{
		var info = Area("signin.card:" + server.Name).Update(c.Frame, card.Intersect(view), PointerCursor.Pointer);
		c.MarkRect("signin.server:" + server.DisplayName, card);
		if (info.Started)
			_signPicked = server;
		if (info.RightClick)
			OpenServerMenu(c, info.Position + card.Intersect(view).Min, _signPicked = server);
		var picked = server == _signPicked;
		var (kind, color) = KindOf(server);
		var body = picked ? c.Th.Panel.Mix(c.Th.Accent, 0.16f) : info.Hover ? c.Th.PanelRaised : c.Th.Panel.Mix(c.Th.PanelRaised, 0.35f);
		var edge = c.Dp(picked ? 2 : 1);
		c.Fill(card, body);
		c.Stroke(card, edge, picked ? c.Th.Accent : info.Hover ? c.Th.BorderHover : c.Th.Border);
		var badge = RectI.From(card.Min.X + c.Dp(14), card.Min.Y + c.Dp(14), card.Min.X + c.Dp(60), card.Min.Y + c.Dp(60));
		if (ServerIcon(server) is { } own)
			DrawServerIcon(c, own, badge);
		else
			DrawBadge(c, badge, server.DisplayName, color);
		var left = badge.Max.X + c.Dp(14);
		var top = card.Min.Y + c.Dp(11);
		var right = card.Max.X - c.Dp(12);
		var end = right;
		if (!_signDirect)
		{
			var players = server.Players.ToString(CultureInfo.InvariantCulture);
			var ink = server.Players > 0 ? c.Th.Success : c.Th.TextFaint;
			end = right - c.Measure(players, c.Metrics.SmallSize, c.Metrics.FontName, 1 << 20, TextAlign.Start).X - c.Dp(30);
			var pill = RectI.From(end, top, right, top + c.Dp(20));
			c.Fill(pill, body.Mix(ink, 0.16f));
			c.DrawIconSmooth(Icon("user", ink), RectI.From(pill.Min.X + c.Dp(8), pill.Min.Y + c.Dp(5), pill.Min.X + c.Dp(18), pill.Min.Y + c.Dp(15)));
			c.TextMid(RectI.From(pill.Min.X + c.Dp(22), pill.Min.Y, pill.Max.X, pill.Max.Y), players, c.Metrics.SmallSize, ink, TextAlign.Start);
		}
		if (!_signDirect)
			DrawKind(c, server, new PointI(left, top + c.Dp(2)));
		OneLine(c, RectI.From(left + (_signDirect ? 0 : c.Dp(22)), top, end - c.Dp(8), top + c.Dp(20)), server.DisplayName, c.Metrics.BodySize + 2, c.Th.Text);
		var about = OneLineOf(server.Description);
		var lines = c.WrapFast(about == "" ? "No description" : about, c.Metrics.SmallSize, c.Metrics.FontName, right - left);
		for (var line = 0; line < Math.Min(2, lines.Count); line++)
			OneLine(c, RectI.From(left, top + c.Dp(24 + line * 15), right, top + c.Dp(39 + line * 15)), line == 1 && lines.Count > 2 ? lines[line].TrimEnd() + "..." : lines[line], c.Metrics.SmallSize, about == "" ? c.Th.TextFaint : c.Th.TextDim);
		var foot = card.Max.Y - c.Dp(29);
		var next = left;
		var connected = ConnectedAs(server);
		foreach (var (label, tint) in connected != "" ? [(connected, c.Th.Success)] : _signDirect ? [(_signPlace.Address, c.Th.TextDim)] : new[] { (kind, color.Mix(new Rgba(0xff, 0xff, 0xff), 0.35f)), (server.Language, c.Th.TextDim) })
		{
			if (label == "" || next >= right - c.Dp(30))
				continue;
			var pill = RectI.From(next, foot, Math.Min(right, next + c.Measure(label, c.Metrics.SmallSize, c.Metrics.FontName, 1 << 20, TextAlign.Start).X + c.Dp(18)), foot + c.Dp(18));
			c.Fill(pill, body.Mix(tint, 0.2f));
			OneLine(c, RectI.From(pill.Min.X + c.Dp(9), pill.Min.Y, pill.Max.X - c.Dp(7), pill.Max.Y), label, c.Metrics.SmallSize, tint);
			next = pill.Max.X + c.Dp(6);
		}
		if (info.Hover)
			HintServer(c, server, info.Position + card.Intersect(view).Min);
		return info.Double;
	}

	/// <summary>Draws the picture of the kind of a server.</summary>
	private void DrawKind(UiContext c, ServerInfo server, PointI at)
	{
		var place = new RectI(at, at + new PointI(c.Dp(16), c.Dp(16)));
		c.MarkRect("signin.kindIcon:" + server.DisplayName, place);
		if (Assets.Image("icons/servers/" + (server.Kind switch { ServerKind.Gold => "gold", ServerKind.Silver => "silver", ServerKind.Hidden => "uc", _ => "bronze" }) + ".png") is { } picture)
			c.DrawImage(picture, place, false);
	}

	private static (string Label, Rgba Color) KindOf(ServerInfo server) => server.Kind switch
	{
		ServerKind.Gold => ("Gold", new Rgba(0xc9, 0x9a, 0x2e)),
		ServerKind.Silver => ("3D", new Rgba(0x7f, 0x93, 0xa8)),
		ServerKind.Hidden => ("Hidden", new Rgba(0x7a, 0x68, 0xb8)),
		ServerKind.Hosted => ("Hosted", new Rgba(0x3b, 0x8e, 0x9e)),
		_ => ("Classic", new Rgba(0xb0, 0x6c, 0x3a)),
	};

	/// <summary>The colour of the accounts of a list server.</summary>
	private Rgba PlaceColor(ListServerPlace place)
	{
		Rgba[] colors = [new(0x2f, 0x7f, 0xd1), new(0x8a, 0x5c, 0xc4), new(0x2f, 0x95, 0x7f), new(0xc0, 0x6a, 0x3a), new(0xb8, 0x4f, 0x7c), new(0x6f, 0x93, 0x3a), new(0x5a, 0x74, 0x92)];
		var index = Places.ToList().IndexOf(place);
		return index < 0 ? colors[^1] : colors[index % (colors.Length - 1)];
	}

	private static int ChipWidth(UiContext c, string label, int count) => c.Measure(label, c.Metrics.SmallSize, c.Metrics.FontName, 1 << 20, TextAlign.Start).X + c.Measure(count.ToString(CultureInfo.InvariantCulture), c.Metrics.SmallSize, c.Metrics.FontName, 1 << 20, TextAlign.Start).X + c.Dp(28);

	/// <summary>Draws a filter with a count and returns its width.</summary>
	private int Chip(UiContext c, string id, PointI at, string label, int count, bool active, Action pick)
	{
		var number = count.ToString(CultureInfo.InvariantCulture);
		var wide = c.Measure(label, c.Metrics.SmallSize, c.Metrics.FontName, 1 << 20, TextAlign.Start).X;
		var rect = RectI.From(at.X, at.Y, at.X + ChipWidth(c, label, count), at.Y + c.Dp(22));
		var info = Area(id).Update(c.Frame, rect, PointerCursor.Pointer);
		c.MarkRect(id, rect);
		c.Fill(rect, active ? c.Th.AccentDark : info.Hover ? c.Th.PanelRaised : c.Th.Panel.Mix(c.Th.PanelRaised, 0.5f));
		c.Stroke(rect, 1, active ? c.Th.Accent : c.Th.Border);
		c.TextMid(RectI.From(rect.Min.X + c.Dp(11), rect.Min.Y, rect.Max.X, rect.Max.Y), label, c.Metrics.SmallSize, active ? c.Th.TextOn : c.Th.Text, TextAlign.Start);
		c.TextMid(RectI.From(rect.Min.X + c.Dp(17) + wide, rect.Min.Y, rect.Max.X, rect.Max.Y), number, c.Metrics.SmallSize, active ? c.Th.TextOn : c.Th.TextFaint, TextAlign.Start);
		if (info.Clicked)
			pick();
		return rect.Dx;
	}

	/// <summary>Draws a button of a form and tells whether it was clicked.</summary>
	private bool FormButton(UiContext c, string id, RectI r, string label, string? icon, bool strong, bool enabled)
	{
		var info = Area(id).Update(c.Frame, r, enabled ? PointerCursor.Pointer : PointerCursor.Default);
		c.MarkRect(id, r);
		var fill = !enabled || !strong ? c.Th.PanelRaised : c.Th.AccentDark;
		if (enabled && info.Hover)
			fill = fill.Mix(new Rgba(0xff, 0xff, 0xff), 0.1f);
		c.Fill(r, fill);
		c.Stroke(r, 1, enabled && strong ? c.Th.Accent : c.Th.Border);
		var ink = !enabled ? c.Th.TextFaint : strong ? c.Th.TextOn : c.Th.Text;
		var wide = c.Measure(label, c.Metrics.BodySize, c.Metrics.FontName, 1 << 20, TextAlign.Start).X;
		var left = r.Min.X + (r.Dx - wide - (icon is null ? 0 : c.Dp(20))) / 2;
		if (icon is not null)
		{
			var top = r.Min.Y + (r.Dy - c.Dp(14)) / 2;
			c.DrawIconSmooth(Icon(icon, ink), RectI.From(left, top, left + c.Dp(14), top + c.Dp(14)));
			left += c.Dp(20);
		}
		c.TextMid(RectI.From(left, r.Min.Y, r.Max.X, r.Max.Y), label, c.Metrics.BodySize, ink, TextAlign.Start);
		return enabled && info.Clicked;
	}

	private static void DrawBadge(UiContext c, RectI r, string name, Rgba color)
	{
		c.Fill(r, color);
		c.TextMid(r, name == "" ? "" : StringInfo.GetNextTextElement(name).ToUpperInvariant(), r.Dy * 0.45, c.Th.TextOn, TextAlign.Center);
	}

	/// <summary>Draws a text on one line and shortens it when it is too long.</summary>
	private static void OneLine(UiContext c, RectI r, string text, double size, Rgba color)
	{
		int Width(string shown) => c.Measure(shown, size, c.Metrics.FontName, 1 << 20, TextAlign.Start).X;
		if (Width(text) > r.Dx)
		{
			while (text.Length > 1 && Width(text + "...") > r.Dx)
				text = text[..^1];
			text += "...";
		}
		c.TextMid(r, text, size, color, TextAlign.Start);
	}

	/// <summary>Goes on with what the dialog shows: connects, signs in, or keeps a list server.</summary>
	private void SubmitSignIn()
	{
		switch (_signPage)
		{
			case SignPage.Places:
				if (ListServerPlace.Parse(_placeHost.Text.Trim() + ":" + _placePort.Text.Trim()) is not { } place)
				{
					_signError = "Enter a host and a port from 1 to 65535.";
					return;
				}
				var named = place with { Name = _placeName.Text.Trim() == "" ? place.Host : _placeName.Text.Trim() };
				if (!Keep(() => Logins!.SavePlace(_placeEdited, named)))
					return;
				_signPlace = _signBack == SignPage.Account && !_signDirect ? named : _signPlace;
				EditPlace(null);
				break;
			case SignPage.Account:
				var saved = SignedAccount;
				_account = _signAccount.Text.Trim();
				_password = _signPassword.Text != "" ? _signPassword.Text : saved?.Name == _account ? Logins!.Password(saved.Id) : "";
				if (_account == "" || _password == "")
				{
					_signError = "Enter your account and password.";
					return;
				}
				var (name, password, server, direct) = (_account, _signRemember ? _password : "", _signPlace, _signDirect);
				if (saved is null && _signRemember == Shared.On("dontsavepassword"))
					KeepOption("dontsavepassword", _signRemember ? "false" : "true");
				FetchServers(() => Logins is { Problem: "" } logins ? logins.Save(_signId, name, password, server, direct) : _signId);
				break;
			default:
				if (_signPicked is { } picked)
					ConnectTo(picked);
				break;
		}
	}

	/// <summary>Signs in and shows the servers; the account is kept only after that worked.</summary>
	private void FetchServers(Func<ulong>? keep)
	{
		if (keep is not null)
			(_signServers, _signPicked) = ([], null);
		var (place, direct) = (_signPlace, _signDirect);
		_signPage = _signPage == SignPage.Account ? SignPage.Account : SignPage.Servers;
		RunSignIn("Signing in...", async attempt =>
		{
			IReadOnlyList<ServerInfo> servers;
			try
			{
				servers = direct ? [ServerInfo.Direct(place.Host, place.Port)] : await ServerConnection.SignInAsync(place.Host, place.Port, _account, _password, StaffServersOnly).ConfigureAwait(true);
			}
			catch (IOException) when (attempt == _signAttempt && _signPage == SignPage.Servers && SignedAccount is { } account)
			{
				EditAccount(account);
				_signAttempt = attempt;
				throw;
			}
			if (attempt != _signAttempt)
				return;
			(_signServers, _signPicked) = (servers, servers.FirstOrDefault(server => server.Name == (_signPicked?.Name ?? LastServer)));
			(_signPage, _signFocus) = (SignPage.Servers, true);
			_signPassword.SetText("");
			if (keep is not null)
				Keep(() => _signId = keep());
		});
	}

	/// <summary>Connects to a server, or shows its tab when the account is on it already. Without an account it is the one that is signed in.</summary>
	private void ConnectTo(ServerInfo info, bool hidden = false, (string Account, string Password)? login = null)
	{
		var (account, password) = login ?? (_account, _password);
		var known = TabFor(info, account);
		if (known is { Connection.IsOpen: true })
		{
			ShowSignIn = false;
			ShowServer(known);
			return;
		}
		var name = known?.Name ?? FreeName(info, account);
		RunSignIn("Connecting to " + info.DisplayName + "...", async attempt =>
		{
			var server = await ServerConnection.ConnectAsync(info, account, password, SynchronizationContext.Current, ReadShared(), OptionFolder, name).ConfigureAwait(true);
			if (attempt != _signAttempt || (!hidden && !ShowSignIn))
			{
				server.Dispose();
				return;
			}
			Attach(server, info, password, !hidden);
			ShowSignIn = false;
			LastServer = info.Name;
			SaveSettings();
		});
	}

	/// <summary>The tab an account has for a server. The same server can be connected with several accounts, but with each only once.</summary>
	private ServerTab? TabFor(ServerInfo info, string account) => _servers.Find(tab => (tab.Info.DisplayName, tab.Info.Host) == (info.DisplayName, info.Host) && (tab.Info.Port == info.Port || !tab.Connection.IsOpen)
		&& tab.Connection.Account.Equals(account, StringComparison.OrdinalIgnoreCase));

	/// <summary>The name of a new tab: the one of the server, with the account or a number when another tab has it.</summary>
	private string FreeName(ServerInfo info, string account)
	{
		var plain = info.DisplayName.Replace('/', '-');
		return new[] { plain, plain + " (" + account.Replace('/', '-') + ")" }.Concat(Enumerable.Range(2, _servers.Count + 1).Select(number => string.Create(CultureInfo.InvariantCulture, $"{plain} ({number})"))).First(name => TabNamed(name) is null);
	}

	/// <summary>The menu of a server in the list: to connect with the account that is signed in or with another saved one of the same list.</summary>
	private void OpenServerMenu(UiContext c, PointI at, ServerInfo server)
	{
		_explorerItems.Clear();
		AddItem("Connect", () => ConnectTo(server));
		if (Logins is { } logins)
			foreach (var account in logins.Accounts.Where(saved => saved.HasPassword && saved.Direct == _signDirect && !saved.Name.Equals(_account, StringComparison.OrdinalIgnoreCase)
				&& (logins.PlaceOf(saved).Host, logins.PlaceOf(saved).Port) == (_signPlace.Host, _signPlace.Port)).DistinctBy(saved => saved.Name, StringComparer.OrdinalIgnoreCase))
				AddItem("Connect as " + account.Name, () => ConnectTo(server, false, (account.Name, logins.Password(account.Id))));
		if (!_signDirect)
			AddItem("View Description", () => ShowAboutServer(server));
		AddLine();
		AddIconChoices(server);
		ShowItems(c, at);
	}

	/// <summary>Connects again to a server whose connection was lost, with the account it had.</summary>
	private void Reconnect(ServerTab tab)
	{
		if (_signBusy != "")
			return;
		RunSignIn("Connecting to " + tab.Name + "...", async attempt =>
		{
			var server = await ServerConnection.ConnectAsync(tab.Info, tab.Connection.Account, tab.Password, SynchronizationContext.Current, ReadShared(), OptionFolder, tab.Name).ConfigureAwait(true);
			if (attempt == _signAttempt && _servers.Contains(tab))
				Attach(server, tab.Info, tab.Password, false);
			else
				server.Dispose();
		}, tab.Connection);
	}

	/// <summary>Changes the saved accounts or list servers and shows why when that fails.</summary>
	private bool Keep(Action change)
	{
		try
		{
			change();
			return true;
		}
		catch (IOException failure)
		{
			_signError = failure.Message;
			return false;
		}
	}

	/// <summary>Runs a step of the sign-in; a later step takes the place of one that has not ended.</summary>
	private void RunSignIn(string busy, Func<int, Task> work, ServerConnection? again = null)
	{
		var attempt = ++_signAttempt;
		(_signBusy, _signError) = (busy, "");
		Fire(async () =>
		{
			try
			{
				await work(attempt).ConfigureAwait(true);
			}
			catch (IOException failure)
			{
				if (attempt != _signAttempt)
					return;
				_signError = failure.Message;
				again?.Report(failure.Message);
			}
			finally
			{
				if (attempt == _signAttempt)
					_signBusy = "";
			}
		});
	}
}
