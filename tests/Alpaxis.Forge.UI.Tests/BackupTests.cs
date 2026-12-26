using Alpaxis.Forge.Remote.Backup;
using Avalonia.Headless.XUnit;
using Avalonia.Input;

namespace Alpaxis.Forge.UI.Tests;

public sealed partial class ServerTests
{
	private async Task<string> OpenBackupAsync()
	{
		await ConnectAsync();
		var folder = Path.Combine(_folder, "copies");
		_studio.Host.Folder = folder;
		_studio.Click("explorer.sync");
		_studio.Click("sync.tab:Test Land:Backup");
		_studio.Click("backup.choose");
		return folder;
	}

	[AvaloniaFact]
	public async Task Backs_up_the_server_and_then_only_what_changed()
	{
		var folder = await OpenBackupAsync();
		_studio.Picture("23-backup");
		_studio.Click("backup.go");
		await _studio.WaitAsync(() => !_studio.Editor.BackupRuns, "the backup");
		_studio.Picture("24-backup-done");
		Assert.Equal(Level(), File.ReadAllBytes(Path.Combine(folder, "levels", "start.nw")));
		Assert.Equal("first line\r\nsecond line\r\n", File.ReadAllText(Path.Combine(folder, "levels", "notes.txt")));
		_studio.Click("backup.open");
		Assert.Equal(folder, _studio.Host.OpenedFolder);
		_game.Files["levels/notes.txt"] = "another line\r\n"u8.ToArray();
		_studio.Click("backup.go");
		await _studio.WaitAsync(() => !_studio.Editor.BackupRuns, "the second backup");
		Assert.Equal("another line\r\n", File.ReadAllText(Path.Combine(folder, "levels", "notes.txt")));
		var earlier = Assert.Single(Directory.GetFiles(Path.Combine(folder, ServerBackup.EarlierCopiesFolder), "*", SearchOption.AllDirectories));
		Assert.Equal("first line\r\nsecond line\r\n", File.ReadAllText(earlier));
		_studio.Click("tab.close:" + _studio.Editor.Active);
		Assert.DoesNotContain("backup.go", _studio.Rects.Keys);
		Assert.Equal(folder, _studio.Editor.BackupFolders["Test Land"]);
	}

	[AvaloniaFact]
	public async Task Asks_before_a_running_backup_is_stopped()
	{
		await OpenBackupAsync();
		_game.EmulateFileBrowser = false;
		_studio.Click("backup.go");
		Assert.True(_studio.Editor.BackupRuns);
		_studio.Click("tab:0");
		_studio.Picture("24-backup-behind");
		Assert.DoesNotContain("backup.go", _studio.Rects.Keys);
		_studio.Click("tab:1");
		_studio.Click("tab.close:1");
		Assert.True(_studio.Editor.BackupRuns);
		_studio.Click("explorer.sync");
		_studio.Click("winClose");
		Assert.True(_studio.Editor.ShowConfirm);
		Assert.False(_studio.Host.Closed);
		_studio.Click("confirm.no");
		_studio.Click("backup.go");
		await _studio.WaitAsync(() => !_studio.Editor.BackupRuns, "the end of the backup");
	}

	[AvaloniaFact]
	public void New_files_are_levels_and_animations()
	{
		using var studio = new Studio();
		studio.Click("confirm.no");
		studio.Editor.ShowNewFile = true;
		studio.Draw();
		studio.Picture("25-new-file");
		studio.Click("newLevel");
		Assert.False(studio.Editor.ShowNewFile);
		Assert.Equal(("apx", ".apx"), (studio.Editor.Docs[^1].Level!.Level.SourceFormat, System.IO.Path.GetExtension(studio.Editor.Docs[^1].Title)));
		studio.Editor.ShowNewFile = true;
		studio.Click("newAnimation");
		Assert.True(studio.Editor.Docs[^1].Gani!.Own);
	}
}
