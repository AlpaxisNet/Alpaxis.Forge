using System;
using System.Linq;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Alpaxis.Forge.Formats;
using Alpaxis.Forge.Levels;
using Microsoft.Win32;

namespace Alpaxis.Forge.Desktop;

/// <summary>Makes Windows open levels, maps, animations, tilesets and update packages with this program.</summary>
[SupportedOSPlatform("windows")]
internal static class FileAssociations
{
	private const string Choices = @"Software\Microsoft\Windows\CurrentVersion\Explorer\FileExts\";
	private static readonly (string Extension, string Name)[] New = [(ApxFormat.Extension, "Alpaxis Level"), (FileTypes.Map, "Alpaxis Map"), (FileTypes.Animation, "Alpaxis Animation"), (AptFormat.Extension, "Alpaxis Tileset Definition"), (FileTypes.Package, "Alpaxis Update Package")];
	private static readonly (string Extension, string Name)[] Older = [(FileTypes.OldLevel, "Level"), (FileTypes.OldMap, "Map"), (FileTypes.OldAnimation, "Animation"), (".zelda", "Level (Zelda)"), (LegacyFormat.ClassicExtension, "Level")];

	/// <summary>Registers every file type and says what was done; an older type keeps a program the user picked for it in Windows.</summary>
	/// <param name="program">The full path of the program.</param>
	/// <param name="user">Where the settings of the user are.</param>
	public static string Register(string program, RegistryKey user)
	{
		foreach (var (extension, name) in New.Concat(Older))
		{
			var type = "AlpaxisForge" + extension;
			Write(user, @"Software\Classes\" + extension, "", type);
			Write(user, @"Software\Classes\" + extension + @"\OpenWithProgids", type, "");
			Write(user, @"Software\Classes\" + type, "", name);
			Write(user, @"Software\Classes\" + type + @"\DefaultIcon", "", "\"" + program + "\",0");
			Write(user, @"Software\Classes\" + type + @"\shell\open\command", "", "\"" + program + "\" \"%1\"");
		}
		foreach (var (extension, _) in New)
			if (Choice(user, extension) is not null)
				user.DeleteSubKey(Choices + extension + @"\UserChoice", false);
		SHChangeNotify(0x08000000, 0, IntPtr.Zero, IntPtr.Zero);
		var kept = Older.Take(3).Where(type => Choice(user, type.Extension) is { } choice && choice != "AlpaxisForge" + type.Extension).Select(type => type.Extension).ToList();
		return "Registered .apx, .apm, .apa, .apt, .apu and the older formats" + (kept.Count == 0 ? "" : ". The program chosen in Windows still opens " + string.Join(' ', kept));
	}

	private static string? Choice(RegistryKey user, string extension)
	{
		using var key = user.OpenSubKey(Choices + extension + @"\UserChoice");
		return key?.GetValue("ProgId") as string;
	}

	private static void Write(RegistryKey user, string path, string name, string value)
	{
		using var key = user.CreateSubKey(path);
		key.SetValue(name, value);
	}

	[DllImport("shell32.dll")]
	private static extern void SHChangeNotify(int change, uint flags, IntPtr first, IntPtr second);
}
