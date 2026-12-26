using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using Alpaxis.Forge.Editing;
using Alpaxis.Forge.Formats;
using Alpaxis.Forge.Gani;
using Alpaxis.Forge.Levels;
using Alpaxis.Forge.Remote;
using Alpaxis.Forge.Text;

namespace Alpaxis.Forge.UI.App;

public sealed partial class ForgeEditor
{
	/// <summary>The folder files are looked for in: the working folder the user chose, or the program's own.</summary>
	public string CurrentPath() => Assets.Workspace != "" ? Assets.Workspace : Host.CurrentFolder;

	/// <summary>The animation document of the active tab, or null.</summary>
	public Doc? ActiveGaniDoc() => Active >= 0 && Active < Docs.Count && Docs[Active] is { Kind: DocKind.Gani, Gani: not null } doc ? doc : null;

	private readonly Dictionary<string, Task> _opening = new(StringComparer.Ordinal);

	/// <summary>Opens a level or animation from a path as a new tab, or switches to its tab when it is open.</summary>
	public async Task OpenPathAsync(string path)
	{
		var open = Docs.FindIndex(doc => doc.GaniPath == path || doc.Tileset?.Path == path || doc.Package?.Path == path || (doc.Level is not null && doc.Level.Path == path));
		if (path != "" && open >= 0)
		{
			Active = open;
			return;
		}
		if (_opening.TryGetValue(path, out var running))
		{
			await running.ConfigureAwait(true);
			return;
		}
		ReadAnew(path);
		var opening = OpenAnewAsync(path);
		_opening[path] = opening;
		try
		{
			await opening.ConfigureAwait(true);
		}
		finally
		{
			_opening.Remove(path);
		}
	}

	/// <summary>Tells how many levels of a server's map were not found; empty when all were.</summary>
	private static string NotFound(LevelDocument? map) => map is not null && ServerPath.IsServer(map.Path) && map.AllMembers() is var levels && levels.Count(member => member.Level is null && member.Refused == "") is > 0 and var missing
		? string.Create(CultureInfo.InvariantCulture, $"; {missing} of its {levels.Count} levels {(missing == 1 ? "was" : "were")} not found") : "";

	private async Task OpenAnewAsync(string path)
	{
		if (FileTypes.IsAnimation(path))
		{
			var data = await Storage.ReadAsync(path).ConfigureAwait(true) ?? throw new System.IO.FileNotFoundException(path);
			OpenGani(GoPath.Base(path), data, path);
			return;
		}
		if (AptFormat.Is(path))
		{
			OpenTileset(GoPath.Base(path), path, AptFormat.Read(await Storage.ReadAsync(path).ConfigureAwait(true) ?? throw new System.IO.FileNotFoundException(path)));
			return;
		}
		if (FileTypes.IsPackage(path))
		{
			OpenPackage(GoPath.Base(path), path, ApuFormat.Read(await Storage.ReadAsync(path).ConfigureAwait(true) ?? throw new System.IO.FileNotFoundException(path)));
			return;
		}
		var progress = new Progress<(int Read, int All)>(state =>
		{
			if (!_opening.ContainsKey(path))
				return;
			_status = string.Create(CultureInfo.InvariantCulture, $"Reading {GoPath.Base(path)}: {state.Read} of {state.All} levels");
			Host.RequestFrame();
		});
		var level = await LevelDocument.OpenAsync(Assets, Art, Storage, path, progress).ConfigureAwait(true) ?? throw new System.IO.FileNotFoundException(path);
		RenewFiles(level);
		level.CenterView(1100, 700);
		AddLevelTab(level);
	}

	/// <summary>Opens an animation from bytes as a new tab.</summary>
	public void OpenGani(string name, byte[] data, string path)
	{
		var animation = Assets.ParseAnimation(data);
		var doc = new Doc { Kind = DocKind.Gani, Title = name, Gani = animation, GaniPath = path, GaniView = NewGaniView(animation) };
		OpenDocument(doc);
		ShareSprites(doc);
	}

	/// <summary>Opens a file the user picked.</summary>
	public async Task OpenFileDataAsync(string name, string path, byte[] data)
	{
		var extension = GoPath.Ext(name).ToLowerInvariant();
		ShowDefaults = false;
		if (path != "" && FileTypes.All.Contains(extension))
		{
			var opened = Docs.Count;
			try
			{
				await OpenPathAsync(path).ConfigureAwait(true);
			}
			catch (Exception failure) when (failure is System.IO.IOException or UnauthorizedAccessException or LevelFormatException or TimeoutException)
			{
				_status = "Open failed: " + failure.Message;
				return;
			}
			if (ActiveLevel() is { } level && Docs.Count > opened)
			{
				level.Zoom = 2;
				level.CenterPending = true;
			}
			_status = "Opened " + name + NotFound(Docs.Find(doc => doc.Level?.Path == path)?.Level);
			return;
		}
		if (FileTypes.IsAnimation(name))
		{
			OpenGani(name, data, "");
			_status = "Opened " + name;
			return;
		}
		try
		{
			if (AptFormat.Is(name))
			{
				OpenTileset(name, "", AptFormat.Read(data));
				_status = "Opened " + name;
				return;
			}
			if (FileTypes.IsPackage(name))
			{
				OpenPackage(name, "", ApuFormat.Read(data));
				_status = "Opened " + name;
				return;
			}
			var level = LevelDocument.Load(Assets, Art, data, name);
			level.Zoom = 2;
			level.CenterPending = true;
			AddLevelTab(level);
			_status = "Opened " + name;
			return;
		}
		catch (LevelFormatException)
		{
		}
		var animation = Assets.ParseAnimation(data);
		OpenDocument(new Doc { Kind = DocKind.Gani, Title = name, Gani = animation, GaniView = new GaniView() });
		_status = "Opened " + name;
	}

	private void OpenNativeFile() => Fire(async () =>
	{
		var picked = await Host.PickFileAsync([.. FileTypes.All, ".npc", ".txt"]).ConfigureAwait(true);
		if (picked is not null)
			await OpenFileDataAsync(picked.Name, picked.Path, picked.Content).ConfigureAwait(true);
	});

	private string _folderProgress = "";

	private void ChooseWorkingDirectory() => Fire(async () =>
	{
		string? folder;
		try
		{
			folder = await Host.PickFolderAsync(progress =>
			{
				_status = _folderProgress = progress;
				Host.RequestFrame();
			}).ConfigureAwait(true);
		}
		finally
		{
			_folderProgress = "";
		}
		if (string.IsNullOrEmpty(folder))
			return;
		SetWorkingDirectory(folder);
		_status = "Working directory: " + (Host.CanChooseFolder ? folder : GoPath.Base(folder));
	});

	/// <summary>Saves the active document through the system dialog, naming it after the choice.</summary>
	private void SaveAsActive() => Fire(async () =>
	{
		var name = LevelDocument.Untitled;
		Func<string, Task<byte[]?>> data;
		LevelDocument? level = null;
		Doc? gani = null;
		var changes = 0;
		var tileset = ActiveTileset();
		var package = ActivePackage();
		if (ActiveGaniDoc() is { Gani: { } animation } doc)
		{
			(gani, changes) = (doc, doc.GaniChanges);
			name = GoPath.Base(doc.Title);
			if (name is "" or "untitled" || name.StartsWith('*'))
				name = "untitled" + FileTypes.Animation;
			data = async chosen => !await KeepSavingAsync(chosen, animation.Lost(chosen)).ConfigureAwait(true) ? null : !animation.FormatFor(chosen) && !doc.GaniDirty && animation.Raw.Length > 0 ? animation.Raw : animation.Encode();
		}
		else if (ActiveLevel() is { } active)
		{
			level = active;
			if (active.Name != "")
				name = GoPath.Base(active.Name);
			else if (active.Path != "")
				name = GoPath.Base(active.Path);
			name = name.TrimStart('*');
			if (name == "")
				name = LevelDocument.Untitled;
			data = async chosen =>
			{
				if (!await KeepSavingAsync(chosen, active.GMap is null ? active.Lost(chosen) : active.MapLost(chosen)).ConfigureAwait(true))
					return null;
				active.FormatFor(chosen);
				changes = active.Changes;
				return active.Data();
			};
		}
		else if (tileset is not null)
		{
			name = NameOf(Docs[Active]);
			data = _ => Task.FromResult<byte[]?>(AptFormat.Write(tileset.Rules));
		}
		else if (package is not null)
		{
			name = NameOf(Docs[Active]);
			data = _ =>
			{
				changes = package.Revision;
				return Task.FromResult<byte[]?>(ApuFormat.WriteChecked(package.Package));
			};
		}
		else
		{
			return;
		}
		var saved = await Host.SaveFileAsync(name, data).ConfigureAwait(true);
		if (saved is null)
			return;
		var baseName = GoPath.Base(saved.Name);
		if (level is not null)
		{
			level.Name = baseName;
			level.Path = saved.Path;
			level.Dirty = level.Changes != changes;
			_targetSpots.Clear();
			SyncDocTitles();
		}
		if (gani is not null)
		{
			gani.GaniPath = saved.Path;
			gani.GaniDirty = saved.Path == "" || gani.GaniChanges != changes;
			gani.Title = (saved.Path != "" && gani.GaniDirty ? "*" : "") + baseName;
			gani.Gani!.Raw = saved.Content;
		}
		if (tileset is not null && Docs.Find(doc => doc.Tileset == tileset) is { } open)
		{
			(tileset.Path, tileset.Saved, tileset.Dirty, open.Title) = (saved.Path, tileset.Rules.Clone(), false, baseName);
			Assets.ForgetImages(baseName);
			ShowTileset(tileset);
		}
		if (package is not null && Docs.Find(doc => doc.Package == package) is { } packed)
		{
			(package.Path, package.Saved, package.Published, package.Dirty, packed.Title) = (saved.Path, package.Package, package.Package, package.Revision != changes, baseName);
			ShowPackage(package);
		}
		Remember(Docs.Find(doc => doc == gani || (package is not null && doc.Package == package) || (tileset is not null && doc.Tileset == tileset) || (level is not null && doc.Level == level)));
		_status = "Saved " + baseName;
	});

	private void SaveActive()
	{
		if (Active >= 0 && Active < Docs.Count && Docs[Active].Kind == DocKind.Motion)
		{
			Fire(SaveMotionSetupAsync);
			return;
		}
		if (ActiveScript(out var scriptOwner) is { } scriptDoc)
		{
			SaveScriptDoc(scriptOwner!, scriptDoc);
			return;
		}
		if (Active >= 0 && Active < Docs.Count && Docs[Active].Kind == DocKind.Picture)
			return;
		if (ActiveGaniDoc() is { } gani)
		{
			if (gani.GaniPath == "")
			{
				SaveAsActive();
				return;
			}
			SaveTo(gani.GaniPath, async () =>
			{
				await SaveGaniDocAsync(gani).ConfigureAwait(true);
				_status = "Saved " + GoPath.Base(gani.GaniPath);
			});
			return;
		}
		if (ActiveTileset() is { } tileset)
		{
			var tab = Docs[Active];
			if (tileset.Path == "")
				SaveAsActive();
			else
				SaveTo(tileset.Path, async () =>
				{
					await SaveTilesetAsync(tab, tileset).ConfigureAwait(true);
					_status = "Saved " + NameOf(tab);
				});
			return;
		}
		if (ActivePackage() is { } package)
		{
			var tab = Docs[Active];
			if (package.Path == "")
				SaveAsActive();
			else
				SaveTo(package.Path, async () =>
				{
					var before = package.Package.Version;
					await SavePackageAsync(tab, package).ConfigureAwait(true);
					_status = "Saved " + NameOf(tab) + (package.Package.Version == before ? "" : " as version " + GoNumber.FormatPlain(package.Package.Version) + ", because its files changed");
				});
			return;
		}
		var level = ActiveLevel();
		if (level is null)
			return;
		if (level.Path == "")
		{
			SaveAsActive();
			return;
		}
		SaveTo(level.Path, async () =>
		{
			if (!await KeepSavingAsync(level.Path, level.Lost(level.Path)).ConfigureAwait(true))
				return;
			await SaveAsync(Docs.Find(doc => doc.Level == level), () => level.SaveAsync(Storage)).ConfigureAwait(true);
			_targetSpots.Clear();
			_status = "Saved " + level.Name;
			SyncDocTitles();
		});
	}

	private void SaveAll() => Fire(async () =>
	{
		var failed = new List<string>();
		foreach (var doc in Docs.ToList())
		{
			try
			{
				if (OnServer(doc) && !Unsaved(doc))
					continue;
				await SaveDocAsync(doc).ConfigureAwait(true);
			}
			catch (Exception failure) when (failure is System.IO.IOException or UnauthorizedAccessException)
			{
				failed.Add(failure.Message);
			}
		}
		_status = failed.Count > 0 ? "Save failed: " + string.Join("; ", failed) : "Saved all documents";
		SyncDocTitles();
	});

	/// <summary>Writes an animation document to its path.</summary>
	public async Task<byte[]> SaveGaniDocAsync(Doc doc)
	{
		if (doc.Gani is null || doc.GaniPath == "")
			throw new InvalidOperationException("gani has no path");
		var (animation, changes) = (doc.Gani, doc.GaniChanges);
		var data = !doc.GaniDirty && animation.Raw.Length > 0 ? animation.Raw : animation.Encode();
		await SaveAsync(doc, () => Storage.WriteAsync(doc.GaniPath, data)).ConfigureAwait(true);
		animation.Raw = data;
		doc.GaniDirty = doc.GaniChanges != changes;
		doc.Title = (doc.GaniDirty ? "*" : "") + GoPath.Base(doc.GaniPath);
		return data;
	}

	private void SyncDocTitles()
	{
		foreach (var doc in Docs)
		{
			if (doc.Level is null)
				continue;
			if (doc.Level.Name != "")
			{
				doc.Title = doc.Level.Title;
			}
			else
			{
				doc.Title = doc.Title.TrimStart('*');
				if (doc.Level.Dirty)
					doc.Title = "*" + doc.Title;
			}
		}
	}

	/// <summary>Writes the script of an NPC to a file named after its image.</summary>
	public void ExportNpc()
	{
		var level = ActiveLevel();
		if (level is null)
			return;
		var index = -1;
		if (Selection.Active)
		{
			var (x1, y1, x2, y2) = Selection.Normalized();
			for (var i = 0; i < level.Level.Objects.Count; i++)
			{
				var item = level.Level.Objects[i];
				var at = level.Placed(item);
				if (item.Type == LevelObjectKind.Npc && (int)at.X >= x1 && (int)at.X <= x2 && (int)at.Y >= y1 && (int)at.Y <= y2)
				{
					index = i;
					break;
				}
			}
		}
		if (index < 0)
			index = level.Level.Objects.FindIndex(item => item.Type == LevelObjectKind.Npc);
		if (index < 0)
		{
			_status = "No NPC to export";
			return;
		}
		var npc = level.Level.Objects[index];
		var image = GoPath.Base(npc.Image);
		var extension = GoPath.Ext(image);
		var name = extension == "" ? image : image[..^extension.Length];
		if (name is "" or ".")
			name = "npc";
		var path = GoPath.Join(CurrentPath(), name + ".npc");
		Fire(async () =>
		{
			try
			{
				await Storage.WriteAsync(path, ByteText.Encode(npc.Code)).ConfigureAwait(true);
				_status = "Exported " + GoPath.Base(path);
			}
			catch (Exception failure) when (failure is System.IO.IOException or UnauthorizedAccessException)
			{
				_status = "NPC export failed: " + failure.Message;
			}
		});
	}
}
