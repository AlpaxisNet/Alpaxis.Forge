using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Alpaxis.Forge.Formats;
using Alpaxis.Forge.Gani;
using Alpaxis.Forge.Geometry;
using Alpaxis.Forge.Numerics;
using Alpaxis.Forge.Theme;
using Alpaxis.Forge.UI.Toolkit;

namespace Alpaxis.Forge.UI.App;

public sealed partial class ForgeEditor
{
	private const int MarkReach = 4;
	private const int MarkRow = 22;
	private const int MarkField = 34;

	private static readonly string[] MarkDirections = ["All", "Up", "Left", "Down", "Right"];

	private static readonly (FrameMarkKind Kind, string Id, string Label, string Tip, string[] Names)[] MarkKinds =
	[
		(FrameMarkKind.Hit, "gani.addHit", "Hit Box", "Add a box that hits; one named body is where someone can be hit", [FrameMark.Body, "sword", "shield"]),
		(FrameMarkKind.Point, "gani.addPoint", "Point", "Add a named place for hats, weapons and effects", ["hand", "head", "back"]),
		(FrameMarkKind.Event, "gani.addEvent", "Event", "Tell scripts when this frame begins", ["step", "cast"]),
	];

	private static Rgba MarkColor(FrameMark mark) => mark.Kind switch
	{
		FrameMarkKind.Point => new Rgba(0xff, 0xd8, 0x4a),
		FrameMarkKind.Event => new Rgba(0xc9, 0x8b, 0xff),
		_ => mark.Name.Equals(FrameMark.Body, StringComparison.OrdinalIgnoreCase) ? new Rgba(0x4f, 0xb3, 0xff) : new Rgba(0xff, 0x5a, 0x5a),
	};

	private static RectI MarkBox(FrameMark mark, PointI origin, double zoom) => RectI.From(GaniScaled(mark.X, zoom), GaniScaled(mark.Y, zoom), GaniScaled(mark.X + mark.Width, zoom), GaniScaled(mark.Y + mark.Height, zoom)).Add(origin);

	/// <summary>The hit box, point or event selected in the frame and direction being edited.</summary>
	/// <param name="animation">The animation.</param>
	/// <param name="view">Its view.</param>
	/// <returns>The mark; null when none is selected.</returns>
	public static FrameMark? SelectedMark(Animation animation, GaniView view)
	{
		if (animation.Movie || view.MarkFrame != view.Frame || view.Frame < 0 || view.Frame >= animation.Frames.Count)
			return null;
		return animation.Frames[view.Frame].Marks.ElementAtOrDefault(view.MarkSel) is { } mark && animation.MarksAt(view.Frame, view.Dir).Contains(mark) ? mark : null;
	}

	private static void SelectMark(Animation animation, GaniView view, FrameMark? mark)
	{
		(view.MarkFrame, view.MarkEdit) = (view.Frame, "");
		view.MarkSel = mark is null ? -1 : animation.Frames[view.Frame].Marks.IndexOf(mark);
		if (mark is null)
			return;
		(view.PieceSel, view.PieceSelSet, view.Inputs) = (-1, [], []);
	}

	private void ChangeMark(Animation animation, GaniView view, string key, Action<FrameMark> change)
	{
		if (SelectedMark(animation, view) is not { } mark)
			return;
		if (view.MarkEdit != key)
			GaniSnapshot(animation, view);
		view.MarkEdit = key;
		change(mark);
		GaniDirtyNow();
	}

	private void AddMark(Animation animation, GaniView view, FrameMarkKind kind, string[] names)
	{
		var there = animation.MarksAt(view.Frame, view.Dir).Where(mark => mark.Kind == kind).Select(mark => mark.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
		var name = Array.Find(names, wish => !there.Contains(wish));
		for (var number = 2; name is null; number++)
			name = there.Contains(names[0] + number.ToString(CultureInfo.InvariantCulture)) ? null : names[0] + number.ToString(CultureInfo.InvariantCulture);
		var mark = new FrameMark { Kind = kind, Name = name, Direction = kind == FrameMarkKind.Event || animation.SingleDir ? -1 : view.Dir };
		if (kind == FrameMarkKind.Hit)
			(mark.X, mark.Y, mark.Width, mark.Height) = (8, 16, 32, 32);
		else if (kind == FrameMarkKind.Point)
			(mark.X, mark.Y) = (24, 24);
		GaniSnapshot(animation, view);
		animation.Frames[view.Frame].Marks.Add(mark);
		view.ShowMarks = true;
		SelectMark(animation, view, mark);
		GaniDirtyNow();
	}

	private void DeleteMark(Animation animation, GaniView view)
	{
		if (SelectedMark(animation, view) is not { } mark)
			return;
		GaniSnapshot(animation, view);
		animation.Frames[view.Frame].Marks.Remove(mark);
		SelectMark(animation, view, null);
		GaniDirtyNow();
	}

	private void CopyMarkToAll(Animation animation, GaniView view, FrameMark mark)
	{
		GaniSnapshot(animation, view);
		foreach (var frame in animation.Frames.Where(frame => !frame.Marks.Contains(mark)))
		{
			frame.Marks.RemoveAll(mark.Same);
			frame.Marks.Add(mark.Clone());
		}
		GaniDirtyNow();
	}

	/// <summary>Draws the hit boxes and points of the frame shown; a point that an earlier frame has set is drawn faintly.</summary>
	private static void DrawGaniMarks(UiContext c, PointI origin, Animation animation, GaniView view, int direction)
	{
		if (!view.ShowMarks || view.Frame < 0 || view.Frame >= animation.Frames.Count)
			return;
		var selected = SelectedMark(animation, view);
		void Label(string text, int x, int y, Rgba color) => c.Text(RectI.From(x, y, x + 240, y + 15), text, 11, color, TextAlign.Start);
		var marks = animation.MarksAt(view.Frame, direction).ToList();
		foreach (var mark in marks.Where(mark => mark.Kind == FrameMarkKind.Hit))
		{
			var (box, color) = (MarkBox(mark, origin, view.Zoom), MarkColor(mark));
			c.Fill(box, color.WithAlpha((byte)(mark == selected ? 72 : 36)));
			c.Stroke(box, mark == selected ? 2 : 1, color);
			if (mark == selected)
				c.Fill(RectI.From(box.Max.X - 4, box.Max.Y - 4, box.Max.X + 4, box.Max.Y + 4), color);
			Label(mark.Name, box.Min.X + 2, box.Min.Y - 16, color);
		}
		var points = Enumerable.Range(0, view.Frame + 1).SelectMany(frame => animation.MarksAt(frame, direction)).Where(mark => mark.Kind == FrameMarkKind.Point).DistinctBy(mark => mark.Name.ToUpperInvariant());
		foreach (var point in points)
		{
			if (animation.PointAt(point.Name, view.Frame, direction, view.Playing ? view.FramePart : 0) is not { } place)
				continue;
			var here = marks.Find(mark => mark.Kind == FrameMarkKind.Point && mark.Name.Equals(point.Name, StringComparison.OrdinalIgnoreCase));
			var color = MarkColor(point).WithAlpha((byte)(here is null ? 110 : 255));
			var (x, y, reach) = (origin.X + GaniScaled(place.X, view.Zoom), origin.Y + GaniScaled(place.Y, view.Zoom), here is not null && here == selected ? 9 : 6);
			c.Fill(RectI.From(x - reach, y, x + reach + 1, y + 1), color);
			c.Fill(RectI.From(x, y - reach, x + 1, y + reach + 1), color);
			Label(point.Name, x + 5, y - 16, color);
		}
	}

	/// <summary>Shows on the card of a frame in the timeline which kinds of marks it has.</summary>
	private static void DrawMarkDots(UiContext c, PointI at, Alpaxis.Forge.Gani.Frame frame)
	{
		foreach (var color in frame.Marks.Select(MarkColor).Distinct())
		{
			c.Fill(RectI.From(at.X, at.Y, at.X + 5, at.Y + 5), color);
			at = new PointI(at.X + 7, at.Y);
		}
	}

	/// <summary>Takes hold of a point, the edge of a hit box or its lower right corner under the pointer.</summary>
	private static bool GrabMark(Animation animation, GaniView view, int direction, PointI at, PointI origin)
	{
		if (!view.ShowMarks)
			return false;
		foreach (var mark in animation.MarksAt(view.Frame, direction).Reverse())
		{
			var box = MarkBox(mark, origin, view.Zoom);
			bool Near(PointI corner) => Math.Abs(at.X - corner.X) <= MarkReach + 2 && Math.Abs(at.Y - corner.Y) <= MarkReach + 2;
			var grab = mark.Kind switch
			{
				FrameMarkKind.Point => Near(box.Min) ? 1 : 0,
				FrameMarkKind.Hit when Near(box.Max) => 2,
				FrameMarkKind.Hit => at.In(box.Inset(-MarkReach)) && !at.In(box.Inset(2)) ? 1 : 0,
				_ => 0,
			};
			if (grab == 0)
				continue;
			SelectMark(animation, view, mark);
			(view.MarkGrab, view.MarkFrom, view.MarkStart) = (grab, at, RectI.From(mark.X, mark.Y, mark.X + mark.Width, mark.Y + mark.Height));
			return true;
		}
		return false;
	}

	private void DragMark(Animation animation, GaniView view, PointI at)
	{
		if (SelectedMark(animation, view) is not { } mark)
			return;
		var (dx, dy, start) = (GoMath.RoundToInt((at.X - view.MarkFrom.X) / view.Zoom), GoMath.RoundToInt((at.Y - view.MarkFrom.Y) / view.Zoom), view.MarkStart);
		var next = view.MarkGrab == 2 ? (start.Min.X, start.Min.Y, Math.Max(1, start.Dx + dx), Math.Max(1, start.Dy + dy)) : (start.Min.X + dx, start.Min.Y + dy, mark.Width, mark.Height);
		if (next != (mark.X, mark.Y, mark.Width, mark.Height))
			ChangeMark(animation, view, "drag", moved => (moved.X, moved.Y, moved.Width, moved.Height) = next);
	}

	/// <summary>Draws the box of the side panel with the hit boxes, points and events of the frame.</summary>
	private int DrawGaniMarkSettings(UiContext c, RectI r, Animation animation, GaniView view, int y)
	{
		var marks = view.Frame >= 0 && view.Frame < animation.Frames.Count ? animation.MarksAt(view.Frame, view.Dir).ToList() : [];
		var selected = SelectedMark(animation, view);
		var fields = selected?.Kind switch { null => 0, FrameMarkKind.Event => 1, FrameMarkKind.Point => 3, _ => 4 } + (selected is null || selected.Kind == FrameMarkKind.Event || animation.SingleDir ? 0 : 1);
		var box = Rc(r.Min.X + 9, y, r.Max.X - 18, y + 35 + (animation.Own ? 42 + marks.Count * MarkRow + (fields > 0 ? 6 + fields * MarkField : 0) : 39));
		c.MarkRect("gani.marks", box);
		c.Fill(box, c.Th.Panel);
		c.Stroke(box, 1, c.Th.Border);
		var (left, right) = (box.Min.X + 9, box.Max.X - 9);
		c.Text(Rc(left, box.Min.Y + 7, right, box.Min.Y + 25), "Hit Boxes, Points, Events", c.Metrics.BodySize, animation.Own ? c.Th.Text : c.Th.TextDim, TextAlign.Start);
		var top = box.Min.Y + 35;
		if (!animation.Own)
		{
			DrawNeedsOwn(c, "gani.marksNeedOwn", Rc(left, top, right, top + 30), FileTypes.Animation);
			return box.Max.Y;
		}
		var width = (right - left - 30 - 12) / 3;
		for (var index = 0; index < MarkKinds.Length; index++)
		{
			var (kind, id, label, tip, names) = MarkKinds[index];
			var button = Rc(left + index * (width + 4), top, left + index * (width + 4) + width, top + 30);
			c.MarkRect(id, button);
			if (c.Button(Bs(id), button, label, new ButtonOptions { Kind = ButtonKind.Small, PadX = 1, Tooltip = tip, Disabled = view.Frame >= animation.Frames.Count }))
				AddMark(animation, view, kind, names);
		}
		var remove = Rc(right - 30, top, right, top + 30);
		c.MarkRect("gani.deleteMark", remove);
		if (c.Button(Bs("gani.deleteMark"), remove, "", new ButtonOptions { Kind = ButtonKind.Small, Icon = Icon("minus", IconWhite), IconSize = 14, Tooltip = "Delete", Disabled = selected is null }))
			DeleteMark(animation, view);
		top += 38;
		for (var index = 0; index < marks.Count; index++, top += MarkRow)
		{
			var mark = marks[index];
			var row = Rc(left, top, right, top + MarkRow - 2);
			c.MarkRect("gani.mark:" + index, row);
			c.Fill(row, mark == selected ? c.Th.SelectionBg : c.Th.PanelDark);
			c.Fill(Rc(row.Min.X + 6, row.Min.Y + 6, row.Min.X + 14, row.Max.Y - 6), MarkColor(mark));
			var place = mark.Kind switch
			{
				FrameMarkKind.Event => "",
				FrameMarkKind.Point => string.Create(CultureInfo.InvariantCulture, $"  {mark.X}, {mark.Y}"),
				_ => string.Create(CultureInfo.InvariantCulture, $"  {mark.Width} x {mark.Height}"),
			};
			OneLine(c, Rc(row.Min.X + 20, row.Min.Y, row.Max.X - 4, row.Max.Y), mark.Name + place, c.Metrics.SmallSize, c.Th.Text);
			if (Area("ganiMark:" + index).Update(c.Frame, row, PointerCursor.Pointer).Clicked)
				SelectMark(animation, view, mark);
		}
		if (selected is not null)
			DrawMarkFields(c, Rc(left, top + 4, right, box.Max.Y), animation, view, selected);
		return box.Max.Y;
	}

	private void DrawMarkFields(UiContext c, RectI r, Animation animation, GaniView view, FrameMark mark)
	{
		var top = r.Min.Y;
		RectI Field(string label, int left, int right)
		{
			c.TextMid(Rc(left, top, left + 44, top + 28), label, c.Metrics.SmallSize, c.Th.Text, TextAlign.Start);
			return Rc(left + (left == r.Min.X ? 44 : 20), top, right, top + 28);
		}
		void Number(string label, string key, bool second, int now, int least, Action<FrameMark, int> set)
		{
			var middle = r.Min.X + 44 + (r.Dx - 44) / 2;
			var rect = second ? Field(label, middle + 6, r.Max.X) : Field(label, r.Min.X, middle);
			var text = now.ToString(CultureInfo.InvariantCulture);
			var state = GaniField(view, "mark." + key, text);
			SyncInput(c, state, text);
			c.MarkRect("gani.mark." + key, rect);
			if (TryInt(c.Input(state, rect, "", "").Text, out var typed) && c.Focused(state) && Math.Max(least, typed) != now)
				ChangeMark(animation, view, key, changed => set(changed, Math.Max(least, typed)));
		}
		var name = Field("Name", r.Min.X, r.Max.X);
		c.MarkRect("gani.mark.name", name);
		var input = GaniField(view, "mark.name", mark.Name);
		SyncInput(c, input, mark.Name);
		if (c.Input(input, name, "", "").Text.Trim() is { Length: > 0 } wanted && c.Focused(input) && wanted != mark.Name)
			ChangeMark(animation, view, "name", changed => changed.Name = wanted);
		top += MarkField;
		if (mark.Kind == FrameMarkKind.Event)
			return;
		if (!animation.SingleDir)
		{
			DropdownButton(c, "ganiMarkDirection", Field("For", r.Min.X, r.Max.X), MarkDirections[mark.Direction + 1], MarkDirections, mark.Direction + 1, chosen => ChangeMark(animation, view, "direction", changed => changed.Direction = chosen - 1));
			top += MarkField;
		}
		Number("X, Y", "x", false, mark.X, int.MinValue, (changed, value) => changed.X = value);
		Number("", "y", true, mark.Y, int.MinValue, (changed, value) => changed.Y = value);
		top += MarkField;
		if (mark.Kind == FrameMarkKind.Hit)
		{
			Number("Size", "width", false, mark.Width, 1, (changed, value) => changed.Width = value);
			Number("", "height", true, mark.Height, 1, (changed, value) => changed.Height = value);
			top += MarkField;
		}
		var all = Rc(r.Min.X, top, r.Max.X, top + 28);
		c.MarkRect("gani.markToAll", all);
		if (c.Button(Bs("gani.markToAll"), all, "Copy to All Frames", new ButtonOptions { Kind = ButtonKind.Small, Disabled = animation.Frames.Count < 2 }))
			CopyMarkToAll(animation, view, mark);
	}
}
