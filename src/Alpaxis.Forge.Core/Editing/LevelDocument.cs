using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Alpaxis.Forge.Assets;
using Alpaxis.Forge.Formats;
using Alpaxis.Forge.Geometry;
using Alpaxis.Forge.Imaging;
using Alpaxis.Forge.Levels;
using Alpaxis.Forge.Numerics;
using Alpaxis.Forge.Storage;
using Alpaxis.Forge.Text;

namespace Alpaxis.Forge.Editing;

/// <summary>One open level document: the level, its tileset, the view onto it, the tool state and the undo history.</summary>
public sealed partial class LevelDocument
{
	/// <summary>The width and height in tiles of one member level of a map.</summary>
	public const int MemberSize = 64;

	/// <summary>The name of a level that has none yet.</summary>
	public const string Untitled = "untitled" + ApxFormat.Extension;

	private static readonly double[] ZoomSteps = [0.25, 0.5, 0.75, 1, 1.5, 2, 3, 4, 6, 8];

	private readonly List<HistoryState> _undo = [];
	private readonly List<HistoryState> _redo = [];
	private int _revision;
	private string _source = "";
	private string? _ownTileset;

	/// <summary>Makes a document with a blank level and the default tileset.</summary>
	public LevelDocument(AssetCatalog assets, LevelArt art)
	{
		Assets = assets;
		Art = art;
		Level = Level.Create();
		Level.SourceFormat = ApxFormat.Name;
		Name = Untitled;
		LoadTileset();
	}

	private LevelDocument(AssetCatalog assets, LevelArt art, Level level, string name)
	{
		Assets = assets;
		Art = art;
		Level = level;
		Path = name;
		Name = GoPath.Base(name);
		TilesetName = level.TilesetName;
		TilesetType = level.TilesetType;
	}

	/// <summary>The zoom steps of the view.</summary>
	public static IReadOnlyList<double> Zooms => ZoomSteps;

	/// <summary>The pictures the document draws with.</summary>
	public AssetCatalog Assets { get; }

	/// <summary>What the level's objects look like.</summary>
	public LevelArt Art { get; }

	/// <summary>The level, or the merged level of a map.</summary>
	public Level Level { get; set; }

	/// <summary>The file the level is saved to; empty for none.</summary>
	public string Path { get; set; } = "";

	/// <summary>The file name shown as the title.</summary>
	public string Name { get; set; } = "";

	/// <summary>The tileset image file name; empty when the level names none.</summary>
	public string TilesetName { get; set; } = "";

	/// <summary>The tileset the level is drawn with: its own, or the default when it names none.</summary>
	public string TilesetFile => TilesetName != "" ? TilesetName : TilesetType == 5 && Assets.TerrainTileset != "" ? Assets.TerrainTileset : Assets.DefaultTileset;

	/// <summary>The tileset type.</summary>
	public int TilesetType { get; set; }

	/// <summary>The view zoom; 0 or less means 1.</summary>
	public double Zoom { get; set; } = 1;

	/// <summary>Horizontal pan in screen pixels.</summary>
	public int PanX { get; set; }

	/// <summary>Vertical pan in screen pixels.</summary>
	public int PanY { get; set; }

	/// <summary>Whether to centre the view on the next draw, once the canvas size is known.</summary>
	public bool CenterPending { get; set; }

	/// <summary>The active tool.</summary>
	public EditTool Tool { get; set; }

	/// <summary>The layer being edited.</summary>
	public int Layer { get; set; }

	/// <summary>Brush width in tiles.</summary>
	public int BrushW { get; set; } = 1;

	/// <summary>Brush height in tiles.</summary>
	public int BrushH { get; set; } = 1;

	/// <summary>The selected object, or -1.</summary>
	public int Selected { get; set; }

	/// <summary>The primary tile.</summary>
	public int Primary { get; set; }

	/// <summary>The secondary tile.</summary>
	public int Secondary { get; set; }

	/// <summary>Whether the tile grid is drawn.</summary>
	public bool ShowGrid { get; set; }

	/// <summary>Whether placing snaps to tiles.</summary>
	public bool Snap { get; set; } = true;

	/// <summary>Whether the layers above the active one fade.</summary>
	public bool Fade { get; set; }

	/// <summary>Which layers are shown.</summary>
	public bool[] Visible { get; set; } = [true, true, true, true, true, true, true, true];

	/// <summary>Whether NPCs are shown.</summary>
	public bool ShowNpcs { get; set; } = true;

	/// <summary>Whether characters are shown.</summary>
	public bool ShowChars { get; set; } = true;

	/// <summary>Whether links are shown.</summary>
	public bool ShowLinks { get; set; } = true;

	/// <summary>Whether signs are shown.</summary>
	public bool ShowSigns { get; set; } = true;

	/// <summary>Whether spots and notes are drawn.</summary>
	public bool ShowSpots { get; set; } = true;

	/// <summary>Whether the document has unsaved changes.</summary>
	public bool Dirty
	{
		get;
		set
		{
			field = value;
			Changes += value ? 1 : 0;
		}
	}

	/// <summary>How often the document was marked as changed; tells whether that happened again while it was being written.</summary>
	public int Changes { get; private set; }

	/// <summary>The map when the document is one.</summary>
	public GMap? GMap { get; set; }

	/// <summary>The cells of the terrain that were cleared.</summary>
	public HashSet<int> Holes { get; set; } = [];

	/// <summary>The member levels of an open map.</summary>
	public List<GMapCell> Members { get; set; } = [];

	/// <summary>The tile definitions managed in the editor.</summary>
	public List<Tiledef> Tiledefs { get; set; } = [];

	/// <summary>Changes whenever the level tiles need to be composited again.</summary>
	public int Revision => _revision;

	/// <summary>The title with a marker when there are unsaved changes.</summary>
	public string Title => (Name == "" ? Untitled : Name) is var title && Dirty ? "*" + title : title;

	/// <summary>The lower-case file name extension of the path.</summary>
	public string Ext => GoPath.Ext(Path).ToLowerInvariant();

	/// <summary>The view zoom, 1 when unset.</summary>
	public double Scale => Zoom <= 0 ? 1 : Zoom;

	/// <summary>Opens a level or map from bytes; the name picks the format and the title.</summary>
	public static LevelDocument Load(AssetCatalog assets, LevelArt art, byte[] data, string name)
	{
		var start = ByteText.Decode(data.AsSpan(0, Math.Min(data.Length, 64))).TrimStart();
		if (start.StartsWith("GRMAP001", StringComparison.Ordinal) || ApxText.Is(data, ApxText.MapHeader))
			return LoadMap(assets, art, data, name);
		var document = new LevelDocument(assets, art, LevelFormat.Decode(data, name), name);
		document.LoadTileset();
		return document;
	}

	/// <summary>Opens a level from the program's own data.</summary>
	public static LevelDocument? OpenBundled(AssetCatalog assets, LevelArt art, string name)
	{
		var data = assets.Read(GoPath.Join("levels", name));
		if (data is null)
			return null;
		var document = Load(assets, art, data, name);
		document.Path = "";
		document.Name = GoPath.Base(name);
		return document;
	}

	/// <summary>Opens a level or map from a storage.</summary>
	public static async Task<LevelDocument?> OpenAsync(AssetCatalog assets, LevelArt art, IForgeStorage storage, string path, IProgress<(int Read, int All)>? progress = null, CancellationToken cancel = default)
	{
		var data = await storage.ReadAsync(path, cancel).ConfigureAwait(false);
		if (data is null)
			return null;
		var document = Load(assets, art, data, path);
		document.Path = path;
		document.Name = GoPath.Base(path);
		if (document.GMap is not null)
			await document.LoadMembersAsync(storage, progress, cancel).ConfigureAwait(false);
		return document;
	}

	/// <summary>Opens a map whose member levels come from a function instead of files beside it.</summary>
	public static LevelDocument NewGMap(AssetCatalog assets, LevelArt art, byte[] text, string name, Func<GMapCell, Level?> load)
	{
		var document = LoadMap(assets, art, text, name);
		document.Path = "";
		document.Dirty = true;
		document.Merge(load);
		return document;
	}

	/// <summary>Whether another document has the same content in the same format.</summary>
	/// <param name="other">The other document.</param>
	/// <returns>True when both would be saved the same.</returns>
	public bool SameAs(LevelDocument other) => Data().AsSpan().SequenceEqual(other.Data()) && EveryMember() is var here && other.EveryMember() is var there && here.Count == there.Count && here.Zip(there).All(pair => Place(pair.First.Cell) == Place(pair.Second.Cell) && (pair.First.Data ?? []).AsSpan().SequenceEqual(pair.Second.Data ?? []));

	/// <summary>Takes the content of a document that was read again from the same file; undo brings the former content back.</summary>
	/// <param name="fresh">The document, which must not be used afterwards.</param>
	public void Adopt(LevelDocument fresh)
	{
		fresh.SwapTo(Floor);
		if (Floor == fresh.Floor && Floors().SequenceEqual(fresh.Floors()) && EveryMember().Select(item => Place(item.Cell)).SequenceEqual(fresh.EveryMember().Select(item => Place(item.Cell))))
			Snapshot();
		else
			ClearHistory();
		(Level, GMap, Members, Holes, Floor, _floors, _source) = (fresh.Level, fresh.GMap, fresh.Members, fresh.Holes, fresh.Floor, fresh._floors, fresh._source);
		(TilesetName, TilesetType) = (fresh.TilesetName, fresh.TilesetType);
		Layer = Math.Min(Layer, Math.Max(0, Level.Layers.Count - 1));
		LoadTileset();
		Dirty = false;
		Touch();
	}

	private static (string Name, int X, int Y, bool Missing) Place(GMapCell member) => (member.Name, member.X, member.Y, member.Level is null);

	/// <summary>Writes the level to its path and returns the bytes written.</summary>
	public async Task<byte[]> SaveAsync(IForgeStorage storage, CancellationToken cancel = default)
	{
		if (Path == "")
			throw new InvalidOperationException("level has no path");
		if (GMap is not null)
			return await SaveMapAsync(storage, cancel).ConfigureAwait(true);
		var (data, changes) = (LevelFormat.Encode(Level), Changes);
		await storage.WriteAsync(Path, data, cancel).ConfigureAwait(true);
		Dirty = Changes != changes;
		return data;
	}

	/// <summary>Writes the level to a new path.</summary>
	public Task<byte[]> SaveAsAsync(IForgeStorage storage, string path, CancellationToken cancel = default)
	{
		FormatFor(path);
		Path = path;
		Name = GoPath.Base(path);
		return SaveAsync(storage, cancel);
	}

	/// <summary>Takes the format that belongs to a name; a name with the same extension as now keeps the one the file has.</summary>
	/// <param name="name">The name or path the level is saved under.</param>
	public void FormatFor(string name)
	{
		if (KeepsFormat(name))
			return;
		if (GMap is { } map)
		{
			map.Own = GoPath.Ext(name).Equals(FileTypes.Map, StringComparison.OrdinalIgnoreCase);
			foreach (var floor in map.Own ? [] : map.Floors.Keys.ToList())
				RemoveFloor(floor);
			return;
		}
		Level.SourceFormat = FileTypes.LevelFormatOf(name, Level.SourceFormat);
		if (!Level.Own)
			Level.Reduce(Math.Max(0, TileTurn.Index(Primary)));
	}

	/// <summary>Whether the level at a tile is in the Alpaxis format; on a map its member level there counts.</summary>
	/// <param name="x">The tile, horizontally.</param>
	/// <param name="y">The tile, vertically.</param>
	/// <returns>True when spots, notes and links to spots can be there.</returns>
	public bool OwnAt(double x, double y) => GMap is null ? Level.Own : MemberAt(x, y) is >= 0 and var index && Members[index].Level!.Own;

	/// <summary>Whether any level of the document is in the Alpaxis format.</summary>
	public bool AnyOwn => GMap is null ? Level.Own : Members.Exists(member => member.Level is { Own: true });

	/// <summary>The objects of the level a tile is in; on a map those of its member level there.</summary>
	/// <param name="x">The tile, horizontally.</param>
	/// <param name="y">The tile, vertically.</param>
	/// <returns>The objects.</returns>
	public IEnumerable<LevelObject> ObjectsBeside(double x, double y) => GMap is null ? Level.Objects : Level.Objects.Where(item => Owner(item) == MemberAt(x, y));

	/// <summary>What is left out when the document is saved under a name, because its format or that of a member level cannot hold it.</summary>
	/// <param name="name">The name or path.</param>
	/// <returns>One phrase for each kind of thing; none when nothing is lost.</returns>
	public List<string> Lost(string name)
	{
		var own = GMap is null && (KeepsFormat(name) ? Level.SourceFormat : FileTypes.LevelFormatOf(name, Level.SourceFormat)) == ApxFormat.Name;
		var lost = LevelSpots.Lost(Level.Objects.Where(item => LevelSpots.NeedsOwn(item) && !(own || (GMap is not null && Owner(item) is >= 0 and var index && Members[index].Level is { Own: true }))));
		if (GMap is null && !own && !Level.About.IsEmpty)
			lost.Add("what it says about itself");
		if (GMap is null && !own && !Level.Settings.IsEmpty)
			lost.Add($"level settings ({Level.Settings})");
		var looks = GMap is null && !own ? Enumerable.Range(0, Level.Layers.Count).Where(layer => !Level.Layers[layer].Look.IsPlain).Select(layer => Level.Layers[layer].Look.Name is { Length: > 0 } named ? named : layer.ToString(CultureInfo.InvariantCulture)).ToList() : [];
		if (looks.Count > 0)
			lost.Add("the look of " + LevelSpots.Phrase(looks, "layer", "layers"));
		if (GMap is null && !own && Level.HasTurns)
			lost.Add("how tiles are turned");
		if (GMap is null && !own && Level.Tilesets.Count > 0)
			lost.Add(LevelSpots.Phrase([.. Level.Tilesets.Select(extra => extra.Name)], "further tileset", "further tilesets"));
		if (GMap is null && !own && Level.HasOwnSize)
			lost.Add(string.Create(CultureInfo.InvariantCulture, $"the size {Level.Width}x{Level.Height} (it becomes {Level.UsualSize}x{Level.UsualSize})"));
		return [.. lost, .. MapLost(name)];
	}

	/// <summary>What the file of the map itself, without its levels, cannot hold under a name.</summary>
	/// <param name="name">The name or path.</param>
	/// <returns>One phrase for each kind of thing; none when nothing is lost.</returns>
	public List<string> MapLost(string name)
	{
		var lost = new List<string>();
		if (GMap is not { } map || (KeepsFormat(name) ? map.Own : GoPath.Ext(name).Equals(FileTypes.Map, StringComparison.OrdinalIgnoreCase)))
			return lost;
		if (!map.About.IsEmpty)
			lost.Add("what the map says about itself");
		if (!map.Defaults.IsEmpty)
			lost.Add($"map settings ({map.Defaults})");
		if (map.Zones.Count > 0)
			lost.Add(LevelSpots.Phrase([.. map.Zones.Select(zone => zone.Name)], "zone", "zones"));
		if (map.Marks.Count > 0)
			lost.Add(LevelSpots.Phrase([.. map.Marks.Select(mark => mark.Name)], "mark", "marks"));
		if (map.Floors.Count > 0)
			lost.Add(LevelSpots.Phrase([.. map.Floors.Keys.Select(floor => floor.ToString(CultureInfo.InvariantCulture))], "floor", "floors"));
		return lost;
	}

	private bool KeepsFormat(string name) => GoPath.Ext(name).Equals(GoPath.Ext(Path == "" ? Name : Path), StringComparison.OrdinalIgnoreCase);

	private int MemberAt(double x, double y)
	{
		if (_places is null || !ReferenceEquals(_placesOf, Members) || _placesCount != Members.Count)
		{
			(_places, _placesOf, _placesCount) = ([], Members, Members.Count);
			for (var index = 0; index < Members.Count; index++)
				_places.TryAdd((Members[index].X, Members[index].Y), index);
		}
		return _places.TryGetValue(((int)Math.Floor(x / MemberSize), (int)Math.Floor(y / MemberSize)), out var found) && Members[found].Level is not null ? found : -1;
	}

	private Dictionary<(int X, int Y), int>? _places;
	private List<GMapCell>? _placesOf;
	private int _placesCount;

	/// <summary>Serialises the level without writing it.</summary>
	public byte[] Data() => GMap is not null ? GMap.SaveText() : LevelFormat.Encode(Level);

	/// <summary>Changes the tileset by file name, or to the default when it is empty; false when the picture does not exist.</summary>
	public bool SetTileset(string name)
	{
		if (name == "")
		{
			PassTileset("");
			TilesetName = Level.TilesetName = "";
			Dirty = true;
			LoadTileset();
			Touch();
			return true;
		}
		var picture = TilesetPicture(name);
		if (picture is null)
			return false;
		if (GMap is { Own: true } map && AptFormat.Is(name))
		{
			map.SetTileset(name);
			Dirty = true;
			_layerTileset = (-1, -1, null);
			Touch();
			return true;
		}
		PassTileset(name);
		TilesetName = name;
		_ownTileset = null;
		Tileset = picture;
		Level.TilesetName = name;
		Dirty = true;
		Touch();
		return true;
	}

	/// <summary>Gives a picture to the map and to those of its levels that used the one before; levels with another one keep it.</summary>
	private void PassTileset(string name)
	{
		if (GMap is not { } map)
			return;
		var named = map.Own && map.Tileset() != "";
		foreach (var level in Members.Concat(_floors.Values.SelectMany(floor => floor.Members)).Select(member => member.Level).OfType<Level>().Where(level => level.Own))
			if (level.TilesetName == "" ? !named : level.TilesetName.Equals(TilesetName, StringComparison.OrdinalIgnoreCase))
				level.TilesetName = name;
		if (named)
			map.SetTileset(name);
		_layerTileset = (-1, -1, null);
	}

	/// <summary>Loads the tileset picture again without marking the level changed.</summary>
	public void ReloadTileset()
	{
		if (_ownTileset is not null)
			TilesetName = _ownTileset;
		LoadTileset();
		Touch();
	}

	/// <summary>The source rectangle of a tile index in the tileset.</summary>
	public RectI TileRect(int index) => TileRect(index, Tileset);

	/// <summary>The number of tile indices per tileset row; terrain fixes it at 128 whatever the picture's width.</summary>
	public int TileColumns() => TileColumns(Tileset);

	/// <summary>Moves a number of steps along the zoom steps from the one nearest to a zoom.</summary>
	public static double ZoomStep(double zoom, int delta) => ZoomSteps[Math.Max(0, Math.Min(ZoomSteps.Length - 1, ZoomIndex(zoom) + delta))];

	/// <summary>The position among the zoom steps of the one nearest to a zoom.</summary>
	public static int ZoomIndex(double zoom)
	{
		var best = 0;
		for (var index = 0; index < ZoomSteps.Length; index++)
			if (Math.Abs(ZoomSteps[index] - zoom) < Math.Abs(ZoomSteps[best] - zoom))
				best = index;
		return best;
	}

	/// <summary>Converts a length in level pixels to screen pixels.</summary>
	public static int Scaled(int value, double zoom) => GoMath.RoundToInt(value * zoom);

	/// <summary>Converts a rectangle in level pixels to screen pixels.</summary>
	public static RectI ScaledRect(RectI rect, double zoom) => RectI.From(Scaled(rect.Min.X, zoom), Scaled(rect.Min.Y, zoom), Scaled(rect.Max.X, zoom), Scaled(rect.Max.Y, zoom));

	/// <summary>Converts a canvas position to level tiles, following the terrain surface.</summary>
	public (double X, double Y) LevelPoint(int pixelX, int pixelY)
	{
		var zoom = Scale;
		var x = (pixelX - PanX) / (16 * zoom);
		var y = (pixelY - PanY) / (16 * zoom);
		if (Terrain() is { } terrain)
			y = terrain.RowAt(x, y);
		return (x, y);
	}

	/// <summary>The screen offset of a level position from the level origin, lifted by the terrain at the height position.</summary>
	public PointI SurfacePoint(double x, double y, double heightX, double heightY)
	{
		var zoom = 16 * Scale;
		var lift = Terrain() is { } terrain ? terrain.SurfaceHeight(heightX, heightY) : 0.0;
		return new PointI(GoMath.RoundToInt(x * zoom), GoMath.RoundToInt((y - lift) * zoom));
	}

	/// <summary>The interpolated terrain height at world pixels.</summary>
	public double TerrainHeightAt(int pixelX, int pixelY)
	{
		if (GMap is { Width: > 0, Height: > 0 } map)
			return map.MemberHeight(0, 0, pixelX, pixelY);
		if (Level.Heights is null)
			return 0;
		var fx = pixelX / 128.0;
		var fy = pixelY / 128.0;
		var x0 = (int)Math.Floor(fx);
		var y0 = (int)Math.Floor(fy);
		if (x0 > 7)
			x0 = 7;
		if (y0 > 7)
			y0 = 7;
		var tx = fx - x0;
		var ty = fy - y0;
		double Height(int x, int y) => x < 0 || y < 0 || x > 8 || y > 8 ? 0 : Level.Heights![y * 9 + x];
		return (Height(x0, y0) * (1 - tx) + Height(x0 + 1, y0) * tx) * (1 - ty) + (Height(x0, y0 + 1) * (1 - tx) + Height(x0 + 1, y0 + 1) * tx) * ty;
	}

	/// <summary>The vertical pixel offset used to warp a tile.</summary>
	public int TerrainOffset(int tileX, int tileY) => Terrain() is null ? 0 : -GoMath.RoundToInt(TerrainHeightAt(tileX * 16 + 8, tileY * 16 + 16) * 16);

	/// <summary>Invalidates the cached level bitmaps.</summary>
	public void Touch() => _revision++;

	/// <summary>Captures the current state for undo.</summary>
	public void Snapshot()
	{
		_undo.Add(State());
		if (_undo.Count > 100)
			_undo.RemoveRange(0, _undo.Count - 100);
		_redo.Clear();
	}

	/// <summary>Restores the previous state; false when there is none.</summary>
	public bool Undo()
	{
		if (_undo.Count == 0)
			return false;
		var snapshot = _undo[^1];
		_undo.RemoveAt(_undo.Count - 1);
		SwapTo(snapshot.Floor);
		_redo.Add(State());
		Restore(snapshot);
		Dirty = true;
		Touch();
		return true;
	}

	/// <summary>Restores an undone state; false when there is none.</summary>
	public bool Redo()
	{
		if (_redo.Count == 0)
			return false;
		var snapshot = _redo[^1];
		_redo.RemoveAt(_redo.Count - 1);
		SwapTo(snapshot.Floor);
		_undo.Add(State());
		Restore(snapshot);
		Dirty = true;
		Touch();
		return true;
	}

	/// <summary>The number of undo and redo steps available.</summary>
	public (int Undo, int Redo) History() => (_undo.Count, _redo.Count);

	/// <summary>Forgets every undo and redo step.</summary>
	public void ClearHistory()
	{
		_undo.Clear();
		_redo.Clear();
	}

	/// <summary>A copy of the document for drawing the given layers at a pan offset without touching the open view; null layers keeps the shown ones.</summary>
	public LevelDocument View(int panX, int panY, int[]? layers)
	{
		var view = (LevelDocument)MemberwiseClone();
		view.PanX = panX;
		view.PanY = panY;
		view.Zoom = 1;
		if (layers is not null)
		{
			view.Visible = new bool[8];
			foreach (var layer in layers)
				if (layer >= 0 && layer < view.Visible.Length)
					view.Visible[layer] = true;
		}
		return view;
	}

	/// <summary>The tiles of the brush whose first one is given, turned as set, and how many are in a row.</summary>
	private (int[] Tiles, int Width) Brush(int tile)
	{
		var width = Math.Max(1, BrushW);
		var perRow = TileColumns();
		return TileTurn.Whole([.. Enumerable.Range(0, width * Math.Max(1, BrushH)).Select(at => tile < 0 ? tile : tile + at % width + at / width * perRow)], width, Turn);
	}

	/// <summary>Sets a brush-shaped block of tiles with its corner at a tile.</summary>
	public void Paint(int tileX, int tileY, int tile)
	{
		var (tiles, across) = Brush(tile);
		for (var at = 0; at < tiles.Length; at++)
		{
			var (x, y) = (tileX + at % across, tileY + at / across);
			if (tiles[at] >= 0 && Layer == 0)
				Holes.Remove(y * Level.Width + x);
			Level.SetTile(Layer, x, y, Held(tiles[at], x, y));
		}
		Dirty = true;
		Touch();
	}

	/// <summary>Clears a brush-shaped block.</summary>
	public void Erase(int tileX, int tileY) => Paint(tileX, tileY, -1);

	/// <summary>Flood fills the active layer from a tile; a brush of several tiles is repeated.</summary>
	public void Fill(int tileX, int tileY, int tile)
	{
		var (tiles, across) = Brush(tile);
		Fill(tileX, tileY, tiles, across);
	}

	/// <summary>Flood fills the active layer from a tile with a block of tiles that is repeated from there on.</summary>
	/// <param name="tileX">The column to begin at.</param>
	/// <param name="tileY">The row to begin at.</param>
	/// <param name="tiles">The tiles of the block, row by row.</param>
	/// <param name="across">How many tiles are in a row of the block.</param>
	public void Fill(int tileX, int tileY, int[] tiles, int across)
	{
		if (tileX < 0 || tileY < 0 || tileX >= Level.Width || tileY >= Level.Height)
			return;
		var target = Level.GetTile(Layer, tileX, tileY);
		if (tiles.All(tile => Held(tile, tileX, tileY) == target))
			return;
		var down = tiles.Length / across;
		var seen = new HashSet<(int X, int Y)>();
		var stack = new Stack<(int X, int Y)>();
		stack.Push((tileX, tileY));
		while (stack.Count > 0)
		{
			var (x, y) = stack.Pop();
			if (x < 0 || y < 0 || x >= Level.Width || y >= Level.Height || Level.GetTile(Layer, x, y) != target || !seen.Add((x, y)))
				continue;
			var tile = tiles[((y - tileY) % down + down) % down * across + ((x - tileX) % across + across) % across];
			if (tile >= 0 && Layer == 0)
				Holes.Remove(y * Level.Width + x);
			Level.SetTile(Layer, x, y, Held(tile, x, y));
			stack.Push((x + 1, y));
			stack.Push((x - 1, y));
			stack.Push((x, y + 1));
			stack.Push((x, y - 1));
		}
		Dirty = true;
		Touch();
	}

	/// <summary>Converts a canvas position to a tile and tells whether it is inside the level.</summary>
	public (int X, int Y, bool Inside) SelectedTileCoords(int pixelX, int pixelY)
	{
		var (x, y) = LevelPoint(pixelX, pixelY);
		var tileX = (int)Math.Floor(x);
		var tileY = (int)Math.Floor(y);
		return (tileX, tileY, tileX >= 0 && tileY >= 0 && tileX < Level.Width && tileY < Level.Height);
	}

	/// <summary>Centres the level in a viewport.</summary>
	public void CenterView(int width, int height)
	{
		PanX = (width - Scaled(Level.Width * 16, Scale)) / 2;
		PanY = (height - Scaled(Level.Height * 16, Scale)) / 2;
	}

	/// <summary>Changes the zoom by steps and keeps the level point under a screen position still.</summary>
	public void ZoomAt(int delta, int anchorX, int anchorY)
	{
		var old = Scale;
		var zoom = ZoomStep(old, delta);
		if (zoom == old)
			return;
		PanX = anchorX - Scaled(anchorX - PanX, zoom / old);
		PanY = anchorY - Scaled(anchorY - PanY, zoom / old);
		Zoom = zoom;
	}

	/// <summary>Changes the zoom by steps and keeps the viewport centre still.</summary>
	public void ZoomBy(int delta, int width, int height) => ZoomAt(delta, width / 2, height / 2);

	/// <summary>Appends an object and marks the document changed.</summary>
	public void AddObject(LevelObject item)
	{
		if (item.Type == LevelObjectKind.Spot)
			item.Spot = LevelSpots.FreeName(ObjectsBeside(item.X, item.Y), item.Spot);
		else if (item.Type == LevelObjectKind.Area || item.Name != "")
			item.Name = LevelSpots.FreeName(ObjectsBeside(item.X, item.Y), item.Name, item.Type);
		KeepInside(item);
		Level.AddObject(item);
		Dirty = true;
		Touch();
	}

	/// <summary>The edges in tiles of the level at a place: the document's own, or on a map those of the level there.</summary>
	/// <param name="x">The place, horizontally.</param>
	/// <param name="y">The place, vertically.</param>
	/// <returns>The edges.</returns>
	public RectI LevelEdges(double x, double y) => GMap is null ? RectI.From(0, 0, Level.Width, Level.Height) : RectI.From(0, 0, MemberSize, MemberSize).Add(new PointI((int)(x / MemberSize) * MemberSize, (int)(y / MemberSize) * MemberSize));

	/// <summary>Moves an area back so that it does not reach over the edge of its level.</summary>
	/// <param name="item">The object; only areas are moved.</param>
	/// <returns>True when it was moved.</returns>
	public bool KeepInside(LevelObject item)
	{
		if (item.Type != LevelObjectKind.Area)
			return false;
		var edges = LevelEdges(item.X, item.Y);
		var before = (item.X, item.Y, item.Width, item.Height);
		(item.Width, item.Height) = (Math.Clamp(item.Width, 1, edges.Dx), Math.Clamp(item.Height, 1, edges.Dy));
		(item.X, item.Y) = (Math.Clamp(item.X, edges.Min.X, edges.Max.X - item.Width), Math.Clamp(item.Y, edges.Min.Y, edges.Max.Y - item.Height));
		return before != (item.X, item.Y, item.Width, item.Height);
	}

	/// <summary>How many layers hold tiles; at least 1.</summary>
	public int NonEmptyLayers()
	{
		var count = Level.Layers.Count(layer => layer.Tiles.Any(tile => tile >= 0));
		return count == 0 ? 1 : count;
	}

	/// <summary>Returns an object where its created script moves it, leaving the saved position unchanged.</summary>
	public LevelObject Placed(LevelObject item) => Art.Placed(item, GMap is not null ? MemberSize : 0);

	/// <summary>The screen point of an object's position inside a viewport that starts at its top left corner.</summary>
	public PointI ObjectOrigin(LevelObject item, PointI viewportMin, double zoom)
	{
		item = Placed(item);
		return new PointI(viewportMin.X + PanX + Scaled((int)(item.X * 16), zoom), viewportMin.Y + PanY + Scaled((int)(item.Y * 16), zoom) + Scaled(TerrainOffset((int)item.X, (int)item.Y), zoom));
	}

	/// <summary>The tile under a point of the tileset palette, or -1.</summary>
	public int TileIndexAt(int x, int y, int zoom, int scroll)
	{
		if (Tileset is null || zoom < 1)
			return -1;
		var tileX = (x + scroll) / (16 * zoom);
		var tileY = y / (16 * zoom);
		if (tileX < 0 || tileY < 0)
			return -1;
		if (tileX >= Tileset.Width / 16 || tileY >= Tileset.Height / 16)
			return -1;
		return tileY * TileColumns() + tileX;
	}

	private static LevelDocument LoadMap(AssetCatalog assets, LevelArt art, byte[] data, string name)
	{
		var map = GMap.Parse(data);
		var (level, cells) = NewMapLevel(map);
		var document = new LevelDocument(assets, art, level, name) { GMap = map, Members = cells };
		foreach (var floor in map.Floors.Keys)
			document.BuildFloor(map, floor);
		document.LoadTileset();
		return document;
	}

	private PixelImage? TilesetPicture(string name) => AptFormat.Is(name) && !AnyOwn ? null : Assets.TilesetPicture(name);

	private void LoadTileset()
	{
		Tileset = TilesetPicture(TilesetFile) ?? TilesetPicture(Assets.DefaultTileset);
		_layerTileset = (-1, -1, null);
		_ownTileset = null;
		ApplyTiledefs();
	}

	private HistoryState State() => new(Floor, Level.Clone(), GMap?.Clone(), Selected, Layer, [.. Holes], [.. Members.Select(member => member.Level is { } level ? (level.Settings, level.Tilesets, level.Layers.Select(layer => layer.Look).ToList()) : ((LevelSettings, IReadOnlyList<ExtraTileset>, List<LayerLook>)?)null)]);

	private void Restore(HistoryState snapshot)
	{
		snapshot.Level.SourceFormat = Level.SourceFormat;
		Level = snapshot.Level;
		Selected = snapshot.Selected;
		Layer = snapshot.Layer;
		Holes = snapshot.Holes;
		for (var index = 0; index < Members.Count && index < snapshot.Members.Count; index++)
		{
			if (Members[index].Level is not { } member || snapshot.Members[index] is not { } old)
				continue;
			(member.Settings, member.Tilesets) = (old.Settings, old.Tilesets);
			member.EnsureLayer(old.Looks.Count - 1);
			for (var layer = 0; layer < member.Layers.Count; layer++)
				member.Layers[layer].Look = layer < old.Looks.Count ? old.Looks[layer] : LayerLook.Plain;
		}
		if (snapshot.Terrain is { } terrain)
		{
			terrain.Own = GMap?.Own ?? terrain.Own;
			GMap = terrain;
		}
	}

	private sealed record HistoryState(int Floor, Level Level, GMap? Terrain, int Selected, int Layer, HashSet<int> Holes, List<(LevelSettings Settings, IReadOnlyList<ExtraTileset> Tilesets, List<LayerLook> Looks)?> Members);
}
