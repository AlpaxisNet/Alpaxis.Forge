using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Alpaxis.Forge.Storage;

namespace Alpaxis.Forge.Remote;

/// <summary>The user's own files and, under <see cref="ServerPath"/> paths, those of the connected server.</summary>
/// <param name="local">The user's own files.</param>
/// <param name="servers">Finds the files of a connected server by its name; null when it is not connected.</param>
public sealed class RoutedStorage(IForgeStorage local, Func<string, IForgeStorage?> servers) : IFarFiles
{
	/// <inheritdoc/>
	public Task<byte[]?> ReadAsync(string path, CancellationToken cancel = default) => On(path, (storage, file) => storage.ReadAsync(file, cancel));

	/// <inheritdoc/>
	public Task WriteAsync(string path, byte[] content, CancellationToken cancel = default) => On(path, (storage, file) => storage.WriteAsync(file, content, cancel));

	/// <inheritdoc/>
	public Task<IReadOnlyList<string>> ListAsync(string folder, CancellationToken cancel = default) => On(folder, (storage, file) => storage.ListAsync(file, cancel));

	/// <inheritdoc/>
	public Task<bool> IsFolderAsync(string path, CancellationToken cancel = default) => On(path, (storage, file) => storage.IsFolderAsync(file, cancel));

	/// <inheritdoc/>
	public Task<bool> ExistsAsync(string path, CancellationToken cancel = default) => On(path, (storage, file) => storage.ExistsAsync(file, cancel));

	/// <inheritdoc/>
	public bool IsFar(string path) => ServerPath.TryParse(path, out var server, out _) && servers(server) is IFarFiles;

	/// <inheritdoc/>
	public async Task<IReadOnlyList<FoundFile>> ReadManyAsync(string folder, IReadOnlyCollection<string> names, IProgress<int>? read = null, CancellationToken cancel = default) =>
		ServerPath.TryParse(folder, out var server, out _)
			? [.. (await On(folder, (storage, file) => ((IFarFiles)storage).ReadManyAsync(file, names, read, cancel)).ConfigureAwait(false)).Select(found => found with { Path = ServerPath.Of(server, found.Path) })]
			: throw new IOException(folder + " is not on a server.");

	private T On<T>(string path, Func<IForgeStorage, string, T> run) => !ServerPath.TryParse(path, out var server, out var file)
		? run(local, path)
		: run(servers(server) ?? throw new IOException($"{file} is on {server}, which is not connected."), file);
}
