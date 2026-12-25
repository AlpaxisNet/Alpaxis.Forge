using System;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace Alpaxis.Forge.Remote;

/// <summary>Writes the lines of a chat to files, one after the other and away from the interface.</summary>
/// <param name="report">Gets the reason once when a file cannot be written.</param>
internal sealed class ChatLog(Action<string> report)
{
	private readonly Lock _gate = new();
	private Task _last = Task.CompletedTask;
	private string _failed = "";

	/// <summary>Ends once all lines so far are written.</summary>
	public Task Written
	{
		get
		{
			lock (_gate)
				return _last;
		}
	}

	/// <summary>Adds a line.</summary>
	/// <param name="path">The file.</param>
	/// <param name="line">The line.</param>
	public Task Append(string path, string line)
	{
		lock (_gate)
			return _last = _last.ContinueWith(_ => Write(path, line), CancellationToken.None, TaskContinuationOptions.None, TaskScheduler.Default);
	}

	private void Write(string path, string line)
	{
		try
		{
			Directory.CreateDirectory(Path.GetDirectoryName(path)!);
			using var stream = new FileStream(path, FileMode.Append, FileAccess.Write, FileShare.ReadWrite);
			stream.Write(Encoding.UTF8.GetBytes(line + "\n"));
			_failed = "";
		}
		catch (Exception failure) when (failure is IOException or UnauthorizedAccessException or NotSupportedException or ArgumentException)
		{
			if (_failed != path)
				report("The chat cannot be logged: " + failure.Message);
			_failed = path;
		}
	}
}
