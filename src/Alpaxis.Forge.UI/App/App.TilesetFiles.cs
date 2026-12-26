using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Alpaxis.Forge.Editing;
using Alpaxis.Forge.Formats;
using Alpaxis.Forge.Geometry;
using Alpaxis.Forge.Imaging;
using Alpaxis.Forge.Levels;
using Alpaxis.Forge.Remote;
using Alpaxis.Forge.Text;
using Alpaxis.Forge.UI.Toolkit;

namespace Alpaxis.Forge.UI.App;

public sealed partial class ForgeEditor
{
	/// <summary>Opens a tileset in a tab of its own.</summary>
	/// <param name="name">The name of the tab.</param>
	/// <param name="path">The file; empty when it is not saved yet.</param>
	/// <param name="rules">The tileset.</param>
	/// <param name="changed">Whether it differs from the file.</param>
	public void OpenTileset(string name, string path, TilesetRules rules, bool changed = false)
	{
		var tab = new TilesetTab(path, rules) { Dirty = changed };
		OpenDocument(new Doc { Kind = DocKind.Tileset, Title = name, Tileset = tab });
		ShowTileset(tab);
	}

	/// <summary>Lets the title and the levels follow a changed tileset.</summary>
	private void ShowTileset(TilesetTab tab)
	{
		if (Docs.Find(doc => doc.Tileset == tab) is not { } open)
			return;
		open.Title = (tab.Dirty ? "*" : "") + NameOf(open);
		UseOpenTilesets();
		Host.RequestFrame();
	}

	/// <summary>Uses the open tilesets with their unsaved changes in the levels, also in play mode.</summary>
	private void UseOpenTilesets()
	{
		var changed = Assets.UseTilesets(Docs.Where(doc => doc.Tileset is not null && (!OnServer(doc) || OnServer(doc, _artServer))).Select(doc => (GoPath.Base(doc.Tileset!.Path is { Length: > 0 } path ? path : NameOf(doc)), doc.Tileset.Rules)));
		foreach (var level in changed ? Docs.Select(doc => doc.Level).OfType<LevelDocument>().Where(level => level.AnyOwn) : [])
			level.ReloadTileset();
	}

	/// <summary>Whether a picture can be the sheet of a tileset.</summary>
	private static bool IsSheet(PixelImage picture) => picture is { Width: <= TilesetRules.Columns * 16 and >= 16, Height: <= TilesetRules.Rows * 16 and >= 16 } && picture.Width % 16 == 0 && picture.Height % 16 == 0;

	private string? _tilesetPicture;

	/// <summary>Asks what the tiles of a picture start as and makes a tileset of it.</summary>
	private void AskTilesetStart(UiContext c)
	{
		if (_tilesetPicture is not { } picture)
			return;
		_tilesetPicture = null;
		_explorerItems.Clear();
		for (var start = 0; start < TilesetStarts.Length; start++)
		{
			int? like = start == 0 ? null : start - 1;
			AddItem(TilesetStarts[start], () => Fire(() => MakeTilesetAsync(picture, like)));
		}
		ShowItems(c, new PointI((int)c.Frame.Router.Position.X, (int)c.Frame.Router.Position.Y));
	}

	private static string NotASheet(string name) => string.Create(CultureInfo.InvariantCulture, $"{name} cannot be a tileset: a sheet has up to {TilesetRules.Columns * 16} x {TilesetRules.Rows * 16} pixels in tiles of 16.");

	/// <summary>Lets the user pick the picture of a new tileset; one that the program does not know yet is remembered.</summary>
	private void NewTileset() => Fire(async () =>
	{
		if (await Host.PickFileAsync(SetshapeImageExtensions).ConfigureAwait(true) is not { } picked)
			return;
		if (ImageCodec.Decode(picked.Content) is not { } picture || !IsSheet(picture))
			throw new InvalidDataException(NotASheet(picked.Name));
		if (Assets.TilesetPicture(picked.Name) is not { } known || !known.Pixels.AsSpan().SequenceEqual(picture.Pixels))
			SetTileset(picked.Name, picked.Content);
		_tilesetPicture = picked.Path == "" ? picked.Name : picked.Path.Replace('\\', '/');
	});

	/// <summary>Opens the tileset beside a picture, or a new one when there is none.</summary>
	/// <param name="picture">The path of the picture.</param>
	/// <param name="like">The built-in type its tiles start as; null for walkable.</param>
	/// <returns>The name of the tileset.</returns>
	public async Task<string> MakeTilesetAsync(string picture, int? like)
	{
		var image = GoPath.Base(picture);
		var name = image[..^GoPath.Ext(image).Length] + AptFormat.Extension;
		var path = image == picture ? "" : picture[..^image.Length] + name;
		if (Docs.FindIndex(doc => doc.Tileset is not null && (path == "" ? NameOf(doc) == name : doc.Tileset.Path == path)) is >= 0 and var open)
			Active = open;
		else if (path != "" && await Storage.ExistsAsync(path).ConfigureAwait(true))
			await OpenPathAsync(path).ConfigureAwait(true);
		else
			OpenTileset(name, path, new TilesetRules { Image = image, Like = like }, true);
		return name;
	}

	/// <summary>Opens the tileset a layer is drawn with; from a picture it makes one that the level uses from then on.</summary>
	private void EditLevelTileset(LevelDocument level) => Fire(async () =>
	{
		var extra = level.ExtraOf(level.Layer);
		var name = extra?.Name ?? (level.RulesFile != "" ? level.RulesFile : level.TilesetFile);
		var folder = level.Path == "" ? "" : level.Path[..^GoPath.Base(level.Path).Length];
		var path = await FindTilesetAsync(name, folder).ConfigureAwait(true);
		if (AptFormat.Is(name))
		{
			if (Docs.FindIndex(doc => doc.Tileset is not null && NameOf(doc).Equals(name, StringComparison.OrdinalIgnoreCase)) is >= 0 and var open)
				Active = open;
			else
				await OpenPathAsync(path != "" ? path : throw new FileNotFoundException(name + " was not found.")).ConfigureAwait(true);
			return;
		}
		if (Assets.TilesetPicture(name) is not { } picture || !IsSheet(picture))
			throw new InvalidDataException(NotASheet(name));
		var type = extra?.Type ?? level.TilesetType;
		var made = await MakeTilesetAsync(path != "" ? path : folder + name, type is 0 or 1 ? type : null).ConfigureAwait(true);
		if (extra is not null)
			ChangeLayerTileset(level, level.Layer, made, 0);
		else if (!level.SetTileset(made))
			_status = made + " could not be used in " + level.Name;
	});

	/// <summary>Finds the file of a tileset or its picture: beside the level, else in the working folder.</summary>
	private async Task<string> FindTilesetAsync(string name, string folder)
	{
		if (folder != "" && await Storage.ExistsAsync(folder + name).ConfigureAwait(true))
			return folder + name;
		return !ServerPath.IsServer(folder) && TilesetPath(name) is { Length: > 0 } known ? known : "";
	}

	private async Task SaveTilesetAsync(Doc doc, TilesetTab tab)
	{
		var (rules, revision) = (tab.Rules.Clone(), tab.Revision);
		await SaveAsync(doc, () => Storage.WriteAsync(tab.Path, AptFormat.Write(rules))).ConfigureAwait(true);
		tab.Saved = rules;
		tab.Dirty = tab.Revision != revision;
		var name = GoPath.Base(tab.Path);
		doc.Title = (tab.Dirty ? "*" : "") + name;
		Assets.ForgetImages(name);
		ShowTileset(tab);
	}

	/// <summary>Finds what does not work in a tileset.</summary>
	/// <param name="tab">The tileset.</param>
	/// <returns>A sentence for each.</returns>
	private List<string> TilesetProblems(TilesetTab tab)
	{
		var (rules, found) = (tab.Rules, new List<string>());
		var picture = Assets.TilesetPicture(rules.Image);
		if (picture is null)
			found.Add($"The picture {rules.Image} was not found.");
		found.AddRange(rules.UndefinedTypes.Select(name => $"Tiles have the type \"{name}\", and it is not defined. New Type makes it."));
		bool Outside(RectI tiles) => picture is not null && (tiles.Max.X * 16 > picture.Width || tiles.Max.Y * 16 > picture.Height);
		string At(RectI tiles) => string.Create(CultureInfo.InvariantCulture, $"{tiles.Min.X},{tiles.Min.Y}");
		foreach (var animation in rules.Animations)
			if (Enumerable.Range(0, animation.Steps).FirstOrDefault(step => Outside(animation.At(step)), -1) is >= 0 and var step)
				found.Add(string.Create(CultureInfo.InvariantCulture, $"Step {step + 1} of the moving tiles at {At(animation.Area)} is outside the picture."));
		foreach (var thing in rules.Things)
		{
			if (Outside(thing.Area) || Outside(LeftOf(thing)))
				found.Add($"{thing.Name} or what is left of it is outside the picture.");
			if (thing.Left == thing.Area.Min && thing.By != BreakBy.None)
				found.Add($"{thing.Name} looks the same after it breaks. What Is Left chooses other tiles.");
		}
		var now = Enumerable.Range(0, TilesetRules.Columns * TilesetRules.Rows).Where(tile => new PointI(tile % TilesetRules.Columns, tile / TilesetRules.Columns) is var place && tab.Saved.TypeAt(place) != rules.TypeAt(place)).ToHashSet();
		foreach (var level in now.Count == 0 ? [] : Docs.Select(doc => doc.Level).OfType<LevelDocument>())
		{
			var hits = 0;
			for (var layer = 0; layer < level.Level.Layers.Count; layer++)
				for (var y = 0; y < level.Level.Height; y++)
					for (var x = 0; x < level.Level.Width; x++)
						if (now.Contains(TileTurn.Index(level.Level.GetTile(layer, x, y))) && level.RulesAt(layer, x, y) == rules)
							hits++;
			if (hits > 0)
				found.Add(string.Create(CultureInfo.InvariantCulture, $"{level.Name} has {hits} {(hits == 1 ? "tile" : "tiles")} whose type changed since the last save."));
		}
		return found;
	}

	private void OpenTilesetChecks(TilesetTab tab)
	{
		OpenChecks("tilesetChecks", Docs.Find(doc => doc.Tileset == tab), TilesetProblems(tab));
	}

	/// <summary>Shows what a check found in a window of its tab.</summary>
	private void OpenChecks(string kind, Doc? checkedDoc, List<string> found)
	{
		var scroll = new ScrollState();
		_floats.RemoveAll(window => window.Kind == kind);
		if (found.Count == 0)
		{
			_status = "Nothing found";
			return;
		}
		OpenFloat(new FloatWindow
		{
			Kind = kind, Id = kind, Server = "", Doc = checkedDoc, Title = () => "Checks: " + (checkedDoc is null ? "" : NameOf(checkedDoc)), Size = new PointI(400, 220), Least = new PointI(260, 120),
			Draw = (c, r) =>
			{
				var width = r.Dx - c.Dp(24) - c.BarWidth;
				var y = r.Min.Y + c.Dp(6) - scroll.Offset;
				c.WithClip(r, () =>
				{
					foreach (var text in found)
					{
						var height = c.Measure(text, c.Metrics.BodySize, c.Metrics.FontName, width, TextAlign.Start).Y;
						c.Text(RectI.From(r.Min.X + c.Dp(12), y, r.Min.X + c.Dp(12) + width, y + height + 2), text, c.Metrics.BodySize, c.Th.Text, TextAlign.Start);
						y += height + c.Dp(8);
					}
				});
				ScrollBar(c, kind + ".bar", r, scroll, y + scroll.Offset - r.Min.Y);
			},
		});
	}
}
