using System;
using System.Collections.Generic;
using System.Linq;
using Alpaxis.Forge.Geometry;
using Alpaxis.Forge.Imaging;
using Alpaxis.Forge.Theme;
using Alpaxis.Forge.UI.Toolkit;

namespace Alpaxis.Forge.UI.App;

public sealed partial class ForgeEditor
{
	private static readonly PixelImage[] GroupSwatches = [.. TabGroup.Colors.Select(entry => Swatch(entry.Color))];

	private static PixelImage Swatch(Rgba color) => new(12, 12, [.. Enumerable.Range(0, 144).SelectMany(_ => new[] { color.R, color.G, color.B, byte.MaxValue })], false);

	private static PixelImage SwatchOf(TabGroup group) => group.Own is { } own ? Swatch(own) : GroupSwatches[group.Color];

	private List<TabGroup> GroupsHere() => [.. Docs.Where(doc => doc.View == _view).Select(doc => doc.Group).OfType<TabGroup>().Distinct()];

	private List<Doc> TabsOf(TabGroup group) => Docs.FindAll(doc => doc.Group == group && doc.View == _view);

	/// <summary>Puts the documents in another order; the active one stays active.</summary>
	private void OrderDocs(List<Doc> order)
	{
		var active = Active >= 0 && Active < Docs.Count ? Docs[Active] : null;
		for (var index = 0; index < order.Count; index++)
			Docs[index] = order[index];
		if (active is not null)
			Active = Docs.IndexOf(active);
	}

	/// <summary>Brings the tabs of each group in this window together when others came between them.</summary>
	private void GatherGroups()
	{
		if (!Docs.Exists(doc => doc.Group is not null))
			return;
		var own = Docs.FindAll(doc => doc.View == _view);
		var gathered = own.GroupBy(doc => (object?)doc.Group ?? doc).SelectMany(group => group).ToList();
		if (gathered.SequenceEqual(own))
			return;
		var next = 0;
		OrderDocs(Docs.ConvertAll(doc => doc.View == _view ? gathered[next++] : doc));
	}

	/// <summary>Does what was asked with the labels of the groups; true when the tabs changed their places.</summary>
	private bool UseGroupLabels(UiContext c, List<int> shown)
	{
		if (_tabBar.GroupClicked is { } clicked)
		{
			clicked.Collapsed = !clicked.Collapsed;
			c.Invalidate();
		}
		if (_tabBar.GroupAsked is { } asked)
			OpenGroupMenu(c, asked, _tabBar.AskedAt);
		if (_tabBar.GroupDropped is { } dropped)
		{
			DropGroup(c, dropped);
			c.Invalidate();
			return true;
		}
		if (_tabBar.GroupMoved is not { } moved)
			return false;
		var before = moved.Before < shown.Count ? Docs[shown[moved.Before]] : null;
		var members = TabsOf(moved.Group);
		var order = Docs.FindAll(doc => !members.Contains(doc));
		order.InsertRange(before is null ? order.Count : order.IndexOf(before), members);
		OrderDocs(order);
		c.Invalidate();
		return true;
	}

	private void AddGroupChoices(Doc doc)
	{
		AddItem("New Group...", () => AskGroup("New Group", GroupNameFor(doc), name =>
		{
			var used = GroupsHere().FindAll(group => group.Own is null).ConvertAll(group => group.Color);
			LeaveGroup(doc);
			doc.Group = new TabGroup { Name = name, Color = Enumerable.Range(0, TabGroup.Colors.Count).MinBy(color => used.Count(taken => taken == color)) };
		}));
		foreach (var group in GroupsHere().Where(group => group != doc.Group))
			AddPictured("Add to " + (group.Name == "" ? (group.Own is null ? TabGroup.Colors[group.Color].Name : "Custom") + " Group" : "\"" + group.Name + "\""), SwatchOf(group), () =>
			{
				LeaveGroup(doc);
				if (TabsOf(group) is { Count: > 0 } members)
					MoveBehind(doc, members[^1]);
				doc.Group = group;
			});
		if (doc.Group is not null)
			AddItem("Remove from Group", () => LeaveGroup(doc));
	}

	/// <summary>The part of a name before its first slash, which scripts that belong together share.</summary>
	private static string GroupNameFor(Doc doc) => doc.Title.IndexOf('/', StringComparison.Ordinal) is > 0 and var cut ? doc.Title[..cut].TrimStart('*') : "";

	private void MoveBehind(Doc doc, Doc other)
	{
		var (from, to) = (Docs.IndexOf(doc), Docs.IndexOf(other));
		MoveDoc(from, from < to ? to : to + 1);
	}

	/// <summary>Takes a tab out of its group and puts it behind the group.</summary>
	private void LeaveGroup(Doc doc)
	{
		if (doc.Group is not { } group)
			return;
		if (TabsOf(group)[^1] is var last && last != doc)
			MoveBehind(doc, last);
		doc.Group = null;
	}

	private void AskGroup(string title, string name, Action<string> done) => AskText(title, title == "New Group" ? "Create" : "Rename", [("Name", name)], texts =>
	{
		done(texts[0].Trim());
		return "";
	});

	private void OpenGroupMenu(UiContext c, TabGroup group, PointI at)
	{
		_explorerItems.Clear();
		var members = TabsOf(group);
		if (group.Collapsed)
			foreach (var doc in members)
				AddPictured(TabTitle(doc), DocIcon(doc), () => Active = Docs.IndexOf(doc));
		AddLine();
		AddItem(group.Collapsed ? "Show Tabs" : "Hide Tabs", () => group.Collapsed = !group.Collapsed);
		AddItem("Rename Group...", () => AskGroup("Rename Group", group.Name, name => group.Name = name));
		AddItem("Color...", () => OpenGroupColors(c, group, at));
		if (Host.CanOpenWindows && !(_view is not null && members.Count == TabbedDocs().Count))
			AddItem("Move to New Window", () => OpenWindowFor(members[0], WindowPlace + new PointI(c.Dp(60), c.Dp(60)), new PointI(Math.Min(_winW, c.Dp(1100)), Math.Min(_winH, c.Dp(750))), group: group));
		if (_view is not null)
			AddItem("Move to Main Window", () =>
			{
				GiveGroup(group, null);
				ShowWindowOf(null);
			});
		AddLine();
		AddItem("Ungroup", () => members.ForEach(doc => doc.Group = null));
		AddItem("Close Group", () => CloseDocs(members));
		ShowItems(c, at);
	}

	private void OpenGroupColors(UiContext c, TabGroup group, PointI at)
	{
		_explorerItems.Clear();
		for (var index = 0; index < TabGroup.Colors.Count; index++)
		{
			var color = index;
			AddPictured(TabGroup.Colors[color].Name, GroupSwatches[color], () => (group.Color, group.Own) = (color, null));
		}
		AddPictured("Custom...", SwatchOf(group), () => OpenColorDialog("Color of the Group", group.Shade, picked => group.Own = picked));
		ShowItems(c, at);
	}
}
