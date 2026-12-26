using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Alpaxis.Forge.Geometry;
using Alpaxis.Forge.UI.Toolkit;

namespace Alpaxis.Forge.UI.App;

/// <summary>What the editor needs from the program that hosts it: the window and the platform.</summary>
public interface IForgeHost
{
	/// <summary>Whether the host has a window of its own with a title bar the editor draws.</summary>
	bool DrawsTitleBar { get; }

	/// <summary>The folder settings and the session are kept in; empty when there is none.</summary>
	string SettingsFolder { get; }

	/// <summary>Whether the program can look for a newer version of itself.</summary>
	bool CanCheckForUpdates { get; }

	/// <summary>Reads a stored value of the program's own, such as a list of tilesets; null when there is none.</summary>
	byte[]? ReadStore(string name);

	/// <summary>Stores a value; false when it could not be kept.</summary>
	bool WriteStore(string name, byte[]? content);

	/// <summary>The folder the program works in when the user has chosen none.</summary>
	string CurrentFolder { get; }

	/// <summary>Lets the user pick a file with one of the extensions; null when they cancel.</summary>
	Task<PickedFile?> PickFileAsync(params string[] extensions);

	/// <summary>Lets the user pick any files; none when they cancel.</summary>
	Task<IReadOnlyList<PickedFile>> PickFilesAsync();

	/// <summary>Lets the user choose where to save a file and writes it; null when they cancel.</summary>
	Task<PickedFile?> SaveFileAsync(string suggestedName, byte[] content) => SaveFileAsync(suggestedName, _ => Task.FromResult<byte[]?>(content));

	/// <summary>Lets the user choose where to save a file whose content depends on the chosen name; null when they cancel.</summary>
	/// <param name="suggestedName">The name the choice begins with.</param>
	/// <param name="content">Makes the content for the chosen name; null leaves the file as it is.</param>
	Task<PickedFile?> SaveFileAsync(string suggestedName, Func<string, Task<byte[]?>> content);

	/// <summary>Whether the user can choose a folder files are written to; where they cannot, generated worlds are saved as one archive.</summary>
	bool CanChooseFolder { get; }

	/// <summary>Lets the user choose a folder; null when they cancel.</summary>
	/// <param name="report">Told how far a host is that has to copy the folder first.</param>
	Task<string?> PickFolderAsync(Action<string>? report = null);

	/// <summary>Shows a folder in the file manager of the system.</summary>
	/// <param name="path">The folder.</param>
	void OpenFolder(string path);

	/// <summary>Opens a file in another program. A failure is thrown.</summary>
	/// <param name="path">The file.</param>
	/// <param name="command">The program and its arguments; empty for the program the system has for such files.</param>
	Task OpenFileAsync(string path, IReadOnlyList<string> command);

	/// <summary>Shows a web page in a browser. A failure is thrown.</summary>
	/// <param name="address">The address of the page.</param>
	/// <param name="browsers">The browsers to try first.</param>
	Task OpenLinkAsync(Uri address, IReadOnlyList<string> browsers);

	/// <summary>Whether a key can show and hide the window while another program is in front.</summary>
	bool HasGlobalHotkey { get; }

	/// <summary>Takes the keys that show and hide the window, and gives back those of before.</summary>
	/// <param name="keys">The keys, such as <c>Ctrl+Alt+R</c>, or an empty text for none.</param>
	/// <returns>Why they can not be used, or an empty text.</returns>
	Task<string> UseGlobalHotkeyAsync(string keys);

	/// <summary>Shows an icon beside the clock of the system or changes what it shows, where the system has a place for it.</summary>
	/// <param name="content">What it shows; null takes it away.</param>
	void ShowTray(TrayContent? content);

	/// <summary>Whether the program can go on with only the icon beside the clock.</summary>
	bool HasTray => false;

	/// <summary>Takes all windows off the screen; the icon beside the clock brings them back.</summary>
	/// <param name="icon">Whether the icon was used, so that it is known to be there.</param>
	void HideToTray(bool icon = false)
	{
	}

	/// <summary>Brings the window to the front.</summary>
	void ShowWindow();

	/// <summary>Looks for a newer version of the program; null when there is none. A failure is thrown.</summary>
	Task<UpdateOffer?> CheckForUpdateAsync();

	/// <summary>Downloads and installs the newer version found by the last check. A failure is thrown.</summary>
	Task InstallUpdateAsync();

	/// <summary>Makes the system open the level and animation file types with this program; returns what was registered. A failure is thrown.</summary>
	Task<string> RegisterFileAssociationsAsync();

	/// <summary>Names the window.</summary>
	void SetTitle(string title);

	/// <summary>Minimizes the window.</summary>
	void Minimize();

	/// <summary>Maximizes the window, or restores it when it is maximized.</summary>
	void ToggleMaximize();

	/// <summary>Closes the window.</summary>
	void Close();

	/// <summary>Asks for another frame, from any thread.</summary>
	void RequestFrame();

	/// <summary>Whether the window can be resized by dragging its edges inside the editor.</summary>
	bool CanResize { get; }

	/// <summary>Moves and sizes the window at once, in device pixels of the screen.</summary>
	void PlaceWindow(RectI place);

	/// <summary>Where the pointer is on the screen when it is at a place of the window.</summary>
	PointI PointerOnScreen(PointI local) => Place + local;

	/// <summary>Makes the window small, or gives it back the size it had before.</summary>
	/// <param name="small">Whether it becomes small.</param>
	/// <param name="width">The width of the small window in device pixels, or 0 for the usual one.</param>
	/// <param name="height">The height of the small window in device pixels, or 0 for the usual one.</param>
	void FitWindow(bool small, int width, int height);

	/// <summary>Starts moving the window with the pointer.</summary>
	void BeginMove();

	/// <summary>Whether the host can open more windows.</summary>
	bool CanOpenWindows => false;

	/// <summary>Where the content of the main window begins on the screen, in device pixels.</summary>
	PointI Place => default;

	/// <summary>Opens another window.</summary>
	IForgeWindow OpenWindow(WindowContent content) => throw new NotSupportedException("this host has one window");

	/// <summary>Shows a picture above all windows that the pointer goes through, such as a tab that is dragged; null takes it away.</summary>
	/// <param name="screen">What it draws.</param>
	/// <param name="place">Where it is on the screen, in device pixels.</param>
	/// <param name="size">Its size in device pixels.</param>
	void ShowDragged(IForgeScreen? screen, PointI place, PointI size)
	{
	}

	/// <summary>Plays a WAV sound without waiting for it; a host that cannot play sound ignores it.</summary>
	/// <param name="wav">The file.</param>
	/// <param name="rate">The playback rate; hosts that cannot change it ignore it.</param>
	void PlaySound(byte[] wav, double rate);

	/// <summary>Downloads a text from a web address, at most 32 MB; throws <see cref="InvalidOperationException"/> with a message for the user when the address cannot be reached or does not answer with success.</summary>
	Task<byte[]> FetchAsync(string url);

	/// <summary>Encodes pictures as a video with an external encoder program; throws <see cref="InvalidOperationException"/> with a message for the user when none is available or it fails.</summary>
	/// <param name="format">The container: "mp4" or "webm".</param>
	/// <param name="frames">The pictures as PNG files, one per tick.</param>
	/// <param name="frameRate">The ticks per second.</param>
	/// <param name="sounds">Sounds to mix in.</param>
	Task<byte[]> EncodeVideoAsync(string format, IReadOnlyList<byte[]> frames, int frameRate, IReadOnlyList<VideoSound> sounds);
}

/// <summary>A sound that starts at a time of a video.</summary>
/// <param name="Data">The sound file.</param>
/// <param name="Extension">The extension of the file, with the dot.</param>
/// <param name="StartMilliseconds">When it starts.</param>
public sealed record VideoSound(byte[] Data, string Extension, int StartMilliseconds);

/// <summary>A file the user chose.</summary>
/// <param name="Name">The file name.</param>
/// <param name="Path">The full path, or empty where the platform gives none.</param>
/// <param name="Content">What the file holds.</param>
public sealed record PickedFile(string Name, string Path, byte[] Content);

/// <summary>A newer version of the program.</summary>
/// <param name="Version">The version.</param>
/// <param name="Notes">What changed in it; empty when the notes are not known.</param>
public sealed record UpdateOffer(string Version, IReadOnlyList<string> Notes);
