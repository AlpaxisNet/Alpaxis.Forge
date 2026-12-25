using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace Alpaxis.Forge.Storage;

/// <summary>A storage with files on another computer, where many are read faster together than one after the other.</summary>
public interface IFarFiles : IForgeStorage
{
	/// <summary>Whether a path is on another computer.</summary>
	/// <param name="path">The path.</param>
	bool IsFar(string path);

	/// <summary>Reads files of a folder. One that is not there is looked for in the other folders below the same top folder; what is nowhere is left out.</summary>
	/// <param name="folder">The folder.</param>
	/// <param name="names">The names of the files.</param>
	/// <param name="read">Gets how many were read so far.</param>
	/// <param name="cancel">Ends the wait.</param>
	Task<IReadOnlyList<FoundFile>> ReadManyAsync(string folder, IReadOnlyCollection<string> names, IProgress<int>? read = null, CancellationToken cancel = default);
}

/// <summary>A file that was found and read.</summary>
/// <param name="Path">Where it is.</param>
/// <param name="Content">Its bytes.</param>
public sealed record FoundFile(string Path, byte[] Content);
