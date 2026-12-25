using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using Alpaxis.Forge.Geometry;
using Alpaxis.Forge.Protocol.Session;
using Alpaxis.Forge.Remote;
using Alpaxis.Forge.Theme;
using Alpaxis.Forge.UI.Toolkit;

namespace Alpaxis.Forge.UI.App;

public sealed partial class ForgeEditor
{
	/// <summary>A window with fields that changes something on a server.</summary>
	/// <param name="id">Names it among the windows.</param>
	/// <param name="rows">Places its fields.</param>
	private sealed class FormView(string id, Action<FormRows> rows)
	{
		private readonly Dictionary<string, InputState> _fields = [];
		private readonly Dictionary<string, CodeEditorState> _boxes = [];
		private readonly Dictionary<string, string> _fixed = [];

		public string Id => id;
		public Action<FormRows> Rows => rows;

		/// <summary>The names of its pages; none for a single one.</summary>
		public string[] Tabs { get; init; } = [];
		public int Tab { get; set; }

		/// <summary>The label of the button that sends the fields.</summary>
		public string Accept { get; init; } = "Apply";

		/// <summary>What copies are kept of when it opens and when it is sent: the kind of text, whose it is and the text; null for none.</summary>
		public (string Kind, string Name, Func<string> Text)? Copy { get; init; }

		/// <summary>What it says after sending; it closes when this is empty.</summary>
		public string Done { get; init; } = "";

		/// <summary>Sends the fields; throws <see cref="FormatException"/> when one of them cannot be used.</summary>
		public Func<IRcSession, Task<bool>>? Send { get; init; }

		/// <summary>Draws more buttons at the left end of the bottom row and returns where they end.</summary>
		public Func<UiContext, RectI, int>? Foot { get; init; }

		public Dictionary<string, bool> Checks { get; } = [];
		public ScrollState Scroll { get; } = new();

		/// <summary>The fields with several lines in view and where they are.</summary>
		public List<(string Name, CodeEditorState State, RectI Place)> Boxes { get; } = [];
		public string Note { get; set; } = "";
		public bool Failed { get; set; }
		public bool Sends { get; set; }

		/// <summary>The text of a field.</summary>
		public string this[string key]
		{
			get => _boxes.TryGetValue(key, out var box) ? box.Text : _fixed.TryGetValue(key, out var kept) ? kept : Field(key).Text;
			set
			{
				if (_boxes.TryGetValue(key, out var box))
					box.SetText(value);
				else
					Field(key).SetText(value);
			}
		}

		public InputState Field(string key, bool secret = false) => _fields.TryGetValue(key, out var field) ? field : _fields[key] = new InputState { Secret = secret };

		/// <summary>Makes a field that can be copied but not changed.</summary>
		public void Fix(string key, string text)
		{
			_fixed[key] = text;
			Field(key).SetText(text);
		}

		/// <summary>Puts the text of a fixed field back when it was typed in.</summary>
		public void Hold(string key)
		{
			if (_fixed.TryGetValue(key, out var text) && Field(key).Text != text)
				Field(key).SetText(text);
		}

		/// <summary>Makes a field with several lines.</summary>
		public CodeEditorState Box(string key, string text = "", bool wrap = false)
		{
			if (_boxes.TryGetValue(key, out var box))
				return box;
			_boxes[key] = box = new CodeEditorState { LineNumbers = false, GutterGap = 3, Highlight = false, AutoIndent = false, LineHeight = 1.25, Wrap = wrap };
			box.SetText(text);
			return box;
		}
	}

	private void OpenForm(ServerConnection server, string kind, string title, PointI size, PointI least, FormView form, object? field = null)
	{
		_floats.RemoveAll(window => window.Id == form.Id && window.Server == server.Name);
		KeepCopy(server, form, false);
		OpenFloat(new FloatWindow
		{
			Kind = kind,
			Id = form.Id,
			Server = server.Name,
			Title = () => _servers.Count > 1 ? title + " - " + server.Name : title,
			Size = size,
			Least = least,
			Field = field,
			Draw = (c, r) => DrawForm(c, r, form, server.Name),
		});
	}

	private void DrawForm(UiContext c, RectI r, FormView form, string server)
	{
		var top = r.Min.Y;
		if (form.Tabs.Length > 0)
			top = DrawTabRow(c, r, "form.tab:" + form.Id, form.Tabs, form.Tab, index =>
			{
				form.Tab = index;
				form.Scroll.Offset = 0;
			});
		var foot = RectI.From(r.Min.X, r.Max.Y - c.Dp(34), r.Max.X, r.Max.Y);
		var view = RectI.From(r.Min.X, top, r.Max.X, foot.Min.Y);
		var rows = new FormRows(this, c, view, form);
		form.Boxes.Clear();
		c.WithClip(view, () => form.Rows(rows));
		var height = rows.End() - view.Min.Y;
		form.Scroll.Offset = Clamp(form.Scroll.Offset + Area("form.scroll:" + form.Id).UpdateScroll(c.Frame, view), 0, Math.Max(0, height - view.Dy));
		foreach (var (name, state, place) in form.Boxes)
		{
			if (state.ScrollRoom == 0 || Area(name + ".wheel").UpdateScroll(c.Frame, place.Intersect(view)) is not (not 0 and var turned))
				continue;
			state.ScrollY = Clamp(state.ScrollY + turned, 0, state.ScrollRoom);
			c.Invalidate();
		}
		ScrollBar(c, "form.bar:" + form.Id, view, form.Scroll, height);
		var right = foot.Max.X - c.Dp(8);
		if (form.Send is not null)
		{
			var send = RectI.From(right - c.Dp(74), foot.Min.Y + c.Dp(5), right, foot.Max.Y - c.Dp(5));
			c.MarkRect("form.send:" + form.Id, send);
			if (c.Button(Bs("form.send:" + form.Id), send, form.Sends ? "..." : form.Accept, new ButtonOptions { Kind = ButtonKind.Dialog, Disabled = form.Sends }))
				SendForm(form, server);
			right = send.Min.X - c.Dp(8);
		}
		var left = form.Foot?.Invoke(c, RectI.From(foot.Min.X + c.Dp(8), foot.Min.Y + c.Dp(5), right, foot.Max.Y - c.Dp(5))) ?? foot.Min.X;
		var (note, bad) = form.Note != "" ? (form.Note, form.Failed) : (ServerNamed(server) is { IsOpen: true } ? "" : "Not connected", true);
		OneLine(c, RectI.From(left + c.Dp(8), foot.Min.Y, right, foot.Max.Y), note, c.Metrics.SmallSize, bad ? c.Th.Error : c.Th.TextDim);
	}

	/// <summary>Draws the tabs at the top of a window and returns where they end.</summary>
	private int DrawTabRow(UiContext c, RectI r, string id, string[] tabs, int open, Action<int> pick)
	{
		var bar = RectI.From(r.Min.X, r.Min.Y, r.Max.X, r.Min.Y + c.Dp(25));
		c.Fill(bar, c.Th.PanelHeader);
		c.Fill(RectI.From(bar.Min.X, bar.Max.Y - 1, bar.Max.X, bar.Max.Y), c.Th.Border);
		var x = bar.Min.X;
		for (var index = 0; index < tabs.Length; index++)
		{
			var tab = RectI.From(x, bar.Min.Y, x + LabelWidth(c, tabs[index]), bar.Max.Y - 1);
			x = tab.Max.X;
			var name = id + ":" + tabs[index];
			var info = Area(name).Update(c.Frame, tab, PointerCursor.Pointer);
			c.MarkRect(name, tab);
			DrawTabBack(c, tab, open == index, info.Hover);
			c.TextMid(tab, tabs[index], c.Metrics.BodySize, open == index ? c.Th.TabActiveText : c.Th.TabText, TextAlign.Center);
			if (info.Clicked)
				pick(index);
		}
		return bar.Max.Y;
	}

	/// <summary>The width of a button or tab with a label.</summary>
	private static int LabelWidth(UiContext c, string label) => c.Measure(label, c.Metrics.BodySize, c.Metrics.FontName, 1 << 20, TextAlign.Start).X + c.Dp(18);

	/// <summary>Draws buttons beside each other from the left and returns where they end.</summary>
	private int DrawButtons(UiContext c, RectI r, params (string Id, string Label, string Tip, Action Run)[] buttons)
	{
		var x = r.Min.X;
		foreach (var (id, label, tip, run) in buttons)
		{
			var button = RectI.From(x, r.Min.Y, x + LabelWidth(c, label), r.Max.Y);
			x = button.Max.X + c.Dp(4);
			c.MarkRect(id, button);
			if (c.Button(Bs(id), button, label, new ButtonOptions { Kind = ButtonKind.Toolbar, Tooltip = tip }))
				run();
		}
		return x;
	}

	private void KeepCopy(ServerConnection server, FormView form, bool sent)
	{
		if (form.Copy is { } copy)
			KeepCopy(server, copies => copies.PathOf(server.Name, copy.Kind, copy.Name, sent), copy.Text());
	}

	private void SendForm(FormView form, string name)
	{
		if (form.Sends || form.Send is not { } send)
			return;
		(form.Sends, form.Failed, form.Note) = (true, false, "");
		Fire(async () =>
		{
			try
			{
				var server = OpenServer(name);
				KeepCopy(server, form, true);
				if (!await send(server.Session).ConfigureAwait(true))
					throw new IOException(server.Session.LastError is { Length: > 0 } error ? error : "The server did not get the request.");
				form.Note = form.Done;
				if (form.Done == "")
					_floats.RemoveAll(window => window.Id == form.Id && window.Server == name);
			}
			catch (Exception failure) when (failure is IOException or FormatException or ArgumentException)
			{
				(form.Note, form.Failed) = (failure.Message, true);
			}
			finally
			{
				form.Sends = false;
			}
		});
	}

	/// <summary>Places the fields of a form one below the other.</summary>
	private sealed class FormRows(ForgeEditor app, UiContext c, RectI view, FormView form)
	{
		private int _y = view.Min.Y + c.Dp(8) - form.Scroll.Offset;

		/// <summary>The width of the labels.</summary>
		public int Labels { get; set; } = c.Dp(110);

		/// <summary>Where the fields end on the right.</summary>
		public int Right { get; set; } = view.Max.X - c.Dp(14);

		public int Left { get; set; } = view.Min.X + c.Dp(10);

		public int Tab => form.Tab;

		public UiContext Context => c;

		public int Y
		{
			get => _y;
			set => _y = value;
		}

		public int Row => c.Dp(24);

		public int End() => _y + form.Scroll.Offset;

		private string Name(string key) => "form:" + form.Id + "." + key;

		private RectI Take(int height)
		{
			var row = RectI.From(Left, _y, Right, _y + height);
			_y += height + c.Dp(4);
			return row;
		}

		public void Caption(string text) => c.TextMid(Take(c.Dp(18)), text, c.Metrics.BodySize, c.Th.TextDim, TextAlign.Start);

		public void Field(string key, string label, string hint = "") => Place(key, label, Take(Row), Labels, hint);

		/// <summary>Places two fields beside each other.</summary>
		public void Pair(string key, string label, string second, string secondLabel)
		{
			var row = Take(Row);
			var middle = (row.Min.X + row.Max.X) / 2;
			Place(key, label, RectI.From(row.Min.X, row.Min.Y, middle - c.Dp(6), row.Max.Y), Labels, "");
			Place(second, secondLabel, RectI.From(middle + c.Dp(6), row.Min.Y, row.Max.X, row.Max.Y), Labels, "");
		}

		/// <summary>Places a field that can also be filled from a list.</summary>
		public void Choice(string key, string label, IReadOnlyList<string> choices)
		{
			var row = Take(Row);
			var more = RectI.From(row.Max.X - c.Dp(24), row.Min.Y, row.Max.X, row.Max.Y);
			Place(key, label, RectI.From(row.Min.X, row.Min.Y, more.Min.X, row.Max.Y), Labels, "");
			var at = 0;
			while (at < choices.Count && !choices[at].Equals(form[key], StringComparison.OrdinalIgnoreCase))
				at++;
			app.DropdownButton(c, Name(key), more, "", choices, at < choices.Count ? at : -1, index => form[key] = choices[index]);
		}

		/// <summary>Places a list one entry is picked from.</summary>
		public void Pick(string key, string label, IReadOnlyList<string> items, int selected, Action<int> pick)
		{
			var row = Take(Row);
			c.TextMid(RectI.From(row.Min.X, row.Min.Y, row.Min.X + Labels, row.Max.Y), label, c.Metrics.BodySize, c.Th.Text, TextAlign.Start);
			app.DropdownButton(c, Name(key), RectI.From(row.Min.X + Labels, row.Min.Y, row.Max.X, row.Max.Y), selected < 0 ? "" : items[selected], items, selected, pick);
		}

		private void Place(string key, string label, RectI row, int labels, string hint)
		{
			c.TextMid(RectI.From(row.Min.X, row.Min.Y, row.Min.X + labels, row.Max.Y), label, c.Metrics.BodySize, c.Th.Text, TextAlign.Start);
			var field = RectI.From(row.Min.X + labels, row.Min.Y, row.Max.X, row.Max.Y);
			c.MarkRect(Name(key), field);
			var state = form.Field(key);
			c.Input(state, field, "", hint);
			form.Hold(key);
			if (!state.Submitted)
				return;
			state.Submitted = false;
			app.SendForm(form, app._floats.Find(window => window.Id == form.Id)?.Server ?? "");
		}

		/// <summary>Places checkboxes in columns, row by row.</summary>
		public void Checks(int columns, params (string Key, string Label)[] boxes)
		{
			for (var index = 0; index < boxes.Length; index += columns)
			{
				var row = Take(c.Dp(20));
				var width = row.Dx / columns;
				for (var column = 0; column < columns && index + column < boxes.Length; column++)
				{
					var (key, label) = boxes[index + column];
					if (key != "")
						form.Checks[key] = c.Checkbox(app.Bs(Name(key)), RectI.From(row.Min.X + column * width, row.Min.Y, row.Min.X + (column + 1) * width - c.Dp(4), row.Max.Y), label, form.Checks.GetValueOrDefault(key));
				}
			}
		}

		/// <summary>Places a field with several lines, which takes the room that is left.</summary>
		public void Box(string key, int least = 60)
		{
			var row = Take(Math.Max(c.Dp(least), view.Max.Y - _y - c.Dp(4)));
			var state = form.Box(key);
			c.MarkRect(Name(key), row);
			app.DrawBox(c, row, state);
			form.Boxes.Add((Name(key), state, row));
		}

		/// <summary>Places a list whose rows are marked and unmarked with a click.</summary>
		public void List(string key, IReadOnlyList<string> items, HashSet<int> marked)
		{
			for (var index = 0; index < items.Count; index++)
			{
				var row = Take(c.Dp(16));
				var place = RectI.From(row.Min.X, row.Min.Y - c.Dp(2), row.Max.X, row.Max.Y + c.Dp(2));
				var name = Name(key + ":" + items[index]);
				var info = app.Area(name).Update(c.Frame, place.Intersect(view), PointerCursor.Pointer);
				c.MarkRect(name, place);
				if (marked.Contains(index) || info.Hover)
					c.Fill(place, marked.Contains(index) ? c.Th.SelectionBg : c.Th.PanelRaised);
				OneLine(c, RectI.From(place.Min.X + c.Dp(6), place.Min.Y, place.Max.X, place.Max.Y), items[index], c.Metrics.BodySize, c.Th.Text);
				if (info.Clicked && !marked.Remove(index))
					marked.Add(index);
			}
		}

		/// <summary>Places a text that only informs.</summary>
		public void Text(string text, Rgba color)
		{
			var row = Take(c.Dp(18));
			OneLine(c, row, text, c.Metrics.BodySize, color);
		}
	}

	/// <summary>Draws a field with several lines in the colors of the other fields.</summary>
	private void DrawBox(UiContext c, RectI r, CodeEditorState state)
	{
		c.Fill(r, c.Th.InputBg);
		c.Stroke(r, 1, c.Frame.IsFocused(state) ? c.Th.InputFocus : c.Th.InputBorder);
		(state.Font, state.Size) = (c.Metrics.FontName, c.Metrics.BodySize);
		(state.Colors.Background, state.Colors.Foreground, state.Colors.Selection, state.Colors.Line) = (c.Th.InputBg, c.Th.InputText, c.Th.SelectionBg, c.Th.InputBg);
		c.CodeEditor(state, r.Inset(c.Dp(3)));
	}
}
