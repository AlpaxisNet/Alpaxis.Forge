using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Alpaxis.Forge.Geometry;
using Alpaxis.Forge.Levels;
using Alpaxis.Forge.Text;
using Alpaxis.Forge.Theme;
using Alpaxis.Forge.UI.Toolkit;

namespace Alpaxis.Forge.UI.App;

public sealed partial class ForgeEditor
{
	private static readonly string[] TilesetParts = ["Types", "Moving Tiles", "Breakable"];
	private static readonly string[] TilesetStarts = ["Every tile walkable", "Type 0", "Type 1"];
	private static readonly (string Word, BreakBy By)[] BreakWays = [("Sword", BreakBy.Sword), ("Bomb", BreakBy.Bomb), ("Lift", BreakBy.Lift), ("Horse", BreakBy.Horse)];
	private readonly ScrollState _tilesetSide = new();

	/// <summary>Changes an open tileset; levels that use it follow at once.</summary>
	private bool ChangeTileset(TilesetTab tab, Func<TilesetRules, bool> change)
	{
		if (!tab.Change(change))
			return false;
		ShowTileset(tab);
		return true;
	}

	private void EditTileset(TilesetTab tab, string key, Action<TilesetRules> change)
	{
		tab.Once(key, change);
		ShowTileset(tab);
	}

	private void UndoTileset(TilesetTab tab, bool back)
	{
		if (tab.Undo(back))
			ShowTileset(tab);
	}

	private void DrawTilesetSide(UiContext c, RectI r, TilesetTab tab)
	{
		c.MarkRect("tiles.side", r);
		c.Fill(r, c.Th.Panel);
		c.Fill(RectI.From(r.Min.X, r.Min.Y, r.Min.X + 1, r.Max.Y), c.Th.Border);
		var top = DrawTabRow(c, r, "tiles.part", TilesetParts, (int)tab.Part, index =>
		{
			(tab.Part, tab.AsksLeft, _tilesetSide.Offset) = ((TilesetPart)index, false, 0);
			_levelFields.Clear();
		});
		var body = RectI.From(r.Min.X, top, r.Max.X, r.Max.Y);
		if (tab.Part == TilesetPart.Types)
			DrawTypes(c, body, tab);
		else if (tab.Part == TilesetPart.Moving)
			DrawMovingTiles(c, body, tab);
		else
			DrawBreakables(c, body, tab);
	}

	/// <summary>Draws the fields at the bottom of the panel and returns the area left for the list.</summary>
	private static (RectI List, Func<string, RectI> Row) TilesetRows(UiContext c, RectI r, int rows)
	{
		var height = c.Dp(29);
		var panel = RectI.From(r.Min.X + 1, Math.Max(r.Min.Y, r.Max.Y - rows * height - c.Dp(9)), r.Max.X, r.Max.Y);
		c.Fill(panel, c.Th.PanelHeader);
		c.Fill(RectI.From(panel.Min.X, panel.Min.Y, panel.Max.X, panel.Min.Y + 1), c.Th.Border);
		var y = panel.Min.Y + c.Dp(7);
		return (RectI.From(r.Min.X + 1, r.Min.Y, r.Max.X, panel.Min.Y), label =>
		{
			var row = RectI.From(panel.Min.X + c.Dp(8), y, panel.Max.X - c.Dp(8), y + c.Dp(24));
			y += height;
			if (label == "")
				return row;
			c.TextMid(row, label, c.Metrics.BodySize, c.Th.Text, TextAlign.Start);
			return RectI.From(row.Min.X + c.Dp(76), row.Min.Y, row.Max.X, row.Max.Y);
		});
	}

	private void DrawTilesetList(UiContext c, RectI list, int count, int chosen, string empty, Action<int, RectI> draw, Action<int> pick, Action<int>? over = null)
	{
		var height = c.Dp(26);
		if (count == 0)
			c.Text(list.Inset(c.Dp(10)), empty, c.Metrics.BodySize, c.Th.TextDim, TextAlign.Start);
		c.WithClip(list, () =>
		{
			for (var index = 0; index < count; index++)
			{
				var row = RectI.From(list.Min.X, list.Min.Y + index * height - _tilesetSide.Offset, list.Max.X - c.BarWidth, list.Min.Y + (index + 1) * height - _tilesetSide.Offset);
				var seen = row.Intersect(list);
				if (seen.Dy <= 0)
					continue;
				var name = "tiles.row:" + index.ToString(CultureInfo.InvariantCulture);
				c.MarkRect(name, seen);
				var info = Area(name).Update(c.Frame, seen, PointerCursor.Pointer);
				if (index == chosen || info.Hover)
					c.Fill(row, index == chosen ? c.Th.SelectionBg : c.Th.PanelRaised);
				draw(index, row);
				if (info.Hover)
					over?.Invoke(index);
				if (!info.Clicked)
					continue;
				_levelFields.Clear();
				pick(index);
			}
		});
		ScrollBar(c, "tiles.bar", list, _tilesetSide, count * height);
	}

	private void DrawTypes(UiContext c, RectI r, TilesetTab tab)
	{
		var rules = tab.Rules;
		var own = rules.OwnType(tab.Type);
		var (list, row) = TilesetRows(c, r, own is null ? 3 : 7);
		List<string> names = [.. TilesetRules.BuiltIn.Values, .. rules.Types.Select(type => type.Name)];
		DrawTilesetList(c, list, names.Count, names.IndexOf(tab.Type), "", (index, place) =>
		{
			var name = names[index];
			var swatch = RectI.From(place.Min.X + c.Dp(8), place.Min.Y + c.Dp(6), place.Min.X + c.Dp(22), place.Min.Y + c.Dp(20));
			if (index > 0)
				c.Fill(swatch, TypeColor(rules, name));
			c.Stroke(swatch, 1, c.Th.Border);
			c.TextMid(RectI.From(swatch.Max.X + c.Dp(8), place.Min.Y, swatch.Max.X + c.Dp(30), place.Max.Y), rules.NumberOf(name).ToString(CultureInfo.InvariantCulture), c.Metrics.BodySize, c.Th.TextDim, TextAlign.Start);
			OneLine(c, RectI.From(swatch.Max.X + c.Dp(34), place.Min.Y, place.Max.X, place.Max.Y), name + (rules.OwnType(name) is { } type ? "   like " + TilesetRules.BuiltIn[type.Like] : ""), c.Metrics.BodySize, c.Th.Text);
		}, index => (tab.Type, tab.Tool) = (names[index], tab.Tool is TilesetTool.Pipette or TilesetTool.Outside ? TilesetTool.Brush : tab.Tool), index => tab.Shown = ShowPointedType ? names[index] : "");
		if (own is not null)
		{
			void Change(string key, OwnTileType type)
			{
				if (type != own)
					EditTileset(tab, key, changed => changed.Change(own.Name, type));
			}
			LevelField(c, "type.name", row("Name"), own.Name, "mud", text => AptFormat.IsTypeName(text) && (rules.OwnType(text) ?? own) == own ? () =>
			{
				Change("name", own with { Name = text });
				tab.Type = text;
			} : null);
			var built = TilesetRules.BuiltIn.ToList();
			DropdownButton(c, "type.like", row("Works as"), TilesetRules.BuiltIn[own.Like], [.. built.Select(type => type.Key.ToString(CultureInfo.InvariantCulture) + " " + type.Value)], built.FindIndex(type => type.Key == own.Like), at => Change("", own with { Like = built[at].Key }));
			LevelField(c, "type.speed", row("Speed"), GoNumber.FormatPlain(own.Speed), "1", text => double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var speed) && speed is >= 0 and <= 10 ? () => Change("speed", own with { Speed = speed }) : null);
			var color = row("Color");
			var swatch = RectI.From(color.Min.X, color.Min.Y, color.Min.X + c.Dp(46), color.Max.Y);
			c.MarkRect("type.color", swatch);
			c.Fill(swatch, TypeColor(rules, own.Name));
			c.Stroke(swatch, 1, c.Th.BorderHover);
			if (Area("type.color").Update(c.Frame, swatch, PointerCursor.Pointer).Clicked)
				OpenColorDialog("Color of " + own.Name, TypeColor(rules, own.Name), picked => Change("", own with { Color = picked }));
			DrawButtons(c, RectI.From(swatch.Max.X + c.Dp(6), color.Min.Y, color.Max.X, color.Max.Y), ("type.delete", "Delete Type", "Its tiles go back to what they start as", () =>
			{
				EditTileset(tab, "", changed => changed.Remove(own.Name));
				tab.Type = TilesetRules.BuiltIn[22];
			}));
		}
		DrawButtons(c, row(""), ("type.new", "New Type", "A type with its own name, speed and color", () => AskType(tab)), ("tiles.check", "Check", "Look for what does not work", () => OpenTilesetChecks(tab)));
		DropdownButton(c, "tiles.like", row("Starts as"), TilesetStarts[rules.Like is { } like ? Math.Min(like, 1) + 1 : 0], TilesetStarts, rules.Like is { } now ? Math.Min(now, 1) + 1 : 0, at => EditTileset(tab, "", changed => changed.Like = at == 0 ? null : at - 1));
		LevelField(c, "tiles.image", row("Picture"), rules.Image, "picture.png", text => text.Trim() == "" ? null : () => EditTileset(tab, "image", changed => changed.Image = text.Trim()));
	}

	private void AskType(TilesetTab tab) => AskText("New Type", "Create", [("Name", tab.Rules.UndefinedTypes.FirstOrDefault(AptFormat.IsTypeName) ?? "")], texts =>
	{
		var name = texts[0].Trim();
		if (!AptFormat.IsTypeName(name))
			return TilesetRules.BuiltInNumber(name) >= 0 ? name + " is a built-in type" : "A name has letters, digits, _ and -";
		if (tab.Rules.OwnType(name) is not null)
			return "There is a type with this name";
		EditTileset(tab, "", rules => rules.Define(new OwnTileType(name, Math.Max(0, TilesetRules.BuiltInNumber(tab.Type)), 1, Rgba.Rgb(OwnTypeColors[rules.Types.Count % OwnTypeColors.Length]))));
		(tab.Type, tab.Tool) = (name, tab.Tool is TilesetTool.Pipette or TilesetTool.Outside ? TilesetTool.Brush : tab.Tool);
		_levelFields.Clear();
		return "";
	});

	private static readonly uint[] OwnTypeColors = [0xb07040, 0xe0d040, 0x9060ff, 0x40d0a0, 0xff80c0, 0x80c040, 0xc0c0ff, 0xffa070];

	private void AddMovingTiles(TilesetTab tab, RectI area)
	{
		var animation = new TileAnimation(area, 4, new PointI(0, area.Dy), 150);
		while (animation.Steps > 1 && !animation.Fits)
			animation = animation with { Steps = animation.Steps - 1 };
		EditTileset(tab, "", rules => rules.Animations.Add(animation));
		tab.Animation = tab.Rules.Animations.Count - 1;
		_levelFields.Clear();
	}

	private void DrawMovingTiles(UiContext c, RectI r, TilesetTab tab)
	{
		var rules = tab.Rules;
		var chosen = tab.Animation >= 0 && tab.Animation < rules.Animations.Count ? rules.Animations[tab.Animation] : null;
		var (list, row) = TilesetRows(c, r, chosen is null ? 0 : 5);
		DrawTilesetList(c, list, rules.Animations.Count, tab.Animation, "Drag over the tiles of the first step on the sheet.", (index, place) =>
		{
			var animation = rules.Animations[index];
			DrawMovingTile(c, tab, animation, RectI.From(place.Min.X + c.Dp(8), place.Min.Y + c.Dp(3), place.Min.X + c.Dp(68), place.Max.Y - c.Dp(3)));
			OneLine(c, RectI.From(place.Min.X + c.Dp(76), place.Min.Y, place.Max.X, place.Max.Y), string.Create(CultureInfo.InvariantCulture, $"{animation.Area.Min.X},{animation.Area.Min.Y}   {animation.Area.Dx} x {animation.Area.Dy}   {animation.Steps} steps"), c.Metrics.BodySize, c.Th.Text);
		}, index => tab.Animation = index);
		if (chosen is null)
			return;
		Action? Changed(string key, TileAnimation animation) => !animation.Fits ? null : () =>
		{
			if (animation != chosen)
				EditTileset(tab, key, changed => changed.Animations[tab.Animation] = animation);
		};
		LevelField(c, "moving.steps", row("Steps"), chosen.Steps.ToString(CultureInfo.InvariantCulture), "4", text => int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var steps) && steps > 0 ? Changed("steps", chosen with { Steps = steps }) : null);
		LevelField(c, "moving.time", row("Time (ms)"), chosen.Time.ToString(CultureInfo.InvariantCulture), "150", text => int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var time) && time > 0 ? Changed("time", chosen with { Time = time }) : null);
		LevelField(c, "moving.step", row("Next step"), string.Create(CultureInfo.InvariantCulture, $"{chosen.Step.X},{chosen.Step.Y}"), "0,1", text => text.Split(',') is [var x, var y] && int.TryParse(x, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var right) && int.TryParse(y, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var down) ? Changed("step", chosen with { Step = new PointI(right, down) }) : null);
		var bottom = row("");
		DrawMovingTile(c, tab, chosen, RectI.From(bottom.Min.X + c.Dp(76), bottom.Min.Y, bottom.Max.X, row("").Max.Y));
		DrawButtons(c, bottom, ("moving.delete", "Delete", "", () =>
		{
			EditTileset(tab, "", changed => changed.Animations.RemoveAt(tab.Animation));
			tab.Animation = -1;
		}));
	}

	/// <summary>Draws the running animation of tiles as large as it fits.</summary>
	private void DrawMovingTile(UiContext c, TilesetTab tab, TileAnimation animation, RectI place)
	{
		if (Assets.TilesetPicture(tab.Rules.Image) is not { } picture)
			return;
		var now = c.Frame.Now.Ticks / TimeSpan.TicksPerMillisecond;
		var tiles = animation.At((int)(now / animation.Time % animation.Steps));
		var scale = Math.Min(3, Math.Min(place.Dx / (tiles.Dx * 16.0), place.Dy / (tiles.Dy * 16.0)));
		var (width, height) = (Math.Max(1, (int)(tiles.Dx * 16 * scale)), Math.Max(1, (int)(tiles.Dy * 16 * scale)));
		var source = RectI.From(tiles.Min.X * 16, tiles.Min.Y * 16, tiles.Max.X * 16, tiles.Max.Y * 16);
		if (source.Max.X <= picture.Width && source.Max.Y <= picture.Height)
			c.DrawImageRect(picture, source, RectI.From(place.Min.X, place.Min.Y + (place.Dy - height) / 2, place.Min.X + width, place.Min.Y + (place.Dy - height) / 2 + height), true);
		if (animation.Steps > 1)
			c.InvalidateIn(TimeSpan.FromMilliseconds(animation.Time - now % animation.Time));
	}

	private void AddBreakable(TilesetTab tab, RectI area)
	{
		var name = Enumerable.Range(1, int.MaxValue).Select(number => "thing" + number.ToString(CultureInfo.InvariantCulture)).First(free => tab.Rules.Things.TrueForAll(thing => thing.Name != free));
		EditTileset(tab, "", rules => rules.Things.Add(new BreakableThing(name, area, area.Min, BreakBy.Sword | BreakBy.Bomb | BreakBy.Lift)));
		(tab.Thing, tab.AsksLeft) = (tab.Rules.Things.Count - 1, true);
		_levelFields.Clear();
	}

	private void ChangeThing(TilesetTab tab, string key, Func<BreakableThing, BreakableThing> change)
	{
		if (tab.Thing >= 0 && tab.Thing < tab.Rules.Things.Count && change(tab.Rules.Things[tab.Thing]) is var changed && changed != tab.Rules.Things[tab.Thing])
			EditTileset(tab, key, rules => rules.Things[tab.Thing] = changed);
	}

	private void DrawBreakables(UiContext c, RectI r, TilesetTab tab)
	{
		var rules = tab.Rules;
		var chosen = tab.Thing >= 0 && tab.Thing < rules.Things.Count ? rules.Things[tab.Thing] : null;
		var (list, row) = TilesetRows(c, r, chosen is null ? 0 : chosen.By.HasFlag(BreakBy.Lift) ? 7 : 5);
		DrawTilesetList(c, list, rules.Things.Count, tab.Thing, "Drag over a thing that can break on the sheet.", (index, place) =>
		{
			var thing = rules.Things[index];
			OneLine(c, RectI.From(place.Min.X + c.Dp(8), place.Min.Y, place.Max.X, place.Max.Y), thing.Name + "   " + (thing.By == BreakBy.None ? "nothing" : string.Join(", ", BreakWays.Where(way => thing.By.HasFlag(way.By)).Select(way => way.Word.ToLowerInvariant()))), c.Metrics.BodySize, c.Th.Text);
		}, index => (tab.Thing, tab.AsksLeft) = (index, false));
		if (chosen is null)
			return;
		LevelField(c, "thing.name", row("Name"), chosen.Name, "bush", text => text.Trim() == "" ? null : () => ChangeThing(tab, "thing", thing => thing with { Name = text.Trim() }));
		for (var pair = 0; pair < BreakWays.Length; pair += 2)
		{
			var line = row("");
			for (var side = 0; side < 2; side++)
			{
				var (word, by) = BreakWays[pair + side];
				var place = RectI.From(line.Min.X + side * line.Dx / 2, line.Min.Y, line.Min.X + (side + 1) * line.Dx / 2, line.Max.Y);
				var on = chosen.By.HasFlag(by);
				if (c.Checkbox(Bs("thing." + word), place, word, on) != on)
					ChangeThing(tab, "", thing => thing with { By = thing.By ^ by });
			}
		}
		void Number(string key, string label, int value, Func<BreakableThing, int, BreakableThing> change) => LevelField(c, "thing." + key, row(label), value.ToString(CultureInfo.InvariantCulture), "0", text => int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var number) ? () => ChangeThing(tab, key, thing => change(thing, number)) : null);
		if (chosen.By.HasFlag(BreakBy.Lift))
		{
			Number("glove", "Glove", chosen.Glove, (thing, number) => thing with { Glove = number });
			Number("carry", "Carried", chosen.Carry, (thing, number) => thing with { Carry = number });
		}
		Number("leaps", "Effect", chosen.Leaps, (thing, number) => thing with { Leaps = number });
		DrawButtons(c, row(""), ("thing.left", "What Is Left", "Click the upper left tile of what is left of it on the sheet", () => tab.AsksLeft = true), ("thing.delete", "Delete", "", () =>
		{
			EditTileset(tab, "", changed => changed.Things.RemoveAt(tab.Thing));
			(tab.Thing, tab.AsksLeft) = (-1, false);
		}));
	}
}
