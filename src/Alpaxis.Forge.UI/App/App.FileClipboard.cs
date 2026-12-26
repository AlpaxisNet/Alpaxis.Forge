using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using Alpaxis.Forge.Remote;
using Alpaxis.Forge.Text;

namespace Alpaxis.Forge.UI.App;

public sealed partial class ForgeEditor
{
	private (string[] Paths, bool Cut, bool Folder) _fileClip = ([], false, false);

	/// <summary>Adds the entries that change files, or a folder of this computer, to the menu; folders of a server cannot be changed.</summary>
	private void AddChanges(IReadOnlyList<ExplorerNode> nodes, Action<string, Action, bool> add)
	{
		var folder = nodes[0].Kind == NodeKind.Folder;
		var remote = ServerPath.IsServer(nodes[0].Path);
		if (!remote && _own is null)
			return;
		var fixedPlace = folder && (remote || nodes[0].Parent is null);
		var these = nodes.Count > 1 ? string.Create(CultureInfo.InvariantCulture, $" {nodes.Count} Files") : "";
		string[] paths = [.. nodes.Select(node => node.Path)];
		if (!fixedPlace)
		{
			add("Cut" + these, () => _fileClip = (paths, true, folder), false);
			add("Copy" + these, () => _fileClip = (paths, false, folder), false);
		}
		if ((folder ? nodes[0] : nodes[0].Parent) is { } into && HoldsFiles(into) && CanPaste(into.Path))
			add(_fileClip.Paths.Length == 1 ? "Paste " + GoPath.Base(_fileClip.Paths[0]) : string.Create(CultureInfo.InvariantCulture, $"Paste {_fileClip.Paths.Length} Files"), () => Paste(into.Path), false);
		if (fixedPlace)
			return;
		add("Duplicate" + these, () => Duplicate(paths, FolderOf(paths[0])), false);
		if (nodes.Count == 1)
			add("Rename...", () => AskRename(paths[0], folder), false);
		add("Move" + these + "...", () => AskMove(nodes), false);
		add("Delete" + these + "...", () => DeleteFiles(nodes), true);
	}

	private static string StoreOf(string path) => ServerPath.TryParse(path, out var server, out _) ? server : "";

	private bool CanPaste(string folder) => _fileClip is { Paths.Length: > 0 } clip && (!clip.Cut || StoreOf(clip.Paths[0]) == StoreOf(folder)) && !(clip.Folder && (StoreOf(folder) != "" || Within(folder, clip.Paths[0]) && clip.Cut));

	private void Paste(string folder)
	{
		var (paths, cut, _) = _fileClip;
		var away = paths.Where(path => !PlainPath(FolderOf(path)).Equals(PlainPath(folder), StringComparison.OrdinalIgnoreCase)).ToList();
		if (cut)
		{
			_fileClip = ([], false, false);
			if (away.Count > 0)
				MoveFiles(away, folder);
		}
		else if (away.Count == 0 || (StoreOf(folder) == "" && !paths.Any(ServerPath.IsServer)))
		{
			Duplicate(paths, folder);
		}
		else
		{
			CopyFiles([.. paths.Select(Incoming)], folder);
		}
	}

	/// <summary>Puts copies into a folder under names that are free there.</summary>
	private void Duplicate(IReadOnlyList<string> paths, string folder) => WorkThrough(paths, GoPath.Base, "Copying", "Copied", async (path, stop) =>
	{
		var to = folder.TrimEnd('/', '\\') + "/" + await FreeNameAsync(folder, path).ConfigureAwait(true);
		if (!ServerPath.TryParse(to, out var server, out var place))
			await _own!.CopyAsync(path, to).ConfigureAwait(true);
		else if (await Storage.ReadAsync(path, stop).ConfigureAwait(true) is { } data)
			await OpenServer(server).Files.UploadAsync(place, data, stop).ConfigureAwait(true);
		else
			throw new System.IO.IOException(GoPath.Base(path) + " does not exist any more.");
	}, ServerAt(folder), folder);

	private async Task<string> FreeNameAsync(string folder, string path)
	{
		var name = GoPath.Base(path);
		var ending = await Storage.IsFolderAsync(path).ConfigureAwait(true) ? "" : GoPath.Ext(name);
		var free = name;
		for (var number = 1; await Storage.ExistsAsync(folder.TrimEnd('/', '\\') + "/" + free).ConfigureAwait(true); number++)
			free = name[..^ending.Length] + "-copy" + (number == 1 ? "" : number.ToString(CultureInfo.InvariantCulture)) + ending;
		return free;
	}
}
