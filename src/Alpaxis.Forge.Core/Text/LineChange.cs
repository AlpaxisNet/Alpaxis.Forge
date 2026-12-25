using System;
using System.Collections.Generic;

namespace Alpaxis.Forge.Text;

/// <summary>A row of two texts side by side.</summary>
/// <param name="Before">The number of the line in the older text, counted from 0; -1 when it has none there.</param>
/// <param name="After">The number of the line in the newer text, counted from 0; -1 when it has none there.</param>
/// <param name="Same">Whether both lines are the same.</param>
public readonly record struct LineChange(int Before, int After, bool Same)
{
	private const long MostCells = 16_000_000;

	/// <summary>Puts two texts side by side.</summary>
	/// <param name="before">The lines of the older text.</param>
	/// <param name="after">The lines of the newer text.</param>
	/// <returns>The rows from top to bottom; changed lines stand beside each other.</returns>
	public static List<LineChange> Compare(IReadOnlyList<string> before, IReadOnlyList<string> after)
	{
		var rows = new List<LineChange>();
		var (start, oldEnd, newEnd) = (0, before.Count, after.Count);
		while (start < oldEnd && start < newEnd && before[start] == after[start])
			rows.Add(new LineChange(start, start++, true));
		while (oldEnd > start && newEnd > start && before[oldEnd - 1] == after[newEnd - 1])
			(oldEnd, newEnd) = (oldEnd - 1, newEnd - 1);
		var (height, width) = (oldEnd - start, newEnd - start);
		var common = (long)(height + 1) * (width + 1) <= MostCells ? new int[height + 1, width + 1] : null;
		for (var row = height - 1; common is not null && row >= 0; row--)
			for (var column = width - 1; column >= 0; column--)
				common[row, column] = before[start + row] == after[start + column] ? common[row + 1, column + 1] + 1 : Math.Max(common[row + 1, column], common[row, column + 1]);
		var (x, y, oldFrom, newFrom) = (0, 0, 0, 0);
		void Changed()
		{
			for (var index = 0; index < Math.Max(y - oldFrom, x - newFrom); index++)
				rows.Add(new LineChange(oldFrom + index < y ? start + oldFrom + index : -1, newFrom + index < x ? start + newFrom + index : -1, false));
		}
		while (common is not null && y < height && x < width)
		{
			if (before[start + y] == after[start + x])
			{
				Changed();
				rows.Add(new LineChange(start + y++, start + x++, true));
				(oldFrom, newFrom) = (y, x);
			}
			else if (common[y + 1, x] >= common[y, x + 1])
				y++;
			else
				x++;
		}
		(y, x) = (height, width);
		Changed();
		for (var index = 0; index < before.Count - oldEnd; index++)
			rows.Add(new LineChange(oldEnd + index, newEnd + index, true));
		return rows;
	}
}
