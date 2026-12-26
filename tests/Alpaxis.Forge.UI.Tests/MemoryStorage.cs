using Alpaxis.Forge.Storage;

namespace Alpaxis.Forge.UI.Tests;

internal sealed class MemoryStorage : IForgeStorage
{
	private readonly FileSystemStorage _disk = new();
	public Dictionary<string, byte[]> Files { get; } = [];

	/// <summary>A real folder whose files are used too; empty for none.</summary>
	public string Real { get; set; } = "";
	private bool IsReal(string path) => Real != "" && Path.GetFullPath(path).StartsWith(Real, StringComparison.OrdinalIgnoreCase);
	public Task<byte[]?> ReadAsync(string path, CancellationToken cancel = default) => IsReal(path) ? _disk.ReadAsync(path, cancel) : Task.FromResult(Files.GetValueOrDefault(path));
	public Task WriteAsync(string path, byte[] content, CancellationToken cancel = default)
	{
		if (IsReal(path))
			return _disk.WriteAsync(path, content, cancel);
		Files[path] = content;
		return Task.CompletedTask;
	}
	public Task<IReadOnlyList<string>> ListAsync(string folder, CancellationToken cancel = default) => IsReal(folder) ? _disk.ListAsync(folder, cancel) : Task.FromResult<IReadOnlyList<string>>([.. Files.Keys.Where(file => file.StartsWith(folder.TrimEnd('/') + "/", StringComparison.Ordinal)).Select(file => file[(folder.TrimEnd('/').Length + 1)..].Split('/')[0]).Distinct()]);
	public Task<bool> IsFolderAsync(string path, CancellationToken cancel = default) => IsReal(path) ? _disk.IsFolderAsync(path, cancel) : Task.FromResult(Files.Keys.Any(file => file.StartsWith(path.TrimEnd('/') + "/", StringComparison.Ordinal)));
	public Task<bool> ExistsAsync(string path, CancellationToken cancel = default) => IsReal(path) ? _disk.ExistsAsync(path, cancel) : Task.FromResult(Files.ContainsKey(path));
}
