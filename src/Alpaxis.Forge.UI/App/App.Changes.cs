using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Alpaxis.Forge.Assets;
using Alpaxis.Forge.Formats;
using Alpaxis.Forge.Geometry;
using Alpaxis.Forge.Levels;
using Alpaxis.Forge.Remote;
using Alpaxis.Forge.Text;
using Alpaxis.Forge.Theme;
using Alpaxis.Forge.UI.Toolkit;

namespace Alpaxis.Forge.UI.App;

public sealed partial class ForgeEditor
{
	private const int EqualAround = 3;

	/// <summary>A document beside an older version of its file.</summary>
	private sealed class ChangeView
	{
		public required Doc Doc { get; init; }

		/// <summary>The files that differ, with their lines then and now and the rows to show; a row without a line stands for equal ones left out.</summary>
		public List<(string Name, string[] Before, string[] After, List<LineChange> Rows)>? Files { get; set; }
		public required string Against { get; set; }
		public string Problem { get; set; } = "";
		public PickedFile? Chosen { get; set; }
		public int Shift { get; set; }
		public int ShiftFrom { get; set; }

		/// <summary>The width of the longest line shown, in pixels; -1 until it was measured.</summary>
		public int Widest { get; set; } = -1;
		public ScrollState Scroll { get; } = new();
	}

	/// <summary>Opens a window that shows a document beside its saved file.</summary>
	private void OpenChanges(Doc doc)
	{
		var view = new ChangeView { Doc = doc, Against = SavedName(doc) };
		_floats.RemoveAll(window => window.Kind == "changes" && window.Doc == doc);
		OpenFloat(new FloatWindow { Kind = "changes", Id = "changes:" + NameOf(doc), Server = "", Doc = doc, Title = () => "Changes: " + NameOf(doc), Size = new PointI(860, 460), Least = new PointI(420, 200), Draw = (c, r) => DrawChanges(c, r, view) });
		CompareDoc(view);
	}

	/// <summary>The file of a document in the backup folder of its server; nothing when it was not backed up.</summary>
	private string BackupOf(string path) => ServerPath.TryParse(path, out var server, out var file) && BackupFolders.TryGetValue(server, out var folder) && Path.Combine(folder, file.Replace('/', Path.DirectorySeparatorChar)) is var kept && File.Exists(kept) ? kept : "";

	private const string AsOpened = "As you opened it";

	/// <summary>What the state is called that a document was saved to.</summary>
	private static string SavedName(Doc doc) => doc.Script is { Remote: not null } || IsServerText(PathOf(doc)) ? "On the server" : "Saved file";

	/// <summary>The copy kept when a script or text of a server was opened; empty when there is none.</summary>
	private string OpenedCopy(Doc doc) => Logins is not null && doc.Script is { } script && CopyOf(new EditorCopies(Logins.Folder), script, false) is var path && File.Exists(path) ? path : "";

	/// <summary>Reads what a document was saved to.</summary>
	private async Task<byte[]?> ReadSaved(Doc doc, string path) => doc.Script is { Remote: { } script } sd
		? ByteText.Encode((await OpenServer(sd.Server).ReadScriptAsync(script).ConfigureAwait(true)).Text) : await Storage.ReadAsync(path).ConfigureAwait(true);

	private void CompareDoc(ChangeView view) => Fire(async () =>
	{
		(view.Files, view.Problem, view.Scroll.Offset, view.Shift, view.Widest) = (null, "", 0, 0, -1);
		var files = new List<(string, string[], string[], List<LineChange>)>();
		foreach (var (name, path, now) in PartsOf(view.Doc))
		{
			var before = view.Against switch { AsOpened => OpenedCopy(view.Doc) is { Length: > 0 } copy ? AssetCatalog.TryReadFile(copy) : null, var saved when saved == SavedName(view.Doc) => await ReadSaved(view.Doc, path).ConfigureAwait(true), "Backup" => BackupOf(path) is { Length: > 0 } kept ? AssetCatalog.TryReadFile(kept) : null, _ => path == FileOf(view.Doc) ? view.Chosen?.Content : null };
			if (before is null)
			{
				view.Problem = view.Against == SavedName(view.Doc) ? name + " could not be read" : view.Problem;
				continue;
			}
			var (old, fresh) = (ApxText.Lines(ByteText.Decode(AsWritten(name, before))), ApxText.Lines(ByteText.Decode(now)));
			var rows = await Task.Run(() => Shorten(LineChange.Compare(old, fresh))).ConfigureAwait(true);
			if (rows.Exists(row => !row.Same))
				files.Add((name, old, fresh, rows));
		}
		view.Files = files;
		Host.RequestFrame();
	});

	/// <summary>A level as this program writes it, so that only real changes show; other files stay as they are.</summary>
	private static byte[] AsWritten(string name, byte[] data)
	{
		if (!FileTypes.IsLevel(name))
			return data;
		try
		{
			return LevelFormat.Encode(LevelFormat.Decode(data, name));
		}
		catch (LevelFormatException)
		{
			return data;
		}
	}

	/// <summary>The files a document is saved to with what would be written now; on a map also its levels.</summary>
	private static List<(string Name, string Path, byte[] Now)> PartsOf(Doc doc)
	{
		var path = FileOf(doc);
		if (doc.Script is { } script)
			return [(NameOf(doc), path, ByteText.Encode(script.Editor.Text))];
		if (doc.Gani is { } animation)
			return [(GoPath.Base(path), path, doc.GaniDirty ? animation.Encode() : animation.Raw)];
		if (doc.Level is not { } level)
			return [];
		var parts = new List<(string, string, byte[])> { (GoPath.Base(path), path, level.Data()) };
		for (var index = 0; index < level.Members.Count; index++)
			if (level.Member(index) is { } member)
				parts.Add((level.Members[index].File(), level.Members[index].Path != "" ? level.Members[index].Path : GoPath.Join(GoPath.Dir(path), level.Members[index].File()), LevelFormat.Encode(member)));
		return parts;
	}

	/// <summary>Leaves out equal lines that are not beside a change.</summary>
	private static List<LineChange> Shorten(List<LineChange> rows)
	{
		var near = new bool[rows.Count];
		for (var index = 0; index < rows.Count; index++)
			for (var other = Math.Max(0, index - EqualAround); !rows[index].Same && other <= Math.Min(rows.Count - 1, index + EqualAround); other++)
				near[other] = true;
		var kept = new List<LineChange>();
		for (var index = 0; index < rows.Count; index++)
			if (near[index])
				kept.Add(rows[index]);
			else if (kept.Count == 0 || kept[^1] is not { Before: -1, After: -1 })
				kept.Add(new LineChange(-1, -1, true));
		return kept;
	}

	private void DrawChanges(UiContext c, RectI r, ChangeView view)
	{
		var head = RectI.From(r.Min.X + c.Dp(8), r.Min.Y + c.Dp(5), r.Max.X - c.Dp(8), r.Min.Y + c.Dp(29));
		List<string> choices = [SavedName(view.Doc), .. OpenedCopy(view.Doc) != "" ? new[] { AsOpened } : [], .. BackupOf(FileOf(view.Doc)) != "" ? new[] { "Backup" } : [], .. view.Chosen is { } chosen ? new[] { chosen.Name } : [], "Another file..."];
		c.TextMid(head, "Compare with", c.Metrics.BodySize, c.Th.TextDim, TextAlign.Start);
		var pick = RectI.From(head.Min.X + c.Dp(88), head.Min.Y, head.Min.X + c.Dp(270), head.Max.Y);
		DropdownButton(c, "changes.against", pick, view.Against, choices, choices.IndexOf(view.Against), at => CompareWith(view, choices[at], at == choices.Count - 1));
		var again = RectI.From(head.Max.X - c.Dp(72), head.Min.Y, head.Max.X, head.Max.Y);
		c.MarkRect("changes.again", again);
		if (c.Button(Bs("changes.again"), again, "Refresh", new ButtonOptions { Kind = ButtonKind.Small, Disabled = view.Files is null }))
			CompareDoc(view);
		var files = view.Files ?? [];
		var changed = files.Sum(file => file.Rows.Count(row => !row.Same));
		OneLine(c, RectI.From(pick.Max.X + c.Dp(10), head.Min.Y, again.Min.X - c.Dp(6), head.Max.Y), view.Files is null ? "Comparing..." : view.Problem != "" ? view.Problem : changed == 0 ? "No differences" : changed.ToString(CultureInfo.InvariantCulture) + (changed == 1 ? " line differs" : " lines differ"), c.Metrics.SmallSize, view.Problem != "" ? c.Th.Error : c.Th.TextDim);
		var list = RectI.From(r.Min.X, head.Max.Y + c.Dp(5), r.Max.X, r.Max.Y);
		var height = c.Dp(17);
		var total = files.Sum(file => file.Rows.Count + (files.Count > 1 ? 1 : 0)) * height;
		var turned = Area("changes.scroll").UpdateScroll(c.Frame, list);
		view.Scroll.Offset = Clamp(view.Scroll.Offset + turned, 0, Math.Max(0, total - list.Dy));
		var middle = (list.Min.X + list.Max.X - c.BarWidth) / 2;
		if (view.Widest < 0 && view.Files is not null)
			view.Widest = c.Measure(files.SelectMany(file => file.Rows.SelectMany(row => new[] { row.Before < 0 ? "" : file.Before[row.Before], row.After < 0 ? "" : file.After[row.After] })).MaxBy(line => line.Length) ?? "", c.Metrics.SmallSize, c.Metrics.FontName, 1 << 20, TextAlign.Start).X;
		var move = Area("changes.list").Update(c.Frame, list, PointerCursor.Default);
		if (move.Started)
			view.ShiftFrom = view.Shift;
		if (move.Dragging)
			view.Shift = Clamp(view.ShiftFrom + move.Origin.X - move.Position.X, 0, Math.Max(0, view.Widest + c.Dp(60) - list.Dx / 2));
		c.Fill(list, c.Th.InputBg);
		c.WithClip(list, () =>
		{
			var top = list.Min.Y - view.Scroll.Offset;
			foreach (var (name, before, after, rows) in files)
			{
				if (files.Count > 1)
				{
					var title = RectI.From(list.Min.X, top, list.Max.X, top + height);
					c.Fill(title, c.Th.PanelHeader);
					OneLine(c, RectI.From(title.Min.X + c.Dp(8), title.Min.Y, title.Max.X, title.Max.Y), name, c.Metrics.SmallSize, c.Th.Text);
					top += height;
				}
				for (var index = Math.Max(0, (list.Min.Y - top) / height); index < rows.Count && top + index * height < list.Max.Y; index++)
				{
					var (row, y) = (rows[index], top + index * height);
					var left = RectI.From(list.Min.X, y, middle - 1, y + height);
					var right = RectI.From(middle + 1, y, list.Max.X - c.BarWidth, y + height);
					if (row is { Before: -1, After: -1 })
					{
						c.Fill(RectI.From(left.Min.X, y, right.Max.X, y + height), c.Th.PanelDark);
						c.TextMid(RectI.From(left.Min.X + c.Dp(8), y, right.Max.X, y + height), "...", c.Metrics.SmallSize, c.Th.TextFaint, TextAlign.Start);
						continue;
					}
					var (old, now) = (row.Before < 0 ? null : before[row.Before], row.After < 0 ? null : after[row.After]);
					c.MarkRect("change:" + index.ToString(CultureInfo.InvariantCulture), RectI.From(left.Min.X, y, right.Max.X, y + height));
					DrawChangeSide(c, left, old, row.Before, row.Same ? null : c.Th.Error, now, view.Shift);
					DrawChangeSide(c, right, now, row.After, row.Same ? null : c.Th.Success, old, view.Shift);
				}
				top += rows.Count * height;
			}
			c.Fill(RectI.From(middle - 1, list.Min.Y, middle + 1, list.Max.Y), c.Th.Border);
		});
		ScrollBar(c, "changes.bar", list, view.Scroll, total);
	}

	/// <summary>Draws a line of one side; the part that differs from the other side is colored stronger.</summary>
	private static void DrawChangeSide(UiContext c, RectI r, string? line, int number, Rgba? color, string? other, int shift)
	{
		if (color is { } tint)
			c.Fill(r, line is null ? c.Th.PanelDark : tint.WithAlpha(0x26));
		if (line is null)
			return;
		var text = RectI.From(r.Min.X + c.Dp(44), r.Min.Y, r.Max.X, r.Max.Y);
		c.TextMid(RectI.From(r.Min.X, r.Min.Y, text.Min.X - c.Dp(8), r.Max.Y), (number + 1).ToString(CultureInfo.InvariantCulture), c.Metrics.SmallSize, c.Th.TextFaint, TextAlign.End);
		var (start, end) = (0, line.Length);
		if (color is not null && other is not null)
		{
			while (start < Math.Min(line.Length, other.Length) && line[start] == other[start])
				start++;
			for (var last = other.Length; end > start && last > start && line[end - 1] == other[last - 1]; last--)
				end--;
		}
		int Width(string part) => part == "" ? 0 : c.Measure(part, c.Metrics.SmallSize, c.Metrics.FontName, 1 << 20, TextAlign.Start).X;
		c.WithClip(text, () =>
		{
			var x = text.Min.X - shift;
			var lead = line.Replace("\t", "    ", StringComparison.Ordinal);
			if (color is { } strong && other is not null && end > start)
			{
				var from = Width(line[..start].Replace("\t", "    ", StringComparison.Ordinal));
				c.Fill(RectI.From(x + from, r.Min.Y, x + from + Math.Max(c.Dp(3), Width(line[start..end].Replace("\t", "    ", StringComparison.Ordinal))), r.Max.Y), strong.WithAlpha(0x55));
			}
			c.TextMid(RectI.From(x, r.Min.Y, x + (1 << 15), r.Max.Y), lead, c.Metrics.SmallSize, c.Th.Text, TextAlign.Start);
		});
	}

	private void CompareWith(ChangeView view, string choice, bool other)
	{
		if (!other)
		{
			view.Against = choice;
			CompareDoc(view);
			return;
		}
		Fire(async () =>
		{
			if (await Host.PickFileAsync(GoPath.Ext(FileOf(view.Doc))).ConfigureAwait(true) is not { } chosen)
				return;
			(view.Chosen, view.Against) = (chosen, chosen.Name);
			CompareDoc(view);
		});
	}
}
