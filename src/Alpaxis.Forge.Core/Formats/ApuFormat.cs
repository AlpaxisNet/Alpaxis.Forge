using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Alpaxis.Forge.Levels;
using Alpaxis.Forge.Text;

namespace Alpaxis.Forge.Formats;

/// <summary>Reads and writes update packages (.apu) and reads the older ones (.gupd).</summary>
public static class ApuFormat
{
	private const string OldHeader = "GRPKG001";

	/// <summary>The characters of the bytes 0x80 to 0x9f in older files.</summary>
	private const string OldCharacters = "\u20ac\u0081\u201a\u0192\u201e\u2026\u2020\u2021\u02c6\u2030\u0160\u2039\u0152\u008d\u017d\u008f\u0090\u2018\u2019\u201c\u201d\u2022\u2013\u2014\u02dc\u2122\u0161\u203a\u0153\u009d\u017e\u0178";

	/// <summary>Reads a file.</summary>
	/// <param name="data">Its bytes.</param>
	/// <returns>The package.</returns>
	public static UpdatePackage Read(ReadOnlySpan<byte> data)
	{
		var package = new UpdatePackage();
		var (files, includes, accounts, flags, others) = (new List<PackageFile>(), new List<string>(), new List<string>(), new List<(string, string)>(), new List<ApxElement>());
		foreach (var element in ApxText.Read(data, ApxText.PackageHeader))
			switch (element.Name)
			{
				case "package":
					package = package with
					{
						Name = element.Value(0), Version = element.Number("version"), Mode = element.Text("mode", UpdatePackage.Optional), Platform = element.Text("platform", UpdatePackage.AnyPlatform),
						ByContents = element.Text("check") == "contents",
					};
					break;
				case "description":
					package = package with { Description = string.Join('\n', element.Block ?? []) };
					break;
				case "files":
					var folder = element.Value(0).TrimEnd('/');
					files.AddRange((element.Block ?? []).Where(line => !string.IsNullOrWhiteSpace(line)).Select(line => new PackageFile(folder, line.Trim(), element.Text("encrypt") == "no", null, element.Text("license"))));
					break;
				case "program":
					files.Add(PackageFile.At(element.Value(0), false, element.Text("signature")));
					break;
				case "include":
					includes.Add(element.Value(0));
					break;
				case "accounts":
					accounts.AddRange(element.Values);
					break;
				case "flag":
					flags.Add((element.Value(0), element.Value(1)));
					break;
				default:
					others.Add(element);
					break;
			}
		return package with { Files = files, Includes = includes, Accounts = accounts, Flags = flags, Others = others };
	}

	/// <summary>Writes a file.</summary>
	/// <param name="package">The package.</param>
	/// <returns>Its bytes.</returns>
	public static byte[] Write(UpdatePackage package)
	{
		var text = ApxText.Begin(ApxText.PackageHeader);
		text.Append("package").Value(package.Name).Named("version", package.Version, 0.0).Named("mode", package.Mode, UpdatePackage.Optional).Named("platform", package.Platform, UpdatePackage.AnyPlatform)
			.Named("check", package.ByContents ? "contents" : "times", "times").Append('\n');
		if (package.Description != "")
			text.Append("description").Block(ApxText.Lines(package.Description));
		if (package.Accounts.Count > 0)
			package.Accounts.Aggregate(text.Append("accounts"), (line, account) => line.Value(account)).Append('\n');
		foreach (var (key, value) in package.Flags)
			text.Append("flag").Value(key).Value(value).Append('\n');
		foreach (var include in package.Includes)
			text.Append("include").Value(include).Append('\n');
		foreach (var element in package.Others)
			text.Element(element);
		for (var index = 0; index < package.Files.Count;)
		{
			var first = package.Files[index];
			if (first.Signature is { } signature)
			{
				text.Append("program");
				(first.Name == "" ? text : text.Value(first.Path)).Named("signature", signature, "").Append('\n');
				index++;
				continue;
			}
			var block = package.Files.Skip(index).TakeWhile(file => file.Signature is null && file.Folder == first.Folder && file.Readable == first.Readable && file.License == first.License).Select(file => file.Name).ToList();
			text.Append("files");
			(first.Folder == "" ? text : text.Value(first.Folder)).Named("encrypt", first.Readable ? "no" : "yes", "yes").Named("license", first.License, "").Block(block);
			index += block.Count;
		}
		return ByteText.Encode(text.ToString());
	}

	/// <summary>Reads an older package as the client does; one that cannot be written in this format is refused.</summary>
	/// <param name="data">Its bytes.</param>
	/// <returns>The package.</returns>
	public static UpdatePackage ReadOld(ReadOnlySpan<byte> data)
	{
		var lines = OldText(data).TrimStart('\ufeff').Split('\n').Select(line => line.TrimEnd('\r')).ToList();
		if (lines[0].Trim() != OldHeader)
			throw new LevelFormatException("the file does not begin with " + OldHeader);
		var package = new UpdatePackage();
		var (files, includes, accounts, flags) = (new List<PackageFile>(), new List<string>(), new List<string>(), new List<(string, string)>());
		var (program, readable, signature) = (false, false, "");
		for (var index = 1; index < lines.Count; index++)
		{
			var line = lines[index];
			var cut = line.IndexOf(' ', StringComparison.Ordinal);
			var value = cut < 0 ? "" : line[(cut + 1)..].Trim();
			switch (cut < 0 ? line : line[..cut])
			{
				case "NAME" when cut > 0:
					package = package with { Name = value };
					break;
				case "VERSION" when cut > 0:
					package = package with { Version = GoNumber.ParseFloat(value) };
					break;
				case "MODE" when value != "":
					package = package with { Mode = value };
					break;
				case "PLATFORM" when value != "":
					if (value != package.Platform && files.Count + includes.Count > 0)
						throw new InvalidOperationException("its PLATFORM changes after some of its files; make one package for each platform");
					package = package with { Platform = value };
					break;
				case "ACCOUNTS" when cut > 0:
					accounts = [.. value.Split(',').Select(account => account.Trim().Trim('"')).Where(account => account != "")];
					break;
				case "FLAG" when value != "":
					var equals = value.IndexOf('=', StringComparison.Ordinal);
					flags.Add(equals < 0 ? (value, "") : (value[..equals].Trim(), value[(equals + 1)..]));
					break;
				case "SUBPACKAGE" when value != "":
					includes.Add(GoPath.Base(value.Replace('\\', '/')).ToLowerInvariant());
					break;
				case "FILE" when value != "":
					files.Add(PackageFile.At(value));
					break;
				case "SIGNATURE" when cut > 0:
					signature = value;
					break;
				case "DESCRIPTION" when cut < 0:
					var end = lines.IndexOf("DESCRIPTIONEND", index);
					end = end < 0 ? lines.Count : end;
					(package, index) = (package with { Description = string.Join('\n', lines.GetRange(index + 1, end - index - 1)) }, end);
					break;
				case "USECHECKSUM" when cut < 0:
					package = package with { ByContents = true };
					break;
				case "ISMAINEXECUTABLE" when cut < 0:
					program = true;
					break;
				case "NOENCRYPT" when cut < 0:
					readable = true;
					break;
			}
		}
		if (program && files.Count == 0)
			files.Add(new PackageFile("", "", false, signature));
		else if (program)
		{
			var at = Math.Max(0, files.FindIndex(file => GoPath.Ext(file.Name).ToLowerInvariant() is ".exe" or ".lexe"));
			files[at] = files[at] with { Signature = signature };
		}
		return package with { Files = [.. files.Select(file => file with { Readable = readable && file.Signature is null })], Includes = includes, Accounts = accounts, Flags = flags };
	}

	/// <summary>Writes a package and makes sure that reading it gives the same package again.</summary>
	/// <param name="package">The package.</param>
	/// <returns>The bytes of the file.</returns>
	public static byte[] WriteChecked(UpdatePackage package)
	{
		var data = Write(package);
		var copy = Read(data);
		return copy.Files.SequenceEqual(package.Files) && copy.Includes.SequenceEqual(package.Includes) && copy.Accounts.SequenceEqual(package.Accounts) && copy.Flags.SequenceEqual(package.Flags) && Write(copy).AsSpan().SequenceEqual(data)
			? data : throw new InvalidOperationException("the new file would not hold everything");
	}

	/// <summary>Older files that are not UTF-8 have the characters of Windows-1252.</summary>
	private static string OldText(ReadOnlySpan<byte> data)
	{
		var text = new StringBuilder(ByteText.Decode(data));
		for (var index = 0; index < text.Length; index++)
			if (text[index] is >= '\udc80' and <= '\udcff' && (index == 0 || !char.IsHighSurrogate(text[index - 1])))
				text[index] = (char)(text[index] - '\udc00') is var letter && letter < '\u00a0' ? OldCharacters[letter - '\u0080'] : letter;
		return text.ToString();
	}
}
