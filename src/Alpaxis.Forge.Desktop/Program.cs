using System;
using Alpaxis.Forge.Assets;
using Alpaxis.Forge.Data;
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

internal static class Program
{
	[STAThread]
	public static void Main(string[] args) => AppBuilder.Configure<DesktopApp>().UsePlatformDetect().UseForgeFonts().StartWithClassicDesktopLifetime(args);
}

internal sealed class DesktopApp : ForgeApplication
{
	public override void OnFrameworkInitializationCompleted()
	{
		if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
		{
			var surface = new ForgeSurface();
			var window = new Window { Title = "Alpaxis Forge", Width = 1280, Height = 800, MinWidth = 900, MinHeight = 600, Content = surface, WindowDecorations = WindowDecorations.None };
			var host = new DesktopHost(window, surface);
			var catalog = new AssetCatalog(new EmbeddedAssets());
			var editor = new ForgeEditor(host, new FileSystemStorage(), catalog);
			surface.Screen = editor;
			desktop.MainWindow = window;
		}
		base.OnFrameworkInitializationCompleted();
	}
}

internal sealed class DesktopHost(Window window, ForgeSurface surface) : IForgeHost
{
	public bool DrawsTitleBar => true;

	public bool CanCheckForUpdates => false;

	public string SettingsFolder => System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "AlpaxisForge");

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
			System.IO.Directory.CreateDirectory(SettingsFolder);
			System.IO.File.WriteAllBytes(path, content);
			return true;
		}
		catch (Exception failure) when (failure is System.IO.IOException or UnauthorizedAccessException)
		{
			return false;
		}
	}

	public string CurrentFolder => Environment.CurrentDirectory;

	public async System.Threading.Tasks.Task<string?> PickFolderAsync()
	{
		var folders = await window.StorageProvider.OpenFolderPickerAsync(new Avalonia.Platform.Storage.FolderPickerOpenOptions { AllowMultiple = false }).ConfigureAwait(true);
		return folders.Count == 0 ? null : folders[0].TryGetLocalPath();
	}

	public async System.Threading.Tasks.Task<PickedFile?> SaveFileAsync(string suggestedName, byte[] content)
	{
		var file = await window.StorageProvider.SaveFilePickerAsync(new Avalonia.Platform.Storage.FilePickerSaveOptions { SuggestedFileName = suggestedName }).ConfigureAwait(true);
		if (file is null)
			return null;
		await using (var stream = await file.OpenWriteAsync().ConfigureAwait(true))
		{
			stream.SetLength(0);
			await stream.WriteAsync(content).ConfigureAwait(true);
		}
		return new PickedFile(file.Name, file.TryGetLocalPath() ?? "", content);
	}

	public async System.Threading.Tasks.Task<PickedFile?> PickFileAsync(params string[] extensions)
	{
		var options = new Avalonia.Platform.Storage.FilePickerOpenOptions { AllowMultiple = false, FileTypeFilter = [new Avalonia.Platform.Storage.FilePickerFileType("Files") { Patterns = [.. System.Linq.Enumerable.Select(extensions, extension => "*" + extension)] }] };
		var files = await window.StorageProvider.OpenFilePickerAsync(options).ConfigureAwait(true);
		if (files.Count == 0)
			return null;
		await using var stream = await files[0].OpenReadAsync().ConfigureAwait(true);
		using var memory = new System.IO.MemoryStream();
		await stream.CopyToAsync(memory).ConfigureAwait(true);
		return new PickedFile(files[0].Name, files[0].TryGetLocalPath() ?? "", memory.ToArray());
	}

	public void SetTitle(string title) => window.Title = title;

	public void Minimize() => window.WindowState = WindowState.Minimized;

	public void ToggleMaximize() => window.WindowState = window.WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;

	public void Close() => window.Close();

	public void BeginMove() => window.BeginMoveDrag(surface.LastPointerPressed!);

	public void RequestFrame() => Dispatcher.UIThread.Post(surface.RequestFrame);

	public void PlaySound(byte[] wav, double rate)
	{
		try
		{
			var file = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "forge-" + Guid.NewGuid().ToString("N") + ".wav");
			System.IO.File.WriteAllBytes(file, wav);
			string[][] players = OperatingSystem.IsMacOS()
				? [["afplay", file]]
				: OperatingSystem.IsWindows()
					? [["powershell", "-NoProfile", "-Command", "(New-Object Media.SoundPlayer '" + file + "').PlaySync()"]]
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

	public async System.Threading.Tasks.Task<byte[]> EncodeVideoAsync(string format, System.Collections.Generic.IReadOnlyList<byte[]> frames, int frameRate, System.Collections.Generic.IReadOnlyList<VideoSound> sounds)
	{
		var folder = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "forge-video-" + Guid.NewGuid().ToString("N"));
		System.IO.Directory.CreateDirectory(folder);
		try
		{
			var start = new System.Diagnostics.ProcessStartInfo("ffmpeg") { UseShellExecute = false, CreateNoWindow = true, RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true };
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
				Add("-c:v", "libx264", "-pix_fmt", "yuv420p", "-movflags", "frag_keyframe+empty_moov", "-f", "mp4", "pipe:1");
			else
				Add("-c:v", "libvpx-vp9", "-pix_fmt", "yuva420p", "-f", "webm", "pipe:1");
			System.Diagnostics.Process process;
			try
			{
				process = System.Diagnostics.Process.Start(start) ?? throw new InvalidOperationException("video export requires ffmpeg on PATH");
			}
			catch (System.ComponentModel.Win32Exception)
			{
				throw new InvalidOperationException("video export requires ffmpeg on PATH");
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
