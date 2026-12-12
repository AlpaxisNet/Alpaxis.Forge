using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using Alpaxis.Forge.Geometry;
using Alpaxis.Forge.Scripts;
using Alpaxis.Forge.Theme;
using Alpaxis.Forge.UI.Toolkit;

namespace Alpaxis.Forge.UI.App;

/// <summary>A function or variable of the script language, as the reference lists it.</summary>
public sealed class RefFunction
{
	/// <summary>The name.</summary>
	public string Name { get; set; } = "";

	/// <summary>The parameters as written in the reference.</summary>
	public List<string> Params { get; set; } = [];

	/// <summary>What it returns.</summary>
	public string Returns { get; set; } = "";

	/// <summary>Where it applies: player, NPC, level or everywhere.</summary>
	public string Scope { get; set; } = "";

	/// <summary>What it does.</summary>
	public string Description { get; set; } = "";

	/// <summary>An example of its use.</summary>
	public string Example { get; set; } = "";

	/// <summary>The name with its parameters.</summary>
	public string Signature() => Name + "(" + string.Join(", ", Params) + ")";
}

/// <summary>One suggestion of the completion list.</summary>
/// <param name="Label">The name shown.</param>
/// <param name="Kind">Function or variable.</param>
/// <param name="Description">The scope and return type.</param>
/// <param name="NewText">The text inserted; a snippet has numbered places in it.</param>
/// <param name="Snippet">Whether the text is a snippet.</param>
public sealed record CompletionCandidate(string Label, string Kind, string Description, string NewText, bool Snippet);

/// <summary>What a script editor needs beside the editor itself: the completion list, the places of a snippet and the hover help.</summary>
/// <param name="editor">The editor it serves.</param>
public sealed class ScriptAssist(CodeEditorState editor)
{
	/// <summary>The editor it serves.</summary>
	public CodeEditorState Editor { get; } = editor;

	/// <summary>The entry the pointer rests on.</summary>
	public RefFunction? Hover { get; set; }

	/// <summary>Where the hover help is anchored, in window pixels.</summary>
	public PointI Anchor { get; set; }

	/// <summary>The scroll bar's offset.</summary>
	public ScrollState Scroll { get; } = new();

	/// <summary>Whether the completion list is open.</summary>
	public bool Active { get; set; }

	/// <summary>Whether a suggestion was confirmed and the text must be highlighted again.</summary>
	public bool Confirmed { get; set; }

	/// <summary>Whether the list was opened with the keyboard.</summary>
	public bool ByKey { get; set; }

	/// <summary>The suggestions.</summary>
	public List<CompletionCandidate> Items { get; set; } = [];

	/// <summary>The suggestion that is selected.</summary>
	public int Selected { get; set; }

	/// <summary>The first suggestion shown.</summary>
	public int Top { get; set; }

	/// <summary>Where the word being completed starts.</summary>
	public int PrefixStart { get; set; }

	/// <summary>The places of the snippet that was inserted last, in the order the Tab key visits them.</summary>
	public List<(int Start, int End)> Stops { get; set; } = [];

	/// <summary>The place that is selected.</summary>
	public int Stop { get; set; }

	/// <summary>The text of the previous frame.</summary>
	public string LastText { get; set; } = "";

	/// <summary>The caret of the previous frame.</summary>
	public int LastCaret { get; set; }

	/// <summary>The pointer position the hover help was last measured at.</summary>
	public PointI LastPointer { get; set; }

	/// <summary>When the pointer came to rest.</summary>
	public DateTime PointerSince { get; set; }

	/// <summary>Whether a hover lookup waits for the pointer to rest.</summary>
	public bool DwellPending { get; set; }
}

public sealed partial class ForgeEditor
{
	/// <summary>The entries of the script reference, or null until they are loaded.</summary>
	public List<RefFunction>? RefApi { get; set; }

	/// <summary>Starts loading the script reference; the entries appear in <see cref="RefApi"/>.</summary>
	partial void LoadReference();

	private static readonly string[] SchemeNamesLight = ["Fusion Light", "Light Style"];

	private static readonly Dictionary<string, (uint Background, uint Foreground)> CodeSchemeSurfaces = new()
	{
		["Fusion Dark"] = (0x1e1e1e, 0xe8e8e8),
		["Dark Style"] = (0x1e1e1e, 0xcccccc),
		["Dark Orange"] = (0x2a1f1a, 0xffaa55),
		["Aqua"] = (0x0a1a1f, 0x55ffff),
		["Elegant Dark"] = (0x1a1a1a, 0xe8e8e8),
		["Material Dark"] = (0x121212, 0xffffff),
		["Ayu Mirage"] = (0x1f2430, 0xcbccc6),
		["Dracula"] = (0x282a36, 0xf8f8f2),
	};

	/// <summary>The colours of a code colour scheme as 24-bit values: background, foreground, selection, line, line number, comment, quoted, number, keyword, builtin, extras, function, property, operator, delimiter.</summary>
	public static uint[] CodePalette(string name)
	{
		if (SchemeNamesLight.Contains(name))
			return [0xffffff, 0x1a1a1a, 0xcfe3ff, 0xf5f5f5, 0x888888, 0x68707a, 0x8a5a00, 0x7a38a8, 0xb00045, 0x6b2f92, 0xa04d00, 0x23753d, 0x1d6a85, 0x9a1743, 0x303030];
		if (CodeSchemeSurfaces.TryGetValue(name, out var surface))
			return [surface.Background, surface.Foreground, 0x264f78, surface.Background, 0x858585, 0x75715e, 0xe6db74, 0xbe84ff, 0xf92672, 0xbe84ff, 0xf92672, 0xa6e22b, 0x74b0df, surface.Foreground, 0xdcdcdc];
		return [0x33322b, 0xf8f8f2, 0x444444, 0x333333, 0xbebeba, 0x75715e, 0xe6db74, 0xbe84ff, 0xf92672, 0xbe84ff, 0xf57900, 0xa6e22b, 0x3f8c61, 0xf92672, 0xffffff];
	}

	/// <summary>The colours of a code editor for a colour scheme.</summary>
	public static CodeColors CodeColorScheme(string name)
	{
		var p = CodePalette(name);
		return new CodeColors
		{
			Background = Rgba.Rgb(p[0]),
			Foreground = Rgba.Rgb(p[1]),
			Selection = Rgba.Rgb(p[2]),
			Line = Rgba.Rgb(p[3]),
			LineNumber = Rgba.Rgb(p[4]),
			Scopes = new Dictionary<string, Rgba>
			{
				["comment"] = Rgba.Rgb(p[5]),
				["string"] = Rgba.Rgb(p[6]),
				["number"] = Rgba.Rgb(p[7]),
				["number.float"] = Rgba.Rgb(p[7]),
				["keyword"] = Rgba.Rgb(p[8]),
				["keyword.memory"] = Rgba.Rgb(p[8]),
				["keyword.builtin"] = Rgba.Rgb(p[9]),
				["keyword.extras"] = Rgba.Rgb(p[10]),
				["function.call"] = Rgba.Rgb(p[11]),
				["variable.property"] = Rgba.Rgb(p[12]),
				["operator"] = Rgba.Rgb(p[13]),
				["delimiter"] = Rgba.Rgb(p[14]),
			},
		};
	}

	/// <summary>Makes a script editor with the text and colours of the current scheme.</summary>
	public CodeEditorState NewScriptEditor(string code)
	{
		var editor = new CodeEditorState
		{
			Font = "monospace",
			Size = 12,
			LineHeight = 1.35,
			LineNumbers = true,
			GutterGap = 10,
			Colors = CodeColorScheme(CodeScheme),
		};
		editor.Editor.TabWidth = 2;
		editor.Editor.SoftTab = true;
		editor.SetText(code);
		editor.Tokens = ScriptHighlighter.Highlight(code);
		return editor;
	}

	private static bool IsScriptWord(char r) => r == '_' || (r <= 127 && char.IsLetterOrDigit(r));

	private static bool CanStartCompletion(CodeEditorState editor, char input, int caret)
	{
		if (input != '$' && !IsScriptWord(input))
			return false;
		return input == '$' || input == '_' || !ScriptHighlighter.Highlight(editor.Text).Any(t => t.Start < caret && ((t.Scope == "comment" && caret <= t.End) || (t.Scope == "string" && caret < t.End)));
	}

	private static int PrefixStartAt(string text, int caret)
	{
		var n = 0;
		while (n < caret && IsScriptWord(text[caret - 1 - n]))
			n++;
		if (n < caret && text[caret - 1 - n] == '$')
			n++;
		return caret - n;
	}

	/// <summary>Lists the entries of the reference that start with a prefix, as completion suggestions.</summary>
	public static List<CompletionCandidate> ScriptSuggestions(IEnumerable<RefFunction> list, string prefix)
	{
		var result = new List<CompletionCandidate>();
		foreach (var f in list)
		{
			if (!f.Name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
				continue;
			var description = f.Scope;
			if (f.Returns != "")
				description = (description + " → " + f.Returns).Trim();
			if (f.Name.StartsWith('$'))
			{
				result.Add(new CompletionCandidate(f.Name, "variable", description, f.Name, false));
				continue;
			}
			var parameters = f.Params.Select((p, i) => string.Create(CultureInfo.InvariantCulture, $"${{{i + 1}:{p.Replace("$", "", StringComparison.Ordinal).Replace("{", "", StringComparison.Ordinal).Replace("}", "", StringComparison.Ordinal).Replace("\\", "", StringComparison.Ordinal)}}}")).ToList();
			if (parameters.Count == 0)
				parameters = ["$0"];
			result.Add(new CompletionCandidate(f.Name, "function", description, f.Name + "(" + string.Join(", ", parameters) + ")", true));
		}
		result.Sort((a, b) => string.CompareOrdinal(a.Label.ToLowerInvariant(), b.Label.ToLowerInvariant()));
		return result;
	}

	/// <summary>Finds the entry of the reference for the word that covers an offset of the code.</summary>
	public static RefFunction? HoverFunction(IReadOnlyList<RefFunction> list, string code, int off)
	{
		if (off < 0 || off >= code.Length || !IsScriptWord(code[off]))
			return null;
		int from = off, to = off;
		while (from > 0 && IsScriptWord(code[from - 1]))
			from--;
		while (to < code.Length && IsScriptWord(code[to]))
			to++;
		var word = code[from..to];
		foreach (var name in new[] { word, "$" + word })
		{
			var found = list.FirstOrDefault(f => f.Name == name);
			if (found is not null)
				return found;
		}
		return null;
	}

	/// <summary>Makes the assist of an editor, or keeps the one that serves it.</summary>
	public static ScriptAssist AssistFor(ScriptAssist? current, CodeEditorState editor) => current is not null && ReferenceEquals(current.Editor, editor) ? current : new ScriptAssist(editor);

	private static (string Text, List<(int Start, int End)> Stops) ExpandSnippet(string template)
	{
		var text = new StringBuilder();
		var numbered = new List<(int Number, int Start, int End)>();
		for (var i = 0; i < template.Length; i++)
		{
			if (template[i] == '$' && i + 1 < template.Length && template[i + 1] == '{')
			{
				var colon = template.IndexOf(':', i);
				var close = template.IndexOf('}', i);
				if (colon > 0 && close > colon && int.TryParse(template[(i + 2)..colon], NumberStyles.None, CultureInfo.InvariantCulture, out var number))
				{
					var start = text.Length;
					text.Append(template, colon + 1, close - colon - 1);
					numbered.Add((number, start, text.Length));
					i = close;
					continue;
				}
			}
			if (template[i] == '$' && i + 1 < template.Length && template[i + 1] == '0')
			{
				numbered.Add((int.MaxValue, text.Length, text.Length));
				i++;
				continue;
			}
			text.Append(template[i]);
		}
		return (text.ToString(), [.. numbered.OrderBy(stop => stop.Number).Select(stop => (stop.Start, stop.End))]);
	}

	private void ConfirmCompletion(ScriptAssist assist, int index)
	{
		var model = assist.Editor.Editor;
		var item = assist.Items[index];
		var start = assist.PrefixStart;
		var caret = model.Caret;
		assist.Active = false;
		assist.Stops = [];
		if (!item.Snippet)
		{
			model.Replace(start, caret, item.NewText, false);
		}
		else
		{
			var (text, stops) = ExpandSnippet(item.NewText);
			model.Replace(start, caret, text, false);
			assist.Stops = [.. stops.Select(stop => (stop.Start + start, stop.End + start))];
			assist.Stop = 0;
			if (assist.Stops.Count > 0)
				model.Select(assist.Stops[0].Start, assist.Stops[0].End);
		}
		assist.Confirmed = true;
	}

	private void OpenCompletion(ScriptAssist assist, bool byKey)
	{
		var model = assist.Editor.Editor;
		var start = PrefixStartAt(model.Text, model.Caret);
		LoadReference();
		var items = ScriptSuggestions(RefApi ?? [], model.Text[start..model.Caret]);
		assist.Active = items.Count > 0;
		assist.ByKey = byKey;
		assist.Items = items;
		assist.Selected = 0;
		assist.Top = 0;
		assist.PrefixStart = start;
	}

	private void UpdateCompletion(ScriptAssist assist, string oldText, int oldCaret)
	{
		var model = assist.Editor.Editor;
		var text = model.Text;
		var caret = model.Caret;
		var typed = text.Length == oldText.Length + 1 && caret == oldCaret + 1 && caret > 0 ? text[caret - 1] : '\0';
		if (!assist.Active)
		{
			if (typed != '\0' && CanStartCompletion(assist.Editor, typed, caret))
				OpenCompletion(assist, false);
			return;
		}
		if (typed != '\0' && typed != '$' && !IsScriptWord(typed))
		{
			assist.Active = false;
			return;
		}
		var start = PrefixStartAt(text, caret);
		if (caret < assist.PrefixStart || (start == caret && !assist.ByKey))
		{
			assist.Active = false;
			return;
		}
		OpenCompletion(assist, assist.ByKey);
	}

	/// <summary>Draws a script editor with completion and hover help and reports whether the text changed.</summary>
	public bool LayoutScriptEditor(UiContext c, RectI area, ScriptAssist assist)
	{
		var editor = assist.Editor;
		var model = editor.Editor;
		Rgba bg = c.Th.MenuBg, fg = c.Th.MenuText, border = c.Th.BorderHover, selected = c.Th.MenuHover;
		if (CodeScheme == "Default")
		{
			bg = Rgba.Rgb(0x33322b);
			fg = Rgba.Rgb(0xf8f8f2);
			border = Rgba.Rgb(0x555753);
			selected = Rgba.Rgb(0x444444);
		}
		editor.Colors = CodeColorScheme(CodeScheme);
		var focused = c.Frame.IsFocused(editor);
		if (focused)
		{
			var kept = new List<KeyEventData>();
			foreach (var key in c.Frame.Keys.TakeKeys(editor))
			{
				var used = false;
				if (key.Pressed && assist.Active)
				{
					used = true;
					switch (key.Name)
					{
						case KeyNames.UpArrow:
							assist.Selected = (assist.Selected + assist.Items.Count - 1) % assist.Items.Count;
							break;
						case KeyNames.DownArrow:
							assist.Selected = (assist.Selected + 1) % assist.Items.Count;
							break;
						case KeyNames.Return or KeyNames.Enter or KeyNames.Tab:
							ConfirmCompletion(assist, assist.Selected);
							break;
						case KeyNames.Escape:
							assist.Active = false;
							break;
						default:
							used = false;
							break;
					}
				}
				else if (key.Pressed && assist.Stops.Count > 0 && key.Name == KeyNames.Tab && (key.Modifiers & KeyModifiers.Shift) == 0)
				{
					assist.Stop++;
					if (assist.Stop >= assist.Stops.Count)
					{
						assist.Stops = [];
					}
					else
					{
						model.Select(assist.Stops[assist.Stop].Start, assist.Stops[assist.Stop].End);
					}
					used = true;
				}
				else if (key.Pressed && key.Name == KeyNames.Space && (key.Modifiers & KeyModifiers.Ctrl) != 0)
				{
					OpenCompletion(assist, true);
					used = true;
				}
				else if (key.Pressed && key.Name == KeyNames.Escape && assist.Stops.Count > 0)
				{
					assist.Stops = [];
				}
				if (!used)
					kept.Add(key);
			}
			c.Frame.Keys.Return(kept);
		}
		var before = model.Version;
		var oldText = model.Text;
		var oldCaret = model.Caret;
		c.CodeEditor(editor, area);
		var changed = model.Version != before;
		if (changed)
		{
			assist.Hover = null;
			if (assist.Stops.Count > 0 && model.Text.Length != oldText.Length)
				assist.Stops = [];
			LoadReference();
			UpdateCompletion(assist, oldText, oldCaret);
		}
		var lineHeight = Math.Max(1, (int)Math.Round(c.Sp(editor.Size) * editor.LineHeight, MidpointRounding.AwayFromZero));
		var content = model.LineCount * lineHeight;
		assist.Scroll.Offset = editor.ScrollY;
		if (content > area.Dy)
		{
			ScrollBar(c, "codeScroll", area, assist.Scroll, content);
			editor.ScrollY = assist.Scroll.Offset;
		}
		if (assist.Confirmed)
		{
			assist.Confirmed = false;
			changed = true;
			c.Invalidate();
		}
		if (changed)
			editor.Tokens = ScriptHighlighter.Highlight(model.Text);
		assist.LastText = model.Text;
		assist.LastCaret = model.Caret;
		TrackHover(c, area, assist, lineHeight);
		if (assist.Active)
			DrawCompletionPopup(c, area, assist, lineHeight, bg, fg, border, selected);
		else if (assist.Hover is not null)
			DrawScriptHover(c, area, assist, bg, fg, border);
		return changed;
	}

	private int ColumnX(UiContext c, CodeEditorState editor, string text, int column)
	{
		var font = c.FieldFont(editor.Size);
		var space = c.Painter.Advance(' ', font);
		var x = 0.0;
		for (var index = 0; index < column && index < text.Length; index++)
			x += text[index] == '\t' ? editor.Editor.TabWidth * space : c.Painter.Advance(text[index], font);
		return (int)Math.Round(x);
	}

	private int GutterWidth(UiContext c, CodeEditorState editor)
	{
		var font = c.FieldFont(editor.Size);
		var digits = Math.Max(2, editor.Editor.LineCount.ToString(CultureInfo.InvariantCulture).Length);
		return editor.LineNumbers ? (int)Math.Ceiling(digits * c.Painter.Advance('0', font)) + c.Dp(editor.GutterGap) * 2 : c.Dp(editor.GutterGap);
	}

	private void TrackHover(UiContext c, RectI area, ScriptAssist assist, int lineHeight)
	{
		var pointer = assist.Editor.Area.LastPos;
		var inside = pointer.In(area);
		if (pointer != assist.LastPointer)
		{
			assist.LastPointer = pointer;
			assist.PointerSince = c.Frame.Now;
			assist.DwellPending = inside;
			var moved = pointer - assist.Anchor;
			if (!inside || Math.Abs(moved.X) > c.Dp(24) || Math.Abs(moved.Y) > c.Dp(10))
				assist.Hover = null;
			return;
		}
		if (!assist.DwellPending)
			return;
		if (c.Frame.Now - assist.PointerSince < TimeSpan.FromMilliseconds(400))
		{
			c.Invalidate();
			return;
		}
		assist.DwellPending = false;
		LoadReference();
		if (RefApi is null)
			return;
		var editor = assist.Editor;
		var line = (pointer.Y - area.Min.Y + editor.ScrollY) / lineHeight;
		if (line < 0 || line >= editor.Editor.LineCount)
			return;
		var text = editor.Editor.Line(line);
		var x = pointer.X - area.Min.X - GutterWidth(c, editor) + editor.ScrollX;
		var column = 0;
		while (column < text.Length && ColumnX(c, editor, text, column + 1) <= x)
			column++;
		var found = HoverFunction(RefApi, editor.Text, editor.Editor.IndexOf(line, column));
		assist.Hover = found;
		assist.Anchor = pointer;
		c.Invalidate();
	}

	private void DrawCompletionPopup(UiContext c, RectI area, ScriptAssist assist, int lineHeight, Rgba bg, Rgba fg, Rgba border, Rgba selected)
	{
		var editor = assist.Editor;
		var model = editor.Editor;
		var caretLine = model.LineOf(model.Caret);
		var caretText = model.Line(caretLine);
		var caretColumn = model.Caret - model.LineStarts[caretLine];
		var caretX = area.Min.X + GutterWidth(c, editor) + ColumnX(c, editor, caretText, caretColumn) - editor.ScrollX;
		var caretY = area.Min.Y + caretLine * lineHeight - editor.ScrollY;
		var width = Math.Min(c.Dp(430), area.Dx);
		var rowH = Math.Max(c.Dp(20), lineHeight);
		var rows = Math.Max(1, Math.Min(assist.Items.Count, Math.Min(c.Dp(200), area.Dy) / rowH));
		var height = rows * rowH + 2;
		var at = new PointI(Math.Max(area.Min.X, Math.Min(caretX, area.Max.X - width)), caretY + lineHeight);
		if (at.Y + height > area.Max.Y)
			at = new PointI(at.X, Math.Max(area.Min.Y, caretY - height));
		var box = RectI.From(at.X, at.Y, at.X + width, at.Y + height);
		c.MarkRect("scriptCompletion", box);
		if (assist.Selected < assist.Top)
			assist.Top = assist.Selected;
		if (assist.Selected >= assist.Top + rows)
			assist.Top = assist.Selected - rows + 1;
		assist.Top = Math.Max(0, Math.Min(assist.Top, assist.Items.Count - rows));
		c.Fill(box, bg);
		c.Stroke(box, 1, border);
		var info = Area("scriptCompletionList").Update(c.Frame, box);
		var mouse = info.Position + box.Min;
		c.WithClip(box, () =>
		{
			for (var row = 0; row < rows; row++)
			{
				var index = assist.Top + row;
				var item = assist.Items[index];
				var rect = RectI.From(box.Min.X + 1, box.Min.Y + 1 + row * rowH, box.Max.X - 1, box.Min.Y + 1 + (row + 1) * rowH);
				if (index == assist.Selected)
					c.Fill(rect, selected);
				c.TextMid(RectI.From(rect.Min.X + 6, rect.Min.Y, rect.Max.X - 6, rect.Max.Y), item.Label, 12, fg, TextAlign.Start);
				if (item.Description != "")
					c.TextMid(RectI.From(rect.Min.X + 6, rect.Min.Y, rect.Max.X - 6, rect.Max.Y), item.Description, 12, fg.WithAlpha(0x99), TextAlign.End);
				if (info.Hover && mouse.In(rect) && info.Clicked)
				{
					ConfirmCompletion(assist, index);
					return;
				}
			}
		});
		if (info.Scroll.Y != 0)
			assist.Top = Math.Max(0, Math.Min(assist.Top + Math.Sign(info.Scroll.Y), Math.Max(0, assist.Items.Count - rows)));
	}

	private void DrawScriptHover(UiContext c, RectI area, ScriptAssist assist, Rgba bg, Rgba fg, Rgba border)
	{
		var f = assist.Hover!;
		var pad = c.Dp(8);
		var width = Math.Min(c.Dp(480), area.Dx - 2 * pad);
		var head = f.Signature();
		if (f.Returns != "")
			head += " → " + f.Returns;
		var rows = new List<(string Text, string Face, Rgba Color)>();
		void Add(string text, string face, Rgba color)
		{
			foreach (var line in c.Wrap(text, 12, face, width - 2 * pad))
				rows.Add((line, face, color));
		}
		Add((head + "   " + f.Scope).Trim(), c.Metrics.FontName, fg);
		if (f.Description != "")
			Add(f.Description, c.Metrics.FontName, fg);
		if (f.Example != "")
		{
			var example = Rgba.Rgb(CodePalette(CodeScheme)[11]);
			foreach (var line in f.Example.Replace("\t", "  ", StringComparison.Ordinal).Split('\n'))
				rows.Add((line.TrimEnd('\r'), "monospace", example));
		}
		var lineH = c.Measure("Ag", 12, c.Metrics.FontName, 1 << 20, TextAlign.Start).Y + 2;
		rows = rows.Take(Math.Max(1, Math.Min(rows.Count, (area.Dy - 2 * pad) / lineH))).ToList();
		var size = new PointI(width, rows.Count * lineH + 2 * pad);
		var at = assist.Anchor + new PointI(0, -size.Y - pad);
		if (at.Y < area.Min.Y)
			at = new PointI(at.X, Math.Min(assist.Anchor.Y + pad * 2, area.Max.Y - size.Y));
		at = new PointI(Math.Max(area.Min.X, Math.Min(at.X, area.Max.X - size.X)), at.Y);
		var box = RectI.From(at.X, at.Y, at.X + size.X, at.Y + size.Y);
		c.MarkRect("scriptHover", box);
		c.Fill(box, bg);
		c.Stroke(box, 1, border);
		c.WithClip(box, () =>
		{
			for (var i = 0; i < rows.Count; i++)
				c.TextFont(RectI.From(box.Min.X + pad, box.Min.Y + pad + i * lineH, box.Min.X + 4096, box.Min.Y + pad + (i + 1) * lineH), rows[i].Text, 12, rows[i].Face, rows[i].Color, TextAlign.Start);
		});
	}
}
