using System.Text;
using Alpaxis.Forge.Formats;
using Alpaxis.Forge.Levels;
using Alpaxis.Forge.UI.App;
using Avalonia.Headless.XUnit;
using Avalonia.Input;

namespace Alpaxis.Forge.UI.Tests;

/// <summary>Update packages: the format, the conversion of older ones and their tab.</summary>
public sealed class PackageTests : IDisposable
{
	private const string Heads = "APXPACKAGE 1\npackage \"Public heads\" version=3 mode=required platform=win check=contents\ndescription:\n\tHeads, bodies and hats.\n\n\tOpen them.\nend\naccounts Mara \"b c\"\nflag color \"dark red\"\ninclude menus.apu\nlater \"x y\" a=1:\n\tkept\nend\nfiles levels/heads encrypt=no:\n\thead1.png\n\tcool hat.png\nend\nfiles levels/images/town:\n\tsign.png\nend\nprogram game.exe signature=\"ab+/=\"\nfiles:\n\tend\nend\n";
	private const string Old = "GRPKG001\r\nNAME Caf\u00e9 \u201cheads\u201d\r\nVERSION 2.5\r\nMODE required\r\nPLATFORM win\r\nUSECHECKSUM false\r\nPROTECTOVERWRITE\r\nACCOUNTS Mara,\"b c\"\r\nFLAG color=dark=red\r\nDESCRIPTION\r\nOne\r\n\r\nFILE no.png\r\nDESCRIPTIONEND\r\nSUBPACKAGE Menus.gupd\r\nSUBPACKAGE far.gupd\r\nFILE levels/heads/a.png\r\nFILE levels\\images\\b c.png\r\nFILE levels/heads/d.png\r\nSOMETHING else\r\n";
	private readonly MemoryStorage _files = new();
	private Studio? _studio;

	public void Dispose() => _studio?.Dispose();

	private static byte[] Bytes(string text) => Encoding.UTF8.GetBytes(text);

	private static byte[] OldBytes(string text) => [.. text.Select(letter => letter switch { '\u201c' => (byte)0x93, '\u201d' => (byte)0x94, _ => (byte)letter })];

	private static string Text(byte[] data) => Encoding.UTF8.GetString(data);

	private Studio Open(string settings = "")
	{
		_studio = settings == "" ? new Studio(_files) : new Studio(_files, settings);
		if (_studio.Editor.ShowConfirm)
			_studio.Click("confirm.no");
		return _studio;
	}

	private void Fill(string rect, string text)
	{
		_studio!.Click(rect);
		_studio.Press(PhysicalKey.A, RawInputModifiers.Control);
		_studio.Press(PhysicalKey.Backspace);
		_studio.Type(text);
	}

	[Fact]
	public void A_package_is_written_as_it_was_read()
	{
		var package = ApuFormat.Read(Bytes(Heads));
		Assert.Equal(("Public heads", 3.0, "required", "win", true, "Heads, bodies and hats.\n\nOpen them."), (package.Name, package.Version, package.Mode, package.Platform, package.ByContents, package.Description));
		Assert.Equal(["levels/heads/head1.png", "levels/heads/cool hat.png", "levels/images/town/sign.png", "game.exe", "end"], package.Files.Select(file => file.Path));
		Assert.Equal([true, true, false, false, false], package.Files.Select(file => file.Readable));
		Assert.Equal("ab+/=", package.Files[3].Signature);
		Assert.Equal(["Mara", "b c", "menus.apu"], package.Accounts.Concat(package.Includes));
		Assert.Equal([("color", "dark red")], package.Flags);
		Assert.Equal(Heads, Text(ApuFormat.WriteChecked(package)));
		Assert.Equal("APXPACKAGE 1\npackage \"\"\n", Text(ApuFormat.Write(new UpdatePackage())));
		Assert.Throws<LevelFormatException>(() => ApuFormat.Read(Bytes("APXPACKAGE 2\n")));
		Assert.Throws<LevelFormatException>(() => ApuFormat.Read(Bytes("APXPACKAGE 1\nfiles levels:\n\ta.png\n")));
	}

	[Fact]
	public void Licenses_stay_with_their_files()
	{
		const string sample = "APXPACKAGE 1\npackage \"License sample\" version=1\nfiles levels/heads license=levels/heads/LICENSE.txt:\n\thead_sample1.png\n\thead_sample2.png\nend\nfiles levels/heads:\n\tother.png\nend\nfiles levels/bodies encrypt=no license=\"levels/bodies/Body license.txt\":\n\tbody_sample1.png\nend\nfiles levels/images/town:\n\tsign.png\nend\n";
		var package = ApuFormat.Read(Bytes(sample));
		Assert.Equal(["levels/heads/LICENSE.txt", "levels/heads/LICENSE.txt", "", "levels/bodies/Body license.txt", ""], package.Files.Select(file => file.License));
		Assert.Equal(sample, Text(ApuFormat.WriteChecked(package)));
		Assert.Empty(package.Problems(""));
		Assert.True(package.HasOtherFiles(package with { Files = [.. package.Files.Select(file => file with { License = "" })] }));
		var made = new UpdatePackage().WithLicensed([new("levels/a", "1.png"), new("levels/a", "License.TXT"), new("levels/a/b", "2.png"), new("levels/a/c", "3.png"), new("levels/a/c", "COPYING"), new("levels/ab", "4.png"), new("levels/d", "LICENSE")], out var added, out var licenses);
		Assert.Equal((5, 2), (added, licenses));
		Assert.Equal([("1.png", "levels/a/License.TXT"), ("2.png", "levels/a/License.TXT"), ("3.png", "levels/a/c/COPYING"), ("4.png", ""), ("LICENSE", "")], made.Files.Select(file => (file.Name, file.License)));
		Assert.Equal("levels/a/c/COPYING", made.With([new("levels/a/c", "5.png")], out _).Files.Single(file => file.Name == "5.png").License);
	}

	[Theory]
	[InlineData("levels/heads/LICENSE", true)]
	[InlineData("levels/my heads/read me.MD", true)]
	[InlineData("config/LICENSE", false)]
	[InlineData("levels/../LICENSE", false)]
	[InlineData("levels//LICENSE", false)]
	[InlineData("levels/a./LICENSE", false)]
	[InlineData("levels/ a/LICENSE", false)]
	[InlineData("levels/run.bat", false)]
	[InlineData("levels/caf\u00e9.txt", false)]
	[InlineData("levels/a:b.txt", false)]
	public void The_path_of_a_license_is_checked(string path, bool fine) => Assert.Equal(fine, PackageLicense.PathProblem(path) == "");

	[Fact]
	public void A_license_is_plain_text()
	{
		Assert.Equal("", PackageLicense.ContentProblem(Bytes("Caf\u00e9")));
		Assert.Equal("", PackageLicense.ContentProblem(new byte[PackageLicense.MaxSize].Select(_ => (byte)'a').ToArray()));
		foreach (var wrong in new byte[][] { [], [65, 0], [0xe9, 65], [.. Enumerable.Repeat((byte)'a', PackageLicense.MaxSize + 1)] })
			Assert.NotEqual("", PackageLicense.ContentProblem(wrong));
	}

	[AvaloniaFact]
	public async Task A_license_is_found_in_a_folder_and_can_be_changed()
	{
		foreach (var name in new[] { "heads/1.png", "heads/LICENSE", "heads/more/2.png" })
			_files.Files["w/levels/" + name] = Bytes("text");
		_files.Files["w/levels/a.apu"] = Bytes("APXPACKAGE 1\npackage A version=1\n");
		var studio = Open();
		await studio.Editor.OpenPathAsync("w/levels/a.apu");
		var tab = studio.Editor.ActivePackage()!;
		await studio.Editor.AddToPackageAsync(tab, ["w/levels/heads"]);
		Assert.Equal(["levels/heads/LICENSE", "levels/heads/LICENSE"], tab.Package.Files.Select(file => file.License));
		studio.Click("package.file:2.png");
		studio.Picture("42-package-license");
		studio.Click("package.license");
		studio.Press(PhysicalKey.A, RawInputModifiers.Control);
		studio.Type("levels/run.bat");
		studio.Press(PhysicalKey.Enter);
		Assert.True(studio.Editor.ShowPrompt);
		studio.Press(PhysicalKey.A, RawInputModifiers.Control);
		studio.Type("levels/Other license.txt");
		studio.Press(PhysicalKey.Enter);
		Assert.False(studio.Editor.ShowPrompt);
		studio.Click("mainToolbar:save");
		await studio.WaitAsync(() => !tab.Dirty, "the save");
		Assert.Equal("APXPACKAGE 1\npackage A version=2\nfiles levels/heads/more license=\"levels/Other license.txt\":\n\t2.png\nend\nfiles levels/heads license=levels/heads/LICENSE:\n\t1.png\nend\n", Text(_files.Files["w/levels/a.apu"]));
	}

	[Fact]
	public void An_older_package_keeps_its_meaning()
	{
		var package = ApuFormat.ReadOld(OldBytes(Old));
		Assert.Equal("APXPACKAGE 1\npackage \"Caf\u00e9 \u201cheads\u201d\" version=2.5 mode=required platform=win\ndescription:\n\tOne\n\n\tFILE no.png\nend\naccounts Mara \"b c\"\nflag color \"dark=red\"\ninclude menus.gupd\ninclude far.gupd\nfiles levels/heads:\n\ta.png\nend\nfiles levels/images:\n\tb c.png\nend\nfiles levels/heads:\n\td.png\nend\n", Text(ApuFormat.WriteChecked(package)));
		Assert.Equal(package.Name, ApuFormat.ReadOld(Encoding.UTF8.GetBytes(Old)).Name);
		var program = ApuFormat.ReadOld(Bytes("GRPKG001\nUSECHECKSUM\nNOENCRYPT\nISMAINEXECUTABLE\nSIGNATURE a=b\nFILE help.txt\nFILE Game.exe\n"));
		Assert.True(program.ByContents);
		Assert.Equal([new PackageFile("", "help.txt", true), new PackageFile("", "Game.exe", false, "a=b")], program.Files);
		Assert.Throws<InvalidOperationException>(() => ApuFormat.ReadOld(Bytes("GRPKG001\nFILE a.png\nPLATFORM win\nFILE b.png\n")));
		Assert.Equal("APXPACKAGE 1\npackage App version=7\nprogram signature=\"a=b\"\n", Text(ApuFormat.WriteChecked(ApuFormat.ReadOld(Bytes("GRPKG001\nNAME App\nVERSION 7\nISMAINEXECUTABLE\nSIGNATURE a=b\n")))));
		Assert.Equal("APXPACKAGE 1\npackage App\nprogram\n", Text(ApuFormat.WriteChecked(ApuFormat.Read(Bytes("APXPACKAGE 1\npackage App\nprogram\n")))));
		Assert.Throws<LevelFormatException>(() => ApuFormat.ReadOld(Bytes("NAME a\n")));
	}

	[Fact]
	public void The_checks_find_what_clients_and_servers_refuse()
	{
		var good = new UpdatePackage { Name = "Heads", Files = [new("levels/heads", "a.png")] };
		Assert.Empty(good.Problems("my-heads_2.apu"));
		Assert.Single(good.Problems("My heads.apu"));
		var bad = good with { Mode = "often", Includes = ["a.zip"], Files = [new("levels/heads", "a.png"), new("levels/my images", "A.png"), new("levels", "run.bat"), new("levels", "b.gupd")] };
		var found = bad.Problems("");
		Assert.Equal(6, found.Count);
		Assert.Contains(found, line => line.StartsWith("a.png is in the package more than once: levels/heads, levels/my images", StringComparison.Ordinal));
		var more = good.With([new("levels/images", "b.png"), new("levels/heads", "c.png"), new("levels", "A.PNG"), new("levels", "x.apu")], out var added);
		Assert.Equal(2, added);
		Assert.Equal(["a.png", "c.png", "b.png"], more.Files.Select(file => file.Name));
	}

	[Fact]
	public async Task Packages_of_a_folder_include_the_new_files_and_the_older_ones_stay()
	{
		foreach (var (name, text) in new[] { ("w/heads.gupd", Old), ("w/menus.gupd", "GRPKG001\nNAME Menus\nFILE levels/m.png\n"), ("w/broken.gupd", "nothing") })
			_files.Files[name] = OldBytes(text);
		var done = new FormatConversion(_files, async folder => [.. (await _files.ListAsync(folder)).Select(name => (name, false))], new ConversionOptions { MoveOld = true });
		await done.RunAsync(["w"]);
		Assert.Equal((2, 1), (done.Converted, done.Failed));
		Assert.Contains("include menus.apu\ninclude far.gupd\n", Text(_files.Files["w/heads.apu"]), StringComparison.Ordinal);
		Assert.Equal(OldBytes(Old), _files.Files["w/heads.gupd"]);
		Assert.False(FormatConversion.CanConvert("w/heads.apu"));
	}

	[AvaloniaFact]
	public async Task A_package_is_made_from_a_folder_in_its_tab()
	{
		foreach (var name in new[] { "levels/heads/head1.png", "levels/heads/more/head2.png", "levels/heads/b.gupd", "levels/packages/heads.apu" })
			_files.Files["w/" + name] = Bytes("APXPACKAGE 1\npackage Heads version=3\nfiles levels/images:\n\tgone.png\nend\n");
		var studio = Open();
		await studio.Editor.OpenPathAsync("w/levels/packages/heads.apu");
		var tab = studio.Editor.ActivePackage()!;
		studio.Host.Folder = "w/levels/heads";
		studio.Click("package.addFolder");
		await studio.WaitAsync(() => tab.Package.Files.Count == 3, "the files");
		Assert.Equal(["levels/images/gone.png", "levels/heads/head1.png", "levels/heads/more/head2.png"], tab.Package.Files.Select(file => file.Path).Order(StringComparer.Ordinal).OrderBy(path => path != "levels/images/gone.png"));
		studio.Click("package.head:levels/heads");
		studio.Click("package.encrypt");
		Assert.True(tab.Package.Files.Single(file => file.Name == "head1.png").Readable);
		studio.Picture("40-package-tab");
		Fill("settings.package.name", "Public heads");
		Fill("settings.package.includes", "menus.apu, far.gupd");
		studio.Click("package.description");
		studio.Type("Two heads");
		studio.Click("package.flags");
		studio.Type("color=red");
		studio.Click("package.check");
		await studio.WaitAsync(() => studio.Rects.Keys.Any(name => name.StartsWith("float", StringComparison.Ordinal)), "the checks");
		studio.Picture("40-package-checks");
		studio.Press(PhysicalKey.S, RawInputModifiers.Control);
		await studio.WaitAsync(() => !tab.Dirty, "the save");
		var saved = ApuFormat.Read(_files.Files["w/levels/packages/heads.apu"]);
		Assert.Equal(("Public heads", 4.0, "Two heads"), (saved.Name, saved.Version, saved.Description));
		Assert.Equal(["menus.apu", "far.gupd"], saved.Includes);
		Assert.Equal([("color", "red")], saved.Flags);
	}

	[AvaloniaFact]
	public async Task Marked_files_are_moved_and_removed_and_steps_are_undone()
	{
		_files.Files["w/a.apu"] = Bytes("APXPACKAGE 1\npackage A version=1\nfiles levels/a:\n\t1.png\n\t2.png\n\t3.png\n\t4.png\nend\n");
		var studio = Open();
		await studio.Editor.OpenPathAsync("w/a.apu");
		var tab = studio.Editor.ActivePackage()!;
		studio.Click("package.file:1.png");
		studio.ClickWith("package.file:3.png", RawInputModifiers.Shift);
		Assert.Equal([0, 1, 2], tab.Marked.Order());
		studio.ClickWith("package.file:2.png", RawInputModifiers.Control);
		studio.Press(PhysicalKey.Delete);
		Assert.Equal(["2.png", "4.png"], tab.Package.Files.Select(file => file.Name));
		studio.Press(PhysicalKey.Z, RawInputModifiers.Control);
		Assert.Equal(4, tab.Package.Files.Count);
		studio.Click("package.head:levels/a");
		studio.Click("package.remove");
		Assert.Empty(tab.Package.Files);
		studio.Press(PhysicalKey.Z, RawInputModifiers.Control);
		studio.Click("package.raise");
		Assert.Equal(2, tab.Package.Version);
		_files.Files["w/a.apu"] = Bytes("APXPACKAGE 1\npackage B version=9\n");
		studio.Click("package.file:4.png");
		studio.Click("package.folder");
		Assert.True(studio.Editor.ShowPrompt);
		studio.Press(PhysicalKey.A, RawInputModifiers.Control);
		studio.Type("levels/b/");
		studio.Press(PhysicalKey.Enter);
		Assert.Equal("levels/b/4.png", tab.Package.Files[^1].Path);
	}

	[AvaloniaFact]
	public async Task An_older_package_opens_in_the_new_format_and_is_saved_beside_it()
	{
		_files.Files["w/heads.gupd"] = OldBytes(Old);
		var studio = Open();
		studio.Click("titlebar:tbTools");
		studio.Picture("41-tools-menu");
		studio.Click("menu:Update Packages");
		Assert.Equal(DocKind.Package, studio.Editor.Docs[studio.Editor.Active].Kind);
		studio.Click("package.readable");
		studio.Picture("41-package-empty");
		var made = studio.Editor.ActivePackage()!;
		_files.Files["w/levels/x/one.png"] = _files.Files["w/levels/x/two.png"] = [1];
		await studio.Editor.AddToPackageAsync(made, ["w/levels/x"]);
		Assert.Equal([true, true], made.Package.Files.Select(file => file.Readable));
		studio.Click("package.file:one.png");
		studio.Click("package.encrypt");
		Assert.False(made.Readable);
		studio.Click("package.readable");
		Assert.True(made.Package.Files.All(file => file.Readable));
		studio.Click("package.readable");
		Assert.Contains("files levels/x:\n", Text(ApuFormat.Write(made.Package)), StringComparison.Ordinal);
		studio.Host.PickedOne = new PickedFile("heads.gupd", "w/heads.gupd", _files.Files["w/heads.gupd"]);
		studio.Click("package.old");
		await studio.WaitAsync(() => studio.Editor.Docs[studio.Editor.Active].Title == "*heads.apu", "the package");
		studio.Click("mainToolbar:save");
		await studio.WaitAsync(() => _files.Files.ContainsKey("w/heads.apu"), "the new file");
		Assert.Equal(2.5, ApuFormat.Read(_files.Files["w/heads.apu"]).Version);
		Assert.Equal(OldBytes(Old), _files.Files["w/heads.gupd"]);
	}

	[AvaloniaFact]
	public void Every_tool_opens_from_the_menu()
	{
		var studio = Open();
		foreach (var (label, kind) in new[] { ("Particle Emulator", DocKind.Particle), ("Level Generator", DocKind.LevelGen), ("Setshape2 Editor", DocKind.Setshape), ("Code Beautify", DocKind.Beautify) })
		{
			studio.Click("titlebar:tbTools");
			studio.Click("menu:" + label);
			Assert.Equal(kind, studio.Editor.Docs[studio.Editor.Active].Kind);
		}
		studio.Click("titlebar:tbTools");
		studio.Click("titlebar:tbTools");
		Assert.DoesNotContain("menu:Map Gen", studio.Rects.Keys);
		studio.Click("titlebar:tbTools");
		studio.Click("menu:Map Gen");
		Assert.True(studio.Editor.ShowMapGen);
	}
}
