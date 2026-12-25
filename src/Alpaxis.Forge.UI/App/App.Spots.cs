using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using Alpaxis.Forge.Editing;
using Alpaxis.Forge.Formats;
using Alpaxis.Forge.Geometry;
using Alpaxis.Forge.Levels;
using Alpaxis.Forge.Text;
using Alpaxis.Forge.Theme;
using Alpaxis.Forge.UI.Toolkit;

namespace Alpaxis.Forge.UI.App;

/// <summary>Named spots, notes, and the one gate for everything that only the Alpaxis formats can hold.</summary>
public sealed partial class ForgeEditor
{
	private const int BadgeSize = 16;
	private static readonly Rgba Warning = new(0xff, 0x8c, 0x42);
	private readonly Dictionary<string, IReadOnlyList<LevelObject>?> _targetSpots = new(StringComparer.OrdinalIgnoreCase);
	private Doc? _targetSpotsFor;

	/// <summary>Whether a placement button makes something that no level of the document can hold.</summary>
	private static bool NeedsOwn(LevelDocument level, string id) => id is "placeSpot" or "placeNote" or "placeArea" && !level.AnyOwn;

	/// <summary>Says that a field needs an Alpaxis format and offers the conversion beside it.</summary>
	private void DrawNeedsOwn(UiContext c, string id, RectI r, string extension)
	{
		var button = RectI.From(r.Max.X - c.Dp(66), r.Min.Y, r.Max.X, r.Max.Y);
		c.MarkRect(id, r);
		c.TextMid(RectI.From(r.Min.X, r.Min.Y, button.Min.X - c.Dp(6), r.Max.Y), "Needs " + extension, c.Metrics.SmallSize, c.Th.TextDim, TextAlign.Start);
		c.MarkRect(id + ".convert", button);
		if (!c.Button(Bs(id + "Convert"), button, "Convert", new ButtonOptions { Kind = ButtonKind.Small }))
			return;
		ShowObject = false;
		if (ActiveLevel() is { GMap.Own: true, Path: not "" } map)
			ConvertFile(map.Path);
		else
			ConvertActive();
	}

	/// <summary>Asks before a file is written in a format that leaves things out.</summary>
	/// <param name="name">The name of the file.</param>
	/// <param name="lost">What is left out.</param>
	/// <param name="yes">Writes the file.</param>
	/// <param name="no">Called when the file is not written.</param>
	private void AskAboutLoss(string name, IReadOnlyList<string> lost, Action yes, Action? no = null) => AskConfirm($"{GoPath.Base(name)}: this format cannot hold {string.Join(", ", lost)}. They are left out of the file. Save anyway?", false, yes, no);

	/// <summary>Asks the same and waits for the answer.</summary>
	private Task<bool> KeepSavingAsync(string name, IReadOnlyList<string> lost)
	{
		if (lost.Count == 0)
			return Task.FromResult(true);
		var answer = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
		AskAboutLoss(name, lost, () => answer.TrySetResult(true), () => answer.TrySetResult(false));
		Host.RequestFrame();
		return answer.Task;
	}

	/// <summary>The spots of the level a link leads to, placed as in that level; null while they are not known.</summary>
	private IReadOnlyList<LevelObject>? SpotsOf(Doc from, string target)
	{
		target = target.Trim();
		if (target == "" || from.Level is not { } origin)
			return null;
		bool Is(string file) => GoPath.Base(file).TrimStart('*').Equals(target, StringComparison.OrdinalIgnoreCase);
		foreach (var level in Docs.Where(doc => doc.Level is not null && ServerNameOf(doc) == ServerNameOf(from)).Select(doc => doc.Level!))
		{
			if (level.GMap is null && Is(level.Path == "" ? level.Name : level.Path))
				return level.Level.Own ? Spots(level.Level.Objects) : [];
			if (level.Members.Find(member => member.Level is not null && Is(member.File())) is not { } cell)
				continue;
			var (left, top) = (cell.X * LevelDocument.MemberSize, cell.Y * LevelDocument.MemberSize);
			if (!cell.Level!.Own)
				return [];
			var spots = Spots(level.ObjectsBeside(left, top)).ConvertAll(spot => spot.Clone());
			spots.ForEach(spot => (spot.X, spot.Y) = (spot.X - left, spot.Y - top));
			return spots;
		}
		if (origin.Path == "")
			return null;
		var path = GoPath.Join(GoPath.Dir(origin.Path), target);
		if (!_targetSpots.TryAdd(path, null))
			return _targetSpots[path];
		Fire(async () =>
		{
			var data = await Storage.ReadAsync(path).ConfigureAwait(true);
			if (data is null && !OnServer(from) && Assets.TryFindWorkspaceFile(target, out var found))
				data = await Storage.ReadAsync(found).ConfigureAwait(true);
			if (data is null)
				return;
			try
			{
				var level = LevelFormat.Decode(data, target);
				_targetSpots[path] = level.Own ? Spots(level.Objects) : [];
				Host.RequestFrame();
			}
			catch (LevelFormatException failure)
			{
				_status = failure.Message;
			}
		});
		return null;
	}

	private static List<LevelObject> Spots(IEnumerable<LevelObject> objects) => [.. objects.Where(item => item.Type == LevelObjectKind.Spot)];

	/// <summary>Says that the spot a link names is not in the level it leads to; empty when it is, or when that level is not known.</summary>
	private string MissingSpot(Doc from, LevelObject link) => link.Spot == "" || SpotsOf(from, link.NextLevel) is not { } spots || LevelSpots.Find(spots, link.Spot) is not null ? "" : $"{link.NextLevel} has no spot {link.Spot}: X and Y count";

	/// <summary>Marks the links whose spot is gone.</summary>
	private void DrawSpotWarnings(UiContext c, LevelDocument level, RectI canvas, PointI pointer)
	{
		if (Active < 0 || Active >= Docs.Count || Docs[Active].Level != level || !level.ShowLinks)
			return;
		if (_targetSpotsFor != Docs[Active])
		{
			_targetSpotsFor = Docs[Active];
			_targetSpots.Clear();
		}
		foreach (var link in level.Level.Objects.Where(item => item is { Type: LevelObjectKind.Link, Spot: not "" }))
		{
			if (MissingSpot(Docs[Active], link) is not { Length: > 0 } problem)
				continue;
			var area = ObjectScreenRect(level, link, canvas, level.Scale);
			var badge = RectI.From(area.Max.X - BadgeSize / 2, area.Min.Y - BadgeSize / 2, area.Max.X + BadgeSize / 2, area.Min.Y + BadgeSize / 2);
			if (!badge.Overlaps(canvas))
				continue;
			c.MarkRect("spot.missing", badge);
			c.Stroke(area, 2, Warning);
			c.DrawIcon(Icon("exclamation-circle", Warning), badge);
			if (pointer.In(area) || pointer.In(badge))
				c.Tooltip(problem, pointer);
		}
	}

	/// <summary>Draws the row of the link window with the spot the player arrives at.</summary>
	private int DrawLinkSpot(UiContext c, LevelDocument level, LevelObject item, RectI row, Rgba ink)
	{
		var labelW = c.Measure("At spot", 12, "chevyray", 1 << 20, TextAlign.Start).X;
		var own = level.OwnAt(item.X, item.Y);
		c.TextMid(RectI.From(row.Min.X, row.Min.Y, row.Min.X + labelW, row.Max.Y), "At spot", 12, own ? ink : c.Th.TextDim, TextAlign.Start);
		var field = RectI.From(row.Min.X + labelW + 8, row.Min.Y + c.Dp(4), row.Max.X, row.Max.Y - c.Dp(4));
		if (!own)
		{
			DrawNeedsOwn(c, "object.needsOwn", field, ApxFormat.Extension);
			return 0;
		}
		var spots = SpotsOf(Docs[Active], item.NextLevel);
		var names = (spots ?? []).Select(spot => spot.Spot).ToList();
		var pick = RectI.From(field.Max.X - c.Dp(22), field.Min.Y, field.Max.X, field.Max.Y);
		var input = RectI.From(field.Min.X, field.Min.Y, pick.Min.X, field.Max.Y);
		c.MarkRect("object.field.at", input);
		if (!_objInputs.TryGetValue("at", out var state))
			_objInputs["at"] = state = new InputState();
		item.Spot = c.Input(state, input, item.Spot, "none: Next X and Next Y count").Text.Trim();
		c.Stroke(input, 1, new Rgba(0x55, 0x55, 0x55));
		DropdownButton(c, "objSpot", pick, "", ["(none)", .. names], names.IndexOf(item.Spot) + 1, index =>
		{
			var chosen = index == 0 ? null : LevelSpots.Find(spots ?? [], names[index - 1]);
			item.Spot = chosen?.Spot ?? "";
			if (chosen is not null)
				(item.NextX, item.NextY) = (GoNumber.FormatPlain(chosen.X), GoNumber.FormatPlain(chosen.Y));
			_objInputs = [];
		});
		if (DropdownId == "objSpot")
			_dropdownPos = RectI.From(input.Min.X, _dropdownPos.Min.Y, pick.Max.X, _dropdownPos.Max.Y);
		if (MissingSpot(Docs[Active], item) is not { Length: > 0 } problem)
			return 0;
		var note = RectI.From(row.Min.X, row.Max.Y, row.Max.X, row.Max.Y + c.Dp(20));
		c.MarkRect("object.missingSpot", note);
		OneLine(c, note, problem, c.Metrics.SmallSize, Warning);
		return note.Dy;
	}

	/// <summary>Says what is wrong with a name typed for a spot, an area or an NPC; empty when nothing is.</summary>
	private static string WrongName(LevelDocument level, LevelObject item, string name, double x, double y) => !LevelSpots.IsName(name) ? "Letters, digits, _ and - only" : LevelSpots.IsTaken(level.ObjectsBeside(x, y), item, name) ? "The name is taken" : "";

	/// <summary>Says what is wrong with the name or place typed for a spot or an area; empty when nothing is.</summary>
	private string WrongSpot(LevelDocument level, LevelObject spot)
	{
		if (!LevelSpots.IsName(_spotDraft[0]))
			return WrongName(level, spot, _spotDraft[0], spot.X, spot.Y);
		if (!double.TryParse(_spotDraft[1], NumberStyles.Float, CultureInfo.InvariantCulture, out var x) || !double.TryParse(_spotDraft[2], NumberStyles.Float, CultureInfo.InvariantCulture, out var y) || x < 0 || y < 0 || x >= level.Level.Width || y >= level.Level.Height)
			return "X and Y are outside the level";
		if (!level.OwnAt(x, y))
			return "The level there needs " + ApxFormat.Extension;
		if (spot.Type == LevelObjectKind.Area)
		{
			if (!int.TryParse(_spotDraft[3], NumberStyles.None, CultureInfo.InvariantCulture, out var width) || !int.TryParse(_spotDraft[4], NumberStyles.None, CultureInfo.InvariantCulture, out var height) || width < 1 || height < 1)
				return "Width and height are whole tiles";
			if (x + width > level.LevelEdges(x, y).Max.X || y + height > level.LevelEdges(x, y).Max.Y)
				return "It reaches out of its level";
		}
		return WrongName(level, spot, _spotDraft[0], x, y);
	}

	/// <summary>Puts objects back that were dragged into a level that cannot hold them, and areas back inside their level.</summary>
	private void ReturnMisplaced(LevelDocument level)
	{
		if (_objDragStart.Keys.Where(index => index < level.Level.Objects.Count).Count(index => level.KeepInside(level.Level.Objects[index])) > 0)
			level.Touch();
		var back = _objDragStart.Where(entry => entry.Key < level.Level.Objects.Count && level.Level.Objects[entry.Key] is var item && LevelSpots.NeedsOwn(item) && !level.OwnAt(item.X, item.Y)).ToList();
		if (level.GMap is null || back.Count == 0)
			return;
		foreach (var (index, start) in back)
			(level.Level.Objects[index].X, level.Level.Objects[index].Y) = (start.X, start.Y);
		level.Touch();
		_status = "The level there is in an older format. " + LevelSpots.OwnThings + " need " + ApxFormat.Extension;
	}
}
