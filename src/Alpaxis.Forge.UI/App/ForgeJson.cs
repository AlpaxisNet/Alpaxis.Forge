using System.Collections.Generic;
using System.Text.Json.Serialization;

namespace Alpaxis.Forge.UI.App;

/// <summary>The JSON shapes the editor stores, described at build time so that nothing needs reflection.</summary>
[JsonSerializable(typeof(Dictionary<string, byte[]>))]
internal sealed partial class ForgeJson : JsonSerializerContext
{
}
