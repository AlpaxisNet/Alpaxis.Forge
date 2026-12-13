using System;
using System.Globalization;
using Alpaxis.Forge.Geometry;
using Alpaxis.Forge.Imaging;
using Alpaxis.Forge.Theme;
using Alpaxis.Forge.UI.Toolkit;

namespace Alpaxis.Forge.UI.App;

public sealed partial class ForgeEditor
{
	private static readonly string[] PlayerGaniNames = ["idle", "walk", "sit", "push", "pull", "grab", "sword", "sleep"];

	private static readonly string[] PlayerColorNames =
	[
		"", "white", "yellow", "orange", "pink", "red", "darkred", "lightgreen", "green", "darkgreen", "lightblue", "blue", "darkblue",
		"brown", "cynober", "purple", "darkpurple", "lightgray", "gray", "black",
	];

	private int _playerTab;
	private PlayerSettings _playerBackup = PlayerSettings.Default();

	/// <summary>Whether the player settings dialog is open.</summary>
	public bool ShowPlayer { get; set; }

	/// <summary>Opens the player settings dialog; Cancel puts the values back as they are now.</summary>
	private void OpenPlayerSettings()
	{
		_playerBackup = Player.Copy();
		ShowPlayer = true;
	}

	private PixelImage? PlayerImage(string name)
	{
		foreach (var candidate in new[] { name, "images/" + name, "ganis/" + name })
			if (Assets.Image(candidate) is { } image)
				return image;
		return null;
	}

	private void DrawPlayerSettings(UiContext c, RectI window)
	{
		var w = c.Dp(560);
		var h = Math.Min(c.Dp(500), window.Dy - 20);
		var left0 = window.Min.X + (window.Dx - w) / 2;
		var r = RectI.From(left0, window.Min.Y + 80, left0 + w, window.Min.Y + 80 + h);
		c.Fill(r, c.Th.DialogBg);
		c.Stroke(r, 2, c.Th.PanelDark);
		var title = RectI.From(r.Min.X + 2, r.Min.Y + 2, r.Max.X - 2, r.Min.Y + 36);
		c.Fill(title, c.Th.PanelHeader);
		DialogHeading(c, title, "pencil", "Player Settings", c.Metrics.BodySize);
		if (Area("pcClose").Update(c.Frame, RectI.From(title.Max.X - 32, title.Min.Y, title.Max.X, title.Max.Y), PointerCursor.Pointer).Clicked)
		{
			Player = _playerBackup;
			ShowPlayer = false;
		}
		else
		{
			c.DrawIcon(Icon("times", c.Th.TextDim), RectI.From(title.Max.X - 28, title.Min.Y + 11, title.Max.X - 14, title.Min.Y + 25));
		}
		var content = RectI.From(r.Min.X + 2, title.Max.Y, r.Max.X - 2, r.Max.Y - 48);
		c.Fill(content, c.Th.DialogBg);
		string[] tabNames = ["Character", "Terrain"];
		var tabX = title.Max.X - 40 - c.Dp(90) * tabNames.Length;
		for (var index = 0; index < tabNames.Length; index++)
		{
			var tr = RectI.From(tabX + index * c.Dp(90), title.Min.Y + 4, tabX + (index + 1) * c.Dp(90) - 2, title.Max.Y);
			var tabInfo = Area("pcTab" + index).Update(c.Frame, tr, PointerCursor.Pointer);
			c.TextMid(tr, tabNames[index], 12, c.Tab(tr, _playerTab == index, tabInfo.Hover), TextAlign.Center);
			if (tabInfo.Clicked)
				_playerTab = index;
		}
		if (_playerTab == 1)
		{
			var tx = content.Min.X + 16;
			var ty = content.Min.Y + 16;
			c.Text(RectI.From(tx, ty, content.Max.X - 16, ty + 16), "HUMAN2", 11, new Rgba(0x88, 0x88, 0x88), TextAlign.Start);
			ty += 26;
			var box = RectI.From(tx, ty, tx + 16, ty + 16);
			c.MarkRect("player.check:human2", box);
			c.Fill(box, Human2Terrain ? new Rgba(0x4a, 0x9e, 0xff) : c.Th.InputBg);
			if (Human2Terrain)
				c.CheckMark(box, IconWhite);
			else
				c.Stroke(box, 1, c.Th.BorderHover);
			c.TextMid(RectI.From(tx + 24, ty - 2, content.Max.X - 16, ty + 18), "Use the human2 animations and look in terrain maps", 12, new Rgba(0xaa, 0xaa, 0xaa), TextAlign.Start);
			if (Area("pc_human2").Update(c.Frame, RectI.From(tx, ty - 2, content.Max.X - 16, ty + 18), PointerCursor.Pointer).Clicked)
			{
				Human2Terrain = !Human2Terrain;
				_playGaniCache = [];
			}
		}
		else
		{
			var colW = c.Dp(200);
			var rightW = c.Dp(172);
			var left = RectI.From(content.Min.X, content.Min.Y, content.Min.X + colW, content.Max.Y);
			var mid = RectI.From(left.Max.X, content.Min.Y, content.Max.X - rightW, content.Max.Y);
			var right = RectI.From(mid.Max.X, content.Min.Y, content.Max.X, content.Max.Y);
			c.Fill(right, new Rgba(0x1e, 0x1e, 0x1e));
			c.Fill(RectI.From(left.Max.X - 1, content.Min.Y, left.Max.X, content.Max.Y), c.Th.PanelDark);
			c.Fill(RectI.From(mid.Max.X - 1, content.Min.Y, mid.Max.X, content.Max.Y), c.Th.PanelDark);
			var dim = new Rgba(0xaa, 0xaa, 0xaa);
			var heading = new Rgba(0x88, 0x88, 0x88);
			var edge = new Rgba(0x55, 0x55, 0x55);
			string Field(int x, int y, int width, string label, string id, string value)
			{
				c.TextMid(RectI.From(x, y, x + 56, y + 26), label, 12, dim, TextAlign.Start);
				var ir = RectI.From(x + 58, y, x + width, y + 26);
				c.Fill(ir, c.Th.InputBg);
				c.Stroke(ir, 1, edge);
				return c.Input(Input(id), RectI.From(ir.Min.X + 4, ir.Min.Y + 2, ir.Max.X - 4, ir.Max.Y - 2), value, "").Text;
			}
			var px = left.Min.X + 10;
			var py = left.Min.Y + 10;
			c.Text(RectI.From(px, py, left.Max.X - 8, py + 16), "APPEARANCE", 11, heading, TextAlign.Start);
			py += 20;
			var lw = left.Dx - 20;
			Player.Head = Field(px, py, lw, "HEAD", "pc_head", Player.Head);
			py += 30;
			Player.Body = Field(px, py, lw, "BODY", "pc_body", Player.Body);
			py += 30;
			Player.Shield = Field(px, py, lw, "SHIELD", "pc_shield", Player.Shield);
			py += 30;
			Player.Sword = Field(px, py, lw, "SWORD", "pc_sword", Player.Sword);
			py += 30;
			Player.Hat = Field(px, py, lw, "HAT", "pc_hat", Player.Hat);
			py += 30;
			Player.Nick = Field(px, py, lw, "Nick", "pc_nick", Player.Nick);
			py += 36;
			c.Text(RectI.From(px, py, left.Max.X - 8, py + 16), "COLORS", 11, heading, TextAlign.Start);
			py += 20;
			string[] colorLabels = ["Skin", "Coat", "Sleeves", "Shoes", "Belt"];
			for (var index = 0; index < 5; index++)
			{
				c.TextMid(RectI.From(px, py, px + 56, py + 24), colorLabels[index], 12, dim, TextAlign.Start);
				var selected = Math.Max(0, Array.IndexOf(PlayerColorNames, Player.Colors[index]));
				var slot = index;
				DropdownButton(c, string.Create(CultureInfo.InvariantCulture, $"pc_color{index}"), RectI.From(px + 58, py, px + lw, py + 24), PlayerColorNames[selected], PlayerColorNames, selected, choice => Player.Colors[slot] = PlayerColorNames[choice]);
				py += 28;
			}
			var mx = mid.Min.X + 10;
			var my = mid.Min.Y + 10;
			c.Text(RectI.From(mx, my, mid.Max.X - 8, my + 16), "GANIS", 11, heading, TextAlign.Start);
			my += 20;
			var mlw = mid.Dx - 20;
			for (var index = 0; index < 8; index++)
			{
				var name = PlayerGaniNames[index];
				c.TextMid(RectI.From(mx, my, mx + 46, my + 26), char.ToUpperInvariant(name[0]) + name[1..], 12, dim, TextAlign.Start);
				var ir = RectI.From(mx + 48, my, mx + mlw - 28, my + 26);
				c.Fill(ir, c.Th.InputBg);
				c.Stroke(ir, 1, edge);
				var (text, _) = c.Input(Input(string.Create(CultureInfo.InvariantCulture, $"pg_{index}")), RectI.From(ir.Min.X + 4, ir.Min.Y + 2, ir.Max.X - 4, ir.Max.Y - 2), Player.Ganis[index], "");
				if (text != Player.Ganis[index])
					Player.Ganis[index] = text;
				if (c.Button(Bs(string.Create(CultureInfo.InvariantCulture, $"pg_play{index}")), RectI.From(mx + mlw - 24, my, mx + mlw, my + 26), "▶", new ButtonOptions { Kind = ButtonKind.Small, PadX = 2 }))
					_status = "Preview " + Player.Ganis[index];
				my += 30;
			}
			var pr = RectI.From(right.Min.X + 12, right.Min.Y + 34, right.Min.X + 12 + 148, right.Min.Y + 34 + 148);
			c.Fill(pr, new Rgba(0x11, 0x11, 0x11));
			c.Stroke(pr, 1, c.Th.Border);
			c.Text(RectI.From(right.Min.X + 10, right.Min.Y + 10, right.Max.X - 8, right.Min.Y + 26), "PREVIEW", 10, heading, TextAlign.Start);
			if (PlayerImage(Player.Body) is { } body)
			{
				var source = RectI.From(64, 128, 96, 160);
				if (body.Width < 96 || body.Height < 160)
					source = body.Bounds;
				c.DrawSubImage(body, source, RectI.From(pr.Min.X + 42, pr.Min.Y + 58, pr.Min.X + 106, pr.Min.Y + 122), true);
			}
			if (PlayerImage(Player.Head) is { } head)
			{
				var source = RectI.From(0, 64, 32, 96);
				if (head.Width < 32 || head.Height < 96)
					source = head.Bounds;
				c.DrawSubImage(head, source, RectI.From(pr.Min.X + 42, pr.Min.Y + 34, pr.Min.X + 106, pr.Min.Y + 98), true);
			}
			c.Text(RectI.From(right.Min.X + 6, pr.Max.Y + 4, right.Max.X - 6, pr.Max.Y + 20), Player.Ganis[0], 11, heading, TextAlign.Center);
			c.Button(Bs("pcZoomOut"), RectI.From(right.Min.X + 40, pr.Max.Y + 24, right.Min.X + 62, pr.Max.Y + 46), "-", new ButtonOptions { Kind = ButtonKind.Small, PadX = 2 });
			c.Button(Bs("pcZoomIn"), RectI.From(right.Min.X + 108, pr.Max.Y + 24, right.Min.X + 130, pr.Max.Y + 46), "+", new ButtonOptions { Kind = ButtonKind.Small, PadX = 2 });
		}
		var footer = RectI.From(r.Min.X + 2, r.Max.Y - 46, r.Max.X - 2, r.Max.Y - 2);
		bool Button(string id, string label, RectI rect, Rgba bg, Rgba fg)
		{
			var info = Area(id).Update(c.Frame, rect, PointerCursor.Pointer);
			var fill = info.Hover ? Lighter(bg, 18) : bg;
			c.Bevel(rect, fill, fill, info.Pressed && info.Hover);
			c.TextMid(rect, label, c.Metrics.BodySize, fg, TextAlign.Center);
			return info.Clicked;
		}
		if (Button("pcReset", "Reset", RectI.From(footer.Min.X + 12, footer.Min.Y + 8, footer.Min.X + 85, footer.Min.Y + 30), new Rgba(0x33, 0x33, 0x33), c.Th.Text))
			Player = PlayerSettings.Default();
		if (Button("pcApply", "Apply", RectI.From(footer.Max.X - 190, footer.Min.Y + 8, footer.Max.X - 125, footer.Min.Y + 30), new Rgba(0x44, 0x44, 0x44), c.Th.Text))
		{
			SaveSettings();
			_status = "Player settings applied";
		}
		if (Button("pcOK", "OK", RectI.From(footer.Max.X - 120, footer.Min.Y + 8, footer.Max.X - 65, footer.Min.Y + 30), new Rgba(0x44, 0x72, 0xc4), c.Th.TextOn))
		{
			SaveSettings();
			ShowPlayer = false;
		}
		if (Button("pcCancel", "Cancel", RectI.From(footer.Max.X - 60, footer.Min.Y + 8, footer.Max.X - 10, footer.Min.Y + 30), new Rgba(0x44, 0x44, 0x44), c.Th.Text))
		{
			Player = _playerBackup;
			ShowPlayer = false;
		}
	}
}
