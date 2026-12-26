using System.Text;
using Alpaxis.Forge.Protocol.ListServer;

namespace Alpaxis.Forge.Remote.Tests;

public sealed class SavedLoginsTests : IDisposable
{
	private static readonly ListServerPlace Other = new("Other", "other.test", 1234);
	private readonly string _folder = Path.Combine(AppContext.BaseDirectory, "logins-" + Guid.NewGuid().ToString("N"));
	private readonly SavedLogins _logins;

	public SavedLoginsTests() => _logins = new SavedLogins(_folder);

	public void Dispose()
	{
		if (Directory.Exists(_folder))
			Directory.Delete(_folder, true);
	}

	private SavedLogins Again()
	{
		var again = new SavedLogins(_folder);
		again.Load();
		return again;
	}

	[Fact]
	public void Keeps_accounts_and_passwords()
	{
		var first = _logins.Save(0, "Ann", "pässword", ListServerPlace.Main);
		var second = _logins.Save(0, "Bob", "", Other);
		var direct = _logins.Save(0, "Ann", "x", Other, true);
		var again = Again();
		Assert.Equal(["Ann", "Bob", "Ann"], again.Accounts.Select(account => account.Name));
		Assert.Equal([true, false, true], again.Accounts.Select(account => account.HasPassword));
		Assert.Equal(("pässword", "", "x"), (again.Password(first), again.Password(second), again.Password(direct)));
		Assert.Equal(direct, again.Selected!.Id);
		Assert.Equal(("other.test", 1234), (again.PlaceOf(again.Accounts[1]).Host, again.PlaceOf(again.Accounts[1]).Port));
		again.Select(second);
		again.Remove(first);
		Assert.Equal(["Bob", "Ann"], Again().Accounts.Select(account => account.Name));
		Assert.Equal(second, Again().Selected!.Id);
	}

	[Fact]
	public void An_account_of_the_same_name_and_place_is_changed_and_not_doubled()
	{
		var id = _logins.Save(0, "Ann", "one", ListServerPlace.Main);
		Assert.Equal(id, _logins.Save(0, "ann", "two", ListServerPlace.Main));
		Assert.NotEqual(id, _logins.Save(0, "Ann", "three", Other));
		Assert.Equal("two", Again().Password(id));
	}

	[Fact]
	public void Accounts_that_cannot_be_read_are_never_replaced()
	{
		_logins.Save(0, "Ann", "one", ListServerPlace.Main);
		var data = File.ReadAllBytes(Path.Combine(_folder, "accounts.dat"));
		File.WriteAllBytes(Path.Combine(_folder, "accounts.key"), new byte[32]);
		var again = Again();
		Assert.NotEqual("", again.Problem);
		Assert.Empty(again.Accounts);
		Assert.Throws<IOException>(() => again.Save(0, "Bob", "two", ListServerPlace.Main));
		File.Delete(Path.Combine(_folder, "accounts.key"));
		Assert.Throws<IOException>(() => again.Save(0, "Bob", "two", ListServerPlace.Main));
		Assert.False(File.Exists(Path.Combine(_folder, "accounts.key")));
		Assert.Equal(data, File.ReadAllBytes(Path.Combine(_folder, "accounts.dat")));
	}

	[Fact]
	public void Two_new_users_of_the_folder_do_not_replace_each_other()
	{
		var other = Again();
		_logins.Save(0, "Ann", "one", ListServerPlace.Main);
		other.Save(0, "Bob", "two", ListServerPlace.Main);
		var again = Again();
		Assert.Equal(["one", "two"], again.Accounts.Select(account => again.Password(account.Id)));
		Assert.Empty(Directory.GetFiles(_folder, "*.tmp.*"));
	}

	[Fact]
	public void Sees_what_another_program_saved_before_it_changes_something()
	{
		_logins.Save(0, "Ann", "one", ListServerPlace.Main);
		Again().Save(0, "Bob", "two", ListServerPlace.Main);
		_logins.Save(0, "Cid", "three", ListServerPlace.Main);
		Assert.Equal(["Ann", "Bob", "Cid"], Again().Accounts.Select(account => account.Name));
	}

	[Theory]
	[InlineData("{0}", "6c6973747365727665722e677261616c6f6e6c696e652e636f6d")]
	[InlineData(" {0}. ", "6c6973747365727665722e677261616c6f6e6c696e652e636f6d")]
	[InlineData("{0}", "3139382e32372e38362e313335")]
	[InlineData("{0}", "677261616c6f6e6c696e652e636f6d")]
	[InlineData("some.game.{0}", "677261616c6f6e6c696e652e636f6d")]
	[InlineData("::ffff:{0}", "3139382e32372e38362e313335")]
	public async Task A_refused_list_server_is_neither_saved_nor_used(string form, string code)
	{
		var name = Encoding.ASCII.GetString(Convert.FromHexString(code));
		foreach (var host in new[] { name, name.ToUpperInvariant() }.Select(host => form.Replace("{0}", host, StringComparison.Ordinal)))
		{
			Assert.Throws<IOException>(() => _logins.SavePlace("", Other with { Host = host }));
			Assert.Contains("cannot be used", (await Assert.ThrowsAsync<IOException>(() => ServerConnection.SignInAsync(host, 1, "a", "b", false))).Message, StringComparison.Ordinal);
			Assert.Contains("cannot be used", (await Assert.ThrowsAsync<IOException>(() => ServerConnection.ConnectAsync(ServerInfo.Direct(host, 1), "a", "b", null, new SharedOptions(), ""))).Message, StringComparison.Ordinal);
		}
		Assert.False(ListServerPlace.IsRefused(ListServerPlace.Main.Host));
		Assert.False(await ListServerPlace.LeadsToRefusedAsync("localhost"));
	}

	[Fact]
	public void Keeps_list_servers()
	{
		Directory.CreateDirectory(_folder);
		File.WriteAllText(Path.Combine(_folder, "listservers.conf"), "Alpaxis\tlistserver.alpaxis.net\t14922\nFirst\tfirst.test\t14900\nold.test:14901\n\n");
		_logins.SavePlace("", Other);
		Assert.Equal(["Alpaxis", "First", "old.test", "Other"], Again().Places.Select(place => place.Name));
		Assert.Throws<IOException>(() => _logins.SavePlace("", Other with { Name = "alpaxis" }));
		var id = _logins.Save(0, "Ann", "", Other);
		_logins.SavePlace("Other", Other with { Name = "Renamed" });
		Assert.Equal("Renamed", _logins.PlaceOf(_logins.Accounts.Single(account => account.Id == id)).Name);
		_logins.RemovePlace("First");
		Assert.Equal("old.test\told.test\t14901\nRenamed\tother.test\t1234\n", File.ReadAllText(Path.Combine(_folder, "listservers.conf")));
	}

	[Fact]
	public void Changes_only_the_staff_line_of_the_options()
	{
		_logins.SetStaffOnly(true);
		Assert.False(Directory.Exists(_folder));
		Directory.CreateDirectory(_folder);
		var options = Path.Combine(_folder, "control2config.txt");
		File.WriteAllBytes(options, Encoding.Latin1.GetBytes("a=\xe9\r\nstaffserversonly=false\r\nb=2\r\n"));
		_logins.Load();
		Assert.False(_logins.StaffOnly);
		_logins.SetStaffOnly(true);
		Assert.True(Again().StaffOnly);
		Assert.Equal("a=\xe9\r\nstaffserversonly=true\r\nb=2\r\n", Encoding.Latin1.GetString(File.ReadAllBytes(options)));
	}

	[Fact]
	public void Changes_one_option_and_keeps_the_others()
	{
		_logins.SetOption("mcpwrite", "true");
		Assert.Equal("true", Again().Option("mcpwrite"));
		var path = Path.Combine(_folder, "control2config.txt");
		File.WriteAllText(path, "nick=Ann\r\nMcpWrite=true\r\nmcpwriter=1", Encoding.Latin1);
		_logins.SetOption("mcpwrite", "$1");
		_logins.SetOption("mcpfileroots", "");
		Assert.Equal("nick=Ann\r\nmcpwrite=$1\r\nmcpwriter=1\nmcpfileroots=\n", File.ReadAllText(path, Encoding.Latin1));
		Assert.Null(_logins.FindOption("mcpread"));
		Assert.Equal("", _logins.FindOption("mcpfileroots"));
	}
}
