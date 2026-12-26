using System.Text;
using Alpaxis.Forge.Protocol.Session;
using Alpaxis.Forge.Protocol.Testing;

namespace Alpaxis.Forge.Remote.Tests;

public sealed class ServerStorageTests : IAsyncLifetime
{
	private readonly FakeGameServer _server = new();
	private RcSession _session = null!;
	private ServerStorage _storage = null!;

	public async Task InitializeAsync()
	{
		_server.FolderRights.Add("rw levels/images/*");
		_server.Files["levels/start.nw"] = "GLEVNW01\n"u8.ToArray();
		_server.Files["levels/empty.txt"] = [];
		_server.Files["levels/images/tree.png"] = new byte[100_000];
		_server.Files["config/options.txt"] = "name=Test"u8.ToArray();
		_session = new(new() { Account = "Staff", Password = "secret", PcIdList = "linux,abc,def,", ConnectTimeout = TimeSpan.FromSeconds(3), LoginTimeout = TimeSpan.FromSeconds(3), DownloadInactivityTimeout = TimeSpan.FromSeconds(3) });
		var result = await _session.ConnectAsync(_server.Host, _server.Port);
		Assert.True(result.Success, result.Error);
		_storage = new(_session, _session.FileBrowser) { Timeout = TimeSpan.FromSeconds(3) };
	}

	public Task DisposeAsync()
	{
		_storage.Dispose();
		_session.Dispose();
		_server.Dispose();
		return Task.CompletedTask;
	}

	[Fact]
	public async Task Folders_added_to_the_rights_are_listed_after_asking_again()
	{
		Assert.Equal(["config", "levels"], (await _storage.BrowseAsync("")).Select(entry => entry.Name));
		_server.FolderRights.Add("rw uploads/*");
		Assert.Equal(["config", "levels"], (await _storage.BrowseAsync("")).Select(entry => entry.Name));
		_storage.ForgetFolders();
		Assert.Equal(["config", "levels", "uploads"], (await _storage.BrowseAsync("")).Select(entry => entry.Name));
		_server.FolderRights.Remove("r config/*");
		_storage.ForgetFolders();
		Assert.Equal(["levels", "uploads"], (await _storage.BrowseAsync("")).Select(entry => entry.Name));
	}

	[Fact]
	public async Task Reads_and_writes_the_options_like_a_file()
	{
		_server.ServerOptions = "name=Test\nmaxplayers=64";
		Assert.Equal("name=Test\nmaxplayers=64", Encoding.UTF8.GetString((await _storage.ReadAsync("Server Options"))!));
		await _storage.WriteAsync("Server Options", "name=Test\nmaxplayers=32"u8.ToArray());
		Assert.Equal("name=Test\nmaxplayers=32", _server.ServerOptions);
		_server.ServerOptions = "name=Other";
		await Assert.ThrowsAsync<ServerFileChangedException>(() => _storage.WriteAsync("Server Options", "name=Mine"u8.ToArray()));
		await _storage.WriteAsync("Server Options", "name=Mine"u8.ToArray(), true);
		Assert.Equal("name=Mine", _server.ServerOptions);
	}

	[Fact]
	public async Task Says_when_the_server_does_not_send_a_text()
	{
		_server.DenyTexts = true;
		Assert.Contains("did not send Server Flags", (await Assert.ThrowsAsync<IOException>(() => _storage.ReadAsync("Server Flags"))).Message, StringComparison.Ordinal);
		Assert.Contains("can only be read", (await Assert.ThrowsAsync<IOException>(() => _storage.WriteAsync("start.nw - NPCs", []))).Message, StringComparison.Ordinal);
	}

	[Fact]
	public async Task Lists_folders_and_files()
	{
		Assert.Equal(["config", "levels"], await _storage.ListAsync(""));
		Assert.Equal(["empty.txt", "images", "start.nw"], await _storage.ListAsync("levels"));
		Assert.Equal(["tree.png"], await _storage.ListAsync("levels/images/"));
		Assert.Empty(await _storage.ListAsync("secret"));
	}

	[Fact]
	public async Task Tells_files_from_folders()
	{
		Assert.True(await _storage.IsFolderAsync("levels/images"));
		Assert.False(await _storage.IsFolderAsync("levels/start.nw"));
		Assert.True(await _storage.ExistsAsync("levels/start.nw"));
		Assert.True(await _storage.ExistsAsync("LEVELS/START.NW"));
		Assert.False(await _storage.ExistsAsync("levels/missing.nw"));
	}

	[Fact]
	public async Task Reads_files()
	{
		Assert.Equal("GLEVNW01\n"u8.ToArray(), await _storage.ReadAsync("levels/start.nw"));
		Assert.Equal(new byte[100_000], await _storage.ReadAsync("levels/images/tree.png"));
		Assert.Empty((await _storage.ReadAsync("levels/empty.txt"))!);
		Assert.Null(await _storage.ReadAsync("levels/missing.nw"));
	}

	[Theory]
	[InlineData(20)]
	[InlineData(100_000)]
	public async Task Writes_files_and_reads_them_back(int size)
	{
		var content = Enumerable.Range(0, size).Select(i => (byte)(i * 7)).ToArray();
		await _storage.WriteAsync("levels/new.nw", content);
		Assert.Equal(content, _server.Files["levels/new.nw"]);
		Assert.Equal(content, await _storage.ReadAsync("levels/new.nw"));
		await _storage.WriteAsync("levels/new.nw", content[..10]);
		Assert.Equal(content[..10], _server.Files["levels/new.nw"]);
	}

	[Fact]
	public async Task Refuses_a_folder_without_the_right_to_write()
	{
		var error = await Assert.ThrowsAsync<IOException>(() => _storage.WriteAsync("config/options.txt", [1]));
		Assert.Contains("config/options.txt", error.Message);
		Assert.Equal("name=Test"u8.ToArray(), _server.Files["config/options.txt"]);
	}

	[Fact]
	public async Task Does_not_replace_what_someone_else_changed()
	{
		await _storage.ReadAsync("levels/start.nw");
		var theirs = "GLEVNW01\nBOARD"u8.ToArray();
		_server.Files["levels/start.nw"] = theirs;
		var error = await Assert.ThrowsAsync<ServerFileChangedException>(() => _storage.WriteAsync("levels/start.nw", [1, 2, 3]));
		Assert.False(error.Deleted);
		Assert.Equal(theirs, _server.Files["levels/start.nw"]);
		await _storage.WriteAsync("levels/start.nw", [1, 2, 3], true);
		Assert.Equal([1, 2, 3], _server.Files["levels/start.nw"]);
	}

	[Fact]
	public async Task Reading_again_does_not_hide_a_change()
	{
		await _storage.ReadAsync("levels/start.nw");
		_server.Files["levels/start.nw"] = "GLEVNW01\nBOARD"u8.ToArray();
		await _storage.ReadAsync("levels/start.nw");
		await Assert.ThrowsAsync<ServerFileChangedException>(() => _storage.WriteAsync("levels/start.nw", [1, 2, 3]));
		_storage.Forget("levels/start.nw");
		await _storage.ReadAsync("levels/start.nw");
		await _storage.WriteAsync("levels/start.nw", [1, 2, 3]);
		Assert.Equal([1, 2, 3], _server.Files["levels/start.nw"]);
	}

	[Fact]
	public async Task Does_not_bring_back_what_someone_else_deleted()
	{
		await _storage.ReadAsync("levels/start.nw");
		_server.Files.TryRemove("levels/start.nw", out _);
		var error = await Assert.ThrowsAsync<ServerFileChangedException>(() => _storage.WriteAsync("levels/start.nw", [1]));
		Assert.True(error.Deleted);
		Assert.False(_server.Files.ContainsKey("levels/start.nw"));
	}

	[Fact]
	public async Task Reads_many_files_and_finds_those_in_other_folders()
	{
		var big = Enumerable.Range(0, 90_000).Select(index => (byte)index).ToArray();
		for (var index = 0; index < 12; index++)
			_server.Files[$"levels/part{index}.nw"] = [(byte)index, .. big];
		_server.Files["levels/images/part12.nw"] = "far"u8.ToArray();
		_server.Files["levels/images/part1.nw"] = "hidden by the one in levels"u8.ToArray();
		_server.Files["config/part13.nw"] = "no level"u8.ToArray();
		var read = await _storage.ReadManyAsync("levels", [.. Enumerable.Range(0, 14).Select(index => $"Part{index}.nw"), "empty.txt"]);
		Assert.Equal(["levels/empty.txt", "levels/images/part12.nw", .. Enumerable.Range(0, 12).Select(index => $"levels/part{index}.nw").Order(StringComparer.Ordinal)], read.Select(file => file.Path).Order(StringComparer.Ordinal));
		Assert.All(read.Where(file => file.Content.Length > 90_000), file => Assert.Equal($"levels/part{file.Content[0]}.nw", file.Path));
		Assert.Equal("far"u8.ToArray(), read.Single(file => file.Path == "levels/images/part12.nw").Content);
		_server.Files["levels/part3.nw"] = "changed by somebody"u8.ToArray();
		await Assert.ThrowsAsync<ServerFileChangedException>(() => _storage.WriteAsync("levels/part3.nw", "mine"u8.ToArray()));
		await _storage.ReadManyAsync("levels", ["part3.nw"]);
		await Assert.ThrowsAsync<ServerFileChangedException>(() => _storage.WriteAsync("levels/part3.nw", "mine"u8.ToArray()));
		_storage.Renew("levels/part3.nw");
		await _storage.WriteAsync("levels/part3.nw", "mine"u8.ToArray());
		Assert.Equal("mine"u8.ToArray(), _server.Files["levels/part3.nw"]);
	}

	[Fact]
	public async Task Answers_several_requests_at_once()
	{
		var reads = await Task.WhenAll(_storage.ReadAsync("levels/start.nw"), _storage.ReadAsync("config/options.txt"), _storage.ReadAsync("levels/images/tree.png"));
		Assert.Equal([9, 9, 100_000], reads.Select(content => content!.Length));
	}

	[Fact]
	public async Task Fails_at_once_when_the_connection_ends()
	{
		await _storage.ListAsync("");
		_server.EmulateFileBrowser = false;
		var reading = _storage.ReadAsync("levels/start.nw");
		_session.Disconnect();
		await Assert.ThrowsAsync<IOException>(() => reading);
	}
}
