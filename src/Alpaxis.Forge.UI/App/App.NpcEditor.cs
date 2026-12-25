using System;
using System.Collections.Generic;
using System.Globalization;
using Alpaxis.Forge.Gani;
using Alpaxis.Forge.Geometry;
using Alpaxis.Forge.Levels;
using Alpaxis.Forge.Scripts;
using Alpaxis.Forge.Text;
using Alpaxis.Forge.Theme;
using Alpaxis.Forge.UI.Toolkit;

namespace Alpaxis.Forge.UI.App;

public sealed partial class ForgeEditor
{
	private NpcModalState? NpcModal { get; set; }

	/// <summary>Checks a script for mistakes; adds a line of text per problem, and whether it is only a warning.</summary>
	partial void LintScript(string code, List<(string Text, bool Warning)> problems);

	/// <summary>Makes a code editor for scripts.</summary>
	private CodeEditorState NewScriptEditor(string code)
	{
		var state = NewCodeState(code, 1.35, 2, 10, "monospace");
		state.Tokens = ScriptHighlighter.Highlight(code);
		return state;
	}

	/// <summary>Makes the script of the window over a level or an animation, which has the same help as one in a tab.</summary>
	private ScriptDoc WindowScript(Doc owner, int npc, string code) => new() { Owner = owner, Npc = npc, Original = code, Window = "npc.", Editor = NewScriptEditor(code) };

	/// <summary>Shows the Edit Script dialog for the script of an animation.</summary>
	public void OpenGaniScript(Doc owner, Animation animation)
	{
		ShowObject = false;
		DropdownId = "";
		NpcModal = new NpcModalState { Owner = owner, Script = WindowScript(owner, -1, animation.Script), Gani = animation };
	}

	/// <summary>Shows the script editor of an NPC.</summary>
	private void OpenNpcEditor(Doc doc, int index)
	{
		if (doc.Level is not { } level || index < 0 || index >= level.Level.Objects.Count)
			return;
		var item = level.Level.Objects[index];
		ShowObject = false;
		DropdownId = "";
		NpcModal = new NpcModalState { Owner = doc, Index = index, Script = WindowScript(doc, index, item.Code), Image = new InputState(), ImageText = item.Image, NameText = item.Name, ClassText = item.Class };
	}

	private void DrawNpcDialog(UiContext c, RectI window)
	{
		var m = NpcModal;
		if (m is null)
			return;
		if (m.Gani is null && (m.Owner?.Level is not { } owned || m.Index < 0 || m.Index >= owned.Level.Objects.Count))
		{
			NpcModal = null;
			return;
		}
		var w = c.Dp(680);
		var heading = "NPC Script Editor";
		if (m.Gani is not null)
		{
			w = c.Dp(660);
			heading = "Edit Script";
		}
		w = Math.Min(w, window.Dx - 20);
		var h = window.Dy * 55 / 100;
		h = Math.Min(Math.Max(h, c.Dp(280)), window.Dy - 20);
		if (m.Size != default)
			(w, h) = (m.Size.X, m.Size.Y);
		var r = Centered(window, w, h).Add(m.Offset);
		Area("npcModalBlock").Update(c.Frame, window, PointerCursor.Default);
		c.MarkRect("npcDialog", r);
		c.DropShadow(r);
		c.Fill(r, new Rgba(0x2b, 0x2b, 0x2b));
		c.Stroke(r, 2, new Rgba(0x1a, 0x1a, 0x1a));
		var title = RectI.From(r.Min.X + 2, r.Min.Y + 2, r.Max.X - 2, r.Min.Y + 2 + c.Dp(34));
		c.MarkRect("npcTitle", title);
		c.Fill(title, new Rgba(0x35, 0x35, 0x35));
		if (Assets.Image("images/npc.png") is { } icon)
			c.DrawImage(icon, RectI.From(title.Min.X + 12, title.Min.Y + 9, title.Min.X + 28, title.Min.Y + 25), true);
		var ink = new Rgba(0xe0, 0xe0, 0xe0);
		c.TextMid(RectI.From(title.Min.X + 36, title.Min.Y, title.Max.X - 12, title.Max.Y), heading, 13, ink, TextAlign.Start);
		var drag = Area("npcTitleDrag").Update(c.Frame, title, PointerCursor.Move);
		var at = drag.Position + title.Min;
		if (drag.Started)
		{
			m.Grab = at - m.Offset;
		}
		else if (drag.Dragging)
		{
			m.Offset = at - m.Grab;
			c.Invalidate();
		}
		var inputW = c.Dp(120);
		var inputH = c.Dp(18);
		var ir = default(RectI);
		if (m.Gani is null)
		{
			ir = RectI.From(r.Max.X - 2 - 12 - inputW, title.Min.Y + c.Dp(8), r.Max.X - 2 - 12, title.Min.Y + c.Dp(8) + inputH);
			var labelW = c.Measure("Image:", 11, "chevyray", 1 << 20, TextAlign.Start).X;
			c.TextMid(RectI.From(ir.Min.X - c.Dp(4) - labelW, title.Min.Y, ir.Min.X - c.Dp(4), title.Max.Y), "Image:", 11, ink, TextAlign.Start);
			m.Image ??= new InputState();
			m.ImageText = c.InputSized(m.Image, ir, m.ImageText, "", 11, 4).Text;
			c.Stroke(ir, 1, new Rgba(0x55, 0x55, 0x55));
			c.MarkRect("npc.image", ir);
		}
		var footerH = c.Dp(41);
		var fy = r.Max.Y - 2 - footerH;
		var areaBottom = fy;
		if (m.OutShown)
		{
			var content = c.Dp(8) + Math.Max(1, m.Out.Count) * 15;
			var outR = RectI.From(r.Min.X + 2, fy - Math.Min(content, c.Dp(90)), r.Max.X - 2, fy);
			c.MarkRect("npcOutput", outR);
			c.Fill(outR, new Rgba(0x11, 0x11, 0x11));
			c.Fill(RectI.From(outR.Min.X, outR.Min.Y, outR.Max.X, outR.Min.Y + 1), new Rgba(0x33, 0x33, 0x33));
			var wheel = Area("npcOutputWheel").Update(c.Frame, outR, PointerCursor.Default);
			m.OutScroll.Offset += wheel.Scroll.Y;
			ScrollBar(c, "npcOutputBar", outR, m.OutScroll, content);
			c.WithClip(outR, () =>
			{
				var y = outR.Min.Y + 4 - m.OutScroll.Offset;
				if (m.Out.Count == 0)
					c.Text(RectI.From(outR.Min.X + 8, y, outR.Max.X - 8, y + 15), "No syntax errors found.", 11, new Rgba(0x44, 0xcc, 0x44), TextAlign.Start);
				foreach (var (text, warning) in m.Out)
				{
					var color = warning ? new Rgba(0xff, 0xaa, 0x44) : new Rgba(0xff, 0x66, 0x66);
					c.Text(RectI.From(outR.Min.X + 8, y, outR.Max.X - 8, y + 15), text, 11, color, TextAlign.Start);
					y += 15;
				}
			});
			areaBottom = outR.Min.Y;
		}
		m.Wrong = "";
		var names = title.Max.Y;
		if (m.Gani is null && m.Owner?.Level is { } holder && holder.Level.Objects[m.Index] is var npc)
		{
			var row = RectI.From(title.Min.X, title.Max.Y, title.Max.X, title.Max.Y + c.Dp(28));
			c.Fill(row, new Rgba(0x2b, 0x2b, 0x2b));
			c.MarkRect("npc.names", row);
			names = row.Max.Y;
			var left = row.Min.X + c.Dp(12);
			string Field(string key, string label, InputState state, string text, string hint)
			{
				var width = c.Measure(label, 11, "chevyray", 1 << 20, TextAlign.Start).X;
				c.TextMid(RectI.From(left, row.Min.Y, left + width, row.Max.Y), label, 11, ink, TextAlign.Start);
				var field = RectI.From(left + width + c.Dp(4), row.Min.Y + c.Dp(5), left + width + c.Dp(4) + c.Dp(150), row.Min.Y + c.Dp(23));
				c.MarkRect(key, field);
				left = field.Max.X + c.Dp(14);
				text = c.InputSized(state, field, text, hint, 11, 4).Text;
				c.Stroke(field, 1, new Rgba(0x55, 0x55, 0x55));
				return text;
			}
			if (holder.OwnAt(npc.X, npc.Y))
			{
				m.NameText = Field("npc.name", "Name:", m.Name, m.NameText, "none").Trim();
				m.ClassText = Field("npc.class", "Class:", m.Class, m.ClassText, "none").Trim();
				m.Wrong = m.NameText == "" ? "" : WrongName(holder, npc, m.NameText, npc.X, npc.Y);
				if (m.Wrong != "")
				{
					var note = RectI.From(left, row.Min.Y, row.Max.X - c.Dp(12), row.Max.Y);
					c.MarkRect("npc.wrong", note);
					OneLine(c, note, m.Wrong, c.Metrics.SmallSize, Warning);
				}
			}
			else
			{
				c.TextMid(RectI.From(left, row.Min.Y, row.Max.X, row.Max.Y), "Name and class", 11, c.Th.TextDim, TextAlign.Start);
				DrawNeedsOwn(c, "npc.needsOwn", RectI.From(left + c.Dp(100), row.Min.Y + c.Dp(4), left + c.Dp(260), row.Max.Y - c.Dp(4)), ApxFormat.Extension);
			}
		}
		var area = RectI.From(r.Min.X + 2, names, r.Max.X - 2, areaBottom);
		c.MarkRect("npcEditor", area);
		LayoutScriptEditor(c, area, m.Script);
		c.Fill(RectI.From(r.Min.X + 2, fy, r.Max.X - 2, r.Max.Y - 2), new Rgba(0x35, 0x35, 0x35));
		c.MarkRect("npcFooter", RectI.From(r.Min.X + 2, fy, r.Max.X - 2, r.Max.Y - 2));
		bool Button(string id, string label, RectI br, Rgba bg, Rgba fg, Rgba border)
		{
			c.MarkRect("npc." + id, br);
			var info = Area(id).Update(c.Frame, br, PointerCursor.Pointer);
			if (info.Hover)
				bg = Lighter(bg, 16);
			c.Bevel(br, bg, border, info.Pressed && info.Hover);
			c.TextMid(br, label, 12, fg, TextAlign.Center);
			return info.Clicked;
		}
		var border = new Rgba(0x55, 0x55, 0x55);
		var by = fy + c.Dp(8);
		var bh = c.Dp(25);
		var testR = RectI.From(r.Min.X + 2 + 12, by, r.Min.X + 2 + 12 + c.Dp(69), by + bh);
		if (Button("npcTest", "▶ Test", testR, new Rgba(0x33, 0x33, 0x33), ink, border))
		{
			m.Out.Clear();
			LintScript(m.Editor.Text, m.Out);
			m.OutShown = true;
		}
		var rightEdge = r.Max.X - 2 - 12;
		var saveR = RectI.From(rightEdge - c.Dp(60), by, rightEdge, by + bh);
		var cancelR = RectI.From(saveR.Min.X - 8 - c.Dp(67), by, saveR.Min.X - 8, by + bh);
		var line = m.Editor.Editor.LineOf(m.Editor.Editor.Caret);
		var place = string.Create(CultureInfo.InvariantCulture, $"{KeyState(m.Script)}Line {line + 1}, Col {m.Editor.Editor.Caret - m.Editor.Editor.LineStarts[line] + 1}");
		var placeR = RectI.From(testR.Max.X + c.Dp(12), by, testR.Max.X + c.Dp(12) + c.Measure(place, c.Metrics.SmallSize, c.Metrics.FontName, 1 << 20, TextAlign.Start).X, by + bh);
		c.TextMid(placeR, place, c.Metrics.SmallSize, c.Th.TextDim, TextAlign.Start);
		DrawProblems(c, RectI.From(placeR.Min.X, by, cancelR.Min.X + c.Dp(68), by + bh), m.Script, placeR.Max.X + c.Dp(14));
		if (Button("npcSave", "Save", saveR, m.Wrong == "" ? new Rgba(0x44, 0x72, 0xc4) : new Rgba(0x44, 0x44, 0x44), IconWhite, m.Wrong == "" ? new Rgba(0x30, 0x60, 0xa0) : border))
			SaveNpcEditor(m);
		if (Button("npcCancel", "Cancel", cancelR, new Rgba(0x44, 0x44, 0x44), ink, border))
			NpcModal = null;
		var grip = RectI.From(r.Max.X - c.Dp(14), r.Max.Y - c.Dp(14), r.Max.X, r.Max.Y);
		c.MarkRect("npcResize", grip);
		for (var i = 3; i < 12; i += 4)
			for (var j = 0; j < i; j++)
				c.Fill(RectI.From(r.Max.X - 3 - i + j, r.Max.Y - 4 - j, r.Max.X - 2 - i + j, r.Max.Y - 3 - j), border);
		var resize = Area("npcResize").Update(c.Frame, grip, PointerCursor.ResizeNwse);
		var resizeAt = resize.Position + grip.Min;
		if (resize.Started)
		{
			(m.ResizeFrom, m.SizeFrom, m.OffsetFrom) = (resizeAt, new PointI(r.Dx, r.Dy), m.Offset);
		}
		else if (resize.Dragging)
		{
			var size = m.SizeFrom + (resizeAt - m.ResizeFrom);
			size = new PointI(Math.Max(size.X, c.Dp(420)), Math.Max(size.Y, c.Dp(280)));
			m.Size = size;
			m.Offset = m.OffsetFrom + (Centered(window, m.SizeFrom.X, m.SizeFrom.Y).Min - Centered(window, size.X, size.Y).Min);
			c.Invalidate();
		}
		if (NpcModal != m)
			return;
		DrawScriptPopups(c, window.Inset(c.Dp(6)), m.Script);
		if (m.Gani is null)
			DrawNpcImageList(c, m, ir);
	}

	/// <summary>Drops down the workspace images while the NPC image field has focus.</summary>
	private void DrawNpcImageList(UiContext c, NpcModalState m, RectI input)
	{
		if (m.Image is null || !c.Focused(m.Image))
		{
			m.Images = null;
			m.ImagesClosed = false;
			return;
		}
		if (m.ImagesClosed)
			return;
		if (m.Images is null)
		{
			m.Images = [];
			foreach (var file in Assets.WorkspaceFiles())
				if (GoPath.Ext(file).ToLowerInvariant() is ".png" or ".gif" or ".bmp" or ".jpg" or ".jpeg" or ".mng")
					m.Images.Add(GoPath.Base(file));
		}
		if (m.Images.Count == 0)
			return;
		var row = c.Dp(21);
		var content = m.Images.Count * row;
		var box = RectI.From(input.Min.X, input.Max.Y, input.Min.X + c.Dp(160), input.Max.Y + Math.Min(content, c.Dp(150)));
		c.MarkRect("npcImages", box);
		c.Fill(box, new Rgba(0x1a, 0x1a, 0x1a));
		var wheel = Area("npcImagesWheel").Update(c.Frame, box, PointerCursor.Default);
		m.ImagesScroll.Offset = Math.Max(0, Math.Min(m.ImagesScroll.Offset + wheel.Scroll.Y, content - box.Dy));
		c.WithClip(box, () =>
		{
			for (var index = m.ImagesScroll.Offset / row; index < m.Images.Count && box.Min.Y + index * row - m.ImagesScroll.Offset < box.Max.Y; index++)
			{
				var y = box.Min.Y + index * row - m.ImagesScroll.Offset;
				var item = RectI.From(box.Min.X, y, box.Max.X - 12, y + row);
				var info = Area("npcImage:" + index.ToString(CultureInfo.InvariantCulture)).Update(c.Frame, item.Intersect(box), PointerCursor.Pointer);
				if (info.Hover)
					c.Fill(item, new Rgba(0x40, 0x40, 0x40));
				c.TextMid(RectI.From(item.Min.X + 8, item.Min.Y, item.Max.X, item.Max.Y), m.Images[index], 11, new Rgba(0xe0, 0xe0, 0xe0), TextAlign.Start);
				if (info.Started)
				{
					m.ImageText = m.Images[index];
					m.ImagesClosed = true;
					m.Image.SetText(m.Images[index]);
				}
			}
		});
		ScrollBar(c, "npcImagesBar", box, m.ImagesScroll, content);
		c.Stroke(box, 1, new Rgba(0x55, 0x55, 0x55));
	}

	private void SaveNpcEditor(NpcModalState m)
	{
		if (m.Gani is { } animation)
		{
			var script = m.Editor.Text;
			if (script != animation.Script)
			{
				animation.Script = script;
				if (m.Owner is { } doc)
				{
					doc.GaniDirty = true;
					doc.Title = "*" + doc.Title.TrimStart('*');
				}
			}
			NpcModal = null;
			return;
		}
		if (m.Wrong != "" || m.Owner?.Level is not { } level || m.Index < 0 || m.Index >= level.Level.Objects.Count)
			return;
		var item = level.Level.Objects[m.Index];
		level.Snapshot();
		item.Code = m.Editor.Text;
		(item.Image, item.Name, item.Class) = (m.ImageText.Trim(), m.NameText, m.ClassText);
		level.Dirty = true;
		level.Touch();
		_status = "NPC saved";
		NpcModal = null;
	}

	private sealed class NpcModalState
	{
		public Doc? Owner;
		public string Wrong = "";
		public int Index;
		public required ScriptDoc Script;
		public InputState? Image;
		public string ImageText = "";
		public InputState Name = new();
		public string NameText = "";
		public InputState Class = new();
		public string ClassText = "";
		public CodeEditorState Editor => Script.Editor;
		public List<(string Text, bool Warning)> Out = [];
		public ScrollState OutScroll = new();
		public bool OutShown;
		public Animation? Gani;
		public PointI Offset;
		public PointI Grab;
		public PointI Size;
		public PointI ResizeFrom;
		public PointI SizeFrom;
		public PointI OffsetFrom;
		public List<string>? Images;
		public ScrollState ImagesScroll = new();
		public bool ImagesClosed;
	}
}
