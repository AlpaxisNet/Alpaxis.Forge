using System.Text;
using Alpaxis.Forge.Imaging;
using Alpaxis.Forge.Remote.Sync;
using Avalonia.Headless.XUnit;
using Avalonia.Input;

namespace Alpaxis.Forge.UI.Tests;

public sealed partial class ServerTests
{
	private async Task SyncFilesAsync()
	{
		_studio.RealFolder = SyncRoot;
		_game.Files["levels/barrel.png"] = ImageCodec.EncodePng(new PixelImage(24, 24));
		await OpenSyncAsync();
		_studio.Click(Row("files"));
		await _studio.WaitAsync(() => _studio.Editor.SyncState("Test Land").Settings.Files, "the setting");
		await SyncOnceAsync();
		await _studio.WaitAsync(() => _studio.Assets.TryFindWorkspaceFile("barrel.png", out _), "the files of the synced folder");
	}

	private static string Plain(string path) => path.Replace('\\', '/');

	[AvaloniaFact]
	public async Task The_files_of_a_synced_server_are_used_like_those_of_the_working_folder()
	{
		await SyncFilesAsync();
		Assert.Equal(new[] { new SyncedFolder("Test Land", Path.Combine(SyncRoot, "Test Land")) }, _studio.Editor.SyncedFolders);
		_studio.Press(PhysicalKey.Escape);
		Assert.True(_studio.Assets.TryFindWorkspaceFile("images/barrel.png", out var found));
		Assert.Equal(Synced("levels/barrel.png"), found);
		Assert.Contains(found, _studio.Assets.WorkspaceFiles());
		Assert.Equal(24, _studio.Assets.Image("images/barrel.png")?.Width);
		_studio.Click("explorer:Synced Files");
		await _studio.ShownAsync("explorer:levels");
		Assert.DoesNotContain("explorer:" + SyncNames.MetadataFolder, _studio.Rects.Keys);
		_studio.Click("explorer:levels");
		await _studio.ShownAsync("explorer:start.nw");
		_studio.Open("explorer:start.nw");
		await _studio.WaitAsync(() => _studio.Editor.ActiveLevel()?.Name == "start.nw", "the level");
		_studio.Picture("360-synced-files");
		Assert.Equal(Plain(Synced("levels/start.nw")), Plain(_studio.Editor.ActiveLevel()!.Path));
		File.WriteAllBytes(Synced("levels/crate.png"), ImageCodec.EncodePng(new PixelImage(8, 8)));
		await _studio.WaitAsync(() => _studio.Assets.Image("images/crate.png") is not null, "the new file");
		_studio.Click("explorer:Synced Files", MouseButton.Right);
		Assert.Contains("menu:Sync and Git Backups...", _studio.Rects.Keys);
		Assert.DoesNotContain("menu:Rename...", _studio.Rects.Keys);
		_studio.Press(PhysicalKey.Escape);
		EndSyncTest();
	}

	[AvaloniaFact]
	public async Task Synced_files_are_there_without_a_connection()
	{
		await SyncFilesAsync();
		EndSyncTest();
		using var next = new Studio { RealFolder = SyncRoot };
		next.Editor.Logins = new Alpaxis.Forge.Remote.SavedLogins(_folder);
		await next.WaitAsync(() => next.Assets.TryFindWorkspaceFile("barrel.png", out _), "the synced folder");
		await next.ShownAsync("explorer:Test Land");
		next.Click("explorer:Test Land");
		await next.ShownAsync("explorer:levels");
		next.Click("mainToolbar:defaults");
		next.Picture("361-synced-offline");
		Assert.Contains(next.Assets.WorkspaceFiles(), file => file.EndsWith("start.nw", StringComparison.Ordinal));
	}

	[AvaloniaFact]
	public async Task A_deleted_folder_is_found_again_after_the_next_sync()
	{
		await SyncFilesAsync();
		Directory.Delete(Path.Combine(SyncRoot, "Test Land"), true);
		await _studio.WaitAsync(() => _studio.Editor.SyncedFolders.Count == 0, "the end of the folder");
		Assert.DoesNotContain("explorer:Synced Files", _studio.Rects.Keys);
		_game.Files["levels/crate.png"] = ImageCodec.EncodePng(new PixelImage(8, 8));
		await SyncOnceAsync();
		await _studio.WaitAsync(() => _studio.Assets.TryFindWorkspaceFile("crate.png", out _), "the files of the new folder");
		File.WriteAllBytes(Synced("levels/lamp.png"), ImageCodec.EncodePng(new PixelImage(8, 8)));
		await _studio.WaitAsync(() => _studio.Assets.TryFindWorkspaceFile("lamp.png", out _), "a file that came later");
		EndSyncTest();
	}

	[AvaloniaFact]
	public async Task A_document_uses_the_files_of_its_own_folder_first()
	{
		await SyncFilesAsync();
		EndSyncTest();
		var own = Directory.CreateDirectory(Path.Combine(_folder, "own")).FullName;
		File.WriteAllBytes(Path.Combine(own, "barrel.png"), ImageCodec.EncodePng(new PixelImage(16, 16)));
		using var next = new Studio { RealFolder = _folder };
		next.Assets.SetWorkspace(own);
		next.Editor.Logins = new Alpaxis.Forge.Remote.SavedLogins(_folder);
		await next.WaitAsync(() => next.Assets.TryFindWorkspaceFile("start.nw", out _), "the synced folder");
		Assert.Equal(16, next.Assets.Image("images/barrel.png")?.Width);
		await next.Editor.OpenPathAsync(Plain(Synced("levels/start.nw")));
		await next.WaitAsync(() => next.Assets.Image("images/barrel.png")?.Width == 24, "the picture of the synced server");
		Directory.Delete(Synced("levels"), true);
		await next.WaitAsync(() => next.Assets.Image("images/barrel.png")?.Width == 16, "the picture of the working folder");
		Assert.DoesNotContain(next.Assets.WorkspaceFiles(), file => file.EndsWith("start.nw", StringComparison.Ordinal));
	}

	[AvaloniaFact]
	public void Synced_folders_are_found_from_the_settings_of_the_syncs()
	{
		void Settings(string server, string workspace)
		{
			var path = SyncSettingsFile.PathFor(_folder, server);
			Directory.CreateDirectory(Path.GetDirectoryName(path)!);
			File.WriteAllText(path, SyncSettingsFile.Serialize(SyncSettings.Default with { Workspace = workspace }), new UTF8Encoding(false));
		}
		string Server(string place)
		{
			var folder = Path.Combine(_folder, place.Replace('/', Path.DirectorySeparatorChar));
			Directory.CreateDirectory(Path.Combine(folder, SyncNames.MetadataFolder));
			return folder;
		}
		Assert.Empty(SyncedFolder.Find(_folder));
		Settings("One", "here");
		Settings("Two: The Return", Path.Combine(_folder, "there"));
		Settings("Three", "");
		File.WriteAllText(Path.Combine(_folder, "sync", "workspace.root"), "shared\n");
		var (one, two, three) = (Server("here/One"), Server("there/Two_ The Return"), Server("shared/Three"));
		Server("shared/One");
		Directory.CreateDirectory(Path.Combine(_folder, "shared", "Unrelated"));
		Assert.Equal([new SyncedFolder("One", one), new SyncedFolder("Three", three), new SyncedFolder("Two_ The Return", two)], SyncedFolder.Find(_folder));
		Assert.True(new SyncedFolder("Two_ The Return", two).IsOf("Two: The Return"));
		Assert.Equal((true, true, false, false), (new SyncedFolder("One", one).Holds(one), new SyncedFolder("One", one).Holds(Plain(one) + "/levels/a.nw"), new SyncedFolder("One", one).Holds(one + "x"), new SyncedFolder("One", one).Holds("")));
	}
}
