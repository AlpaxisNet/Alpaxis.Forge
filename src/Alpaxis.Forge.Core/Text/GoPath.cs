using System.Collections.Generic;

namespace Alpaxis.Forge.Text;

/// <summary>Path joining with the cleaning rules of the original program; separators are forward slashes.</summary>
public static class GoPath
{
	/// <summary>Joins elements with slashes and cleans the result; empty elements are ignored and an empty result is ".".</summary>
	public static string Join(params string[] elements)
	{
		var parts = new List<string>();
		foreach (var element in elements)
			if (element != "")
				parts.Add(element);
		return parts.Count == 0 ? "" : Clean(string.Join('/', parts));
	}

	/// <summary>Returns the shortest equivalent path: repeated slashes, "." and "name/.." are removed.</summary>
	public static string Clean(string path)
	{
		if (path == "")
			return ".";
		var rooted = path[0] == '/';
		var output = new List<string>();
		foreach (var element in path.Split('/'))
		{
			if (element is "" or ".")
				continue;
			if (element == "..")
			{
				if (output.Count > 0 && output[^1] != "..")
					output.RemoveAt(output.Count - 1);
				else if (!rooted)
					output.Add("..");
				continue;
			}
			output.Add(element);
		}
		var joined = string.Join('/', output);
		if (rooted)
			return "/" + joined;
		return joined == "" ? "." : joined;
	}
}
