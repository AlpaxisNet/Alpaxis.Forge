using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Threading.Channels;
using System.Threading.Tasks;

namespace Alpaxis.Forge.Remote;

/// <summary>The program of an extension while it runs: lines go to it and come from it, and nobody waits for it.</summary>
internal sealed class ExtensionProcess
{
	private const int MostWaiting = 256;
	private const int LongestLine = 1024 * 1024;
	private static readonly TimeSpan LastWords = TimeSpan.FromSeconds(1);
	private static readonly TimeSpan KillTime = TimeSpan.FromSeconds(5);
	private static readonly UTF8Encoding Utf8 = new(false);
	private readonly Process _process;
	private readonly Channel<string> _waiting = Channel.CreateBounded<string>(new BoundedChannelOptions(MostWaiting) { SingleReader = true });
	private readonly Task _ended;

	/// <summary>Starts a program. Throws <see cref="IOException"/> when that fails.</summary>
	/// <param name="folder">The folder it runs in.</param>
	/// <param name="command">The program and what it gets.</param>
	/// <param name="read">Gets each line the program writes, on any thread.</param>
	/// <param name="ended">Called once after the program ended and its lines were read, with its exit code, on any thread.</param>
	public ExtensionProcess(string folder, IReadOnlyList<string> command, Action<string> read, Action<int> ended)
	{
		var start = new ProcessStartInfo(command[0]) { WorkingDirectory = folder, UseShellExecute = false, CreateNoWindow = true, RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true, StandardInputEncoding = Utf8 };
		for (var index = 1; index < command.Count; index++)
			start.ArgumentList.Add(command[index]);
		try
		{
			_process = Process.Start(start) ?? throw new IOException("It did not start.");
		}
		catch (Exception failure) when (failure is Win32Exception or InvalidOperationException or PlatformNotSupportedException or ArgumentException)
		{
			throw new IOException("It could not be started: " + failure.Message, failure);
		}
		var lines = Task.WhenAll(ReadAsync(_process.StandardOutput.BaseStream, read), ReadAsync(_process.StandardError.BaseStream, read));
		_ = WriteAsync(_process.StandardInput.BaseStream);
		_ended = WatchAsync(lines, ended);
	}

	/// <summary>Sends a line; false when the program ended or does not read what it gets.</summary>
	/// <param name="line">The line.</param>
	public bool Send(string line) => _waiting.Writer.TryWrite(line);

	/// <summary>Asks the program to end, and ends it when it takes too long.</summary>
	/// <param name="last">The lines that ask it.</param>
	/// <param name="patience">How long it may take.</param>
	public async Task StopAsync(IEnumerable<string> last, TimeSpan patience)
	{
		foreach (var line in last)
			_waiting.Writer.TryWrite(line);
		_waiting.Writer.TryComplete();
		await Task.WhenAny(_ended, Task.Delay(patience)).ConfigureAwait(false);
		if (_ended.IsCompleted)
			return;
		Kill();
		await Task.WhenAny(_ended, Task.Delay(KillTime)).ConfigureAwait(false);
	}

	private void Kill()
	{
		try
		{
			_process.Kill(true);
		}
		catch (Exception failure) when (failure is InvalidOperationException or Win32Exception or NotSupportedException or AggregateException)
		{
		}
	}

	private async Task WatchAsync(Task lines, Action<int> ended)
	{
		await _process.WaitForExitAsync().ConfigureAwait(false);
		_waiting.Writer.TryComplete();
		await Task.WhenAny(lines, Task.Delay(LastWords)).ConfigureAwait(false);
		var code = _process.ExitCode;
		_process.Dispose();
		ended(code);
	}

	private async Task WriteAsync(Stream stream)
	{
		try
		{
			await foreach (var line in _waiting.Reader.ReadAllAsync().ConfigureAwait(false))
			{
				await stream.WriteAsync(Utf8.GetBytes(line + "\n")).ConfigureAwait(false);
				await stream.FlushAsync().ConfigureAwait(false);
			}
			await stream.DisposeAsync().ConfigureAwait(false);
		}
		catch (Exception failure) when (failure is IOException or ObjectDisposedException or InvalidOperationException)
		{
			_waiting.Writer.TryComplete();
			Kill();
		}
	}

	private static async Task ReadAsync(Stream stream, Action<string> read)
	{
		using var reader = new StreamReader(stream, Utf8, false);
		var (part, line) = (new char[8192], new StringBuilder());
		try
		{
			while (await reader.ReadAsync(part.AsMemory()).ConfigureAwait(false) is > 0 and var count)
			{
				var at = 0;
				while (at < count)
				{
					var end = Array.IndexOf(part, '\n', at, count - at);
					var stop = end < 0 ? count : end;
					line.Append(part, at, Math.Min(stop - at, LongestLine - line.Length));
					at = stop + 1;
					if (end < 0)
						break;
					read(line.ToString().Trim());
					line.Clear();
				}
			}
		}
		catch (Exception failure) when (failure is IOException or ObjectDisposedException or InvalidOperationException)
		{
		}
		if (line.Length > 0)
			read(line.ToString().Trim());
	}
}
