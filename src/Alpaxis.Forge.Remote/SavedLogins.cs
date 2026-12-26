using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace Alpaxis.Forge.Remote;

/// <summary>An account saved for signing in; ask <see cref="SavedLogins.Password"/> for its password.</summary>
/// <param name="Id">A number that stays the same when the account is edited.</param>
/// <param name="Name">The account.</param>
/// <param name="Place">The list server it signs in at, or the game server when it is direct; empty when none was chosen.</param>
/// <param name="Direct">Whether it connects to one game server without a list server.</param>
/// <param name="HasPassword">Whether its password is saved.</param>
public sealed record SavedLogin(ulong Id, string Name, string Place, bool Direct, bool HasPassword);

/// <summary>A list server accounts can sign in at.</summary>
/// <param name="Name">The name.</param>
/// <param name="Host">The host.</param>
/// <param name="Port">The port.</param>
public sealed record ListServerPlace(string Name, string Host, int Port)
{
	/// <summary>The list server that is always there.</summary>
	public static ListServerPlace Main { get; } = new("Alpaxis", "listserver.alpaxis.net", 14922);

	private static readonly string[] Refused = ["dcc5d34921d050390ff1a0722ca1c917d047ba6bd86aee975ffc7832387677a6", "333be38c34ca39c60bcac889707e267a43f2a7c7b4c4e4fbe521f0f5546bd2e2"];

	/// <summary>Whether a host cannot be used; the refused domain, with all below it, and address are known only by their SHA-256.</summary>
	/// <param name="host">The host or address.</param>
	public static bool IsRefused(string host)
	{
		var name = host.Trim().TrimEnd('.').ToLowerInvariant();
		return IPAddress.TryParse(name, out var address) ? IsRefused(address) : name.Split('.') is var parts && Enumerable.Range(0, parts.Length).Any(start => Matches(string.Join('.', parts[start..])));
	}

	/// <summary>Whether a host is refused or leads to a refused address; one that cannot be resolved is left to the connection.</summary>
	/// <param name="host">The host or address.</param>
	/// <param name="cancel">Ends the wait.</param>
	public static async Task<bool> LeadsToRefusedAsync(string host, CancellationToken cancel = default)
	{
		if (IsRefused(host))
			return true;
		try
		{
			return (await Dns.GetHostAddressesAsync(host.Trim(), cancel).ConfigureAwait(false)).Any(IsRefused);
		}
		catch (Exception failure) when (failure is SocketException or ArgumentException)
		{
			return false;
		}
	}

	/// <summary>Whether an address is refused.</summary>
	/// <param name="address">The address.</param>
	public static bool IsRefused(IPAddress address) => Matches((address.IsIPv4MappedToIPv6 ? address.MapToIPv4() : address).ToString());

	private static bool Matches(string text) => Refused.Contains(Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(text))));

	/// <summary>The host and port.</summary>
	public string Address => Host + ":" + Port.ToString(CultureInfo.InvariantCulture);

	/// <summary>How a saved account names it.</summary>
	public string Label => Name + " — " + Address;

	/// <summary>Reads a host and port; null when the text is not one.</summary>
	/// <param name="text">The text.</param>
	public static ListServerPlace? Parse(string text)
	{
		var address = text[(text.LastIndexOf(' ') + 1)..];
		var colon = address.LastIndexOf(':');
		return colon > 0 && int.TryParse(address.AsSpan(colon + 1), NumberStyles.None, CultureInfo.InvariantCulture, out var port) && port is > 0 and <= 65535 ? new ListServerPlace(address[..colon], address[..colon], port) : null;
	}
}

/// <summary>
///     The accounts and list servers this user shares with Remote Control. The account file is encrypted with a key that lies beside it;
///     everything is read again before each change, and a file that cannot be read is never replaced.
/// </summary>
/// <param name="folder">The folder of the files.</param>
public sealed class SavedLogins(string folder)
{
	private const string Format = "GScriptRCAccounts3";
	private const string PlacesFile = "listservers.conf";
	private const string OptionsFile = "control2config.txt";
	private const int KeySize = 32;
	private const int NonceSize = 12;
	private const int TagSize = 16;
	private static readonly byte[] FileMark = "GSRCACC1"u8.ToArray();
	private static readonly byte[] PasswordMark = "PWG1"u8.ToArray();
	private readonly List<Entry> _entries = [];
	private readonly List<ListServerPlace> _places = [];
	private string[] _options = [];
	private byte[] _key = [];
	private ulong _selected;
	private bool _placesLost;
	private bool _found;

	/// <summary>The folder of this user, which Remote Control uses too.</summary>
	public static string UserFolder => OperatingSystem.IsWindows()
		? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Alpaxis", "RC")
		: Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".alpaxis", "RC");

	/// <summary>Why the saved accounts cannot be used; empty when they can.</summary>
	public string Problem { get; private set; } = "";

	/// <summary>The accounts, in their order.</summary>
	public IReadOnlyList<SavedLogin> Accounts => [.. _entries.Select(Public)];

	/// <summary>The account that was used last; null when there is none.</summary>
	public SavedLogin? Selected => Accounts.FirstOrDefault(account => account.Id == _selected) ?? Accounts.FirstOrDefault();

	/// <summary>The list servers, the main one first.</summary>
	public IReadOnlyList<ListServerPlace> Places => [ListServerPlace.Main, .. _places];

	/// <summary>Whether only the servers the account is staff on are listed, as set in Remote Control; null when it was never set.</summary>
	public bool? StaffOnly { get; private set; }

	/// <summary>An option as set in Remote Control; empty when it is not set.</summary>
	public string Option(string name) => FindOption(name) ?? "";

	/// <summary>An option as set in Remote Control; null when it is not set.</summary>
	/// <param name="name">Its name.</param>
	public string? FindOption(string name) => _options.LastOrDefault(line => line.StartsWith(name + "=", StringComparison.OrdinalIgnoreCase)) is { } line ? line[(name.Length + 1)..].Trim() : null;

	/// <summary>The folder everything is kept in.</summary>
	public string Folder => folder;

	/// <summary>Reads the options again.</summary>
	public void LoadOptions() => _options = Lines(OptionsFile) ?? _options;

	/// <summary>Changes an option; the others stay as they are. Throws <see cref="IOException"/> when that fails.</summary>
	/// <param name="name">Its name.</param>
	/// <param name="value">Its value.</param>
	public void SetOption(string name, string value) => Guarded(() =>
	{
		var text = File.Exists(PathOf(OptionsFile)) ? Encoding.Latin1.GetString(File.ReadAllBytes(PathOf(OptionsFile))) : "";
		var line = name + "=" + value;
		var changed = Regex.Replace(text, "^" + Regex.Escape(name) + "=[^\r\n]*", _ => line, RegexOptions.Multiline | RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
		if (!Regex.IsMatch(changed, "^" + Regex.Escape(name) + "=", RegexOptions.Multiline | RegexOptions.IgnoreCase | RegexOptions.CultureInvariant))
			changed += (changed == "" || changed.EndsWith('\n') ? "" : "\n") + line + "\n";
		if (changed != text)
			Store(OptionsFile, Encoding.Latin1.GetBytes(changed));
		LoadOptions();
	});

	/// <summary>Reads everything again.</summary>
	public void Load()
	{
		_places.Clear();
		var places = Lines(PlacesFile);
		_placesLost = places is null;
		foreach (var line in places ?? [])
			if ((line.Split('\t') is [{ Length: > 0 } name, { Length: > 0 } host, var port] ? ListServerPlace.Parse(host + ":" + port) is { } known ? known with { Name = name } : null : ListServerPlace.Parse(line)) is { } place && place != ListServerPlace.Main)
				_places.Add(place);
		_options = Lines(OptionsFile) ?? [];
		StaffOnly = Option("staffserversonly") is { Length: > 0 } staff ? staff.ToLowerInvariant() is "true" or "1" : null;
		_entries.Clear();
		(_key, _selected, Problem) = ([], 0, "");
		try
		{
			if (File.Exists(PathOf("accounts.key")))
				_key = File.ReadAllBytes(PathOf("accounts.key"));
			_found = File.Exists(PathOf("accounts.dat"));
			if (_found && (_key.Length != KeySize || !Read(File.ReadAllBytes(PathOf("accounts.dat")))))
				Problem = "The saved accounts could not be read, so they are left as they are.";
			else if (_key.Length is not (0 or KeySize))
				Problem = "The key of the saved accounts is damaged, so nothing is saved.";
		}
		catch (Exception failure) when (failure is IOException or UnauthorizedAccessException)
		{
			Problem = "The saved accounts could not be read: " + failure.Message;
		}
		if (Problem != "")
			_entries.Clear();
	}

	/// <summary>The saved password of an account; empty when there is none.</summary>
	/// <param name="id">The account.</param>
	public string Password(ulong id) => _entries.Find(entry => entry.Id == id) is { Password.Length: > 0 } found && Decrypt(found.Password, PasswordMark) is { } password ? Encoding.UTF8.GetString(password) : "";

	/// <summary>The list server or game server an account belongs to.</summary>
	/// <param name="account">The account.</param>
	public ListServerPlace PlaceOf(SavedLogin account)
	{
		var name = account.Place.Split(" — ")[0];
		return Places.FirstOrDefault(place => account.Place.Equals(place.Address, StringComparison.OrdinalIgnoreCase) || account.Place.EndsWith(" — " + place.Address, StringComparison.OrdinalIgnoreCase))
			?? Places.FirstOrDefault(place => place.Name.Equals(name, StringComparison.OrdinalIgnoreCase))
			?? ListServerPlace.Parse(account.Place)
			?? ListServerPlace.Main;
	}

	/// <summary>Saves an account that signed in and returns its number. Throws <see cref="IOException"/> when that fails.</summary>
	/// <param name="id">The account that is changed; 0 to add one, or to change the one of the same name at the same place.</param>
	/// <param name="name">The account.</param>
	/// <param name="password">Its password; empty to save none.</param>
	/// <param name="place">The list server, or the game server when it is direct.</param>
	/// <param name="direct">Whether it connects to one game server without a list server.</param>
	public ulong Save(ulong id, string name, string password, ListServerPlace place, bool direct = false)
	{
		Change(() =>
		{
			var entry = _entries.Find(known => known.Id == id) ?? _entries.Find(known => known.Direct == direct && known.Name.Equals(name, StringComparison.OrdinalIgnoreCase) && PlaceOf(Public(known)) == place);
			if (entry is null)
				_entries.Add(entry = new Entry { Id = _entries.Count == 0 ? 1 : _entries.Max(known => known.Id) + 1 });
			(entry.Name, entry.Place, entry.Direct) = (name, place.Label, direct);
			entry.Password = password == "" ? [] : Encrypt(Encoding.UTF8.GetBytes(password), PasswordMark);
			_selected = id = entry.Id;
		});
		return id;
	}

	/// <summary>Makes an account the one that was used last. Throws <see cref="IOException"/> when that fails.</summary>
	/// <param name="id">The account.</param>
	public void Select(ulong id) => Change(() => _selected = id);

	/// <summary>Removes an account. Throws <see cref="IOException"/> when that fails.</summary>
	/// <param name="id">The account.</param>
	public void Remove(ulong id) => Change(() => _entries.RemoveAll(entry => entry.Id == id));

	/// <summary>Adds a list server, or replaces the one of an earlier name. Throws <see cref="IOException"/> when that fails.</summary>
	/// <param name="earlier">The name it had; empty for a new one.</param>
	/// <param name="place">The list server.</param>
	public void SavePlace(string earlier, ListServerPlace place) => ChangePlaces(() =>
	{
		if (place.Name.Trim() == "" || place.Host.Trim() == "" || (place.Name + place.Host).Any(char.IsControl))
			throw new IOException("A list server needs a name and a host.");
		if (ListServerPlace.IsRefused(place.Host))
			throw new IOException("This list server cannot be used with Forge.");
		if (Places.Any(known => known.Name.Equals(place.Name, StringComparison.OrdinalIgnoreCase) && !known.Name.Equals(earlier, StringComparison.OrdinalIgnoreCase)))
			throw new IOException($"There is already a list server named {place.Name}.");
		var index = _places.FindIndex(known => known.Name.Equals(earlier, StringComparison.OrdinalIgnoreCase));
		if (index >= 0)
			_places[index] = place;
		else
			_places.Add(place);
	});

	/// <summary>Removes a list server. Throws <see cref="IOException"/> when that fails.</summary>
	/// <param name="name">Its name.</param>
	public void RemovePlace(string name) => ChangePlaces(() => _places.RemoveAll(place => place.Name == name));

	/// <summary>Sets whether only the servers the account is staff on are listed, when Remote Control has its options here. Throws <see cref="IOException"/> when that fails.</summary>
	/// <param name="only">Whether only those are listed.</param>
	public void SetStaffOnly(bool only) => Guarded(() =>
	{
		if (!File.Exists(PathOf(OptionsFile)))
			return;
		SetOption("staffserversonly", only ? "true" : "false");
		StaffOnly = only;
	});

	private static SavedLogin Public(Entry entry) => new(entry.Id, entry.Name, entry.Place, entry.Direct, entry.Password.Length > 0);

	private string PathOf(string file) => Path.Combine(folder, file);

	private string[]? Lines(string file)
	{
		try
		{
			return File.Exists(PathOf(file)) ? File.ReadAllLines(PathOf(file)) : [];
		}
		catch (Exception failure) when (failure is IOException or UnauthorizedAccessException)
		{
			return null;
		}
	}

	private void Change(Action change)
	{
		Load();
		if (Problem != "")
			throw new IOException(Problem);
		Guarded(() =>
		{
			if (_key.Length == 0)
				Store("accounts.key", _key = RandomNumberGenerator.GetBytes(KeySize), false);
			change();
			Store("accounts.dat", Encrypt(Write(), FileMark), _found);
			Store("selected-account", Encoding.ASCII.GetBytes(Math.Max(0, _entries.FindIndex(entry => entry.Id == _selected)).ToString(CultureInfo.InvariantCulture) + "\n"));
		});
	}

	private void ChangePlaces(Action change)
	{
		Load();
		if (_placesLost)
			throw new IOException("The list servers could not be read, so they are left as they are.");
		change();
		Guarded(() => Store(PlacesFile, Encoding.UTF8.GetBytes(string.Concat(_places.Select(place => string.Create(CultureInfo.InvariantCulture, $"{place.Name}\t{place.Host}\t{place.Port}\n"))))));
	}

	private static void Guarded(Action write)
	{
		try
		{
			write();
		}
		catch (UnauthorizedAccessException failure)
		{
			throw new IOException(failure.Message, failure);
		}
	}

	private void Store(string file, byte[] content, bool replace = true)
	{
		Directory.CreateDirectory(folder);
		var temporary = PathOf(file) + ".tmp." + Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(8));
		try
		{
			var options = new FileStreamOptions { Mode = FileMode.CreateNew, Access = FileAccess.Write, Share = FileShare.None };
			if (!OperatingSystem.IsWindows())
				options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
			using (var stream = new FileStream(temporary, options))
			{
				stream.Write(content);
				stream.Flush(true);
			}
			File.Move(temporary, PathOf(file), replace);
		}
		finally
		{
			File.Delete(temporary);
		}
	}

	private byte[] Encrypt(byte[] plain, byte[] mark)
	{
		var result = new byte[mark.Length + NonceSize + TagSize + plain.Length];
		mark.CopyTo(result, 0);
		var nonce = result.AsSpan(mark.Length, NonceSize);
		RandomNumberGenerator.Fill(nonce);
		using var cipher = new AesGcm(_key, TagSize);
		cipher.Encrypt(nonce, plain, result.AsSpan(mark.Length + NonceSize + TagSize), result.AsSpan(mark.Length + NonceSize, TagSize));
		return result;
	}

	private byte[]? Decrypt(byte[] content, byte[] mark)
	{
		var start = mark.Length + NonceSize + TagSize;
		if (content.Length < start || !content.AsSpan(0, mark.Length).SequenceEqual(mark))
			return null;
		var plain = new byte[content.Length - start];
		try
		{
			using var cipher = new AesGcm(_key, TagSize);
			cipher.Decrypt(content.AsSpan(mark.Length, NonceSize), content.AsSpan(start), content.AsSpan(mark.Length + NonceSize, TagSize), plain);
			return plain;
		}
		catch (CryptographicException)
		{
			return null;
		}
	}

	private byte[] Write()
	{
		using var stream = new MemoryStream();
		using var writer = new BinaryWriter(stream);
		void Text(byte[] text)
		{
			writer.Write((uint)text.Length);
			writer.Write(text);
		}
		Text(Encoding.UTF8.GetBytes(Format));
		writer.Write(_entries.Exists(entry => entry.Id == _selected) ? _selected : _entries.Count > 0 ? _entries[0].Id : 0);
		writer.Write((uint)_entries.Count);
		foreach (var entry in _entries)
		{
			writer.Write(entry.Id);
			Text(Encoding.UTF8.GetBytes(entry.Name));
			Text(entry.Password);
			writer.Write(entry.Place == "" ? 0u : 1u);
			if (entry.Place != "")
				Text(Encoding.UTF8.GetBytes(entry.Place));
			writer.Write(entry.Direct ? 1u : 0u);
		}
		writer.Flush();
		return stream.ToArray();
	}

	private bool Read(byte[] content)
	{
		if (Decrypt(content, FileMark) is not { } plain)
			return false;
		var at = 0;
		uint Number()
		{
			at += 4;
			return BinaryPrimitives.ReadUInt32LittleEndian(plain.AsSpan(at - 4));
		}
		ulong Long()
		{
			at += 8;
			return BinaryPrimitives.ReadUInt64LittleEndian(plain.AsSpan(at - 8));
		}
		byte[] Bytes()
		{
			var length = checked((int)Number());
			at += length;
			return plain[(at - length)..at];
		}
		try
		{
			if (Encoding.UTF8.GetString(Bytes()) != Format)
				return false;
			_selected = Long();
			for (var left = Number(); left > 0; left--)
			{
				var entry = new Entry { Id = Long(), Name = Encoding.UTF8.GetString(Bytes()), Password = Bytes() };
				for (var places = Number(); places > 0; places--)
				{
					var place = Encoding.UTF8.GetString(Bytes());
					entry.Place = entry.Place == "" ? place : entry.Place;
				}
				entry.Direct = Number() != 0;
				_entries.Add(entry);
			}
			return at == plain.Length;
		}
		catch (Exception failure) when (failure is ArgumentException or OverflowException or IndexOutOfRangeException)
		{
			return false;
		}
	}

	private sealed class Entry
	{
		public ulong Id { get; init; }
		public string Name { get; set; } = "";
		public byte[] Password { get; set; } = [];
		public string Place { get; set; } = "";
		public bool Direct { get; set; }
	}
}
