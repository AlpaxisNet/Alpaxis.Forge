namespace Alpaxis.Forge.Storage;

public sealed class FolderStorage(string root) : IForgeStorage
{
	private string Resolve(string path)
	{
		var full = Path.GetFullPath(Path.Combine(root, path.TrimStart('/', '\\')));
		var start = Path.GetFullPath(root);
		if (!full.StartsWith(start, StringComparison.Ordinal))
			throw new UnauthorizedAccessException(path);
		return full;
	}

	public async Task<byte[]?> ReadAsync(string path, CancellationToken cancel = default) => File.Exists(Resolve(path)) ? await File.ReadAllBytesAsync(Resolve(path), cancel) : null;

	public async Task WriteAsync(string path, byte[] data, CancellationToken cancel = default)
	{
		Directory.CreateDirectory(Path.GetDirectoryName(Resolve(path))!);
		await File.WriteAllBytesAsync(Resolve(path), data, cancel);
	}

	public Task<IReadOnlyList<string>> ListAsync(string folder, CancellationToken cancel = default) => Task.FromResult<IReadOnlyList<string>>(Directory.Exists(Resolve(folder)) ? Directory.GetFileSystemEntries(Resolve(folder)).Select(Path.GetFileName).OfType<string>().Order().ToList() : []);

	public Task<bool> ExistsAsync(string path, CancellationToken cancel = default) => Task.FromResult(File.Exists(Resolve(path)) || Directory.Exists(Resolve(path)));
}
