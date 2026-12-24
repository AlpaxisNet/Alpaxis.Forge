using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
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
	private readonly InputState _backupFolder = new();
	private readonly ScrollState _backupScroll = new();
	private readonly List<string> _backupLog = [];
	private ServerBackupProgress _backupProgress = new();
	private CancellationTokenSource? _backupStop;
	private string _backupServer = "";
	private bool _backupHeld;

	/// <summary>Whether the window that backs up a server is open.</summary>
	public bool ShowBackup { get; set; }

	/// <summary>Whether a server is being backed up.</summary>
	public bool BackupRuns => _backupStop is not null;

	/// <summary>The folders servers were backed up to, by server.</summary>
	public Dictionary<string, string> BackupFolders { get; } = [];

	private void OpenBackup()
	{
		if (_server is not { } server)
			return;
		CloseModals();
		ShowBackup = true;
		if (BackupRuns || _backupServer == server.Name)
			return;
		_backupServer = server.Name;
		(_backupProgress, _backupHeld) = (new ServerBackupProgress(), false);
		_backupLog.Clear();
		Logins?.LoadOptions();
		_backupFolder.SetText(BackupFolders.TryGetValue(server.Name, out var known) ? known : DefaultBackupFolder(server.Name));
	}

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

	private void StartBackup()
	{
		if (BackupRuns || _server is not { } server || server.Name != _backupServer)
			return;
		var folder = _backupFolder.Text.Trim();
		if (!Path.IsPathFullyQualified(folder))
		{
			LogBackup("Choose the folder for the backup first.");
			return;
		}
		if (!BackupFolders.TryGetValue(server.Name, out var known) || known != folder)
		{
			BackupFolders[server.Name] = folder;
			SaveSettings();
		}
		(_backupProgress, _backupHeld) = (new ServerBackupProgress(), false);
		var stop = _backupStop = new CancellationTokenSource();
		server.BackingUp = true;
		Fire(async () =>
		{
			try
			{
				var backup = new ServerBackup(server.Tools.Session, folder);
				backup.LogLine += (_, line) => LogBackup(line.Text);
				backup.ProgressChanged += (_, progress) =>
				{
					_backupProgress = progress.Value;
					Host.RequestFrame();
				};
				var result = await backup.RunAsync(stop.Token).ConfigureAwait(true);
				_status = result.Message;
				if (!ShowBackup)
					server.Report(result.Message);
			}
			finally
			{
				_backupStop = null;
				server.BackingUp = false;
				stop.Dispose();
				Host.RequestFrame();
			}
		});
	}

	private void LogBackup(string line)
	{
		_backupLog.Add(line);
		if (_backupLog.Count > BackupLines)
			_backupLog.RemoveRange(0, _backupLog.Count - BackupLines);
		Host.RequestFrame();
	}

	/// <summary>Does something at once when no backup runs, else after the user agreed to stop it.</summary>
	private void AskToStopBackup(string what, Action act)
	{
		if (BackupRuns)
			AskConfirm($"{_backupServer} is being backed up. {what} anyway? The next backup goes on where this one stopped.", false, act);
		else
			act();
	}

	private string BackupCounts()
	{
		var p = _backupProgress;
		static string Bytes(long count) => count < 1 << 20 ? (count / 1024.0).ToString("0.#", CultureInfo.InvariantCulture) + " KB" : count < 1 << 30 ? (count / 1048576.0).ToString("0.#", CultureInfo.InvariantCulture) + " MB" : (count / 1073741824.0).ToString("0.##", CultureInfo.InvariantCulture) + " GB";
		return string.Create(CultureInfo.InvariantCulture, $"{p.Saved} saved · {p.UpToDate} up to date{(p.Skipped > 0 ? $" · {p.Skipped} left out" : "")}{(p.Failed > 0 ? $" · {p.Failed} failed" : "")}{(p.BytesSaved > 0 ? " · " + Bytes(p.BytesSaved) : "")}");
	}

	private void DrawBackup(UiContext c, RectI window)
	{
		ModalBlockOnly(c, window);
		var r = Centered(window, c.Dp(680), c.Dp(520));
		c.MarkRect("backup", r);
		c.FillRounded(r, c.Dp(8), c.Th.DialogBg);
		c.StrokeRounded(r, c.Dp(8), 1, c.Th.BorderHover, c.Th.DialogBg);
		var (left, right) = (r.Min.X + c.Dp(18), r.Max.X - c.Dp(18));
		c.TextMid(RectI.From(left, r.Min.Y + c.Dp(12), right, r.Min.Y + c.Dp(36)), "Back up " + _backupServer, 15, c.Th.Text, TextAlign.Start);
		var y = r.Min.Y + c.Dp(40);
		foreach (var line in c.WrapFast("Downloads every file your account may read. Another backup into the same folder only fetches what changed; the replaced files are kept in " + ServerBackup.EarlierCopiesFolder + ", and nothing is deleted.", c.Metrics.SmallSize, c.Metrics.FontName, right - left))
		{
			c.TextMid(RectI.From(left, y, right, y + c.Dp(17)), line, c.Metrics.SmallSize, c.Th.TextDim, TextAlign.Start);
			y += c.Dp(17);
		}
		y += c.Dp(10);
		var open = RectI.From(right - c.Dp(64), y, right, y + c.Dp(28));
		var choose = RectI.From(open.Min.X - c.Dp(92), y, open.Min.X - c.Dp(6), y + c.Dp(28));
		var folder = RectI.From(left, y, choose.Min.X - c.Dp(8), y + c.Dp(28));
		c.MarkRect("backup.folder", folder);
		if (BackupRuns)
			OneLine(c, folder, _backupFolder.Text, c.Metrics.BodySize, c.Th.Text);
		else
			c.Input(_backupFolder, folder, "", "The folder for the backup");
		c.MarkRect("backup.choose", choose);
		c.MarkRect("backup.open", open);
		if (c.Button(Bs("backup.choose"), choose, "Choose...", new ButtonOptions { Kind = ButtonKind.Dialog, Disabled = BackupRuns }))
			Fire(async () =>
			{
				if (await Host.PickFolderAsync().ConfigureAwait(true) is { } picked)
					_backupFolder.SetText(picked);
			});
		if (c.Button(Bs("backup.open"), open, "Open", new ButtonOptions { Kind = ButtonKind.Dialog, Disabled = !Directory.Exists(_backupFolder.Text.Trim()) }))
			Host.OpenFolder(_backupFolder.Text.Trim());
		y = folder.Max.Y + c.Dp(14);
		var bar = RectI.From(left, y, right, y + c.Dp(8));
		c.FillRounded(bar, c.Dp(4), c.Th.PanelDark);
		var (done, total) = (_backupProgress.FoldersDone, _backupProgress.FoldersTotal);
		if (total > 0 && done > 0)
			c.FillRounded(RectI.From(bar.Min.X, bar.Min.Y, bar.Min.X + Math.Max(c.Dp(8), (int)((long)bar.Dx * Math.Min(done, total) / total)), bar.Max.Y), c.Dp(4), c.Th.Accent);
		y = bar.Max.Y + c.Dp(6);
		var counts = BackupCounts();
		var wide = c.Measure(counts, c.Metrics.SmallSize, c.Metrics.FontName, 1 << 20, TextAlign.Start).X;
		OneLine(c, RectI.From(left, y, right - wide - c.Dp(14), y + c.Dp(18)), _backupProgress.Phase, c.Metrics.SmallSize, c.Th.Text);
		c.TextMid(RectI.From(right - wide - 4, y, right, y + c.Dp(18)), counts, c.Metrics.SmallSize, c.Th.TextDim, TextAlign.End);
		var log = RectI.From(left, y + c.Dp(26), right, r.Max.Y - c.Dp(54));
		c.MarkRect("backup.log", log);
		c.Fill(log, c.Th.PanelDark);
		c.Stroke(log, 1, c.Th.Border);
		var height = c.Dp(16);
		var content = _backupLog.Count * height + c.Dp(8);
		var limit = Math.Max(0, content - log.Dy);
		_backupScroll.Offset = Clamp((_backupHeld ? _backupScroll.Offset : limit) + Area("backup.scroll").UpdateScroll(c.Frame, log), 0, limit);
		ScrollBar(c, "backup.bar", log, _backupScroll, content, false);
		_backupHeld = _backupScroll.Offset < limit;
		c.WithClip(RectI.From(log.Min.X + 1, log.Min.Y + 1, log.Max.X - c.BarWidth, log.Max.Y - 1), () =>
		{
			for (var index = _backupScroll.Offset / height; index < _backupLog.Count; index++)
			{
				var top = log.Min.Y + c.Dp(4) + index * height - _backupScroll.Offset;
				if (top > log.Max.Y)
					break;
				var line = _backupLog[index];
				var failed = line.StartsWith("Could not", StringComparison.Ordinal) || line.StartsWith("Refused", StringComparison.Ordinal) || line.StartsWith("The backup failed", StringComparison.Ordinal);
				c.TextMid(RectI.From(log.Min.X + c.Dp(8), top, log.Min.X + 4000, top + height), line, c.Metrics.SmallSize, failed ? c.Th.Error : c.Th.Text, TextAlign.Start);
			}
		});
		var foot = r.Max.Y - c.Dp(42);
		var close = RectI.From(right - c.Dp(84), foot, right, foot + c.Dp(28));
		var go = RectI.From(close.Min.X - c.Dp(136), foot, close.Min.X - c.Dp(8), foot + c.Dp(28));
		c.MarkRect("backup.close", close);
		c.MarkRect("backup.go", go);
		if (c.Button(Bs("backup.close"), close, BackupRuns ? "Hide" : "Close", new ButtonOptions { Kind = ButtonKind.Dialog }))
			ShowBackup = false;
		if (BackupRuns && c.Button(Bs("backup.stop"), go, "Stop", new ButtonOptions { Kind = ButtonKind.Dialog, Disabled = _backupStop!.IsCancellationRequested }))
			_backupStop!.Cancel();
		else if (!BackupRuns && c.Button(Bs("backup.start"), go, "Start backup", new ButtonOptions { Kind = ButtonKind.Dialog, Bold = true, Disabled = _server is not { IsOpen: true } }))
			StartBackup();
	}
}
