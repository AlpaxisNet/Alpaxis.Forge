using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Alpaxis.Forge.Remote.Tools;

namespace Alpaxis.Forge.Remote;

/// <summary>An installed extension and what it does now.</summary>
public sealed class Extension
{
	private readonly List<OutputLine> _lines = [];

	internal Extension(ExtensionPackage package) => Package = package;

	/// <summary>What it is.</summary>
	public ExtensionPackage Package { get; }

	/// <summary>Whether the user turned it on.</summary>
	public bool Enabled { get; internal set; }

	/// <summary>Whether its output has a tab.</summary>
	public bool InTab { get; internal set; }

	/// <summary>Whether its program runs or starts.</summary>
	public bool Runs => Run is not null;

	/// <summary>Why it does not run although it should; empty when nothing went wrong.</summary>
	public string Failure { get; internal set; } = "";

	/// <summary>The last lines it wrote.</summary>
	public IReadOnlyList<OutputLine> Lines => _lines;

	/// <summary>How many of them were not seen yet.</summary>
	public int Unread { get; set; }

	/// <summary>What it does now, for people.</summary>
	public string State => Package.Problem != "" ? Package.Problem : Package.IsLibrary ? "Runs inside Remote Control only" : Failure != "" ? Failure : Run is { Process: null } ? "Starting" : Runs ? "Running" : "Off";

	/// <summary>The run it is in; null when it does not run.</summary>
	internal ExtensionRun? Run { get; set; }

	/// <summary>Ends when the program of the last run is gone.</summary>
	internal Task Stopped { get; set; } = Task.CompletedTask;

	/// <summary>Removes the lines it wrote.</summary>
	public void Clear() => _lines.Clear();

	internal void Add(string text)
	{
		_lines.AddRange(text.Split('\n').Select(line => new OutputLine(DateTime.Now, OutputSource.Extension, line.TrimEnd('\r'))));
		if (_lines.Count > ExtensionHost.MostLines)
			_lines.RemoveRange(0, _lines.Count - ExtensionHost.MostLines);
		Unread++;
	}
}

/// <summary>One run of an extension, from its start to its end.</summary>
internal sealed class ExtensionRun
{
	/// <summary>Gives the program once it was started.</summary>
	public Task<ExtensionProcess> Started { get; set; } = null!;

	/// <summary>The program; null until it was started.</summary>
	public ExtensionProcess? Process { get; set; }

	/// <summary>Whether the script engine said that it is ready.</summary>
	public bool IsReady { get; set; }

	/// <summary>Whether the script engine was told what to run.</summary>
	public bool Told { get; set; }
}

/// <summary>Finds the installed extensions and runs those that are on. Everything is used and reported on one context.</summary>
/// <param name="roots">The folders with extensions; the user's own one is the last.</param>
/// <param name="stateFile">The file that keeps which extensions are on; Remote Control uses it too.</param>
/// <param name="context">The context.</param>
public sealed class ExtensionHost(IReadOnlyList<string> roots, string stateFile, SynchronizationContext context)
{
	internal const int MostLines = 2000;
	private static readonly TimeSpan Patience = TimeSpan.FromMilliseconds(750);
	private static readonly char[] Spaces = [' ', '\t'];
	private readonly ConcurrentQueue<(Extension Extension, ExtensionRun Run, string Line, int? Code)> _news = new();
	private List<Extension> _extensions = [];
	private Task _stops = Task.CompletedTask;
	private int _posted;
	private int _search;
	private bool _ended;

	/// <summary>Raised when something changed.</summary>
	public event Action? Changed;

	/// <summary>The extensions, sorted by name.</summary>
	public IReadOnlyList<Extension> Extensions => _extensions;

	/// <summary>The folder extensions of the user are put in.</summary>
	public string Folder => roots[^1];

	/// <summary>Whether an extension is in that folder, so that it can be removed.</summary>
	/// <param name="extension">The extension.</param>
	public bool CanRemove(Extension extension) => Path.GetDirectoryName(extension.Package.Folder) is { } parent && Path.GetFullPath(Folder).Equals(parent, OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal);

	/// <summary>Looks for the extensions and starts those that are on; those that run are started anew. Throws <see cref="IOException"/> when the state file cannot be read.</summary>
	public async Task SearchAsync()
	{
		var search = ++_search;
		IReadOnlyList<ExtensionPackage> packages;
		Dictionary<string, string[]> state;
		do
		{
			foreach (var old in _extensions)
				_ = StopAsync(old);
			await _stops.ConfigureAwait(true);
			(packages, state) = await Task.Run(() => (ExtensionPackage.Find(roots), ReadState())).ConfigureAwait(true);
			if (_ended || search != _search)
				return;
		}
		while (_extensions.Any(old => old.Runs));
		_extensions = [.. packages.Select(package => state.TryGetValue(package.Id, out var words)
			? new Extension(package) { Enabled = IsOn(words, 1), InTab = IsOn(words, 2) }
			: new Extension(package) { InTab = package.WantsTab })];
		foreach (var extension in _extensions.Where(extension => extension.Enabled))
			Start(extension);
		Changed?.Invoke();
	}

	/// <summary>Turns an extension on or off and keeps that.</summary>
	/// <param name="extension">The extension.</param>
	/// <param name="on">Whether it runs.</param>
	public void Enable(Extension extension, bool on)
	{
		(extension.Enabled, extension.Failure) = (on, "");
		if (on)
			Start(extension);
		else
			_ = StopAsync(extension);
		Changed?.Invoke();
		Keep(extension, false);
	}

	/// <summary>Gives the output of an extension a tab, or takes it away, and keeps that.</summary>
	/// <param name="extension">The extension.</param>
	/// <param name="on">Whether it has one.</param>
	public void ShowInTab(Extension extension, bool on)
	{
		extension.InTab = on;
		Changed?.Invoke();
		Keep(extension, false);
	}

	/// <summary>Tells an extension that one of its buttons was pressed. Throws <see cref="IOException"/> when it does not hear that.</summary>
	/// <param name="extension">The extension.</param>
	/// <param name="action">The button.</param>
	/// <param name="script">The script it was pressed in.</param>
	public void Press(Extension extension, ExtensionAction action, ExtensionScript script)
	{
		if (extension.Run?.Process is not { } process)
			throw new IOException(extension.Package.Name + (extension.Runs ? " is still starting." : " does not run" + (extension.Failure == "" ? "." : ": " + extension.Failure)));
		if (!process.Send(ExtensionMessages.Pressed(action, script)))
			throw new IOException(extension.Package.Name + " does not take what it is sent.");
	}

	/// <summary>Stops an extension and removes its folder.</summary>
	/// <param name="extension">The extension.</param>
	/// <param name="delete">Deletes a folder.</param>
	public async Task RemoveAsync(Extension extension, Func<string, Task> delete)
	{
		if (!CanRemove(extension))
			throw new IOException(extension.Package.Name + " was installed with the program.");
		extension.Enabled = false;
		Keep(extension, false);
		await StopAsync(extension).ConfigureAwait(true);
		Changed?.Invoke();
		if (new DirectoryInfo(extension.Package.Folder).LinkTarget is not null)
			Directory.Delete(extension.Package.Folder, false);
		else
			await delete(extension.Package.Folder).ConfigureAwait(true);
		_extensions = [.. _extensions.Where(known => known.Package.Folder != extension.Package.Folder)];
		Changed?.Invoke();
		Keep(extension, true);
	}

	/// <summary>Stops all of them for good.</summary>
	/// <returns>Ends when their programs are gone.</returns>
	public Task EndAsync()
	{
		_ended = true;
		foreach (var extension in _extensions)
			_ = StopAsync(extension);
		_extensions = [];
		return _stops;
	}

	private void Start(Extension extension)
	{
		var package = extension.Package;
		if (extension.Runs || _ended || package.Problem != "" || package.IsLibrary)
			return;
		var (run, before) = (new ExtensionRun(), extension.Stopped);
		run.Started = Task.Run(async () =>
		{
			await before.ConfigureAwait(false);
			return new ExtensionProcess(package.Folder, CommandOf(package), line => Hear(extension, run, line, null), code => Hear(extension, run, "", code));
		});
		(extension.Run, extension.Failure) = (run, "");
		_ = GreetAsync(extension, run);
	}

	private async Task GreetAsync(Extension extension, ExtensionRun run)
	{
		try
		{
			var process = await run.Started.ConfigureAwait(true);
			if (extension.Run != run)
				return;
			run.Process = process;
			if (!extension.Package.HasEngine)
				process.Send(ExtensionMessages.Start);
			TellEngine(extension.Package, run);
		}
		catch (Exception failure) when (failure is IOException or UnauthorizedAccessException)
		{
			if (extension.Run != run)
				return;
			(extension.Run, extension.Failure) = (null, failure.Message);
			extension.Add(failure.Message);
		}
		Changed?.Invoke();
	}

	private static void TellEngine(ExtensionPackage package, ExtensionRun run)
	{
		if (run is { IsReady: true, Told: false, Process: { } process })
			run.Told = process.Send(ExtensionMessages.StartEngine(package));
	}

	private Task StopAsync(Extension extension)
	{
		if (extension.Run is not { } run)
			return extension.Stopped;
		extension.Run = null;
		var last = ExtensionMessages.Stop(extension.Package);
		var stop = Task.Run(async () =>
		{
			try
			{
				await (await run.Started.ConfigureAwait(false)).StopAsync(last, Patience).ConfigureAwait(false);
			}
			catch (Exception failure) when (failure is IOException or UnauthorizedAccessException)
			{
			}
		});
		_stops = Task.WhenAll(_stops, stop);
		return extension.Stopped = stop;
	}

	/// <summary>Takes a line or the end of a program, on any thread; many lines at once are shown together.</summary>
	private void Hear(Extension extension, ExtensionRun run, string line, int? code)
	{
		_news.Enqueue((extension, run, line, code));
		while (_news.Count > 2 * MostLines && _news.TryPeek(out var first) && first.Code is null)
			_news.TryDequeue(out _);
		if (Interlocked.Exchange(ref _posted, 1) == 0)
			context.Post(_ => Take(), null);
	}

	private void Take()
	{
		Interlocked.Exchange(ref _posted, 0);
		var changed = false;
		while (_news.TryDequeue(out var news))
		{
			var (extension, run, line, code) = news;
			var package = extension.Package;
			run.IsReady |= package.HasEngine && ExtensionMessages.IsReady(line);
			TellEngine(package, run);
			if (code is { } exit && extension.Run == run)
			{
				extension.Run = null;
				extension.Add(extension.Failure = "It ended by itself" + (exit == 0 ? "" : " with code " + exit.ToString(CultureInfo.InvariantCulture)));
				changed = true;
			}
			if (ExtensionMessages.Shown(line) is not { Length: > 0 } text)
				continue;
			extension.Add(text);
			changed = true;
		}
		if (changed && !_ended)
			Changed?.Invoke();
	}

	private static List<string> CommandOf(ExtensionPackage package)
	{
		if (package.HasEngine)
		{
			var engine = Path.Combine(package.Folder, OperatingSystem.IsWindows() ? "GS2Engine.exe" : "GS2Engine");
			return package.Api != 1 ? throw new IOException("It needs another version of the script engine (" + package.Api.ToString(CultureInfo.InvariantCulture) + ").")
				: File.Exists(engine) ? [engine, "--extension-stdio"] : throw new IOException("There is no " + Path.GetFileName(engine) + " in its folder.");
		}
		if (package.FindsFiles)
			return [package.Runtime];
		if (!File.Exists(package.EntryPath) && !Directory.Exists(package.EntryPath))
			throw new IOException("There is no " + package.Entry + " in its folder.");
		return package.Runtime == "" ? [package.EntryPath] : [package.Runtime, package.EntryPath];
	}

	private static bool IsOn(string[] words, int at) => at < words.Length && words[at] != "0";

	private static string[] WordsOf(string line) => line.Split(Spaces, StringSplitOptions.RemoveEmptyEntries);

	private Dictionary<string, string[]> ReadState()
	{
		var state = new Dictionary<string, string[]>(StringComparer.Ordinal);
		if (File.Exists(stateFile))
			foreach (var words in File.ReadAllLines(stateFile).Select(WordsOf).Where(words => words.Length > 1))
				state[words[0]] = words;
		return state;
	}

	/// <summary>Writes the line of an extension; the lines of others and what else is in its own stay.</summary>
	private void Keep(Extension extension, bool gone)
	{
		var id = extension.Package.Id;
		List<string> lines = File.Exists(stateFile) ? [.. File.ReadAllLines(stateFile)] : [];
		var at = lines.FindLastIndex(line => WordsOf(line).FirstOrDefault() == id);
		var words = at < 0 ? [] : WordsOf(lines[at]);
		if (!gone && at < 0)
			lines.Add("");
		if (!gone)
			lines[at < 0 ? ^1 : at] = string.Join(' ', [id, extension.Enabled ? "1" : "0", extension.InTab ? "1" : "0", .. words.Skip(3)]);
		else if (at >= 0)
			lines.RemoveAt(at);
		AtomicFile.WriteAllText(stateFile, string.Concat(lines.Select(line => line + "\n")));
	}
}
