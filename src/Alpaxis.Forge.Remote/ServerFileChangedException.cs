using System.IO;

namespace Alpaxis.Forge.Remote;

/// <summary>A file was not written because someone else changed or deleted it on the server after it was read here.</summary>
/// <param name="path">The file.</param>
/// <param name="deleted">Whether it is gone.</param>
/// <param name="certain">False when what it held when it was read is not known any more.</param>
public sealed class ServerFileChangedException(string path, bool deleted, bool certain = true) : IOException(path + Happened(deleted, certain))
{
	/// <summary>The file.</summary>
	public string Path { get; } = path;

	/// <summary>Whether the file is gone from the server.</summary>
	public bool Deleted { get; } = deleted;

	/// <summary>What happened to the file, to follow its name.</summary>
	public string What { get; } = Happened(deleted, certain);

	private static string Happened(bool deleted, bool certain) => (deleted ? " was deleted" : certain ? " was changed" : " may have changed") + " on the server since you opened it.";
}
