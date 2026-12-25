using System;
using System.IO;
using Alpaxis.Forge.Assets;
using Alpaxis.Forge.Formats;
using Alpaxis.Forge.Remote;

namespace Alpaxis.Forge.UI.App;

public sealed partial class ForgeEditor
{
	private (string Path, DateTime Changed, string Text) _aboutFile;

	/// <summary>What a local file in the explorer says about itself; it is read when the pointer comes to it.</summary>
	private string AboutFile(ExplorerNode node)
	{
		if (node.Kind != NodeKind.File || node.Path == "" || ServerPath.IsServer(node.Path) || !(FileTypes.IsLevel(node.Path) || FileTypes.IsAnimation(node.Path) || FileTypes.IsMap(node.Path)))
			return "";
		var changed = File.GetLastWriteTimeUtc(node.Path);
		if (_aboutFile.Path != node.Path || _aboutFile.Changed != changed)
			_aboutFile = (node.Path, changed, AssetCatalog.TryReadFile(node.Path) is { } data ? FileAbout.Of(data).ToString() : "");
		return _aboutFile.Text;
	}
}
