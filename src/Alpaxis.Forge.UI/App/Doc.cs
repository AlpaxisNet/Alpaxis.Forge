using Alpaxis.Forge.Editing;
using Alpaxis.Forge.Gani;
using Alpaxis.Forge.Imaging;

namespace Alpaxis.Forge.UI.App;

/// <summary>One open editor document.</summary>
public sealed class Doc
{
	/// <summary>The type.</summary>
	public DocKind Kind { get; set; }

	/// <summary>The title shown in the tab.</summary>
	public string Title { get; set; } = "";

	/// <summary>The group its tab is in; null for none.</summary>
	public Alpaxis.Forge.UI.Toolkit.TabGroup? Group { get; set; }

	/// <summary>Which pictures of which server it was last drawn with.</summary>
	internal int ArtVersion { get; set; }

	/// <summary>The files it was read from, as they were when it was read or saved last.</summary>
	internal System.Collections.Generic.Dictionary<string, FileStamp> Stamps { get; set; } = [];

	/// <summary>Whether its file is being read again.</summary>
	internal bool Reading { get; set; }

	/// <summary>Its last save, which may not have ended yet.</summary>
	internal System.Threading.Tasks.Task Saving { get; set; } = System.Threading.Tasks.Task.CompletedTask;

	/// <summary>What tells one state of its unsaved changes from another, when it was last looked at.</summary>
	internal object? Edits { get; set; }

	/// <summary>When <see cref="Edits"/> last became different; null once that state was saved by itself.</summary>
	internal System.DateTime? EditedAt { get; set; }

	/// <summary>The level, for a level document.</summary>
	public LevelDocument? Level { get; set; }

	/// <summary>The animation, for a Gani document.</summary>
	public Animation? Gani { get; set; }

	/// <summary>The file of the animation.</summary>
	public string GaniPath { get; set; } = "";

	/// <summary>Whether the animation has unsaved changes.</summary>
	public bool GaniDirty
	{
		get;
		set
		{
			field = value;
			GaniChanges += value ? 1 : 0;
		}
	}

	/// <summary>How often the animation was marked as changed.</summary>
	internal int GaniChanges { get; private set; }

	/// <summary>The view state of the animation: selection, zoom, panels and undo history.</summary>
	public GaniView? GaniView { get; set; }

	/// <summary>The tileset of a tileset document.</summary>
	public TilesetTab? Tileset { get; set; }

	/// <summary>The package of an update package document.</summary>
	public PackageTab? Package { get; set; }

	/// <summary>What a tab shows that can also be a window.</summary>
	internal object? Panel { get; set; }

	/// <summary>The window its tab is in; null for the main one.</summary>
	internal EditorView? View { get; set; }

	/// <summary>Whether it was shown in a window yet.</summary>
	internal bool Placed { get; set; }

	/// <summary>Whether it was looked at if it belongs beside the small window.</summary>
	internal bool Settled { get; set; }

	/// <summary>The picture of a picture document.</summary>
	public PixelImage? Picture { get; set; }

	/// <summary>The path of a picture document.</summary>
	public string PicturePath { get; set; } = "";

	/// <summary>The editor state of a script document.</summary>
	public ScriptDoc? Script { get; set; }
}
