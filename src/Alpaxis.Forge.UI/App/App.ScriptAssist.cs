using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading;
using Alpaxis.Forge.Geometry;
using Alpaxis.Forge.Scripting;
using Alpaxis.Forge.Scripting.Intelligence;
using Alpaxis.Forge.Scripting.Semantics;
using Alpaxis.Forge.Scripts;
using Alpaxis.Forge.Text;
using Alpaxis.Forge.Theme;
using Alpaxis.Forge.UI.Keys;
using Alpaxis.Forge.UI.Toolkit;

namespace Alpaxis.Forge.UI.App;

/// <summary>A place where a name is used.</summary>
internal sealed record ScriptUse(DefinitionKind Kind, string Script, int Line, string Text, int Offset, int Length);

/// <summary>What the script help shows and knows of one script editor.</summary>
internal sealed class ScriptAssist
{
	/// <summary>The open completion list; null when it is closed.</summary>
	public CompletionResult? Found { get; set; }

	/// <summary>How the open list was asked for.</summary>
	public CompletionTrigger Trigger { get; set; }

	/// <summary>A list to open once the script has been read, when the caret is still there.</summary>
	public (CompletionTrigger Trigger, bool Members, int Caret)? Later { get; set; }

	/// <summary>The suggestion that is selected.</summary>
	public int Selected { get; set; }

	/// <summary>The first row of the list that is shown.</summary>
	public int Top { get; set; }

	/// <summary>The call the caret is in; null when its help is closed.</summary>
	public SignatureHelpResult? Call { get; set; }

	/// <summary>Whether the call help follows the caret.</summary>
	public bool Calling { get; set; }

	/// <summary>The help that is shown for the pointer; null when none.</summary>
	public HoverContent? Hover { get; set; }

	/// <summary>Where the help is shown.</summary>
	public PointI Anchor { get; set; }

	/// <summary>Where the pointer was at that time; the help goes away when it moves on.</summary>
	public PointI Pointed { get; set; }

	/// <summary>The first of two keys that belong together, while the second is waited for.</summary>
	public KeyStroke? Chord { get; set; }

	/// <summary>The modes of the Neovim keys; null with other keys.</summary>
	public VimMode? Vim { get; set; }

	/// <summary>Whether the script is closed as soon as it is saved.</summary>
	public bool Closing { get; set; }

	/// <summary>Whether the text of the key pressed last is not written, because the key ended a pair of keys.</summary>
	public bool DropsText { get; set; }

	/// <summary>The character the pointer has rested on.</summary>
	public int Resting { get; set; } = -1;

	/// <summary>When the pointer came to rest.</summary>
	public DateTime RestingSince { get; set; }

	/// <summary>Whether the help for the resting character was looked up.</summary>
	public bool Looked { get; set; }

	/// <summary>The scroll position seen last.</summary>
	public int Scroll { get; set; }

	/// <summary>What the script declares, as of <see cref="ModelVersion"/>.</summary>
	public ScriptModel? Model { get; set; }

	/// <summary>The text version the model was made of.</summary>
	public int ModelVersion { get; set; } = -1;

	/// <summary>The mistakes found.</summary>
	public IReadOnlyList<Diagnostic> Problems { get; set; } = [];

	/// <summary>The text version and the state of the server's scripts the last check was asked for.</summary>
	public (int Version, int Help) Seen { get; set; } = (-1, -1);

	/// <summary>When the next check starts.</summary>
	public DateTime Due { get; set; }

	/// <summary>Whether a check is to start.</summary>
	public bool Waiting { get; set; }

	/// <summary>The check that is running.</summary>
	public CancellationTokenSource? Checking { get; set; }

	/// <summary>A definition that was not found yet, looked for again when a script arrives from the server.</summary>
	public (int Offset, int Caret, int Version, DateTime Until)? Wanted { get; set; }

	/// <summary>The text version and caret the framed brackets were found for.</summary>
	public (int Version, int Caret) Paired { get; set; } = (-1, -1);

	/// <summary>The text version and the text it was compared with to mark the changed lines.</summary>
	public (int Version, string Original) Compared { get; set; } = (-1, "");

	/// <summary>When the lines may be compared again.</summary>
	public DateTime CompareDue { get; set; }

	/// <summary>A message for the status bar.</summary>
	public string Note { get; set; } = "";

	/// <summary>Whether the list of uses is open.</summary>
	public bool UsesOpen { get; set; }

	/// <summary>The heading of the list of uses.</summary>
	public string UsesTitle { get; set; } = "";

	/// <summary>The uses found.</summary>
	public List<ScriptUse> Uses { get; set; } = [];

	/// <summary>The use that is selected.</summary>
	public int Use { get; set; }

	/// <summary>The first use shown.</summary>
	public int UseTop { get; set; }

	/// <summary>The placeholders left of the snippet that was inserted last, as ranges of the text.</summary>
	public List<(int Start, int End)> Stops { get; set; } = [];

	/// <summary>The placeholder that is selected.</summary>
	public int Stop { get; set; }

	/// <summary>The text version the blocks to fold were found in.</summary>
	public int Folded { get; set; } = -1;

	/// <summary>The steps the selection was grown in, to go back on.</summary>
	public List<(TextSelection From, TextSelection To)> Grown { get; } = [];

	/// <summary>The length of the text when the placeholders were last adjusted.</summary>
	public int StopLength { get; set; }
}

public sealed partial class ForgeEditor
{
	private static readonly TimeSpan HoverDelay = TimeSpan.FromMilliseconds(400);

	private Rgba CodeFunctionColor => _codeColors.Scopes["function.call"];

	/// <summary>Whether a script editor shows the stock editor colours.</summary>
	private bool DefaultCodeScheme => CodeScheme is "" or "Default" && !StyleActive;

	private bool ScriptKey(ScriptDoc sd, KeyEventData key)
	{
		var assist = sd.Assist;
		var editor = sd.Editor.Editor;
		var ctrl = (key.Modifiers & KeyModifiers.Ctrl) != 0;
		var shift = (key.Modifiers & KeyModifiers.Shift) != 0;
		if (MappedKey(sd, key, false))
			return true;
		if (LevelKeyIs(key, "save"))
		{
			SaveScript(sd);
			return true;
		}
		if (sd.Plain)
			return false;
		assist.Hover = null;
		if (assist.UsesOpen)
		{
			switch (key.Name)
			{
				case KeyNames.UpArrow or KeyNames.DownArrow:
					assist.Use = Math.Clamp(assist.Use + (key.Name == KeyNames.UpArrow ? -1 : 1), 0, Math.Max(0, assist.Uses.Count - 1));
					return true;
				case KeyNames.Return or KeyNames.Enter:
					OpenUse(sd, assist.Use);
					return true;
				default:
					assist.UsesOpen = false;
					if (key.Name == KeyNames.Escape)
						return true;
					break;
			}
		}
		if (assist.Found is { } found)
		{
			switch (key.Name)
			{
				case KeyNames.UpArrow or KeyNames.DownArrow or KeyNames.PageUp or KeyNames.PageDown:
					var step = key.Name switch { KeyNames.UpArrow => -1, KeyNames.DownArrow => 1, KeyNames.PageUp => -8, _ => 8 };
					assist.Selected = Math.Clamp(assist.Selected + step, 0, found.Items.Count - 1);
					return true;
				case KeyNames.Return or KeyNames.Enter or KeyNames.Tab when !ctrl:
					ConfirmSuggestion(sd, assist.Selected);
					return true;
				case KeyNames.Escape:
					assist.Found = null;
					return true;
			}
		}
		switch (key.Name)
		{
			case KeyNames.Space when ctrl && shift:
				assist.Calling = true;
				FindCall(sd);
				return true;
			case KeyNames.Space when ctrl:
				Suggest(sd, CompletionTrigger.UserRequested, false);
				return true;
			case KeyNames.Escape when assist.Calling:
				assist.Calling = false;
				assist.Call = null;
				return true;
			case KeyNames.Tab when assist.Stops.Count > 0 && !shift:
				return NextStop(sd, 1);
			case "F8":
				NextProblem(sd);
				return true;
		}
		return false;
	}

	private static bool NextStop(ScriptDoc sd, int step)
	{
		var assist = sd.Assist;
		var next = assist.Stop + step;
		if (next < 0 || next >= assist.Stops.Count)
		{
			assist.Stops = [];
			return false;
		}
		assist.Stop = next;
		var (start, end) = assist.Stops[next];
		sd.Editor.Editor.Select(start, end);
		return true;
	}

	private void ConfirmSuggestion(ScriptDoc sd, int index)
	{
		var assist = sd.Assist;
		var editor = sd.Editor.Editor;
		if (assist.Found is not { } found || index < 0 || index >= found.Items.Count)
		{
			assist.Found = null;
			return;
		}
		assist.Found = null;
		var item = found.Items[index];
		if (item.UsageKey != "")
		{
			Usage.Record(item.UsageKey);
			Host.WriteStore(UsageStore, System.Text.Encoding.UTF8.GetBytes(Usage.ToJson()));
		}
		var end = found.ReplaceStart + found.ReplaceLength;
		var text = new System.Text.StringBuilder(item.InsertText);
		var stops = new List<(int Start, int End)>();
		var called = item.Definition is { } known && known.Type.ToLowerInvariant() is "function" or "event" && !item.InsertText.StartsWith('$') && !item.InsertText.Contains('(', StringComparison.Ordinal) && (end >= editor.Text.Length || editor.Text[end] != '(');
		if (called)
		{
			text.Append('(');
			foreach (var parameter in item.Definition!.Parameters)
			{
				if (stops.Count > 0)
					text.Append(", ");
				var name = new string([.. parameter.Where(character => character is not ('$' or '{' or '}'))]);
				stops.Add((found.ReplaceStart + text.Length, found.ReplaceStart + text.Length + name.Length));
				text.Append(name);
			}
			text.Append(')');
		}
		assist.Vim?.OnCompleted();
		editor.Replace(found.ReplaceStart, end, text.ToString(), false);
		assist.Stops = stops;
		assist.Stop = 0;
		assist.StopLength = editor.Text.Length;
		if (stops.Count > 0)
			editor.Select(stops[0].Start, stops[0].End);
		else if (called)
			editor.SetCaret(found.ReplaceStart + text.Length - 1, false);
		assist.Calling |= called;
	}

	/// <summary>Draws a script editor with its scroll bar, reads its input and tells whether the text changed.</summary>
	private bool LayoutScriptEditor(UiContext c, RectI area, ScriptDoc sd)
	{
		var assist = sd.Assist;
		var state = sd.Editor;
		var editor = state.Editor;
		state.KeyHook = key => ScriptKey(sd, key);
		state.TypeHook = text => assist.DropsText || VimOf(sd)?.OnText(text) == true;
		state.ZoomHook = steps => KeepOption("scriptfontsize", Clamp(Shared.Number("scriptfontsize", 6, 48) + steps, 6, 48).ToString(CultureInfo.InvariantCulture));
		state.PasteHook = text => assist.DropsText || VimOf(sd)?.OnPaste(text) == true;
		if (VimOf(sd) is { } vim)
			vim.Editor.Keys = c.Frame.Keys;
		var before = editor.Version;
		var caretBefore = editor.Caret;
		var lengthBefore = editor.Text.Length;
		area = DrawFind(c, area, sd);
		FitScriptEditor(state);
		MarkScript(c, sd);
		var map = Shared.On("minimap") && area.Dx > c.Dp(360) ? RectI.From(area.Max.X - c.Dp(120), area.Min.Y, area.Max.X, area.Max.Y) : default;
		area = map.IsEmpty ? area : RectI.From(area.Min.X, area.Min.Y, map.Min.X, area.Max.Y);
		c.WithClip(area, () => c.CodeEditor(state, area));
		var changed = editor.Version != before;
		var moved = changed || editor.Caret != caretBefore;
		if (changed)
		{
			assist.Hover = null;
			ShiftProblems(sd, caretBefore, lengthBefore);
			if (assist.Stops.Count > 0)
				AdjustStops(sd);
		}
		if (state.ScrollY != assist.Scroll)
		{
			assist.Scroll = state.ScrollY;
			assist.Hover = null;
		}
		if (state.ContentHeight > area.Dy)
		{
			sd.Scroll.Offset = state.ScrollY;
			ScrollBar(c, sd.Window + "codeScroll", area, sd.Scroll, state.ContentHeight, false);
			if (sd.Scroll.Offset != state.ScrollY)
				state.ScrollY = sd.Scroll.Offset;
		}
		if (!map.IsEmpty)
		{
			c.MarkRect(sd.Window + "minimap", map);
			c.CodeMinimap(state, map);
		}
		if (sd.Plain && changed)
			state.Tokens = TextColors(sd.Path, editor.Text);
		if (sd.Plain)
			return changed;
		if (moved)
		{
			assist.Note = "";
			assist.UsesOpen = false;
		}
		KeepChecked(c, sd);
		UpdateCompletion(sd, state.Typed, moved);
		UpdateCall(sd, state.Typed, moved);
		UpdateHover(c, sd);
		if (moved && !changed)
			assist.Hover = null;
		if (state.Linked >= 0)
			GoToDefinition(sd, state.Linked, c.Frame.Now);
		if (changed)
			state.Tokens = ScriptHighlighter.Highlight(editor.Text);
		return changed;
	}

	private static void AdjustStops(ScriptDoc sd)
	{
		var assist = sd.Assist;
		var editor = sd.Editor.Editor;
		var delta = editor.Text.Length - assist.StopLength;
		assist.StopLength = editor.Text.Length;
		if (delta == 0 || assist.Stop >= assist.Stops.Count)
			return;
		var current = assist.Stops[assist.Stop];
		if (editor.Caret < current.Start || editor.Caret > current.End + delta)
		{
			assist.Stops = [];
			return;
		}
		assist.Stops[assist.Stop] = (current.Start, Math.Max(current.Start, current.End + delta));
		for (var later = assist.Stop + 1; later < assist.Stops.Count; later++)
			assist.Stops[later] = (assist.Stops[later].Start + delta, assist.Stops[later].End + delta);
	}

	private void UpdateCompletion(ScriptDoc sd, string typed, bool moved)
	{
		var assist = sd.Assist;
		var editor = sd.Editor.Editor;
		if (sd.Editor.More.Count > 0)
		{
			assist.Found = null;
			return;
		}
		if (typed != "")
		{
			var last = typed[^1];
			if (last == '.' || (last == ':' && editor.Caret >= 2 && editor.Text[editor.Caret - 2] == ':'))
				Suggest(sd, CompletionTrigger.UserRequested, true);
			else if (last == '$' || ScriptReference.IsWordChar(last))
				Suggest(sd, assist.Found is null ? CompletionTrigger.Interactive : assist.Trigger, false);
			else
				assist.Found = null;
			return;
		}
		if (!moved || assist.Found is not { } found)
			return;
		if (editor.HasSelection || editor.Caret < found.ReplaceStart || editor.Caret > editor.Text.Length || !editor.Text[found.ReplaceStart..editor.Caret].All(character => character == '$' || ScriptReference.IsWordChar(character)))
			assist.Found = null;
		else
			Suggest(sd, assist.Trigger, false);
	}

	/// <summary>Opens the completion list at the caret, or closes it when there is nothing to propose.</summary>
	/// <param name="sd">The script.</param>
	/// <param name="trigger">How it was asked for.</param>
	/// <param name="members">Whether only the members of what is before the caret are wanted.</param>
	/// <param name="selected">The row to select.</param>
	private void Suggest(ScriptDoc sd, CompletionTrigger trigger, bool members, int selected = 0)
	{
		var assist = sd.Assist;
		var editor = sd.Editor.Editor;
		if (!Shared.On("lsp"))
		{
			assist.Found = null;
			return;
		}
		LoadReference();
		var fits = Shared.On("lspcontext");
		var context = fits ? HelpContext(sd, trigger == CompletionTrigger.UserRequested && !members) : null;
		assist.Later = fits && context is null ? (trigger, members, editor.Caret) : null;
		var found = !members ? new CompletionEngine(_api).Propose(editor.Text, editor.Caret, TabOf(sd)?.Connection.Names.Players, trigger, context) : context is null ? null : ScriptIntelligence.Complete(context, editor.Caret, trigger);
		assist.Found = found is { Items.Count: > 0 } ? found : null;
		assist.Trigger = trigger;
		assist.Selected = Math.Clamp(selected, 0, Math.Max(0, (found?.Items.Count ?? 1) - 1));
		assist.Top = 0;
	}

	private void UpdateCall(ScriptDoc sd, string typed, bool moved)
	{
		var assist = sd.Assist;
		assist.Calling |= typed is "(" or ",";
		if (assist.Calling && (moved || assist.Call is null))
			FindCall(sd);
	}

	private void FindCall(ScriptDoc sd)
	{
		var assist = sd.Assist;
		assist.Call = SignatureHelp.At(sd.Editor.Text, sd.Editor.Editor.Caret, _api, null, Shared.On("lspsignature") ? HelpContext(sd, false) : null);
		assist.Calling = assist.Call is not null;
	}

	private void OpenUse(ScriptDoc sd, int index)
	{
		var assist = sd.Assist;
		assist.UsesOpen = false;
		if (index >= 0 && index < assist.Uses.Count)
			ShowTarget(sd, new DefinitionTarget(assist.Uses[index].Kind, assist.Uses[index].Script, assist.Uses[index].Offset, assist.Uses[index].Length, ""));
	}

	private void UpdateHover(UiContext c, ScriptDoc sd)
	{
		var assist = sd.Assist;
		var state = sd.Editor;
		var pointer = state.Area.LastPos;
		if (assist.Hover is not null && (Math.Abs(pointer.X - assist.Pointed.X) > c.Dp(24) || Math.Abs(pointer.Y - assist.Pointed.Y) > c.Dp(10)))
			assist.Hover = null;
		var index = state.PointerIndex;
		if (index != assist.Resting)
		{
			assist.Resting = index;
			assist.RestingSince = c.Frame.Now;
			assist.Looked = false;
		}
		if (index < 0 || assist.Looked || assist.Found is not null)
			return;
		if (c.Frame.Now - assist.RestingSince < HoverDelay)
		{
			c.Invalidate();
			return;
		}
		assist.Looked = true;
		assist.Hover = HelpAt(sd, index);
		assist.Anchor = assist.Pointed = pointer;
	}

	private HoverContent? HelpAt(ScriptDoc sd, int index) => HoverInfo.At(sd.Editor.Text, index, sd.Assist.Problems, _api, null, Shared.On("lsphover") ? HelpContext(sd, false) : null) is { Blocks.Count: > 0 } content ? content : null;

	private (Rgba Background, Rgba Foreground, Rgba Border, Rgba Selected) PopupColors(UiContext c)
	{
		if (DefaultCodeScheme)
			return (Rgba.Rgb(0x26292f), Rgba.Rgb(0xd8dee9), Rgba.Rgb(0x464d58), Rgba.Rgb(0x2f4866));
		return (c.Th.MenuBg, c.Th.MenuText, c.Th.BorderHover, c.Th.MenuHover);
	}

	/// <summary>Draws the completion list, the call help, the uses and the hover help over a script editor.</summary>
	private void DrawScriptPopups(UiContext c, RectI area, ScriptDoc sd)
	{
		var assist = sd.Assist;
		var (background, foreground, border, selected) = PopupColors(c);
		var caret = sd.Editor.CaretRect;
		if (assist.UsesOpen)
			DrawUses(c, area, sd, background, foreground, border, selected);
		else
			Area(sd.Window + "scriptUses").Reset();
		if (assist.Found is not null)
			caret = DrawCompletionList(c, area, sd, background, foreground, border, selected) is var list && list.Min.Y < caret.Min.Y ? list : caret;
		else
			Area(sd.Window + "scriptComplete").Reset();
		if (assist.Call is { } call)
			DrawCall(c, area, sd, call, caret, background, foreground, border);
		if (assist.Hover is not null && assist.Found is null && !assist.UsesOpen)
			DrawScriptHover(c, area, assist, background, foreground, border);
	}

	private Rgba KindColor(CompletionItemKind kind, Rgba foreground) => _codeColors.Scopes[kind switch
	{
		CompletionItemKind.Class or CompletionItemKind.Enum => "keyword.builtin",
		CompletionItemKind.Property or CompletionItemKind.Member => "variable.property",
		CompletionItemKind.Keyword => "keyword",
		CompletionItemKind.Constant => "number",
		CompletionItemKind.Player => "string",
		CompletionItemKind.Variable or CompletionItemKind.Identifier => "keyword.extras",
		_ => "function.call",
	}] is var color && color.A > 0 ? color : foreground;

	private static string KindLetter(CompletionItemKind kind) => kind switch
	{
		CompletionItemKind.Class => "C",
		CompletionItemKind.Property => "P",
		CompletionItemKind.Player => "@",
		CompletionItemKind.Identifier => "a",
		CompletionItemKind.Variable => "v",
		CompletionItemKind.Enum => "E",
		CompletionItemKind.Member => "m",
		CompletionItemKind.Keyword => "k",
		CompletionItemKind.Constant => "#",
		_ => "f",
	};

	private RectI DrawCompletionList(UiContext c, RectI area, ScriptDoc sd, Rgba background, Rgba foreground, Rgba border, Rgba selected)
	{
		var assist = sd.Assist;
		var found = assist.Found!;
		var items = found.Items;
		var face = c.Metrics.FontName;
		var rowH = c.Measure("Ag", 12, face, 1 << 20, TextAlign.Start).Y + c.Dp(8);
		var width = Math.Min(c.Dp(480), area.Dx);
		var item = items[assist.Selected];
		var details = Shared.On("lspdetails") ? c.Wrap(string.Join('\n', item.Summary.Split('\n').Where(line => line.Trim() != "").Take(4)), 12, face, width - c.Dp(16)).Take(4).ToList() : [];
		var lineH = rowH - c.Dp(5);
		var detailH = details.Count == 0 ? 0 : details.Count * lineH + c.Dp(8);
		var shown = Math.Max(1, Math.Min(items.Count, Math.Min(12, (area.Dy / 2 - detailH) / rowH)));
		var size = new PointI(width, shown * rowH + 2 + detailH);
		var caret = sd.Editor.CaretRect;
		var prefixWidth = found.Prefix == "" ? 0 : c.Measure(found.Prefix, 12, "monospace", 1 << 20, TextAlign.Start).X;
		var x = Math.Max(area.Min.X, Math.Min(caret.Min.X - prefixWidth, area.Max.X - size.X));
		var y = caret.Max.Y + 2;
		if (y + size.Y > area.Max.Y)
			y = Math.Max(area.Min.Y, caret.Min.Y - size.Y - 2);
		var box = RectI.From(x, y, x + size.X, y + size.Y);
		c.MarkRect("scriptComplete", box);
		if (assist.Selected < assist.Top)
			assist.Top = assist.Selected;
		if (assist.Selected >= assist.Top + shown)
			assist.Top = assist.Selected - shown + 1;
		var info = Area(sd.Window + "scriptComplete").Update(c.Frame, box, PointerCursor.Default);
		assist.Top = Math.Max(0, Math.Min(items.Count - shown, assist.Top + info.ScrollSteps));
		if (info.ScrollSteps != 0)
			assist.Selected = Math.Clamp(assist.Selected, assist.Top, assist.Top + shown - 1);
		c.Shadow(box);
		c.Fill(box, background);
		c.WithClip(box, () =>
		{
			for (var row = 0; row < shown; row++)
			{
				var index = assist.Top + row;
				var line = RectI.From(box.Min.X + 1, box.Min.Y + 1 + row * rowH, box.Max.X - 1, box.Min.Y + 1 + (row + 1) * rowH);
				c.MarkRect("scriptComplete:" + items[index].Label, line);
				var over = info.Hover && info.Position.Y + box.Min.Y >= line.Min.Y && info.Position.Y + box.Min.Y < line.Max.Y;
				if (over && info.Clicked)
				{
					ConfirmSuggestion(sd, index);
					c.Invalidate();
					return;
				}
				if (index == assist.Selected || over)
					c.Fill(line, index == assist.Selected ? selected : selected.WithAlpha(0x70));
				DrawSuggestion(c, line, items[index], found.Prefix, foreground);
			}
			if (details.Count == 0)
				return;
			var strip = RectI.From(box.Min.X + 1, box.Min.Y + 1 + shown * rowH, box.Max.X - 1, box.Max.Y - 1);
			c.Fill(strip, background.Mix(foreground, 0.06f));
			for (var row = 0; row < details.Count; row++)
				c.TextMid(RectI.From(strip.Min.X + c.Dp(8), strip.Min.Y + c.Dp(4) + row * lineH, strip.Max.X, strip.Min.Y + c.Dp(4) + (row + 1) * lineH), details[row], 12, row == 0 ? foreground : foreground.Mix(background, 0.3f), TextAlign.Start);
		});
		c.Stroke(box, 1, border);
		return box;
	}

	private void DrawSuggestion(UiContext c, RectI line, CompletionItem item, string prefix, Rgba foreground)
	{
		var face = c.Metrics.FontName;
		var color = KindColor(item.Kind, foreground);
		var side = line.Dy - c.Dp(6);
		var badge = RectI.From(line.Min.X + c.Dp(5), line.Min.Y + c.Dp(3), line.Min.X + c.Dp(5) + side, line.Min.Y + c.Dp(3) + side);
		c.Fill(badge, color.WithAlpha(0x38));
		c.TextMid(badge, KindLetter(item.Kind), 11, color, TextAlign.Center);
		var type = item.Definition?.Returns is { Length: > 0 } returns ? returns : item.Info.Split('\n').FirstOrDefault(text => text.StartsWith("Type: ", StringComparison.Ordinal)) is { } named ? named[6..] : item.KindLabel;
		var about = (type + "  " + item.Scope).Trim().ToLowerInvariant();
		var aboutX = line.Max.X - c.Dp(8) - c.Measure(about, 11, face, 1 << 20, TextAlign.Start).X;
		var x = badge.Max.X + c.Dp(8);
		var match = prefix == "" ? -1 : item.Label.IndexOf(prefix, StringComparison.OrdinalIgnoreCase);
		var pieces = match < 0 ? [(item.Label, false)] : new[] { (item.Label[..match], false), (item.Label.Substring(match, prefix.Length), true), (item.Label[(match + prefix.Length)..], false) };
		var room = Math.Max(x, aboutX - c.Dp(12));
		c.WithClip(RectI.From(line.Min.X, line.Min.Y, item.Kind == CompletionItemKind.Function || x + c.Measure(item.Label, 12, face, 1 << 20, TextAlign.Start).X > room ? room : line.Max.X, line.Max.Y), () =>
		{
			foreach (var (text, typed) in pieces)
			{
				if (text == "")
					continue;
				c.TextMid(RectI.From(x, line.Min.Y, x + 4096, line.Max.Y), text, 12, typed ? c.Th.Accent.Mix(foreground, 0.25f) : foreground, TextAlign.Start);
				x += c.Measure(text, 12, face, 1 << 20, TextAlign.Start).X;
			}
		});
		c.TextMid(RectI.From(aboutX, line.Min.Y, line.Max.X - c.Dp(8), line.Max.Y), about, 11, foreground.WithAlpha(0x90), TextAlign.Start);
	}

	/// <summary>Draws the function the caret is in the call of, with the current parameter marked.</summary>
	private void DrawCall(UiContext c, RectI area, ScriptDoc sd, SignatureHelpResult call, RectI above, Rgba background, Rgba foreground, Rgba border)
	{
		var face = c.Metrics.FontName;
		var pad = c.Dp(8);
		var lineH = c.Measure("Ag", 12, face, 1 << 20, TextAlign.Start).Y + c.Dp(3);
		var limit = Math.Min(c.Dp(620), area.Dx) - 2 * pad;
		var dim = foreground.Mix(background, 0.3f);
		var runs = new List<(string Text, Rgba Color)> { (call.CallName, CodeFunctionColor), ("(", foreground) };
		for (var index = 0; index < call.Definition.Parameters.Count; index++)
			runs.Add((call.Definition.Parameters[index] + (index + 1 < call.Definition.Parameters.Count ? ", " : ""), index == call.ActiveParameter ? c.Th.Accent.Mix(foreground, 0.25f) : dim));
		runs.Add((")", foreground));
		if (call.Definition.Returns != "")
			runs.Add(("  →  " + call.Definition.Returns, dim));
		var placed = new List<(int X, int Row, string Text, Rgba Color)>();
		var (x, row, widest) = (0, 0, 0);
		foreach (var (text, color) in runs)
		{
			var wide = c.Measure(text, 12, face, 1 << 20, TextAlign.Start).X;
			if (x > 0 && x + wide > limit)
				(x, row) = (c.Dp(16), row + 1);
			placed.Add((x, row, text, color));
			x += wide;
			widest = Math.Max(widest, x);
		}
		var about = call.ParameterDocumentation != "" ? call.ParameterDocumentation : call.Definition.Description;
		foreach (var line in about == "" ? [] : c.Wrap(about.Split("\n\n")[0], 12, face, limit).Take(3))
		{
			placed.Add((0, ++row, line, dim));
			widest = Math.Max(widest, c.Measure(line, 12, face, 1 << 20, TextAlign.Start).X);
		}
		var size = new PointI(widest + 2 * pad, (row + 1) * lineH + 2 * c.Dp(5));
		var at = new PointI(Math.Max(area.Min.X, Math.Min(above.Min.X, area.Max.X - size.X)), above.Min.Y - size.Y - c.Dp(3));
		if (at.Y < area.Min.Y)
			at = new PointI(at.X, sd.Assist.Found is null ? sd.Editor.CaretRect.Max.Y + c.Dp(3) : area.Min.Y);
		var box = RectI.From(at.X, at.Y, at.X + size.X, at.Y + size.Y);
		c.MarkRect("scriptCall", box);
		c.Shadow(box);
		c.Fill(box, background);
		foreach (var part in placed)
			c.TextMid(RectI.From(box.Min.X + pad + part.X, box.Min.Y + c.Dp(5) + part.Row * lineH, box.Max.X + 4096, box.Min.Y + c.Dp(5) + (part.Row + 1) * lineH), part.Text, 12, part.Color, TextAlign.Start);
		c.Stroke(box, 1, border);
	}

	private void DrawUses(UiContext c, RectI area, ScriptDoc sd, Rgba background, Rgba foreground, Rgba border, Rgba selected)
	{
		var assist = sd.Assist;
		var face = c.Metrics.FontName;
		var rowH = c.Measure("Ag", 12, face, 1 << 20, TextAlign.Start).Y + c.Dp(8);
		var shown = Math.Min(assist.Uses.Count, 12);
		var size = new PointI(Math.Min(c.Dp(640), area.Dx), (shown + 1) * rowH + 2);
		var caret = sd.Editor.CaretRect;
		var y = caret.Max.Y + 2 + size.Y > area.Max.Y ? Math.Max(area.Min.Y, caret.Min.Y - size.Y - 2) : caret.Max.Y + 2;
		var x = Math.Max(area.Min.X, Math.Min(caret.Min.X, area.Max.X - size.X));
		var box = RectI.From(x, y, x + size.X, y + size.Y);
		c.MarkRect("scriptUses", box);
		c.Shadow(box);
		var info = Area(sd.Window + "scriptUses").Update(c.Frame, box, PointerCursor.Default);
		assist.UseTop = Math.Clamp(assist.UseTop, assist.Use - shown + 1, assist.Use);
		assist.UseTop = Math.Max(0, Math.Min(assist.Uses.Count - shown, assist.UseTop + info.ScrollSteps));
		if (info.ScrollSteps != 0)
			assist.Use = Math.Clamp(assist.Use, assist.UseTop, assist.UseTop + shown - 1);
		c.Fill(box, background);
		c.TextMid(RectI.From(box.Min.X + c.Dp(8), box.Min.Y + 1, box.Max.X, box.Min.Y + 1 + rowH), assist.UsesTitle, 12, foreground.Mix(background, 0.3f), TextAlign.Start);
		c.WithClip(box, () =>
		{
			for (var row = 0; row < shown; row++)
			{
				var index = assist.UseTop + row;
				var use = assist.Uses[index];
				var line = RectI.From(box.Min.X + 1, box.Min.Y + 1 + (row + 1) * rowH, box.Max.X - 1, box.Min.Y + 1 + (row + 2) * rowH);
				c.MarkRect("scriptUses:" + index, line);
				var over = info.Hover && info.Position.Y + box.Min.Y >= line.Min.Y && info.Position.Y + box.Min.Y < line.Max.Y;
				if (over && info.Clicked)
				{
					OpenUse(sd, index);
					c.Invalidate();
					return;
				}
				if (index == assist.Use || over)
					c.Fill(line, index == assist.Use ? selected : selected.WithAlpha(0x70));
				var place = (use.Script == "" ? "this script" : use.Script) + ":" + use.Line.ToString(System.Globalization.CultureInfo.InvariantCulture);
				c.TextMid(RectI.From(line.Min.X + c.Dp(7), line.Min.Y, line.Max.X, line.Max.Y), place, 12, c.Th.Accent.Mix(foreground, 0.25f), TextAlign.Start);
				c.TextMid(RectI.From(line.Min.X + c.Dp(19) + c.Measure(place, 12, face, 1 << 20, TextAlign.Start).X, line.Min.Y, line.Max.X, line.Max.Y), use.Text, 12, foreground, TextAlign.Start);
			}
		});
		c.Stroke(box, 1, border);
	}

	private void DrawScriptHover(UiContext c, RectI area, ScriptAssist assist, Rgba background, Rgba foreground, Rgba border)
	{
		var pad = c.Dp(8);
		var width = Math.Min(c.Dp(480), area.Dx - 2 * pad);
		var rows = new List<(string Text, string Face, Rgba Color)>();
		foreach (var block in assist.Hover!.Blocks)
		{
			if (rows.Count > 0 && block.Bold)
				rows.Add(("", c.Metrics.FontName, foreground));
			var example = false;
			var text = block.Text.Replace("Script analysis — ", "", StringComparison.Ordinal);
			var color = !block.Bold ? foreground : text.StartsWith("Error: ", StringComparison.Ordinal) ? c.Th.Error : text.StartsWith("Warning: ", StringComparison.Ordinal) ? c.Th.Warning : text.StartsWith("Info: ", StringComparison.Ordinal) ? c.Th.Accent : CodeFunctionColor;
			foreach (var line in text.Replace("\t", "  ", StringComparison.Ordinal).Split('\n'))
			{
				if (example)
					rows.Add((line.TrimEnd('\r'), "monospace", CodeFunctionColor));
				else
					rows.AddRange(c.Wrap(line, 12, c.Metrics.FontName, width - 2 * pad).Select(part => (part, c.Metrics.FontName, color)));
				example |= line.Trim() == "Example:";
			}
		}
		var lineH = c.Measure("Ag", 12, c.Metrics.FontName, 1 << 20, TextAlign.Start).Y + 2;
		rows = rows.Take(Math.Max(1, (area.Dy - 2 * pad) / lineH)).ToList();
		var size = new PointI(Math.Min(width, rows.Max(row => c.Measure(row.Text, 12, row.Face, 1 << 20, TextAlign.Start).X) + 2 * pad), rows.Count * lineH + 2 * pad);
		var at = new PointI(assist.Anchor.X, assist.Anchor.Y - size.Y - pad);
		if (at.Y < area.Min.Y)
			at = new PointI(at.X, Math.Min(assist.Anchor.Y + pad * 2, area.Max.Y - size.Y));
		at = new PointI(Math.Max(area.Min.X, Math.Min(at.X, area.Max.X - size.X)), at.Y);
		var box = RectI.From(at.X, at.Y, at.X + size.X, at.Y + size.Y);
		c.MarkRect("scriptHover", box);
		c.Shadow(box);
		c.Fill(box, background);
		c.Stroke(box, 1, border);
		c.WithClip(box, () =>
		{
			for (var index = 0; index < rows.Count; index++)
				c.TextFont(RectI.From(box.Min.X + pad, box.Min.Y + pad + index * lineH, box.Min.X + 4096, box.Min.Y + pad + (index + 1) * lineH), rows[index].Text, 12, rows[index].Face, rows[index].Color, TextAlign.Start);
		});
	}
}
