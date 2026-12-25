using System;
using System.Diagnostics;
using System.IO;
using Microsoft.VisualBasic.FileIO;

namespace Alpaxis.Forge.Desktop;

/// <summary>Puts files and folders where the system keeps deleted ones.</summary>
public static class RecycleBin
{
	/// <summary>Puts a file or folder into the recycle bin.</summary>
	/// <param name="path">The full path.</param>
	public static void Put(string path)
	{
		if (OperatingSystem.IsWindows())
			PutWindows(path);
		else if (OperatingSystem.IsMacOS())
			PutMac(path);
		else
			PutLinux(path);
	}

	private static void PutWindows(string path)
	{
		try
		{
			if (Directory.Exists(path))
				FileSystem.DeleteDirectory(path, UIOption.OnlyErrorDialogs, RecycleOption.SendToRecycleBin, UICancelOption.ThrowException);
			else
				FileSystem.DeleteFile(path, UIOption.OnlyErrorDialogs, RecycleOption.SendToRecycleBin, UICancelOption.ThrowException);
		}
		catch (OperationCanceledException)
		{
			throw new IOException(Path.GetFileName(path) + " was not deleted.");
		}
	}

	private static void PutMac(string path)
	{
		var (bin, name, ending) = (Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".Trash"), Path.GetFileNameWithoutExtension(path), Path.GetExtension(path));
		var target = Path.Combine(bin, name + ending);
		for (var number = 2; File.Exists(target) || Directory.Exists(target); number++)
			target = Path.Combine(bin, name + " " + number.ToString(System.Globalization.CultureInfo.InvariantCulture) + ending);
		Directory.Move(path, target);
	}

	private static void PutLinux(string path)
	{
		try
		{
			using var run = Process.Start(new ProcessStartInfo("gio") { ArgumentList = { "trash", "--", path }, RedirectStandardError = true });
			var reason = run!.StandardError.ReadToEnd().Trim();
			run.WaitForExit();
			if (run.ExitCode != 0)
				throw new IOException(reason != "" ? reason : Path.GetFileName(path) + " could not be put into the trash.");
		}
		catch (System.ComponentModel.Win32Exception)
		{
			throw new IOException("Deleting needs the program gio, which is not installed.");
		}
	}
}
