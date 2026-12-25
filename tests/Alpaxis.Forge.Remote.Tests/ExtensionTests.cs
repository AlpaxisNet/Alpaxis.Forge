using System.Text.Json;
using Alpaxis.Forge.Protocol.Testing;
using Alpaxis.Forge.Remote.Sync;

namespace Alpaxis.Forge.Remote.Tests;

public sealed class ExtensionTests : IDisposable
{
	private readonly string _folder = Path.Combine(AppContext.BaseDirectory, "extensions-" + Guid.NewGuid().ToString("N"));
	private readonly PumpSynchronizationContext _context = new("test extensions");
	private readonly ExtensionHost _host;

	public ExtensionTests()
	{
		Directory.CreateDirectory(Path.Combine(_folder, "own"));
		_host = new ExtensionHost([Path.Combine(_folder, "program"), Path.Combine(_folder, "own")], StateFile, _context);
	}

	private string StateFile => Path.Combine(_folder, "extensions.state");

	public void Dispose()
	{
		RunAsync(_host.EndAsync).Wait(TimeSpan.FromSeconds(10));
		_context.Dispose();
		Directory.Delete(_folder, true);
	}

	[Fact]
	public async Task An_extension_hears_buttons_and_stops_when_it_is_turned_off()
	{
		var place = FakeExtension.Write(_host.Folder);
		await RunAsync(_host.SearchAsync);
		var extension = Assert.Single(_host.Extensions);
		Assert.Equal((false, true, "Off"), (extension.Enabled, extension.InTab, extension.State));
		Do(() => _host.Enable(extension, true));
		await UntilAsync(() => Texts(extension).Count == 2, "the greeting");
		Assert.Equal(["a warning", "hello"], Texts(extension).Order(StringComparer.Ordinal));
		Assert.Equal("Running", extension.State);
		Assert.Equal("helper 1 1\n", File.ReadAllText(StateFile));
		Do(() => _host.Press(extension, extension.Package.Actions[0], new ExtensionScript("weapons", "-Shop", "Weapon -Shop", "function onCreated() {\n\techo(\"ä\");\n}", "echo")));
		await UntilAsync(() => Texts(extension).Contains("pressed"), "the answer");
		using var seen = JsonDocument.Parse(File.ReadAllText(Path.Combine(place, "seen")));
		var context = seen.RootElement.GetProperty("params").GetProperty("context");
		Assert.Equal(("window/action", "format", "weapons:-Shop", "function onCreated() {\n\techo(\"ä\");\n}", "echo"), (seen.RootElement.GetProperty("method").GetString(), seen.RootElement.GetProperty("params").GetProperty("action").GetString(),
			context.GetProperty("windowId").GetString(), context.GetProperty("text").GetString(), context.GetProperty("selection").GetString()));
		Do(() => _host.Enable(extension, false));
		await UntilAsync(() => File.Exists(Path.Combine(place, "stopped")), "its end");
		Assert.Equal(("Off", "helper 0 1\n"), (extension.State, File.ReadAllText(StateFile)));
	}

	[Fact]
	public async Task An_extension_that_ends_by_itself_says_so_and_can_be_started_again()
	{
		File.WriteAllText(StateFile, "other 1 0 files\nhelper 1 0 script-read\n");
		FakeExtension.Write(_host.Folder);
		await RunAsync(_host.SearchAsync);
		var extension = Assert.Single(_host.Extensions);
		await UntilAsync(() => Texts(extension).Contains("hello"), "the greeting");
		Do(() => _host.Press(extension, extension.Package.Actions[1], new ExtensionScript("text", "a", "a", "die", "")));
		await UntilAsync(() => !extension.Runs, "its end");
		Assert.Equal("It ended by itself with code 3", extension.State);
		Assert.Throws<IOException>(() => _host.Press(extension, extension.Package.Actions[0], new ExtensionScript("text", "a", "a", "", "")));
		Do(() => _host.Enable(extension, true));
		await UntilAsync(() => Texts(extension).Count(text => text == "hello") == 2, "the second greeting");
		Do(() => _host.ShowInTab(extension, true));
		Assert.Equal("other 1 0 files\nhelper 1 1 script-read\n", File.ReadAllText(StateFile));
	}

	[Fact]
	public async Task Removing_an_extension_deletes_only_its_folder()
	{
		var place = FakeExtension.Write(_host.Folder);
		FakeExtension.Write(Path.Combine(_folder, "program"));
		File.WriteAllText(Path.Combine(_folder, "program", "helper", "extension.json"), """{ "id": "fixed", "name": "A Fixed One", "version": "1", "entry": "missing.exe" }""");
		File.WriteAllText(StateFile, "helper 1 1\nother 0 0\n");
		await RunAsync(_host.SearchAsync);
		Assert.Equal(["fixed", "helper"], _host.Extensions.Select(extension => extension.Package.Id));
		var (fixedOne, extension) = (_host.Extensions[0], _host.Extensions[1]);
		Do(() => _host.Enable(fixedOne, true));
		await UntilAsync(() => fixedOne.Failure != "", "the failure");
		Assert.Equal("There is no missing.exe in its folder.", fixedOne.State);
		Assert.False(_host.CanRemove(fixedOne));
		await UntilAsync(() => Texts(extension).Contains("hello"), "the greeting");
		await RunAsync(() => _host.RemoveAsync(extension, folder =>
		{
			Directory.Delete(folder, true);
			return Task.CompletedTask;
		}));
		Assert.False(Directory.Exists(place));
		Assert.Equal("fixed", Assert.Single(_host.Extensions).Package.Id);
		Assert.Equal("other 0 0\nfixed 1 0\n", File.ReadAllText(StateFile));
	}

	[Fact]
	public async Task The_next_run_waits_for_the_end_of_the_one_before()
	{
		var place = FakeExtension.Write(_host.Folder);
		await RunAsync(_host.SearchAsync);
		var extension = Assert.Single(_host.Extensions);
		Do(() => _host.Enable(extension, true));
		await UntilAsync(() => Texts(extension).Contains("hello"), "the greeting");
		Do(() =>
		{
			_host.Enable(extension, false);
			_host.Enable(extension, true);
		});
		Assert.Equal("Starting", extension.State);
		await UntilAsync(() => extension.State == "Running", "the second run");
		Assert.True(File.Exists(Path.Combine(place, "stopped")));
	}

	[Fact]
	public async Task One_that_is_turned_on_during_a_search_runs_only_once()
	{
		var place = FakeExtension.Write(_host.Folder);
		await RunAsync(_host.SearchAsync);
		var old = Assert.Single(_host.Extensions);
		await RunAsync(() =>
		{
			var search = _host.SearchAsync();
			_host.Enable(old, true);
			return search;
		});
		var extension = Assert.Single(_host.Extensions);
		Assert.NotSame(old, extension);
		Assert.Equal((false, true), (old.Runs, extension.Runs));
		await UntilAsync(() => Texts(extension).Contains("hello"), "the greeting");
		Do(() => _host.Press(extension, extension.Package.Actions[0], new ExtensionScript("text", "a", "a", "", "")));
		await UntilAsync(() => Texts(extension).Contains("pressed"), "the answer");
		Assert.Single(File.ReadAllLines(Path.Combine(place, "seen")));
	}

	[Theory]
	[InlineData("""{ "id": "a", "name": "A", "version": "1", "entry": "../x.exe" }""", "Its entry is not in its folder")]
	[InlineData("""{ "id": "a b", "name": "A", "version": "1", "entry": "x.exe" }""", "Its id has a space in it")]
	[InlineData("""{ "id": "a", "version": "1" }""", "Its description has no name, entry")]
	[InlineData("""{ "id": "a", "name": "A", "version": "1", "mode": "auto" }""", "Its description has no runtime")]
	[InlineData("[1]", "Its description is no JSON object")]
	[InlineData("{", "Its description is no valid JSON")]
	public void A_wrong_description_is_listed_with_its_problem(string json, string problem)
	{
		var package = Describe("extension.json", json);
		Assert.StartsWith(problem, package.Problem, StringComparison.Ordinal);
		Assert.NotEqual("", package.Id);
	}

	[Fact]
	public void Descriptions_can_be_plain_lines_too()
	{
		var package = Describe("extension.ini", "# a note\r\nid = lines\r\nname = By Lines\r\nversion = 2\r\nruntime = python\r\nentry = main.py\r\ncapabilities = script-read, file-read\r\nui = output-tab\r\nwindowActions = script-editor:format:Format It, lint, other-window:x:X\r\n");
		Assert.Equal(("", "lines", "By Lines", "python", true), (package.Problem, package.Id, package.Name, package.Runtime, package.WantsTab));
		Assert.Equal(["script-read", "file-read"], package.Needs);
		Assert.Equal([new ExtensionAction("format", "Format It", false, ""), new ExtensionAction("lint", "lint", false, "")], package.Actions);
	}

	[Theory]
	[InlineData("plain text", "plain text")]
	[InlineData("""{"display":"shown","text":"not"}""", "shown")]
	[InlineData("""{"id":1,"result":{"message":"inside"}}""", "inside")]
	[InlineData("""{"type":"ready"}""", "")]
	[InlineData("""{"type":"count","lines":3,"of":{"name":"a"}}""", "type=count, lines=3, of={name=a}")]
	[InlineData("{broken", "{broken")]
	public void What_an_extension_writes_is_shown_as_text(string line, string shown) => Assert.Equal(shown, ExtensionMessages.Shown(line));

	private static List<string> Texts(Extension extension) => [.. extension.Lines.ToArray().Select(line => line.Text)];

	private ExtensionPackage Describe(string file, string text)
	{
		var folder = Directory.CreateDirectory(Path.Combine(_host.Folder, "described")).FullName;
		File.WriteAllText(Path.Combine(folder, file), text);
		return Assert.Single(ExtensionPackage.Find([_host.Folder]));
	}

	private void Do(Action action) => _context.Send(_ => action(), null);

	private Task RunAsync(Func<Task> action)
	{
		var done = new TaskCompletionSource();
		_context.Post(async _ =>
		{
			try
			{
				await action();
				done.SetResult();
			}
			catch (Exception failure)
			{
				done.SetException(failure);
			}
		}, null);
		return done.Task;
	}

	private static async Task UntilAsync(Func<bool> until, string what)
	{
		var end = DateTime.UtcNow.AddSeconds(20);
		while (!until())
		{
			Assert.True(DateTime.UtcNow < end, "Waited for " + what);
			await Task.Delay(20);
		}
	}
}
