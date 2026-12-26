using System;
using System.Collections.Generic;
using System.Linq;
using Alpaxis.Forge.Geometry;
using Alpaxis.Forge.UI.Toolkit;

namespace Alpaxis.Forge.UI.App;

public sealed partial class ForgeEditor
{
	/// <summary>Does what the keys say while the explorer has them; text that is typed goes to its search.</summary>
	private void HandleExplorerKeys(UiContext c, List<(ExplorerNode Node, int Depth)> rows, RectI view, int height)
	{
		if (AnyDialogOpen())
			return;
		foreach (var key in c.Frame.Keys.TakeKeys(Tree))
			if (!key.Pressed || !ExplorerKey(c, key, rows, view, height))
				HandlePlayKey(key);
		SearchTyped(c, Tree, Tree.Filter);
	}

	/// <summary>Puts text typed while a list has the keys into its search field, which gets them then.</summary>
	private static void SearchTyped(UiContext c, object list, InputState field)
	{
		var typed = string.Concat(string.Concat(c.Frame.Keys.TakeTyped(list)).Where(letter => !char.IsControl(letter))).Trim();
		if (typed == "")
			return;
		field.SetText(typed);
		field.Editor.SetCaret(typed.Length, false);
		c.Frame.Focus(field);
		c.Invalidate();
	}

	/// <summary>Whether Enter or the arrow down was pressed in a search field, which leads to the first row that was found.</summary>
	private static bool LeavesSearch(InputState field)
	{
		var leaves = field.Submitted || field.Arrow > 0;
		(field.Submitted, field.Arrow) = (false, 0);
		return leaves;
	}

	/// <summary>Whether a list has nothing to do with a key, so that the editor may have it.</summary>
	private static bool IsForEditor(KeyEventData key) => (key.Modifiers & (KeyModifiers.Ctrl | KeyModifiers.Alt)) != 0 || (key.Name.Length > 1 && key.Name[0] == 'F' && char.IsAsciiDigit(key.Name[1]));

	private bool ExplorerKey(UiContext c, KeyEventData key, List<(ExplorerNode Node, int Depth)> rows, RectI view, int height)
	{
		var at = rows.FindIndex(row => row.Node == Tree.Cursor);
		var node = at < 0 ? null : rows[at].Node;
		var chosen = node is not null && Tree.Marked.Contains(node) ? node : Tree.Marked.FirstOrDefault(marked => rows.Exists(row => row.Node == marked));
		if ((key.Modifiers & (KeyModifiers.Ctrl | KeyModifiers.Alt)) == KeyModifiers.Ctrl)
			return chosen is not null && key.Name switch
			{
				"C" => RunMenuItem(c, chosen, "Copy"),
				"X" => RunMenuItem(c, chosen, "Cut"),
				"V" => RunMenuItem(c, chosen, "Paste"),
				"A" => MarkFilesBeside(chosen, rows),
				_ => false,
			};
		var page = Math.Max(1, view.Dy / height - 1);
		int? to = key.Name switch
		{
			KeyNames.UpArrow => at - 1,
			KeyNames.DownArrow => at + 1,
			KeyNames.PageUp => at - page,
			KeyNames.PageDown => at + page,
			KeyNames.Home => 0,
			KeyNames.End => rows.Count - 1,
			KeyNames.RightArrow when node is { HasChildren: true, Open: true } => at + 1,
			KeyNames.DeleteBackward or KeyNames.LeftArrow when at >= 0 && (key.Name != KeyNames.LeftArrow || node is not { HasChildren: true, Open: true }) => rows.FindLastIndex(at, row => row.Depth < rows[at].Depth),
			_ => null,
		};
		if (to is { } row)
		{
			if (rows.Count > 0 && (row >= 0 || key.Name is not (KeyNames.DeleteBackward or KeyNames.LeftArrow)))
				GoToRow(rows, Clamp(row, 0, rows.Count - 1), (key.Modifiers & KeyModifiers.Shift) != 0, view, height);
			c.Invalidate();
			return true;
		}
		switch (key.Name)
		{
			case KeyNames.LeftArrow or KeyNames.RightArrow when node is { HasChildren: true }:
				ToggleNode(node);
				break;
			case KeyNames.Return or KeyNames.Enter when chosen is { HasChildren: true }:
				ToggleNode(chosen);
				break;
			case KeyNames.Return or KeyNames.Enter when chosen is not null:
				c.Frame.Focus(this);
				if (chosen.Act is { } act)
					act();
				else
					(chosen.Kind == NodeKind.File ? FilesWith(chosen) : [chosen]).ForEach(OpenNode);
				break;
			case KeyNames.DeleteForward when chosen is not null:
				RunMenuItem(c, chosen, "Delete");
				break;
			case "F2" when chosen is not null:
				RunMenuItem(c, chosen, "Rename");
				break;
			case "F5":
				ReloadAround(chosen);
				break;
			case KeyNames.Escape when Tree.Filter.Text != "":
				Tree.Filter.SetText("");
				break;
			case KeyNames.Escape:
				c.Frame.Focus(this);
				break;
			default:
				return !IsForEditor(key);
		}
		c.Invalidate();
		return true;
	}

	/// <summary>Marks a row, or all from the one that was clicked, and scrolls to it.</summary>
	private void GoToRow(List<(ExplorerNode Node, int Depth)> rows, int row, bool range, RectI view, int height)
	{
		MarkNode(rows[row].Node, false, range, rows);
		Tree.Scroll.Offset = Math.Max(Math.Min(Tree.Scroll.Offset, row * height), (row + 1) * height - view.Dy);
	}

	private bool MarkFilesBeside(ExplorerNode node, List<(ExplorerNode Node, int Depth)> rows)
	{
		if (node.Kind != NodeKind.File)
			return false;
		Tree.Marked.UnionWith(rows.Select(row => row.Node).Where(other => other.Kind == NodeKind.File && other.Parent == node.Parent));
		Host.RequestFrame();
		return true;
	}

	/// <summary>Lists the folder again that a file is in or that is marked itself.</summary>
	private void ReloadAround(ExplorerNode? node)
	{
		while (node is { Kind: not NodeKind.Folder })
			node = node.Parent;
		if (node is null)
		{
			RefreshExplorer();
			return;
		}
		node.Open = true;
		LoadNode(node);
	}

	/// <summary>Does what the first entry of the menu of a row does that starts with a word; false when there is none.</summary>
	private bool RunMenuItem(UiContext c, ExplorerNode node, string word)
	{
		FillExplorerMenu(node);
		return RunItem(c, word);
	}

	private bool RunItem(UiContext c, string word)
	{
		if (_explorerItems.Find(item => item.Run is not null && item.Label.StartsWith(word, StringComparison.Ordinal) && (item.Label.Length == word.Length || item.Label[word.Length] is ' ' or '.')).Run is not { } run)
			return false;
		run();
		TakeCopied(c);
		c.Invalidate();
		return true;
	}
}
