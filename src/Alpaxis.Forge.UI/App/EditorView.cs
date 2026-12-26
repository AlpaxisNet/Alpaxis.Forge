using Alpaxis.Forge.Geometry;
using Alpaxis.Forge.Imaging;
using Alpaxis.Forge.Theme;
using Alpaxis.Forge.UI.Toolkit;

namespace Alpaxis.Forge.UI.App;

/// <summary>A window beside the main one that has tabs of its own of the same editor.</summary>
/// <param name="editor">The editor.</param>
internal sealed class EditorView(ForgeEditor editor) : IThemedScreen
{
	/// <summary>What a window remembers between its frames.</summary>
	internal sealed class State
	{
		public Doc? Shown { get; set; }
		public Doc? Own { get; init; }
		public TabBarState Tabs { get; init; } = new() { DragFrom = -1 };
		public RectI DocTabs { get; init; }
		public PointI Size { get; init; }
		public string Title { get; init; } = "";
		public Doc? SnapDoc { get; init; }
		public PixelImage? Snap { get; init; }
		public bool Compact { get; init; }
		public bool Maximized { get; init; }
	}

	/// <summary>Its tabs and what else it remembers.</summary>
	public State Now { get; set; } = new();

	/// <summary>The window.</summary>
	public IForgeWindow? Window { get; set; }

	/// <inheritdoc/>
	public Palette Theme => editor.Theme;

	/// <inheritdoc/>
	public Metrics Metrics => editor.Metrics;

	/// <inheritdoc/>
	public ColorRemap Remap => editor.Remap;

	/// <inheritdoc/>
	public void Draw(UiContext ui) => editor.DrawView(this, ui);
}
