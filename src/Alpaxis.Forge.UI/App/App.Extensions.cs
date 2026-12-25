using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Alpaxis.Forge.Geometry;
using Alpaxis.Forge.Imaging;
using Alpaxis.Forge.Protocol.Session;
using Alpaxis.Forge.Remote;
using Alpaxis.Forge.UI.Toolkit;

namespace Alpaxis.Forge.UI.App;

public sealed partial class ForgeEditor
{
	private const string ExtensionTab = "EXT\n";
	private static readonly TimeSpan AnswerTime = TimeSpan.FromSeconds(5);
	private static readonly TimeSpan EndTime = TimeSpan.FromSeconds(3);
	private readonly ScrollState _extensionScroll = new();
	private readonly Dictionary<string, PixelImage?> _extensionPictures = new(StringComparer.Ordinal);
	private readonly Dictionary<string, ChatPane> _extensionPanes = new(StringComparer.Ordinal);
	private (Extension Extension, DateTime Until)? _pressed;
	private ExtensionHost? _extensions;
	private Task _extensionsEnd = Task.CompletedTask;

	/// <summary>The installed extensions; none while they are turned off.</summary>
	internal IReadOnlyList<Extension> Extensions => _extensions?.Extensions ?? [];

	[GeneratedRegex(@"^[A-Z][a-z ]+(?=: )", RegexOptions.Multiline)]
	private static partial Regex DetailName();

	/// <summary>Starts the extensions, or ends them, as the option says.</summary>
	public void UseExtensions()
	{
		var on = Logins is not null && Host.CanChooseFolder && Shared.On("extensionsenabled");
		if (on == (_extensions is not null))
			return;
		if (!on)
		{
			(_extensionsEnd, _extensions) = (_extensions!.EndAsync(), null);
			return;
		}
		var folder = Logins!.Folder;
		var (host, before) = (new ExtensionHost([Path.Combine(AppContext.BaseDirectory, "extensions"), Path.Combine(folder, "extensions")], Path.Combine(folder, "extensions.state"), SynchronizationContext.Current!), _extensionsEnd);
		host.Changed += ShowAnswer;
		_extensions = host;
		Fire(async () =>
		{
			await before.ConfigureAwait(true);
			await host.SearchAsync().ConfigureAwait(true);
		});
	}

	/// <summary>Ends the extensions when the program closes.</summary>
	public void EndExtensions() => Task.WaitAll([_extensionsEnd, _extensions?.EndAsync() ?? Task.CompletedTask], EndTime);

	/// <summary>Shows what an extension without a tab says after one of its buttons was pressed.</summary>
	private void ShowAnswer()
	{
		if (_pressed is { } pressed && !pressed.Extension.InTab && pressed.Extension.Lines.Count > 0 && DateTime.UtcNow < pressed.Until)
			_status = pressed.Extension.Package.Name + ": " + pressed.Extension.Lines[^1].Text;
		Host.RequestFrame();
	}

	/// <summary>Opens the window with the installed extensions.</summary>
	private void OpenExtensions() => OpenFloat(new FloatWindow { Kind = "extensions", Id = "extensions", Server = "", Title = () => "Extensions", Size = new PointI(520, 340), Least = new PointI(380, 170), Draw = DrawExtensions });

	private void TurnExtensionsOn()
	{
		KeepOption("extensionsenabled", "true");
		UseExtensions();
	}

	private void DrawExtensions(UiContext c, RectI r)
	{
		var foot = RectI.From(r.Min.X + c.Dp(8), r.Max.Y - c.Dp(29), r.Max.X - c.Dp(8), r.Max.Y - c.Dp(5));
		if (_extensions is not { } host)
		{
			c.TextMid(RectI.From(r.Min.X, r.Min.Y, r.Max.X, foot.Min.Y), "Extensions are turned off.", c.Metrics.BodySize, c.Th.TextDim, TextAlign.Center);
			var on = RectI.From(foot.Min.X, foot.Min.Y, foot.Min.X + c.Dp(90), foot.Max.Y);
			c.MarkRect("extensions.on", on);
			if (c.Button(Bs("extensions.on"), on, "Turn On", new ButtonOptions { Kind = ButtonKind.Small }))
				TurnExtensionsOn();
			return;
		}
		var open = RectI.From(foot.Min.X, foot.Min.Y, foot.Min.X + c.Dp(100), foot.Max.Y);
		var again = RectI.From(open.Max.X + c.Dp(6), foot.Min.Y, open.Max.X + c.Dp(96), foot.Max.Y);
		c.MarkRect("extensions.folder", open);
		c.MarkRect("extensions.again", again);
		if (c.Button(Bs("extensions.folder"), open, "Open Folder", new ButtonOptions { Kind = ButtonKind.Small, Tooltip = host.Folder }))
			Fire(() =>
			{
				Directory.CreateDirectory(host.Folder);
				Host.OpenFolder(host.Folder);
				return Task.CompletedTask;
			});
		if (c.Button(Bs("extensions.again"), again, "Look Again", new ButtonOptions { Kind = ButtonKind.Small, Tooltip = "Finds new extensions and starts the ones that are on anew" }))
			Fire(host.SearchAsync);
		var list = RectI.From(r.Min.X, r.Min.Y, r.Max.X, foot.Min.Y - c.Dp(5));
		if (host.Extensions.Count == 0)
		{
			c.TextMid(list, "No extensions installed. Each one has a folder of its own in the folder below.", c.Metrics.BodySize, c.Th.TextDim, TextAlign.Center);
			return;
		}
		var height = c.Dp(44);
		var total = height * host.Extensions.Count;
		_extensionScroll.Offset = Clamp(_extensionScroll.Offset + Area("extensions.scroll").UpdateScroll(c.Frame, list), 0, Math.Max(0, total - list.Dy));
		c.WithClip(list, () =>
		{
			for (var index = 0; index < host.Extensions.Count; index++)
			{
				var y = list.Min.Y + index * height - _extensionScroll.Offset;
				if (y < list.Max.Y && y + height > list.Min.Y)
					DrawExtension(c, RectI.From(list.Min.X, y, list.Max.X - c.BarWidth, y + height), host, host.Extensions[index]);
			}
		});
		ScrollBar(c, "extensions.bar", list, _extensionScroll, total);
	}

	private void DrawExtension(UiContext c, RectI row, ExtensionHost host, Extension extension)
	{
		var package = extension.Package;
		c.MarkRect("extension:" + package.Id, row);
		var info = Area("extension:" + package.Id).Update(c.Frame, row, PointerCursor.Default);
		if (info.Hover)
			c.Fill(row, c.Th.PanelRaised);
		var middle = row.Min.Y + row.Dy / 2;
		var more = RectI.From(row.Max.X - c.Dp(34), middle - c.Dp(11), row.Max.X - c.Dp(8), middle + c.Dp(11));
		var output = RectI.From(more.Min.X - c.Dp(68), more.Min.Y, more.Min.X - c.Dp(4), more.Max.Y);
		var usable = package.Problem == "" && !package.IsLibrary;
		var left = row.Min.X + c.Dp(10);
		if (usable)
		{
			var box = RectI.From(left, middle - c.Dp(9), left + c.Dp(18), middle + c.Dp(9));
			c.MarkRect("extension.on:" + package.Id, box);
			if (c.Checkbox(Bs("extension.on:" + package.Id), box, "", extension.Enabled) != extension.Enabled)
				Try(() => host.Enable(extension, !extension.Enabled));
		}
		left += c.Dp(26);
		OneLine(c, RectI.From(left, row.Min.Y + c.Dp(4), output.Min.X - c.Dp(6), middle + c.Dp(1)), package.Name + (package.Version == "" ? "" : "  " + package.Version), c.Metrics.BodySize, usable ? c.Th.Text : c.Th.TextDim);
		OneLine(c, RectI.From(left, middle + c.Dp(1), output.Min.X - c.Dp(6), row.Max.Y - c.Dp(4)), extension.State + (package.Publisher == "" ? "" : "  -  " + package.Publisher), c.Metrics.SmallSize, package.Problem != "" || extension.Failure != "" ? c.Th.Error : extension.Runs ? c.Th.Success : c.Th.TextDim);
		c.MarkRect("extension.output:" + package.Id, output);
		c.MarkRect("extension.more:" + package.Id, more);
		if (usable && c.Button(Bs("extension.output:" + package.Id), output, "Output", new ButtonOptions { Kind = ButtonKind.Small, Active = extension.Unread > 0, Tooltip = "What it wrote" }))
			OpenExtensionOutput(extension);
		var pressed = c.Button(Bs("extension.more:" + package.Id), more, "...", new ButtonOptions { Kind = ButtonKind.Small });
		if (!pressed && !info.RightClick)
			return;
		_explorerItems.Clear();
		if (usable)
		{
			AddItem(extension.InTab ? "Close Its Tab in the Output" : "Show Its Output in a Tab", () => Try(() => host.ShowInTab(extension, !extension.InTab)));
			AddLine();
		}
		AddItem("Details", () => OpenText(null, "extension.details:" + package.Id, package.Name, DetailsOf(extension), DetailName(), false));
		AddItem("Open Folder", () => Host.OpenFolder(package.Folder));
		if (host.CanRemove(extension) && _own is not null)
		{
			AddLine();
			AddItem("Remove...", () => AskConfirm($"Remove {package.Name}? Its folder {Path.GetFileName(package.Folder)} is deleted. {(_own.Recycles(package.Folder) ? "You can get it back from the recycle bin." : "This cannot be undone.")}", false,
				() => Fire(() => host.RemoveAsync(extension, folder => _own.DeleteAsync(folder)))), true);
		}
		ShowItems(c, pressed ? new PointI(more.Min.X, more.Max.Y) : info.Position + row.Min);
	}

	/// <summary>Does something with files and shows in the status bar when that fails.</summary>
	private void Try(Action run) => Fire(() =>
	{
		run();
		return Task.CompletedTask;
	});

	private static string DetailsOf(Extension extension)
	{
		var package = extension.Package;
		return string.Join('\n', new[]
		{
			("Name", package.Name), ("Id", package.Id), ("Version", package.Version), ("Publisher", package.Publisher), ("State", extension.State),
			("Runtime", package.Runtime), ("Entry", package.Entry == "" && package.FindsFiles ? "found by the runtime" : package.Entry), ("Needs", string.Join(", ", package.Needs)),
			("Buttons", string.Join(", ", package.Actions.Select(action => action.Label))), ("Folder", package.Folder),
		}.Where(part => part.Item2 != "").Select(part => part.Item1 + ": " + part.Item2));
	}

	/// <summary>Opens a window that shows what an extension writes.</summary>
	private void OpenExtensionOutput(Extension extension)
	{
		var (id, name) = (extension.Package.Id, extension.Package.Name);
		if (!_extensionPanes.TryGetValue(id, out var pane))
			_extensionPanes[id] = pane = new ChatPane("extension.text:" + id);
		OpenFloat(new FloatWindow { Kind = "extension", Id = "extension:" + id, Server = "", Title = () => name, Size = new PointI(480, 260), Least = new PointI(220, 110), Draw = (c, r) => DrawExtensionLines(c, r, pane, Extensions.FirstOrDefault(known => known.Package.Id == id)) });
	}

	private void DrawExtensionLines(UiContext c, RectI r, ChatPane pane, Extension? extension)
	{
		c.Fill(r, c.Th.PanelDark);
		if (extension is { Lines.Count: > 0 })
			DrawChat(c, pane, r, extension.Lines, _ => { });
		else
			c.TextMid(r, extension is null ? "It is not here any more." : "It wrote nothing yet.", c.Metrics.BodySize, c.Th.TextDim, TextAlign.Center);
		if (extension is not null)
			extension.Unread = 0;
	}

	/// <summary>The extensions whose output has a tab.</summary>
	private List<Extension> ExtensionTabs() => [.. Extensions.Where(extension => extension.InTab && extension.Package.Problem == "" && !extension.Package.IsLibrary)];

	/// <summary>The buttons of extensions for a script, above or below it.</summary>
	private List<(Extension Extension, ExtensionAction Action)> ExtensionButtons(ScriptDoc sd, bool below) => sd.Plain ? [] : [.. Extensions.Where(extension => extension.Enabled && extension.Package.Problem == "" && !extension.Package.IsLibrary)
		.SelectMany(extension => extension.Package.Actions.Where(action => action.Below == below).Select(action => (extension, action)))];

	private void DrawExtensionButtons(UiContext c, RectI bar, Doc doc, ScriptDoc sd, List<(Extension Extension, ExtensionAction Action)> buttons)
	{
		c.Fill(bar, c.Th.PanelHeader);
		var x = bar.Min.X + c.Dp(4);
		c.WithClip(bar, () =>
		{
			foreach (var (extension, action) in buttons)
			{
				var id = "extension.press:" + extension.Package.Id + "/" + action.Id;
				var picture = PictureOf(action);
				var place = RectI.From(x, bar.Min.Y + 3, x + c.Measure(action.Label, c.Metrics.BodySize, c.Metrics.FontName, 1 << 20, TextAlign.Start).X + c.Dp(picture is null ? 18 : 38), bar.Max.Y - 3);
				c.MarkRect(id, place);
				if (c.Button(Bs(id), place, action.Label, new ButtonOptions { Kind = ButtonKind.Toolbar, Icon = picture, IconSize = 14, Disabled = !extension.Runs, Tooltip = extension.Package.Name + (extension.Runs ? "" : ": " + extension.State) }))
					PressExtension(extension, action, doc, sd);
				x = place.Max.X + c.Dp(4);
			}
		});
	}

	private PixelImage? PictureOf(ExtensionAction action)
	{
		if (action.Picture == "")
			return null;
		if (_extensionPictures.TryGetValue(action.Picture, out var known))
			return known;
		try
		{
			return _extensionPictures[action.Picture] = ImageCodec.Decode(File.ReadAllBytes(action.Picture));
		}
		catch (Exception failure) when (failure is IOException or UnauthorizedAccessException)
		{
			return _extensionPictures[action.Picture] = null;
		}
	}

	private void PressExtension(Extension extension, ExtensionAction action, Doc doc, ScriptDoc sd)
	{
		var name = NameOf(doc);
		var kind = sd.Remote is { } remote ? remote.Kind switch { ScriptKind.Weapon => "weapons", ScriptKind.Class => "classes", _ => "npcs" } : sd.Owner is null ? "text" : "npcs";
		try
		{
			_extensions!.Press(extension, action, new ExtensionScript(kind, sd.Remote?.Name ?? name, name, sd.Editor.Text, sd.Editor.Editor.SelectedText));
		}
		catch (IOException failure)
		{
			_status = failure.Message;
			return;
		}
		(_status, _pressed) = ("Sent to " + extension.Package.Name, (extension, DateTime.UtcNow + AnswerTime));
		if (!extension.InTab)
			return;
		if (_tab is { } tab)
			(tab.View.Tab, tab.View.Held, OutputFolded) = (ExtensionTab + extension.Package.Id, false, false);
		else
			OpenExtensionOutput(extension);
	}
}
