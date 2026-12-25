using System.Threading;
using System.Threading.Tasks;

namespace Alpaxis.Forge.Storage;

/// <summary>Files on this computer, which can be moved, copied and deleted too.</summary>
public interface IOwnFiles : IForgeStorage
{
	/// <summary>Whether a file or folder goes to the recycle bin when it is deleted; network and removable drives of Windows have none.</summary>
	/// <param name="path">The file or folder.</param>
	/// <returns>False when it is gone at once.</returns>
	bool Recycles(string path);

	/// <summary>Moves or renames a file or folder; never replaces one that has the new name already.</summary>
	/// <param name="from">The file or folder.</param>
	/// <param name="to">Its new path.</param>
	/// <param name="cancel">Stops it.</param>
	Task MoveAsync(string from, string to, CancellationToken cancel = default);

	/// <summary>Copies a file, or a folder with all that is in it; never replaces one that has the new name already.</summary>
	/// <param name="from">The file or folder.</param>
	/// <param name="to">The path of the copy.</param>
	/// <param name="cancel">Stops it.</param>
	Task CopyAsync(string from, string to, CancellationToken cancel = default);

	/// <summary>Makes a folder; the name must be free.</summary>
	/// <param name="path">The folder.</param>
	/// <param name="cancel">Stops it.</param>
	Task MakeFolderAsync(string path, CancellationToken cancel = default);

	/// <summary>Deletes a file, or a folder with all that is in it.</summary>
	/// <param name="path">The file or folder.</param>
	/// <param name="cancel">Stops it.</param>
	Task DeleteAsync(string path, CancellationToken cancel = default);
}
