using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;

namespace Alpaxis.Forge.Remote;

/// <summary>Where a line of the output comes from.</summary>
public enum OutputSource
{
	/// <summary>This program: connected, disconnected.</summary>
	Studio,

	/// <summary>The chat and answers of the game server.</summary>
	Rc,

	/// <summary>The chat and script messages of the NPC server.</summary>
	Nc,

	/// <summary>Messages about files.</summary>
	Files,

	/// <summary>Private messages.</summary>
	Message,

	/// <summary>A channel of the network chat.</summary>
	Channel,

	/// <summary>What the other one says in a private conversation.</summary>
	Talk,

	/// <summary>What the user says in a private conversation.</summary>
	Own,

	/// <summary>What an extension writes.</summary>
	Extension,

	/// <summary>What the server answers to a search for files.</summary>
	Found,
}

/// <summary>A line of the output.</summary>
/// <param name="At">When it came.</param>
/// <param name="Source">Where it comes from.</param>
/// <param name="Text">The line.</param>
/// <param name="Alert">Whether the server marked the line as an alert.</param>
public sealed partial record OutputLine(DateTime At, OutputSource Source, string Text, bool Alert = false)
{
	/// <summary>The length of the name at the start when it is known; null when it has to be read from the text.</summary>
	internal int? Named { get; init; }

	/// <summary>The parts of the line that can be clicked, in their order.</summary>
	public IReadOnlyList<OutputLink> Links { get; internal init; } = OutputLink.Find(Source, Text);

	/// <summary>The length of the part up to and including the first colon, which names who or what the line is about; 0 when there is none.</summary>
	public int NameLength
	{
		get
		{
			if (Named is { } named)
				return named;
			var colon = Text.IndexOf(':', StringComparison.Ordinal);
			return Alert || colon <= 0 || Text.AsSpan(colon).StartsWith("://", StringComparison.Ordinal) ? 0 : colon + 1;
		}
	}

	/// <summary>Reads a line as a server sent it: a leading alert mark is taken off.</summary>
	public static OutputLine Read(DateTime at, OutputSource source, string text)
	{
		var mark = AlertMark().Match(text);
		if (source == OutputSource.Rc && (text.StartsWith("Server: File found (", StringComparison.Ordinal) || text.StartsWith("Server: No files found matching: ", StringComparison.Ordinal)))
			source = OutputSource.Found;
		return new OutputLine(at, source, mark.Success ? text[mark.Length..].TrimStart() : text, mark.Success);
	}

	[GeneratedRegex("^#ALERT(SF|FS|SP|PS|F|P)?", RegexOptions.CultureInvariant)]
	private static partial Regex AlertMark();
}
