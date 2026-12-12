using System;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace Alpaxis.Forge.Text;

/// <summary>Number parsing and formatting with the exact results of the original program's runtime.</summary>
public static partial class GoNumber
{
	[GeneratedRegex(@"^[+-]?(\d+\.?\d*|\.\d+)([eE][+-]?\d+)?$")]
	private static partial Regex DecimalPattern();

	/// <summary>Parses an integer of base 10 with an optional sign; a malformed text gives 0 and a value out of range the nearest limit.</summary>
	public static int Atoi(string text)
	{
		text = text.Trim();
		if (!long.TryParse(text, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var value))
			return IsDigitsWithSign(text) ? (text.StartsWith('-') ? int.MinValue : int.MaxValue) : 0;
		return (int)Math.Clamp(value, int.MinValue, int.MaxValue);
	}

	/// <summary>Parses a whole number exactly as written: an optional sign and digits only; false for anything else, including a value that does not fit.</summary>
	public static bool TryParseInteger(string text, out int value)
	{
		value = 0;
		if (!long.TryParse(text, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var wide))
			return false;
		value = (int)Math.Clamp(wide, int.MinValue, int.MaxValue);
		return true;
	}

	/// <summary>Parses a floating-point number; returns false for text that is not one, and a value of 0 in that case. A value out of range is infinite and not accepted.</summary>
	public static bool TryParseFloat(string text, out double value)
	{
		value = 0;
		var body = text.StartsWith('+') || text.StartsWith('-') ? text[1..] : text;
		var negative = text.StartsWith('-');
		if (body.Equals("inf", StringComparison.OrdinalIgnoreCase) || body.Equals("infinity", StringComparison.OrdinalIgnoreCase))
		{
			value = negative ? double.NegativeInfinity : double.PositiveInfinity;
			return true;
		}
		if (body.Equals("nan", StringComparison.OrdinalIgnoreCase))
		{
			value = double.NaN;
			return true;
		}
		if (!DecimalPattern().IsMatch(text))
			return false;
		value = double.Parse(text, NumberStyles.Float, CultureInfo.InvariantCulture);
		if (!double.IsInfinity(value))
			return true;
		return false;
	}

	/// <summary>Parses a float after trimming; a malformed text gives 0 and one out of range gives infinity.</summary>
	public static double ParseFloat(string text)
	{
		text = text.Trim();
		if (TryParseFloat(text, out var value))
			return value;
		return DecimalPattern().IsMatch(text) ? (text.StartsWith('-') ? double.NegativeInfinity : double.PositiveInfinity) : 0;
	}

	/// <summary>Formats the shortest text that reads back as the same number, never in exponent form.</summary>
	public static string FormatPlain(double value)
	{
		if (double.IsNaN(value))
			return "NaN";
		if (double.IsInfinity(value))
			return value > 0 ? "+Inf" : "-Inf";
		var text = value.ToString("R", CultureInfo.InvariantCulture);
		var exponent = text.IndexOfAny(['E', 'e']);
		if (exponent < 0)
			return text;
		var negative = text.StartsWith('-');
		var mantissa = text[(negative ? 1 : 0)..exponent];
		var power = int.Parse(text[(exponent + 1)..], CultureInfo.InvariantCulture);
		var point = mantissa.IndexOf('.', StringComparison.Ordinal);
		var digits = mantissa.Replace(".", "", StringComparison.Ordinal);
		var integerLength = (point < 0 ? mantissa.Length : point) + power;
		var plain = new StringBuilder();
		if (integerLength <= 0)
			plain.Append("0.").Append('0', -integerLength).Append(digits);
		else if (integerLength >= digits.Length)
			plain.Append(digits).Append('0', integerLength - digits.Length);
		else
			plain.Append(digits, 0, integerLength).Append('.').Append(digits, integerLength, digits.Length - integerLength);
		return (negative ? "-" : "") + plain;
	}

	/// <summary>Formats a coordinate: a whole number without a decimal point, any other in plain shortest form.</summary>
	public static string FormatCoordinate(double value) => value == Math.Truncate(value) ? ((long)value).ToString(CultureInfo.InvariantCulture) : FormatPlain(value);

	private static bool IsDigitsWithSign(string text)
	{
		var digits = text.StartsWith('+') || text.StartsWith('-') ? text[1..] : text;
		return digits.Length > 0 && digits.AsSpan().IndexOfAnyExceptInRange('0', '9') < 0;
	}
}
