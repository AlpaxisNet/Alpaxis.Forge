using Alpaxis.Forge.UI.Keys;
using Alpaxis.Forge.UI.Toolkit;

namespace Alpaxis.Forge.UI.Tests;

/// <summary>Profiles of script keys: what they hold, and how they are shared as text.</summary>
public sealed class KeyProfileTests
{
	[Fact]
	public void Profiles_keep_only_what_was_changed_and_can_be_shared()
	{
		var profile = new KeybindProfile("Mine", "vscode", new Dictionary<string, string>());
		Assert.Equal(["Ctrl+K Ctrl+C", "Ctrl+K Ctrl+U", "Ctrl+K Ctrl+I", "Ctrl+K Ctrl+0", "Ctrl+K Ctrl+J"], ProfileEditing.Replaced(profile, "Ctrl+K", EditorCommand.DeleteLines).Select(binding => binding.Keys));
		var bound = ProfileEditing.Bind(profile, "Ctrl+K", EditorCommand.DeleteLines);
		Assert.Equal("DeleteLines", Assert.Single(bound.Keys).Value);
		Assert.Empty(ProfileEditing.Bind(profile, "Ctrl+D", EditorCommand.SelectNextOccurrence).Keys);
		Assert.Empty(ProfileEditing.Unbind(bound, "Ctrl+K").Keys);
		var (more, added) = ProfileEditing.AddFrom(profile, "jetbrains");
		Assert.True(added > 5);
		Assert.Equal(EditorCommand.ExpandSelection, Keymap.FromProfile(more).Find(KeyStroke.Parse("Ctrl+W")));
		var written = KeybindProfiles.Write([more]);
		Assert.Equal(written, KeybindProfiles.Write(KeybindProfiles.Parse(written)));
		var shared = ProfileSharing.Import("Look:\n" + ProfileSharing.Export(more) + "\nbye");
		Assert.Equal((written, ""), (KeybindProfiles.Write([shared.Profile!]), shared.Message));
		var partly = ProfileSharing.Import("{\"name\":\"X\",\"base\":\"\",\"keys\":{\"Ctrl+D\":\"FlyAway\",\"a\":\"Undo\",\"Ctrl+E\":\"Undo\"}}");
		Assert.Equal(("Undo", "Left out, because this version does not know them: Ctrl+D (FlyAway), a (Undo)."), (Assert.Single(partly.Profile!.Keys).Value, partly.Message));
		Assert.Null(ProfileSharing.Import("hello").Profile);
		var modes = new KeybindProfile("Modes", Keymap.Neovim, new Dictionary<string, string> { ["Ctrl+K"] = "DeleteLines" });
		Assert.Equal((true, null, EditorCommand.DeleteLines), (Keymap.FromProfile(modes).HasModes, Keymap.FromProfile(modes).Find(KeyStroke.Parse("Ctrl+F")), Keymap.FromProfile(modes).Find(KeyStroke.Parse("Ctrl+K"))));
		Assert.False(Keymap.FromProfile(profile).HasModes);
		Assert.Equal("Mine 2", ProfileSharing.FreeName("Mine", [profile]));
		Assert.Equal("Ctrl+Shift++", KeyStroke.From(new KeyEventData("=", true, KeyModifiers.Ctrl | KeyModifiers.Shift)).ToString());
	}
}
