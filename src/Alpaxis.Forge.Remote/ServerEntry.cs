namespace Alpaxis.Forge.Remote;

/// <summary>A file or folder on a server.</summary>
/// <param name="Name">The name without its folder.</param>
/// <param name="IsFolder">Whether it is a folder.</param>
/// <param name="Size">The size of a file in bytes.</param>
public sealed record ServerEntry(string Name, bool IsFolder, long Size);
