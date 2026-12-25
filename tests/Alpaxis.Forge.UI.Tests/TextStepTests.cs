using Alpaxis.Forge.TextEditing;

namespace Alpaxis.Forge.UI.Tests;

/// <summary>What the text of an editor undoes as one step.</summary>
public sealed class TextStepTests
{
	[Fact]
	public void All_that_an_action_does_is_one_step()
	{
		var editor = new TextEditorModel();
		editor.Insert("a");
		editor.Insert("b");
		editor.AsOneStep(() =>
		{
			editor.Insert("c");
			editor.Insert("d");
			editor.Replace(0, 1, "X", false);
			Assert.True(editor.Undo());
			editor.Replace(1, 2, "YZ", false);
		});
		Assert.Equal("aYZcd", editor.Text);
		Assert.True(editor.Undo());
		Assert.Equal(("ab", 2), (editor.Text, editor.Caret));
		Assert.True(editor.Redo());
		Assert.Equal("aYZcd", editor.Text);
		editor.Undo();
		Assert.True(editor.Undo());
		Assert.Equal(("", false), (editor.Text, editor.CanUndo));
	}

	[Theory]
	[InlineData("a\ud83c\udf55b")]
	[InlineData("a\u2764\ufe0fb")]
	[InlineData("ae\u0301b")]
	[InlineData("a\ud83d\udc68\u200d\ud83d\udc67b")]
	public void An_emoji_is_one_character(string text)
	{
		var editor = new TextEditorModel();
		editor.SetText(text);
		var (before, after) = (1, text.Length - 1);
		editor.SetCaret(1, false);
		editor.MoveRight(false, false);
		Assert.Equal(after, editor.Caret);
		editor.MoveLeft(true, false);
		Assert.Equal((after, before), (editor.Anchor, editor.Caret));
		editor.SetCaret(before + 1, false);
		Assert.Equal(after, editor.Caret);
		editor.SetCaret(before + 1, false);
		Assert.Equal(before, editor.Caret);
		editor.DeleteForward();
		Assert.Equal("ab", editor.Text);
		editor.Undo();
		editor.SetCaret(after, false);
		editor.Backspace();
		Assert.Equal(("ab", 1), (editor.Text, editor.Caret));
	}

	[Fact]
	public void Characters_are_counted_the_same_from_both_sides()
	{
		foreach (var (text, count) in new[] { ("", 0), ("abc", 3), ("\udc80\udc81", 2), ("\ud83c\udf55\ud83c\udf55", 2), ("\u4e2d\u6587", 2) })
		{
			var (forward, back) = (0, 0);
			for (var at = 0; at < text.Length; at = Characters.After(text, at))
				forward++;
			for (var at = text.Length; at > 0; at = Characters.Before(text, at))
				back++;
			Assert.Equal((count, count), (forward, back));
		}
	}

	[Fact]
	public void Steps_stay_apart_when_an_action_undoes_more_than_it_did()
	{
		var editor = new TextEditorModel();
		editor.Replace(0, 0, "one ", false);
		editor.Replace(4, 4, "two ", false);
		editor.AsOneStep(() =>
		{
			editor.Undo();
			editor.Replace(4, 4, "three ", false);
			editor.Replace(10, 10, "four", false);
		});
		Assert.Equal("one three four", editor.Text);
		editor.Undo();
		Assert.Equal("one three ", editor.Text);
		editor.Undo();
		editor.Undo();
		Assert.Equal("", editor.Text);
		editor.AsOneStep(() => { });
		Assert.False(editor.CanUndo);
	}

	[Fact]
	public void A_long_action_keeps_the_steps_before_it()
	{
		var editor = new TextEditorModel();
		editor.SetText("start");
		editor.Replace(0, 0, "x", false);
		editor.AsOneStep(() =>
		{
			for (var time = 0; time < 3000; time++)
				editor.Replace(0, 0, "y", false);
		});
		Assert.Equal(3006, editor.Text.Length);
		editor.Undo();
		Assert.Equal("xstart", editor.Text);
		editor.Undo();
		Assert.Equal("start", editor.Text);
	}
}
