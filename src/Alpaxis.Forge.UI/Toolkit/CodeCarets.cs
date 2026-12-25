using System;
using System.Collections.Generic;
using System.Linq;

namespace Alpaxis.Forge.UI.Toolkit;

public sealed partial class CodeEditorState
{
	private List<(int Anchor, int Caret)> _more = [];
	private (int Version, int Anchor, int Caret) _moreFor = (-1, 0, 0);

	private (int At, (int Version, int Anchor, int Caret) For) _shownAt = (0, (-1, 0, 0));

	/// <summary>Whether the caret is drawn as a block over a character instead of a line before it.</summary>
	public bool BlockCaret { get; set; }

	/// <summary>Whether typed text goes over the text behind the caret instead of before it.</summary>
	public bool Overwrite { get; set; }

	/// <summary>The character the caret is drawn at.</summary>
	public int CaretShown => _shownAt.For == Main ? _shownAt.At : Editor.Caret;

	/// <summary>The height of a row in the latest frame, in pixels.</summary>
	internal int RowHeight { get; set; }

	/// <summary>The height of the view in the latest frame, in pixels.</summary>
	internal int ViewHeight { get; set; }

	/// <summary>Draws the caret at another place than the end of the selection, until the selection changes.</summary>
	/// <param name="at">The character.</param>
	public void ShowCaretAt(int at) => _shownAt = (Math.Clamp(at, 0, Editor.Text.Length), Main);

	/// <summary>Moves the view to the caret in the next frame, when it is out of it.</summary>
	public void FollowCaret() => Followed = (-1, -1);

	/// <summary>The row a character is in.</summary>
	/// <param name="index">The character.</param>
	/// <returns>The row, as of the latest frame.</returns>
	internal int RowOf(int index)
	{
		var line = Editor.LineOf(index);
		var column = index - Editor.LineStarts[line];
		var row = line < LineFirstRow.Count ? LineFirstRow[line] : Math.Max(0, Rows.Count - 1);
		while (row + 1 < Rows.Count && Rows[row + 1].Line == line && column >= Rows[row].To)
			row++;
		return row;
	}

	private (int Version, int Anchor, int Caret) Main => (Editor.Version, Editor.Anchor, Editor.Caret);

	/// <summary>The carets besides the one of the text itself; they are gone as soon as that one is moved alone.</summary>
	public IReadOnlyList<(int Anchor, int Caret)> More => _more.Count > 0 && _moreFor == Main ? _more : [];

	/// <summary>Every caret, the one of the text itself first.</summary>
	public IReadOnlyList<(int Anchor, int Caret)> Carets => [(Editor.Anchor, Editor.Caret), .. More];

	/// <summary>Sets the carets; those that touch one before them are left out.</summary>
	/// <param name="all">Where each starts and stands; the first is the one the view follows.</param>
	public void SetCarets(IReadOnlyList<(int Anchor, int Caret)> all)
	{
		ArgumentNullException.ThrowIfNull(all);
		if (all.Count == 0)
			return;
		_shownAt = (0, (-1, 0, 0));
		Editor.Select(all[0].Anchor, all[0].Caret);
		var kept = new List<(int Anchor, int Caret)> { (Editor.Anchor, Editor.Caret) };
		var last = (Start: -1, End: -1, Main: false);
		foreach (var (anchor, caret, main) in all.Select((at, index) => (Math.Clamp(at.Anchor, 0, Editor.Text.Length), Math.Clamp(at.Caret, 0, Editor.Text.Length), index == 0)).OrderBy(at => Math.Min(at.Item1, at.Item2)).ThenBy(at => Math.Max(at.Item1, at.Item2)))
		{
			var (start, end) = (Math.Min(anchor, caret), Math.Max(anchor, caret));
			if (start < last.End || start == last.Start || (start == last.End && (start == end || last.Start == last.End)))
			{
				if (!main)
					continue;
				if (!last.Main && kept.Count > 1)
					kept.RemoveAt(kept.Count - 1);
			}
			if (!main)
				kept.Add((anchor, caret));
			last = (start, end, main);
		}
		_more = [.. kept.Skip(1)];
		_moreFor = Main;
	}

	/// <summary>Adds a caret the view goes to, or takes it away when there is one already.</summary>
	/// <param name="at">Where.</param>
	public void ToggleCaret(int at)
	{
		var carets = Carets;
		var rest = carets.Where(caret => caret.Caret != at || caret.Anchor != at).ToList();
		SetCarets(rest.Count < carets.Count && rest.Count > 0 ? rest : [(at, at), .. carets]);
	}

	/// <summary>Does something at every caret, from the last to the first, as one undo step.</summary>
	/// <param name="act">What is done at the caret of the text; it gets the number of the caret, counted from the start of the text.</param>
	internal void AtCarets(Action<int> act)
	{
		if (More.Count == 0)
		{
			act(0);
			return;
		}
		var all = Carets.Select((caret, index) => (caret.Anchor, caret.Caret, Main: index == 0)).OrderByDescending(caret => Math.Min(caret.Anchor, caret.Caret)).ToList();
		Editor.Group(() =>
		{
			for (var index = 0; index < all.Count; index++)
			{
				var length = Editor.Text.Length;
				Editor.Select(all[index].Anchor, all[index].Caret);
				act(all.Count - 1 - index);
				all[index] = all[index] with { Anchor = Editor.Anchor, Caret = Editor.Caret };
				var delta = Editor.Text.Length - length;
				if (delta == 0)
					continue;
				var (first, last) = (Math.Min(Editor.Anchor, Editor.Caret), Math.Max(Editor.Anchor, Editor.Caret));
				for (var later = 0; later < index; later++)
					all[later] = all[later] with { Anchor = Math.Max(all[later].Anchor + delta, last), Caret = Math.Max(all[later].Caret + delta, last) };
				for (var earlier = index + 1; earlier < all.Count; earlier++)
					all[earlier] = all[earlier] with { Anchor = Math.Min(all[earlier].Anchor, first), Caret = Math.Min(all[earlier].Caret, first) };
			}
		});
		SetCarets([.. all.OrderByDescending(caret => caret.Main).Select(caret => (caret.Anchor, caret.Caret))]);
	}
}
