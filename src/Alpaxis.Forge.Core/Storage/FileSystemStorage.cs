using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace Alpaxis.Forge.Storage;

/// <summary>Storage over the whole local file system: paths are absolute.</summary>
/// <param name="recycle">Puts a file or folder into the recycle bin; without it deleted files are gone.</param>
public sealed class FileSystemStorage(Action<string>? recycle = null) : IOwnFiles
{
	/// <inheritdoc/>
	public bool Recycles(string path) => recycle is not null && (!OperatingSystem.IsWindows() || (Path.GetPathRoot(Path.GetFullPath(path)) is { Length: > 0 } root && !root.StartsWith(@"\\", StringComparison.Ordinal) && new DriveInfo(root).DriveType == DriveType.Fixed));

	/// <inheritdoc/>
	/// <remarks>Other programs can replace or delete the file meanwhile.</remarks>
	public async Task<byte[]?> ReadAsync(string path, CancellationToken cancel = default)
	{
		if (!File.Exists(path))
			return null;
		var stream = new FileStream(path, new FileStreamOptions { Share = FileShare.Read | FileShare.Delete, Options = FileOptions.Asynchronous | FileOptions.SequentialScan });
		await using (stream.ConfigureAwait(false))
		{
			var content = new byte[stream.Length];
			await stream.ReadExactlyAsync(content, cancel).ConfigureAwait(false);
			return content;
		}
	}

	/// <inheritdoc/>
	public async Task WriteAsync(string path, byte[] content, CancellationToken cancel = default)
	{
		var folder = Path.GetDirectoryName(path);
		if (!string.IsNullOrEmpty(folder))
			Directory.CreateDirectory(folder);
		await File.WriteAllBytesAsync(path, content, cancel).ConfigureAwait(false);
	}

	/// <inheritdoc/>
	public Task<IReadOnlyList<string>> ListAsync(string folder, CancellationToken cancel = default) => Task.FromResult<IReadOnlyList<string>>(Directory.Exists(folder) ? Directory.GetFileSystemEntries(folder).Select(Path.GetFileName).OfType<string>().Order(StringComparer.Ordinal).ToList() : []);

	/// <inheritdoc/>
	public Task<bool> IsFolderAsync(string path, CancellationToken cancel = default) => Task.FromResult(Directory.Exists(path));

	/// <inheritdoc/>
	public Task<bool> ExistsAsync(string path, CancellationToken cancel = default) => Task.FromResult(File.Exists(path) || Directory.Exists(path));

	/// <inheritdoc/>
	public Task MoveAsync(string from, string to, CancellationToken cancel = default) => Task.Run(() =>
	{
		if (!Path.GetFullPath(from).Equals(Path.GetFullPath(to), StringComparison.OrdinalIgnoreCase))
			RequireFree(to);
		if (Directory.Exists(from))
			Directory.Move(from, to);
		else
			File.Move(from, to);
	}, cancel);

	/// <inheritdoc/>
	public Task CopyAsync(string from, string to, CancellationToken cancel = default) => Task.Run(() =>
	{
		RequireFree(to);
		if (!Directory.Exists(from))
		{
			File.Copy(from, to);
			return;
		}
		var (folders, files) = (Directory.GetDirectories(from, "*", SearchOption.AllDirectories), Directory.GetFiles(from, "*", SearchOption.AllDirectories));
		Directory.CreateDirectory(to);
		foreach (var folder in folders)
			Directory.CreateDirectory(Path.Combine(to, Path.GetRelativePath(from, folder)));
		foreach (var file in files)
		{
			cancel.ThrowIfCancellationRequested();
			File.Copy(file, Path.Combine(to, Path.GetRelativePath(from, file)));
		}
	}, cancel);

	/// <inheritdoc/>
	public Task MakeFolderAsync(string path, CancellationToken cancel = default) => Task.Run(() =>
	{
		RequireFree(path);
		Directory.CreateDirectory(path);
	}, cancel);

	/// <inheritdoc/>
	public Task DeleteAsync(string path, CancellationToken cancel = default) => Task.Run(() =>
	{
		var folder = Directory.Exists(path);
		if (!folder && !File.Exists(path))
			throw new FileNotFoundException(Path.GetFileName(path) + " does not exist any more.");
		if (recycle is not null)
			recycle(Path.GetFullPath(path));
		else if (folder)
			Directory.Delete(path, true);
		else
			File.Delete(path);
	}, cancel);

	private static void RequireFree(string path)
	{
		if (File.Exists(path) || Directory.Exists(path))
			throw new IOException(Path.GetFileName(path) + " exists already.");
	}
}
