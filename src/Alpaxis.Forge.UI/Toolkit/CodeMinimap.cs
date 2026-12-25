using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Alpaxis.Forge.Geometry;
using Alpaxis.Forge.Imaging;
using Alpaxis.Forge.Scripts;
using Alpaxis.Forge.Theme;

namespace Alpaxis.Forge.UI.Toolkit;

public sealed partial class CodeEditorState
{
	/// <summary>The pointer area of the minimap.</summary>
	public PointerArea MapArea { get; } = new();

	/// <summary>Where the minimap shows the part in view, in window pixels; empty when all of the text is in view.</summary>
	public RectI MapView { get; internal set; }

	internal bool MapHeld { get; set; }

	internal (MapKey Key, PixelImage Picture)? MapPicture { get; set; }

	internal readonly record struct MapKey(object Rows, object Tokens, object Colors, bool Highlight, int Top, int Width, int Height, int Row);
}

public sealed partial class UiContext
{
	/// <summary>Draws the whole text small beside a code editor, with its marks; clicking and dragging scroll the editor, a click on a mark goes to its line.</summary>
	/// <param name="state">The editor; it was drawn in this frame, as high as the minimap.</param>
	/// <param name="rect">Where the minimap goes.</param>
	public void CodeMinimap(CodeEditorState state, RectI rect)
	{
		var (info, colors) = (state.MapArea.Update(Frame, rect), state.Colors);
		var (row, strip, before) = (Math.Max(2, Dp(2)), Dp(12), (state.ScrollY, state.Editor.Caret));
		var lineHeight = Math.Max(1, GoMathRound(Sp(state.Size) * state.LineHeight));
		var (total, room) = (state.Rows.Count * row, state.ScrollRoom);
		var (shown, cut) = (Math.Min(total, rect.Dy), Math.Max(0, total - rect.Dy));
		var view = Math.Min(shown, Math.Max(Dp(8), rect.Dy * row / lineHeight));
		var marks = MapMarks(state, rect.Dy);
		var aimed = info.Position.X >= rect.Dx - strip && (info.Hover || info.Started) ? marks.FindIndex(mark => info.Position.Y >= mark.Top - Dp(3) && info.Position.Y < mark.Top + mark.Height + Dp(3)) : -1;
		if (info.Started && aimed >= 0)
		{
			Frame.Focus(state);
			state.Editor.SetCaret(state.Editor.LineStarts[state.Editor.LineOf(Math.Min(marks[aimed].Mark.Start, state.Editor.Text.Length))], false);
		}
		state.MapHeld = info.Started ? aimed < 0 : state.MapHeld && (info.Pressed || info.Dragging);
		if (state.MapHeld && (double)room * row / lineHeight - cut is > 0 and var way)
			state.ScrollY = (int)Math.Round((info.Position.Y - view / 2.0) / way * room);
		state.ScrollY = Math.Clamp(state.ScrollY + info.Scroll.Y, 0, room);
		var top = room == 0 ? 0 : (int)((long)cut * state.ScrollY / room);
		var boxTop = rect.Min.Y + Math.Clamp((int)((long)state.ScrollY * row / lineHeight) - top, 0, shown - view);
		state.MapView = room == 0 ? default : RectI.From(rect.Min.X, boxTop, rect.Max.X, boxTop + view);
		var key = new CodeEditorState.MapKey(state.Rows, state.Tokens, colors, state.Highlight, top, rect.Dx - strip, rect.Dy, row);
		if (state.MapPicture?.Key != key)
			state.MapPicture = (key, MapPicture(state, key));
		Frame.WithClip(rect, () =>
		{
			Fill(rect, colors.Background);
			DrawImage(state.MapPicture!.Value.Picture, RectI.From(rect.Min.X, rect.Min.Y, rect.Max.X - strip, rect.Max.Y), true);
			foreach (var mark in state.Marks.OrderBy(mark => mark.Weight))
			{
				var y = rect.Min.Y + RowOfIndex(state, Math.Min(mark.Start, state.Editor.Text.Length)) * row - top;
				Fill(RectI.From(rect.Min.X, y, rect.Max.X - strip, y + row), mark.Color.WithAlpha(0x2e));
				Fill(RectI.From(rect.Min.X, y, rect.Min.X + Dp(5), y + row), mark.Color);
			}
			Fill(state.MapView, Th.Accent.WithAlpha(0x32));
			if (marks.Count > 0)
				Fill(RectI.From(rect.Max.X - strip, rect.Min.Y, rect.Max.X, rect.Max.Y), colors.Foreground.WithAlpha(0x26));
			for (var index = 0; index < marks.Count; index++)
			{
				var place = RectI.From(rect.Max.X - strip + Dp(1), rect.Min.Y + marks[index].Top, rect.Max.X - Dp(1), rect.Min.Y + marks[index].Top + marks[index].Height);
				MarkRect(string.Create(CultureInfo.InvariantCulture, $"minimap.mark{index}"), place);
				Fill(place, marks[index].Mark.Color);
			}
			Fill(RectI.From(rect.Min.X, rect.Min.Y, rect.Min.X + 1, rect.Max.Y), colors.LineNumber.WithAlpha(0x40));
		});
		if (aimed >= 0 && marks[aimed].Mark.Note != "")
			Tooltip(marks[aimed].Mark.Note + (marks[aimed].Count > 1 ? string.Create(CultureInfo.InvariantCulture, $"\n({marks[aimed].Count - 1} more)") : ""), rect.Min + info.Position);
		if (before != (state.ScrollY, state.Editor.Caret))
			Invalidate();
	}

	/// <summary>The marks of the strip beside the minimap, which stands for the whole text; marks close together are one, and the heaviest of them counts.</summary>
	private List<(int Top, int Height, CodeMark Mark, int Count)> MapMarks(CodeEditorState state, int height)
	{
		var line = (double)height / Math.Max(1, state.Rows.Count);
		var bucket = Math.Clamp(line, Dp(4), Dp(8));
		return [.. state.Marks.Select(mark => (Mark: mark, Place: RowOfIndex(state, Math.Min(mark.Start, state.Editor.Text.Length)) * line)).GroupBy(mark => (int)(mark.Place / bucket)).OrderBy(group => group.Key).Select(group =>
		{
			var (mark, place) = group.OrderByDescending(entry => entry.Mark.Weight).ThenBy(entry => entry.Mark.Start).First();
			var tall = (int)Math.Clamp(line, Dp(2 + Math.Clamp(mark.Weight, 0, 2)), Dp(8));
			return (Math.Clamp((int)(place + (line - tall) / 2), 0, Math.Max(0, height - tall)), tall, mark, group.Count());
		})];
	}

	/// <summary>Paints the rows of a text that the minimap shows, a dot for each character.</summary>
	private PixelImage MapPicture(CodeEditorState state, CodeEditorState.MapKey key)
	{
		var (editor, colors, dot) = (state.Editor, state.Colors, Math.Max(1, Dp(1)));
		var (paper, tokens) = (Map(colors.Background), state.Highlight ? state.Tokens : []);
		var picture = new PixelImage(Math.Max(1, key.Width), Math.Max(1, key.Height));
		for (var index = key.Top / key.Row; index < state.Rows.Count && index * key.Row - key.Top < key.Height; index++)
		{
			var (line, from, to) = state.Rows[index];
			var (text, start, x) = (editor.Line(line), editor.LineStarts[line], Dp(3));
			var token = FirstToken(tokens, start + from);
			for (var column = from; column < to && x < key.Width; column++)
			{
				var wide = (text[column] == '\t' ? editor.TabWidth : 1) * dot;
				while (token < tokens.Count && tokens[token].End <= start + column)
					token++;
				var ink = token < tokens.Count && tokens[token].Start <= start + column && colors.Scopes.TryGetValue(tokens[token].Scope, out var color) ? color : colors.Foreground;
				for (var place = 0; !char.IsWhiteSpace(text[column]) && place < wide * key.Row; place++)
					picture.Set(x + place % wide, index * key.Row - key.Top + place / wide, Blend(paper, Map(ink), place / wide == key.Row - 1 ? 0x50 : 0xc0));
				x += wide;
			}
		}
		return picture;
	}

	private static Rgba Blend(Rgba under, Rgba over, int share) => new((byte)(under.R + (over.R - under.R) * share / 255), (byte)(under.G + (over.G - under.G) * share / 255), (byte)(under.B + (over.B - under.B) * share / 255));
}
