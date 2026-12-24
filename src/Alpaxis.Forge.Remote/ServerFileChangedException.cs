using System.IO;

namespace Alpaxis.Forge.Remote;

/// <summary>A file was not written because someone else changed or deleted it on the server after it was read here.</summary>
/// <param name="path">The file.</param>
/// <param name="deleted">Whether it is gone.</param>
public sealed class ServerFileChangedException(string path, bool deleted) : IOException($"{path} was {(deleted ? "deleted" : "changed")} on the server after you opened it.")
{
	/// <summary>The file.</summary>
	public string Path { get; } = path;

	/// <summary>Whether the file is gone from the server.</summary>
	public bool Deleted { get; } = deleted;
}
