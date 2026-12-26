using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Alpaxis.Forge.Formats;
using Alpaxis.Forge.Remote;
using Alpaxis.Forge.Text;
using Alpaxis.Forge.UI.Toolkit;

namespace Alpaxis.Forge.UI.App;

public sealed partial class ForgeEditor
{
	private const string LevelsFolder = "/levels/";

	/// <summary>The update package of the active tab, or null.</summary>
	public PackageTab? ActivePackage() => Active >= 0 && Active < Docs.Count ? Docs[Active].Package : null;

	/// <summary>Opens an update package in a tab of its own.</summary>
	/// <param name="name">The name of the tab.</param>
	/// <param name="path">The file; empty when it is not saved yet.</param>
	/// <param name="package">The package.</param>
	/// <param name="changed">Whether it differs from the file.</param>
	public void OpenPackage(string name, string path, UpdatePackage package, bool changed = false)
	{
		var tab = new PackageTab(path, package) { Dirty = changed };
		OpenDocument(new Doc { Kind = DocKind.Package, Title = name, Package = tab });
		ShowPackage(tab);
	}

	/// <summary>Shows the package that was opened last, or begins one.</summary>
	private void OpenPackageTool()
	{
		if (Docs.FindLastIndex(doc => doc.Package is not null) is >= 0 and var open)
			Active = open;
		else
			NewPackage();
	}

	private void NewPackage() => OpenPackage("untitled" + FileTypes.Package, "", new UpdatePackage { Version = 1 });

	/// <summary>Shows an older package in the new format; it is saved beside the older one, which stays.</summary>
	/// <param name="name">The name of the older file.</param>
	/// <param name="path">Its path; empty when it is not known.</param>
	/// <param name="data">What it holds.</param>
	public async Task OpenOldPackageAsync(string name, string path, byte[] data)
	{
		UpdatePackage package;
		try
		{
			package = ApuFormat.ReadOld(data);
		}
		catch (Exception failure) when (failure is Levels.LevelFormatException or InvalidOperationException)
		{
			_status = $"Could not convert {name}: {failure.Message}";
			return;
		}
		var target = path == "" ? "" : FormatConversion.NewName(path.Replace('\\', '/'));
		var taken = target != "" && await Storage.ExistsAsync(target).ConfigureAwait(true);
		OpenPackage(FormatConversion.NewName(name), taken ? "" : target, package, true);
		Docs[Active].Package!.Published = null;
		_status = taken ? GoPath.Base(target) + " exists already; saving asks for another name" : $"Converted {name}; save it to write {FormatConversion.NewName(name)}";
	}

	private void ShowPackage(PackageTab tab)
	{
		if (Docs.Find(doc => doc.Package == tab) is not { } open)
			return;
		open.Title = (tab.Dirty ? "*" : "") + NameOf(open);
		Host.RequestFrame();
	}

	private void ChangePackage(PackageTab tab, string key, UpdatePackage next)
	{
		tab.Change(key, next);
		ShowPackage(tab);
	}

	private void UndoPackage(PackageTab tab, bool back)
	{
		if (tab.Undo(back))
			ShowPackage(tab);
	}

	/// <summary>Raises the version once when the files differ from those players may have, because clients only look at the version.</summary>
	private void RaiseVersion(PackageTab tab)
	{
		if (tab.Published is { } published && tab.Package.HasOtherFiles(published) && tab.Package.Version <= published.Version)
			ChangePackage(tab, "", tab.Package with { Version = Math.Floor(published.Version) + 1 });
	}

	private async Task SavePackageAsync(Doc doc, PackageTab tab)
	{
		RaiseVersion(tab);
		var (package, revision) = (tab.Package, tab.Revision);
		await SaveAsync(doc, () => Storage.WriteAsync(tab.Path, ApuFormat.WriteChecked(package))).ConfigureAwait(true);
		(tab.Saved, tab.Dirty) = (package, tab.Revision != revision);
		if (OnServer(doc) || tab.Published is null)
			tab.Published = package;
		doc.Title = (tab.Dirty ? "*" : "") + GoPath.Base(tab.Path);
		ShowPackage(tab);
	}

	/// <summary>Where a file is on a server: from its folder named levels on; null when it is in none.</summary>
	private static string? PlaceInLevels(string path)
	{
		if (ServerPath.TryParse(path, out _, out var place))
			return place;
		var full = path.Replace('\\', '/');
		var at = full.LastIndexOf(LevelsFolder, StringComparison.OrdinalIgnoreCase);
		return at < 0 ? null : LevelsFolder[1..] + full[(at + LevelsFolder.Length)..];
	}

	private async Task<IReadOnlyList<ServerEntry>> BrowseAnyAsync(string folder) => ServerPath.TryParse(folder, out var server, out var place)
		? await OpenServer(server).Files.BrowseAsync(place).ConfigureAwait(false) : await BrowseOwnAsync(folder).ConfigureAwait(false);

	/// <summary>Puts files and all files of folders in a package; for those outside a levels folder it asks where they are on the server.</summary>
	/// <param name="tab">The package.</param>
	/// <param name="paths">The files and folders.</param>
	public async Task AddToPackageAsync(PackageTab tab, IReadOnlyList<string> paths)
	{
		var files = new List<(string Path, string Below)>();
		async Task CollectAsync(string folder, string below)
		{
			foreach (var entry in (await BrowseAnyAsync(folder).ConfigureAwait(false)).Where(entry => !entry.Name.StartsWith('.')))
				if (entry.IsFolder)
					await CollectAsync(folder + "/" + entry.Name, below + entry.Name + "/").ConfigureAwait(false);
				else
					files.Add((folder + "/" + entry.Name, below + entry.Name));
		}
		_status = "Looking for files...";
		await Task.Run(async () =>
		{
			foreach (var path in paths.Select(path => path.Replace('\\', '/').TrimEnd('/')))
				if (await Storage.IsFolderAsync(path).ConfigureAwait(false))
					await CollectAsync(path, GoPath.Base(path) + "/").ConfigureAwait(false);
				else
					files.Add((path, GoPath.Base(path)));
		}).ConfigureAwait(true);
		AddPlaced(tab, files);
	}

	private void AddPlaced(PackageTab tab, List<(string Path, string Below)> files)
	{
		void Add(string folder)
		{
			var next = tab.Package.WithLicensed([.. files.Select(file => PackageFile.At(PlaceInLevels(file.Path) ?? (folder == "" ? "" : folder + "/") + file.Below, tab.Readable))], out var added, out var licenses);
			if (added + licenses > 0)
				ChangePackage(tab, "", next);
			var left = files.Count - added - licenses;
			_status = string.Create(CultureInfo.InvariantCulture, $"Added {added} {(added == 1 ? "file" : "files")}") + (licenses == 0 ? "" : string.Create(CultureInfo.InvariantCulture, $" and {licenses} {(licenses == 1 ? "license" : "licenses")}")) + (left == 0 ? "" : string.Create(CultureInfo.InvariantCulture, $"; {left} left out, because the name is in the package already or it is a package itself"));
			Host.RequestFrame();
		}
		if (files.TrueForAll(file => PlaceInLevels(file.Path) is not null))
			Add("");
		else
			AskText("Folder on the Server", "Add", [("Folder", tab.Package.Files is [.., { Folder: not "" } last] ? last.Folder : "levels/images")], texts =>
			{
				Add(CleanFolder(texts[0]));
				return "";
			});
	}

	private static string CleanFolder(string text) => text.Trim().Replace('\\', '/').Trim('/');

	private void PickPackageFiles(PackageTab tab) => Fire(async () =>
	{
		if (await Host.PickFilesAsync().ConfigureAwait(true) is { Count: > 0 } picked)
			AddPlaced(tab, [.. picked.Select(file => (file.Path == "" ? file.Name : file.Path, file.Name))]);
	});

	private void PickPackageFolder(PackageTab tab) => Fire(async () =>
	{
		if (await Host.PickFolderAsync().ConfigureAwait(true) is { Length: > 0 } folder)
			await AddToPackageAsync(tab, [folder]).ConfigureAwait(true);
	});

	private void PickOldPackage() => Fire(async () =>
	{
		if (await Host.PickFileAsync(FileTypes.OldPackage).ConfigureAwait(true) is { } picked)
			await OpenOldPackageAsync(picked.Name, picked.Path, picked.Content).ConfigureAwait(true);
	});

	/// <summary>Takes files that were dropped on the tab: packages are opened, everything else goes into the package.</summary>
	private void DropOnPackage(PackageTab tab, IReadOnlyList<string> paths) => Fire(async () =>
	{
		foreach (var path in paths.Where(FileTypes.IsPackage))
			if (FileTypes.IsOldPackage(path))
				await OpenOldPackageAsync(GoPath.Base(path.Replace('\\', '/')), path, await Storage.ReadAsync(path).ConfigureAwait(true) ?? throw new FileNotFoundException(path)).ConfigureAwait(true);
			else
				await OpenPathAsync(path).ConfigureAwait(true);
		if (paths.Where(path => !FileTypes.IsPackage(path)).ToList() is { Count: > 0 } files)
			await AddToPackageAsync(tab, files).ConfigureAwait(true);
	});

	/// <summary>Offers to put files or folders of the explorer in the open package.</summary>
	private void OfferPackage(IReadOnlyList<string> paths, Action<string, Action> add)
	{
		if (Docs.FindLast(doc => doc.Package is not null && (ActivePackage() is not { } active || doc.Package == active)) is { Package: { } tab } open)
			add("Add to " + NameOf(open), () => Fire(() => AddToPackageAsync(tab, paths)));
	}

	/// <summary>Finds what does not work in a package, its files that are missing and those that changed after it was saved.</summary>
	private async Task<List<string>> PackageProblemsAsync(PackageTab tab)
	{
		var (package, path) = (tab.Package, tab.Path.Replace('\\', '/'));
		var found = package.Problems(path == "" ? "" : GoPath.Base(path));
		if (tab.Published is { } published && package.HasOtherFiles(published) && package.Version <= published.Version)
			found.Add("The files changed, so the version is raised when the package is saved.");
		var server = ServerPath.IsServer(path);
		var cut = server ? path.IndexOf(LevelsFolder, StringComparison.OrdinalIgnoreCase) : path.LastIndexOf(LevelsFolder, StringComparison.OrdinalIgnoreCase);
		if (cut < 0)
		{
			found.Add("The package is not saved in a levels folder, so nobody looked whether its files exist.");
			return found;
		}
		var root = path[..(cut + 1)];
		var (missing, newer) = (new List<string>(), new List<string>());
		var saved = server ? default : File.GetLastWriteTimeUtc(path);
		foreach (var group in package.Files.Where(file => file.Name != "").GroupBy(file => file.Folder))
		{
			HashSet<string> there;
			try
			{
				there = (await BrowseAnyAsync(root + group.Key).ConfigureAwait(false)).Where(entry => !entry.IsFolder).Select(entry => entry.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
			}
			catch (Exception failure) when (failure is DirectoryNotFoundException or FileNotFoundException)
			{
				there = [];
			}
			missing.AddRange(group.Where(file => !there.Contains(file.Name)).Select(file => file.Path));
			if (!server)
				newer.AddRange(group.Where(file => there.Contains(file.Name) && File.GetLastWriteTimeUtc(root + file.Path) > saved).Select(file => file.Name));
		}
		foreach (var license in package.Files.Select(file => file.License).Where(license => PackageLicense.PathProblem(license) == "").Distinct())
		{
			byte[]? data;
			try
			{
				data = await Storage.ReadAsync(root + license).ConfigureAwait(false);
			}
			catch (Exception failure) when (failure is IOException or UnauthorizedAccessException)
			{
				data = null;
			}
			if (data is null)
				missing.Add(license);
			else if (PackageLicense.ContentProblem(data) is { Length: > 0 } wrong)
				found.Add($"The license {license} {wrong}, so servers do not send it.");
			else if (!server && File.GetLastWriteTimeUtc(root + license) > saved)
				newer.Add(GoPath.Base(license));
		}
		if (missing.Count > 0)
			found.Add((missing.Count == 1 ? "This file was not found: " : string.Create(CultureInfo.InvariantCulture, $"{missing.Count} files were not found: ")) + NameFiles(missing));
		if (newer.Count > 0 && package.Version <= tab.Saved.Version)
			found.Add($"Changed after the package was saved: {NameFiles(newer)}. Raise the version so that players get the change.");
		return found;
	}

	private void CheckPackage(PackageTab tab) => Fire(async () =>
	{
		_status = "Checking...";
		var found = await Task.Run(() => PackageProblemsAsync(tab)).ConfigureAwait(true);
		_status = "";
		OpenChecks("packageChecks", Docs.Find(doc => doc.Package == tab), found);
	});
}
