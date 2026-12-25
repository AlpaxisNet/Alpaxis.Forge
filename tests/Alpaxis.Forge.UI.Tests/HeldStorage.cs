using Alpaxis.Forge.Storage;

namespace Alpaxis.Forge.UI.Tests;

/// <summary>Files whose writing ends only when a test says so, as on a slow disk.</summary>
internal sealed class HeldStorage(IForgeStorage files) : IForgeStorage
{
	/// <summary>What a write waits for after the file is there; null for nothing.</summary>
	public TaskCompletionSource? Held { get; set; }

	/// <summary>The end of the names that cannot be written; null for none.</summary>
	public string? Refused { get; set; }

	/// <summary>How many files were written.</summary>
	public int Written { get; private set; }

	public async Task WriteAsync(string path, byte[] content, CancellationToken cancel = default)
	{
		if (Refused is { } end && path.EndsWith(end, StringComparison.Ordinal))
			throw new IOException(end + " is in use.");
		await files.WriteAsync(path, content, cancel);
		Written++;
		if (Held is { } held)
			await held.Task;
	}

	public Task<byte[]?> ReadAsync(string path, CancellationToken cancel = default) => files.ReadAsync(path, cancel);

	public Task<IReadOnlyList<string>> ListAsync(string folder, CancellationToken cancel = default) => files.ListAsync(folder, cancel);

	public Task<bool> IsFolderAsync(string path, CancellationToken cancel = default) => files.IsFolderAsync(path, cancel);

	public Task<bool> ExistsAsync(string path, CancellationToken cancel = default) => files.ExistsAsync(path, cancel);
}
