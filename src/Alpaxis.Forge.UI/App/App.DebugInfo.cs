using System;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;

namespace Alpaxis.Forge.UI.App;

public sealed partial class ForgeEditor
{
	[GeneratedRegex(@"^\[.+\]$", RegexOptions.Multiline)]
	private static partial Regex SectionHeader();

	private void OpenDebugInfo(ServerTab tab) => OpenText(tab.Connection, "debuginfo", "Debug Information - " + tab.Name, DebugInfo(tab), SectionHeader(), false);

	/// <summary>What helps to find a fault: the connection, this program and the system. It holds no password.</summary>
	private string DebugInfo(ServerTab tab)
	{
		var (server, session, text) = (tab.Connection, tab.Connection.Session, new StringBuilder());
		void Section(string name) => text.Append(text.Length > 0 ? "\n[" : "[").Append(name).Append("]\n");
		void Line(string name, FormattableString value) => text.Append(name).Append(" = ").Append(value.ToString(CultureInfo.InvariantCulture)).Append('\n');
		Section("Server");
		Line("Name", $"{tab.Name}");
		Line("Address", $"{tab.Info.Host}:{tab.Info.Port}");
		Line("List server", $"{(Logins?.Selected is { } account ? Logins.PlaceOf(account).Address : "unknown")}");
		Line("Connection", $"{StateOf(session.IsConnected, session.IsAuthenticated)}");
		Line("NPC server", $"{(session.HasNcServer ? StateOf(session.IsNcConnected, session.IsNcAuthenticated) : "none")} {session.NcServerAddress}");
		Line("Ban types", $"{(session.UseNewBanProtocol ? "new" : "classic")}");
		Section("Session");
		Line("Account", $"{server.Account}");
		Line("Nickname", $"{(Shared["nickname"] is { Length: > 0 } nickname ? nickname : server.Account)}");
		Line("Status", $"{PlayerStates[server.Status]}");
		Line("Connected for", $"{(DateTime.UtcNow - tab.Since).ToString("d'.'hh':'mm':'ss", CultureInfo.InvariantCulture)}");
		Line("Players", $"{server.Players.Count}");
		Line("Scripts", $"{session.Weapons.Count} weapons, {session.Classes.Count} classes, {session.Npcs.Count} NPCs");
		Line("Channels", $"{server.Channels.Count}");
		Section("Program");
		Line("Version", $"{AppVersion()}");
		Line(".NET", $"{Environment.Version}");
		Line("System", $"{RuntimeInformation.OSDescription} {RuntimeInformation.ProcessArchitecture}");
		Line("Window", $"{_winW} x {_winH}");
		Line("Open tabs", $"{Docs.Count}");
		Line("Open connections", $"{_servers.Count}");
		using var process = Process.GetCurrentProcess();
		Line("Memory", $"{process.WorkingSet64 / 1048576.0:0.0} MB, {GC.GetTotalMemory(false) / 1048576.0:0.0} MB of it objects");
		return text.ToString();
		static string StateOf(bool connected, bool signedIn) => !connected ? "closed" : signedIn ? "signed in" : "signing in";
	}
}
