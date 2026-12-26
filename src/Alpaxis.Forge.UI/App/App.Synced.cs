using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Alpaxis.Forge.Remote;
using Alpaxis.Forge.Remote.Sync;
using Alpaxis.Forge.Text;

namespace Alpaxis.Forge.UI.App;

/// <summary>Finds the files of synced servers by name, like those of the working folder, and lists them in the explorer.</summary>
public sealed partial class ForgeEditor
{
	private const string SyncedId = "synced:";
	private IReadOnlyList<SyncedFolder> _synced = [];
	private (IReadOnlyList<SyncedFolder>? Folders, string? Tab) _syncedUsed;
	private string _syncsSeen = "\n";
	private bool _syncedLooking;
	private DateTime _syncedAt;

	/// <summary>The folders of this computer that servers are synced to.</summary>
	public IReadOnlyList<SyncedFolder> SyncedFolders => _synced;

	/// <summary>Once a second, looks whether a sync made a folder and takes the files that came to or went from those in use.</summary>
	private void PollSynced(DateTime now)
	{
		if (!CanSync || now - _syncedAt < TimeSpan.FromSeconds(1))
			return;
		_syncedAt = now;
		var running = _syncs.Values.Where(view => view.Now is { WorkspaceFolder: not "" } sync && sync.TrackedScripts + sync.TrackedFiles + sync.TrackedConfiguration > 0).Select(view => new SyncedFolder(SyncNames.FolderName(view.Server), view.Now.WorkspaceFolder)).ToList();
		var seen = string.Join('\n', _syncs.Values.Select(view => $"{view.Now.WorkspaceFolder}\t{view.Now.State}\t{view.Now.Downloaded}").Concat(running.Select(folder => folder.Place)));
		if (seen != _syncsSeen && !_syncedLooking)
		{
			(_syncsSeen, _syncedLooking) = (seen, true);
			LookForSynced(Logins!.Folder, running);
		}
		var changed = new List<string>();
		if (!Assets.PollFolders(changed, out var whole))
			return;
		if (_synced.Any(folder => !Directory.Exists(folder.Place)))
			_syncsSeen = "\n";
		TakeSynced(changed, whole);
	}

	private void LookForSynced(string settings, List<SyncedFolder> running) => Fire(async () =>
	{
		try
		{
			var found = await Task.Run(() => SyncedFolder.Find(settings).Concat(running.Where(folder => Directory.Exists(folder.Place))).DistinctBy(folder => folder.Place, StringComparer.OrdinalIgnoreCase).ToList()).ConfigureAwait(true);
			if (!found.SequenceEqual(_synced))
				_synced = found;
			Host.RequestFrame();
		}
		finally
		{
			_syncedLooking = false;
		}
	});

	/// <summary>Shows files that came to or went from synced folders; a file that came replaces the one its server sent before.</summary>
	/// <param name="changed">The paths of the files.</param>
	/// <param name="whole">Whether any other file may have changed too.</param>
	private void TakeSynced(List<string> changed, bool whole)
	{
		var came = changed.ToHashSet(StringComparer.Ordinal);
		foreach (var folder in _synced)
		{
			if (_servers.Find(tab => folder.IsOf(tab.Name)) is not { } tab || !_serverImages.TryGetValue(tab.Name, out var images))
				continue;
			var names = images.Keys.Where(name => Assets.TryFindIn(folder.Place, name, out var found) && (whole || came.Contains(found))).ToList();
			foreach (var name in names)
				images.Remove(name);
			if (names.Count > 0 && tab.Name == _artServer)
				Assets.SwapCustomImages(names, new Dictionary<string, byte[]>());
		}
		var folders = changed.Select(path => PlainPath(GoPath.Dir(path))).ToHashSet(StringComparer.OrdinalIgnoreCase);
		foreach (var root in Trees.SelectMany(tree => tree.Roots).ToList())
			ListAgain(root, folders, whole);
		ShowOtherFiles();
	}

	/// <summary>Draws everything again whose files may be other ones now.</summary>
	private void ShowOtherFiles()
	{
		ForgetPlayedAnimations();
		(_artVersion, _libraryAt, _motionSoundFiles) = (_artVersion + 1, default, null);
		Host.RequestFrame();
	}

	/// <summary>Chooses in which synced folders files are found: a document of a server uses the folder of that server first, one of this computer the working folder first.</summary>
	/// <param name="path">The path of the document; empty for none.</param>
	/// <param name="server">The server whose pictures are shown.</param>
	private void UseSynced(string path, string server)
	{
		_syncedUsed = (_synced, _tab?.Name);
		var around = _synced.FirstOrDefault(folder => folder.Holds(path));
		var its = _synced.Where(folder => folder.IsOf(server)).Select(folder => folder.Place).ToList();
		var before = around is not null ? [around.Place] : ServerPath.IsServer(path) ? its : [];
		var after = before.Count > 0 ? [] : _tab is not null ? its : _synced.Select(folder => folder.Place).ToList();
		if (Assets.UseFolders([.. _synced.Select(folder => folder.Place)], before, after))
			ShowOtherFiles();
	}

	/// <summary>Lists the synced folders in the explorer: that of the server, or all of them without one.</summary>
	private void ListSynced()
	{
		if (Tree.Synced == _synced)
			return;
		Tree.Synced = _synced;
		var before = Tree.Roots.Where(IsSynced).ToDictionary(root => root.Path);
		Tree.Roots.RemoveAll(IsSynced);
		var working = Tree.Folder == "" ? null : new SyncedFolder("", Path.TrimEndingDirectorySeparator(Path.GetFullPath(Tree.Folder)));
		var shown = _synced.Where(folder => ListedServer is { } server ? folder.IsOf(server.Name) : working?.Holds(folder.Place) != true);
		Tree.Roots.InsertRange(ListedServer is null ? Tree.Roots.Count : 1, shown.Select(folder => before.TryGetValue(PlainPath(folder.Place), out var known) ? known
			: new ExplorerNode { Kind = NodeKind.Folder, Label = ListedServer is null ? folder.Server : "Synced Files", Id = SyncedId + folder.Server, Path = PlainPath(folder.Place), Note = ListedServer is null ? "synced" : "" }));
	}

	private static bool IsSynced(ExplorerNode node) => node.Id.StartsWith(SyncedId, StringComparison.Ordinal);
}
