using Alpaxis.Forge.Remote;
using Alpaxis.Forge.Protocol.Session;
using Avalonia.Headless.XUnit;
using Avalonia.Input;

namespace Alpaxis.Forge.UI.Tests;

public sealed partial class ServerTests
{
	private string Put(string file, string text)
	{
		var path = Path.Combine(_folder, "art", file);
		Directory.CreateDirectory(Path.GetDirectoryName(path)!);
		File.WriteAllText(path, text);
		return path;
	}

	private async Task OpenMissingAsync()
	{
		_studio.Host.Folder = Path.Combine(_folder, "art");
		await ConnectAsync();
		_studio.Click("explorer:Server Files", MouseButton.Right);
		_studio.Picture("235-files-menu");
		_studio.Click("menu:Find Missing Files...");
	}

	[AvaloniaFact]
	public async Task Missing_files_are_found_in_a_folder_and_uploaded()
	{
		Put("tree.txt", "wrong");
		Put("deep/images/Tree.txt", "right one");
		Put("other/closed.txt", "x");
		Put("other/empty.txt", "");
		_game.MissingFiles = ["tree.txt\timage\tlevels/\t3\tweapon -Shop; level start.nw", "empty.txt\tother\tlevels/\t1\tclass npc_guard", "closed.txt\tother\tsecret/\t1\t", "gone.txt\tsound\tlevels/\t1\tlevel start.nw", "nowhere.txt\tother\t\t1\tlevel start.nw"];
		await OpenMissingAsync();
		await _studio.ShownAsync("missing:tree.txt");
		_studio.Click("missing.choose");
		await _studio.WaitAsync(() => _studio.Rects.ContainsKey("missing.go") && _studio.Rects.ContainsKey("missing.all:Test Land"), "the found files");
		_studio.Picture("236-missing-files");
		_studio.Click("missing.go");
		await _studio.WaitAsync(() => _game.Files.ContainsKey("levels/tree.txt"), "the uploaded file");
		Assert.Equal("right one"u8.ToArray(), _game.Files["levels/tree.txt"]);
		await _studio.WaitAsync(() => !_studio.Rects.ContainsKey("missing.all:Test Land"), "the end of the upload");
		_studio.Picture("237-missing-uploaded");
		Assert.DoesNotContain(_game.Files.Keys, file => file.EndsWith("empty.txt", StringComparison.Ordinal) || file.EndsWith("closed.txt", StringComparison.Ordinal));
		_studio.Click("missing.folder");
		_studio.Press(PhysicalKey.A, RawInputModifiers.Control);
		_studio.Press(PhysicalKey.Delete);
		_studio.Draw();
		Assert.True(_studio.Rects.ContainsKey("missing:gone.txt"));
	}

	[AvaloniaFact]
	public async Task A_refused_search_for_missing_files_can_be_repeated()
	{
		_game.MissingFiles = null;
		await OpenMissingAsync();
		await _studio.ShownAsync("missing.go");
		await Task.Delay(300);
		_studio.Picture("238-missing-refused");
		_game.MissingFiles = ["gone.txt\tsound\tlevels/\t1\tlevel start.nw"];
		_studio.Click("missing.again");
		await _studio.ShownAsync("missing:gone.txt");
	}

	[AvaloniaFact]
	public void A_file_in_a_folder_of_its_kind_comes_first()
	{
		var root = Path.Combine(_folder, "heads");
		string At(params string[] parts) => Path.Combine([root, .. parts]);
		Assert.Equal([At("old", "heads", "h.png"), At("h.png"), At("old", "h.png")], MissingCopy.Order(MissingFileKind.Head, root, [At("old", "h.png"), At("h.png"), At("old", "heads", "h.png")]));
		Assert.Equal("", new MissingCopy { File = new MissingFile("a.png", MissingFileKind.Image, "levels/../../x/", 1, "") }.Place);
		Assert.Equal("levels/a.png", new MissingCopy { File = new MissingFile("a.png", MissingFileKind.Image, "levels/", 1, "") }.Place);
	}
}
