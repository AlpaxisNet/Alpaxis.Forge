using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Alpaxis.Forge.Geometry;
using Alpaxis.Forge.Remote;
using Alpaxis.Forge.Remote.Backup;
using Alpaxis.Forge.Remote.Tools;
using Alpaxis.Forge.UI.Toolkit;

namespace Alpaxis.Forge.UI.App;

public sealed partial class ForgeEditor
{
	private const int BackupLines = 5000;
	private readonly Dictionary<string, BackupView> _backups = new(StringComparer.OrdinalIgnoreCase);

	/// <summary>The backup of a server, as its page shows it.</summary>
	private sealed class BackupView(string server)
	{
		public string Server { get; } = server;
		public InputState Folder { get; } = new();
		public ScrollState Scroll { get; } = new();
		public List<string> Log { get; } = [];
		public ServerBackupProgress Progress { get; set; } = new();
		public CancellationTokenSource? Stop { get; set; }
		public bool Held { get; set; }
	}

	/// <summary>Whether a server is being backed up.</summary>
	public bool BackupRuns => _backups.Values.Any(backup => backup.Stop is not null);

	/// <summary>The folders servers were backed up to, by server.</summary>
	public Dictionary<string, string> BackupFolders { get; } = [];

	private BackupView BackupViewOf(string server)
	{
		if (_backups.TryGetValue(server, out var known))
			return known;
		var view = _backups[server] = new BackupView(server);
		Logins?.LoadOptions();
		view.Folder.SetText(BackupFolders.TryGetValue(server, out var folder) ? folder : DefaultBackupFolder(server));
		return view;
	}

	/// <summary>How far the backup of a server is; null when none runs.</summary>
	private int? BackupPercent(string server) => _backups.TryGetValue(server, out var view) && view.Stop is not null ? view.Progress.FoldersTotal == 0 ? 0 : 100 * Math.Min(view.Progress.FoldersDone, view.Progress.FoldersTotal) / view.Progress.FoldersTotal : null;

	/// <summary>The folder Remote Control uses for the backup of a server.</summary>
	private string DefaultBackupFolder(string server)
	{
		var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
		var set = Logins?.Option("downloadfolder") is { Length: > 0 } chosen ? chosen : "downloads";
		if (set == "~" || set.StartsWith("~/", StringComparison.Ordinal) || set.StartsWith("~\\", StringComparison.Ordinal))
			set = Path.Combine(home, set[1..].TrimStart('/', '\\'));
		var name = string.Concat(server.Split(Path.GetInvalidFileNameChars())).Trim(' ', '.');
		return Path.GetFullPath(Path.Combine(Logins?.Folder ?? home, set, (SafePath.IsSafeSegment(name, out _) ? name : "Server") + " backup"));
	}

	private void StartBackup(BackupView view)
	{
		if (view.Stop is not null || ServerNamed(view.Server) is not { } server)
			return;
		var folder = view.Folder.Text.Trim();
		if (!Path.IsPathFullyQualified(folder))
		{
			LogBackup(view, "Choose the folder for the backup first.");
			return;
		}
		if (SyncsFiles(server.Name))
		{
			LogBackup(view, "The files are being synchronised. Stop the sync first.");
			return;
		}
		if (!BackupFolders.TryGetValue(server.Name, out var known) || known != folder)
		{
			BackupFolders[server.Name] = folder;
			SaveSettings();
		}
		(view.Progress, view.Held) = (new ServerBackupProgress(), false);
		var stop = view.Stop = new CancellationTokenSource();
		server.BackingUp = true;
		Fire(async () =>
		{
			try
			{
				var backup = new ServerBackup(server.Tools.Session, folder);
				backup.LogLine += (_, line) => LogBackup(view, line.Text);
				backup.ProgressChanged += (_, progress) =>
				{
					view.Progress = progress.Value;
					Host.RequestFrame();
				};
				var result = await backup.RunAsync(stop.Token).ConfigureAwait(true);
				_status = result.Message;
				if (!PanelShown("sync", view.Server))
					server.Report(result.Message);
			}
			finally
			{
				view.Stop = null;
				server.BackingUp = false;
				stop.Dispose();
				Host.RequestFrame();
			}
		});
	}

	private void LogBackup(BackupView view, string line)
	{
		view.Log.Add(line);
		if (view.Log.Count > BackupLines)
			view.Log.RemoveRange(0, view.Log.Count - BackupLines);
		Host.RequestFrame();
	}

	/// <summary>Does something at once when no backup runs, else after the user agreed to stop it.</summary>
	/// <param name="what">What the user wants to do.</param>
	/// <param name="act">Does it.</param>
	/// <param name="server">The server it ends the connection to; empty when it ends all.</param>
	private void AskToStopBackup(string what, Action act, string server = "")
	{
		var running = _backups.Values.Where(view => view.Stop is not null && (server == "" || server == view.Server)).Select(view => view.Server).ToList();
		if (running.Count > 0)
			AskConfirm($"{string.Join(" and ", running)} {(running.Count == 1 ? "is" : "are")} being backed up. {what} anyway? The next backup goes on from there.", false, act);
		else
			act();
	}

	private static string BackupCounts(ServerBackupProgress p)
	{
		static string Bytes(long count) => count < 1 << 20 ? (count / 1024.0).ToString("0.#", CultureInfo.InvariantCulture) + " KB" : count < 1 << 30 ? (count / 1048576.0).ToString("0.#", CultureInfo.InvariantCulture) + " MB" : (count / 1073741824.0).ToString("0.##", CultureInfo.InvariantCulture) + " GB";
		return string.Create(CultureInfo.InvariantCulture, $"{p.Saved} saved · {p.UpToDate} up to date{(p.Skipped > 0 ? $" · {p.Skipped} left out" : "")}{(p.Failed > 0 ? $" · {p.Failed} failed" : "")}{(p.BytesSaved > 0 ? " · " + Bytes(p.BytesSaved) : "")}");
	}

	private void DrawBackup(UiContext c, RectI r, BackupView view)
	{
		var runs = view.Stop is not null;
		var (left, right) = (r.Min.X + c.Dp(12), r.Max.X - c.Dp(12));
		var y = r.Min.Y + c.Dp(10);
		foreach (var line in c.WrapFast("Copies every file your account may read, once. The next backup into the same folder only fetches what changed; replaced files are kept in " + ServerBackup.EarlierCopiesFolder + ", and nothing is deleted.", c.Metrics.SmallSize, c.Metrics.FontName, right - left))
		{
			c.TextMid(RectI.From(left, y, right, y + c.Dp(17)), line, c.Metrics.SmallSize, c.Th.TextDim, TextAlign.Start);
			y += c.Dp(17);
		}
		y += c.Dp(8);
		var go = RectI.From(right - c.Dp(104), y, right, y + c.Dp(26));
		var open = RectI.From(go.Min.X - c.Dp(70), y, go.Min.X - c.Dp(6), go.Max.Y);
		var choose = RectI.From(open.Min.X - c.Dp(92), y, open.Min.X - c.Dp(6), go.Max.Y);
		var folder = RectI.From(left, y, choose.Min.X - c.Dp(8), go.Max.Y);
		c.MarkRect("backup.folder", folder);
		c.MarkRect("backup.choose", choose);
		c.MarkRect("backup.open", open);
		c.MarkRect("backup.go", go);
		if (runs)
			OneLine(c, folder, view.Folder.Text, c.Metrics.BodySize, c.Th.Text);
		else
			c.Input(view.Folder, folder, "", "The folder for the backup");
		if (c.Button(Bs("backup.choose"), choose, "Choose...", new ButtonOptions { Kind = ButtonKind.Dialog, Disabled = runs }))
			Fire(async () =>
			{
				if (await Host.PickFolderAsync().ConfigureAwait(true) is { } picked)
					view.Folder.SetText(picked);
			});
		if (c.Button(Bs("backup.open"), open, "Open", new ButtonOptions { Kind = ButtonKind.Dialog, Disabled = !Directory.Exists(view.Folder.Text.Trim()) }))
			Host.OpenFolder(view.Folder.Text.Trim());
		if (runs && c.Button(Bs("backup.stop"), go, "Stop", new ButtonOptions { Kind = ButtonKind.Dialog, Disabled = view.Stop!.IsCancellationRequested }))
			view.Stop!.Cancel();
		else if (!runs && c.Button(Bs("backup.start"), go, "Start backup", new ButtonOptions { Kind = ButtonKind.Dialog, Bold = true, Disabled = ServerNamed(view.Server) is not { IsOpen: true } }))
			StartBackup(view);
		var bar = RectI.From(left, go.Max.Y + c.Dp(12), right, go.Max.Y + c.Dp(20));
		c.Fill(bar, c.Th.PanelDark);
		var (done, total) = (view.Progress.FoldersDone, view.Progress.FoldersTotal);
		if (total > 0 && done > 0)
			c.Fill(RectI.From(bar.Min.X, bar.Min.Y, bar.Min.X + (int)((long)bar.Dx * Math.Min(done, total) / total), bar.Max.Y), c.Th.Accent);
		y = bar.Max.Y + c.Dp(6);
		var counts = BackupCounts(view.Progress);
		var wide = c.Measure(counts, c.Metrics.SmallSize, c.Metrics.FontName, 1 << 20, TextAlign.Start).X;
		OneLine(c, RectI.From(left, y, right - wide - c.Dp(14), y + c.Dp(18)), view.Progress.Phase, c.Metrics.SmallSize, c.Th.Text);
		c.TextMid(RectI.From(right - wide - 4, y, right, y + c.Dp(18)), counts, c.Metrics.SmallSize, c.Th.TextDim, TextAlign.End);
		var held = view.Held;
		DrawLog(c, RectI.From(left, y + c.Dp(26), right, r.Max.Y - c.Dp(12)), "backup." + view.Server, view.Log, view.Scroll, ref held);
		view.Held = held;
	}
}
