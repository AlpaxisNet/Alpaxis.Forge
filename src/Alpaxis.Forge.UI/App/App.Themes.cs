using System;
using System.Collections.Generic;
using System.Linq;
using Alpaxis.Forge.Geometry;
using Alpaxis.Forge.Theme;
using Alpaxis.Forge.UI.Toolkit;
using Avalonia.Platform;

namespace Alpaxis.Forge.UI.App;

public sealed partial class ForgeEditor
{
	private const string SystemTheme = "System";
	private const string CustomTheme = "Custom CSS";

	/// <summary>The groups of the theme menu.</summary>
	private static readonly (string Name, string[] Themes)[] ThemeGroups =
	[
		("Dark", ["Dark", "Dark Orange", "Dark Style", "Elegant Dark", "Fusion Dark", "Material Dark", "One Dark", "Solarized Dark"]),
		("Light", ["Light", "Light Style", "Fusion Light"]),
		("Colorful", ["Aqua", "Ayu Mirage", "Catppuccin Mocha", "Dracula", "Gruvbox", "Material", "Monokai", "Nord", "Tokyo Night"]),
	];

	/// <summary>The names of the colour schemes the theme menu lists.</summary>
	public static readonly IReadOnlyList<string> CodeSchemeNames = ["Default", SystemTheme, .. ThemeGroups.SelectMany(group => group.Themes)];

	/// <summary>The editor colours of the schemes: background, text, selection, line, line numbers, comments, strings, numbers, keywords, constants, objects, functions, properties, operators and brackets.</summary>
	private static readonly Dictionary<string, uint[]> CodeSchemeColors = new(StringComparer.OrdinalIgnoreCase)
	{
		["Default"] = [0x1c1e22, 0xd8dee9, 0x2b4a6f, 0x2a2e35, 0x6a7380, 0x748091, 0x98c98f, 0xe8a56b, 0x5fa8f5, 0xb79bf0, 0xe58fb0, 0xf0cf7a, 0x7fd0d8, 0x9fb3c8, 0xa9b4c2],
		["Dark"] = [0x1e1e1e, 0xdddddd, 0x3b4a5c, 0x2a2a2a, 0x858585, 0x7f8a94, 0x98c98f, 0xe8a56b, 0x5fa8f5, 0xb79bf0, 0xe58fb0, 0xf0cf7a, 0x7fd0d8, 0x9fb3c8, 0xb0b0b0],
		["Fusion Dark"] = Vivid(0x1e1e1e, 0xe8e8e8),
		["Dark Style"] = Vivid(0x1e1e1e, 0xcccccc),
		["Dark Orange"] = Vivid(0x2a1f1a, 0xffaa55),
		["Aqua"] = Vivid(0x0a1a1f, 0x55ffff),
		["Elegant Dark"] = Vivid(0x1a1a1a, 0xe8e8e8),
		["Material Dark"] = Vivid(0x121212, 0xffffff),
		["Fusion Light"] = [0xffffff, 0x1a1a1a, 0xcfe3ff, 0xf5f5f5, 0x888888, 0x68707a, 0x8a5a00, 0x7a38a8, 0xb00045, 0x6b2f92, 0xa04d00, 0x23753d, 0x1d6a85, 0x9a1743, 0x303030],
		["Light Style"] = [0xffffff, 0x1a1a1a, 0xcfe3ff, 0xf5f5f5, 0x888888, 0x68707a, 0x8a5a00, 0x7a38a8, 0xb00045, 0x6b2f92, 0xa04d00, 0x23753d, 0x1d6a85, 0x9a1743, 0x303030],
		["Light"] = [0xffffff, 0x000000, 0xb9d6f5, 0xeeeeec, 0x888a85, 0x0000ff, 0xc000c0, 0xc000c0, 0xa52a2a, 0x6a5acd, 0xa52a2a, 0x008b8b, 0x2e8b57, 0x000000, 0x303030],
		["Ayu Mirage"] = [0x242936, 0xcccac2, 0x3b4354, 0x1a1f29, 0x8a9199, 0xb8cfe6, 0xd5ff80, 0xdfbfff, 0xffad66, 0xdfbfff, 0x95e6cb, 0xffd173, 0x73d0ff, 0xf29e74, 0xcccac2],
		["Catppuccin Mocha"] = [0x1e1e2e, 0xcdd6f4, 0x45475a, 0x181825, 0x7f849c, 0x7f849c, 0xa6e3a1, 0xfab387, 0xcba6f7, 0xfab387, 0x89dceb, 0x89b4fa, 0x94e2d5, 0xf38ba8, 0xcdd6f4],
		["Dracula"] = [0x282a36, 0xf8f8f2, 0x44475a, 0x343746, 0x6272a4, 0x6272a4, 0xf1fa8c, 0xbd93f9, 0xff79c6, 0xbd93f9, 0x8be9fd, 0x50fa7b, 0x8be9fd, 0xff79c6, 0xf8f8f2],
		["Gruvbox"] = [0x282828, 0xebdbb2, 0x504945, 0x1d2021, 0x928374, 0x928374, 0xb8bb26, 0xd3869b, 0xfb4934, 0xd3869b, 0x8ec07c, 0xfabd2f, 0x83a598, 0xfe8019, 0xebdbb2],
		["Material"] = [0x263238, 0xeeffff, 0x546e7a, 0x2e3c43, 0x546e7a, 0x546e7a, 0xc3e88d, 0xf78c6c, 0xc792ea, 0xf78c6c, 0x89ddff, 0x82aaff, 0xffcb6b, 0x89ddff, 0xeeffff],
		["Monokai"] = [0x272822, 0xf8f8f2, 0x49483e, 0x3e3d32, 0x75715e, 0x75715e, 0xe6db74, 0xae81ff, 0xf92672, 0xae81ff, 0x66d9ef, 0xa6e22e, 0x66d9ef, 0xf92672, 0xf8f8f2],
		["Nord"] = [0x2e3440, 0xeceff4, 0x4c566a, 0x3b4252, 0x81a1c1, 0x616e88, 0xa3be8c, 0xb48ead, 0x81a1c1, 0xb48ead, 0x5e81ac, 0x88c0d0, 0x8fbcbb, 0x81a1c1, 0xeceff4],
		["One Dark"] = [0x282c34, 0xabb2bf, 0x3e4451, 0x21252b, 0x636d83, 0x5c6370, 0x98c379, 0xd19a66, 0xc678dd, 0xd19a66, 0xe06c75, 0x61afef, 0xe5c07b, 0x56b6c2, 0xabb2bf],
		["Solarized Dark"] = [0x002b36, 0x839496, 0x0b4a5a, 0x073642, 0x586e75, 0x586e75, 0x2aa198, 0xd33682, 0x859900, 0xd33682, 0x6c71c4, 0x268bd2, 0xb58900, 0xcb4b16, 0x839496],
		["Tokyo Night"] = [0x1a1b26, 0xc0caf5, 0x33467c, 0x16161e, 0x565f89, 0x565f89, 0x9ece6a, 0xff9e64, 0xbb9af7, 0xff9e64, 0x2ac3de, 0x7aa2f7, 0x73daca, 0x89ddff, 0xc0caf5],
		["neon-synthwave"] = [0x0a0010, 0xe0d0ff, 0x4a0080, 0x1f0040, 0x7a4fb0, 0x8a6fb8, 0x72f1b8, 0xff9e64, 0xff44ff, 0xff9e64, 0x36f9f6, 0xffe066, 0x66c8ff, 0xff88ff, 0xcc88ff],
	};

	/// <summary>The variables of a style sheet for the parts of a script, in the order of the scheme's colours after the first five.</summary>
	private static readonly (string Variable, string[] Scopes)[] ScriptParts =
	[
		("--script-comment", ["comment"]), ("--script-string", ["string"]), ("--script-number", ["number", "number.float"]), ("--script-keyword", ["keyword", "keyword.memory"]), ("--script-constant", ["keyword.builtin"]),
		("--script-object", ["keyword.extras"]), ("--script-function", ["function.call"]), ("--script-property", ["variable.property"]), ("--script-operator", ["operator"]), ("--script-bracket", ["delimiter"]),
	];

	private CodeColors _codeColors = CodeColorsFor("Default");

	/// <summary>The colours of the script editors in force.</summary>
	public CodeColors ScriptColors => _codeColors;

	private (int Index, RectI Place) _themesOpen = (-1, default);
	private (int Index, DateTime Since) _themesUnder = (-1, default);
	private bool _followsSystem;

	private static uint[] Vivid(uint background, uint text) => [background, text, 0x264f78, background, 0x858585, 0x75715e, 0xe6db74, 0xbe84ff, 0xf92672, 0xbe84ff, 0xf92672, 0xa6e22b, 0x74b0df, text, 0xdcdcdc];

	/// <summary>The editor colours of a colour scheme.</summary>
	/// <param name="name">The name of the scheme.</param>
	public static CodeColors CodeColorsFor(string name)
	{
		var colors = CodeSchemeColors.GetValueOrDefault(name == SystemTheme ? SystemScheme() : name) ?? CodeSchemeColors["Default"];
		return Lasting(new CodeColors
		{
			Background = Rgba.Rgb(colors[0]), Foreground = Rgba.Rgb(colors[1]), Selection = Rgba.Rgb(colors[2]), Line = Rgba.Rgb(colors[3], 0x90), LineNumber = Rgba.Rgb(colors[4]),
			Scopes = ScriptParts.SelectMany((part, index) => part.Scopes.Select(scope => (scope, Rgba.Rgb(colors[index + 5])))).ToDictionary(pair => pair.scope, pair => pair.Item2),
		});
	}

	/// <summary>Keeps the theme of the window from replacing colours of the scripts.</summary>
	private static CodeColors Lasting(CodeColors colors)
	{
		(colors.Background, colors.Foreground, colors.Selection) = (ColorScheme.AvoidStock(colors.Background), ColorScheme.AvoidStock(colors.Foreground), ColorScheme.AvoidStock(colors.Selection));
		(colors.Line, colors.LineNumber) = (ColorScheme.AvoidStock(colors.Line), ColorScheme.AvoidStock(colors.LineNumber));
		colors.Scopes = colors.Scopes.ToDictionary(scope => scope.Key, scope => ColorScheme.AvoidStock(scope.Value));
		return colors;
	}

	/// <summary>The editor colours with a style sheet over them: its script variables, else what fits the background it gives the window.</summary>
	private static CodeColors StyledCode(string name, string css)
	{
		var values = Css.Values(css);
		var background = Css.Find(values, "--script-bg", "body|background");
		var named = values.GetValueOrDefault("--script-theme") ?? values.GetValueOrDefault("--monaco-theme") ?? "";
		var known = CodeSchemeColors.ContainsKey(named);
		var colors = CodeColorsFor(known ? named : name);
		if (!known && background is { } place && ColorScheme.IsLight(place) != ColorScheme.IsLight(colors.Background))
			colors = CodeColorsFor(ColorScheme.IsLight(place) ? "Fusion Light" : "Default");
		if (background is { } back)
		{
			var text = Css.Find(values, "--script-text", "body|color") ?? colors.Foreground;
			(colors.Background, colors.Foreground) = (back, text);
			if (!known)
				(colors.Selection, colors.Line, colors.LineNumber) = (Css.Find(values, "--selection-bg") ?? back.Mix(text, 0.25f), back.Mix(text, 0.07f), back.Mix(text, 0.45f));
		}
		colors.Selection = Css.Find(values, "--script-selection") ?? colors.Selection;
		colors.Line = Css.Find(values, "--script-line") ?? colors.Line;
		colors.LineNumber = Css.Find(values, "--script-line-number") ?? colors.LineNumber;
		foreach (var (variable, scopes) in ScriptParts)
			if (Css.Find(values, variable) is { } color)
				foreach (var scope in scopes)
					colors.Scopes[scope] = color;
		return Lasting(colors);
	}

	/// <summary>The scheme that fits the look of the operating system.</summary>
	private static string SystemScheme() => Avalonia.Application.Current?.PlatformSettings?.GetColorValues().ThemeVariant == PlatformThemeVariant.Light ? "Light" : "Dark";

	/// <summary>Changes to a theme of the menu; the custom style sheet is kept for later when it is another one.</summary>
	private void ChooseTheme(string name)
	{
		UseCustomCss = name == CustomTheme;
		SetCodeScheme(UseCustomCss ? CodeScheme : name);
		_status = "Theme: " + name;
	}

	/// <summary>Changes the look with that of the operating system from now on.</summary>
	private void FollowSystem()
	{
		if (_followsSystem || Avalonia.Application.Current?.PlatformSettings is not { } settings)
			return;
		_followsSystem = true;
		settings.ColorValuesChanged += (_, _) =>
		{
			if (CodeScheme == SystemTheme)
				SetCodeScheme(SystemTheme);
			Host.RequestFrame();
		};
	}

	/// <summary>Draws a field with the name of the theme that opens the menu of the themes.</summary>
	private void DrawThemeButton(UiContext c, RectI r)
	{
		_menuTrig.Add(r);
		c.MarkRect("settings.option:scheme", r);
		c.Fill(r, c.Th.InputBg);
		c.Stroke(r, 1, c.Th.BorderHover);
		c.TextMid(RectI.From(r.Min.X + 8, r.Min.Y, r.Max.X - 24, r.Max.Y), StyleActive ? CustomTheme : CodeScheme, c.Metrics.BodySize, c.Th.Text, TextAlign.Start);
		c.DrawIcon(Icon("chevron-down", IconWhite), RectI.From(r.Max.X - 20, r.Min.Y + (r.Dy - 16) / 2, r.Max.X - 4, r.Min.Y + (r.Dy - 16) / 2 + 16));
		if (Area("settings.option:scheme").Update(c.Frame, r, PointerCursor.Pointer).Clicked)
			ToggleMenu("theme", RectI.From(r.Min.X, r.Max.Y + 2, r.Min.X + c.Dp(150), r.Max.Y + 2));
	}

	/// <summary>Draws the menu of the themes, with the themes of a group beside it.</summary>
	private void DrawThemeMenu(UiContext c, RectI window)
	{
		var row = c.Dp(26);
		MenuItem Theme(string name) => new() { Label = name, Enabled = true, Checked = StyleActive ? name == CustomTheme : name == CodeScheme, Height = row };
		List<MenuItem> items = [Theme("Default"), Theme(SystemTheme), .. ThemeGroups.Select((group, index) => new MenuItem { Label = group.Name, Enabled = true, Opens = true, Opened = _themesOpen.Index == index + 2, Checked = !StyleActive && group.Themes.Contains(CodeScheme), Height = row }), new() { Separator = true }];
		if (CustomCss != "")
			items.Add(Theme(CustomTheme));
		items.Add(new MenuItem { Label = "Edit Custom CSS...", Enabled = true, Accent = true, Height = row });
		var height = UiContext.MenuHeight(items, MenuKind.Scheme);
		var top = Math.Max(window.Min.Y, Math.Min(MenuRect.Min.Y, window.Max.Y - height));
		MenuRect = RectI.From(MenuRect.Min.X, top, MenuRect.Max.X, top + height);
		var index = c.DrawMenu(Bs("popupMenu"), MenuRect, items, MenuKind.Scheme);
		var (under, place) = c.MenuHover;
		if (under != _themesUnder.Index)
			_themesUnder = (under, c.Frame.Now);
		var rests = TimeSpan.FromMilliseconds(200) - (c.Frame.Now - _themesUnder.Since);
		if (under >= 0 && under != _themesOpen.Index && _themesOpen.Index >= 0 && index != under && rests > TimeSpan.Zero)
			c.InvalidateIn(rests);
		else if (under >= 0 && under != _themesOpen.Index)
		{
			var inside = items[under].Opens ? ThemeGroups[under - 2].Themes.Length * row + 2 : 0;
			var left = MenuRect.Max.X + MenuRect.Dx > window.Max.X ? MenuRect.Min.X - MenuRect.Dx + 1 : MenuRect.Max.X - 1;
			var from = Math.Max(window.Min.Y, Math.Min(place.Min.Y - 1, window.Max.Y - inside));
			_themesOpen = inside == 0 ? (-1, default) : (under, RectI.From(left, from, left + MenuRect.Dx, from + inside));
			Bs("themesMenu").Area.Reset();
			c.Invalidate();
		}
		var chosen = index < 0 || items[index].Opens ? "" : items[index].Label;
		if (_themesOpen.Index >= 0)
		{
			var themes = ThemeGroups[_themesOpen.Index - 2].Themes;
			var picked = c.DrawMenu(Bs("themesMenu"), _themesOpen.Place, [.. themes.Select(Theme)], MenuKind.Scheme);
			chosen = picked < 0 ? chosen : themes[picked];
		}
		if (chosen == "")
			return;
		Menu = "";
		if (chosen == items[^1].Label)
		{
			OpenCssDialog();
			return;
		}
		ChooseTheme(chosen);
		SaveSettings();
	}
}
