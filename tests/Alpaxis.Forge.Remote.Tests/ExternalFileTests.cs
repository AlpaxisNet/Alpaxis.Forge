namespace Alpaxis.Forge.Remote.Tests;

public sealed class ExternalFileTests
{
	[Fact]
	public void Two_names_never_share_a_file()
	{
		using var temp = new TempFolder();
		var plain = ExternalFile.PathFor(temp.Path, "My:Server", "weapons", "a_b");
		var changed = ExternalFile.PathFor(temp.Path, "My:Server", "weapons", "a/b");
		Assert.Equal(Path.Combine(temp.Path, "My_Server", "weapons", "a_b.gs2"), plain);
		Assert.StartsWith(Path.Combine(temp.Path, "My_Server", "weapons", "a_b-"), changed, StringComparison.Ordinal);
		Assert.Equal(Path.Combine(temp.Path, "s", "text", "serveroptions.txt"), ExternalFile.PathFor(temp.Path, "s", "text", "serveroptions.txt"));
		Assert.StartsWith(Path.Combine(temp.Path, "__", "npcs", "untitled-"), ExternalFile.PathFor(temp.Path, "..", "npcs", ""), StringComparison.Ordinal);
	}

	[Theory]
	[InlineData("editor --wait \"{file}\"", "editor|--wait|/f/x y.gs2")]
	[InlineData("\"my editor\" -n", "my editor|-n|/f/x y.gs2")]
	[InlineData("'my editor' \"a \\\"b\\\"\" --at={file}", "my editor|a \"b\"|--at=/f/x y.gs2")]
	[InlineData("  ", "")]
	public void A_command_is_split_into_words(string command, string words) => Assert.Equal(words, string.Join('|', ExternalFile.CommandLine(command, "/f/x y.gs2")));

	[Fact]
	public void A_batch_file_gets_no_name_a_command_window_would_act_on()
	{
		using var temp = new TempFolder();
		var program = Path.Combine(temp.Path, "my editor.cmd");
		File.WriteAllText(program, "");
		Assert.Equal([program, "/f/a b.gs2"], ExternalFile.CommandLine(program, "/f/a b.gs2"));
		Assert.Throws<IOException>(() => ExternalFile.CommandLine(program, "/f/a&calc.gs2"));
		Assert.Throws<IOException>(() => ExternalFile.CommandLine("\"" + program.Replace("\\", "\\\\", StringComparison.Ordinal) + "\" {file}", "/f/%PATH%.gs2"));
	}

	[Fact]
	public void The_options_say_what_opens_by_itself()
	{
		Assert.True(ExternalFile.Covers("scripts", true));
		Assert.False(ExternalFile.Covers("scripts", false));
		Assert.True(ExternalFile.Covers("text", false));
		Assert.False(ExternalFile.Covers("off", true));
	}

	[Fact]
	public async Task A_save_that_failed_is_tried_again_and_an_older_text_never_comes_back()
	{
		using var temp = new TempFolder();
		var (path, taken, works) = (Path.Combine(temp.Path, "a.gs2"), new List<string>(), false);
		using var file = await ExternalFile.OpenAsync(path, "one", text =>
		{
			lock (taken)
				taken.Add(text);
			return Task.FromResult(works);
		}, _ => { });
		async Task TakenAsync(params string[] texts)
		{
			for (var tries = 0; tries < 100 && !Same(); tries++)
				await Task.Delay(50);
			Assert.True(Same(), string.Join(", ", taken));
			bool Same()
			{
				lock (taken)
					return taken.SequenceEqual(texts);
			}
		}
		File.WriteAllText(path, "two");
		await TakenAsync("two");
		await Task.Delay(400);
		works = true;
		File.WriteAllText(path, "two");
		await TakenAsync("two", "two");
		File.WriteAllText(path, "two");
		await file.WriteAsync("three");
		await Task.Delay(700);
		await TakenAsync("two", "two");
		Assert.Equal("three", await ExternalFile.ReadAsync(path));
	}

	[Fact]
	public async Task Bytes_that_are_no_text_stay_as_they_are()
	{
		using var temp = new TempFolder();
		var path = Path.Combine(temp.Path, "a.gs2");
		File.WriteAllBytes(path, [0xEF, 0xBB, 0xBF, (byte)'a', 0xFF, (byte)'\r', (byte)'\n']);
		var text = await ExternalFile.ReadAsync(path);
		using var file = await ExternalFile.OpenAsync(Path.Combine(temp.Path, "b.gs2"), text!, _ => Task.FromResult(true), _ => { });
		Assert.Equal([(byte)'a', 0xFF, (byte)'\n'], File.ReadAllBytes(file.Path));
		Assert.Null(await ExternalFile.ReadAsync(Path.Combine(temp.Path, "none.gs2")));
	}
}
