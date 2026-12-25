using System;
using Alpaxis.Forge.Theme;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Shapes;
using Avalonia.Controls.Templates;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Immutable;
using Avalonia.Styling;
using Entry = Avalonia.Controls.MenuItem;

namespace Alpaxis.Forge.UI.Toolkit;

/// <summary>Gives menus that are controls, such as the one of the icon beside the clock, the look of the menus in the window.</summary>
public static class MenuLook
{
	/// <summary>Puts the look into the resources of the program or of a control, in place of an earlier one.</summary>
	/// <param name="resources">The resources.</param>
	/// <param name="theme">The colors.</param>
	public static void Use(IResourceDictionary resources, Palette theme)
	{
		ArgumentNullException.ThrowIfNull(resources);
		ArgumentNullException.ThrowIfNull(theme);
		var (back, edge, text, hover, dot) = (Brush(theme.MenuBg), Brush(theme.BorderHover), Brush(theme.Text), Brush(theme.MenuHover), Brush(theme.Accent));
		var line = new FuncControlTemplate<TemplatedControl>((_, _) => new Border { Height = 1, Margin = new Thickness(0, 4), Background = Brush(theme.Border) });
		resources[typeof(MenuFlyoutPresenter)] = new ControlTheme(typeof(MenuFlyoutPresenter))
		{
			Setters =
			{
				new Setter(TemplatedControl.ForegroundProperty, text),
				new Setter(TemplatedControl.TemplateProperty, new FuncControlTemplate<MenuFlyoutPresenter>((menu, scope) => new Border
				{
					Background = back,
					BorderBrush = edge,
					BorderThickness = new Thickness(1),
					Padding = new Thickness(0, 4),
					MinWidth = 180,
					Child = new ItemsPresenter { Name = "PART_ItemsPresenter", [!ItemsPresenter.ItemsPanelProperty] = menu[!ItemsControl.ItemsPanelProperty] }.RegisterInNameScope(scope),
				})),
			},
		};
		resources[typeof(Entry)] = new ControlTheme(typeof(Entry))
		{
			Setters =
			{
				new Setter(TemplatedControl.BackgroundProperty, Brushes.Transparent),
				new Setter(TemplatedControl.TemplateProperty, new FuncControlTemplate<Entry>((item, _) => new Border
				{
					Padding = new Thickness(24, 5, 12, 5),
					[!Border.BackgroundProperty] = item[!TemplatedControl.BackgroundProperty],
					Child = new Panel
					{
						Children =
						{
							new Ellipse { Width = 6, Height = 6, Fill = dot, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(-14, 0, 0, 0), [!Visual.IsVisibleProperty] = item[!Entry.IsCheckedProperty] },
							new ContentPresenter { [!ContentPresenter.ContentProperty] = item[!HeaderedSelectingItemsControl.HeaderProperty] },
						},
					},
				})),
			},
			Children =
			{
				new Style(item => item.Nesting().Class(":selected")) { Setters = { new Setter(TemplatedControl.BackgroundProperty, hover) } },
				new Style(item => item.Nesting().Class(":pointerover")) { Setters = { new Setter(TemplatedControl.BackgroundProperty, hover) } },
				new Style(item => item.Nesting().Class(":separator")) { Setters = { new Setter(TemplatedControl.TemplateProperty, line) } },
			},
		};
		resources[typeof(Separator)] = new ControlTheme(typeof(Separator)) { Setters = { new Setter(TemplatedControl.TemplateProperty, line) } };
	}

	private static ImmutableSolidColorBrush Brush(Rgba color) => new(Color.FromArgb(color.A, color.R, color.G, color.B));
}
