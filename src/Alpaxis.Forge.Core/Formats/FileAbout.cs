using System;
using System.Text;
using Alpaxis.Forge.Levels;

namespace Alpaxis.Forge.Formats;

/// <summary>Who made a level, animation or map and what it is; the game skips it and only the Alpaxis formats hold it.</summary>
/// <param name="Author">Who made it.</param>
/// <param name="Text">What it is.</param>
public sealed record FileAbout(string Author, string Text)
{
	/// <summary>The word a line with this starts with.</summary>
	public const string Element = "about";

	/// <summary>Nothing said.</summary>
	public static readonly FileAbout None = new("", "");

	/// <summary>Whether nothing is said.</summary>
	public bool IsEmpty => this == None;

	/// <summary>Reads it from the bytes of a file.</summary>
	/// <param name="data">The bytes; the start of the file is enough.</param>
	/// <returns>What the file says about itself; nothing for a file in another format.</returns>
	public static FileAbout Of(ReadOnlySpan<byte> data)
	{
		foreach (var header in new[] { ApxText.LevelHeader, ApxText.AnimationHeader, ApxText.MapHeader })
		{
			if (!ApxText.Is(data, header))
				continue;
			try
			{
				return ApxText.Read(data, header).Find(element => element.Name == Element) is { } element ? Read(element) : None;
			}
			catch (LevelFormatException)
			{
				return None;
			}
		}
		return None;
	}

	/// <summary>Says it in one line.</summary>
	/// <returns>The line, such as "Harbour, winter version (by Mara)".</returns>
	public override string ToString() => Author == "" ? Text : Text == "" ? "By " + Author : $"{Text} (by {Author})";

	internal static FileAbout Read(ApxElement element) => new(element.Text("author"), element.Text("text"));

	internal StringBuilder Write(StringBuilder text)
	{
		if (IsEmpty)
			return text;
		text.Append(Element);
		if (Author != "")
			text.Named("author", Author);
		if (Text != "")
			text.Named("text", Text);
		return text.Append('\n');
	}
}
