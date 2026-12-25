using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Alpaxis.Forge.Remote.Tools;
using Alpaxis.Forge.Text;

namespace Alpaxis.Forge.Remote;

/// <summary>A script or text of a server that is edited in another program: it is written to a file, and each save of that file is handed over.</summary>
public sealed class ExternalFile : IDisposable
{
	private const int Tries = 40;
	private const string BatchSigns = "&|<>^%!\"";
	private static readonly TimeSpan Rest = TimeSpan.FromMilliseconds(250);
	private readonly SynchronizationContext? _context = SynchronizationContext.Current;
	private readonly Func<string, Task<bool>> _saved;
	private readonly Action<string> _report;
	private FileSystemWatcher? _watcher;
	private string? _known;
	private int _turn;
	private bool _saving;
	private bool _closed;

	private ExternalFile(string path, string known, Func<string, Task<bool>> saved, Action<string> report) => (Path, _known, _saved, _report) = (path, known, saved, report);

	/// <summary>The file.</summary>
	public string Path { get; }

	/// <summary>Whether texts of a kind are opened in the other program by themselves.</summary>
	/// <param name="scope">The option: "off", "scripts" or "text" for scripts and server texts.</param>
	/// <param name="script">Whether the text is a script.</param>
	public static bool Covers(string scope, bool script) => scope == "text" || (script && scope == "scripts");

	/// <summary>Where the file of a text is; a name that has to be changed for the file system gets a part of its own, so that two texts never share a file.</summary>
	/// <param name="folder">The folder for all servers.</param>
	/// <param name="server">The server.</param>
	/// <param name="category">What the text is, such as "weapons".</param>
	/// <param name="name">Its name.</param>
	public static string PathFor(string folder, string server, string category, string name)
	{
		var safe = SafePart(name);
		if (safe != name)
		{
			var own = "-" + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(name)), 0, 4).ToLowerInvariant();
			var extension = System.IO.Path.GetExtension(safe);
			safe = extension.Length > 0 && extension.Length < safe.Length ? safe[..^extension.Length] + own + extension : safe + own;
		}
		var path = System.IO.Path.Combine(folder, SafePart(server), SafePart(category), safe);
		return System.IO.Path.GetFullPath(System.IO.Path.GetExtension(path).Length == 0 ? path + ".gs2" : path);
	}

	private static string SafePart(string value)
	{
		var safe = string.Concat(value.Select(sign => sign < ' ' || "<>:\"/\\|?*".Contains(sign, StringComparison.Ordinal) ? '_' : sign));
		return safe switch { "" => "untitled", "." => "_", ".." => "__", _ => safe };
	}

	/// <summary>The program and its arguments for a file.</summary>
	/// <param name="command">What the user named: a program, or a command line in which {file} stands for the file.</param>
	/// <param name="path">The file.</param>
	/// <returns>The program first; empty when the command is empty.</returns>
	public static IReadOnlyList<string> CommandLine(string command, string path)
	{
		ArgumentNullException.ThrowIfNull(command);
		var words = File.Exists(command.Trim()) ? [command.Trim()] : Split(command);
		if (words.Count == 0)
			return words;
		words[0] = Find(words[0]);
		if (!words.Skip(1).Any(word => word.Contains("{file}", StringComparison.Ordinal)))
			words.Add("{file}");
		for (var index = 1; index < words.Count; index++)
			words[index] = words[index].Replace("{file}", path, StringComparison.Ordinal);
		return IsBatch(words[0]) && path.AsSpan().ContainsAny(BatchSigns) ? throw new IOException($"{System.IO.Path.GetFileName(words[0])} cannot open a file with one of the signs {BatchSigns} in its name. Name the .exe of the program instead.") : words;
	}

	private static bool IsBatch(string program) => System.IO.Path.GetExtension(program).ToLowerInvariant() is ".cmd" or ".bat";

	/// <summary>Finds a program that is named without its folder and extension, as a command window would.</summary>
	private static string Find(string program)
	{
		if (!OperatingSystem.IsWindows() || program.AsSpan().ContainsAny('/', '\\') || System.IO.Path.GetExtension(program) != "")
			return program;
		var folders = (Environment.GetEnvironmentVariable("PATH") ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
		return folders.SelectMany(folder => new[] { ".exe", ".cmd", ".bat" }.Select(extension => System.IO.Path.Combine(folder.Trim('"'), program + extension))).FirstOrDefault(File.Exists) ?? program;
	}

	private static List<string> Split(string command)
	{
		var words = new List<string>();
		var word = new StringBuilder();
		var (inside, quote) = (false, '\0');
		for (var index = 0; index < command.Length; index++)
		{
			var sign = command[index];
			if (quote == '\0' && char.IsWhiteSpace(sign))
			{
				if (inside)
					words.Add(word.ToString());
				word.Clear();
				inside = false;
				continue;
			}
			inside = true;
			if (quote == '\0' && sign is '"' or '\'')
				quote = sign;
			else if (quote != '\0' && sign == quote)
				quote = '\0';
			else if (quote == '"' && sign == '\\' && index + 1 < command.Length && command[index + 1] is '"' or '\\')
				word.Append(command[++index]);
			else
				word.Append(sign);
		}
		if (inside)
			words.Add(word.ToString());
		return words;
	}

	/// <summary>Reads the text of a file.</summary>
	/// <param name="path">The file.</param>
	/// <returns>The text; null when there is no such file.</returns>
	public static async Task<string?> ReadAsync(string path) => File.Exists(path) ? Plain(await File.ReadAllBytesAsync(path).ConfigureAwait(false)) : null;

	private static string Plain(byte[] data) => ByteText.Decode(data.AsSpan().StartsWith(Encoding.UTF8.Preamble) ? data.AsSpan(3) : data).Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n');

	/// <summary>Where the text goes that a file held before it was replaced.</summary>
	/// <param name="path">The file.</param>
	public static string BeforeOf(string path) => System.IO.Path.ChangeExtension(path, ".before" + System.IO.Path.GetExtension(path));

	/// <summary>Makes the file hold a text and begins to watch it.</summary>
	/// <param name="path">The file.</param>
	/// <param name="text">The text; another one the file holds is kept beside it.</param>
	/// <param name="saved">Saves each text that is saved in the file; false when it could not, so that the same text is taken again.</param>
	/// <param name="report">Gets a line when a save was not taken.</param>
	public static async Task<ExternalFile> OpenAsync(string path, string text, Func<string, Task<bool>> saved, Action<string> report)
	{
		var file = new ExternalFile(path, text, saved, report);
		await Task.Run(async () =>
		{
			var there = await ReadAsync(path).ConfigureAwait(false);
			if (there == text)
				return;
			if (there is { Length: > 0 })
				File.Copy(path, BeforeOf(path), true);
			AtomicFile.WriteAllBytes(path, ByteText.Encode(text));
		}).ConfigureAwait(true);
		file.Watch();
		return file;
	}

	/// <summary>Puts a text into the file that was saved elsewhere, so that the other program shows it too.</summary>
	/// <param name="text">The text.</param>
	public async Task WriteAsync(string text)
	{
		if (_closed || text == _known)
			return;
		_known = text;
		_turn++;
		await Task.Run(() => AtomicFile.WriteAllBytes(Path, ByteText.Encode(text))).ConfigureAwait(true);
		_turn++;
	}

	private void Watch()
	{
		_watcher = new FileSystemWatcher(System.IO.Path.GetDirectoryName(Path)!, System.IO.Path.GetFileName(Path)) { NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.Size | NotifyFilters.FileName | NotifyFilters.CreationTime };
		_watcher.Changed += Changed;
		_watcher.Created += Changed;
		_watcher.Renamed += Changed;
		_watcher.EnableRaisingEvents = true;
	}

	private void Changed(object sender, FileSystemEventArgs change)
	{
		if (_context is { } context)
			context.Post(_ => _ = TakeAsync(), null);
		else
			_ = TakeAsync();
	}

	/// <summary>Hands over the text of the file once the other program has written all of it.</summary>
	private async Task TakeAsync()
	{
		var turn = ++_turn;
		for (var tries = 0; tries < Tries; tries++)
		{
			await Task.Delay(Rest).ConfigureAwait(true);
			var (text, whole) = _closed || turn != _turn ? (null, true) : await Task.Run(ReadWhole).ConfigureAwait(true);
			if (_closed || turn != _turn)
				return;
			if (!whole || _saving)
				continue;
			if (text is null || text == _known)
				return;
			if (text == "")
			{
				_report(System.IO.Path.GetFileName(Path) + " is empty now; that was not saved to the server.");
				return;
			}
			(_known, _saving) = (text, true);
			var kept = false;
			try
			{
				kept = await _saved(text).ConfigureAwait(true);
			}
			finally
			{
				_saving = false;
				if (!kept && _known == text)
					_known = null;
			}
			return;
		}
		_report(System.IO.Path.GetFileName(Path) + " could not be read; the last change was not saved to the server.");
	}

	private (string? Text, bool Whole) ReadWhole()
	{
		try
		{
			var before = new FileInfo(Path);
			if (!before.Exists)
				return (null, true);
			var (length, written) = (before.Length, before.LastWriteTimeUtc);
			var data = File.ReadAllBytes(Path);
			var after = new FileInfo(Path);
			return (Plain(data), after.Exists && data.Length == length && (after.Length, after.LastWriteTimeUtc) == (length, written));
		}
		catch (Exception failure) when (failure is IOException or UnauthorizedAccessException)
		{
			return (null, false);
		}
	}

	/// <summary>Ends the watch; the file stays.</summary>
	public void Dispose()
	{
		_closed = true;
		_watcher?.Dispose();
	}
}
