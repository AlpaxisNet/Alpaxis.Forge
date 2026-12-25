using System.Collections.Concurrent;
using System.Diagnostics;
using System.Text.Json;
using Alpaxis.Forge.Protocol.Session;
using Alpaxis.Forge.Protocol.Testing;
using Alpaxis.Forge.Remote.Tools;

namespace Alpaxis.Forge.Remote.Tests;

/// <summary>A folder beside the tests that is deleted at the end of the test.</summary>
internal sealed class TempFolder : IDisposable
{
	public TempFolder()
	{
		Path = System.IO.Path.Combine(AppContext.BaseDirectory, "files", Guid.NewGuid().ToString("N")[..10]);
		Directory.CreateDirectory(Path);
	}

	public string Path { get; }

	public string Combine(params string[] parts) => System.IO.Path.Combine([Path, .. parts]);

	public string Write(string relative, string text)
	{
		string file = Combine(relative.Split('/'));
		Directory.CreateDirectory(System.IO.Path.GetDirectoryName(file)!);
		File.WriteAllText(file, text);
		return file;
	}

	public void Dispose()
	{
		try
		{
			if (!Directory.Exists(Path)) return;
			foreach (string file in Directory.EnumerateFiles(Path, "*", SearchOption.AllDirectories)) File.SetAttributes(file, FileAttributes.Normal);
			Directory.Delete(Path, true);
		}
		catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
		{
			return;
		}
	}
}

/// <summary>A thread that runs posted actions in order, like a UI thread; it is its own synchronization context, so awaits return to it.</summary>
internal sealed class UiThread : IDisposable
{
	private readonly BlockingCollection<Action> _queue = new();
	private readonly Thread _thread;

	public UiThread()
	{
		_thread = new Thread(() =>
		{
			SynchronizationContext.SetSynchronizationContext(new Context(this));
			foreach (Action action in _queue.GetConsumingEnumerable())
			{
				try { action(); }
				catch (Exception exception) { Errors.Add(exception); }
			}
		}) { IsBackground = true, Name = "test UI thread" };
		_thread.Start();
	}

	public ConcurrentBag<Exception> Errors { get; } = new();

	public bool IsCurrent => Thread.CurrentThread == _thread;

	public void Post(Action action)
	{
		if (!_queue.IsAddingCompleted) _queue.Add(action);
	}

	public Task<T> InvokeAsync<T>(Func<T> function)
	{
		var completion = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
		Post(() =>
		{
			try { completion.SetResult(function()); }
			catch (Exception exception) { completion.SetException(exception); }
		});
		return completion.Task;
	}

	public Task InvokeAsync(Action action) => InvokeAsync(() =>
	{
		action();
		return true;
	});

	public void Dispose()
	{
		_queue.CompleteAdding();
		_thread.Join(TimeSpan.FromSeconds(5));
	}

	private sealed class Context(UiThread owner) : SynchronizationContext
	{
		public override void Post(SendOrPostCallback callback, object? state) => owner.Post(() => callback(state));

		public override void Send(SendOrPostCallback callback, object? state)
		{
			if (owner.IsCurrent) callback(state);
			else owner.InvokeAsync(() => callback(state)).GetAwaiter().GetResult();
		}

		public override SynchronizationContext CreateCopy() => this;
	}
}

internal static class Wait
{
	public static readonly TimeSpan Default = TimeSpan.FromSeconds(8);

	/// <summary>Waits until <paramref name="condition"/> holds; fails the test after the timeout.</summary>
	public static async Task UntilAsync(Func<bool> condition, string what, TimeSpan? timeout = null)
	{
		var watch = Stopwatch.StartNew();
		TimeSpan limit = timeout ?? Default;
		while (!condition())
		{
			if (watch.Elapsed > limit) Assert.Fail("Timed out waiting for " + what);
			await Task.Delay(20);
		}
	}

	/// <summary>Awaits a task with a timeout.</summary>
	public static async Task<T> WithTimeout<T>(Task<T> task, TimeSpan? timeout = null)
	{
		Task finished = await Task.WhenAny(task, Task.Delay(timeout ?? Default));
		if (finished != task) Assert.Fail("The operation timed out");
		return await task;
	}

	/// <summary>Awaits a task with a timeout.</summary>
	public static async Task WithTimeout(Task task, TimeSpan? timeout = null)
	{
		Task finished = await Task.WhenAny(task, Task.Delay(timeout ?? Default));
		if (finished != task) Assert.Fail("The operation timed out");
		await task;
	}
}

/// <summary>A test that needs symbolic links and file modes; skipped on Windows.</summary>
internal sealed class UnixFactAttribute : FactAttribute
{
	public UnixFactAttribute()
	{
		if (OperatingSystem.IsWindows()) Skip = "Symbolic links and file modes";
	}
}

/// <summary>A test of how Windows takes paths; skipped elsewhere.</summary>
internal sealed class WindowsFactAttribute : FactAttribute
{
	public WindowsFactAttribute()
	{
		if (!OperatingSystem.IsWindows()) Skip = "Windows paths";
	}
}

/// <summary>An <see cref="IMcpHost"/> that records its calls and checks the thread they arrive on.</summary>
internal sealed class FakeHost : IMcpHost
{
	private readonly UiThread? _ui;

	public FakeHost(UiThread? ui = null) => _ui = ui;

	public ConcurrentQueue<string> Calls { get; } = new();

	public int WrongThread;

	public List<string> Connections { get; } = new() { "Alpaxis", "Other" };

	public List<string> Servers { get; } = new() { "Alpaxis", "Test Server" };

	public SortedDictionary<string, (string Text, bool Modified, string Selection)> Editors { get; } = new(StringComparer.Ordinal);

	public bool Approve { get; set; } = true;

	public McpApproval ScriptApproval { get; set; } = McpApproval.AllowOnce;

	public int ApprovalQuestions;

	private Task<T> Record<T>(string call, T value)
	{
		if (_ui is not null && !_ui.IsCurrent) Interlocked.Increment(ref WrongThread);
		Calls.Enqueue(call);
		return Task.FromResult(value);
	}

	public Task<IReadOnlyList<string>> ListConnectionsAsync() => Record<IReadOnlyList<string>>("connections", Connections);

	public Task<McpLoginState> GetLoginStateAsync() => Record("login", new McpLoginState(true, "account", true));

	public Task<McpActionResult> SubmitLoginAsync(string account, string listServer) => Record($"submit {account}/{listServer}", McpActionResult.Ok);

	public Task<IReadOnlyList<string>> ListServersAsync() => Record<IReadOnlyList<string>>("servers", Servers);

	public Task<McpActionResult> ConnectServerAsync(string server, bool replace) => Record((replace ? "replace " : "connect ") + server, McpActionResult.Ok);

	public Task<IReadOnlyList<McpScriptEditorInfo>> ListScriptEditorsAsync() =>
		Record<IReadOnlyList<McpScriptEditorInfo>>("editors", Editors.Select(pair => new McpScriptEditorInfo(pair.Key, pair.Key.StartsWith("Weapon", StringComparison.Ordinal), pair.Value.Modified, pair.Value.Text, pair.Value.Selection)).ToList());

	public Task<McpActionResult> UpdateScriptEditorAsync(string editor, Func<string, McpTextEdit> edit)
	{
		if (!Editors.TryGetValue(editor, out var state)) return Record("update " + editor, McpActionResult.Fail("Script editor is not open"));
		McpTextEdit result = edit(state.Text);
		if (result.Error is not null) return Record("update " + editor, McpActionResult.Fail(result.Error));
		Editors[editor] = (result.NewText!, true, state.Selection);
		return Record("update " + editor, McpActionResult.Ok);
	}

	public Task<McpActionResult> SaveScriptEditorAsync(string editor) =>
		Record("save " + editor, Editors.ContainsKey(editor) ? McpActionResult.Ok : McpActionResult.Fail("Script editor is not open"));

	/// <summary>The sessions server tools find, by server name; the first is the selected one.</summary>
	public List<McpSessionTarget> Sessions { get; } = new();

	/// <summary>Adds a session with a journal attached to it (call on the UI thread when there is one).</summary>
	public McpSessionTarget AddSession(string server, FakeRcSession session)
	{
		var journal = new McpSessionJournal();
		journal.Attach(session);
		var target = new McpSessionTarget(server, session, journal);
		Sessions.Add(target);
		return target;
	}

	public Task<McpSessionTarget?> FindSessionAsync(string server) =>
		Record("find " + server, server.Length == 0 ? Sessions.FirstOrDefault() : Sessions.FirstOrDefault(target => string.Equals(target.ServerName, server, StringComparison.OrdinalIgnoreCase)));

	public Task<McpActionResult> EnterChatLineAsync(McpSessionTarget target, string text)
	{
		if (!Sessions.Contains(target)) return Record("line " + target.ServerName + " " + text, McpActionResult.Fail("Connected RC server session not found"));
		_ = target.Session.SendRcChatAsync(text);
		return Record("line " + target.ServerName + " " + text, McpActionResult.Ok);
	}

	public Task<McpActionResult> OpenScriptEditorAsync(McpSessionTarget target, string kind, string name, int npcId) => Record($"editor {target.ServerName} {kind} {name} {npcId}", McpActionResult.Ok);

	/// <summary>The claims made (kind and key), in order, and how many are still open.</summary>
	public ConcurrentQueue<string> Claims { get; } = new();

	public int OpenClaims;

	public IDisposable ClaimAnswer(McpSessionTarget target, string kind, string key)
	{
		if (_ui is not null && !_ui.IsCurrent) Interlocked.Increment(ref WrongThread);
		Claims.Enqueue(kind + " " + key);
		Interlocked.Increment(ref OpenClaims);
		return new Release(() => Interlocked.Decrement(ref OpenClaims));
	}

	private sealed class Release(Action action) : IDisposable
	{
		private Action? _action = action;

		public void Dispose() => Interlocked.Exchange(ref _action, null)?.Invoke();
	}

	/// <summary>Runs while an approval question is open (as other staff could change the server meanwhile).</summary>
	public Action? WhileAsking { get; set; }

	public Task<bool> ApproveAsync(string description, CancellationToken cancellationToken)
	{
		Interlocked.Increment(ref ApprovalQuestions);
		WhileAsking?.Invoke();
		return Record("approve " + description, Approve);
	}

	public Task<McpApproval> ApproveScriptAsync(McpScriptAction action, string editor, string scriptType, CancellationToken cancellationToken)
	{
		Interlocked.Increment(ref ApprovalQuestions);
		WhileAsking?.Invoke();
		return Record($"approve-script {action} {editor} {scriptType}", ScriptApproval);
	}
}

/// <summary>The options of a test.</summary>
internal sealed class TestOptions(McpToolOptions start)
{
	public McpToolOptions Current { get; private set; } = start;

	public void Update(Func<McpToolOptions, McpToolOptions> change) => Current = change(Current);
}

/// <summary>The folders of a test.</summary>
internal sealed record TestPaths(string McpBackupDirectory, string McpWorkspaceDirectory, string EditorCacheDirectory, string McpAuditLogFile);

/// <summary>A tool runner with a fake host and files in a temporary folder.</summary>
internal sealed class BridgeSetup
{
	private readonly UiThread _ui;

	public BridgeSetup(TempFolder folder, Func<McpToolOptions, McpToolOptions> options, UiThread ui)
	{
		_ui = ui;
		Paths = new TestPaths(folder.Combine("user", "mcp-backups"), folder.Combine("user", "mcp-files"), folder.Combine("user", "cache"), folder.Combine("user", "mcp-audit.log"));
		Options = new TestOptions(options(new McpToolOptions()));
		Host = new FakeHost(ui);
		Host.Editors["Weapon: bow"] = ("alpha\nBeta match\ngamma\n", false, "Beta");
		Host.Editors["Class: util"] = ("function a() {}\n", true, "");
		var services = new McpToolServices(new McpBackupStore(Paths.McpBackupDirectory), Paths.McpWorkspaceDirectory, type => Options.Update(o => type switch
		{
			"Weapon" => o with { McpApproveWeapon = true },
			"Class" => o with { McpApproveClass = true },
			_ => o with { McpApproveNpc = true },
		}), 4242, folder.Combine("reference"), new McpScriptApi(Path.Combine(Paths.EditorCacheDirectory, "scriptapi.json")));
		Runner = new McpToolRunner(Host, () => Options.Current, services, Paths.McpAuditLogFile);
	}

	public TestPaths Paths { get; }

	public TestOptions Options { get; }

	public FakeHost Host { get; }

	public McpToolRunner Runner { get; }

	/// <summary>Calls a tool; the answer has the shape of a JSON-RPC response.</summary>
	public async Task<JsonElement> ToolAsync(string name, string arguments = "{}")
	{
		using JsonDocument given = JsonDocument.Parse(arguments);
		McpAnswer answer = await Wait.WithTimeout(await _ui.InvokeAsync(() => Runner.RunAsync(name, given.RootElement, CancellationToken.None)), TimeSpan.FromSeconds(30));
		object shaped = answer.Code != 0 ? new { error = new { code = answer.Code, message = answer.Text } } : new { result = new { content = new[] { new { type = "text", text = answer.Text } }, isError = answer.Failed } };
		return JsonSerializer.SerializeToElement(shaped);
	}

	public static string ToolText(JsonElement response, bool expectError = false)
	{
		JsonElement result = response.GetProperty("result");
		string text = Assert.Single(result.GetProperty("content").EnumerateArray()).GetProperty("text").GetString()!;
		Assert.True(expectError == result.GetProperty("isError").GetBoolean(), text);
		return text;
	}

	public static (int Code, string Message) ErrorOf(JsonElement response)
	{
		JsonElement error = response.GetProperty("error");
		return (error.GetProperty("code").GetInt32(), error.GetProperty("message").GetString()!);
	}

	public string[] AuditLines() => File.Exists(Paths.McpAuditLogFile) ? File.ReadAllLines(Paths.McpAuditLogFile) : [];
}

/// <summary>
/// An NC of a fake session: weapons, classes and NPCs it answers requests for and stores writes into. As with the real session, the
/// session's weapon list changes only when the list is asked for again: adding or deleting a weapon does not touch it.
/// </summary>
internal sealed class FakeNc
{
	private readonly FakeRcSession _session;

	public FakeNc(FakeRcSession session)
	{
		_session = session;
		session.IsNcConnected = true;
		session.IsNcAuthenticated = true;
		session.NcServerAddress = "127.0.0.1,14901";
	}

	public Dictionary<string, (string Image, string Script)> Weapons { get; } = new(StringComparer.Ordinal);

	public Dictionary<string, string> Classes { get; } = new(StringComparer.Ordinal);

	public Dictionary<int, (string Name, string Script)> Npcs { get; } = new();

	/// <summary>Fills the session's lists from the dictionaries.</summary>
	public void Publish()
	{
		_session.WeaponList.Clear();
		_session.WeaponList.AddRange(Weapons.Select(pair => new RcWeapon(pair.Key, string.Empty, string.Empty)));
		_session.ClassList.Clear();
		_session.ClassList.AddRange(Classes.Keys.Select(name => new RcClass(name, string.Empty)));
		_session.NpcList.Clear();
		_session.NpcList.AddRange(Npcs.Select(pair => new RcNpc(pair.Key, pair.Value.Name, "OBJECT", "start.nw", string.Empty)));
	}

	public void Handle(RecordedCall call)
	{
		switch (call.Method)
		{
			case nameof(IRcSession.RequestWeaponListAsync):
				_session.RaiseWeaponList(Weapons.Select(pair => new RcWeapon(pair.Key, string.Empty, string.Empty)).ToArray());
				break;
			case nameof(IRcSession.RequestWeaponScriptAsync):
				if (Weapons.TryGetValue(call.Argument<string>(0), out var weapon)) _session.RaiseScript(ScriptKind.Weapon, call.Argument<string>(0), weapon.Script, image: weapon.Image);
				break;
			case nameof(IRcSession.RequestClassScriptAsync):
				if (Classes.TryGetValue(call.Argument<string>(0), out string? script)) _session.RaiseScript(ScriptKind.Class, call.Argument<string>(0), script);
				break;
			case nameof(IRcSession.RequestNpcScriptAsync):
				if (Npcs.TryGetValue(call.Argument<int>(0), out var npc)) _session.RaiseScript(ScriptKind.Npc, npc.Name, npc.Script, call.Argument<int>(0));
				break;
			case nameof(IRcSession.UpdateWeaponAsync) or nameof(IRcSession.AddWeaponAsync):
			{
				string name = call.Argument<string>(0);
				bool added = !Weapons.ContainsKey(name);
				Weapons[name] = (call.Argument<string>(1), call.Argument<string>(2));
				_session.RaiseNcChat("Weapon " + name + (added ? " added" : " updated") + " by " + _session.Account);
				break;
			}
			case nameof(IRcSession.UpdateClassAsync) or nameof(IRcSession.AddClassAsync):
			{
				string name = call.Argument<string>(0);
				bool added = !Classes.ContainsKey(name);
				Classes[name] = call.Argument<string>(1);
				if (added) _session.RaiseClassAdded(name);
				break;
			}
			case nameof(IRcSession.UpdateNpcScriptAsync):
				Npcs[call.Argument<int>(0)] = (Npcs.TryGetValue(call.Argument<int>(0), out var old) ? old.Name : string.Empty, call.Argument<string>(1));
				break;
			case nameof(IRcSession.DeleteWeaponAsync):
				Weapons.Remove(call.Argument<string>(0));
				break;
			case nameof(IRcSession.DeleteClassAsync):
				Classes.Remove(call.Argument<string>(0));
				_session.RaiseClassDeleted(call.Argument<string>(0));
				break;
		}
	}
}

/// <summary>A tool runner with a UI thread and fake sessions whose requests are answered as a server would.</summary>
internal sealed class ServerRig : IAsyncDisposable
{
	private readonly List<Action<RecordedCall>> _handlers = new();

	public ServerRig(Func<McpToolOptions, McpToolOptions>? options = null)
	{
		Folder = new TempFolder();
		Ui = new UiThread();
		Setup = new BridgeSetup(Folder, options ?? (o => o with { McpFullControl = true, McpApprove = false }), Ui);
		(Fake, Nc) = AddSession("Alpaxis");
	}

	public TempFolder Folder { get; }

	public UiThread Ui { get; }

	public BridgeSetup Setup { get; }

	public FakeRcSession Fake { get; }

	public FakeNc Nc { get; }

	/// <summary>Requests that arrived off the UI thread.</summary>
	public int WrongThread;

	public (FakeRcSession Session, FakeNc Nc) AddSession(string server)
	{
		var session = new FakeRcSession("Staff");
		var nc = new FakeNc(session);
		session.OnCall = call =>
		{
			if (!Ui.IsCurrent) Interlocked.Increment(ref WrongThread);
			nc.Handle(call);
			foreach (Action<RecordedCall> handler in _handlers.ToArray()) handler(call);
		};
		Ui.InvokeAsync(() => Setup.Host.AddSession(server, session)).Wait();
		return (session, nc);
	}

	/// <summary>Answers a request of every session.</summary>
	public void Answer(string method, Action<RecordedCall> answer) => _handlers.Add(call =>
	{
		if (call.Method == method) answer(call);
	});

	/// <summary>Gives a session's MCP file browser folders and files (paths <c>folder/name</c>) and the server's upload answers.</summary>
	public static void InstallFiles(FakeRcSession session, IEnumerable<FileBrowserFolder> rules, params (string Path, byte[] Content)[] files)
	{
		FakeFileBrowser browser = session.FakeMcpFileBrowser;
		browser.ServerAnswersUploads = true;
		foreach ((string path, byte[] content) in files) browser.RemoteFiles[path] = content;
		FileBrowserFolder[] folders = rules.ToArray();
		browser.OnCall = call =>
		{
			if (call.Method == "McpFileBrowser.StartAsync") browser.RaiseFoldersReceived(folders);
			else if (call.Method == "McpFileBrowser.ChangeFolderAsync")
			{
				string folder = call.Argument<string>(0);
				browser.RaiseFilesReceived(folder, browser.RemoteFiles.Where(pair => pair.Key.StartsWith(folder, StringComparison.Ordinal) && !pair.Key[folder.Length..].Contains('/'))
					.Select(pair => new FileBrowserEntry(pair.Key[folder.Length..], "rw", pair.Value.Length, 1_700_000_000)).ToArray());
			}
		};
	}

	public Task OnUi(Action action) => Ui.InvokeAsync(action);

	public Task<JsonElement> CallAsync(string tool, string arguments = "{}") => Setup.ToolAsync(tool, arguments);

	/// <summary>Calls a tool that must succeed and returns its result object.</summary>
	public async Task<JsonElement> OkAsync(string tool, string arguments = "{}")
	{
		string text = BridgeSetup.ToolText(await CallAsync(tool, arguments));
		using JsonDocument document = JsonDocument.Parse(text);
		return document.RootElement.Clone();
	}

	/// <summary>Calls a tool that must fail and returns its message.</summary>
	public async Task<string> FailAsync(string tool, string arguments = "{}") => BridgeSetup.ToolText(await CallAsync(tool, arguments), expectError: true);

	public string[] BackupFiles() => Directory.Exists(Setup.Paths.McpBackupDirectory) ? Directory.GetFiles(Setup.Paths.McpBackupDirectory, "*.data", SearchOption.AllDirectories) : Array.Empty<string>();

	public ValueTask DisposeAsync()
	{
		Ui.Dispose();
		Folder.Dispose();
		return ValueTask.CompletedTask;
	}
}
