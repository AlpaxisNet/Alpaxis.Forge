using System.Collections.Generic;
using System.Linq;
using Alpaxis.Forge.Geometry;
using Alpaxis.Forge.Remote;
using Alpaxis.Forge.UI.Toolkit;

namespace Alpaxis.Forge.UI.App;

public sealed partial class ForgeEditor
{
	/// <summary>The words that are shown as a picture in a chat, and the pictures.</summary>
	private static readonly Dictionary<string, string> EmoteFiles = new() { ["Kappa"] = "emotes/kappa.png", ["PMNormal"] = "players/message-normal.png", [":v"] = "emotes/pacman.png" };

	private static readonly string[] Emoji =
	[
		"😀", "😁", "😂", "🤣", "😊", "😉", "😍", "😘", "😎", "🤔", "😐", "😴", "😢", "😭", "😡", "😱",
		"👍", "👎", "👏", "🙏", "👋", "💪", "🎉", "🔥", "❤", "💔", "⭐", "✅", "❌", "⚠", "💤", "🍕",
	];

	private RectI? _emojiAt;

	/// <summary>The text of a line with room for a picture, about as wide as it is high, where a word stands for one; every other place stays the same.</summary>
	private static string WithRoom(OutputLine line)
	{
		if (line.Alert || !line.Links.Any(link => link.Kind == OutputLinkKind.Emote))
			return line.Text;
		var text = line.Text.ToCharArray();
		foreach (var link in line.Links.Where(link => link.Kind == OutputLinkKind.Emote))
			for (var index = 0; index < link.Length; index++)
				text[link.At + index] = index < 2 ? 'W' : '\u200b';
		return new string(text);
	}

	/// <summary>Draws the button that opens the emoji for the line below the output.</summary>
	private void EmojiButton(UiContext c, RectI place)
	{
		c.MarkRect("output.emoji", place);
		if (c.Button(Bs("commandEmoji"), place, ":)", new ButtonOptions { Kind = ButtonKind.Toolbar, Active = _emojiAt is not null, Tooltip = "Emoji and the words that become pictures" }))
			_emojiAt = _emojiAt is null ? place : null;
		else if (_emojiAt is not null)
			_emojiAt = place;
	}

	private void DrawEmoji(UiContext c)
	{
		if (_emojiAt is not { } from)
			return;
		const int columns = 8;
		var (side, gap) = (c.Dp(30), c.Dp(4));
		var rows = (Emoji.Length + columns - 1) / columns;
		var box = RectI.From(from.Max.X - columns * side - 2 * gap, from.Min.Y - 3 - rows * side - c.Dp(26) - 2 * gap, from.Max.X, from.Min.Y - 3);
		var (x, y) = c.Frame.Router.Position;
		var pointer = new PointI((int)x, (int)y);
		if (OutputFolded || Server is null || (c.Frame.Router.PressedThisFrame && !pointer.In(box) && !pointer.In(from)))
		{
			_emojiAt = null;
			return;
		}
		c.MarkRect("emoji", box);
		c.Shadow(box);
		c.Fill(box, c.Th.MenuBg);
		c.Stroke(box, 1, c.Th.BorderHover);
		Area("emoji").Update(c.Frame, box, PointerCursor.Default);
		for (var index = 0; index < Emoji.Length; index++)
		{
			var cell = RectI.From(box.Min.X + gap + index % columns * side, box.Min.Y + gap + index / columns * side, box.Min.X + gap + (index % columns + 1) * side, box.Min.Y + gap + (index / columns + 1) * side);
			c.MarkRect("emoji:" + Emoji[index], cell);
			var info = Area("emoji:" + Emoji[index]).Update(c.Frame, cell, PointerCursor.Pointer);
			if (info.Hover)
				c.Fill(cell, c.Th.MenuHover);
			var width = c.Measure(Emoji[index], 16, PaintCache.EmojiFonts, 1 << 20, TextAlign.Start);
			c.TextFont(RectI.From(cell.Min.X + (cell.Dx - width.X) / 2, cell.Min.Y + (cell.Dy - width.Y) / 2, cell.Max.X + cell.Dx, cell.Max.Y), Emoji[index], 16, PaintCache.EmojiFonts, c.Th.Text, TextAlign.Start);
			if (info.Clicked)
				PutEmoji(c, Emoji[index]);
		}
		var left = box.Min.X + gap;
		foreach (var (word, file) in EmoteFiles)
		{
			var width = c.Measure(word, c.Metrics.BodySize, c.Metrics.FontName, 1 << 20, TextAlign.Start).X + c.Dp(32);
			var place = RectI.From(left, box.Max.Y - gap - c.Dp(24), left + width, box.Max.Y - gap);
			c.MarkRect("emoji:" + word, place);
			if (c.Button(Bs("emoji:" + word), place, word, new ButtonOptions { Kind = ButtonKind.Flat, Icon = Assets.Image("icons/" + file), IconSize = 14 }))
				PutEmoji(c, word + " ");
			left = place.Max.X + c.Dp(4);
		}
	}

	/// <summary>Puts a text where the caret of the line is.</summary>
	private void PutEmoji(UiContext c, string text)
	{
		_command.Editor.Insert(text);
		_emojiAt = null;
		c.Frame.Focus(_command);
		c.Invalidate();
	}
}
