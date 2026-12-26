using System.Collections.Generic;
using System.IO;
using System.Linq;
using Alpaxis.Forge.Geometry;
using Alpaxis.Forge.Remote;
using Alpaxis.Forge.Text;
using Alpaxis.Forge.UI.Toolkit;

namespace Alpaxis.Forge.UI.App;

public sealed partial class ForgeEditor
{
	private readonly List<string> _openLater = [];

	/// <summary>Opens files the system hands over, once the tabs of the last start are back.</summary>
	/// <param name="paths">The files.</param>
	public void OpenFiles(IReadOnlyList<string> paths)
	{
		_openLater.AddRange(paths);
		Host.RequestFrame();
	}

	private void OpenTabMenu(UiContext c, Doc doc, PointI at)
	{
		_explorerItems.Clear();
		var tabs = TabbedDocs().ConvertAll(shown => Docs[shown]);
		var (index, path) = (tabs.IndexOf(doc), FileOf(doc));
		var remote = ServerPath.IsServer(path);
		var own = !remote && _own is not null && Path.IsPathRooted(path);
		AddItem("Close", () => CloseDocs([doc]));
		if (tabs.Count > 1)
			AddItem("Close Others", () => CloseDocs([.. tabs.Where(other => other != doc)]));
		if (index < tabs.Count - 1)
			AddItem("Close to the Right", () => CloseDocs(tabs.GetRange(index + 1, tabs.Count - index - 1)));
		if (index > 0)
			AddItem("Close to the Left", () => CloseDocs(tabs.GetRange(0, index)));
		if (tabs.Count > 1)
			AddItem("Close All", () => CloseDocs(tabs));
		AddLine();
		AddGroupChoices(doc);
		AddLine();
		if (doc.Panel is not null)
			AddItem("Pop Out", () => PopOut(c, doc, null));
		if (Host.CanOpenWindows && !(_view is not null && tabs.Count == 1))
			AddItem("Move to New Window", () => OpenWindowFor(doc, WindowPlace + new PointI(c.Dp(60), c.Dp(60)), new PointI(System.Math.Min(_winW, c.Dp(1100)), System.Math.Min(_winH, c.Dp(750)))));
		if (_view is not null)
			AddItem("Move to Main Window", () =>
			{
				GiveTab(doc, null);
				ShowWindowOf(null);
			});
		if (own || (remote && !ServerTexts.Is(PlaceOf(path))))
			AddItem("Rename...", () => AskRename(path, false));
		else if (doc.Level is not null || doc.Gani is not null)
			AddItem("Rename...", () => AskTitle(doc));
		if (doc.Level is not null || doc.Gani is not null || doc.Tileset is not null || doc.Package is not null)
			AddItem("Save As...", () =>
			{
				Active = Docs.IndexOf(doc);
				SaveAsActive();
			});
		if ((path != "" && doc.Kind != DocKind.Picture) || doc.Script is { Remote: not null })
			AddItem("Show Changes", () => OpenChanges(doc));
		if (doc.Script is { } script && CanOpenExternal(script))
			AddItem("Open in External Editor", () => OpenExternal(doc));
		AddLine();
		AddItem("Copy Name", () => CopyOut(NameOf(doc)));
		if (path != "")
			AddItem("Copy Path", () => CopyOut(PlaceOf(path)));
		if (own && Host.CanChooseFolder)
			AddItem("Show in Folder", () => Host.OpenFolder(FolderOf(path)));
		ShowItems(c, at);
	}

	/// <summary>Whether a document has changes that closing its tab would lose.</summary>
	private static bool LosesWork(Doc doc) => Unsaved(doc) || doc.Level is { Dirty: true } || doc.GaniDirty;

	/// <summary>Closes tabs, after a question when changes would be lost.</summary>
	private void CloseDocs(IReadOnlyList<Doc> docs) => AskAbout([.. docs.Where(LosesWork)], docs.Count == 1 ? "Close the tab" : "Close the tabs", () =>
	{
		foreach (var doc in docs)
			CloseDoc(Docs.IndexOf(doc));
	});

	/// <summary>Asks for the name of a document that is not saved yet.</summary>
	private void AskTitle(Doc doc)
	{
		var before = NameOf(doc);
		AskText("Rename " + before, "Rename", [("Name", before)], texts =>
		{
			var name = texts[0];
			if (WrongName(name) is { Length: > 0 } wrong)
				return wrong;
			if (GoPath.Ext(name) == "")
				name += GoPath.Ext(before);
			if (OtherFormat(before, name))
				return ConvertInstead;
			if (doc.Level is { } level)
				level.Name = name;
			else
				doc.Title = (doc.GaniDirty ? "*" : "") + name;
			SyncDocTitles();
			return "";
		});
	}
}
