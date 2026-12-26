using System;
using System.Collections.Generic;
using System.Globalization;
using Alpaxis.Forge.Geometry;
using Alpaxis.Forge.Levels;
using Alpaxis.Forge.Scripts;
using Alpaxis.Forge.Remote;
using Alpaxis.Forge.Text;
using Alpaxis.Forge.Theme;
using Alpaxis.Forge.UI.Toolkit;

namespace Alpaxis.Forge.UI.App;

/// <summary>The state of a script document: the NPC it belongs to and its editor.</summary>
public sealed class ScriptDoc
{
	/// <summary>The level document the NPC is in.</summary>
	public Doc Owner { get; init; } = null!;

	/// <summary>The script on the connected server this is; null for one of a level or a file.</summary>
	public ServerScript? Remote { get; init; }

	/// <summary>The server that script is on.</summary>
	public string Server { get; init; } = "";

	/// <summary>What the server held when the script was read.</summary>
	public ServerScriptText? Opened { get; set; }

	/// <summary>The text as it was read or saved last, which changed lines are found with; null to use what the server held.</summary>
	public string? Original { get; set; }

	/// <summary>What the names of its controls start with, so that a script in a window and one in a tab have their own.</summary>
	public string Window { get; init; } = "";

	/// <summary>The path of a text file; empty for a script.</summary>
	public string Path { get; set; } = "";

	/// <summary>Whether the text is not a script, so that it has no colours and no suggestions.</summary>
	public bool Plain { get; init; }

	/// <summary>Whether the lines of the text file end with a carriage return too.</summary>
	public bool Returns { get; set; }

	/// <summary>The index of the NPC among the objects of the level; -1 when it is not there any more.</summary>
	public int Npc { get; set; }

	/// <summary>The editor.</summary>
	public CodeEditorState Editor { get; init; } = null!;

	/// <summary>Completion and hover help of the editor.</summary>
	internal ScriptAssist Assist { get; } = new();

	/// <summary>Whether the text differs from what the NPC holds.</summary>
	public bool Dirty { get; set; }

	/// <summary>The scroll position the scroll bar edits.</summary>
	internal ScrollState Scroll { get; } = new();

	/// <summary>Its file while it is edited in another program too; null when it is not.</summary>
	internal ExternalFile? External { get; set; }
}

public sealed partial class ForgeEditor
{
	/// <summary>Opens the script of an NPC in a tab of its own, or shows the tab when it is open.</summary>
	public void OpenScript(Doc owner, int npc)
	{
		if (owner.Level is not { } level || npc < 0 || npc >= level.Level.Objects.Count)
			return;
		for (var index = 0; index < Docs.Count; index++)
		{
			if (Docs[index].Kind == DocKind.Script && Docs[index].Script is { } open && open.Owner == owner && open.Npc == npc)
			{
				Active = index;
				return;
			}
		}
		var item = level.Level.Objects[npc];
		var title = item.Image != "" ? item.Image : "NPC Script";
		var name = string.Create(CultureInfo.InvariantCulture, $"{title} [{npc}]");
		OpenDocument(new Doc { Kind = DocKind.Script, Title = name, Script = new ScriptDoc { Owner = owner, Npc = npc, Original = item.Code, Editor = NewScriptEditor(item.Code) } });
	}

	/// <summary>The script document of the active tab, with its tab; null when the active tab is none.</summary>
	public ScriptDoc? ActiveScript(out Doc? doc)
	{
		doc = null;
		if (Active < 0 || Active >= Docs.Count)
			return null;
		doc = Docs[Active];
		return doc.Kind == DocKind.Script ? doc.Script : null;
	}

	/// <summary>Draws the script editor screen.</summary>
	private void DrawScript(UiContext c, RectI r)
	{
		var sd = ActiveScript(out var doc);
		if (sd is null || doc is null)
		{
			DrawEmpty(c, r);
			return;
		}
		var y = r.Min.Y;
		var toolbarH = Compact ? 0 : c.Dp(52);
		var tabsH = c.Dp(32);
		var statusH = c.Dp(24);
		var editor = sd.Editor;
		if (!Compact)
			DrawMainToolbar(c, RectI.From(r.Min.X, y, r.Max.X, y + toolbarH));
		y += toolbarH;
		DrawDocTabs(c, RectI.From(r.Min.X, y, r.Max.X, y + tabsH));
		y += tabsH;
		if (Active < 0 || Active >= Docs.Count || Docs[Active] != doc)
			return;
		var (above, below) = (ExtensionButtons(sd, false), ExtensionButtons(sd, true));
		var barH = c.Dp(28);
		if (above.Count > 0)
		{
			DrawExtensionButtons(c, RectI.From(r.Min.X, y, r.Max.X, y + barH), doc, sd, above);
			y += barH;
		}
		var area = RectI.From(r.Min.X, y, r.Max.X, r.Max.Y - statusH - (below.Count > 0 ? barH : 0));
		if (below.Count > 0)
			DrawExtensionButtons(c, RectI.From(r.Min.X, area.Max.Y, r.Max.X, area.Max.Y + barH), doc, sd, below);
		c.MarkRect("script.editor", area);
		c.Fill(area, new Rgba(0x1e, 0x1e, 0x1e));
		if (LayoutScriptEditor(c, area, sd))
		{
			sd.Dirty = true;
			doc.Title = "*" + NameOf(doc);
		}
		if (sd.Assist.Closing && !sd.Dirty)
		{
			sd.Assist.Closing = false;
			CloseDocs([doc]);
		}
		var status = RectI.From(r.Min.X, r.Max.Y - statusH, r.Max.X, r.Max.Y);
		c.Fill(status, c.Th.PanelHeader);
		var caretLine = editor.Editor.LineOf(editor.CaretShown);
		var caretColumn = editor.CaretShown - editor.Editor.LineStarts[caretLine];
		c.TextMid(RectI.From(status.Min.X + 8, status.Min.Y, status.Max.X - 8, status.Max.Y), string.Create(CultureInfo.InvariantCulture, $"Line {caretLine + 1}, Col {caretColumn + 1}{(editor.More.Count > 0 ? string.Create(CultureInfo.InvariantCulture, $" ({editor.More.Count + 1} carets)") : "")}   {KeyState(sd)}{(sd.Plain ? "Text" : "GS2")}   {ScriptPlace(sd, doc)}"), c.Metrics.SmallSize, c.Th.Text, TextAlign.Start);
		DrawProblems(c, status, sd);
		if (sd.Dirty)
			c.TextMid(RectI.From(status.Min.X, status.Min.Y, status.Max.X - 8, status.Max.Y), "modified", c.Metrics.SmallSize, c.Th.Warning, TextAlign.End);
		DrawScriptPopups(c, area, sd);
	}

	/// <summary>The first of two keys, or the mode with what the last command says, for the line under a script.</summary>
	private static string KeyState(ScriptDoc sd) => sd.Assist.Chord is { } chord ? chord + " ...   " : sd.Assist.Vim is { } vim ? vim.Status + "   " + (vim.Message != "" ? vim.Message + "   " : "") : "";

	/// <summary>Stores the text of a script document in its NPC.</summary>
	public void SaveScriptDoc(Doc doc, ScriptDoc sd)
	{
		if (sd.Owner is null)
		{
			SaveText(doc, sd, false);
			return;
		}
		if (sd.Owner.Level is not { } level)
			return;
		if (sd.Npc < 0 || sd.Npc >= level.Level.Objects.Count)
		{
			_status = "The NPC of this script is not in " + level.Name + " any more";
			return;
		}
		level.Snapshot();
		level.Level.Objects[sd.Npc].Code = sd.Editor.Text;
		sd.Original = sd.Editor.Text;
		level.Dirty = true;
		level.Touch();
		sd.Dirty = false;
		if (doc.Title.StartsWith('*'))
			doc.Title = doc.Title[1..];
		_status = "Script saved";
	}

	/// <summary>Opens the editor of the NPC on a tile; false, with a note in the status bar, when there is none.</summary>
	private bool OpenNpcScriptAt(Alpaxis.Forge.Editing.LevelDocument level, int tileX, int tileY)
	{
		if (Active < 0 || Active >= Docs.Count || Docs[Active].Level is null)
			return false;
		var objects = level.Level.Objects;
		for (var index = 0; index < objects.Count; index++)
		{
			if (objects[index].Type != LevelObjectKind.Npc || !ObjectShown(level, objects[index]))
				continue;
			if (ObjectTileMatch(level.Placed(objects[index]), tileX, tileY))
			{
				OpenNpcEditor(Docs[Active], index);
				return true;
			}
		}
		_status = string.Create(System.Globalization.CultureInfo.InvariantCulture, $"No NPC at {tileX}, {tileY}");
		return false;
	}
}
