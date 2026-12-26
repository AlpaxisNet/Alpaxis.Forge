using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Alpaxis.Forge.UI.Toolkit;

namespace Alpaxis.Forge.UI.App;

public sealed partial class ForgeEditor
{
	private static readonly TimeSpan AutosaveAfter = TimeSpan.FromSeconds(3);

	/// <summary>Saves files on this computer a moment after their last change. New documents, files of a server and what an older format cannot hold are left to the user.</summary>
	private void PollAutosave(UiContext c)
	{
		if (!Autosave || PlayMode || c.Frame.Router.Held || AnyDialogOpen())
			return;
		var now = DateTime.UtcNow;
		foreach (var doc in Docs.Where(doc => !doc.Reading && doc.Saving.IsCompleted && Path.IsPathRooted(PathOf(doc))).ToList())
		{
			var edits = IsUnsaved(doc) ? EditsOf(doc) : null;
			if (!Equals(doc.Edits, edits))
				(doc.Edits, doc.EditedAt) = (edits, edits is null ? null : now);
			if (doc.EditedAt is not { } edited)
				continue;
			if (now - edited < AutosaveAfter)
			{
				c.InvalidateIn(AutosaveAfter - (now - edited));
				continue;
			}
			doc.EditedAt = null;
			if (!CanAutosave(doc))
				continue;
			Fire(async () =>
			{
				await SaveDocAsync(doc).ConfigureAwait(true);
				_status = "Saved " + NameOf(doc);
				SyncDocTitles();
			});
		}
	}

	private static object EditsOf(Doc doc) => doc.Script?.Editor.Text ?? (object)(doc.Level?.Changes ?? doc.Tileset?.Revision ?? doc.Package?.Revision ?? doc.GaniChanges);

	/// <summary>Whether a document can be saved without a question: nothing gets lost, nothing floats over the level and no other program changed the file.</summary>
	private bool CanAutosave(Doc doc) => (doc.Level is not { } level || (level != _floatEd && level.Lost(level.Path).Count == 0)) && FilesOf(doc).All(file => !doc.Stamps.TryGetValue(file, out var known) || StampOf(file) == known);

	/// <summary>Saves a document that has a file.</summary>
	private async Task SaveDocAsync(Doc doc)
	{
		if (doc.Script is { Owner: null } text)
			await SaveTextAsync(doc, text, false).ConfigureAwait(true);
		else if (doc.Level is { Path: not "" } level && await KeepSavingAsync(level.Path, level.Lost(level.Path)).ConfigureAwait(true))
			await SaveAsync(doc, () => level.SaveAsync(Storage)).ConfigureAwait(true);
		else if (doc.Gani is not null && doc.GaniPath != "")
			await SaveGaniDocAsync(doc).ConfigureAwait(true);
		else if (doc.Tileset is { Path: not "" } tileset)
			await SaveTilesetAsync(doc, tileset).ConfigureAwait(true);
		else if (doc.Package is { Path: not "" } package)
			await SavePackageAsync(doc, package).ConfigureAwait(true);
		_targetSpots.Clear();
	}
}
