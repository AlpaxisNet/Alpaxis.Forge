using System;
using System.Collections.Generic;
using Alpaxis.Forge.Text;

namespace Alpaxis.Forge.Formats;

/// <summary>One element of an Alpaxis file: its word, plain values, named values and the lines of its block.</summary>
/// <param name="name">The word the element begins with.</param>
public sealed class ApxElement(string name)
{
	/// <summary>The word the element begins with.</summary>
	public string Name { get; } = name;

	/// <summary>The plain values, in order.</summary>
	public List<string> Values { get; } = [];

	/// <summary>The named values, in order.</summary>
	public List<(string Key, string Value)> Named { get; } = [];

	/// <summary>The lines of the block; null for an element without one.</summary>
	public List<string>? Block { get; set; }

	/// <summary>Reads a plain value; empty when there is none at that place.</summary>
	/// <param name="index">The place of the value.</param>
	/// <returns>The value.</returns>
	public string Value(int index) => index < Values.Count ? Values[index] : "";

	/// <summary>Reads a named value.</summary>
	/// <param name="key">Its name.</param>
	/// <param name="missing">What is returned without one.</param>
	/// <returns>The value.</returns>
	public string Text(string key, string missing = "")
	{
		foreach (var (name, value) in Named)
			if (name == key)
				return value;
		return missing;
	}

	/// <summary>Reads a named whole number.</summary>
	/// <param name="key">Its name.</param>
	/// <param name="missing">What is returned without one.</param>
	/// <returns>The number.</returns>
	public int Whole(string key, int missing = 0) => Text(key) is { Length: > 0 } text ? GoNumber.Atoi(text) : missing;

	/// <summary>Reads a named number.</summary>
	/// <param name="key">Its name.</param>
	/// <param name="missing">What is returned without one.</param>
	/// <returns>The number.</returns>
	public double Number(string key, double missing = 0) => Text(key) is { Length: > 0 } text ? GoNumber.ParseFloat(text) : missing;

	/// <summary>Reads named numbers written as a list with commas.</summary>
	/// <param name="key">Their name.</param>
	/// <param name="count">How many are expected.</param>
	/// <returns>The numbers; zero where one is missing.</returns>
	public double[] Numbers(string key, int count)
	{
		var numbers = new double[count];
		var parts = Text(key).Split(',');
		for (var index = 0; index < count && index < parts.Length; index++)
			numbers[index] = GoNumber.ParseFloat(parts[index]);
		return numbers;
	}
}
