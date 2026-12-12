namespace Alpaxis.Forge.Storage;

public interface IForgeStorage
{
	Task<byte[]?> ReadAsync(string path, CancellationToken cancel = default);

	Task WriteAsync(string path, byte[] data, CancellationToken cancel = default);

	Task<IReadOnlyList<string>> ListAsync(string folder, CancellationToken cancel = default);

	Task<bool> ExistsAsync(string path, CancellationToken cancel = default);
}
