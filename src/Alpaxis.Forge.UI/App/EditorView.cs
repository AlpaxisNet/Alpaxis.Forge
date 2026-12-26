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

	/// <summary>What it shows when it is no window with tabs: a conversation or something else that has a window of its own.</summary>
	public object? Float { get; init; }

	/// <summary>The window with tabs it was opened from; null for the main one.</summary>
	public EditorView? Home { get; set; }

	/// <summary>Where its title was taken to move it; null while it is not moved.</summary>
	public PointI? Grab { get; set; }

	/// <summary>The area its dialog is drawn in the middle of, placed so that the dialog begins where the window does.</summary>
	public RectI Room { get; set; }

	/// <summary>The size of its dialog.</summary>
	public PointI Extent { get; set; }

	/// <summary>What gets the keys in its first frame.</summary>
	public object? Keys { get; set; }

	/// <summary>Whether its document was opened from a list beside the small window and closes with it.</summary>
	public bool Beside { get; init; }

	/// <summary>Whether it is being closed because its dialog is done.</summary>
	public bool Ends { get; set; }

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
