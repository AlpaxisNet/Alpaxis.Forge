using System;
using Alpaxis.Forge.Imaging;
using Alpaxis.Forge.Theme;

namespace Alpaxis.Forge.UI.App;

public sealed partial class ForgeEditor
{
	private static readonly Rgba FolderColor = new(0xe2, 0xb8, 0x5c), GroupColor = new(0x6f, 0xa8, 0xdc);

	/// <summary>The icons of menu entries by how their text begins; the first that fits counts.</summary>
	private static readonly (string Start, string Icon)[] MenuIcons =
	[
		("Close to the Left", "arrow-left"), ("Close to the Right", "arrow-right"), ("Close", "times"),
		("Copy", "copy"), ("Duplicate", "copy"), ("Cut", "scissors"), ("Paste", "paste"),
		("Delete", "trash"), ("Remove from Group", "arrow-right"), ("Set Icon", "palette"), ("Remove", "trash"), ("Ungroup", "undo"), ("Color", "palette"), ("Rename", "pencil"), ("Save", "save"),
		("New Folder", "folder-plus"), ("New", "plus"), ("Add to ", "plus"),
		("Open Folder", "folder-open"), ("Show in Folder", "folder-open"), ("Open in a Window", "object-group"), ("Open the Server's Version", "link"), ("Open in External Editor", "edit"), ("Open", "folder-open"),
		("Move to New Window", "object-group"), ("Move to Main Window", "object-group"), ("Pop Out", "object-group"), ("Move to the Left", "arrow-left"), ("Move to the Right", "arrow-right"), ("Move", "arrows-alt"),
		("Upload", "arrow-up"), ("Download", "arrow-down"), ("Back", "sync"), ("Refresh", "sync"), ("Reset", "undo"), ("Update", "sync"), ("Convert", "exchange-alt"), ("Find", "search"),
		("Warp", "crosshairs"), ("Join", "list"), ("Private Message", "note"), ("Admin Message", "exclamation-circle"), ("Toall", "volume-high"), ("Message History", "book"), ("Ban History", "book"), ("Staff Activity", "book"),
		("Profile", "user"), ("Player List", "user"), ("Accounts", "user"), ("Edit Account", "user"), ("Edit Comments", "note"), ("Edit Rights", "screwdriver-wrench"), ("Edit Access", "screwdriver-wrench"), ("Edit Attributes", "list"), ("Attributes", "list"), ("Edit", "edit"),
		("Hide", "eye-slash"), ("Show Changes", "branch"), ("Show Thumbnails", "palette"), ("Show", "eye"), ("Select All", "border-all"),
		("List Its NPCs", "box"), ("NPCs of a Level", "box"), ("Loaded Levels", "layer-group"), ("Flags", "map-pin"), ("Make a Tileset Definition", "th"), ("Details", "circle-info"), ("View Description", "circle-info"), ("Debug Information", "circle-info"),
		("Connect", "link"), ("Reconnect", "link"), ("Disconnect", "times"), ("Use ", "play"),
	];

	/// <summary>The icon of a part of the explorer.</summary>
	private PixelImage? GroupIcon(string name) => name == "Server Files" ? Icon("folder", FolderColor) : Icon(name switch { "Weapons" => "magic", "Classes" => "layer-group", "NPCs" => "box", "Servers" => "link", "Channels" => "list", "Configuration" => "gear", "Staff" => "screwdriver-wrench", _ => "user" }, GroupColor);

	/// <summary>The icon of an entry of a menu; null when it has none.</summary>
	private PixelImage? MenuIcon(string label, bool danger) => label is "Server Files" or "Weapons" or "Classes" or "NPCs" or "Servers" or "Channels" or "Configuration" ? GroupIcon(label) : Array.Find(MenuIcons, entry => label.StartsWith(entry.Start, StringComparison.Ordinal)).Icon is { } icon ? Icon(icon, danger ? _theme.Error : _theme.MenuText) : null;
}
