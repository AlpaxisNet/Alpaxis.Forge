using Alpaxis.Forge.Remote.Sync;
using Alpaxis.Forge.UI.App;
using Avalonia.Headless.XUnit;
using Avalonia.Input;

namespace Alpaxis.Forge.UI.Tests;

public sealed partial class ServerTests
{
	private const string Conflicts = ".\u0067raal-sync/conflicts";
	private string SyncRoot => Path.Combine(_folder, "kept");

	private string Synced(string path) => Path.Combine(SyncRoot, "Test Land", path.Replace('/', Path.DirectorySeparatorChar));

	private static string Row(string name) => "settings.option:sync." + name + "@Test Land";

	private void FitSync() => _studio.Editor.FitSync = options => options with
	{
		TickInterval = TimeSpan.FromMilliseconds(20), MetadataFolderTimeout = TimeSpan.FromMilliseconds(300), ArrivalTimeout = TimeSpan.FromSeconds(1), MaxAutomaticDeletions = 1, DeletionDelay = TimeSpan.FromMilliseconds(20), ManifestSaveDelay = TimeSpan.Zero, WatchFileSystem = false,
		GitEnvironment = new Dictionary<string, string>
		{
			["GIT_CONFIG_NOSYSTEM"] = "1", ["GIT_CONFIG_GLOBAL"] = Path.Combine(_folder, "no-config"), ["HOME"] = _folder, ["GIT_AUTHOR_NAME"] = "Test", ["GIT_AUTHOR_EMAIL"] = "test@example.invalid", ["GIT_COMMITTER_NAME"] = "Test", ["GIT_COMMITTER_EMAIL"] = "test@example.invalid",
		},
	};

	private async Task OpenSyncAsync()
	{
		FitSync();
		await ConnectAsync();
		_studio.Click("explorer.sync");
		await _studio.ShownAsync(Row("workspace"));
		_studio.Host.Folder = SyncRoot;
		await _studio.WaitAsync(() => _studio.Editor.SyncState("Test Land").State == SyncRunState.Stopped, "the sync");
	}

	private async Task SyncOnceAsync()
	{
		var before = _studio.Editor.SyncState("Test Land").Sequence;
		_studio.Click("sync.once:Test Land");
		await _studio.WaitAsync(() => _studio.Editor.SyncState("Test Land") is { State: SyncRunState.Stopped } now && now.Sequence > before, "the pass");
	}

	private void EndSyncTest()
	{
		_studio.Click("explorer.disconnect");
		if (_studio.Editor.ShowConfirm)
			_studio.Click("confirm.yes");
		foreach (var file in Directory.GetFiles(_folder, "*", SearchOption.AllDirectories))
			File.SetAttributes(file, FileAttributes.Normal);
	}

	[AvaloniaFact]
	public async Task Sync_keeps_a_server_in_a_folder_and_brings_changes_back()
	{
		await OpenSyncAsync();
		_studio.Picture("260-sync");
		await SyncOnceAsync();
		Assert.Contains("this.price = 5", File.ReadAllText(Synced("weapons/weapon%045Shop.txt")), StringComparison.Ordinal);
		Assert.Equal(_nc.Classes["npc_guard"], File.ReadAllText(Synced("classes/npc_guard.txt")));
		Assert.False(Directory.Exists(Synced("levels")));

		_studio.Click(Row("files"));
		await _studio.ShownAsync(Row("exclude"));
		_studio.Click(Row("exclude"));
		_studio.Type("*.txt");
		_studio.Press(PhysicalKey.Enter);
		await _studio.WaitAsync(() => _studio.Editor.SyncState("Test Land").Settings.ExcludeFiles == "*.txt", "the setting");
		await SyncOnceAsync();
		_studio.Picture("261-sync-files");
		Assert.Equal(_game.Files["levels/start.nw"], File.ReadAllBytes(Synced("levels/start.nw")));
		Assert.False(File.Exists(Synced("levels/notes.txt")));

		File.WriteAllText(Synced("classes/npc_guard.txt"), "function onCreated() {\n}\n");
		await SyncOnceAsync();
		Assert.Contains("Halt!", _nc.Classes["npc_guard"], StringComparison.Ordinal);
		_studio.Click("sync.tab:Test Land:Changes");
		await _studio.ShownAsync("sync.item:class:npc_guard");
		_studio.Click("sync.tab:Test Land:Sync");
		_studio.Click("dd:" + Row("direction"));
		_studio.Click("dropdown:Both ways");
		await _studio.ShownAsync(Row("deletes"));
		await SyncOnceAsync();
		await _studio.WaitAsync(() => _nc.Classes["npc_guard"].TrimEnd() == "function onCreated() {\n}", "the upload");
		_studio.Click("sync.tab:Test Land:Activity");
		_studio.Picture("262-sync-activity");
		EndSyncTest();
	}

	[AvaloniaFact]
	public async Task Changes_on_both_sides_of_a_sync_are_decided_by_the_user()
	{
		await OpenSyncAsync();
		_studio.Click("dd:" + Row("direction"));
		_studio.Click("dropdown:Both ways");
		await SyncOnceAsync();
		File.WriteAllText(Synced("classes/npc_guard.txt"), "// mine\n");
		_nc.Classes["npc_guard"] = "// theirs\n";
		File.WriteAllText(Synced("weapons/weapon%045System.txt"), File.ReadAllText(Synced("weapons/weapon%045System.txt")).Replace("onCreated", "onMine", StringComparison.Ordinal));
		_nc.Weapons["-System"] = ("", "// theirs\n");
		await SyncOnceAsync();
		_studio.Click("sync.tab:Test Land:Changes (2)");
		await _studio.ShownAsync("sync.mine:class:npc_guard");
		_studio.Picture("263-sync-conflicts");
		Assert.Equal(("// mine\n", "// theirs\n"), (File.ReadAllText(Synced("classes/npc_guard.txt")), _nc.Classes["npc_guard"]));
		_studio.Click("sync.mine:class:npc_guard");
		await _studio.WaitAsync(() => _nc.Classes["npc_guard"].TrimEnd() == "// mine", "my version on the server");
		_studio.Click("sync.theirs:weapon:-System");
		await _studio.WaitAsync(() => _studio.Editor.SyncState("Test Land").Items.IsEmpty, "the end of the conflicts");
		Assert.Contains("// theirs", File.ReadAllText(Synced("weapons/weapon%045System.txt")), StringComparison.Ordinal);
		Assert.Contains(Directory.GetFiles(Synced(Conflicts), "*", SearchOption.AllDirectories), file => File.ReadAllText(file).Contains("onMine", StringComparison.Ordinal));
		EndSyncTest();
	}

	[AvaloniaFact]
	public async Task A_sync_is_committed_with_git_and_keeps_its_token_encrypted()
	{
		await OpenSyncAsync();
		await SyncOnceAsync();
		_studio.Click("sync.tab:Test Land:Git");
		await _studio.ShownAsync(Row("upstream"));
		_studio.Click(Row("token"));
		_studio.Type("not-a-real-token");
		_studio.Click("settings.button:sync.savetoken@Test Land");
		await _studio.WaitAsync(() => _studio.Editor.SyncState("Test Land").HasGitToken, "the token");
		Assert.DoesNotContain(Directory.GetFiles(_folder, "*", SearchOption.AllDirectories).Select(File.ReadAllBytes), content => System.Text.Encoding.Latin1.GetString(content).Contains("not-a-real-token", StringComparison.Ordinal));
		_studio.Click("settings.button:sync.removetoken@Test Land");
		await _studio.WaitAsync(() => !_studio.Editor.SyncState("Test Land").HasGitToken, "the token to go");
		if (GitBackup.FindGit(null) is null)
			return;
		_studio.Click("settings.button:sync.commit@Test Land");
		await _studio.WaitAsync(() => _studio.Editor.GitStateOf("Test Land").StartsWith("Commit: fatal", StringComparison.Ordinal), "git's refusal");
		_studio.Click("settings.button:sync.init@Test Land");
		await _studio.WaitAsync(() => _studio.Editor.GitStateOf("Test Land") == "Initialize: done", "the repository");
		_studio.Click("settings.button:sync.commit@Test Land");
		await _studio.WaitAsync(() => _studio.Editor.GitStateOf("Test Land") == "Commit: done", "the commit");
		_studio.Picture("264-sync-git");
		EndSyncTest();
	}

	[AvaloniaFact]
	public async Task The_strip_scrolls_over_its_icons_and_stays_within_its_ends()
	{
		await ConnectAsync();
		_studio.Drag(new Avalonia.Point(_studio.Editor.ExplorerWidth + 2, 500), new Avalonia.Point(60, 500));
		_studio.Resize(700, 330);
		_studio.Draw();
		var (strip, first) = (_studio.Rects["strip"], _studio.Rects["strip.server:Test Land"].Min.Y);
		int End() => _studio.Rects.Where(rect => rect.Key.StartsWith("strip:", StringComparison.Ordinal)).Max(rect => rect.Value.Max.Y);
		Assert.True(End() > strip.Max.Y, "everything fits");
		_studio.Wheel("strip.own", 1);
		Assert.True(_studio.Rects["strip.server:Test Land"].Min.Y < first);
		_studio.Wheel("strip", 20, frames: 1);
		Assert.InRange(End(), strip.Max.Y - 12, strip.Max.Y + 400);
		_studio.Draw();
		var last = End();
		Assert.InRange(last, strip.Max.Y - 12, strip.Max.Y);
		_studio.Wheel("strip", 5, frames: 1);
		Assert.Equal(last, End());
		_studio.Wheel("strip", -20, frames: 1);
		_studio.Wheel("strip", -5, frames: 1);
		Assert.Equal(first, _studio.Rects["strip.server:Test Land"].Min.Y);
	}

	[AvaloniaFact]
	public async Task The_explorer_shrinks_to_a_strip_of_icons_that_open_it_beside_them()
	{
		await ConnectAsync();
		void Pull(int to)
		{
			var edge = _studio.Rects.TryGetValue("strip", out var strip) ? strip.Max.X : _studio.Editor.ExplorerWidth;
			_studio.Drag(new Avalonia.Point(edge + 2, 500), new Avalonia.Point(to, 500));
		}
		Pull(150);
		Assert.InRange(_studio.Editor.ExplorerWidth, 130, 160);
		Assert.True(_studio.Rects["explorer.search"].Dx > 100);
		_studio.Picture("410-explorer-narrow");
		Pull(60);
		Assert.Equal(46, _studio.Rects["strip"].Dx);
		Assert.DoesNotContain("explorer.search", _studio.Rects.Keys);
		Assert.Equal(46, _studio.Editor.ExplorerWidth);
		_studio.Picture("411-explorer-strip");
		_studio.Click("strip:Weapons");
		Assert.Contains("explorer:Weapons", _studio.Rects.Keys);
		Assert.Equal(46, _studio.Rects["flyout"].Min.X);
		_studio.Picture("412-explorer-beside-strip");
		_studio.Click("explorer.search");
		Assert.Contains("flyout", _studio.Rects.Keys);
		_studio.Click(new Avalonia.Point(1000, 400));
		Assert.DoesNotContain("flyout", _studio.Rects.Keys);
		_studio.Click("strip.server:Test Land");
		Assert.Contains("flyout", _studio.Rects.Keys);
		_studio.Click("strip.server:Test Land");
		Assert.DoesNotContain("flyout", _studio.Rects.Keys);
		_studio.Click("strip.own");
		Assert.DoesNotContain("explorer:Weapons", _studio.Rects.Keys);
		_studio.Click(new Avalonia.Point(1000, 400));
		Pull(260);
		Assert.DoesNotContain("strip", _studio.Rects.Keys);
		Assert.InRange(_studio.Editor.ExplorerWidth, 240, 270);
	}

	[AvaloniaFact]
	public async Task The_sync_button_is_always_there_and_says_what_it_is()
	{
		_studio.Draw();
		Assert.Equal(24, _studio.Rects["explorer.sync"].Dx);
		_studio.Click("explorer.sync");
		_studio.Picture("268-sync-button-offline");
		Assert.DoesNotContain(Row("workspace"), _studio.Rects.Keys);
		await OpenSyncAsync();
		Assert.Equal(24, _studio.Rects["explorer.sync"].Dx);
		Assert.True(_studio.Rects["explorer.search"].Dx > 80);
		_studio.Click(Row("files"));
		_game.EmulateFileBrowser = false;
		_studio.Click("sync.once:Test Land");
		await _studio.WaitAsync(() => _studio.Editor.SyncState("Test Land").FileSyncActive, "the files");
		_studio.Picture("269-sync-button-runs");
		_studio.Click("sync.go:Test Land");
		await _studio.WaitAsync(() => !_studio.Editor.SyncState("Test Land").FileSyncActive, "the end of the sync");
		_studio.Editor.ExplorerWidth = 245;
		_studio.Resize(900, 600);
		Assert.True(_studio.Rects["explorer.search"].Max.X <= _studio.Rects["explorer.refresh"].Min.X && _studio.Rects["explorer.refresh"].Max.X <= _studio.Rects["explorer.players"].Min.X && _studio.Rects["explorer.players"].Max.X <= _studio.Rects["explorer.sync"].Min.X);
		_studio.Resize(1500, 900);
		_game.EmulateFileBrowser = true;
		EndSyncTest();
	}

	[AvaloniaFact]
	public async Task A_server_is_kept_in_a_git_upstream_also_while_it_is_not_connected()
	{
		if (GitBackup.FindGit(null) is null)
			return;
		await OpenSyncAsync();
		await SyncOnceAsync();
		var environment = _studio.Editor.FitSync!(new SyncEngineOptions { UserDirectory = _folder }).GitEnvironment;
		async Task<string> Git(string place, params string[] arguments)
		{
			var result = await new GitBackup(place) { Environment = environment }.RunAsync(arguments);
			Assert.True(result.Success, result.Output);
			return result.Output.Trim();
		}
		async Task Press(string button, string says)
		{
			_studio.Click("settings.button:sync." + button + "@Test Land");
			await _studio.WaitAsync(() => _studio.Editor.GitStateOf("Test Land") == says, says);
		}
		var (upstream, other) = (Path.Combine(_folder, "upstream.git"), Path.Combine(_folder, "other"));
		Directory.CreateDirectory(upstream);
		await Git(upstream, "init", "--bare");
		_studio.Click("sync.tab:Test Land:Git");
		await _studio.ShownAsync(Row("upstream"));
		_studio.Click(Row("upstream"));
		_studio.Type(upstream);
		await Press("init", "Initialize: done");
		await Press("commit", "Commit: done");
		await Press("push", "Push: done");
		Assert.Single((await Git(upstream, "log", "--all", "--format=%s")).Split('\n'));

		_studio.Click(Row("autocommit"));
		_studio.Click(Row("autopush"));
		await _studio.WaitAsync(() => _studio.Editor.SyncState("Test Land").Settings is { GitAutoCommit: true, GitAutoPush: true }, "the settings");
		_nc.Classes["npc_guard"] = "// from the server\n";
		await SyncOnceAsync();
		await _studio.WaitAsync(() => _studio.Editor.GitStateOf("Test Land") == "Commit and push: done", "the automatic commit");
		Assert.Contains("from the server", await Git(upstream, "show", "HEAD:classes/npc_guard.txt"), StringComparison.Ordinal);

		await Git(_folder, "clone", upstream, other);
		File.WriteAllText(Path.Combine(other, "classes", "npc_guard.txt"), "// from elsewhere\n");
		await Git(other, "commit", "-am", "Change the guard");
		await Git(other, "push");
		_game.Connections[^1].Close();
		await _studio.ShownAsync("explorer.reconnect");
		_studio.Click("explorer.sync");
		await _studio.ShownAsync(Row("upstream"));
		_studio.Picture("270-sync-git-offline");
		await Press("pull", "Pull: done");
		Assert.Contains("from elsewhere", File.ReadAllText(Synced("classes/npc_guard.txt")), StringComparison.Ordinal);
		File.WriteAllText(Synced("classes/npc_guard.txt"), "// mine\n");
		await Press("commit", "Commit: done");
		await Press("push", "Push: done");
		Assert.Contains("mine", await Git(upstream, "show", "HEAD:classes/npc_guard.txt"), StringComparison.Ordinal);
		EndSyncTest();
	}

	[AvaloniaFact]
	public async Task The_tutorials_show_a_server_its_sync_and_its_players()
	{
		await OpenSyncAsync();
		_studio.Click("tab.close:" + _studio.Editor.Active);
		_studio.Editor.RestartTutorials();
		Assert.NotEmpty(TutorialTests.Walk(_studio, "forge"));
		Assert.Equal(ForgeEditor.TutorialTitles("explorer"), TutorialTests.Walk(_studio, "explorer"));
		Assert.Equal(ForgeEditor.TutorialTitles("server"), TutorialTests.Walk(_studio, "server"));
		foreach (var tutorial in new[] { "level", "apx" })
			Assert.NotEmpty(TutorialTests.Walk(_studio, tutorial));
		_studio.Click("explorer.sync");
		Assert.Equal(ForgeEditor.TutorialTitles("sync"), TutorialTests.Walk(_studio, "sync"));
		_studio.Click("tab.close:" + _studio.Editor.Active);
		_studio.Click("explorer.players");
		Assert.Equal(ForgeEditor.TutorialTitles("players"), TutorialTests.Walk(_studio, "players"));
		Assert.False(_studio.Editor.TutorialShown);
		EndSyncTest();
	}

	[AvaloniaFact]
	public async Task A_sync_starts_by_itself_and_goes_on_after_a_reconnect()
	{
		await OpenSyncAsync();
		_studio.Click("settings.button:" + Row("workspace")[16..] + ":Choose...");
		_studio.Click(Row("auto"));
		await _studio.WaitAsync(() => _studio.Editor.SyncState("Test Land").Settings is { AutoStart: true, Workspace.Length: > 0 }, "the settings");
		Assert.Contains("syncenabled=true", File.ReadAllText(OptionFile), StringComparison.Ordinal);
		_studio.Click("explorer.disconnect");
		Assert.Equal(SyncRunState.Detached, _studio.Editor.SyncState("Test Land").State);
		await ConnectAsync();
		await _studio.WaitAsync(() => _studio.Editor.SyncState("Test Land").State == SyncRunState.Running && File.Exists(Synced("classes/npc_guard.txt")), "the sync");
		OpenSettings("Server");
		_studio.Click("settings.option:syncenabled");
		_studio.Click("settingsOK");
		await _studio.WaitAsync(() => _studio.Editor.SyncState("Test Land").State == SyncRunState.Detached, "the end of the sync");
		OpenSettings("Server");
		_studio.Click("settings.option:syncenabled");
		_studio.Click("settingsOK");
		await _studio.WaitAsync(() => _studio.Editor.SyncState("Test Land") is { State: SyncRunState.Running, Items.IsEmpty: true, TrackedScripts: 3 }, "the sync that was turned on again");
		EndSyncTest();
	}

	[AvaloniaFact]
	public async Task Many_deletions_in_the_folder_reach_the_server_only_after_a_yes()
	{
		_nc.Classes["npc_king"] = "// king\n";
		await OpenSyncAsync();
		_studio.Click("dd:" + Row("direction"));
		_studio.Click("dropdown:Both ways");
		await _studio.ShownAsync(Row("deletes"));
		_studio.Click(Row("deletes"));
		await SyncOnceAsync();
		File.Delete(Synced("classes/npc_guard.txt"));
		File.Delete(Synced("classes/npc_king.txt"));
		await SyncOnceAsync();
		_studio.Click("sync.tab:Test Land:Changes (2)");
		await _studio.ShownAsync("sync.delete:Test Land");
		_studio.Picture("266-sync-deleted");
		_studio.Click("sync.delete:Test Land");
		_studio.Click("confirm.no");
		Assert.Equal(2, _nc.Classes.Count);
		_studio.Click("sync.delete:Test Land");
		_studio.Click("confirm.yes");
		await _studio.WaitAsync(() => _nc.Classes.IsEmpty, "the deletion");
		EndSyncTest();
	}

	[AvaloniaFact]
	public async Task A_backup_and_a_sync_of_files_never_run_together()
	{
		await OpenSyncAsync();
		_studio.Click(Row("files"));
		_game.EmulateFileBrowser = false;
		_studio.Click("sync.once:Test Land");
		await _studio.WaitAsync(() => _studio.Editor.SyncState("Test Land").FileSyncActive, "the files");
		_studio.Click("sync.tab:Test Land:Backup");
		_studio.Click("backup.choose");
		_studio.Click("backup.go");
		Assert.False(_studio.Editor.BackupRuns);
		Assert.False(Directory.Exists(Path.Combine(SyncRoot, "levels")));
		_studio.Click("sync.tab:Test Land:Sync");
		_studio.Click("sync.go:Test Land");
		await _studio.WaitAsync(() => !_studio.Editor.SyncState("Test Land").FileSyncActive, "the end of the sync");
		_studio.Click("sync.tab:Test Land:Backup");
		_studio.Click("backup.go");
		Assert.True(_studio.Editor.BackupRuns);
		_studio.Click("sync.tab:Test Land:Sync");
		_studio.Click("sync.once:Test Land");
		_studio.Picture("267-sync-waits");
		Assert.False(_studio.Editor.SyncState("Test Land").FileSyncActive);
		_studio.Click("sync.tab:Test Land:Backup");
		_studio.Click("backup.go");
		await _studio.WaitAsync(() => !_studio.Editor.BackupRuns, "the end of the backup");
		_studio.Click("sync.tab:Test Land:Sync");
		_game.EmulateFileBrowser = true;
		await SyncOnceAsync();
		Assert.True(File.Exists(Synced("levels/notes.txt")));
		EndSyncTest();
	}

	[AvaloniaFact]
	public async Task Folders_of_a_sync_are_ticked_in_a_list()
	{
		_game.FolderRights.Clear();
		_game.FolderRights.AddRange(["rw levels/*", "rw world/*", "rw world/images/*"]);
		_game.Files["world/images/tree.png"] = [1, 2, 3];
		_game.Files["world/map.txt"] = [4];
		await OpenSyncAsync();
		_studio.Click(Row("files"));
		await _studio.ShownAsync(Row("folders"));
		_studio.Click("settings.button:" + Row("folders")[16..] + ":Choose...");
		await _studio.ShownAsync("syncfolder:world");
		_studio.Click("syncfolder.open:world");
		await _studio.ShownAsync("syncfolder:world/images");
		_studio.Click("syncfolder:world/images");
		_studio.Click("syncfolder:levels");
		_studio.Picture("265-sync-folders");
		_studio.Click("syncfolder:levels");
		_studio.Click("syncfolders.use");
		await _studio.WaitAsync(() => _studio.Editor.SyncState("Test Land").Settings.FileFolders == "world/images/*", "the choice");
		await SyncOnceAsync();
		Assert.True(File.Exists(Synced("world/images/tree.png")));
		Assert.False(File.Exists(Synced("world/map.txt")));
		Assert.False(Directory.Exists(Synced("levels")));
		EndSyncTest();
	}
}
