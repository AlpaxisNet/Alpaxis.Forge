using System;
using System.IO;
using System.Threading.Tasks;
using Alpaxis.Forge.Protocol.Session;
using Alpaxis.Forge.Remote;
using Alpaxis.Forge.Scripts;
using Alpaxis.Forge.Text;

namespace Alpaxis.Forge.UI.App;

/// <summary>Opens scripts and texts in a program of the user and saves to the server what is saved there.</summary>
public sealed partial class ForgeEditor
{
	private static readonly string[] ExternalScopes = ["off", "scripts", "text"];
	private static readonly string[] ExternalScopeNames = ["Only when I ask for it", "Scripts of a server", "Scripts and texts of a server"];

	private string ExternalFolder => Path.Combine(Logins!.Folder, Shared["externaleditorworkspace"]);

	/// <summary>Where a script or text of a server has its file for the external editor; null for all others.</summary>
	private static (string Server, string Category, string Name)? ExternalPlace(ScriptDoc sd)
	{
		if (sd.Remote is { } script)
			return script.Kind switch
			{
				ScriptKind.Weapon => (sd.Server, "weapons", script.Name),
				ScriptKind.Class => (sd.Server, "classes", script.Name),
				_ => (sd.Server, "npcs", FormattableString.Invariant($"{script.Id}_{(script.Name != "" ? script.Name : script.Id)}")),
			};
		if (!ServerPath.TryParse(sd.Path, out var server, out var file) || ServerTexts.IsFixed(file))
			return null;
		return file switch
		{
			ServerTexts.Options => (server, "text", "serveroptions.txt"),
			ServerTexts.Flags => (server, "text", "serverflags.txt"),
			ServerTexts.Folders => (server, "text", "folderconfig.txt"),
			_ => ServerTexts.NpcOf(file) is { } npc ? (server, "npcflags", FormattableString.Invariant($"npc_{npc}_flags.txt")) : null,
		};
	}

	private bool CanOpenExternal(ScriptDoc sd) => Host.CanChooseFolder && sd.Owner is null && ((Logins is not null && ExternalPlace(sd) is not null) || Path.IsPathRooted(sd.Path));

	/// <summary>Opens a script or text that was just opened in the external editor too when the options say so.</summary>
	private void FollowExternal(Doc doc)
	{
		if (doc.Script is { } sd && Logins is not null && ExternalPlace(sd) is not null && Host.CanChooseFolder && ExternalFile.Covers(Shared["externaleditorscope"], sd.Remote is not null))
			OpenExternal(doc);
	}

	/// <summary>Opens a script or text in the external editor.</summary>
	private void OpenExternal(Doc doc)
	{
		if (doc.Script is not { } sd)
			return;
		if (ExternalPlace(sd) is not var (server, category, name))
		{
			Fire(() => StartExternal(sd.Path));
			return;
		}
		Fire(async () =>
		{
			var path = ExternalFile.PathFor(ExternalFolder, server, category, name);
			if (sd.External is null && await ExternalFile.ReadAsync(path).ConfigureAwait(true) is { Length: > 0 } there && there != sd.Editor.Text)
				AskConfirm($"{GoPath.Base(path)} was edited in the external editor before and holds another text. Go on with that text? With No it is replaced, and kept as {GoPath.Base(ExternalFile.BeforeOf(path))}.", false, () => Fire(() =>
				{
					PutText(doc, sd, there);
					return BeginExternal(doc, sd, path);
				}), () => Fire(() => BeginExternal(doc, sd, path)));
			else
				await BeginExternal(doc, sd, path).ConfigureAwait(true);
		});
	}

	private async Task BeginExternal(Doc doc, ScriptDoc sd, string path)
	{
		if (sd.External is null)
		{
			var file = await ExternalFile.OpenAsync(path, sd.Editor.Text, text =>
			{
				PutText(doc, sd, text);
				Host.RequestFrame();
				var done = new TaskCompletionSource<bool>();
				Fire(async () =>
				{
					try
					{
						done.SetResult(await TrySaveTextAsync(doc, sd, false).ConfigureAwait(true));
					}
					finally
					{
						done.TrySetResult(false);
					}
				});
				return done.Task;
			}, line =>
			{
				_status = line;
				TabOf(sd)?.Connection.Report(line);
				Host.RequestFrame();
			}).ConfigureAwait(true);
			if (sd.External is not null || !Docs.Contains(doc))
				file.Dispose();
			else
				sd.External = file;
		}
		if (Docs.Contains(doc))
			await StartExternal(path).ConfigureAwait(true);
	}

	private async Task StartExternal(string path)
	{
		await Host.OpenFileAsync(path, ExternalFile.CommandLine(Shared["externaleditorcommand"], path)).ConfigureAwait(true);
		_status = GoPath.Base(path) + " is open in the external editor; what you save there is saved here";
		Host.RequestFrame();
	}

	/// <summary>Replaces the text of a tab in one step that can be undone.</summary>
	private static void PutText(Doc doc, ScriptDoc script, string text)
	{
		var state = script.Editor;
		if (text == state.Text)
			return;
		state.Editor.Replace(0, state.Text.Length, text, false);
		state.Tokens = script.Plain ? TextColors(script.Path, text) : ScriptHighlighter.Highlight(text);
		script.Dirty = true;
		doc.Title = "*" + NameOf(doc);
	}
}
