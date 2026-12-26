using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Alpaxis.Forge.Geometry;
using Alpaxis.Forge.Imaging;
using Alpaxis.Forge.Remote;
using Alpaxis.Forge.Text;
using Alpaxis.Forge.UI.Toolkit;

namespace Alpaxis.Forge.UI.App;

public sealed partial class ForgeEditor
{
	/// <summary>The largest file of a server that is fetched only to show it.</summary>
	private const long PeekLimit = 512 * 1024;

	private const int KeptPictures = 50, WidestPicture = 720, HighestPicture = 520;
	private static readonly TimeSpan HoverTime = TimeSpan.FromMilliseconds(250), PictureTime = TimeSpan.FromMinutes(1);
	private static readonly string[] PictureTypes = [".png", ".jpg", ".jpeg", ".gif", ".webp", ".bmp"];

	/// <summary>A picture file the pointer was on, made smaller when it is large; it is read again when it is older than <see cref="PictureTime"/>.</summary>
	private sealed record PeekedPicture(DateTime At, PixelImage? Image, PointI Size)
	{
		public FileStamp Stamp { get; init; }
	}

	private readonly Dictionary<string, PeekedPicture> _peeked = new(StringComparer.OrdinalIgnoreCase);
	private readonly HashSet<string> _peeking = new(StringComparer.OrdinalIgnoreCase);
	private (string Path, DateTime Since) _hovered;
	private (PixelImage Image, PointI Size, string Name, PointI At)? _hoverPicture;

	/// <summary>Shows a picture of the explorer beside the pointer when it has rested on the file for a moment.</summary>
	private void HoverPicture(UiContext c, ExplorerNode node, PointI at)
	{
		if (!IsPicture(node) || !Shared.On("filebrowserhoverpreview"))
			return;
		if (_hovered.Path != node.Path)
			_hovered = (node.Path, c.Frame.Now);
		if (_hovered.Since + HoverTime - c.Frame.Now is var rest && rest > TimeSpan.Zero)
		{
			c.InvalidateIn(rest);
			return;
		}
		var known = _peeked.GetValueOrDefault(node.Path);
		if (known?.Image is { } image)
			_hoverPicture = (image, known.Size, node.Label, at);
		if ((known is null || c.Frame.Now - known.At > PictureTime) && _peeking.Add(node.Path))
			_ = PeekAsync(node.Path);
	}

	private async Task PeekAsync(string path)
	{
		var known = new PeekedPicture(DateTime.UtcNow, null, default);
		try
		{
			known = await ReadPictureAsync(path, WidestPicture, HighestPicture).ConfigureAwait(true);
		}
		finally
		{
			_peeking.Remove(path);
			_peeked[path] = known;
			if (_peeked.Count > KeptPictures)
				_peeked.Remove(_peeked.MinBy(entry => entry.Value.At).Key);
			Host.RequestFrame();
		}
	}

	/// <summary>Reads a picture file to show it no larger than a size; without a picture when it can not be read.</summary>
	private async Task<PeekedPicture> ReadPictureAsync(string path, int widest, int highest)
	{
		try
		{
			var server = ServerPath.TryParse(path, out var name, out var file) ? ServerNamed(name) : null;
			var data = server is not null ? await server.Files.PeekAsync(file, PeekLimit).ConfigureAwait(true) : ServerPath.IsServer(path) ? null : await Storage.ReadAsync(path).ConfigureAwait(true);
			if (data is not null)
				return await Task.Run(() => Shrink(data, widest, highest)).ConfigureAwait(true);
		}
		catch (Exception failure) when (failure is IOException or UnauthorizedAccessException or OperationCanceledException)
		{
		}
		return new PeekedPicture(DateTime.UtcNow, null, default);
	}

	private static PeekedPicture Shrink(byte[] data, int widest, int highest)
	{
		if (ImageCodec.Decode(data) is not { } image)
			return new PeekedPicture(DateTime.UtcNow, null, default);
		var scale = Math.Min(1, Math.Min(widest / (double)image.Width, highest / (double)image.Height));
		return new PeekedPicture(DateTime.UtcNow, scale < 1 ? McpLevelSupport.Resize(image, scale, true, null) : image, new PointI(image.Width, image.Height));
	}

	private void DrawPicture(UiContext c, RectI window)
	{
		if (_hoverPicture is not { } shown)
			return;
		_hoverPicture = null;
		var scale = Math.Min(1, Math.Min(c.Dp(360) / (double)shown.Image.Width, c.Dp(260) / (double)shown.Image.Height));
		var (width, height) = (Math.Max(1, (int)(shown.Image.Width * scale)), Math.Max(1, (int)(shown.Image.Height * scale)));
		var text = shown.Name + "  " + shown.Size.X + " x " + shown.Size.Y;
		var foot = c.Dp(20);
		var size = new PointI(Math.Max(width, Math.Min(c.Dp(360), c.Measure(text, c.Metrics.SmallSize, c.Metrics.FontName, 1 << 20, TextAlign.Start).X + c.Dp(12))) + 2, height + foot + 2);
		var left = shown.At.X + c.Dp(16) + size.X > window.Max.X ? shown.At.X - c.Dp(16) - size.X : shown.At.X + c.Dp(16);
		var top = Math.Clamp(shown.At.Y + c.Dp(12), window.Min.Y, Math.Max(window.Min.Y, window.Max.Y - size.Y));
		var box = RectI.From(left, top, left + size.X, top + size.Y);
		c.MarkRect("picture:" + shown.Name, box);
		c.Shadow(box);
		c.Fill(box, c.Th.PanelDark);
		var place = RectI.From(left + (size.X - width) / 2, top + 1, left + (size.X - width) / 2 + width, top + 1 + height);
		c.DrawImage(shown.Image, place, scale >= 1);
		OneLine(c, RectI.From(left + c.Dp(6), box.Max.Y - foot, box.Max.X - c.Dp(6), box.Max.Y), text, c.Metrics.SmallSize, c.Th.TextDim);
		c.Stroke(box, 1, c.Th.BorderHover);
	}
}
