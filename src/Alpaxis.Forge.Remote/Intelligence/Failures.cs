using System.Diagnostics;

namespace Alpaxis.Forge.Remote.Intelligence;

/// <summary>Keeps a failure of the script help from reaching the editor.</summary>
internal static class Failures
{
	/// <summary>Runs an action; an exception is written to the trace.</summary>
	public static void Contain(Action action, string what)
	{
		try
		{
			action();
		}
		catch (Exception exception)
		{
			Report("Failed: " + what + ".", exception);
		}
	}

	/// <summary>Writes a failure to the trace.</summary>
	public static void Report(string text, Exception exception) => Trace.TraceWarning(text + " " + exception);
}
