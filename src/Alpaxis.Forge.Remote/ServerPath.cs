using System;

namespace Alpaxis.Forge.Remote;

/// <summary>Paths that name a file on a server, written <c>server:/Name/levels/start.nw</c>.</summary>
public static class ServerPath
{
	private const string Scheme = "server:/";

	/// <summary>The path of a file on a server.</summary>
	/// <param name="server">The server's name.</param>
	/// <param name="file">The file as the server names it.</param>
	public static string Of(string server, string file) => Scheme + server.Replace('/', '-') + "/" + file.TrimStart('/');

	/// <summary>Whether a path names a file on a server.</summary>
	/// <param name="path">The path.</param>
	public static bool IsServer(string path) => path.StartsWith(Scheme, StringComparison.Ordinal);

	/// <summary>Takes a path apart; false when it does not name a file on a server.</summary>
	/// <param name="path">The path.</param>
	/// <param name="server">The server's name.</param>
	/// <param name="file">The file as the server names it.</param>
	public static bool TryParse(string path, out string server, out string file)
	{
		server = file = "";
		if (!IsServer(path))
			return false;
		var rest = path[Scheme.Length..].TrimStart('/');
		var cut = rest.IndexOf('/', StringComparison.Ordinal);
		server = cut < 0 ? rest : rest[..cut];
		file = cut < 0 ? "" : rest[(cut + 1)..];
		return true;
	}
}
