using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Alpaxis.Forge.Formats;
using Alpaxis.Forge.Geometry;
using Alpaxis.Forge.Text;
using Alpaxis.Forge.Theme;
using Alpaxis.Forge.UI.Toolkit;

namespace Alpaxis.Forge.UI.App;

public sealed partial class ForgeEditor
{
	private static readonly string[] PackagePlatforms = [UpdatePackage.AnyPlatform, "win", "linux", "android"];
	private RectI _packageList;

	private void DrawPackage(UiContext c, RectI r, PackageTab tab)
	{
		var side = RectI.From(r.Max.X - Math.Min(c.Dp(340), r.Dx / 2), r.Min.Y, r.Max.X, r.Max.Y);
		DrawPackageFiles(c, RectI.From(r.Min.X, r.Min.Y, side.Min.X, r.Max.Y), tab);
		DrawPackageSide(c, side, tab);
	}

	private void DrawPackageFiles(UiContext c, RectI r, PackageTab tab)
	{
		var files = tab.Package.Files;
		var bar = RectI.From(r.Min.X, r.Min.Y, r.Max.X, r.Min.Y + c.Dp(36));
		c.Fill(bar, c.Th.PanelHeader);
		c.Fill(RectI.From(bar.Min.X, bar.Max.Y - 1, bar.Max.X, bar.Max.Y), c.Th.Border);
		var place = RectI.From(bar.Min.X + c.Dp(8), bar.Min.Y + c.Dp(6), bar.Max.X, bar.Max.Y - c.Dp(7));
		List<(string, string, string, Action)> buttons = [("package.add", "Add Files...", "Files dropped on the list are added too", () => PickPackageFiles(tab))];
		if (Host.CanChooseFolder)
			buttons.Add(("package.addFolder", "Add Folder...", "All files in a folder and the folders inside it", () => PickPackageFolder(tab)));
		buttons.Add(("package.old", "Open .gupd...", "Opens an older package in the new format; the older file stays", PickOldPackage));
		if (tab.Marked.Count > 0)
		{
			var readable = tab.Marked.All(index => files[index].Readable);
			buttons.Add(("package.encrypt", readable ? "Encrypt" : "Don't Encrypt", readable ? "Encrypts the selected files on the player's disk, so only the game can open them" : "Leaves the selected files as they are on the player's disk, so players can open and edit them (NOENCRYPT)", () => ChangeMarked(tab, file => file with { Readable = !readable && file.Signature is null })));
			buttons.Add(("package.license", "License...", "A text players get with the selected files and can always open", () => AskLicense(tab)));
			buttons.Add(("package.folder", "Move To...", "Changes the folder on the server", () => AskPackageFolder(tab)));
			if (tab.Marked.Count == 1)
				buttons.Add(("package.program", "Program...", "Makes it the game program itself, which only login servers offer", () => AskSignature(tab)));
			buttons.Add(("package.remove", "Remove", "Takes the marked files out of the package", () => RemoveMarked(tab)));
		}
		c.WithClip(bar, () => DrawButtons(c, place, [.. buttons]));
		files = tab.Package.Files;
		var foot = RectI.From(r.Min.X, r.Max.Y - c.Dp(24), r.Max.X, r.Max.Y);
		var list = RectI.From(r.Min.X, bar.Max.Y, r.Max.X, foot.Min.Y);
		_packageList = list;
		c.MarkRect("package.files", list);
		c.Fill(list, c.Th.PanelDark);
		c.Fill(foot, c.Th.PanelHeader);
		var open = files.Count(file => file.Readable);
		OneLine(c, RectI.From(foot.Min.X + c.Dp(10), foot.Min.Y, foot.Max.X, foot.Max.Y), string.Create(CultureInfo.InvariantCulture, $"{files.Count} {(files.Count == 1 ? "file" : "files")}") + (open > 0 ? string.Create(CultureInfo.InvariantCulture, $", {open} not encrypted") : "") + (tab.Marked.Count > 0 ? string.Create(CultureInfo.InvariantCulture, $", {tab.Marked.Count} marked") : ""), c.Metrics.SmallSize, c.Th.TextDim);
		if (files.Count == 0)
		{
			c.Text(list.Inset(c.Dp(14)), "Drop files or folders here, or add them with a right-click in the explorer.", c.Metrics.BodySize, c.Th.TextDim, TextAlign.Start);
			return;
		}
		var rows = new List<(int File, bool Head)>(files.Count + 8);
		for (var index = 0; index < files.Count; index++)
		{
			if (index == 0 || files[index].Folder != files[index - 1].Folder)
				rows.Add((index, true));
			rows.Add((index, false));
		}
		var height = c.Dp(21);
		c.WithClip(list, () =>
		{
			for (var number = Math.Max(0, tab.Scroll.Offset / height); number < rows.Count; number++)
			{
				var row = RectI.From(list.Min.X, list.Min.Y + number * height - tab.Scroll.Offset, list.Max.X - c.BarWidth, list.Min.Y + (number + 1) * height - tab.Scroll.Offset);
				if (row.Min.Y >= list.Max.Y)
					break;
				DrawPackageRow(c, tab, rows[number].File, rows[number].Head, row, row.Intersect(list));
			}
		});
		ScrollBar(c, "package.bar", list, tab.Scroll, rows.Count * height);
	}

	private void DrawPackageRow(UiContext c, PackageTab tab, int index, bool head, RectI row, RectI seen)
	{
		var files = tab.Package.Files;
		var file = files[index];
		var id = head ? "package.head:" + file.Folder : "package.file:" + file.Name;
		c.MarkRect(id, seen);
		var info = Area("package.row:" + (head ? "h" : "") + index.ToString(CultureInfo.InvariantCulture)).Update(c.Frame, seen, PointerCursor.Pointer);
		if (!head && tab.Marked.Contains(index))
			c.Fill(row, c.Th.SelectionBg);
		else if (info.Hover)
			c.Fill(row, c.Th.PanelRaised);
		var note = head ? "" : file.Signature is not null ? "game program" : (file.Readable ? "not encrypted" : "encrypted") + (file.License == "" ? "" : ", " + GoPath.Base(file.License));
		var room = note == "" ? c.Dp(10) : Math.Min(row.Dx / 2, c.Measure(note, c.Metrics.SmallSize, c.Metrics.FontName, 1 << 20, TextAlign.Start).X + c.Dp(20));
		OneLine(c, RectI.From(row.Min.X + c.Dp(head ? 10 : 26), row.Min.Y, row.Max.X - Math.Max(c.Dp(90), room), row.Max.Y), !head ? file.Name == "" ? "No file, only its version" : file.Name : file.Folder == "" ? "No folder" : file.Folder, c.Metrics.BodySize, head ? c.Th.TextDim : c.Th.Text);
		if (note != "")
			c.TextMid(RectI.From(row.Min.X, row.Min.Y, row.Max.X - c.Dp(10), row.Max.Y), note, c.Metrics.SmallSize, tab.Marked.Contains(index) ? c.Th.Text : c.Th.TextDim, TextAlign.End);
		if (!info.Clicked)
			return;
		c.Frame.Focus(this);
		var last = index;
		while (head && last + 1 < files.Count && files[last + 1].Folder == file.Folder)
			last++;
		var marks = !head && info.Shift && tab.Anchor < files.Count ? Enumerable.Range(Math.Min(tab.Anchor, index), Math.Abs(tab.Anchor - index) + 1) : Enumerable.Range(index, last - index + 1);
		if (!info.Ctrl)
			tab.Marked.Clear();
		if (info.Ctrl && !head && tab.Marked.Remove(index))
			return;
		tab.Marked.UnionWith(marks);
		tab.Anchor = info.Shift ? tab.Anchor : index;
		c.Invalidate();
	}

	private void ChangeMarked(PackageTab tab, Func<PackageFile, PackageFile> change) => ChangePackage(tab, "", tab.Package with { Files = [.. tab.Package.Files.Select((file, index) => tab.Marked.Contains(index) ? change(file) : file)] });

	private void RemoveMarked(PackageTab tab)
	{
		if (tab.Marked.Count > 0)
			ChangePackage(tab, "", tab.Package with { Files = [.. tab.Package.Files.Where((_, index) => !tab.Marked.Contains(index))] });
	}

	private void AskPackageFolder(PackageTab tab) => AskText("Folder on the Server", "Move", [("Folder", tab.Package.Files[tab.Marked.Min()].Folder)], texts =>
	{
		var folder = CleanFolder(texts[0]);
		var (moved, left) = (tab.Package.Files.Where((_, index) => tab.Marked.Contains(index)).Select(file => file with { Folder = folder }).ToList(), tab.Package.Files.Where((_, index) => !tab.Marked.Contains(index)).ToList());
		var at = left.FindLastIndex(file => file.Folder == folder);
		left.InsertRange(at < 0 ? left.Count : at + 1, moved);
		ChangePackage(tab, "", tab.Package with { Files = left });
		return "";
	});

	private void AskSignature(PackageTab tab) => AskText("Game Program", "Apply", [("Signature", tab.Package.Files[tab.Marked.Min()].Signature ?? "")], texts =>
	{
		ChangeMarked(tab, file => file with { Signature = texts[0].Trim() is { Length: > 0 } signature ? signature : null, Readable = false, License = "" });
		return "";
	});

	/// <summary>Asks for the license of the marked files; an empty text takes it away.</summary>
	private void AskLicense(PackageTab tab)
	{
		var first = tab.Package.Files[tab.Marked.Min()];
		AskText("License", "Apply", [("File on the server, empty for none", first.License != "" ? first.License : (first.Folder == "" ? "levels" : first.Folder) + "/LICENSE.txt")], texts =>
		{
			var license = CleanFolder(texts[0]);
			if (license != "" && PackageLicense.PathProblem(license) is { Length: > 0 } wrong)
				return wrong;
			ChangeMarked(tab, file => file.Signature is null ? file with { License = license } : file);
			return "";
		});
	}

	private void DrawPackageSide(UiContext c, RectI r, PackageTab tab)
	{
		c.MarkRect("package.side", r);
		c.Fill(r, c.Th.Panel);
		c.Fill(RectI.From(r.Min.X, r.Min.Y, r.Min.X + 1, r.Max.Y), c.Th.Border);
		var foot = RectI.From(r.Min.X + 1, r.Max.Y - c.Dp(36), r.Max.X, r.Max.Y);
		var view = RectI.From(r.Min.X + 1, r.Min.Y, r.Max.X, foot.Min.Y);
		var package = tab.Package;
		var y = view.Min.Y + c.Dp(10) - tab.Side.Offset;
		RectI Row(string label, int height = 24)
		{
			var row = RectI.From(view.Min.X + c.Dp(10), y, view.Max.X - c.Dp(8) - c.BarWidth, y + c.Dp(height));
			y = row.Max.Y + c.Dp(6);
			if (label == "")
				return row;
			c.TextMid(RectI.From(row.Min.X, row.Min.Y, row.Max.X, row.Min.Y + c.Dp(24)), label, c.Metrics.BodySize, c.Th.Text, TextAlign.Start);
			return RectI.From(row.Min.X + c.Dp(84), row.Min.Y, row.Max.X, row.Max.Y);
		}
		static List<string> Words(string text) => [.. text.Split(',').Select(word => word.Trim()).Where(word => word != "")];
		c.WithClip(view, () =>
		{
			LevelField(c, "package.name", Row("Name"), package.Name, "Public heads", text => () => ChangePackage(tab, "name", package with { Name = text.Trim() }));
			var version = Row("Version");
			var raise = RectI.From(version.Max.X - c.Dp(34), version.Min.Y, version.Max.X, version.Max.Y);
			LevelField(c, "package.version", RectI.From(version.Min.X, version.Min.Y, raise.Min.X - c.Dp(4), version.Max.Y), GoNumber.FormatPlain(package.Version), "1", text => double.TryParse(text, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var number) ? () => ChangePackage(tab, "version", package with { Version = number }) : null);
			c.MarkRect("package.raise", raise);
			if (c.Button(Bs("package.raise"), raise, "+1", new ButtonOptions { Kind = ButtonKind.Toolbar, Tooltip = "Players get changed files only with a higher version" }))
				ChangePackage(tab, "", package with { Version = Math.Floor(package.Version) + 1 });
			var modes = UpdatePackage.Modes.ToList();
			DropdownButton(c, "package.mode", Row("Mode"), package.Mode, modes, modes.IndexOf(package.Mode), at => ChangePackage(tab, "", tab.Package with { Mode = modes[at] }));
			List<string> platforms = [.. PackagePlatforms.Append(package.Platform).Distinct()];
			DropdownButton(c, "package.platform", Row("Platform"), package.Platform, platforms, platforms.IndexOf(package.Platform), at => ChangePackage(tab, "", tab.Package with { Platform = platforms[at] }));
			if (c.Checkbox(Bs("package.readable"), Row("", 20), "Don't encrypt files (NOENCRYPT)", tab.Readable) is var plain && plain != tab.Readable)
			{
				tab.Readable = plain;
				ShowPackage(tab);
			}
			if (c.Checkbox(Bs("package.contents"), Row("", 20), "Compare contents instead of file times", package.ByContents) is var contents && contents != package.ByContents)
				ChangePackage(tab, "", package with { ByContents = contents });
			LevelField(c, "package.includes", Row("Includes"), string.Join(", ", package.Includes), "menus.apu, sounds.apu", text => () => ChangePackage(tab, "includes", package with { Includes = Words(text) }));
			LevelField(c, "package.accounts", Row("Accounts"), string.Join(", ", package.Accounts), "Everyone", text => () => ChangePackage(tab, "accounts", package with { Accounts = Words(text) }));
			PackageBox(c, "package.description", Row("Description", 110), tab.Description, package.Description, view, text => ChangePackage(tab, "description", tab.Package with { Description = text }));
			PackageBox(c, "package.flags", Row("Flags", 64), tab.Flags, string.Join('\n', package.Flags.Select(flag => flag.Key + "=" + flag.Value)), view, text => ChangePackage(tab, "flags", tab.Package with { Flags = FlagsOf(text) }));
			c.TextMid(Row("", 16), "Values for scripts, one in a line: color=red", c.Metrics.SmallSize, c.Th.TextDim, TextAlign.Start);
		});
		ScrollBar(c, "package.sideBar", view, tab.Side, y + tab.Side.Offset - view.Min.Y);
		c.Fill(foot, c.Th.PanelHeader);
		c.Fill(RectI.From(foot.Min.X, foot.Min.Y, foot.Max.X, foot.Min.Y + 1), c.Th.Border);
		DrawButtons(c, RectI.From(foot.Min.X + c.Dp(8), foot.Min.Y + c.Dp(7), foot.Max.X, foot.Max.Y - c.Dp(6)), ("package.check", "Check", "Looks for missing files and what clients refuse", () => CheckPackage(tab)));
	}

	private static List<(string, string)> FlagsOf(string text) => [.. ApxText.Lines(text).Where(line => line.Trim() != "").Select(line => line.IndexOf('=', StringComparison.Ordinal) is >= 0 and var cut ? (line[..cut].Trim(), line[(cut + 1)..]) : (line.Trim(), ""))];

	/// <summary>Draws a field with several lines that changes the package while it is typed in.</summary>
	private void PackageBox(UiContext c, string id, RectI r, CodeEditorState state, string now, RectI view, Action<string> change)
	{
		var focused = c.Frame.IsFocused(state);
		if (!focused && state.Text != now)
			state.SetText(now);
		c.MarkRect(id, r);
		var before = state.Text;
		DrawBox(c, r, state);
		if (state.Text != before)
			change(state.Text);
		if (state.ScrollRoom > 0 && Area(id + ".wheel").UpdateScroll(c.Frame, r.Intersect(view)) is not 0 and var turned)
			state.ScrollY = Clamp(state.ScrollY + turned, 0, state.ScrollRoom);
	}
}
