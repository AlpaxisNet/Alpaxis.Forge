using System;
using System.Collections.Generic;
using System.Linq;
using Alpaxis.Forge.Geometry;
using Alpaxis.Forge.Text;
using Alpaxis.Forge.UI.Toolkit;

namespace Alpaxis.Forge.UI.App;

public sealed partial class ForgeEditor
{
	private readonly List<(string Label, InputState Input)> _promptFields = [];
	private string _promptTitle = "";
	private string _promptYes = "";
	private string _promptError = "";
	private bool _promptFocus;
	private Func<IReadOnlyList<string>, string>? _promptDone;

	/// <summary>Whether the window that asks for a name or other short texts is open.</summary>
	public bool ShowPrompt { get; private set; }

	/// <summary>Asks for one or more short texts.</summary>
	/// <param name="title">What is asked for.</param>
	/// <param name="yes">The button that goes on.</param>
	/// <param name="fields">The fields and what they hold at first.</param>
	/// <param name="done">Gets the texts; returns what is wrong with them, or an empty text to close the window.</param>
	private void AskText(string title, string yes, IReadOnlyList<(string Label, string Text)> fields, Func<IReadOnlyList<string>, string> done)
	{
		_promptFields.Clear();
		foreach (var (label, text) in fields)
		{
			var input = new InputState();
			input.SetText(text);
			_promptFields.Add((label, input));
		}
		for (var index = 0; index < _promptFields.Count; index++)
			_promptFields[index].Input.Next = _promptFields[(index + 1) % _promptFields.Count].Input;
		(_promptTitle, _promptYes, _promptError, _promptDone, _promptFocus, ShowPrompt) = (title, yes, "", done, true, true);
	}

	private void DrawPrompt(UiContext c, RectI window)
	{
		ModalBlockOnly(c, window);
		var r = Centered(window, c.Dp(420), c.Dp(98) + _promptFields.Count * c.Dp(50));
		c.MarkRect("prompt", r);
		c.DropShadow(r);
		c.Fill(r, c.Th.DialogBg);
		c.Stroke(r, 1, c.Th.BorderLight);
		var title = RectI.From(r.Min.X, r.Min.Y, r.Max.X, r.Min.Y + c.Dp(30));
		c.Fill(title, c.Th.DialogTitle);
		OneLine(c, RectI.From(title.Min.X + 12, title.Min.Y, title.Max.X - 12, title.Max.Y), _promptTitle, c.Metrics.BodySize, c.Th.Text);
		var y = title.Max.Y + c.Dp(12);
		var (left, right) = (r.Min.X + c.Dp(16), r.Max.X - c.Dp(16));
		if (_promptFocus)
		{
			_promptFocus = false;
			c.Frame.Focus(_promptFields[0].Input);
			var first = _promptFields[0].Input;
			first.Editor.SetCaret(0, false);
			first.Editor.SetCaret(first.Text.Length - GoPath.Ext(first.Text).Length, true);
		}
		var go = false;
		for (var index = 0; index < _promptFields.Count; index++)
		{
			var (label, input) = _promptFields[index];
			c.TextMid(RectI.From(left, y, right, y + c.Dp(16)), label, c.Metrics.SmallSize, c.Th.TextDim, TextAlign.Start);
			var field = RectI.From(left, y + c.Dp(17), right, y + c.Dp(43));
			c.MarkRect("prompt.field:" + label, field);
			c.Input(input, field, "", "");
			go |= input.Submitted;
			input.Submitted = false;
			y += c.Dp(50);
		}
		var yes = RectI.From(right - c.Dp(96), r.Max.Y - c.Dp(42), right, r.Max.Y - c.Dp(14));
		var no = RectI.From(yes.Min.X - c.Dp(92), yes.Min.Y, yes.Min.X - c.Dp(8), yes.Max.Y);
		OneLine(c, RectI.From(left, yes.Min.Y, no.Min.X - c.Dp(8), yes.Max.Y), _promptError, c.Metrics.SmallSize, c.Th.Error);
		if (FormButton(c, "prompt.cancel", no, "Cancel", null, false, true))
			ShowPrompt = false;
		else if (FormButton(c, "prompt.ok", yes, _promptYes, null, true, true) || go)
			FinishPrompt();
	}

	private void FinishPrompt()
	{
		var done = _promptDone;
		ShowPrompt = false;
		var wrong = done?.Invoke([.. _promptFields.Select(field => field.Input.Text.Trim())]) ?? "";
		if (wrong != "")
			(_promptError, ShowPrompt, _promptFocus) = (wrong, true, true);
	}
}
