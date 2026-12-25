using System.Text;
using Alpaxis.Forge.Formats;
using Alpaxis.Forge.Levels;
using Avalonia.Headless.XUnit;
using Avalonia.Input;

namespace Alpaxis.Forge.UI.Tests;

public sealed class ConvertTests
{
	private const string Town = "GLEVNW01\nLINK old house.nw 1 2 1 1 3 4\nLINK far.nw 1 2 1 1 3 4\nNPC - 5 6\nif (playertouchsme) setlevel2(\"old house.nw\", 3, 4);\nsetlevel2(\"world.gmap\", 3, 4);\n// old house.nw.png far.nw ghold house.nw\nNPCEND\n";
	private const string House = "GLEVNW01\nLINK town.nw 1 2 1 1 3 4\n";
	private const string World = "GRMAP001\nWIDTH 2\nHEIGHT 1\nLEVELNAMES\n\"town.nw\",\"far.nw\"\nLEVELNAMESEND\n";
	private const string Walk = "GANI0001\nSPRITE   0      SPRITES    0   0  24  12 shadow\nLOOP\n\nANI\n  0  12  36\n  0  12  36\n  0  12  36\n  0  12  36\nWAIT 2\nPLAYSOUND step.wav 1.5 2\n\nANIEND\n";

	private static MemoryStorage Files()
	{
		var files = new MemoryStorage();
		foreach (var (name, text) in new[] { ("w/town.nw", Town), ("w/houses/old house.nw", House), ("w/world.gmap", World), ("w/ganis/walk.gani", Walk), ("w/broken.nw", "nonsense"), ("w/script.txt", "setlevel2(\"town.nw\", 1, 2);"), ("w/notes.md", "town.nw") })
			files.Files[name] = Encoding.UTF8.GetBytes(text);
		return files;
	}

	private static async Task<IReadOnlyList<(string Name, bool IsFolder)>> BrowseAsync(MemoryStorage files, string folder) =>
		[.. (await files.ListAsync(folder)).Select(name => (name, files.Files.Keys.Any(file => file.StartsWith(folder + "/" + name + "/", StringComparison.Ordinal))))];

	private static async Task<FormatConversion> ConvertAsync(MemoryStorage files, ConversionOptions options, params string[] sources)
	{
		var conversion = new FormatConversion(files, folder => BrowseAsync(files, folder), options);
		await conversion.RunAsync(sources);
		return conversion;
	}

	private static string Text(MemoryStorage files, string name) => Encoding.UTF8.GetString(files.Files[name]);

	[Fact]
	public async Task A_folder_is_converted_and_its_files_name_each_other()
	{
		var files = Files();
		var done = await ConvertAsync(files, new ConversionOptions(), "w");
		Assert.Equal((5, 4, 0, 1), (done.Total, done.Converted, done.Skipped, done.Failed));
		var town = LevelFormat.Decode(files.Files["w/town.apx"], "town.apx");
		Assert.Equal(["old house.apx", "far.nw", ""], town.Objects.Select(item => item.NextLevel));
		Assert.Equal("if (playertouchsme) setlevel2(\"old house.apx\", 3, 4);\nsetlevel2(\"world.apm\", 3, 4);\n// old house.nw.png far.nw ghold house.nw", town.Objects[2].Code);
		Assert.Equal([["town.apx", "far.nw"]], GMap.Parse(files.Files["w/world.apm"]).Grid());
		Assert.Contains("to=town.apx", Text(files, "w/houses/old house.apx"), StringComparison.Ordinal);
		Assert.Contains("frame wait=2:\n", Text(files, "w/ganis/walk.apa"), StringComparison.Ordinal);
		Assert.Contains("after=2", Text(files, "w/ganis/walk.apa"), StringComparison.Ordinal);
		Assert.Equal((Town, World, Walk), (Text(files, "w/town.nw"), Text(files, "w/world.gmap"), Text(files, "w/ganis/walk.gani")));
		Assert.False(files.Files.ContainsKey("w/broken.apx"));
		Assert.Contains(done.Lines, line => line.StartsWith("Could not convert broken.nw", StringComparison.Ordinal));
		Assert.Contains("script.txt still names converted files; it was not changed", done.Lines);
	}

	[Fact]
	public async Task Gaps_of_a_map_stay_where_they_are()
	{
		var files = new MemoryStorage();
		files.Files["w/world.gmap"] = Encoding.UTF8.GetBytes("GRMAP001\r\nWIDTH 3\r\nHEIGHT 3\r\nLEVELNAMES\r\n\"a.nw\",\"\",\"c.nw\",\r\n\"\", \"b.nw\"\r\nLEVELNAMESEND\r\n");
		Assert.Equal(1, (await ConvertAsync(files, new ConversionOptions(), "w")).Converted);
		Assert.Contains("levels:\n\ta.nw - c.nw\n\t- b.nw -\n\t- - -\nend\n", Text(files, "w/world.apm"), StringComparison.Ordinal);
	}

	[Fact]
	public async Task Names_in_scripts_are_matched_whole()
	{
		var files = new MemoryStorage();
		foreach (var name in new[] { "house.nw", "bob's house.nw", "a, b=c.nw" })
			files.Files["w/" + name] = Encoding.UTF8.GetBytes("GLEVNW01\n");
		files.Files["w/old house.nw"] = "nonsense"u8.ToArray();
		files.Files["w/hub.nw"] = Encoding.UTF8.GetBytes("GLEVNW01\nNPC - 5 6\nsetlevel2 house.nw,1,2;\nsetlevel2(\"old house.nw\", \"bob's house.nw\", \"a, b=c.nw\", \"HOUSE.NW\");\n'house.nw' maps/house.nw=house.nw big-house.nw house.nw.\nNPCEND\n");
		Assert.Equal((4, 1), (await ConvertAsync(files, new ConversionOptions(), "w")) is var done ? (done.Converted, done.Failed) : default);
		Assert.Equal("setlevel2 house.apx,1,2;\nsetlevel2(\"old house.nw\", \"bob's house.apx\", \"a, b=c.apx\", \"HOUSE.apx\");\n'house.apx' maps/house.apx=house.apx big-house.nw house.apx.", LevelFormat.Decode(files.Files["w/hub.apx"], "hub.apx").Objects[0].Code);
	}

	[Fact]
	public async Task Files_that_exist_are_left_unless_they_may_be_replaced()
	{
		var files = Files();
		files.Files["w/town.apx"] = "APXLEVEL 1\n"u8.ToArray();
		var done = await ConvertAsync(files, new ConversionOptions { Animations = false, Maps = false, Subfolders = false }, "w");
		Assert.Equal((2, 0, 1, 1), (done.Total, done.Converted, done.Skipped, done.Failed));
		Assert.Equal("APXLEVEL 1\n", Text(files, "w/town.apx"));
		done = await ConvertAsync(files, new ConversionOptions { Replace = true, Rename = false }, "w/town.nw");
		Assert.Equal((1, 1), (done.Total, done.Converted));
		Assert.Contains("to=\"old house.nw\"", Text(files, "w/town.apx"), StringComparison.Ordinal);
	}

	[Fact]
	public async Task Files_converted_later_are_followed_by_the_ones_converted_before()
	{
		var files = Files();
		await ConvertAsync(files, new ConversionOptions { Subfolders = false }, "w");
		Assert.Contains("to=\"old house.nw\"", Text(files, "w/town.apx"), StringComparison.Ordinal);
		await ConvertAsync(files, new ConversionOptions(), "w");
		Assert.Contains("to=\"old house.apx\"", Text(files, "w/town.apx"), StringComparison.Ordinal);
	}

	[Fact]
	public async Task Older_files_are_moved_on_request()
	{
		var folder = System.IO.Path.Combine(AppContext.BaseDirectory, "convert-" + Guid.NewGuid().ToString("N")).Replace('\\', '/');
		var disk = new Storage.FileSystemStorage();
		try
		{
			await disk.WriteAsync(folder + "/levels/town.nw", Encoding.UTF8.GetBytes(Town));
			var conversion = new FormatConversion(disk, async place => [.. (await disk.ListAsync(place)).Select(name => (name, System.IO.Directory.Exists(place + "/" + name)))], new ConversionOptions { MoveOld = true });
			await conversion.RunAsync([folder]);
			Assert.True(System.IO.File.Exists(folder + "/levels/town.apx"));
			Assert.False(System.IO.File.Exists(folder + "/levels/town.nw"));
			Assert.Equal(Town, await System.IO.File.ReadAllTextAsync(folder + "/" + FormatConversion.OldFolder + "/levels/town.nw"));
		}
		finally
		{
			System.IO.Directory.Delete(folder, true);
		}
	}

	/// <summary>Converts copies in memory of every file of the folder FORGE_TEST_FILES names; without one there is nothing to do.</summary>
	[Fact]
	public async Task Real_files_are_converted()
	{
		if (Environment.GetEnvironmentVariable("FORGE_TEST_FILES") is not { Length: > 0 } folder)
			return;
		var files = new MemoryStorage();
		foreach (var file in System.IO.Directory.EnumerateFiles(folder, "*", System.IO.SearchOption.AllDirectories).Where(FormatConversion.CanConvert))
			files.Files["w/" + System.IO.Path.GetRelativePath(folder, file).Replace('\\', '/')] = await System.IO.File.ReadAllBytesAsync(file);
		var folders = files.Files.Keys.SelectMany(file => file.Split('/')[..^1].Select((_, at) => string.Join('/', file.Split('/')[..(at + 1)]))).ToHashSet();
		var listed = files.Files.Keys.Concat(folders.Where(name => name != "w")).ToLookup(name => name[..name.LastIndexOf('/')], name => (name[(name.LastIndexOf('/') + 1)..], folders.Contains(name)));
		var conversion = new FormatConversion(files, place => Task.FromResult<IReadOnlyList<(string, bool)>>([.. listed[place]]), new ConversionOptions());
		var clock = System.Diagnostics.Stopwatch.StartNew();
		await conversion.RunAsync(["w"]);
		var old = files.Files.Where(file => FormatConversion.CanConvert(file.Key)).Sum(file => (long)file.Value.Length);
		var made = files.Files.Where(file => !FormatConversion.CanConvert(file.Key)).Sum(file => (long)file.Value.Length);
		await System.IO.File.WriteAllLinesAsync(Environment.GetEnvironmentVariable("FORGE_TEST_REPORT")!, [$"{conversion.Total} files, {conversion.Converted} converted, {conversion.Skipped} left, {conversion.Failed} failed, {clock.ElapsedMilliseconds} ms, {old} bytes before, {made} after", .. conversion.Lines.Where(line => !line.Contains(" -> ", StringComparison.Ordinal))]);
		Assert.Equal(conversion.Total, conversion.Converted);
	}

	[AvaloniaFact]
	public async Task A_conversion_goes_on_while_its_tab_is_away()
	{
		var files = Files();
		var held = new HeldStorage(files) { Held = new TaskCompletionSource() };
		using var studio = new Studio(held);
		if (studio.Editor.ShowConfirm)
			studio.Click("confirm.no");
		studio.Click("mainToolbar:convert");
		studio.ClickMenu(1, 2);
		studio.Host.Folder = "w";
		studio.Click("convert.folder");
		studio.Draw();
		studio.Click("convert.go");
		await studio.WaitAsync(() => held.Written > 0, "the first file");
		studio.Picture("29-convert-running");
		studio.Click("tab:0");
		Assert.False(studio.Editor.ShowConvert);
		studio.Click("tab.close:1");
		Assert.Single(studio.Editor.Docs);
		Assert.True(studio.Editor.ConvertRuns);
		held.Held.SetResult();
		await studio.WaitAsync(() => !studio.Editor.ConvertRuns, "the conversion");
		Assert.Equal("Converted 4 of 5 files", studio.Editor.Status);
		studio.Click("mainToolbar:convert");
		studio.ClickMenu(1, 2);
		Assert.True(studio.Editor.ShowConvert);
	}

	[AvaloniaFact]
	public async Task The_tab_converts_a_folder()
	{
		var files = Files();
		using var studio = new Studio(files);
		if (studio.Editor.ShowConfirm)
			studio.Click("confirm.no");
		studio.Click("mainToolbar:convert");
		studio.Picture("26-convert-menu");
		studio.ClickMenu(1, 2);
		Assert.True(studio.Editor.ShowConvert);
		studio.Host.Folder = "w";
		studio.Click("convert.folder");
		await studio.WaitAsync(() => studio.Rects.ContainsKey("convert.go"), "the folder");
		studio.Click("convert.go");
		await studio.WaitAsync(() => files.Files.ContainsKey("w/world.apm") && !studio.Editor.ConvertRuns, "the conversion");
		studio.Picture("27-convert-done");
		Assert.Equal("Converted 4 of 5 files", studio.Editor.Status);
		studio.Click("tab:0");
		studio.Click("mainToolbar:convert");
		studio.ClickMenu(1, 2);
		Assert.Equal(2, studio.Editor.Docs.Count);
		studio.Picture("27-convert-again");
		studio.Click("tab.close:1");
		Assert.False(studio.Editor.ShowConvert);
	}

	[AvaloniaFact]
	public async Task The_open_level_is_converted_next_to_the_older_one()
	{
		var files = Files();
		using var studio = new Studio(files);
		if (studio.Editor.ShowConfirm)
			studio.Click("confirm.no");
		await studio.Editor.OpenFileDataAsync("town.nw", "w/town.nw", files.Files["w/town.nw"]);
		studio.Draw();
		studio.Click("mainToolbar:convert");
		studio.ClickMenu(0, 2);
		await studio.WaitAsync(() => files.Files.ContainsKey("w/town.apx"), "the new file");
		var level = studio.Editor.Docs[studio.Editor.Active].Level!;
		Assert.Equal(("w/town.apx", "town.apx", "apx", false), (level.Path, level.Name, level.Level.SourceFormat, level.Dirty));
		Assert.StartsWith("APXLEVEL 1\n", Text(files, "w/town.apx"), StringComparison.Ordinal);
		studio.Click("mainToolbar:convert");
		studio.ClickMenu(0, 2);
		Assert.Equal("w/town.apx", level.Path);
	}
}
