using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Alpaxis.Forge.Geometry;
using Alpaxis.Forge.Remote;
using Alpaxis.Forge.Remote.Sync;
using Alpaxis.Forge.Text;
using Alpaxis.Forge.Theme;
using Alpaxis.Forge.UI.Toolkit;

namespace Alpaxis.Forge.UI.App;

public sealed partial class ForgeEditor
{
	private const int LargestKeyFile = 1024 * 1024;
	private const int BackupPage = 4;
	private static readonly string[] SyncDirections = ["Download only", "Upload only", "Both ways"];
	private readonly Dictionary<string, SyncView> _syncs = new(StringComparer.OrdinalIgnoreCase);

	/// <summary>The syncs that still write their records after their end.</summary>
	private readonly Dictionary<string, Task> _syncEnds = new(StringComparer.OrdinalIgnoreCase);

	/// <summary>Changes how the sync of a server works; for tests.</summary>
	internal Func<SyncEngineOptions, SyncEngineOptions>? FitSync { get; set; }

	/// <summary>What the sync of a server does now.</summary>
	internal SyncSnapshot SyncState(string server) => _syncs.TryGetValue(server, out var view) ? view.Now : new SyncSnapshot();

	/// <summary>What git last said about the sync of a server.</summary>
	internal string GitStateOf(string server) => _syncs.TryGetValue(server, out var view) ? view.Git : "";

	/// <summary>A text field for a setting of a sync: the setting is changed when the field is left or Return is pressed.</summary>
	private sealed class SyncField
	{
		public InputState Input { get; } = new();
		public string Known { get; set; } = "";
	}

	/// <summary>The sync of a server, as its window shows it.</summary>
	private sealed class SyncView(string server, SyncEngine engine)
	{
		public string Server { get; } = server;
		public SyncEngine Engine { get; } = engine;
		public SyncSnapshot Now { get; set; } = new();
		public int Page { get; set; }
		public ScrollState Scroll { get; } = new();
		public ScrollState LogScroll { get; } = new();
		public bool LogHeld { get; set; }
		public SyncField Exclude { get; } = new();
		public SyncField Upstream { get; } = new();
		public InputState Token { get; } = new() { Secret = true };

		/// <summary>Why the last button did nothing; empty when it did its work.</summary>
		public string Note { get; set; } = "";

		/// <summary>What the last git command said.</summary>
		public string Git { get; set; } = "";
		public bool GitRuns { get; set; }

		/// <summary>Whether it runs, all the time or once.</summary>
		public bool Runs => Now.State is SyncRunState.Running or SyncRunState.OneShot or SyncRunState.WaitingForNcServer;

		/// <summary>How many things the user has to decide.</summary>
		public int Asks => Now.Items.Count(item => item.State is SyncItemState.Conflict or SyncItemState.PendingDeletion);
	}

	/// <summary>Whether the files of a server are being synchronised.</summary>
	private bool SyncsFiles(string server) => _syncs.TryGetValue(server, out var view) && view.Now.FileSyncActive;

	private bool CanSync => Logins is not null && Host.CanChooseFolder;

	/// <summary>Gives a server its sync when it has none.</summary>
	private SyncView SyncOf(ServerConnection server)
	{
		if (_syncs.TryGetValue(server.Name, out var known))
			return known;
		var options = new SyncEngineOptions { UserDirectory = Logins!.Folder, Context = SynchronizationContext.Current };
		var view = _syncs[server.Name] = new SyncView(server.Name, new SyncEngine(FitSync?.Invoke(options) ?? options));
		view.Engine.StateChanged += (_, e) =>
		{
			var (before, asked) = (view.Now, view.Asks);
			view.Now = e.Snapshot;
			if (ServerNamed(view.Server) is { } open)
				open.Synchronizing = e.Snapshot.FileSyncActive;
			if (PanelShown("sync", view.Server) || before.Percent != view.Now.Percent || before.State != view.Now.State || asked != view.Asks)
				Host.RequestFrame();
		};
		view.Engine.GitCompleted += (_, e) => view.Git = e.Operation + ": " + (e.Result.Success ? "done" : FirstLineOf(e.Result.Output));
		view.Engine.ServerConfigurationChanged += (_, e) =>
		{
			var name = e.Kind switch
			{
				SyncConfigKind.ServerFlags => ServerTexts.Flags,
				SyncConfigKind.FolderConfig => ServerTexts.Folders,
				_ => ServerTexts.Options,
			};
			if (Docs.Exists(doc => PathOf(doc) == ServerPath.Of(view.Server, name)))
				ServerNamed(view.Server)?.Report(name + " changed on the server. The text that is open here was not changed.");
		};
		AttachSync(view, server);
		return view;
	}

	private void AttachSync(SyncView view, ServerConnection server) => Fire(async () =>
	{
		if (_syncEnds.TryGetValue(server.Name, out var end))
			await Task.WhenAny(end).ConfigureAwait(true);
		if (_syncs.GetValueOrDefault(server.Name) == view)
			await view.Engine.AttachAsync(server.Session, server.Name, SyncsByItself(server)).ConfigureAwait(true);
	});

	/// <summary>Whether the sync of a connection starts without being asked for: when the options say so and no other account is on the same server already.</summary>
	private bool SyncsByItself(ServerConnection server) => Shared.On("syncenabled") && (TabNamed(server.Name) is not { } tab
		|| !_servers.TakeWhile(other => other != tab).Any(other => other.Connection.IsOpen && (other.Info.Host, other.Info.Port) == (tab.Info.Host, tab.Info.Port)));

	/// <summary>Continues the sync a server had before, or gives it one when sync is turned on in the options.</summary>
	private void FollowSync(ServerConnection server)
	{
		if (_syncs.TryGetValue(server.Name, out var known))
			AttachSync(known, server);
		else if (CanSync && SyncsByItself(server))
			SyncOf(server);
	}

	private void EndSync(string server)
	{
		ClosePanels("sync", server);
		if (!_syncs.Remove(server, out var view))
			return;
		_floats.RemoveAll(window => window.Kind is "sync" or "syncfolders" && window.Server == server);
		var end = _syncEnds[server] = view.Engine.DisposeAsync().AsTask();
		if (ServerNamed(server) is { } open)
			open.Synchronizing = false;
		Fire(() => end);
	}

	/// <summary>Why the files of a server cannot be synchronised now; empty when they can.</summary>
	private string BusyWithFiles(string server) => _missing.TryGetValue(server, out var missing) && missing.Stop is not null ? "Missing Files is searching or uploading. Start the sync when that is done."
		: ServerNamed(server)?.BackingUp == true ? "The files are being backed up. Start the sync when that is done." : "";

	/// <summary>Starts or ends the syncs when the option was changed.</summary>
	private void UseSyncOption(bool on)
	{
		foreach (var tab in _servers)
			if (on)
				FollowSync(tab.Connection);
			else
				EndSync(tab.Name);
	}

	/// <summary>Opens the backup and the sync of a server.</summary>
	/// <param name="server">The server.</param>
	/// <param name="page">The page to show; null for the one shown last.</param>
	private void OpenSync(ServerConnection? server, int? page = null)
	{
		if (!CanSync || server is null)
			return;
		var view = SyncOf(server);
		view.Page = page ?? view.Page;
		OpenPanel(new FloatWindow
		{
			Kind = "sync", Icon = "branch", Name = "Backup and Sync", Id = WindowId(server, "sync"), Server = server.Name, Title = () => "Backup and Sync" + (_servers.Count > 1 ? " - " + server.Name : "") + (HowFar(view) is { } far ? string.Create(CultureInfo.InvariantCulture, $" {far}%") : ""),
			Size = new PointI(620, 500), Least = new PointI(470, 300), Draw = (c, r) => DrawSync(c, r, view),
		});
	}

	/// <summary>How far the backup or the sync of a server is; null when nothing is on its way.</summary>
	private int? HowFar(SyncView view) => BackupPercent(view.Server) ?? (view.Runs && view.Now.Percent < 100 ? view.Now.Percent : null);

	/// <summary>Draws the button that opens the backup and the sync of a server; its colour and hint say whether it runs or waits for a decision.</summary>
	private void DrawSyncButton(UiContext c, RectI r, ServerConnection? server)
	{
		var view = server is null ? null : _syncs.GetValueOrDefault(server.Name);
		var kept = server is null ? null : BackupPercent(server.Name);
		var state = kept is { } far ? string.Create(CultureInfo.InvariantCulture, $": backup {far}%") : view is null ? "" : view.Asks > 0 ? string.Create(CultureInfo.InvariantCulture, $": {view.Asks} changes need your decision") : view.Runs ? view.Now.Percent < 100 ? string.Create(CultureInfo.InvariantCulture, $": {view.Now.Percent}%") : ": running" : "";
		var ink = server is null ? c.Th.TextFaint : state == "" ? c.Th.Text : view?.Asks > 0 ? c.Th.Warning : c.Th.Accent;
		c.MarkRect("explorer.sync", r);
		if (c.Button(Bs("explorerSync"), r, "", new ButtonOptions { Kind = ButtonKind.Toolbar, Icon = Icon("branch", ink), IconSize = 12, Disabled = server is null, Tooltip = server is null ? "Connect to a server to back it up or keep it in a folder and in git" : "Backup and sync" + state }))
			OpenSync(server);
	}

	private static string FirstLineOf(string text)
	{
		var value = text.Trim();
		var end = value.IndexOf('\n');
		return end < 0 ? value : value[..end].TrimEnd('\r');
	}

	private void ChangeSync(SyncView view, Func<SyncSettings, SyncSettings> change) => view.Engine.UpdateSettings(change);

	/// <summary>Lets the user choose the folder the servers are kept in; false when they cancel.</summary>
	private async Task<bool> ChooseSyncFolder(SyncView view)
	{
		if (await Host.PickFolderAsync().ConfigureAwait(true) is not { Length: > 0 } picked)
			return false;
		ChangeSync(view, settings => settings with { Workspace = picked });
		return true;
	}

	private void OpenSyncFolder(SyncView view)
	{
		try
		{
			Directory.CreateDirectory(view.Now.WorkspaceFolder);
			Host.OpenFolder(view.Now.WorkspaceFolder);
		}
		catch (Exception failure) when (failure is IOException or UnauthorizedAccessException)
		{
			view.Note = failure.Message;
		}
	}

	private void StartSync(SyncView view, bool once) => Fire(async () =>
	{
		if (view.Now.Settings.Workspace == "" && !await ChooseSyncFolder(view).ConfigureAwait(true))
			return;
		view.Note = BusyWithFiles(view.Server);
		if (view.Note != "")
			return;
		if (once)
			view.Engine.SyncNow();
		else
			view.Engine.Start();
	});

	private void RunGit(SyncView view, Func<SyncEngine, Task<GitResult>> command) => Fire(async () =>
	{
		if (view.GitRuns)
			return;
		(view.GitRuns, view.Git) = (true, "Git is working...");
		try
		{
			var result = await command(view.Engine).ConfigureAwait(true);
			if (view.Git == "Git is working...")
				view.Git = result.Success ? "Done" : FirstLineOf(result.Output);
		}
		finally
		{
			view.GitRuns = false;
			Host.RequestFrame();
		}
	});

	private void ImportGitKey(SyncView view) => Fire(async () =>
	{
		if (await Host.PickFileAsync().ConfigureAwait(true) is not { } picked)
			return;
		view.Git = picked.Content.Length > LargestKeyFile ? "The file is too large for a private key." : await view.Engine.ImportGitKeyAsync(Encoding.UTF8.GetString(picked.Content)).ConfigureAwait(true) ?? "The key is stored.";
		Host.RequestFrame();
	});

	private void SaveGitToken(SyncView view) => Fire(async () =>
	{
		var refused = await view.Engine.SaveGitTokenAsync(view.Token.Text.Trim()).ConfigureAwait(true);
		if (refused is null)
			view.Token.SetText("");
		view.Git = refused ?? "The token is stored.";
		Host.RequestFrame();
	});

	private void AskToDeleteOnServer(SyncView view)
	{
		var names = view.Now.Items.Where(item => item.State == SyncItemState.PendingDeletion).Select(item => item.Name).ToList();
		var listed = string.Join(", ", names.Take(8)) + (names.Count > 8 ? string.Create(CultureInfo.InvariantCulture, $" and {names.Count - 8} more") : "");
		AskConfirm($"Delete on {view.Server}: {listed}? You deleted them here. This cannot be undone.", false, view.Engine.ConfirmPendingDeletions);
	}

	private void DrawSync(UiContext c, RectI r, SyncView view)
	{
		var asks = view.Asks;
		var top = DrawTabRow(c, r, "sync.tab:" + view.Server, ["Sync", asks == 0 ? "Changes" : string.Create(CultureInfo.InvariantCulture, $"Changes ({asks})"), "Git", "Activity", "Backup"], view.Page, page => (view.Page, view.Scroll.Offset) = (page, 0));
		if (view.Page == BackupPage)
		{
			DrawBackup(c, RectI.From(r.Min.X, top, r.Max.X, r.Max.Y), BackupViewOf(view.Server));
			return;
		}
		var gap = c.Dp(10);
		var foot = RectI.From(r.Min.X + gap, r.Max.Y - c.Dp(33), r.Max.X - gap, r.Max.Y - c.Dp(7));
		var page = RectI.From(r.Min.X, top, r.Max.X, foot.Min.Y - c.Dp(7));
		if (view.Now.ProgressUnseen && view.Now.Percent >= 100)
			view.Engine.MarkProgressSeen();
		if (view.Page == 1)
			DrawSyncChanges(c, page.Inset(gap), view);
		else if (view.Page == 3)
			DrawSyncActivity(c, page.Inset(gap), view);
		else
			DrawSyncRows(c, page, view);
		c.Fill(RectI.From(r.Min.X, page.Max.Y, r.Max.X, page.Max.Y + 1), c.Th.Border);
		var go = RectI.From(foot.Max.X - c.Dp(84), foot.Min.Y, foot.Max.X, foot.Max.Y);
		var once = RectI.From(go.Min.X - c.Dp(90), foot.Min.Y, go.Min.X - c.Dp(6), foot.Max.Y);
		c.MarkRect("sync.go:" + view.Server, go);
		c.MarkRect("sync.once:" + view.Server, once);
		var there = view.Now.State != SyncRunState.Detached;
		if (view.Runs && c.Button(Bs("sync.stop:" + view.Server), go, "Stop", new ButtonOptions { Kind = ButtonKind.Dialog }))
			view.Engine.Stop();
		else if (!view.Runs && c.Button(Bs("sync.start:" + view.Server), go, "Start", new ButtonOptions { Kind = ButtonKind.Dialog, Bold = true, Disabled = !there, Tooltip = "Keep both sides the same from now on" }))
			StartSync(view, false);
		if (c.Button(Bs("sync.once:" + view.Server), once, "Sync Now", new ButtonOptions { Kind = ButtonKind.Dialog, Disabled = !there, Tooltip = "Go through everything once" }))
			StartSync(view, true);
		var note = view.Note != "" ? view.Note : !there ? "Not connected" : view.Now.Log.IsEmpty ? "" : LogLine(view.Now.Log[^1]);
		OneLine(c, RectI.From(foot.Min.X, foot.Min.Y, once.Min.X - gap, foot.Max.Y), note, c.Metrics.SmallSize, view.Note != "" ? c.Th.Warning : c.Th.TextDim);
	}

	/// <summary>Draws the pages that are made of rows and scroll as a whole.</summary>
	private void DrawSyncRows(UiContext c, RectI page, SyncView view)
	{
		var rows = new SettingsRows(this, c, RectI.From(page.Min.X + c.Dp(12), page.Min.Y, Math.Min(page.Max.X - c.Dp(20), page.Min.X + c.Dp(760)), page.Max.Y), page.Min.Y + c.Dp(12) - view.Scroll.Offset, Shared);
		c.WithClip(page, () =>
		{
			if (view.Page == 2)
				GitRows(c, rows, view);
			else
				SetupRows(c, rows, view);
		});
		var height = rows.End() + view.Scroll.Offset + c.Dp(10) - page.Min.Y;
		view.Scroll.Offset = Clamp(view.Scroll.Offset + Area("sync.scroll:" + view.Server).UpdateScroll(c.Frame, page), 0, Math.Max(0, height - page.Dy));
		ScrollBar(c, "sync.bar:" + view.Server, page, view.Scroll, height);
	}

	private void SetupRows(UiContext c, SettingsRows rows, SyncView view)
	{
		var (now, settings) = (view.Now, view.Now.Settings);
		string Id(string name) => "sync." + name + "@" + view.Server;
		rows.Progress(StateOf(view) + CurrentOf(now), view.Runs ? now.Percent : -1, now.Eta is { } left && view.Runs ? SyncSnapshot.FormatEta(left) + " left" : "",
			string.Create(CultureInfo.InvariantCulture, $"{now.TrackedScripts} scripts, {now.TrackedFiles} files and {now.TrackedConfiguration} server texts are kept here. {now.Downloaded} came down and {now.Uploaded} went up."));
		rows.Place(Id("workspace"), "Folder", settings.Workspace, "each server gets its own folder in it", ("Open", settings.Workspace != "", () => OpenSyncFolder(view)), ("Choose...", true, () => Fire(() => ChooseSyncFolder(view))));
		rows.Choice(Id("direction"), "Direction", SyncDirections[(int)settings.Direction], SyncDirections, (int)settings.Direction, index => ChangeSync(view, s => s with { Direction = (SyncDirection)index }));
		if (settings.UploadsAllowed)
			rows.Note("What you change in the folder is written to the server.");
		rows.Check(Id("scripts"), "Weapons, classes and NPCs", settings.Scripts, on => ChangeSync(view, s => s with { Scripts = on }));
		rows.Check(Id("files"), "Files", settings.Files, on =>
		{
			view.Note = on && view.Runs ? BusyWithFiles(view.Server) : "";
			if (view.Note == "")
				ChangeSync(view, s => s with { Files = on });
		});
		rows.Check(Id("config"), "Options, flags and folder config", settings.ServerConfig, on => ChangeSync(view, s => s with { ServerConfig = on }));
		rows.Check(Id("auto"), "Start when connected", settings.AutoStart, on =>
		{
			ChangeSync(view, s => s with { AutoStart = on });
			if (on && !Shared.On("syncenabled"))
				KeepOption("syncenabled", "true");
		});
		if (settings.UploadsAllowed)
			rows.Check(Id("deletes"), "Delete on the server what I delete here", settings.AllowRemoteDeletes, on => ChangeSync(view, s => s with { AllowRemoteDeletes = on }));
		if (!settings.Files)
			return;
		rows.Gap("Files");
		rows.Place(Id("folders"), "Folders", settings.FileFolders, "all folders your account may read", ("Choose...", now.State != SyncRunState.Detached, () => OpenSyncFolders(view)));
		SyncText(c, rows, view.Exclude, Id("exclude"), "Leave out", "*.tmp; *.bak; name.ext", settings.ExcludeFiles, text => ChangeSync(view, s => s with { ExcludeFiles = text }));
	}

	private void GitRows(UiContext c, SettingsRows rows, SyncView view)
	{
		var settings = view.Now.Settings;
		string Id(string name) => "sync." + name + "@" + view.Server;
		rows.Note("Keeps the folder of this server in a git repository of its own.");
		SyncText(c, rows, view.Upstream, Id("upstream"), "Upstream", "git@github.com:owner/repository.git", settings.GitRemoteUrl, text => ChangeSync(view, s => s with { GitRemoteUrl = text }));
		rows.Buttons((Id("init"), "Initialize", "Make the folder a repository", () => RunGit(view, engine => engine.GitInitializeAsync())), (Id("commit"), "Commit", "Commit everything in the folder", () => RunGit(view, engine => engine.GitCommitAsync())),
			(Id("pull"), "Pull", "Get the newer commits of the upstream", () => RunGit(view, engine => engine.GitPullAsync())), (Id("push"), "Push", "Send the commits to the upstream", () => RunGit(view, engine => engine.GitPushAsync())));
		if (view.Git != "")
			rows.Note(view.Git);
		rows.Check(Id("autocommit"), "Commit what comes down", settings.GitAutoCommit, on => ChangeSync(view, s => s with { GitAutoCommit = on }));
		rows.Check(Id("autopush"), "Push after these commits", settings.GitAutoPush, on => ChangeSync(view, s => s with { GitAutoPush = on }));
		rows.Check(Id("autopull"), "Pull before something goes up", settings.GitAutoPull, on => ChangeSync(view, s => s with { GitAutoPull = on }));
		rows.Gap("Sign-in for the upstream");
		rows.Note("Only needed when git on this computer cannot sign in by itself. Both are stored encrypted.");
		rows.Place(Id("key"), "SSH key", view.Now.HasGitKey ? "A key is stored" : "", "no key stored", ("Remove", view.Now.HasGitKey, view.Engine.ClearGitKey), ("Import...", true, () => ImportGitKey(view)));
		rows.Typed(view.Token, Id("token"), "Access token", view.Now.HasGitToken ? "a token is stored" : "for https upstreams");
		rows.Buttons([.. TokenButtons()]);
		IEnumerable<(string, string, string, Action)> TokenButtons()
		{
			if (view.Token.Text.Trim() != "")
				yield return (Id("savetoken"), "Save Token", "Store the token encrypted", () => SaveGitToken(view));
			if (view.Now.HasGitToken)
				yield return (Id("removetoken"), "Remove Token", "Forget the stored token", view.Engine.ClearGitToken);
		}
	}

	/// <summary>Draws the field of a setting and changes the setting once its text is complete.</summary>
	private static void SyncText(UiContext c, SettingsRows rows, SyncField field, string id, string label, string hint, string value, Action<string> set)
	{
		if (field.Known != value)
		{
			field.Known = value;
			field.Input.SetText(value);
		}
		rows.Typed(field.Input, id, label, hint);
		var text = field.Input.Text.Trim();
		if (text != value && (field.Input.Submitted || !c.Focused(field.Input)))
			set(text);
		field.Input.Submitted = false;
	}

	private static string StateOf(SyncView view) => view.Now.State switch
	{
		SyncRunState.Detached => "Not connected",
		SyncRunState.Stopped => "Stopped",
		SyncRunState.WaitingForNcServer => "Waiting for the NPC server",
		_ => view.Now.Phase,
	};

	/// <summary>What is being transferred now, with how far it is and how long it still takes when that is known.</summary>
	private static string CurrentOf(SyncSnapshot now) => now.CurrentItem is not { } item ? "" : " - " + item + (now.CurrentItemPercent is not { } percent ? ""
		: string.Create(CultureInfo.InvariantCulture, $" ({percent}%") + (now.CurrentItemEta is { } left ? ", " + SyncSnapshot.FormatEta(left) + " left)" : ")"));

	private static string KindOf(SyncItemStatus item) => item.Kind switch
	{
		SyncItemKind.Weapon => "Weapon ",
		SyncItemKind.Class => "Class ",
		SyncItemKind.Npc => "NPC ",
		_ => "",
	} + item.Name;

	private static string TextOf(SyncItemStatus item) => item.State switch
	{
		SyncItemState.LocallyModified => "Changed here, not on the server yet",
		SyncItemState.Conflict => "Changed here and on the server",
		SyncItemState.PendingDeletion => "Deleted here, still on the server",
		SyncItemState.MissingLocally when string.IsNullOrEmpty(item.Detail) => "Missing here, kept on the server",
		_ => item.Detail ?? "Failed",
	};

	private void DrawSyncChanges(UiContext c, RectI r, SyncView view)
	{
		var items = view.Now.Items;
		var waiting = items.Count(item => item.State == SyncItemState.PendingDeletion);
		var y = r.Min.Y;
		if (waiting > 0)
		{
			var bar = RectI.From(r.Min.X, y, r.Max.X, y + c.Dp(26));
			var keep = RectI.From(bar.Max.X - c.Dp(116), bar.Min.Y, bar.Max.X, bar.Max.Y);
			var delete = RectI.From(keep.Min.X - c.Dp(128), bar.Min.Y, keep.Min.X - c.Dp(6), bar.Max.Y);
			c.MarkRect("sync.delete:" + view.Server, delete);
			c.MarkRect("sync.keep:" + view.Server, keep);
			OneLine(c, RectI.From(bar.Min.X, bar.Min.Y, delete.Min.X - c.Dp(8), bar.Max.Y), string.Create(CultureInfo.InvariantCulture, $"{waiting} deleted here, still on the server"), c.Metrics.BodySize, c.Th.Text);
			if (c.Button(Bs("sync.delete:" + view.Server), delete, "Delete on Server", new ButtonOptions { Kind = ButtonKind.Dialog }))
				AskToDeleteOnServer(view);
			if (c.Button(Bs("sync.keep:" + view.Server), keep, "Keep on Server", new ButtonOptions { Kind = ButtonKind.Dialog }))
				view.Engine.DiscardPendingDeletions();
			y = bar.Max.Y + c.Dp(8);
		}
		var list = RectI.From(r.Min.X, y, r.Max.X, r.Max.Y);
		c.Fill(list, c.Th.InputBg);
		c.Stroke(list, 1, c.Th.InputBorder);
		if (items.IsEmpty)
		{
			c.TextMid(list, view.Now.Settings.Workspace == "" ? "Choose a folder on the first page" : "Everything is the same on both sides", c.Metrics.BodySize, c.Th.TextDim, TextAlign.Center);
			return;
		}
		var height = c.Dp(38);
		var inside = list.Inset(1);
		view.Scroll.Offset = Clamp(view.Scroll.Offset + Area("sync.list:" + view.Server).UpdateScroll(c.Frame, inside), 0, Math.Max(0, items.Length * height - inside.Dy));
		c.WithClip(inside, () =>
		{
			for (var index = view.Scroll.Offset / height; index < items.Length && index * height - view.Scroll.Offset < inside.Dy; index++)
				DrawSyncItem(c, inside, RectI.From(inside.Min.X, inside.Min.Y + index * height - view.Scroll.Offset, inside.Max.X - c.BarWidth, inside.Min.Y + (index + 1) * height - view.Scroll.Offset), view, items[index]);
		});
		ScrollBar(c, "sync.listbar:" + view.Server, inside, view.Scroll, items.Length * height);
	}

	private void DrawSyncItem(UiContext c, RectI list, RectI row, SyncView view, SyncItemStatus item)
	{
		var id = "sync.item:" + view.Server + ":" + item.Key;
		var info = Area(id).Update(c.Frame, row.Intersect(list));
		c.MarkRect("sync.item:" + item.Key, row);
		if (info.Hover)
			c.Fill(row, c.Th.PanelRaised);
		var right = row.Max.X - c.Dp(6);
		if (item.State == SyncItemState.Conflict)
		{
			void Choice(string name, string label, string tip, ConflictResolution way)
			{
				var button = RectI.From(right - LabelWidth(c, label), row.Min.Y + c.Dp(8), right, row.Max.Y - c.Dp(8));
				c.MarkRect("sync." + name + ":" + item.Key, button);
				if (c.Button(Bs(id + "." + name), button, label, new ButtonOptions { Kind = ButtonKind.Small, Tooltip = tip }))
					Fire(() => view.Engine.ResolveConflictAsync(item.Key, way));
				right = button.Min.X - c.Dp(4);
			}
			Choice("theirs", "Use Server's", "Take the server's version; yours is kept in the conflicts folder", ConflictResolution.UseServer);
			Choice("mine", "Use Mine", "Keep your version; it goes up when uploads are on", ConflictResolution.KeepLocal);
		}
		if (info.RightClick)
			OpenSyncItemMenu(c, view, item, info.Position);
		var text = RectI.From(row.Min.X + c.Dp(8), row.Min.Y + c.Dp(3), right - c.Dp(4), row.Min.Y + c.Dp(20));
		OneLine(c, text, KindOf(item), c.Metrics.BodySize, c.Th.Text);
		OneLine(c, RectI.From(text.Min.X, text.Max.Y, text.Max.X, row.Max.Y - c.Dp(3)), TextOf(item), c.Metrics.SmallSize, item.State is SyncItemState.Failed ? c.Th.Error : item.State is SyncItemState.Conflict ? c.Th.Warning : c.Th.TextDim);
	}

	private void OpenSyncItemMenu(UiContext c, SyncView view, SyncItemStatus item, PointI at)
	{
		string Here(string path) => Path.Combine(view.Now.WorkspaceFolder, path.Replace('/', Path.DirectorySeparatorChar));
		_explorerItems.Clear();
		if (File.Exists(Here(item.RelativePath)))
			AddItem("Open", () => OpenFiles([Here(item.RelativePath)]));
		if (item.ConflictCopy is { Length: > 0 } copy && File.Exists(Here(copy)))
			AddItem("Open the Server's Version", () => OpenFiles([Here(copy)]));
		AddItem("Show in Folder", () => Host.OpenFolder(FolderOf(Here(item.RelativePath))));
		AddItem("Copy Name", () => CopyOut(item.Name));
		ShowItems(c, at);
	}

	private void DrawSyncActivity(UiContext c, RectI r, SyncView view)
	{
		var now = view.Now;
		OneLine(c, RectI.From(r.Min.X, r.Min.Y, r.Max.X, r.Min.Y + c.Dp(18)), StateOf(view) + CurrentOf(now), c.Metrics.BodySize, c.Th.Text);
		OneLine(c, RectI.From(r.Min.X, r.Min.Y + c.Dp(18), r.Max.X, r.Min.Y + c.Dp(36)), string.Create(CultureInfo.InvariantCulture, $"{now.QueuedFolders} folders and {now.QueuedDownloads} downloads wait"), c.Metrics.SmallSize, c.Th.TextDim);
		var held = view.LogHeld;
		DrawLog(c, RectI.From(r.Min.X, r.Min.Y + c.Dp(42), r.Max.X, r.Max.Y), "sync." + view.Server, [.. now.Log.Select(LogLine)], view.LogScroll, ref held, line => SyncInk(c, line));
		view.LogHeld = held;
	}

	/// <summary>A line of the sync log with its time as the user wants to see times.</summary>
	private string LogLine(string line) => !Clock24 && line.Length > 8 && TimeOnly.TryParseExact(line[..8], "HH:mm:ss", CultureInfo.InvariantCulture, DateTimeStyles.None, out var time) ? time.ToString("hh:mm:ss tt", CultureInfo.InvariantCulture) + line[8..] : line;

	private static Rgba SyncInk(UiContext c, string line)
	{
		bool Has(params string[] words) => Array.Exists(words, word => line.Contains(word, StringComparison.OrdinalIgnoreCase));
		return Has("failed", "unable", "error", "could not") ? c.Th.Error : Has("conflict") ? c.Th.Warning : Has("downloaded", "uploaded", "committed") ? c.Th.Success : Has("started", "stopped", "watching") ? c.Th.Accent : c.Th.Text;
	}
}
