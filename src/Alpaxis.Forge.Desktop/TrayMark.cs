using System;
using System.IO;
using System.Linq;
using Alpaxis.Forge.Imaging;
using Alpaxis.Forge.UI.App;
using Alpaxis.Forge.UI.Toolkit;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Threading;

namespace Alpaxis.Forge.Desktop;

/// <summary>The icon beside the clock of the system, with its menu; it blinks while a message waits.</summary>
internal sealed class TrayMark
{
	private const int LongestHint = 64;
	private static readonly TimeSpan Blink = TimeSpan.FromMilliseconds(500);
	private readonly TrayIcon _icon;
	private readonly WindowIcon _plain;
	private readonly WindowIcon _marked;
	private readonly DispatcherTimer _blink;
	private TrayContent? _content;
	private string[] _texts = [];

	/// <summary>Makes the icon; it is there once <see cref="Show"/> said what it shows.</summary>
	/// <param name="picture">The picture of the program.</param>
	/// <param name="clicked">What a click does while no message waits.</param>
	public TrayMark(PixelImage picture, Action clicked)
	{
		(_plain, _marked) = (IconOf(picture), IconOf(TrayContent.WithDot(picture)));
		_icon = new TrayIcon { Icon = _plain };
		_icon.Clicked += (_, _) => Dispatcher.UIThread.Post(() => (_content?.Waiting ?? clicked)());
		_blink = new DispatcherTimer { Interval = Blink };
		_blink.Tick += (_, _) => _icon.Icon = _icon.Icon == _plain ? _marked : _plain;
	}

	/// <summary>Shows the icon with other contents.</summary>
	/// <param name="content">The contents.</param>
	public void Show(TrayContent content)
	{
		var first = _content is null;
		if (_content?.Look != content.Look)
			MenuLook.Use(Application.Current!.Resources, content.Look);
		_content = content;
		_icon.ToolTipText = content.Hint.Length > LongestHint ? content.Hint[..LongestHint] : content.Hint;
		var texts = content.Items.Select(item => item.Text).ToArray();
		if (!texts.AsSpan().SequenceEqual(_texts))
			(_texts, _icon.Menu) = (texts, MenuOf(content));
		var waits = content.Waiting is not null;
		if (_blink.IsEnabled != waits)
			(_blink.IsEnabled, _icon.Icon) = (waits, waits ? _marked : _plain);
		if (first)
			TrayIcon.SetIcons(Application.Current!, [_icon]);
	}

	/// <summary>Takes the icon away for good.</summary>
	public void End()
	{
		_blink.Stop();
		TrayIcon.SetIcons(Application.Current!, []);
		_icon.Dispose();
	}

	private static NativeMenu MenuOf(TrayContent content)
	{
		var menu = new NativeMenu();
		foreach (var (text, chosen) in content.Items)
			if (chosen is null)
				menu.Items.Add(new NativeMenuItemSeparator());
			else
			{
				var item = new NativeMenuItem { Header = text };
				item.Click += (_, _) => Dispatcher.UIThread.Post(chosen);
				menu.Items.Add(item);
			}
		return menu;
	}

	private static WindowIcon IconOf(PixelImage picture) => new(new MemoryStream(ImageCodec.EncodePng(picture)));
}
