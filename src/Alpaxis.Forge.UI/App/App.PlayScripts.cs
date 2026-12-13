using System;
using System.Collections.Generic;
using System.Linq;
using Alpaxis.Forge.Editing;
using Alpaxis.Forge.Engine.Level;
using Alpaxis.Forge.Geometry;
using Alpaxis.Forge.Levels;
using LevelObject = Alpaxis.Forge.Levels.LevelObject;

namespace Alpaxis.Forge.UI.App;

public sealed partial class ForgeEditor
{
	private OfflineScripts? _scripts;
	private OnlineWorld? _scriptWorld;
	private int _scriptRows;
	private double _scriptClock;
	private List<LevelObject>? _playNpcView;
	private RectI _playNpcArea;

	/// <summary>Cuts the level into the 64 by 64 sections the script engine runs and starts their scripts.</summary>
	private void StartPlayScripts(LevelDocument doc)
	{
		var level = doc.Level;
		var columns = Math.Max(1, level.Width / Board.Size);
		var rows = Math.Max(1, level.Height / Board.Size);
		var sections = new List<NwLevel>();
		for (var column = 0; column < columns; column++)
		{
			for (var row = 0; row < rows; row++)
			{
				var nw = new NwLevel();
				for (var y = 0; y < Board.Size; y++)
					for (var x = 0; x < Board.Size; x++)
						nw.Tiles[y * Board.Size + x] = (ushort)Math.Max(0, level.GetTile(0, column * Board.Size + x, row * Board.Size + y));
				foreach (var item in level.Objects)
				{
					var x = item.X - column * Board.Size;
					var y = item.Y - row * Board.Size;
					if (x < 0 || y < 0 || x >= Board.Size || y >= Board.Size)
						continue;
					if (item.Type == LevelObjectKind.Npc)
						nw.Npcs.Add(new NwNpc(item.Image == "" ? "-" : item.Image, x, y, item.Code));
					else if (item.Type == LevelObjectKind.Sign)
						nw.Signs.Add(new NwSign((int)x, (int)y, item.Text));
				}
				sections.Add(nw);
			}
		}
		_scriptRows = rows;
		_scripts = new OfflineScripts(sections, rows, name => Assets.ReadWorkspace(name) is { } bytes ? System.Text.Encoding.Latin1.GetString(bytes) : null)
		{
			Sizes = name => (Assets.Image(name) ?? Assets.Image("images/" + name)) is { } image ? (image.Width, image.Height) : null,
		};
		_scripts.AnimationScript = AnimationScriptOf;
		_scriptClock = 0;
		_playNpcView = null;
	}

	private string AnimationScriptOf(string name)
	{
		var file = name.EndsWith(".gani", StringComparison.OrdinalIgnoreCase) ? name : name + ".gani";
		return (Assets.ReadWorkspace(file) ?? Assets.Read("ganis/" + file)) is { } bytes ? Alpaxis.Forge.Gani.Animation.Parse(bytes).Script : "";
	}

	private void StopPlayScripts()
	{
		_scripts = null;
		_scriptWorld = null;
		_playNpcView = null;
		PlayWeapons.Clear();
	}

	/// <summary>Ticks the scripts at twenty times a second and rebuilds the NPCs they show around the player.</summary>
	private void StepPlayScripts(double dt)
	{
		if (_scripts is null)
			return;
		_scriptClock += dt;
		if (_scriptClock < 0.05)
			return;
		_scriptClock = Math.Min(_scriptClock - 0.05, 0.1);
		var x = Math.Max(0, (PlayX - 24) / 16);
		var y = Math.Max(0, (PlayY - 25) / 16);
		if (_scriptWorld is { } previous)
			previous.KeysDown.AsSpan().Fill(false);
		if (_scripts.At(x, y) is { } entering)
		{
			entering.KeysDown[0] = _keyUp;
			entering.KeysDown[1] = _keyLeft;
			entering.KeysDown[2] = _keyDown;
			entering.KeysDown[3] = _keyRight;
		}
		if (_scripts.Step(x, y, out _) is not { } world)
			return;
		_scriptWorld = world;
		PlayWeapons.Clear();
		foreach (var weapon in world.Weapons)
			PlayWeapons.Add((weapon.Name, weapon.Image));
		if (!_playMenuOpen)
			_playWeaponSel = Math.Max(0, world.SelectedWeapon);
		var column = (int)x / Board.Size;
		var row = (int)y / Board.Size;
		var view = world.ViewLevel();
		_playNpcArea = RectI.From(column * Board.Size, row * Board.Size, (column + 1) * Board.Size, (row + 1) * Board.Size);
		_playNpcView = [.. view.Npcs.Select(npc => new LevelObject { Type = LevelObjectKind.Npc, Image = npc.Image == "-" ? "" : npc.Image, Code = npc.Script, X = npc.X + column * Board.Size, Y = npc.Y + row * Board.Size })];
	}
}
