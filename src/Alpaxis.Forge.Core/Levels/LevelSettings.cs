using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using Alpaxis.Forge.Formats;
using Alpaxis.Forge.Text;

namespace Alpaxis.Forge.Levels;

/// <summary>The music, light, weather and rules of a level, a zone or a whole map. What is null counts as not set: a level takes it from its zone, then from the map, then from the server.</summary>
public sealed record LevelSettings
{
	/// <summary>Settings that set nothing.</summary>
	public static LevelSettings None { get; } = new();

	/// <summary>The kinds of weather that are offered; other words are kept as they are.</summary>
	public static IReadOnlyList<string> Weathers { get; } = ["none", "rain", "snow", "fog", "storm"];

	/// <summary>The music file; empty for silence.</summary>
	public string? Music { get; init; }

	/// <summary>How loud the music is, from 0 to 1.</summary>
	public double? Volume { get; init; }

	/// <summary>How bright it is, from 0 (dark) to 1 (day).</summary>
	public double? Light { get; init; }

	/// <summary>The weather, such as "rain".</summary>
	public string? Weather { get; init; }

	/// <summary>Whether players can hurt each other.</summary>
	public bool? Pk { get; init; }

	/// <summary>Whether players can spar.</summary>
	public bool? Sparring { get; init; }

	/// <summary>How near the camera is; 1 is the usual distance.</summary>
	public double? Zoom { get; init; }

	/// <summary>Whether nothing is set.</summary>
	public bool IsEmpty => this == None;

	/// <summary>Reads the settings of an element; values that cannot be read count as not set.</summary>
	/// <param name="element">The element.</param>
	/// <returns>The settings.</returns>
	public static LevelSettings Read(ApxElement element)
	{
		string? Word(string key) => element.Named.Exists(pair => pair.Key == key) ? element.Text(key) : null;
		double? Number(string key, double least, double most) => double.TryParse(element.Text(key), NumberStyles.Float, CultureInfo.InvariantCulture, out var number) && number >= least && number <= most ? number : null;
		bool? Flag(string key) => element.Text(key) switch { "yes" => true, "no" => false, _ => null };
		return new LevelSettings { Music = Word("music"), Volume = Number("volume", 0, 1), Light = Number("light", 0, 1), Weather = Word("weather") is { Length: > 0 } weather ? weather : null, Pk = Flag("pk"), Sparring = Flag("sparring"), Zoom = Number("zoom", 0.1, 10) };
	}

	/// <summary>Fills what is not set here from other settings.</summary>
	/// <param name="below">The settings that count where these set nothing.</param>
	/// <returns>The settings together.</returns>
	public LevelSettings Over(LevelSettings below) => new()
	{
		Music = Music ?? below.Music, Volume = Volume ?? below.Volume, Light = Light ?? below.Light, Weather = Weather ?? below.Weather, Pk = Pk ?? below.Pk, Sparring = Sparring ?? below.Sparring, Zoom = Zoom ?? below.Zoom,
	};

	/// <summary>What is set, by the names the files use.</summary>
	/// <returns>The names and values.</returns>
	public IEnumerable<(string Key, string Value)> Values()
	{
		static string? Yes(bool? flag) => flag switch { true => "yes", false => "no", null => null };
		static string? Plain(double? number) => number is { } value ? GoNumber.FormatPlain(value) : null;
		foreach (var (key, value) in new[] { ("music", Music), ("volume", Plain(Volume)), ("light", Plain(Light)), ("weather", Weather), ("pk", Yes(Pk)), ("sparring", Yes(Sparring)), ("zoom", Plain(Zoom)) })
			if (value is not null)
				yield return (key, value);
	}

	/// <summary>Writes what is set as named values.</summary>
	/// <param name="text">The text to write to.</param>
	/// <returns>The same text.</returns>
	internal StringBuilder Write(StringBuilder text) => Values().Aggregate(text, (line, pair) => line.Named(pair.Key, pair.Value));

	/// <summary>Names what is set, for a message.</summary>
	/// <returns>The names, such as "music, light".</returns>
	public override string ToString() => string.Join(", ", Values().Select(pair => pair.Key));
}
