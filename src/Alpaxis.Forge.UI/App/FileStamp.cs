using System;

namespace Alpaxis.Forge.UI.App;

/// <summary>What tells whether a file was changed; the default stands for a file that is not there.</summary>
/// <param name="Written">When it was written last.</param>
/// <param name="Length">Its size in bytes.</param>
internal readonly record struct FileStamp(DateTime Written, long Length);
