namespace Alpaxis.Forge.Remote.Tools;

/// <summary>What agents may do on a server; the names are those of the option file.</summary>
internal sealed record McpToolOptions
{
	/// <summary>Whether the tools that only read are offered.</summary>
	public bool McpRead { get; init; } = true;

	/// <summary>Whether scripts and files may be written.</summary>
	public bool McpWrite { get; init; }

	/// <summary>Whether an agent may sign in and connect servers.</summary>
	public bool McpLogin { get; init; }

	/// <summary>Whether chat, messages and game actions may be sent.</summary>
	public bool McpServer { get; init; }

	/// <summary>Whether an agent may open editors.</summary>
	public bool McpWindows { get; init; }

	/// <summary>Whether accounts, bans and server settings may be changed.</summary>
	public bool McpAdmin { get; init; }

	/// <summary>Whether every group is allowed.</summary>
	public bool McpFullControl { get; init; }

	/// <summary>Whether each change is asked first.</summary>
	public bool McpApprove { get; init; } = true;

	/// <summary>Whether everything is allowed without a question.</summary>
	public bool McpBypass { get; init; }

	/// <summary>Whether each call is written to the log.</summary>
	public bool McpAudit { get; init; } = true;

	/// <summary>Whether weapons may always be written.</summary>
	public bool McpApproveWeapon { get; init; }

	/// <summary>Whether classes may always be written.</summary>
	public bool McpApproveClass { get; init; }

	/// <summary>Whether NPC scripts may always be written.</summary>
	public bool McpApproveNpc { get; init; }

	/// <summary>The local folders the tools may use, separated by semicolons; relative ones are inside the workspace.</summary>
	public string McpFileRoots { get; init; } = ".";

	/// <summary>The only server the tools may act on; empty for all.</summary>
	public string McpServerScope { get; init; } = "";

	/// <summary>More folders with documents for the reference tools.</summary>
	public string McpReferenceFolders { get; init; } = "";

	/// <summary>Where the script API is loaded from; empty for the default.</summary>
	public string AutocompleteSource { get; init; } = "";

	/// <summary>Reads the options.</summary>
	/// <param name="read">Gives the text of an option, null when it is not set.</param>
	public static McpToolOptions Read(Func<string, string?> read)
	{
		bool On(string name, bool other = false) => read(name)?.Trim().ToLowerInvariant() switch { null or "" => other, "true" or "1" or "yes" => true, _ => false };
		return new McpToolOptions
		{
			McpRead = On("mcpread", true),
			McpWrite = On("mcpwrite"),
			McpLogin = On("mcplogin"),
			McpServer = On("mcpserver"),
			McpWindows = On("mcpwindows"),
			McpAdmin = On("mcpadmin"),
			McpFullControl = On("mcpfullcontrol"),
			McpApprove = On("mcpapprove", true),
			McpBypass = On("mcpbypass"),
			McpAudit = On("mcpaudit", true),
			McpApproveWeapon = On("mcpapproveweapon"),
			McpApproveClass = On("mcpapproveclass"),
			McpApproveNpc = On("mcpapprovenpc"),
			McpFileRoots = read("mcpfileroots") ?? ".",
			McpServerScope = read("mcpserverscope") ?? "",
			McpReferenceFolders = read("mcpreferencefolders") ?? "",
			AutocompleteSource = read("autocompletesource") ?? "",
		};
	}
}
