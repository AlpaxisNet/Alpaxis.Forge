using System;
using System.Collections.Generic;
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
	private const int QuietMilliseconds = 300;
	private static readonly TimeSpan Blink = TimeSpan.FromMilliseconds(500);
	private static readonly TimeSpan SecondClick = TimeSpan.FromMilliseconds(220);
	private readonly TrayIcon _icon;
	private readonly WindowIcon _plain;
	private readonly WindowIcon _marked;
	private readonly DispatcherTimer _blink;
	private readonly DispatcherTimer _second;
	private readonly Func<Action> _clicked;
	private readonly Action _open;
	private readonly List<NativeMenuItem> _marks = [];
	private Action? _then;
	private long _quiet = long.MinValue / 2;
	private TrayContent? _content;
	private string[] _texts = [];

	/// <summary>Makes the icon; it is there once <see cref="Show"/> said what it shows.</summary>
	/// <param name="picture">The picture of the program.</param>
	/// <param name="clicked">Says at a click what is done once it is clear that no second one follows.</param>
	/// <param name="open">What a double click does while no message waits.</param>
	public TrayMark(PixelImage picture, Func<Action> clicked, Action open)
	{
		(_clicked, _open) = (clicked, open);
		(_plain, _marked) = (IconOf(picture), IconOf(TrayContent.WithDot(picture)));
		_icon = new TrayIcon { Icon = _plain };
		_icon.Clicked += (_, _) => Dispatcher.UIThread.Post(Click);
		_second = new DispatcherTimer { Interval = SecondClick };
		_second.Tick += (_, _) =>
		{
			_second.Stop();
			_then?.Invoke();
		};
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
		foreach (var (mark, item) in _marks.Zip(content.Items.Where(item => item.Marked is not null)))
			mark.IsChecked = item.Marked == true;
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
		_second.Stop();
		TrayIcon.SetIcons(Application.Current!, []);
		_icon.Dispose();
	}

	/// <summary>A click does its work when no second one follows; a double click opens the message that waits, else the window.</summary>
	private void Click()
	{
		if (_second.IsEnabled)
		{
			_second.Stop();
			_quiet = Environment.TickCount64;
			(_content?.Waiting ?? _open)();
		}
		else if (Environment.TickCount64 - _quiet >= QuietMilliseconds)
		{
			_then = _clicked();
			_second.Start();
		}
	}

	private NativeMenu MenuOf(TrayContent content)
	{
		var menu = new NativeMenu();
		_marks.Clear();
		foreach (var (text, chosen, marked) in content.Items)
			if (chosen is null)
				menu.Items.Add(new NativeMenuItemSeparator());
			else
			{
				var item = new NativeMenuItem { Header = text, ToggleType = marked is null ? NativeMenuItemToggleType.None : NativeMenuItemToggleType.Radio };
				if (marked is not null)
					_marks.Add(item);
				item.Click += (_, _) => Dispatcher.UIThread.Post(chosen);
				menu.Items.Add(item);
			}
		return menu;
	}

	private static WindowIcon IconOf(PixelImage picture) => new(new MemoryStream(ImageCodec.EncodePng(picture)));
}
