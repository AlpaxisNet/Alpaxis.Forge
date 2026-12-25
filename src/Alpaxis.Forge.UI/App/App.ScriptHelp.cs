using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Alpaxis.Forge.Geometry;
using Alpaxis.Forge.Protocol.Session;
using Alpaxis.Forge.Remote;
using Alpaxis.Forge.Remote.Intelligence;
using Alpaxis.Forge.Scripting;
using Alpaxis.Forge.Scripting.Intelligence;
using Alpaxis.Forge.Scripting.Semantics;
using Alpaxis.Forge.Theme;
using Alpaxis.Forge.UI.Toolkit;

namespace Alpaxis.Forge.UI.App;

public sealed partial class ForgeEditor
{
	private const string UsageStore = "completions.json";
	private const int TypingLimit = 16 * 1024;
	private const int AskedLimit = 128 * 1024;
	private static readonly TimeSpan CheckDelay = TimeSpan.FromMilliseconds(EditorLimits.AnalysisDelayMilliseconds);
	private static readonly TimeSpan SweepInterval = TimeSpan.FromMilliseconds(500);
	private static readonly TimeSpan ReadingTime = TimeSpan.FromSeconds(6);
	private ApiDefinitionSet _api = ApiDefinitionSet.BuiltInOnly;
	private CompletionUsage? _usage;
	private int _helpVersion;

	private CompletionUsage Usage => _usage ??= Host.ReadStore(UsageStore) is { } kept ? CompletionUsage.FromJson(Encoding.UTF8.GetString(kept)) : new CompletionUsage();

	/// <summary>Uses a downloaded list of the script functions for the script help.</summary>
	private void UseReference(byte[] data)
	{
		_api = ApiDefinitionSet.CreateWithAlpaxis(ApiDefinitionParser.Parse(data));
		_helpVersion++;
	}

	/// <summary>Follows the scripts of a server for the script help until the connection ends.</summary>
	private void KeepScriptHelp(ServerTab tab) => Fire(async () =>
	{
		var server = tab.Connection;
		server.Classes.Changed += (_, _) =>
		{
			_helpVersion++;
			Host.RequestFrame();
		};
		while (_servers.Contains(tab))
		{
			PublishScripts(tab);
			server.Classes.Sweep();
			server.Rest(DateTime.UtcNow - _lastInput);
			await Task.Delay(SweepInterval).ConfigureAwait(true);
		}
		_helpVersion++;
	});

	private void PublishScripts(ServerTab tab)
	{
		var server = tab.Connection;
		var open = new HashSet<ServerScript>();
		foreach (var doc in Shared.On("lsplivetext") ? Docs : [])
		{
			if (doc.Script is not { Remote: { } remote } sd || sd.Server != server.Name)
				continue;
			open.Add(remote);
			server.OpenScripts.Publish(remote.Kind, remote.Name, remote.Id, sd.Editor.Text);
		}
		foreach (var closed in tab.Published.Except(open).ToList())
			server.OpenScripts.Remove(closed.Kind, closed.Name, closed.Id);
		tab.Published.Clear();
		tab.Published.UnionWith(open);
	}

	/// <summary>The scripts of the server the help reads; null when there are none or the options say no.</summary>
	private ServerClassIndex? HelpClasses(ScriptDoc sd) => Shared.On("lspclasses") ? TabOf(sd)?.Connection.Classes : null;

	/// <summary>What the script help knows of a script right now; null while a long script is still being read.</summary>
	private IntelligenceContext? HelpContext(ScriptDoc sd, bool asked)
	{
		var assist = sd.Assist;
		var editor = sd.Editor.Editor;
		if (assist.ModelVersion != editor.Version)
		{
			if (editor.Text.Length > (asked ? AskedLimit : TypingLimit))
				return null;
			assist.Model = ScriptModel.Build(editor.Text);
			assist.ModelVersion = editor.Version;
		}
		return assist.Model is null ? null : new IntelligenceContext(assist.Model, _api, HelpClasses(sd) ?? (IClassSource)NoClassSource.Instance, (Shared.On("lspfinders") ? TabOf(sd)?.Connection.Names : null) ?? (IGameNames)NoGameNames.Instance, Shared.On("lspusageranking") ? Usage : null);
	}

	/// <summary>Checks the script a moment after its last change, and again when the server's scripts arrived.</summary>
	private void KeepChecked(UiContext c, ScriptDoc sd)
	{
		var assist = sd.Assist;
		var version = sd.Editor.Editor.Version;
		if (assist.Seen != (version, _helpVersion))
		{
			var arrived = assist.Seen.Version == version;
			assist.Seen = (version, _helpVersion);
			assist.Due = c.Frame.Now + CheckDelay;
			assist.Waiting = true;
			if (arrived)
				Arrived(sd, c.Frame.Now);
		}
		if (!assist.Waiting)
			return;
		if (c.Frame.Now < assist.Due)
		{
			c.Invalidate();
			return;
		}
		assist.Waiting = false;
		LoadReference();
		Check(sd);
	}

	/// <summary>Asks again for what is shown, because the server's scripts say more now.</summary>
	private void Arrived(ScriptDoc sd, DateTime now)
	{
		var assist = sd.Assist;
		var editor = sd.Editor.Editor;
		if (assist.Found is not null)
			Suggest(sd, assist.Trigger, false, assist.Selected);
		if (assist.Call is not null)
			FindCall(sd);
		if (assist.Wanted is not { } wanted)
			return;
		if (wanted.Version == editor.Version && wanted.Caret == editor.Caret && now < wanted.Until)
			GoToDefinition(sd, wanted.Offset, now);
		else
			assist.Wanted = null;
	}

	private void Check(ScriptDoc sd) => Fire(async () =>
	{
		var assist = sd.Assist;
		var editor = sd.Editor.Editor;
		assist.Checking?.Cancel();
		var checking = assist.Checking = new CancellationTokenSource();
		var token = checking.Token;
		var (text, version, api) = (editor.Text, editor.Version, _api);
		var known = assist.ModelVersion == version ? assist.Model : null;
		var index = HelpClasses(sd);
		var (checks, references, hints) = (Shared.On("scriptdiagnostics"), Shared.On("lspreferences"), Shared.On("lspparamhints"));
		var classes = index?.Snapshot();
		try
		{
			var (model, problems, names) = await Task.Run(() =>
			{
				var read = known ?? (EditorLimits.IsLargeContent(text) ? null : ScriptModel.Build(text, token));
				var context = read is null ? null : new IntelligenceContext(read, api, classes ?? (IClassSource)NoClassSource.Instance, NoGameNames.Instance);
				IReadOnlyList<ParameterHint> shown = hints && context is not null ? ParameterHints.Compute(context, token) : [];
				if (!checks)
					return (read, [], shown);
				var options = DiagnosticsOptions.ForDefinitions(api.RemoteLoaded ? api : null, true);
				return (read, Gs2Diagnostics.Analyze(text, context is null || !references ? options : options with { References = context }), shown);
			}, token).ConfigureAwait(true);
			if (token.IsCancellationRequested || editor.Version != version)
				return;
			assist.Model = model;
			assist.ModelVersion = version;
			assist.Problems = problems;
			sd.Editor.Hints = [.. names.Select(name => new CodeHint(name.Offset, name.Text))];
			Mark(sd);
			if (model is not null)
				index?.Prefetch(model.Joins.Select(join => join.ClassName));
			if (assist.Later is { } later && later.Caret == editor.Caret)
				Suggest(sd, later.Trigger, later.Members);
			assist.Later = null;
		}
		catch (OperationCanceledException) when (token.IsCancellationRequested)
		{
			return;
		}
		finally
		{
			if (assist.Checking == checking)
				assist.Checking = null;
			checking.Dispose();
			if (classes is not null)
				index!.RequestMissing(classes);
			Host.RequestFrame();
		}
	});

	private void Mark(ScriptDoc sd) => sd.Editor.Marks = [.. sd.Assist.Problems.Select(problem => new CodeMark(problem.Start, problem.End, ProblemColor(problem.Severity), (int)problem.Severity, $"{problem.Severity}: {problem.Message}"))];

	private Rgba ProblemColor(DiagnosticSeverity severity) => severity switch
	{
		DiagnosticSeverity.Error => Theme.Error,
		DiagnosticSeverity.Warning => Theme.Warning,
		_ => Theme.Accent.WithAlpha(0xb0),
	};

	/// <summary>Moves the marks behind an edit along with their text until the script is checked again.</summary>
	private void ShiftProblems(ScriptDoc sd, int caretBefore, int lengthBefore)
	{
		var assist = sd.Assist;
		var editor = sd.Editor.Editor;
		var delta = editor.Text.Length - lengthBefore;
		if (assist.Problems.Count == 0 || delta == 0)
			return;
		var from = Math.Min(caretBefore, editor.Caret);
		assist.Problems = [.. assist.Problems.Where(problem => problem.End <= from || problem.Start >= from - Math.Min(0, delta)).Select(problem => problem.Start >= from && problem.End > from ? problem with { Start = problem.Start + delta } : problem)];
		Mark(sd);
	}

	/// <summary>Selects the next problem behind the caret, or the first one.</summary>
	private static void NextProblem(ScriptDoc sd)
	{
		var problems = sd.Assist.Problems;
		if (problems.Count == 0)
			return;
		var caret = sd.Editor.Editor.SelectionStart;
		var next = problems.OrderBy(problem => problem.Start).FirstOrDefault(problem => problem.Start > caret) ?? problems.MinBy(problem => problem.Start)!;
		sd.Editor.Editor.Select(next.Start, next.End);
		sd.Assist.Note = next.HoverText;
	}

	/// <summary>Shows how many mistakes there are, and the message for the caret; a click goes to the next one.</summary>
	private void DrawProblems(UiContext c, RectI status, ScriptDoc sd, int? from = null)
	{
		var assist = sd.Assist;
		var right = status.Max.X - c.Dp(80);
		foreach (var (severity, one) in new[] { (DiagnosticSeverity.Info, "note"), (DiagnosticSeverity.Warning, "warning"), (DiagnosticSeverity.Error, "error") })
		{
			var count = assist.Problems.Count(problem => problem.Severity == severity);
			if (count == 0)
				continue;
			var text = count.ToString(System.Globalization.CultureInfo.InvariantCulture) + " " + one + (count == 1 ? "" : "s");
			var place = RectI.From(right - c.Measure(text, c.Metrics.SmallSize, c.Metrics.FontName, 1 << 20, TextAlign.Start).X - c.Dp(12), status.Min.Y, right, status.Max.Y);
			var info = Area(sd.Window + "scriptProblems:" + one).Update(c.Frame, place, PointerCursor.Pointer);
			c.MarkRect("scriptProblems:" + one, place);
			c.TextMid(place, text, c.Metrics.SmallSize, info.Hover ? c.Th.Text : ProblemColor(severity), TextAlign.Start);
			if (info.Clicked)
				NextProblem(sd);
			right = place.Min.X;
		}
		var caret = sd.Editor.Editor.Caret;
		var here = assist.Note != "" ? assist.Note : assist.Problems.FirstOrDefault(problem => problem.Start <= caret && problem.End >= caret)?.Message ?? "";
		if (here != "")
			OneLine(c, RectI.From(from ?? status.Min.X + status.Dx / 2 - c.Dp(120), status.Min.Y, right - c.Dp(12), status.Max.Y), here.ReplaceLineEndings(" "), c.Metrics.SmallSize, c.Th.TextDim);
	}

	private static (DefinitionKind Kind, string Name) IdentityOf(ScriptDoc sd) => sd.Remote is not { } remote ? (DefinitionKind.ScriptSymbol, "") : (remote.Kind switch
	{
		ScriptKind.Weapon => DefinitionKind.Weapon,
		ScriptKind.Class => DefinitionKind.Class,
		_ => DefinitionKind.Npc,
	}, remote.Name);

	/// <summary>Goes to where the name at an offset is declared, in this script or in another one of the server.</summary>
	private void GoToDefinition(ScriptDoc sd, int offset, DateTime now)
	{
		var assist = sd.Assist;
		var editor = sd.Editor.Editor;
		if (!Shared.On("lspdefinition"))
			return;
		assist.Found = null;
		if (HelpContext(sd, true) is not { } context)
		{
			assist.Note = "The script is still being read.";
			return;
		}
		if (Navigation.Definition(context, offset) is { } target)
		{
			assist.Wanted = null;
			assist.Note = "";
			ShowTarget(sd, target);
			return;
		}
		if (assist.Wanted is null && TabOf(sd)?.Connection is { HasScripts: true })
			assist.Wanted = (offset, editor.Caret, editor.Version, now + ReadingTime);
		var word = WordAt(editor.Text, offset);
		assist.Note = word == "" ? "Nothing to go to here." : "No definition found for " + word + ".";
	}

	private void ShowTarget(ScriptDoc sd, DefinitionTarget target)
	{
		if (target.Kind == DefinitionKind.ScriptSymbol && target.ScriptName == "" || (target.Kind, target.ScriptName) == IdentityOf(sd))
		{
			sd.Editor.Editor.Select(target.Offset, target.Offset + target.Length);
			return;
		}
		var kind = target.Kind switch
		{
			DefinitionKind.Class => ScriptKind.Class,
			DefinitionKind.Weapon => ScriptKind.Weapon,
			_ => ScriptKind.Npc,
		};
		var server = TabOf(sd)?.Connection;
		if (server?.Scripts(kind).FirstOrDefault(script => script.Name.Equals(target.ScriptName, StringComparison.OrdinalIgnoreCase)) is { } found)
			OpenServerScript(found, opened =>
			{
				opened.Editor.Editor.Select(target.Offset, target.Offset + target.Length);
				if (sd.Window != "")
					sd.Assist.Note = target.ScriptName + " is open in a tab behind this window.";
			}, server);
		else
			sd.Assist.Note = target.ScriptName + " is not on the server any more.";
	}

	private static string WordAt(string text, int offset)
	{
		var (from, to) = (Math.Clamp(offset, 0, text.Length), Math.Clamp(offset, 0, text.Length));
		while (from > 0 && Alpaxis.Forge.Scripts.ScriptReference.IsWordChar(text[from - 1]))
			from--;
		while (to < text.Length && Alpaxis.Forge.Scripts.ScriptReference.IsWordChar(text[to]))
			to++;
		return text[from..to];
	}

	/// <summary>Lists where the name at the caret is used, in this script and in the ones known of the server.</summary>
	private void FindUses(ScriptDoc sd) => Fire(async () =>
	{
		var assist = sd.Assist;
		var editor = sd.Editor.Editor;
		if (!Shared.On("lspusages"))
			return;
		var word = WordAt(editor.Text, editor.Caret);
		if (word == "" || HelpContext(sd, true) is not { } context)
		{
			assist.Note = word == "" ? "Put the caret on a name to list where it is used." : "The script is still being read.";
			return;
		}
		var version = editor.Version;
		var target = Navigation.Definition(context, editor.Caret);
		var (ownKind, ownName) = IdentityOf(sd);
		var (name, kind, owner) = target switch
		{
			null => (word, DefinitionKind.Class, ""),
			{ Kind: DefinitionKind.ScriptSymbol } => ownName != "" && context.Model.Functions.Any(function => function.NameStart == target.Offset) ? (word, ownKind, ownName) : (word, DefinitionKind.ScriptSymbol, ownName),
			{ Kind: DefinitionKind.Class, Length: 0 } => (target.ScriptName, DefinitionKind.Class, target.ScriptName),
			_ => (word, target.Kind, target.ScriptName),
		};
		var scripts = new List<ScriptText> { new(ownKind, ownName, editor.Text) };
		if (TabOf(sd) is { } tab)
		{
			PublishScripts(tab);
			var server = tab.Connection;
			scripts.AddRange(server.OpenScripts.All().Concat(server.Classes.ReadClasses()).Where(script => (script.Kind, script.Name) != (ownKind, ownName)));
		}
		var hits = await Task.Run(() => Navigation.UsagesOfDeclaration(context.Model, target, Navigation.KeyOf(ownKind, ownName), Navigation.Usages(name, kind, owner, scripts))).ConfigureAwait(true);
		if (editor.Version != version)
			return;
		var byKey = scripts.GroupBy(script => Navigation.KeyOf(script.Kind, script.Name)).ToDictionary(group => group.Key, group => group.First());
		assist.Uses = [.. hits.Where(hit => byKey.ContainsKey(hit.ScriptKey)).Select(hit => new ScriptUse(byKey[hit.ScriptKey].Kind, byKey[hit.ScriptKey].Name, hit.Line, hit.LineText.Trim(), hit.Offset, hit.Length))];
		assist.UsesTitle = assist.Uses.Count switch
		{
			0 => "No uses of " + name + " found",
			1 => "1 use of " + name,
			_ => assist.Uses.Count + " uses of " + name,
		};
		assist.UsesOpen = true;
		assist.Use = 0;
		assist.UseTop = 0;
		Host.RequestFrame();
	});
}
