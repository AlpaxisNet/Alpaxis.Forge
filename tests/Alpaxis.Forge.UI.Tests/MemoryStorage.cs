using Alpaxis.Forge.Storage;

namespace Alpaxis.Forge.UI.Tests;

internal sealed class MemoryStorage : IForgeStorage
{
	public Dictionary<string, byte[]> Files { get; } = [];
	public Task<byte[]?> ReadAsync(string path, CancellationToken cancel = default) => Task.FromResult(Files.GetValueOrDefault(path));
	public Task WriteAsync(string path, byte[] content, CancellationToken cancel = default)
	{
		Files[path] = content;
		return Task.CompletedTask;
	}
	public Task<IReadOnlyList<string>> ListAsync(string folder, CancellationToken cancel = default) => Task.FromResult<IReadOnlyList<string>>([.. Files.Keys.Where(file => file.StartsWith(folder.TrimEnd('/') + "/", StringComparison.Ordinal)).Select(file => file[(folder.TrimEnd('/').Length + 1)..].Split('/')[0]).Distinct()]);
	public Task<bool> IsFolderAsync(string path, CancellationToken cancel = default) => Task.FromResult(Files.Keys.Any(file => file.StartsWith(path.TrimEnd('/') + "/", StringComparison.Ordinal)));
	public Task<bool> ExistsAsync(string path, CancellationToken cancel = default) => Task.FromResult(Files.ContainsKey(path));
}
