using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;
using Alpaxis.Forge.Imaging;
using Alpaxis.Forge.Theme;
using Avalonia;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Media.Immutable;
using Avalonia.Media.TextFormatting;
using Avalonia.Platform;

namespace Alpaxis.Forge.UI.Toolkit;

/// <summary>What a painter keeps between frames: brushes, uploaded pictures, shaped text and the bundled fonts.</summary>
public sealed class PaintCache
{
	/// <summary>The address of the bundled fonts.</summary>
	public const string FontCollection = "fonts:Forge";

	/// <summary>The fonts with coloured emoji of the systems this runs on.</summary>
	public const string EmojiFonts = "Segoe UI Emoji, Apple Color Emoji, Noto Color Emoji";

	private static readonly Dictionary<string, (string Family, FontWeight Weight)> Aliases = new()
	{
		["chevyray"] = ("ChevyRay - Softsquare", FontWeight.Normal),
		["monospace"] = ("ChevyRay - Softsquare", FontWeight.Normal),
		["chevyrayoeuf"] = ("ChevyRay - Oeuf", FontWeight.Normal),
		["tempus sans itc"] = ("Tempus Sans ITC", FontWeight.Normal),
		["tempussansitc"] = ("Tempus Sans ITC", FontWeight.Normal),
		["silkscreen"] = ("Silkscreen", FontWeight.Normal),
		["pressstart2p"] = ("Press Start 2P", FontWeight.Normal),
	};

	private readonly Dictionary<uint, IBrush> _brushes = [];
	private readonly Dictionary<long, WriteableBitmap> _bitmaps = [];
	private readonly Dictionary<LayoutKey, TextLayout> _layouts = [];
	private readonly Dictionary<(string Alias, int Pixels, int CodePoint), double> _advances = [];
	private readonly Dictionary<FontSpec, (double Baseline, double Height)> _lines = [];
	private readonly Dictionary<FontSpec, double> _capOffsets = [];
	private readonly List<WriteableBitmap> _transient = [];

	/// <summary>A solid brush of a colour.</summary>
	public IBrush Brush(Rgba color)
	{
		var key = (uint)(color.A << 24 | color.R << 16 | color.G << 8 | color.B);
		if (!_brushes.TryGetValue(key, out var brush))
		{
			if (_brushes.Count > 4096)
				_brushes.Clear();
			brush = new ImmutableSolidColorBrush(Color.FromArgb(color.A, color.R, color.G, color.B));
			_brushes[key] = brush;
		}
		return brush;
	}

	/// <summary>How far the middle of the capital letters of a font lies below the middle of its line.</summary>
	public double CapOffset(FontSpec font)
	{
		if (_capOffsets.TryGetValue(font, out var cached))
			return cached;
		var layout = Layout("H", font, new Rgba(0, 0, 0), 1 << 20, TextAlign.Start);
		var line = layout.TextLines[0];
		var offset = line.TextRuns is [ShapedTextRun run, ..] && run.GlyphRun.InkBounds is { Height: > 0 } ink ? line.Baseline + (ink.Top + ink.Bottom) / 2 - run.GlyphRun.BaselineOrigin.Y - layout.Height / 2 : 0;
		_capOffsets[font] = offset;
		return offset;
	}

	/// <summary>An uploaded copy of a picture; pictures that never change keep theirs, others get a new one each time.</summary>
	public WriteableBitmap Bitmap(PixelImage image)
	{
		if (image.Retained && _bitmaps.TryGetValue(image.Id, out var cached))
			return cached;
		var bitmap = new WriteableBitmap(new PixelSize(Math.Max(1, image.Width), Math.Max(1, image.Height)), new Vector(96, 96), PixelFormat.Rgba8888, image.Premultiplied ? AlphaFormat.Premul : AlphaFormat.Unpremul);
		using (var buffer = bitmap.Lock())
		{
			for (var row = 0; row < image.Height; row++)
				Marshal.Copy(image.Pixels, row * image.Width * 4, buffer.Address + row * buffer.RowBytes, image.Width * 4);
		}
		if (image.Retained)
		{
			if (_bitmaps.Count > 8192)
				_bitmaps.Clear();
			_bitmaps[image.Id] = bitmap;
		}
		else
		{
			_transient.Add(bitmap);
		}
		return bitmap;
	}

	/// <summary>Releases the pictures that were made for one frame; call it when the frame is done with.</summary>
	public void EndFrame()
	{
		_transient.Clear();
		if (_layouts.Count > 4096)
			_layouts.Clear();
	}

	/// <summary>Forgets the uploaded copy of a picture.</summary>
	public void Forget(PixelImage image) => _bitmaps.Remove(image.Id);

	/// <summary>Shapes text.</summary>
	public TextLayout Layout(string text, FontSpec font, Rgba color, int maxWidth, TextAlign align)
	{
		var key = new LayoutKey(text, font, color, maxWidth, align);
		if (_layouts.TryGetValue(key, out var cached))
			return cached;
		var alignment = align switch
		{
			TextAlign.Center => TextAlignment.Center,
			TextAlign.End => TextAlignment.Right,
			_ => TextAlignment.Left,
		};
		var width = align == TextAlign.Start && maxWidth >= (1 << 20) ? double.PositiveInfinity : maxWidth;
		var layout = new TextLayout(text, Typeface(font.Alias, text.AsSpan().ContainsAnyInRange('\ud83c', '\ud83e') || text.Contains('\ufe0f', StringComparison.Ordinal)), null, font.Pixels, Brush(color), alignment, TextWrapping.Wrap, TextTrimming.None, null, FlowDirection.LeftToRight, width, double.PositiveInfinity, double.NaN, 0, 0, null);
		_layouts[key] = layout;
		return layout;
	}

	/// <summary>The advance of a character in a font, in pixels.</summary>
	public double Advance(int codePoint, FontSpec font)
	{
		var key = (font.Alias.ToLowerInvariant(), font.Pixels, codePoint);
		if (_advances.TryGetValue(key, out var cached))
			return cached;
		var layout = new TextLayout(char.ConvertFromUtf32(Rune.IsValid(codePoint) ? codePoint : Rune.ReplacementChar.Value), Typeface(font.Alias, codePoint is >= 0x1f000 and < 0x1fc00), null, font.Pixels, Brush(new Rgba(0, 0, 0)), TextAlignment.Left, TextWrapping.NoWrap, TextTrimming.None, null, FlowDirection.LeftToRight, double.PositiveInfinity, double.PositiveInfinity, double.NaN, 0, 0, null);
		var width = layout.WidthIncludingTrailingWhitespace;
		_advances[key] = width;
		return width;
	}

	/// <summary>The typeface of a font alias.</summary>
	/// <param name="alias">The alias.</param>
	/// <param name="emoji">Whether the coloured emoji of the system are used for what the font lacks.</param>
	public static Typeface Typeface(string alias, bool emoji = false)
	{
		var more = emoji ? ", " + EmojiFonts : "";
		if (Aliases.TryGetValue(alias.ToLowerInvariant(), out var entry))
			return new Typeface(new FontFamily(FontCollection + "#" + entry.Family + more), FontStyle.Normal, entry.Weight);
		return new Typeface(alias.Length > 0 ? new FontFamily(alias + more) : FontFamily.Default);
	}

	/// <summary>How far down the letters of a font stand in a line, and how high the line is.</summary>
	public (double Baseline, double Height) LineOf(FontSpec font)
	{
		if (!_lines.TryGetValue(font, out var line))
		{
			var layout = Layout("A", font, new Rgba(0, 0, 0), 1 << 20, TextAlign.Start);
			_lines[font] = line = (layout.Baseline, layout.Height);
		}
		return line;
	}

	private readonly record struct LayoutKey(string Text, FontSpec Font, Rgba Color, int MaxWidth, TextAlign Align);
}
