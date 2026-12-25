using System;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using Alpaxis.Forge.Remote;

namespace Alpaxis.Forge.Desktop;

/// <summary>A key combination that reaches this program while another one is in front.</summary>
/// <param name="pressed">Runs on a thread of its own when the keys are pressed.</param>
internal sealed class GlobalHotkey(Action pressed)
{
	private CancellationTokenSource _end = new();
	private Thread? _thread;

	/// <summary>Whether this system lets a program have such keys.</summary>
	public static bool IsSupported => OperatingSystem.IsWindows() || (OperatingSystem.IsLinux() && XKeys.IsSupported);

	/// <summary>Gives back the keys of before and takes others.</summary>
	/// <param name="keys">The keys, or an empty text for none.</param>
	/// <returns>Why they can not be used, or an empty text.</returns>
	public Task<string> UseAsync(string keys)
	{
		End();
		if (keys == "")
			return Task.FromResult("");
		if (!IsSupported)
			return Task.FromResult("this system does not let a program take keys");
		if (Hotkey.Parse(keys) is not { } hotkey)
			return Task.FromResult("it names no key");
		var started = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
		var end = _end = new CancellationTokenSource();
		_thread = new Thread(() =>
		{
			try
			{
				if (OperatingSystem.IsWindows())
					WindowsKeys.Listen(hotkey, started, pressed, end.Token);
				else
					XKeys.Listen(hotkey, started, pressed, end.Token);
			}
			catch (Exception failure) when (failure is DllNotFoundException or EntryPointNotFoundException)
			{
				started.TrySetResult(failure.Message);
			}
		}) { IsBackground = true, Name = "Global hotkey" };
		_thread.Start();
		return started.Task;
	}

	/// <summary>Gives the keys back.</summary>
	public void End()
	{
		_end.Cancel();
		_thread?.Join(2000);
		_thread = null;
	}

	/// <summary>The keys of Windows: a thread that registers them gets a message when they are pressed.</summary>
	private static class WindowsKeys
	{
		private const int Id = 0x4146;
		private const uint Pressed = 0x0312;
		private const uint Quit = 0x0012;

		public static void Listen(Hotkey hotkey, TaskCompletionSource<string> started, Action pressed, CancellationToken end)
		{
			var key = hotkey.Key.Length == 1 ? VkKeyScanW(char.ToUpperInvariant(hotkey.Key[0])) is var scan && scan == -1 ? 0 : scan & 0xff : hotkey.WindowsKey;
			if (key == 0)
			{
				started.TrySetResult("Windows does not know the key");
				return;
			}
			const uint once = 0x4000;
			if (!RegisterHotKey(0, Id, once | (hotkey.Alt ? 1u : 0) | (hotkey.Ctrl ? 2u : 0) | (hotkey.Shift ? 4u : 0) | (hotkey.Super ? 8u : 0), (uint)key))
			{
				started.TrySetResult(Marshal.GetLastPInvokeError() is var error && error == 1409 ? "another program uses it" : new System.ComponentModel.Win32Exception(error).Message);
				return;
			}
			_ = PeekMessageW(out _, 0, 0, 0, 0);
			var thread = GetCurrentThreadId();
			using var quits = end.Register(() => PostThreadMessageW(thread, Quit, 0, 0));
			started.TrySetResult("");
			while (GetMessageW(out var message, 0, 0, 0) > 0)
				if (message.Number == Pressed)
					pressed();
			_ = UnregisterHotKey(0, Id);
		}

		[StructLayout(LayoutKind.Sequential)]
		private struct Message
		{
			public nint Window;
			public uint Number;
			public nuint Word;
			public nint Long;
			public uint Time;
			public int X, Y;
		}

#pragma warning disable SYSLIB1054
		[DllImport("user32.dll", SetLastError = true)]
		private static extern bool RegisterHotKey(nint window, int id, uint modifiers, uint key);

		[DllImport("user32.dll")]
		private static extern bool UnregisterHotKey(nint window, int id);

		[DllImport("user32.dll")]
		private static extern int GetMessageW(out Message message, nint window, uint low, uint high);

		[DllImport("user32.dll")]
		private static extern bool PeekMessageW(out Message message, nint window, uint low, uint high, uint remove);

		[DllImport("user32.dll")]
		private static extern bool PostThreadMessageW(uint thread, uint message, nuint word, nint value);

		[DllImport("user32.dll")]
		private static extern short VkKeyScanW(ushort character);

		[DllImport("kernel32.dll")]
		private static extern uint GetCurrentThreadId();
#pragma warning restore SYSLIB1054
	}

	/// <summary>The keys of X11, taken on a connection of their own. An error on it is noted; those of other connections go on to the handler of before.</summary>
	private static class XKeys
	{
		private const string Library = "libX11.so.6";
		private const uint Shift = 1, Caps = 2, Ctrl = 4, Alt = 8, Num = 16, Super = 64;
		private static readonly Lock Gate = new();
		private static readonly ErrorHandler Handler = OnError;
		private static ErrorHandler? before;
		private static bool handles;
		private static nint own;
		private static int problem;

		private delegate int ErrorHandler(nint display, nint error);

		public static bool IsSupported => string.IsNullOrEmpty(Environment.GetEnvironmentVariable("WAYLAND_DISPLAY")) && !string.IsNullOrEmpty(Environment.GetEnvironmentVariable("DISPLAY"));

		public static void Listen(Hotkey hotkey, TaskCompletionSource<string> started, Action pressed, CancellationToken end)
		{
			var display = XOpenDisplay(0);
			if (display == 0)
			{
				started.TrySetResult("the display can not be reached");
				return;
			}
			HandleErrors(display);
			var root = XDefaultRootWindow(display);
			var symbol = hotkey.SymbolName is { Length: > 0 } name ? XStringToKeysym(name) : hotkey.Key[0];
			int code = symbol == 0 ? (byte)0 : XKeysymToKeycode(display, symbol);
			var held = (hotkey.Shift ? Shift : 0) | (hotkey.Ctrl ? Ctrl : 0) | (hotkey.Alt ? Alt : 0) | (hotkey.Super ? Super : 0);
			if (code != 0)
				foreach (var locks in new uint[] { 0, Caps, Num, Caps | Num })
					_ = XGrabKey(display, code, held | locks, root, 1, 1, 1);
			_ = XSync(display, 0);
			var refused = Volatile.Read(ref problem);
			started.TrySetResult(code == 0 ? "the keyboard does not have the key" : refused == 0 ? "" : refused == 10 ? "another program uses it" : "the display refused it (error " + refused.ToString(System.Globalization.CultureInfo.InvariantCulture) + ")");
			var place = Marshal.AllocHGlobal(192);
			try
			{
				while (code != 0 && refused == 0 && !end.IsCancellationRequested)
				{
					while (XPending(display) > 0)
					{
						_ = XNextEvent(display, place);
						const int keyPress = 2;
						if (Marshal.ReadInt32(place) == keyPress && Marshal.ReadInt32(place, 84) == code && ((uint)Marshal.ReadInt32(place, 80) & (Shift | Ctrl | Alt | Super)) == held)
							pressed();
					}
					end.WaitHandle.WaitOne(50);
				}
			}
			finally
			{
				Marshal.FreeHGlobal(place);
				_ = XCloseDisplay(display);
				Volatile.Write(ref own, 0);
			}
		}

		private static void HandleErrors(nint display)
		{
			Volatile.Write(ref problem, 0);
			Volatile.Write(ref own, display);
			lock (Gate)
			{
				if (handles)
					return;
				handles = true;
				if (XSetErrorHandler(Marshal.GetFunctionPointerForDelegate(Handler)) is var last && last != 0)
					before = Marshal.GetDelegateForFunctionPointer<ErrorHandler>(last);
			}
		}

		private static int OnError(nint display, nint error)
		{
			if (display != Volatile.Read(ref own))
				return before?.Invoke(display, error) ?? 0;
			Volatile.Write(ref problem, Marshal.ReadByte(error, 32));
			return 0;
		}

#pragma warning disable SYSLIB1054
		[DllImport(Library)]
		private static extern nint XOpenDisplay(nint name);

		[DllImport(Library)]
		private static extern int XCloseDisplay(nint display);

		[DllImport(Library)]
		private static extern nint XSetErrorHandler(nint handler);

		[DllImport(Library)]
		private static extern nint XDefaultRootWindow(nint display);

		[DllImport(Library)]
		private static extern int XSync(nint display, int discard);

		[DllImport(Library)]
		private static extern int XPending(nint display);

		[DllImport(Library)]
		private static extern int XNextEvent(nint display, nint place);

		[DllImport(Library)]
		private static extern nint XStringToKeysym([MarshalAs(UnmanagedType.LPUTF8Str)] string name);

		[DllImport(Library)]
		private static extern byte XKeysymToKeycode(nint display, nint symbol);

		[DllImport(Library)]
		private static extern int XGrabKey(nint display, int code, uint modifiers, nint window, int ownerEvents, int pointerMode, int keyboardMode);
#pragma warning restore SYSLIB1054
	}
}
