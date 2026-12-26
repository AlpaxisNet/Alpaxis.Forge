using System;
using System.Collections.Generic;
using System.Linq;
using Alpaxis.Forge.Assets;
using Alpaxis.Forge.Data;
using Alpaxis.Forge.Geometry;
using Alpaxis.Forge.Mcp;
using Alpaxis.Forge.Storage;
using Alpaxis.Forge.UI;
using Alpaxis.Forge.UI.App;
using Alpaxis.Forge.UI.Toolkit;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Platform.Storage;
using Avalonia.Threading;

namespace Alpaxis.Forge.Desktop;

public sealed class DesktopHost(Window window, ForgeSurface surface) : IForgeHost, IForgeMcpHost, IMotionHost
{
	public System.Threading.Tasks.Task PrepareMotionAsync(IProgress<string> progress) => MotionReader.PrepareAsync(progress);

	public async System.Threading.Tasks.Task<string?> PickMotionFileAsync()
	{
		var options = new Avalonia.Platform.Storage.FilePickerOpenOptions { AllowMultiple = false, FileTypeFilter = [new Avalonia.Platform.Storage.FilePickerFileType("Videos, animations, images and motion setups") { Patterns = ["*.motion", "*.rig", "*.apa", "*.gani", "*.mp4", "*.mov", "*.m4v", "*.webm", "*.mkv", "*.avi", "*.png", "*.gif", "*.jpg", "*.jpeg", "*.bmp"] }] };
		var files = await Used.StorageProvider.OpenFilePickerAsync(options).ConfigureAwait(true);
		return files.Count == 0 ? null : files[0].TryGetLocalPath();
	}

	public System.Threading.Tasks.Task<double> VideoLengthAsync(string path) => MotionReader.LengthAsync(path);

	public System.Threading.Tasks.Task<Alpaxis.Forge.Gani.PosePoint[]> FindPoseAsync(Alpaxis.Forge.Imaging.PixelImage image) => MotionReader.FindAsync(image);

	public System.Threading.Tasks.Task<System.Collections.Generic.IReadOnlyList<Alpaxis.Forge.Gani.PosePoint[]>> ReadMotionAsync(string path, double start, double length, int rate, System.Collections.Generic.IReadOnlyList<MotionPick> picks, IProgress<MotionPicture> progress) => MotionReader.ReadAsync(path, start, length, rate, picks, progress);

	public McpRegistry McpRegistry { get; } = new() { Guard = run => Dispatcher.UIThread.InvokeAsync(run) };

	private McpServer? _mcpServer;

	public McpServer McpServer => _mcpServer ??= new McpServer(new McpOptions
	{
		Version = typeof(DesktopHost).Assembly.GetName().Version?.ToString(3) ?? "1.0.0",
		Emit = McpRegistry.Emit,
		Log = Console.Error.WriteLine,
	});

	public bool DrawsTitleBar => true;

	public bool CanCheckForUpdates => Updater.Available;

	public string SettingsFolder => Alpaxis.Forge.Mcp.McpConfig.ConfigDir();

	public byte[]? ReadStore(string name)
	{
		var path = System.IO.Path.Combine(SettingsFolder, name);
		return System.IO.File.Exists(path) ? System.IO.File.ReadAllBytes(path) : null;
	}

	public bool WriteStore(string name, byte[]? content)
	{
		try
		{
			var path = System.IO.Path.Combine(SettingsFolder, name);
			if (content is null)
			{
				System.IO.File.Delete(path);
				return true;
			}
			System.IO.Directory.CreateDirectory(System.IO.Path.GetDirectoryName(path)!);
			System.IO.File.WriteAllBytes(path, content);
			return true;
		}
		catch (Exception failure) when (failure is System.IO.IOException or UnauthorizedAccessException)
		{
			return false;
		}
	}

	private Updater.Release? _release;

	public async System.Threading.Tasks.Task<UpdateOffer?> CheckForUpdateAsync()
	{
		_release = await Updater.LatestAsync().ConfigureAwait(true);
		return _release is null ? null : new UpdateOffer(_release.Version, _release.Notes);
	}

	public async System.Threading.Tasks.Task InstallUpdateAsync()
	{
		var release = _release ?? await Updater.LatestAsync().ConfigureAwait(true) ?? throw new InvalidOperationException("no update is available");
		await Updater.InstallAsync(release).ConfigureAwait(true);
		Close();
	}

	public System.Threading.Tasks.Task<string> RegisterFileAssociationsAsync() => System.Threading.Tasks.Task.Run(() => OperatingSystem.IsWindows()
		? FileAssociations.Register(Environment.ProcessPath ?? throw new InvalidOperationException("the program's path is not known"), Microsoft.Win32.Registry.CurrentUser)
		: throw new NotSupportedException("file associations are only supported on Windows"));

	public string CurrentFolder => Environment.CurrentDirectory;

	public bool CanChooseFolder => true;

	public async System.Threading.Tasks.Task<string?> PickFolderAsync(Action<string>? report = null)
	{
		var folders = await Used.StorageProvider.OpenFolderPickerAsync(new Avalonia.Platform.Storage.FolderPickerOpenOptions { AllowMultiple = false }).ConfigureAwait(true);
		return folders.Count == 0 ? null : folders[0].TryGetLocalPath();
	}

	public void OpenFolder(string path)
	{
		if (!System.IO.Directory.Exists(path))
			return;
		using var shown = System.Diagnostics.Process.Start(OperatingSystem.IsWindows() ? new System.Diagnostics.ProcessStartInfo(path) { UseShellExecute = true } : new System.Diagnostics.ProcessStartInfo(OperatingSystem.IsMacOS() ? "open" : "xdg-open") { ArgumentList = { path } });
	}

	public System.Threading.Tasks.Task OpenFileAsync(string path, System.Collections.Generic.IReadOnlyList<string> command) => System.Threading.Tasks.Task.Run(() =>
	{
		var start = command.Count > 0 ? new System.Diagnostics.ProcessStartInfo(command[0], System.Linq.Enumerable.Skip(command, 1)) { CreateNoWindow = true }
			: OperatingSystem.IsWindows() ? new System.Diagnostics.ProcessStartInfo(path) { UseShellExecute = true }
			: new System.Diagnostics.ProcessStartInfo(OperatingSystem.IsMacOS() ? "open" : "xdg-open") { ArgumentList = { path } };
		try
		{
			using var started = System.Diagnostics.Process.Start(start);
		}
		catch (System.ComponentModel.Win32Exception failure)
		{
			throw new System.IO.IOException(command.Count > 0 ? $"{command[0]} could not be started: {failure.Message}" : $"No program opens {System.IO.Path.GetExtension(path)} files here. Name one in Settings > Script > External editor.", failure);
		}
	});

	public System.Threading.Tasks.Task OpenLinkAsync(Uri address, System.Collections.Generic.IReadOnlyList<string> browsers) => System.Threading.Tasks.Task.Run(() =>
	{
		var system = OperatingSystem.IsWindows() ? new System.Diagnostics.ProcessStartInfo(address.AbsoluteUri) { UseShellExecute = true } : new System.Diagnostics.ProcessStartInfo(OperatingSystem.IsMacOS() ? "open" : "xdg-open", [address.AbsoluteUri]);
		System.ComponentModel.Win32Exception? last = null;
		foreach (var start in System.Linq.Enumerable.Append(System.Linq.Enumerable.Select(browsers, browser => new System.Diagnostics.ProcessStartInfo(browser, [address.AbsoluteUri]) { UseShellExecute = OperatingSystem.IsWindows() }), system))
		{
			try
			{
				using var started = System.Diagnostics.Process.Start(start);
				return;
			}
			catch (System.ComponentModel.Win32Exception failure)
			{
				last = failure;
			}
		}
		throw new System.IO.IOException("No browser could be started: " + last?.Message, last);
	});

	private GlobalHotkey? _hotkey;

	/// <summary>The state the window had before it was minimized or hidden.</summary>
	private WindowState _shown = window.WindowState;

	public bool HasGlobalHotkey => GlobalHotkey.IsSupported;

	public System.Threading.Tasks.Task<string> UseGlobalHotkeyAsync(string keys)
	{
		if (_hotkey is null && keys != "")
		{
			FollowWindow();
			_hotkey = new GlobalHotkey(() => Dispatcher.UIThread.Post(() => ShowOrHide(false)()));
			window.Closed += (_, _) => _hotkey.End();
		}
		return _hotkey?.UseAsync(keys) ?? System.Threading.Tasks.Task.FromResult("");
	}

	private TrayMark? _tray;

	/// <summary>The picture of the program.</summary>
	public Alpaxis.Forge.Imaging.PixelImage? Picture { get; init; }

	public void ShowTray(TrayContent? content)
	{
		if (content is null || Picture is null || !(window.IsVisible || _hidden))
		{
			_tray?.End();
			_tray = null;
			if (_hidden)
				ShowWindow();
			return;
		}
		if (_tray is null)
		{
			FollowWindow();
			_tray = new TrayMark(Picture, () => ShowOrHide(true), ShowWindow);
		}
		_tray.Show(content);
	}

	/// <summary>When the window was in front last; a click beside the clock takes it from there before it is reported.</summary>
	private long _left = long.MinValue / 2;
	private bool _followed;

	/// <summary>Whether only the icon beside the clock shows that the program runs.</summary>
	private bool _hidden;

	private void FollowWindow()
	{
		if (_followed)
			return;
		_followed = true;
		window.PropertyChanged += (_, change) =>
		{
			if (change.Property == Window.WindowStateProperty && window.WindowState == WindowState.Minimized)
				_shown = change.GetOldValue<WindowState>();
		};
		window.Deactivated += (_, _) => _left = Environment.TickCount64;
	}

	/// <summary>What a click on the icon beside the clock or the keys do now: hide the program when one of its windows is in front, else bring it there.</summary>
	/// <param name="icon">Whether the icon was clicked, so that it is known to be there.</param>
	private Action ShowOrHide(bool icon) => !_hidden && (_sides.Exists(side => side.IsActive) || (window.WindowState != WindowState.Minimized && (window.IsActive || Environment.TickCount64 - _left < 400))) ? () => HideWindow(icon) : ShowWindow;

	/// <summary>Takes the window off the screen and the task bar; it is only minimized when there may be no icon to bring it back.</summary>
	private void HideWindow(bool icon)
	{
		if (_tray is null || !(icon || OperatingSystem.IsWindows() || OperatingSystem.IsMacOS()))
		{
			window.WindowState = WindowState.Minimized;
			return;
		}
		(_hidden, _shown) = (true, window.WindowState == WindowState.Minimized ? _shown : window.WindowState);
		foreach (var side in _sides.ToList())
			side.Hide();
		window.Hide();
	}

	public bool HasTray => Picture is not null;

	public void HideToTray(bool icon = false) => Dispatcher.UIThread.Post(() => HideWindow(icon));

	public void ShowWindow()
	{
		if (_hidden)
		{
			_hidden = false;
			window.Show();
			window.WindowState = _shown;
			foreach (var side in _sides.ToList())
				side.ShowAgain();
		}
		else if (window.WindowState == WindowState.Minimized)
		{
			window.WindowState = _shown;
		}
		window.Activate();
	}

	/// <summary>Takes the icon beside the clock away once the window is closed.</summary>
	public void EndTray()
	{
		_hidden = false;
		ShowTray(null);
	}

	public async System.Threading.Tasks.Task<PickedFile?> SaveFileAsync(string suggestedName, Func<string, System.Threading.Tasks.Task<byte[]?>> content)
	{
		var file = await Used.StorageProvider.SaveFilePickerAsync(new Avalonia.Platform.Storage.FilePickerSaveOptions
		{
			SuggestedFileName = suggestedName,
			DefaultExtension = System.IO.Path.GetExtension(suggestedName).TrimStart('.'),
			FileTypeChoices = Alpaxis.Forge.Formats.FileTypes.SaveChoices(suggestedName) is { Count: > 0 } choices ? [.. System.Linq.Enumerable.Select(choices, choice => new Avalonia.Platform.Storage.FilePickerFileType(choice.Label) { Patterns = ["*" + choice.Extension] })] : null,
		}).ConfigureAwait(true);
		if (file is null)
			return null;
		if (await content(file.Name).ConfigureAwait(true) is not { } data)
			return null;
		await using (var stream = await file.OpenWriteAsync().ConfigureAwait(true))
		{
			stream.SetLength(0);
			await stream.WriteAsync(data).ConfigureAwait(true);
		}
		return new PickedFile(file.Name, file.TryGetLocalPath() ?? "", data);
	}

	public async System.Threading.Tasks.Task<IReadOnlyList<PickedFile>> PickFilesAsync()
	{
		var files = await Used.StorageProvider.OpenFilePickerAsync(new Avalonia.Platform.Storage.FilePickerOpenOptions { AllowMultiple = true }).ConfigureAwait(true);
		var picked = new List<PickedFile>();
		foreach (var file in files)
		{
			await using var stream = await file.OpenReadAsync().ConfigureAwait(true);
			using var memory = new System.IO.MemoryStream();
			await stream.CopyToAsync(memory).ConfigureAwait(true);
			picked.Add(new PickedFile(file.Name, file.TryGetLocalPath() ?? "", memory.ToArray()));
		}
		return picked;
	}

	public async System.Threading.Tasks.Task<PickedFile?> PickFileAsync(params string[] extensions)
	{
		var options = new Avalonia.Platform.Storage.FilePickerOpenOptions { AllowMultiple = false, FileTypeFilter = [new Avalonia.Platform.Storage.FilePickerFileType("Files") { Patterns = [.. System.Linq.Enumerable.Select(extensions, extension => "*" + extension)] }] };
		var files = await Used.StorageProvider.OpenFilePickerAsync(options).ConfigureAwait(true);
		if (files.Count == 0)
			return null;
		await using var stream = await files[0].OpenReadAsync().ConfigureAwait(true);
		using var memory = new System.IO.MemoryStream();
		await stream.CopyToAsync(memory).ConfigureAwait(true);
		return new PickedFile(files[0].Name, files[0].TryGetLocalPath() ?? "", memory.ToArray());
	}

	public void SetTitle(string title) => window.Title = title;

	public void Minimize() => Dispatcher.UIThread.Post(() => window.WindowState = WindowState.Minimized);

	public void ToggleMaximize() => Dispatcher.UIThread.Post(() => window.WindowState = window.WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized);

	public void Close() => Dispatcher.UIThread.Post(window.Close);

	public bool CanResize => window.WindowState == WindowState.Normal;

	public void PlaceWindow(RectI place) => Dispatcher.UIThread.Post(() => WindowPlace.Set(window, place));

	public PointI PointerOnScreen(PointI local) => WindowPlace.Pointer(Place + local);

	private (double Width, double Height, WindowState State) _full = (1280, 800, WindowState.Normal);

	public void FitWindow(bool small, int width, int height) => Dispatcher.UIThread.Post(() =>
	{
		var state = window.WindowState;
		window.WindowState = WindowState.Normal;
		Dispatcher.UIThread.Post(() =>
		{
			var scale = window.RenderScaling;
			if (small)
				_full = (window.Width, window.Height, state);
			(window.MinWidth, window.MinHeight) = small ? (ForgeEditor.MinCompactWidth, ForgeEditor.MinCompactHeight) : (900, 600);
			(window.Width, window.Height) = !small ? (_full.Width, _full.Height) : width > 0 && height > 0 ? (width / scale, height / scale) : (760, 500);
			if (window.Screens.ScreenFromWindow(window)?.WorkingArea is { } area)
				window.Position = new PixelPoint(Math.Max(area.X, Math.Min(window.Position.X, area.Right - (int)(window.Width * scale))), Math.Max(area.Y, Math.Min(window.Position.Y, area.Bottom - (int)(window.Height * scale))));
			if (!small)
				window.WindowState = _full.State;
		}, DispatcherPriority.Background);
	});

	public void BeginMove() => Dispatcher.UIThread.Post(() => window.BeginMoveDrag(surface.LastPointerPressed!), DispatcherPriority.Input);

	private readonly List<SideWindow> _sides = [];
	private readonly DragWindow _dragged = new();

	/// <summary>The window that is used now, which the dialogs of the system belong to.</summary>
	private Window Used => _sides.Find(side => side.IsActive)?.Window ?? window;

	public bool CanOpenWindows => true;

	public PointI Place => new(window.Position.X, window.Position.Y);

	public IForgeWindow OpenWindow(WindowContent content)
	{
		SideWindow? side = null;
		side = new SideWindow(content with { Closed = () =>
		{
			_sides.Remove(side!);
			content.Closed();
		} }, window);
		_sides.Add(side);
		return side;
	}

	public void ShowDragged(IForgeScreen? screen, PointI place, PointI size) => _dragged.Show(screen, place, size);

	/// <summary>Closes the windows beside the main one.</summary>
	public void EndWindows()
	{
		_dragged.Show(null, default, default);
		foreach (var side in _sides.ToList())
			side.End();
	}

	public void RequestFrame() => Dispatcher.UIThread.Post(() =>
	{
		surface.RequestFrame();
		foreach (var side in _sides)
			side.RequestFrame();
	});

	public void PlaySound(byte[] wav, double rate)
	{
		if (OperatingSystem.IsWindows())
		{
			WaveOutput.Play(wav, rate);
			return;
		}
		try
		{
			var file = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "forge-" + Guid.NewGuid().ToString("N") + ".wav");
			System.IO.File.WriteAllBytes(file, wav);
			string[][] players = OperatingSystem.IsMacOS()
				? [["afplay", file]]
				: [["paplay", file], ["aplay", "-q", file], ["ffplay", "-nodisp", "-autoexit", "-loglevel", "quiet", file]];
			foreach (var command in players)
			{
				var start = new System.Diagnostics.ProcessStartInfo(command[0]) { UseShellExecute = false, CreateNoWindow = true };
				foreach (var argument in command[1..])
					start.ArgumentList.Add(argument);
				try
				{
					var process = System.Diagnostics.Process.Start(start);
					if (process is null)
						continue;
					_ = process.WaitForExitAsync().ContinueWith(_ => System.IO.File.Delete(file), System.Threading.Tasks.TaskScheduler.Default);
					return;
				}
				catch (System.ComponentModel.Win32Exception)
				{
				}
			}
			System.IO.File.Delete(file);
		}
		catch (System.IO.IOException)
		{
		}
	}

	private static readonly System.Net.Http.HttpClient Web = new() { Timeout = TimeSpan.FromSeconds(20) };

	public async System.Threading.Tasks.Task<byte[]> FetchAsync(string url)
	{
		try
		{
			using var response = await Web.GetAsync(url, System.Net.Http.HttpCompletionOption.ResponseHeadersRead).ConfigureAwait(false);
			if (response.StatusCode != System.Net.HttpStatusCode.OK)
				throw new InvalidOperationException(url + ": HTTP " + (int)response.StatusCode);
			await using var body = await response.Content.ReadAsStreamAsync().ConfigureAwait(false);
			using var buffer = new System.IO.MemoryStream();
			var chunk = new byte[81920];
			int read;
			while (buffer.Length < (32 << 20) && (read = await body.ReadAsync(chunk.AsMemory(0, (int)Math.Min(chunk.Length, (32 << 20) - buffer.Length))).ConfigureAwait(false)) > 0)
				buffer.Write(chunk, 0, read);
			return buffer.ToArray();
		}
		catch (Exception failure) when (failure is System.Net.Http.HttpRequestException or System.Threading.Tasks.TaskCanceledException)
		{
			throw new InvalidOperationException(failure.Message, failure);
		}
	}

	public async System.Threading.Tasks.Task<byte[]> EncodeVideoAsync(string format, System.Collections.Generic.IReadOnlyList<byte[]> frames, int frameRate, System.Collections.Generic.IReadOnlyList<VideoSound> sounds)
	{
		var folder = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "forge-video-" + Guid.NewGuid().ToString("N"));
		System.IO.Directory.CreateDirectory(folder);
		try
		{
			var program = await DesktopTools.FfmpegAsync().ConfigureAwait(false);
			var start = new System.Diagnostics.ProcessStartInfo(program) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true };
			void Add(params string[] arguments)
			{
				foreach (var argument in arguments)
					start.ArgumentList.Add(argument);
			}
			Add("-y", "-loglevel", "error", "-f", "image2pipe", "-framerate", frameRate.ToString(System.Globalization.CultureInfo.InvariantCulture), "-i", "pipe:0");
			var filter = "";
			var mix = "";
			for (var i = 0; i < sounds.Count; i++)
			{
				var path = System.IO.Path.Combine(folder, "sound" + i + sounds[i].Extension);
				await System.IO.File.WriteAllBytesAsync(path, sounds[i].Data).ConfigureAwait(false);
				Add("-i", path);
				filter += "[" + (i + 1) + ":a]adelay=" + sounds[i].StartMilliseconds + ":all=1[a" + i + "];";
				mix += "[a" + i + "]";
			}
			if (sounds.Count > 0)
				Add("-filter_complex", filter + mix + "amix=inputs=" + sounds.Count + ":normalize=0[a]", "-map", "0:v", "-map", "[a]", "-c:a", "aac");
			Add("-vf", "pad=ceil(iw/2)*2:ceil(ih/2)*2");
			if (format == "mp4")
				Add([.. DesktopTools.Mp4Encoder(program), "-pix_fmt", "yuv420p", "-movflags", "frag_keyframe+empty_moov", "-f", "mp4", "pipe:1"]);
			else
				Add("-c:v", "libvpx-vp9", "-pix_fmt", "yuva420p", "-f", "webm", "pipe:1");
			System.Diagnostics.Process process;
			try
			{
				process = System.Diagnostics.Process.Start(start) ?? throw new InvalidOperationException("ffmpeg did not start");
			}
			catch (System.ComponentModel.Win32Exception failure)
			{
				throw new InvalidOperationException("ffmpeg did not start: " + failure.Message, failure);
			}
			using (process)
			{
				var output = new System.IO.MemoryStream();
				var copy = process.StandardOutput.BaseStream.CopyToAsync(output);
				var problems = process.StandardError.ReadToEndAsync();
				try
				{
					foreach (var frame in frames)
						await process.StandardInput.BaseStream.WriteAsync(frame).ConfigureAwait(false);
					process.StandardInput.Close();
				}
				catch (System.IO.IOException)
				{
				}
				await copy.ConfigureAwait(false);
				await process.WaitForExitAsync().ConfigureAwait(false);
				if (process.ExitCode != 0)
				{
					var text = (await problems.ConfigureAwait(false)).Trim();
					throw new InvalidOperationException("ffmpeg: " + (text == "" ? "exit code " + process.ExitCode : text));
				}
				return output.ToArray();
			}
		}
		finally
		{
			System.IO.Directory.Delete(folder, true);
		}
	}
}
