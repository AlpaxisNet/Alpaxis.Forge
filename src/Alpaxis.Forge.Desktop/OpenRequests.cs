using System;
using System.IO;
using System.IO.Pipes;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace Alpaxis.Forge.Desktop;

/// <summary>Hands files the system wants opened to the studio that runs already.</summary>
internal static class OpenRequests
{
	private const string Name = "AlpaxisForge.Open";
	private static NamedPipeServerStream? claimed;

	/// <summary>The files among the arguments of the program.</summary>
	public static string[] FilesIn(string[] args) => [.. args.Where(File.Exists).Select(Path.GetFullPath)];

	/// <summary>Makes this studio the one other starts hand their files to; false when another one is it.</summary>
	public static bool TryClaim(string pipeName = Name)
	{
		try
		{
			claimed = Open(pipeName);
			return true;
		}
		catch (Exception failure) when (failure is IOException or UnauthorizedAccessException)
		{
			return false;
		}
	}

	private static NamedPipeServerStream Open(string pipeName) => new(pipeName, PipeDirection.In, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly, 65536, 0);

	/// <summary>Hands files to the studio that claimed them; false when it does not answer.</summary>
	public static bool TryHandOver(string[] files, string pipeName = Name)
	{
		try
		{
			using var pipe = new NamedPipeClientStream(".", pipeName, PipeDirection.Out, PipeOptions.CurrentUserOnly);
			pipe.Connect(5000);
			if (OperatingSystem.IsWindows())
				AllowSetForegroundWindow(-1);
			pipe.Write(Encoding.UTF8.GetBytes(string.Join('\n', files)));
			if (OperatingSystem.IsWindows())
				pipe.WaitForPipeDrain();
			return true;
		}
		catch (Exception failure) when (failure is TimeoutException or IOException or UnauthorizedAccessException)
		{
			return false;
		}
	}

	/// <summary>Waits for files other starts of the program hand over; while another studio does that already it only waits to take its place.</summary>
	public static async Task ListenAsync(Action<string[]> open, CancellationToken cancel, string pipeName = Name)
	{
		while (!cancel.IsCancellationRequested)
		{
			NamedPipeServerStream pipe;
			try
			{
				pipe = Interlocked.Exchange(ref claimed, null) ?? Open(pipeName);
			}
			catch (Exception failure) when (failure is IOException or UnauthorizedAccessException)
			{
				await Task.Delay(5000, cancel).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
				continue;
			}
			await using (pipe.ConfigureAwait(false))
			{
				try
				{
					await pipe.WaitForConnectionAsync(cancel).ConfigureAwait(false);
					using var reader = new StreamReader(pipe, Encoding.UTF8);
					var files = FilesIn((await reader.ReadToEndAsync(cancel).ConfigureAwait(false)).Split('\n'));
					if (files.Length > 0)
						open(files);
				}
				catch (Exception failure) when (failure is IOException or OperationCanceledException)
				{
				}
			}
		}
	}

	[DllImport("user32.dll")]
	private static extern bool AllowSetForegroundWindow(int process);
}
