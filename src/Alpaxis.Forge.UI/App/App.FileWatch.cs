using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Alpaxis.Forge.Editing;
using Alpaxis.Forge.Formats;
using Alpaxis.Forge.Gani;
using Alpaxis.Forge.Imaging;
using Alpaxis.Forge.Levels;
using Alpaxis.Forge.Remote;
using Alpaxis.Forge.Scripts;
using Alpaxis.Forge.Storage;
using Alpaxis.Forge.Text;
using Alpaxis.Forge.UI.Toolkit;

namespace Alpaxis.Forge.UI.App;

/// <summary>Keeps open documents, pictures and the explorer in step with files that other programs change.</summary>
public sealed partial class ForgeEditor
{
	private const double WriteSeconds = 0.3;
	private readonly Dictionary<string, bool> _folderChanges = new(StringComparer.Ordinal);
	private readonly Dictionary<string, FileStamp> _targetStamps = new(StringComparer.OrdinalIgnoreCase);
	private readonly Dictionary<string, FileStamp> _sharedStamps = new(StringComparer.OrdinalIgnoreCase);
	private FolderWatch? _folderWatch;
	private bool _folderMissed;
	private DateTime _filePollAt;

	/// <summary>Once a second, loads what other programs changed.</summary>
	private void PollFileChanges(UiContext c)
	{
		if (_folderWatch?.Folder != Assets.Workspace)
		{
			_folderWatch?.Dispose();
			_folderWatch = new FolderWatch(Assets.Workspace);
			_folderChanges.Clear();
		}
		var now = DateTime.UtcNow;
		PollSynced(now);
		if (!AutoReload || now - _filePollAt < TimeSpan.FromSeconds(1))
			return;
		_filePollAt = now;
		var changed = Assets.PollChanges();
		PollTilesets(changed);
		PollThumbnails();
		var shared = changed.Where(FileTypes.IsAnimation).ToList();
		foreach (var (path, known) in _sharedStamps.ToList())
			if (StampOf(path) is var stamp && stamp != known)
			{
				_sharedStamps[path] = stamp;
				shared.Add(path);
			}
		if (PollFolder(shared) || shared.Count > 0)
			ForgetPlayedAnimations();
		ShareChanged(shared);
		foreach (var path in _targetSpots.Keys.ToList())
		{
			var stamp = StampOf(path);
			if (_targetStamps.TryGetValue(path, out var known) && known != stamp)
				_targetSpots.Remove(path);
			_targetStamps[path] = stamp;
		}
		if (changed.Count > 0)
			_status = "Reloaded " + string.Join(", ", changed);
		if (!c.Frame.Router.Held && !AnyDialogOpen())
			PollDocuments();
	}

	private void ForgetPlayedAnimations()
	{
		Art.ForgetAnimations();
		_playGaniCache = [];
		_playGaniScripts.Clear();
	}

	/// <summary>Takes files that came to or went from the working folder into the lists and the explorer; true when there were any.</summary>
	/// <param name="changed">Gets the paths of all that came or went.</param>
	private bool PollFolder(List<string> changed)
	{
		var changes = _folderWatch!.Take(out var missed);
		foreach (var (path, there) in changes)
			_folderChanges[path] = there;
		_folderMissed |= missed;
		if ((_folderChanges.Count == 0 && !_folderMissed) || !Assets.UpdateWorkspace(_folderMissed ? null : _folderChanges))
			return false;
		changed.AddRange(_folderChanges.Keys);
		var folders = _folderChanges.Keys.Select(path => PlainPath(GoPath.Dir(path))).ToHashSet(StringComparer.OrdinalIgnoreCase);
		foreach (var root in Trees.SelectMany(tree => tree.Roots).ToList())
			ListAgain(root, folders, _folderMissed);
		_folderChanges.Clear();
		_folderMissed = false;
		_libraryAt = default;
		return true;
	}

	private static string PlainPath(string path) => path.Replace('\\', '/').TrimEnd('/');

	private void ListAgain(ExplorerNode node, HashSet<string> folders, bool all)
	{
		if (node.Kind != NodeKind.Folder || ServerPath.IsServer(node.Path) || node.Children is not { } children)
			return;
		foreach (var child in children)
			ListAgain(child, folders, all);
		if (!all && !folders.Contains(PlainPath(node.Path)))
			return;
		if (node.Open)
			LoadNode(node);
		else
			node.Children = null;
	}

	private static FileStamp StampOf(string path) => new FileInfo(path) is { Exists: true } file ? new FileStamp(file.LastWriteTimeUtc, file.Length) : default;

	/// <summary>The files on this computer a document was read from; those of a map are its levels too.</summary>
	private static IEnumerable<string> FilesOf(Doc doc)
	{
		if (OnServer(doc))
			return [];
		var path = doc.PicturePath != "" ? doc.PicturePath : PathOf(doc);
		var levels = doc.Level is { GMap: not null, Path: not "" } map ? map.AllMembers().Select(member => member.Path != "" ? member.Path : GoPath.Join(GoPath.Dir(map.Path), member.File())) : [];
		return levels.Prepend(path).Where(Path.IsPathRooted);
	}

	private static bool IsUnsaved(Doc doc) => doc.Level?.Dirty ?? doc.Script?.Dirty ?? doc.Tileset?.Dirty ?? doc.Package?.Dirty ?? doc.GaniDirty;

	/// <summary>Takes the files of a document as they are now for known, after it was read or saved.</summary>
	private static void Remember(Doc? doc)
	{
		foreach (var path in doc is null ? [] : FilesOf(doc))
			doc!.Stamps[path] = StampOf(path);
	}

	/// <summary>Saves a document when an earlier save of it has ended, and takes its files for known then; until that is done nobody looks for changes of other programs in them.</summary>
	private static Task SaveAsync(Doc? doc, Func<Task> save)
	{
		return doc is null ? save() : doc.Saving = AfterAsync(doc.Saving);
		async Task AfterAsync(Task earlier)
		{
			await Task.WhenAny(earlier).ConfigureAwait(true);
			var start = DateTime.UtcNow;
			try
			{
				await save().ConfigureAwait(true);
				Remember(doc);
			}
			catch
			{
				foreach (var path in FilesOf(doc))
					if (StampOf(path) is var stamp && stamp.Written >= start)
						doc.Stamps[path] = stamp;
				throw;
			}
		}
	}

	private void PollDocuments()
	{
		foreach (var doc in Docs.Where(doc => !doc.Reading && doc.Saving.IsCompleted).ToList())
		{
			var changed = "";
			var wait = false;
			foreach (var path in FilesOf(doc))
			{
				var stamp = StampOf(path);
				if (!doc.Stamps.TryGetValue(path, out var known) || stamp == default)
				{
					doc.Stamps[path] = stamp;
				}
				else if (stamp != known)
				{
					changed = path;
					wait |= (DateTime.UtcNow - stamp.Written).TotalSeconds is >= 0 and < WriteSeconds;
				}
			}
			if (changed == "" || wait)
				continue;
			if (!IsUnsaved(doc))
			{
				ReadAgain(doc, false);
				continue;
			}
			Remember(doc);
			AskConfirm($"{GoPath.Base(changed)} was changed by another program. Load it and replace your unsaved changes?", false, () => ReadAgain(doc, true));
			return;
		}
	}

	/// <summary>Reads the file of a document again and shows it in the same tab and place.</summary>
	/// <param name="doc">The document.</param>
	/// <param name="replace">Whether unsaved changes may be replaced.</param>
	private void ReadAgain(Doc doc, bool replace)
	{
		var before = new Dictionary<string, FileStamp>(doc.Stamps);
		Remember(doc);
		doc.Reading = true;
		Fire(async () =>
		{
			try
			{
				if (doc.Level is { } level)
				{
					var fresh = await LevelDocument.OpenAsync(Assets, Art, Storage, level.Path).ConfigureAwait(true);
					if (Kept(doc) && fresh is not null)
						ShowAgain(doc, level, fresh);
				}
				else if (await Storage.ReadAsync(doc.PicturePath != "" ? doc.PicturePath : PathOf(doc)).ConfigureAwait(true) is { } data && Kept(doc))
				{
					ShowAgain(doc, data);
				}
			}
			catch (LevelFormatException failure)
			{
				throw new LevelFormatException(NameOf(doc) + ": " + failure.Message);
			}
			finally
			{
				doc.Reading = false;
			}
		});
		bool Kept(Doc read)
		{
			if (!Docs.Contains(read))
				return false;
			if (replace || !IsUnsaved(read))
				return true;
			read.Stamps = before;
			return false;
		}
	}

	private void ShowAgain(Doc doc, LevelDocument level, LevelDocument fresh)
	{
		if (!level.Dirty && level.SameAs(fresh))
			return;
		if (_floatEd == level)
			CancelFloatingStamp();
		if (ActiveLevel() == level)
			McpClearSelection();
		var playing = PlayMode && PlayingLevel == level;
		if (playing)
		{
			RestorePlayLifts();
			StopPlayScripts();
		}
		level.Adopt(fresh);
		if (playing)
			StartPlayScripts(level);
		foreach (var tab in Docs)
			if (tab.Script is { } script && script.Owner == doc)
				FollowNpc(tab, script, level.Level.Objects);
		SyncDocTitles();
		_status = "Reloaded " + NameOf(doc);
	}

	private void ShowAgain(Doc doc, byte[] data)
	{
		if (doc is { Gani: { } animation, GaniView: { } view })
		{
			if (!doc.GaniDirty && (data.AsSpan().SequenceEqual(animation.Raw) || data.AsSpan().SequenceEqual(animation.Encode())))
				return;
			GaniSnapshot(animation, view);
			doc.Gani = animation = Assets.ParseAnimation(data);
			ShareSprites(doc);
			view.Frame = Math.Clamp(view.Frame, 0, Math.Max(0, animation.Frames.Count - 1));
			view.Selected = animation.Sprites.ContainsKey(view.Selected) ? view.Selected : FirstSprite(animation);
			(doc.GaniDirty, doc.Title) = (false, GoPath.Base(doc.GaniPath));
		}
		else if (doc.Tileset is { } tileset)
		{
			if (!tileset.Dirty && data.AsSpan().SequenceEqual(AptFormat.Write(tileset.Saved)))
				return;
			tileset.Reload(AptFormat.Read(data));
			ShowTileset(tileset);
		}
		else if (doc.Package is { } package)
		{
			if (!package.Dirty && data.AsSpan().SequenceEqual(ApuFormat.Write(package.Saved)))
				return;
			package.Reload(ApuFormat.Read(data));
			ShowPackage(package);
		}
		else if (doc.Script is { } script)
		{
			var text = ByteText.Decode(data);
			script.Returns = text.Contains("\r\n", StringComparison.Ordinal);
			if (!ShowText(doc, script, text))
				return;
		}
		else if (ImageCodec.Decode(data) is { } picture)
		{
			doc.Picture = picture;
		}
		else
		{
			return;
		}
		_status = "Reloaded " + NameOf(doc);
	}

	/// <summary>Puts a new text into a script or text tab, with the caret and the view where they were; false when it has that text already.</summary>
	private static bool ShowText(Doc doc, ScriptDoc script, string text)
	{
		text = text.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n');
		var editor = script.Editor;
		var model = editor.Editor;
		var changed = model.Text != text;
		if (changed)
		{
			var (line, column) = (model.LineOf(model.Caret), model.Caret - model.LineStarts[model.LineOf(model.Caret)]);
			model.Replace(0, model.Text.Length, text, false);
			model.SetCaret(model.IndexOf(Math.Min(line, model.LineCount - 1), column), false);
			editor.Followed = (model.Caret, model.Version);
			editor.Tokens = script.Plain ? TextColors(script.Path, text) : ScriptHighlighter.Highlight(text);
		}
		(script.Original, script.Dirty) = (text, false);
		doc.Title = doc.Title.TrimStart('*');
		return changed;
	}

	/// <summary>Finds the NPC of a script tab in the objects that were read again and shows its new script.</summary>
	private static void FollowNpc(Doc tab, ScriptDoc script, List<LevelObject> objects)
	{
		bool Is(int index) => index >= 0 && index < objects.Count && objects[index].Type == LevelObjectKind.Npc;
		var same = Is(script.Npc) && objects[script.Npc].Code == script.Original ? script.Npc : objects.FindIndex(item => item.Type == LevelObjectKind.Npc && item.Code == script.Original);
		script.Npc = same >= 0 ? same : Is(script.Npc) ? script.Npc : -1;
		if (script.Npc >= 0 && !script.Dirty)
			ShowText(tab, script, objects[script.Npc].Code);
	}
}
