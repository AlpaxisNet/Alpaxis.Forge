using System;
using System.Collections.Generic;
using System.Linq;
using Alpaxis.Forge.Formats;
using Alpaxis.Forge.Gani;
using Alpaxis.Forge.Geometry;
using Alpaxis.Forge.Storage;
using Alpaxis.Forge.Text;
using Alpaxis.Forge.UI.Toolkit;

namespace Alpaxis.Forge.UI.App;

/// <summary>Sprites that an animation shares with other animation files.</summary>
public sealed partial class ForgeEditor
{
	private const int SharedFieldHeight = 64;
	private const int SharedProblemHeight = 20;

	/// <summary>Reads the files an open animation shares sprites with again; one beside the animation counts before others of its name.</summary>
	private void ShareSprites(Doc doc)
	{
		if (doc.Gani is not { Uses.Count: > 0 })
			return;
		Fire(async () =>
		{
			var files = new Dictionary<string, byte[]?>(StringComparer.OrdinalIgnoreCase);
			foreach (var name in doc.Gani.Uses.Where(FileTypes.IsAnimation).ToList())
			{
				var beside = doc.GaniPath == "" ? "" : GoPath.Join(GoPath.Dir(doc.GaniPath), name);
				if (beside != "" && !OnServer(doc))
					_sharedStamps[beside] = StampOf(beside);
				files[name] = (beside == "" ? null : await Storage.ReadAsync(beside).ConfigureAwait(true)) ?? (OnServer(doc) ? null : Assets.ReadShared(name));
			}
			if (doc is not { Gani: { } animation, GaniView: { } view })
				return;
			animation.Share(files.GetValueOrDefault);
			if (!animation.Sprites.ContainsKey(view.Selected))
				view.Selected = FirstSprite(animation);
			Host.RequestFrame();
		});
	}

	/// <summary>Reads shared sprites again in every tab that takes them from one of the files.</summary>
	private void ShareChanged(IEnumerable<string> paths)
	{
		var names = paths.Select(GoPath.Base).ToHashSet(StringComparer.OrdinalIgnoreCase);
		foreach (var doc in Docs.Where(doc => doc.Gani is { } animation && animation.Uses.Exists(names.Contains)).ToList())
			ShareSprites(doc);
	}

	/// <summary>The height of the field with the files an animation shares sprites with.</summary>
	private static int SharedHeight(Animation animation) => SharedFieldHeight + (animation.UseProblems.Count > 0 ? SharedProblemHeight : 0);

	private static int AboutHeight(Animation animation) => animation.Own ? 72 : 0;

	/// <summary>Draws the fields with who made the animation and what it is.</summary>
	private void DrawGaniAbout(UiContext c, RectI r, Animation animation, GaniView view)
	{
		if (!animation.Own)
			return;
		var top = r.Min.Y;
		foreach (var (key, label, now, hint) in new[] { ("author", "Author:", animation.About.Author, "who made it"), ("about", "About:", animation.About.Text, "what it is") })
		{
			var field = RectI.From(r.Min.X + 58, top, r.Max.X, top + 28);
			c.TextMid(RectI.From(r.Min.X, field.Min.Y, field.Min.X, field.Max.Y), label, c.Metrics.BodySize, c.Th.Text, TextAlign.Start);
			c.MarkRect("gani." + key, field);
			var state = GaniField(view, key, now);
			SyncInput(c, state, now);
			var text = c.Input(state, field, now, hint).Text.Trim();
			if (text != now)
			{
				animation.About = key == "author" ? animation.About with { Author = text } : animation.About with { Text = text };
				GaniDirtyNow();
			}
			top = field.Max.Y + 6;
		}
	}

	/// <summary>Draws the field with the files an animation shares sprites with.</summary>
	private void DrawSharedField(UiContext c, RectI r, Animation animation, GaniView view)
	{
		c.Text(RectI.From(r.Min.X, r.Min.Y, r.Max.X, r.Min.Y + 18), "Shared sprites:", c.Metrics.BodySize, animation.Own ? c.Th.Text : c.Th.TextDim, TextAlign.Start);
		var field = RectI.From(r.Min.X, r.Min.Y + 26, r.Max.X, r.Min.Y + 56);
		if (!animation.Own)
		{
			DrawNeedsOwn(c, "gani.needsOwn", field, FileTypes.Animation);
			return;
		}
		c.MarkRect("gani.uses", field);
		var shown = string.Join(", ", animation.Uses);
		var state = GaniField(view, "uses", shown);
		SyncInput(c, state, shown);
		var names = c.Input(state, field, shown, "walk" + FileTypes.Animation).Text.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
		if (!names.SequenceEqual(animation.Uses) && names.TrueForAll(FileTypes.IsAnimation))
		{
			GaniSnapshot(animation, view);
			animation.Uses = names;
			animation.Share(_ => null);
			ShareSprites(Docs[Active]);
			GaniDirtyNow();
		}
		if (animation.UseProblems.Count == 0)
			return;
		var note = RectI.From(r.Min.X, field.Max.Y + 2, r.Max.X, field.Max.Y + 2 + SharedProblemHeight);
		c.MarkRect("gani.usesProblem", note);
		OneLine(c, note, string.Join("; ", animation.UseProblems), c.Metrics.SmallSize, Warning);
	}

	/// <summary>Draws the panel of a sprite that comes from another file; it is changed there, or here after it was made an own one.</summary>
	private void DrawSharedSprite(UiContext c, RectI edit, Animation animation, GaniView view, Sprite sprite)
	{
		var (left, width, y) = (edit.Min.X + 8, 243, edit.Min.Y + 13);
		RectI Line(int height)
		{
			var line = RectI.From(left, y, left + width, y + height);
			y += height + 8;
			return line;
		}
		c.Text(Line(18), string.Create(System.Globalization.CultureInfo.InvariantCulture, $"Sprite {sprite.Index}{(sprite.Comment == "" ? "" : ": " + sprite.Comment)}"), c.Metrics.BodySize, c.Th.Text, TextAlign.Start);
		var from = Line(18);
		c.MarkRect("gani.sharedFrom", from);
		OneLine(c, from, "Shared from " + sprite.From, c.Metrics.SmallSize, c.Th.TextDim);
		var own = Line(28);
		c.MarkRect("gani.makeOwn", own);
		if (c.Button(Bs("ganiMakeOwn"), own, "Make it an own sprite", new ButtonOptions { Kind = ButtonKind.Small, Tooltip = "Puts a copy into this file, which can then be changed here" }))
		{
			GaniSnapshot(animation, view);
			animation.MakeOwn(sprite.Index);
			view.Inputs = [];
			GaniDirtyNow();
		}
		var open = Line(28);
		c.MarkRect("gani.openShared", open);
		if (c.Button(Bs("ganiOpenShared"), open, "Open " + sprite.From, new ButtonOptions { Kind = ButtonKind.Small }))
			OpenShared(Docs[Active], sprite.From);
		DrawSpritePreview(c, Line(118), animation, view, sprite);
	}

	private void OpenShared(Doc doc, string name) => Fire(async () =>
	{
		var beside = doc.GaniPath == "" ? "" : GoPath.Join(GoPath.Dir(doc.GaniPath), name);
		if (beside != "" && await Storage.ReadAsync(beside).ConfigureAwait(true) is not null)
			await OpenPathAsync(beside).ConfigureAwait(true);
		else if (!OnServer(doc) && Assets.TryFindWorkspaceFile(name, out var found))
			await OpenPathAsync(found).ConfigureAwait(true);
		else if (!OnServer(doc) && Assets.ReadShared(name) is { } data)
			OpenGani(name, data, "");
		else
			_status = name + " was not found";
	});

	/// <summary>Tells whether the selected sprite comes from another file, and says so in the status line.</summary>
	private bool RefuseShared(Animation animation, int index)
	{
		if (!animation.Sprites.TryGetValue(index, out var sprite) || sprite.From == "")
			return false;
		_status = $"Sprite {index} is shared from {sprite.From}. Make it an own sprite to change it here.";
		return true;
	}
}
