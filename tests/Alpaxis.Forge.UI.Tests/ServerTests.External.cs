using Alpaxis.Forge.Remote;
using Avalonia.Headless.XUnit;
using Avalonia.Input;

namespace Alpaxis.Forge.UI.Tests;

public sealed partial class ServerTests
{
	private string Outside(string category, string name) => Path.Combine(_folder, "ExternalEditor", "Test Land", category, name);

	private async Task ConnectWithExternalAsync(string scope)
	{
		File.WriteAllText(OptionFile, "externaleditorscope=" + scope + "\r\nexternaleditorcommand=my-editor -n {file}\r\n");
		await ConnectAsync();
	}

	private void OpenOutside()
	{
		_studio.Click("tab:" + _studio.Editor.Active, MouseButton.Right);
		_studio.Click("menu:Open in External Editor");
	}

	private async Task OpenShopScriptAsync()
	{
		_studio.Draw();
		if (!_studio.Rects.ContainsKey("explorer:-Shop"))
			_studio.Click("explorer:Weapons");
		await _studio.ShownAsync("explorer:-Shop");
		_studio.Open("explorer:-Shop");
		await _studio.ShownAsync("script.editor");
	}

	[AvaloniaFact]
	public async Task A_script_saved_in_the_external_editor_is_saved_on_the_server()
	{
		await ConnectWithExternalAsync("scripts");
		await OpenShopScriptAsync();
		var path = Outside("weapons", "-Shop.gs2");
		await _studio.WaitAsync(() => _studio.Host.OpenedFiles.Count == 1, "the external editor");
		Assert.Equal((path, "my-editor|-n|" + path), _studio.Host.OpenedFiles[0]);
		Assert.Equal(_nc.Weapons["-Shop"].Script, File.ReadAllText(path));
		_studio.Picture("270-external");

		File.WriteAllText(path, "function onCreated() {\r\n  this.price = 6;\r\n}\r\n");
		await _studio.WaitAsync(() => _nc.Weapons["-Shop"].Script.Contains("this.price = 6", StringComparison.Ordinal), "the save on the server");
		await _studio.WaitAsync(() => !Script.Dirty, "the end of the save");
		Assert.Equal(("sword1.png", "function onCreated() {\n  this.price = 6;\n}\n"), (_nc.Weapons["-Shop"].Image, Script.Editor.Text));

		_studio.Click("script.editor");
		_studio.Press(PhysicalKey.Home, RawInputModifiers.Control);
		_studio.Type("// here\n");
		_studio.Press(PhysicalKey.S, RawInputModifiers.Control);
		await _studio.WaitAsync(() => File.ReadAllText(path).StartsWith("// here\n", StringComparison.Ordinal) && !Script.Dirty, "the save in the file");

		_studio.Click("explorer.disconnect");
		File.WriteAllText(path, "// later\n");
		await _studio.WaitAsync(() => _studio.Editor.Status.Contains("not connected", StringComparison.Ordinal), "the save that fails");
		Assert.True(Script.Dirty);
		await ConnectAsync();
		File.WriteAllText(path, "// later\n");
		await _studio.WaitAsync(() => _nc.Weapons["-Shop"].Script.TrimEnd() == "// later" && !Script.Dirty, "the second try");

		var before = _nc.Weapons["-Shop"].Script;
		File.WriteAllText(path, "");
		await _studio.WaitAsync(() => _studio.Editor.Status.Contains("is empty now", StringComparison.Ordinal), "the refusal");
		Assert.Equal(before, _nc.Weapons["-Shop"].Script);
		_studio.Editor.CloseDoc(_studio.Editor.Active);
		File.WriteAllText(path, "// after the end\n");
		await Task.Delay(700);
		_studio.Draw();
		Assert.Equal(before, _nc.Weapons["-Shop"].Script);
	}

	[AvaloniaFact]
	public async Task Another_text_in_the_external_file_is_never_lost()
	{
		await ConnectWithExternalAsync("off");
		var path = Outside("weapons", "-Shop.gs2");
		Directory.CreateDirectory(Path.GetDirectoryName(path)!);
		File.WriteAllText(path, "// from before\n");
		await OpenShopScriptAsync();
		Assert.Empty(_studio.Host.OpenedFiles);
		OpenOutside();
		await _studio.WaitAsync(() => _studio.Editor.ShowConfirm, "the question");
		_studio.Picture("271-external-question");
		_studio.Click("confirm.no");
		await _studio.WaitAsync(() => _studio.Host.OpenedFiles.Count == 1, "the external editor");
		Assert.Equal((_nc.Weapons["-Shop"].Script, "// from before\n"), (File.ReadAllText(path), File.ReadAllText(ExternalFile.BeforeOf(path))));
		_studio.Editor.CloseDoc(_studio.Editor.Active);

		File.WriteAllText(path, "// go on\n");
		await OpenShopScriptAsync();
		OpenOutside();
		await _studio.WaitAsync(() => _studio.Editor.ShowConfirm, "the second question");
		_studio.Click("confirm.yes");
		await _studio.WaitAsync(() => _studio.Host.OpenedFiles.Count == 2, "the external editor again");
		Assert.Equal(("// go on\n", true, "// go on\n"), (Script.Editor.Text, Script.Dirty, File.ReadAllText(path)));
	}

	[AvaloniaFact]
	public async Task The_external_editor_is_set_up_in_the_settings()
	{
		_game.ServerOptions = "name=Test\n";
		await ConnectAsync();
		OpenSettings("Script");
		_studio.Wheel("settings.panel", 40);
		_studio.Picture("272-external-settings");
		_studio.Click("dd:settings.option:externaleditorscope");
		_studio.Click("dropdown:Scripts and texts of a server");
		Fill("externaleditorcommand", "\"my editor\" -n");
		_studio.Host.Folder = Path.Combine(_folder, "mine");
		_studio.Click("settings.button:externaleditorworkspace:Choose...");
		_studio.Click("settingsOK");
		_studio.Editor.OpenStudioFile(ServerPath.Of("Test Land", ServerTexts.Options));
		await _studio.WaitAsync(() => _studio.Host.OpenedFiles.Count == 1, "the external editor");
		var path = Path.Combine(_folder, "mine", "Test Land", "text", "serveroptions.txt");
		Assert.Equal((path, "my editor|-n|" + path), _studio.Host.OpenedFiles[0]);
		Assert.Contains("name=Test", File.ReadAllText(path), StringComparison.Ordinal);
	}
}
