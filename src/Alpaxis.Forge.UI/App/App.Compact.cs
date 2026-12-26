using System;
using System.Collections.Generic;
using System.Linq;
using Alpaxis.Forge.Geometry;
using Alpaxis.Forge.Theme;
using Alpaxis.Forge.UI.Toolkit;

namespace Alpaxis.Forge.UI.App;

public sealed partial class ForgeEditor
{
	private (int Width, int Height) _fullSize;
	private (int Width, int Height) _compactSize;

	/// <summary>The document that waits behind the small window until the whole editor is back.</summary>
	private Doc? _behind;
	private Doc? _compactShown;
	private bool _compactSettled;
	private bool? _compactNext;

	/// <summary>Whether the window is small and has only the server, its chat, and open scripts and pictures.</summary>
	public bool Compact { get; private set; }

	/// <summary>Whether the output is folded; it never is while it has the small window for itself.</summary>
	private bool Folded => OutputFolded && !(Compact && Active < 0);

	private static bool FitsCompact(Doc doc) => doc.Kind is DocKind.Script or DocKind.Picture or DocKind.Convert or DocKind.Panel;

	/// <summary>Changes between the small window and the whole editor.</summary>
	/// <param name="on">Whether the window becomes small.</param>
	public void SetCompact(bool on)
	{
		if (Compact == on)
			return;
		if (on && PlayMode)
			EndPlay();
		if (!on && Active < 0)
			Active = _behind is not null && Docs.IndexOf(_behind) is >= 0 and var behind ? behind : NearDoc(Docs.Count - 1);
		_fullSize = on ? (_winW, _winH) : _fullSize;
		(Compact, _compactSettled, _behind) = (on, false, null);
		CloseModals();
		Host.FitWindow(on, _compactSize.Width, _compactSize.Height);
		SaveSettings();
	}

	/// <summary>Uses what the settings say about the small window.</summary>
	private void LoadCompact(SettingsData settings)
	{
		(Compact, _compactSettled, _compactSize) = (settings.Compact ?? false, false, (settings.CompactWidth ?? 0, settings.CompactHeight ?? 0));
		if (Compact)
			Host.FitWindow(true, _compactSize.Width, _compactSize.Height);
	}

	/// <summary>Keeps documents without a place in the small window behind it; one that is opened there brings the whole editor back.</summary>
	private void KeepCompact()
	{
		if (_compactNext is { } next)
			SetCompact(next);
		_compactNext = null;
		if (!Compact)
			return;
		if (Host.CanResize && (_winW, _winH) != _fullSize)
			_compactSize = (_winW, _winH);
		if (Active >= 0 && Active < Docs.Count && !FitsCompact(Docs[Active]))
		{
			if (_compactSettled && !_sessionRestoring && (_compactShown is null || Docs.Contains(_compactShown)))
			{
				SetCompact(false);
				return;
			}
			_behind = Docs[Active];
			Active = Docs.FindLastIndex(doc => doc.View is null && FitsCompact(doc));
		}
		_compactSettled = true;
		_compactShown = Active >= 0 && Active < Docs.Count ? Docs[Active] : null;
	}

	/// <summary>The positions of the documents that have a tab now.</summary>
	private List<int> TabbedDocs() => [.. Enumerable.Range(0, Docs.Count).Where(index => Docs[index].View == _view && (!Compact || FitsCompact(Docs[index])))];

	/// <summary>The position of the document a tab belongs to; -1 when there is none.</summary>
	private int DocOfTab(int tab) => TabbedDocs() is var shown && tab >= 0 && tab < shown.Count ? shown[tab] : -1;

	/// <summary>Draws the button that changes between the small window and the whole editor, left of another button.</summary>
	private RectI DrawCompactButton(UiContext c, RectI beside)
	{
		var label = Compact ? "Editor" : "Compact";
		var place = RectI.From(beside.Min.X - LabelWidth(c, label) - 3, beside.Min.Y, beside.Min.X - 3, beside.Max.Y);
		c.MarkRect("output.compact", place);
		if (c.Button(Bs("outputCompact"), place, label, new ButtonOptions { Kind = ButtonKind.Toolbar, Tooltip = Compact ? "Bring the whole editor back" : "A small window with only the server, its chat and your scripts" }))
			AskCompact(c, !Compact);
		return place;
	}

	private void AskCompact(UiContext c, bool on)
	{
		_compactNext = on;
		c.Invalidate();
	}

	/// <summary>Draws what the small window shows while there is neither a server nor a script.</summary>
	private void DrawCompactEmpty(UiContext c, RectI r)
	{
		c.Fill(r, c.Th.WindowBg);
		var connect = Centered(r, c.Dp(190), c.Dp(30)).Add(new PointI(0, -c.Dp(20)));
		c.MarkRect("compact.connect", connect);
		if (c.Button(Bs("compactConnect"), connect, "Connect to a server", new ButtonOptions { Kind = ButtonKind.Toolbar, Icon = Icon("link", c.Th.Text), IconSize = 13 }))
			ToggleSignIn();
		var back = connect.Add(new PointI(0, c.Dp(38)));
		c.MarkRect("output.compact", back);
		if (c.Button(Bs("outputCompact"), back, "Back to the Editor", new ButtonOptions { Kind = ButtonKind.Toolbar }))
			AskCompact(c, false);
	}

	/// <summary>Draws the tools of a script at the right of the tabs, where the small window has no bar for them; returns where they begin.</summary>
	private int DrawCompactTools(UiContext c, RectI r)
	{
		if (ActiveScript(out var doc) is not { } script)
			return r.Max.X;
		var size = c.Dp(24);
		var x = r.Max.X - c.Dp(4);
		c.Fill(r, c.Th.Panel);
		c.Fill(RectI.From(r.Min.X, r.Max.Y - 1, r.Max.X, r.Max.Y), c.Th.BorderHover);
		bool Tool(string id, string icon, string tip, bool active = false)
		{
			var place = RectI.From(x - size, r.Min.Y + (r.Dy - size) / 2, x, r.Min.Y + (r.Dy - size) / 2 + size);
			x = place.Min.X - 3;
			c.MarkRect("mainToolbar:" + id, place);
			return c.Button(Bs(id), place, "", new ButtonOptions { Kind = ButtonKind.Toolbar, Icon = Icon(icon, IconWhite), IconSize = 13, Active = active, Tooltip = tip });
		}
		if (Tool("scriptCopy", "copy", "Copy All"))
			CopyScript(c, doc!, script);
		if (!script.Plain && Tool("scriptReference", "book-outline", "GameScript Reference"))
			OpenReference();
		if (!script.Plain && Tool("scriptBeautify", "code", "Beautify (Shift+Alt+F)"))
			FormatScript(doc!, script);
		if (Tool("scriptFind", "search", "Find and Replace (Ctrl+H)", _find.For == script && _find.Mode != FindMode.Line))
			ToggleFind(script);
		if (Tool("save", "save", "Save (Ctrl+S)"))
			SaveActive();
		return x - c.Dp(4);
	}

	private void ToggleFind(ScriptDoc script)
	{
		if (_find.For == script)
			_find.For = null;
		else
			OpenFind(script, FindMode.Replace, true);
	}

	private void CopyScript(UiContext c, Doc doc, ScriptDoc script)
	{
		c.Frame.Keys.ClipboardOut = script.Editor.Text;
		_status = "Copied " + NameOf(doc);
	}
}
