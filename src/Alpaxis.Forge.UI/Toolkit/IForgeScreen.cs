namespace Alpaxis.Forge.UI.Toolkit;

/// <summary>Whatever draws a frame: the editor as a whole, or a part of it.</summary>
public interface IForgeScreen
{
	/// <summary>Reads the input of the frame and draws it.</summary>
	void Draw(UiContext ui);
}
