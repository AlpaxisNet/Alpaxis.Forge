using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace Alpaxis.Forge.Remote;

/// <summary>Keeps the private messages with each account in a file that Remote Control reads and writes as well.</summary>
/// <param name="log">Writes the files.</param>
internal sealed class MessageHistory(ChatLog log)
{
	/// <summary>The folder of the user's options; empty when nothing is kept.</summary>
	public string Folder { get; set; } = "";

	/// <summary>Adds a message.</summary>
	/// <param name="account">The other account, which names the file.</param>
	/// <param name="sender">Who wrote it.</param>
	/// <param name="text">The message.</param>
	/// <param name="at">When.</param>
	public Task Append(string account, string sender, string text, DateTime at) => Folder == "" || account == "" || sender == "" || text == ""
		? Task.CompletedTask
		: log.Append(FileOf(account), sender + " (" + at.ToString("ddd MMM dd HH:mm:ss yyyy", CultureInfo.InvariantCulture) + "):\n" + MessageText.WithoutLabel(text) + "\n");

	/// <summary>Reads what was kept for an account; empty when there is nothing. Throws <see cref="IOException"/> when the file cannot be read.</summary>
	/// <param name="account">The other account.</param>
	public async Task<string> ReadAsync(string account)
	{
		await log.Written.ConfigureAwait(false);
		return Folder == "" || !File.Exists(FileOf(account)) ? "" : MessageText.WithoutLabel(await File.ReadAllTextAsync(FileOf(account)).ConfigureAwait(false));
	}

	/// <summary>The file of an account: every byte of its name that is no plain letter or digit is written as its number.</summary>
	private string FileOf(string account) => Path.Combine(Folder, "PMs", string.Concat(Encoding.UTF8.GetBytes(account).Select(part => char.IsAsciiLetterOrDigit((char)part) ? ((char)part).ToString() : "%" + part.ToString("D3", CultureInfo.InvariantCulture))) + ".txt");
}
