using System;
using System.Globalization;
using System.IO;
using System.Linq;
using Alpaxis.Forge.Assets;
using Alpaxis.Forge.Formats;
using Alpaxis.Forge.Protocol.Session;
using Alpaxis.Forge.Remote;

namespace Alpaxis.Forge.UI.App;

public sealed partial class ForgeEditor
{
	private (string Path, DateTime Changed, string Text) _aboutFile;

	/// <summary>What a local file in the explorer says about itself, read when the pointer comes to it, or where an NPC is.</summary>
	private string AboutFile(ExplorerNode node)
	{
		if (node.Script is { Kind: ScriptKind.Npc } script)
			return Server?.Session.Npcs.FirstOrDefault(npc => npc.Id == script.Id) is { } npc ? string.Join(", ", new[] { "ID " + npc.Id.ToString(CultureInfo.InvariantCulture), npc.Type, npc.Level }.Where(text => text != "")) : "";
		if (node.Kind != NodeKind.File || node.Path == "" || ServerPath.IsServer(node.Path) || !(FileTypes.IsLevel(node.Path) || FileTypes.IsAnimation(node.Path) || FileTypes.IsMap(node.Path)))
			return "";
		var changed = File.GetLastWriteTimeUtc(node.Path);
		if (_aboutFile.Path != node.Path || _aboutFile.Changed != changed)
			_aboutFile = (node.Path, changed, AssetCatalog.TryReadFile(node.Path) is { } data ? FileAbout.Of(data).ToString() : "");
		return _aboutFile.Text;
	}
}
