using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using Alpaxis.Forge.Geometry;
using Alpaxis.Forge.Imaging;
using Alpaxis.Forge.Protocol.ListServer;
using Alpaxis.Forge.Theme;
using Alpaxis.Forge.UI.Toolkit;

namespace Alpaxis.Forge.UI.App;

public sealed partial class ForgeEditor
{
	private const int ServerIconSize = 128;
	private readonly Dictionary<string, PixelImage?> _serverIcons = [];

	/// <summary>The file in the settings folder that keeps the icon of a server; other characters than letters and digits are written as numbers.</summary>
	private static string ServerIconFile(ServerInfo server) => "server-icons/" + string.Concat(server.DisplayName.ToLowerInvariant().Select(letter => char.IsAsciiLetterOrDigit(letter) ? letter.ToString() : "_" + ((int)letter).ToString("x", CultureInfo.InvariantCulture) + "_")) + ".png";

	/// <summary>The icon the user chose for a server, or null.</summary>
	private PixelImage? ServerIcon(ServerInfo server)
	{
		var file = ServerIconFile(server);
		if (_serverIcons.TryGetValue(file, out var known))
			return known;
		var icon = Host.ReadStore(file) is { } data ? ImageCodec.Decode(data) : null;
		if (icon is not null)
			icon.Retained = true;
		return _serverIcons[file] = icon;
	}

	private void AddIconChoices(ServerInfo server)
	{
		AddItem("Set Icon...", () => Fire(async () =>
		{
			if (await Host.PickFileAsync(".png", ".gif", ".jpg", ".jpeg", ".webp", ".bmp").ConfigureAwait(true) is { } picked)
				SetServerIcon(server, picked);
		}));
		if (ServerIcon(server) is not null)
			AddItem("Remove Icon", () => KeepServerIcon(server, null));
	}

	/// <summary>Copies a picture into the settings folder as the icon of a server, made smaller when it is large.</summary>
	private void SetServerIcon(ServerInfo server, PickedFile picked)
	{
		if (ImageCodec.Decode(picked.Content) is not { Width: > 0, Height: > 0 } picture)
			throw new InvalidOperationException(picked.Name + " is not a picture that can be read.");
		if (Math.Max(picture.Width, picture.Height) is > ServerIconSize and var longer)
		{
			var (width, height) = (Math.Max(1, picture.Width * ServerIconSize / longer), Math.Max(1, picture.Height * ServerIconSize / longer));
			var large = picture;
			picture = Offscreen.Render(width, height, _theme, _metrics, ColorRemap.None, ui => ui.DrawImage(large, RectI.From(0, 0, width, height), false));
		}
		KeepServerIcon(server, ImageCodec.EncodePng(picture));
	}

	private void KeepServerIcon(ServerInfo server, byte[]? png)
	{
		var file = ServerIconFile(server);
		if (!Host.WriteStore(file, png))
			throw new IOException("The icon of " + server.DisplayName + " could not be saved.");
		_serverIcons.Remove(file);
		Host.RequestFrame();
	}

	/// <summary>Draws a server's icon as large as it fits, small ones with sharp pixels.</summary>
	private static void DrawServerIcon(UiContext c, PixelImage icon, RectI place)
	{
		var scale = Math.Min(place.Dx / (double)icon.Width, place.Dy / (double)icon.Height);
		var (width, height) = (Math.Max(1, (int)(icon.Width * scale)), Math.Max(1, (int)(icon.Height * scale)));
		var corner = new PointI(place.Min.X + (place.Dx - width) / 2, place.Min.Y + (place.Dy - height) / 2);
		c.DrawImage(icon, RectI.From(corner.X, corner.Y, corner.X + width, corner.Y + height), scale >= 1);
	}
}
