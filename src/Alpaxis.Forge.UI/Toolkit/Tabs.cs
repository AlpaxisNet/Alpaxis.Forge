using System;
using System.Collections.Generic;
using System.Globalization;
using Alpaxis.Forge.Geometry;
using Alpaxis.Forge.Imaging;
using Alpaxis.Forge.Theme;

namespace Alpaxis.Forge.UI.Toolkit;

/// <summary>One tab of the header.</summary>
/// <param name="Title">The title.</param>
/// <param name="Icon">The icon, or null.</param>
/// <param name="Closable">Whether the tab has a close button.</param>
/// <param name="Group">The group it is in, or null; the tabs of a group follow each other.</param>
public sealed record TabItem(string Title, PixelImage? Icon, bool Closable, TabGroup? Group = null);

/// <summary>The state the tab strip keeps between frames.</summary>
public sealed class TabBarState
{
	/// <summary>The states of the tabs.</summary>
	public List<ButtonState> Tabs { get; } = [];

	/// <summary>The states of the close buttons.</summary>
	public List<ButtonState> Close { get; } = [];

	/// <summary>The tab being dragged, or -1.</summary>
	public int DragFrom { get; set; } = -1;

	/// <summary>The horizontal pointer position while dragging.</summary>
	public int DragX { get; set; }

	/// <summary>The vertical pointer position while dragging.</summary>
	public int DragY { get; set; }

	/// <summary>Whether the drag has gone far enough to count.</summary>
	public bool DragActive { get; set; }

	/// <summary>Where in the tab the drag started.</summary>
	public int DragOffX { get; set; }

	/// <summary>The tab the drag started on.</summary>
	public int DragArea { get; set; }

	/// <summary>Where the press happened.</summary>
	public PointI PressAt { get; set; }

	/// <summary>The tab clicked with the right button in this frame, or -1.</summary>
	public int Asked { get; set; } = -1;

	/// <summary>The tab dragged away from the others and let go in this frame, or -1.</summary>
	public int Dropped { get; set; } = -1;

	/// <summary>Where that click happened.</summary>
	public PointI AskedAt { get; set; }

	/// <summary>The tab that moves in this frame, the position it gets and the group it is in then; null for none.</summary>
	public (int From, int To, TabGroup? Group)? Moved { get; set; }

	/// <summary>The group whose label was clicked in this frame, or null.</summary>
	public TabGroup? GroupClicked { get; set; }

	/// <summary>The group whose label was clicked with the right button in this frame, or null.</summary>
	public TabGroup? GroupAsked { get; set; }

	/// <summary>The group that moves in this frame, and the tab it goes in front of; that is the number of tabs for the end.</summary>
	public (TabGroup Group, int Before)? GroupMoved { get; set; }

	/// <summary>The group whose label was let go away from the tabs in this frame, or null.</summary>
	public TabGroup? GroupDropped { get; set; }

	/// <summary>The group whose label is dragged away from the tabs, or null.</summary>
	public TabGroup? GroupAway { get; internal set; }

	/// <summary>Whether a folded group tells its tabs while the pointer rests on it.</summary>
	public bool Hints { get; set; } = true;

	/// <summary>The group whose label is held, or null.</summary>
	internal TabGroup? GroupDrag { get; set; }

	/// <summary>Whether that label has been dragged far enough to count.</summary>
	internal bool GroupDragActive { get; set; }

	/// <summary>Where that label was pressed.</summary>
	internal PointI GroupPress { get; set; }

	/// <summary>The pointer position while that label is dragged.</summary>
	internal PointI GroupDragAt { get; set; }
}

public sealed partial class UiContext
{
	/// <summary>Draws the document tab strip. Returns the index of the tab clicked, -2 minus the index for a close click, or -1 for nothing; moves and what happens to groups are in the state.</summary>
	public int TabBar(TabBarState state, RectI rect, IReadOnlyList<TabItem> tabs, int active, PixelImage? cross)
	{
		Fill(rect, Th.Panel);
		Fill(RectI.From(rect.Min.X, rect.Max.Y - 1, rect.Max.X, rect.Max.Y), Th.BorderHover);
		var rects = new RectI[tabs.Count];
		var labels = new List<(TabGroup Group, RectI Label, int First, int Last, int End)>();
		var x = rect.Min.X + 4;
		for (var index = 0; index < tabs.Count; index++)
		{
			var tab = tabs[index];
			if (tab.Group is { } group && (index == 0 || tabs[index - 1].Group != group))
			{
				var last = index;
				while (last + 1 < tabs.Count && tabs[last + 1].Group == group)
					last++;
				var label = RectI.From(x, rect.Min.Y + Dp(8), x + Math.Max(Dp(18), Measure(GroupLabel(group, last - index + 1), Metrics.BodySize, Metrics.FontName, 1 << 20, TextAlign.Start).X + Dp(16)), rect.Max.Y - Dp(6));
				labels.Add((group, label, index, last, label.Max.X));
				x = label.Max.X + 3;
			}
			if (tab.Group is { Collapsed: true } && index != active && !(state.DragActive && index == state.DragFrom))
			{
				rects[index] = RectI.From(x, rect.Min.Y + 4, x, rect.Max.Y);
				continue;
			}
			var width = Measure(tab.Title, Metrics.BodySize, Metrics.FontName, 1 << 20, TextAlign.Start).X + 34;
			if (tab.Icon is not null)
				width += 24;
			if (tab.Closable)
				width += 21;
			if (width < 90)
				width = 90;
			rects[index] = RectI.From(x, rect.Min.Y + 4, x + width, rect.Max.Y);
			x += width + 2;
			if (tab.Group is not null)
				labels[^1] = labels[^1] with { End = rects[index].Max.X };
		}
		for (var index = 0; index < rects.Length; index++)
			if (!rects[index].IsEmpty)
				MarkRect("tab:" + index.ToString(CultureInfo.InvariantCulture), rects[index]);
		var action = -1;
		(state.Asked, state.Dropped, state.Moved) = (-1, -1, null);
		var turned = 0;
		var released = false;
		var moved = false;
		for (var index = 0; index < tabs.Count; index++)
		{
			var tab = tabs[index];
			while (index >= state.Tabs.Count)
				state.Tabs.Add(new ButtonState());
			var tabRect = rects[index];
			if (tabRect.IsEmpty && !(state.DragFrom >= 0 && state.DragArea == index))
				continue;
			var info = state.Tabs[index].Area.Update(Frame, tabRect, PointerCursor.Pointer);
			var at = tabRect.Min + info.Position;
			if (info.RightClick)
				(state.Asked, state.AskedAt) = (index, at);
			if (state.DragFrom < 0 && (info.Started || info.Pressed))
			{
				state.DragFrom = index;
				state.DragArea = index;
				state.DragActive = false;
				state.DragOffX = info.Position.X;
				state.DragX = at.X;
				state.DragY = at.Y;
				state.PressAt = at;
			}
			if (state.DragFrom >= 0 && state.DragArea == index)
			{
				if (info.Dragging)
				{
					moved = at.X != state.DragX || at.Y != state.DragY;
					turned = at.X - state.DragX;
					state.DragX = at.X;
					state.DragY = at.Y;
					var delta = at - state.PressAt;
					state.DragActive = state.DragActive || delta.X > 5 || delta.X < -5 || delta.Y > 5 || delta.Y < -5;
				}
				released = info.Released || !info.Pressed;
			}
			if (tabRect.IsEmpty)
				continue;
			var dragged = state.DragActive && state.DragFrom == index;
			var color = Tab(tabRect, index == active || dragged, info.Hover);
			if (index != active && !dragged)
				tabRect = RectI.From(tabRect.Min.X, tabRect.Min.Y + 3, tabRect.Max.X, tabRect.Max.Y);
			var textX = tabRect.Min.X + 17;
			var middle = tabRect.Min.Y + tabRect.Dy / 2;
			if (tab.Icon is not null)
			{
				DrawIcon(tab.Icon, RectI.From(textX, middle - 9, textX + 18, middle + 9));
				textX += 24;
			}
			var height = Measure(tab.Title, Metrics.BodySize, Metrics.FontName, 1 << 20, TextAlign.Start).Y;
			Text(RectI.From(textX, tabRect.Min.Y + (tabRect.Dy - height) / 2, tabRect.Max.X - 20, tabRect.Max.Y), tab.Title, Metrics.BodySize, color, TextAlign.Start);
			if (tab.Closable)
			{
				while (index >= state.Close.Count)
					state.Close.Add(new ButtonState());
				var closeRect = RectI.From(tabRect.Max.X - 31, middle - 9, tabRect.Max.X - 13, middle + 9);
				var closeInfo = state.Close[index].Area.Update(Frame, closeRect, PointerCursor.Pointer);
				if (closeInfo.Hover)
					Fill(closeRect, Rgba.Rgb(0xff3c3c).WithAlpha(0x2e));
				DrawIcon(cross, RectI.From(closeRect.Min.X + 4, closeRect.Min.Y + 4, closeRect.Max.X - 4, closeRect.Max.Y - 4));
				MarkRect("tab.close:" + index.ToString(CultureInfo.InvariantCulture), closeRect);
				if (closeInfo.Clicked && !state.DragActive)
					action = -2 - index;
			}
			if (info.Clicked && !state.DragActive && action == -1)
				action = index;
		}
		if (moved && state.DragActive && state.DragFrom >= 0 && state.DragFrom < tabs.Count && action == -1)
		{
			var from = state.DragFrom;
			var at = new PointI(state.DragX, state.DragY);
			state.Moved = OverLabel(labels, tabs, from, at, turned);
			for (var index = 0; index < rects.Length && state.Moved is null; index++)
			{
				var tabRect = rects[index];
				if (index == from || !at.In(tabRect))
					continue;
				var before = at.X < tabRect.Min.X + tabRect.Dx / 2;
				var to = index;
				if (before && index > from)
					to = index - 1;
				else if (!before && index < from)
					to = index + 1;
				if (to != from)
					state.Moved = (from, to, GroupAt(tabs, from, to));
				break;
			}
			state.DragFrom = state.Moved?.To ?? from;
		}
		if (released || state.DragArea >= tabs.Count)
		{
			if (state.DragActive && state.DragFrom < tabs.Count && !new PointI(state.DragX, state.DragY).In(rect.Inset(-Dp(12))))
				state.Dropped = state.DragFrom;
			state.DragFrom = -1;
			state.DragActive = false;
		}
		GroupLabels(state, rect, tabs, rects, labels);
		return action;
	}

	private static string GroupLabel(TabGroup group, int count) => group.Collapsed ? string.Create(CultureInfo.InvariantCulture, $"{group.Name} {count}").TrimStart() : group.Name;

	/// <summary>The group a tab is in after a move: that of both its neighbors, or its own while it still touches it.</summary>
	private static TabGroup? GroupAt(IReadOnlyList<TabItem> tabs, int from, int to)
	{
		TabGroup? Beside(int place) => place < 0 || place >= tabs.Count ? null : tabs[place].Group;
		var (left, right, own) = (Beside(to > from ? to : to - 1), Beside(to > from ? to + 1 : to), tabs[from].Group);
		return left is not null && left == right ? left : own is not null && (left == own || right == own) ? own : null;
	}

	/// <summary>The move of a tab dragged over the label of a group: to the right into the group, to the left out of it, and past one that is folded.</summary>
	private static (int From, int To, TabGroup? Group)? OverLabel(List<(TabGroup Group, RectI Label, int First, int Last, int End)> labels, IReadOnlyList<TabItem> tabs, int from, PointI at, int turned)
	{
		foreach (var (group, label, first, last, _) in labels)
		{
			if (!at.In(label))
				continue;
			var middle = label.Min.X + label.Dx / 2;
			if (turned > 0 && at.X > middle && from < first)
				return (from, group.Collapsed ? last : first - 1, group.Collapsed ? null : group);
			if (turned < 0 && at.X < middle && from >= first)
				return (from, first, null);
			break;
		}
		return null;
	}

	/// <summary>Draws the labels of the groups with the line under their tabs and reads the clicks and drags on them.</summary>
	private void GroupLabels(TabBarState state, RectI rect, IReadOnlyList<TabItem> tabs, RectI[] rects, List<(TabGroup Group, RectI Label, int First, int Last, int End)> labels)
	{
		(state.GroupClicked, state.GroupAsked, state.GroupMoved, state.GroupDropped) = (null, null, null, null);
		if (state.GroupDrag is { } gone && !labels.Exists(entry => entry.Group == gone))
			(state.GroupDrag, state.GroupDragActive, state.GroupAway) = (null, false, null);
		foreach (var (group, label, first, last, end) in labels)
		{
			var info = group.State.Area.Update(Frame, label, PointerCursor.Pointer);
			var at = label.Min + info.Position;
			if (info.RightClick)
				(state.GroupAsked, state.AskedAt) = (group, at);
			if (info.Started)
				(state.GroupDrag, state.GroupDragActive, state.GroupAway, state.GroupPress, state.GroupDragAt) = (group, false, null, at, at);
			if (state.GroupDrag == group)
			{
				if (info.Dragging && at != state.GroupDragAt)
				{
					var turned = at.X - state.GroupDragAt.X;
					(state.GroupDragAt, state.DragX, state.DragY) = (at, at.X, at.Y);
					state.GroupDragActive |= Math.Abs(at.X - state.GroupPress.X) > 5 || Math.Abs(at.Y - state.GroupPress.Y) > 5;
					state.GroupAway = state.GroupDragActive && !at.In(rect.Inset(-Dp(12))) ? group : null;
					if (state.GroupDragActive && state.GroupAway is null && turned != 0)
						state.GroupMoved = GroupMove(group, first, last, at.X, turned > 0);
				}
				if (info.Clicked && !state.GroupDragActive)
					state.GroupClicked = group;
				if (info.Released || !info.Pressed)
				{
					state.GroupDropped = state.GroupAway;
					(state.GroupDrag, state.GroupDragActive, state.GroupAway) = (null, false, null);
				}
			}
			var color = group.Shade;
			Fill(label, info.Hover ? color.Mix(new Rgba(255, 255, 255), 0.15f) : color);
			TextMid(label, GroupLabel(group, last - first + 1), Metrics.BodySize, 299 * color.R + 587 * color.G + 114 * color.B > 90_000 ? new Rgba(0x10, 0x10, 0x10) : new Rgba(0xff, 0xff, 0xff), TextAlign.Center);
			Fill(RectI.From(label.Min.X, rect.Max.Y - Dp(2), end, rect.Max.Y), color);
			MarkRect("tab.group:" + group.Name, label);
			if (info.Hover && group.Collapsed && state.Hints && state.GroupDrag is null)
			{
				var names = new List<string>();
				for (var index = first; index <= last; index++)
					names.Add(tabs[index].Title);
				Tooltip(string.Join('\n', names), label.Min + info.Position);
			}
		}
		(TabGroup, int)? GroupMove(TabGroup group, int first, int last, int x, bool right)
		{
			for (var index = 0; index < tabs.Count; index++)
			{
				var other = tabs[index].Group;
				if (other == group || (index >= first && index <= last))
					continue;
				var (from, to, start, stop) = (index, index, rects[index].Min.X, rects[index].Max.X);
				if (other is not null)
				{
					var block = labels.Find(entry => entry.Group == other);
					(from, to, start, stop) = (block.First, block.Last, block.Label.Min.X, block.End);
				}
				if (x < start || x >= stop)
				{
					index = to;
					continue;
				}
				var middle = start + (stop - start) / 2;
				return right && from > last && x > middle ? (group, to + 1) : !right && to < first && x < middle ? (group, from) : null;
			}
			return null;
		}
	}

	/// <summary>Paints an active tab, or a shorter inactive one, and returns the colour of its label.</summary>
	public Rgba Tab(RectI rect, bool active, bool hover)
	{
		if (active)
		{
			TabShape(rect, Th.TabActiveBg, Th.BorderHover);
			return Th.TabActiveText;
		}
		var body = RectI.From(rect.Min.X, rect.Min.Y + 3, rect.Max.X, rect.Max.Y - 1);
		TabShape(body, Th.Panel.Mix(new Rgba(0, 0, 0, 255), 0.28f), Th.BorderLight);
		if (hover)
			TabShape(body.Inset(1), Th.TabHoverBg, Th.TabHoverBg);
		return Th.TabText;
	}

	private void TabShape(RectI rect, Rgba fill, Rgba edge)
	{
		Fill(rect, edge);
		Fill(RectI.From(rect.Min.X + 1, rect.Min.Y + 1, rect.Max.X - 1, rect.Max.Y), fill);
	}
}
