using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Alpaxis.Forge.Geometry;
using Alpaxis.Forge.Levels;
using Alpaxis.Forge.Text;
using Alpaxis.Forge.UI.Toolkit;

namespace Alpaxis.Forge.UI.App;

/// <summary>Something in a level that does not work in the game.</summary>
/// <param name="Severity">How bad it is: "error", "warning" or "info".</param>
/// <param name="Kind">What it is about, such as "link".</param>
/// <param name="Level">The file it is in; on a map one of its levels.</param>
/// <param name="X">The tile in that file, horizontally.</param>
/// <param name="Y">The tile in that file, vertically.</param>
/// <param name="MapX">The tile in the whole document, horizontally.</param>
/// <param name="MapY">The tile in the whole document, vertically.</param>
/// <param name="Text">What is wrong.</param>
/// <param name="Fix">What an agent can do about it.</param>
internal sealed record LevelProblem(string Severity, string Kind, string Level, double X, double Y, double MapX, double MapY, string Text, string Fix);

public sealed partial class ForgeEditor
{
	private sealed class CheckView
	{
		public required Doc Doc { get; init; }
		public List<LevelProblem>? Problems { get; set; }
		public LevelProblem? Chosen { get; set; }
		public ScrollState Scroll { get; } = new();
	}

	/// <summary>Opens the list of what does not work in a level; a click on a line shows the place.</summary>
	private void OpenChecks(Doc doc)
	{
		var view = new CheckView { Doc = doc };
		_floats.RemoveAll(window => window.Kind == "checks" && window.Doc == doc);
		OpenFloat(new FloatWindow { Kind = "checks", Id = "checks:" + NameOf(doc), Server = "", Doc = doc, Title = () => "Checks: " + NameOf(doc), Size = new PointI(440, 300), Least = new PointI(280, 150), Draw = (c, r) => DrawChecks(c, r, view) });
		RunChecks(view);
	}

	private void RunChecks(CheckView view) => Fire(async () =>
	{
		(view.Problems, view.Chosen) = (null, null);
		(view.Problems, _) = await FindProblems(view.Doc).ConfigureAwait(true);
		Host.RequestFrame();
	});

	private void DrawChecks(UiContext c, RectI r, CheckView view)
	{
		var problems = view.Problems ?? [];
		var foot = RectI.From(r.Min.X + c.Dp(8), r.Max.Y - c.Dp(29), r.Max.X - c.Dp(8), r.Max.Y - c.Dp(5));
		var again = RectI.From(foot.Max.X - c.Dp(92), foot.Min.Y, foot.Max.X, foot.Max.Y);
		c.MarkRect("checks.again", again);
		if (c.Button(Bs("checks.again"), again, "Check Again", new ButtonOptions { Kind = ButtonKind.Small, Disabled = view.Problems is null }))
			RunChecks(view);
		string Count(string severity, string one, string several) => problems.Count(problem => problem.Severity == severity) is var count && count == 1 ? "1 " + one : count.ToString(CultureInfo.InvariantCulture) + " " + several;
		OneLine(c, RectI.From(foot.Min.X, foot.Min.Y, again.Min.X - c.Dp(6), foot.Max.Y), view.Problems is null ? "Checking..." : problems.Count == 0 ? "Nothing found" : Count("error", "error", "errors") + ", " + Count("warning", "warning", "warnings"), c.Metrics.SmallSize, c.Th.TextDim);
		var list = RectI.From(r.Min.X, r.Min.Y, r.Max.X, foot.Min.Y - c.Dp(5));
		var turned = Area("checks.scroll").UpdateScroll(c.Frame, list);
		var width = list.Dx - c.Dp(24) - c.BarWidth;
		var map = view.Doc.Level?.GMap is not null;
		var total = 0;
		c.WithClip(list, () =>
		{
			for (var index = 0; index < problems.Count; index++)
			{
				var problem = problems[index];
				var place = (map ? problem.Level + "  " : "") + GoNumber.FormatPlain(Math.Floor(problem.X)) + ", " + GoNumber.FormatPlain(Math.Floor(problem.Y));
				var text = c.Measure(problem.Text, c.Metrics.BodySize, c.Metrics.FontName, width, TextAlign.Start).Y;
				var row = RectI.From(list.Min.X, list.Min.Y + total - view.Scroll.Offset, list.Max.X, list.Min.Y + total - view.Scroll.Offset + text + c.Dp(24));
				total += row.Dy;
				var seen = row.Intersect(list);
				if (seen.Dy <= 0)
					continue;
				c.MarkRect("check:" + index.ToString(CultureInfo.InvariantCulture), seen);
				var info = Area("check:" + index.ToString(CultureInfo.InvariantCulture)).Update(c.Frame, seen, PointerCursor.Pointer);
				if (view.Chosen == problem || info.Hover)
					c.Fill(row, view.Chosen == problem ? c.Th.SelectionBg : c.Th.PanelRaised);
				c.Fill(RectI.From(row.Min.X, row.Min.Y + 1, row.Min.X + c.Dp(3), row.Max.Y - 1), problem.Severity switch { "error" => c.Th.Error, "warning" => Warning, _ => c.Th.TextDim });
				c.Text(RectI.From(row.Min.X + c.Dp(12), row.Min.Y + c.Dp(4), row.Min.X + c.Dp(12) + width, row.Min.Y + c.Dp(6) + text), problem.Text, c.Metrics.BodySize, c.Th.Text, TextAlign.Start);
				OneLine(c, RectI.From(row.Min.X + c.Dp(12), row.Max.Y - c.Dp(18), row.Max.X - c.Dp(12), row.Max.Y - c.Dp(3)), place, c.Metrics.SmallSize, c.Th.TextDim);
				if (info.Clicked)
					ShowProblem(view, problem);
			}
		});
		view.Scroll.Offset = Clamp(view.Scroll.Offset + turned, 0, Math.Max(0, total - list.Dy));
		ScrollBar(c, "checks.bar", list, view.Scroll, total);
	}

	/// <summary>Moves the level so that the place of a problem is in the middle and selects the object there.</summary>
	private void ShowProblem(CheckView view, LevelProblem problem)
	{
		if (view.Doc.Level is not { } level || Docs.IndexOf(view.Doc) is not (>= 0 and var index))
			return;
		(view.Chosen, Active) = (problem, index);
		int Middle(double tile, int size, int room) => room / 2 - (int)((tile + 0.5) * size * level.Scale);
		(level.PanX, level.PanY) = (Middle(problem.MapX, Level.TileWidth, CanvasRect.Dx), Middle(problem.MapY, Level.TileHeight, CanvasRect.Dy));
		ResetLevelSelection();
		if (level.Level.Objects.FindIndex(item => item.X.Equals(problem.MapX) && item.Y.Equals(problem.MapY)) is >= 0 and var at)
		{
			SelectedObject = at;
			SelectedObjects.Add(at);
		}
		Host.RequestFrame();
	}
}
