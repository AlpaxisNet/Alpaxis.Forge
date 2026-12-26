using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;
using Alpaxis.Forge.Editing;
using Alpaxis.Forge.Formats;
using Alpaxis.Forge.Levels;
using Alpaxis.Forge.Protocol.Session;
using Alpaxis.Forge.Remote;
using Alpaxis.Forge.Text;
using Alpaxis.Forge.Theme;
using Alpaxis.Forge.UI.Toolkit;

namespace Alpaxis.Forge.UI.App;

/// <summary>One open tab as the session stores it.</summary>
public sealed class SessionTab
{
	/// <summary>The type of the document.</summary>
	[JsonPropertyName("kind")]
	public DocKind Kind { get; set; }

	/// <summary>The title.</summary>
	[JsonPropertyName("title")]
	public string Title { get; set; } = "";

	/// <summary>The file, when the document has one.</summary>
	[JsonPropertyName("path")]
	[JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
	public string? Path { get; set; }

	/// <summary>The content, for a document that is not read back from its file.</summary>
	[JsonPropertyName("data")]
	[JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
	public byte[]? Data { get; set; }

	/// <summary>Whether the document has unsaved changes.</summary>
	[JsonPropertyName("dirty")]
	[JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
	public bool Dirty { get; set; }

	/// <summary>The position of its group among the groups of the session; null for none.</summary>
	[JsonPropertyName("group")]
	[JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
	public int? Group { get; set; }

	/// <summary>The zoom of a level.</summary>
	[JsonPropertyName("zoom")]
	[JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
	public double Zoom { get; set; }

	/// <summary>The horizontal pan of a level.</summary>
	[JsonPropertyName("panX")]
	[JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
	public int PanX { get; set; }

	/// <summary>The vertical pan of a level.</summary>
	[JsonPropertyName("panY")]
	[JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
	public int PanY { get; set; }

	/// <summary>What a script tab holds.</summary>
	[JsonPropertyName("script")]
	[JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
	public SessionScript? Script { get; set; }
}

/// <summary>A script tab as the session stores it.</summary>
public sealed class SessionScript
{
	/// <summary>The text of the editor.</summary>
	[JsonPropertyName("text")]
	public string Text { get; set; } = "";

	/// <summary>The server of a server script.</summary>
	[JsonPropertyName("server")]
	public string Server { get; set; } = "";

	/// <summary>The kind of a server script; null for any other.</summary>
	[JsonPropertyName("kind")]
	[JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
	public ScriptKind? Kind { get; set; }

	/// <summary>The name of a server script.</summary>
	[JsonPropertyName("name")]
	public string Name { get; set; } = "";

	/// <summary>The id of an NPC on the server.</summary>
	[JsonPropertyName("id")]
	public int Id { get; set; }

	/// <summary>What the server held when the script was read; null when that is the text.</summary>
	[JsonPropertyName("opened")]
	[JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
	public string? Opened { get; set; }

	/// <summary>The picture of a weapon.</summary>
	[JsonPropertyName("image")]
	public string Image { get; set; } = "";

	/// <summary>Whether the text is not a script.</summary>
	[JsonPropertyName("plain")]
	public bool Plain { get; set; }

	/// <summary>Whether the lines of the file end with a carriage return too.</summary>
	[JsonPropertyName("returns")]
	public bool Returns { get; set; }

	/// <summary>The tab of the level the script is in; null for any other script.</summary>
	[JsonPropertyName("owner")]
	[JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
	public int? Owner { get; set; }

	/// <summary>The index of the NPC among the objects of that level.</summary>
	[JsonPropertyName("npc")]
	public int Npc { get; set; }
}

/// <summary>A group of tabs as the session stores it.</summary>
public sealed class SessionGroup
{
	/// <summary>The name.</summary>
	[JsonPropertyName("name")]
	public string Name { get; set; } = "";

	/// <summary>The position of its color.</summary>
	[JsonPropertyName("color")]
	public int Color { get; set; }

	/// <summary>The color picked by the user, or null.</summary>
	[JsonPropertyName("own")]
	public uint? Own { get; set; }

	/// <summary>Whether it is folded.</summary>
	[JsonPropertyName("collapsed")]
	public bool Collapsed { get; set; }
}

/// <summary>The open tabs, stored so that the next start can reopen them.</summary>
public sealed class SessionData
{
	/// <summary>The tabs in order.</summary>
	[JsonPropertyName("tabs")]
	public List<SessionTab> Tabs { get; set; } = [];

	/// <summary>The groups of the tabs; null when there are none.</summary>
	[JsonPropertyName("groups")]
	[JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
	public List<SessionGroup>? Groups { get; set; }

	/// <summary>The index of the active tab.</summary>
	[JsonPropertyName("active")]
	public int Active { get; set; }

	/// <summary>Whether play mode was on.</summary>
	[JsonPropertyName("playing")]
	[JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
	public bool Playing { get; set; }

	/// <summary>The counter that names new documents.</summary>
	[JsonPropertyName("newCounter")]
	public int NewCounter { get; set; }

	/// <summary>The state of the particle emulator.</summary>
	[JsonPropertyName("particle")]
	[JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
	public JsonElement? Particle { get; set; }
}

/// <summary>The JSON shape of the session, described at build time.</summary>
[JsonSerializable(typeof(SessionData))]
internal sealed partial class SessionJson : JsonSerializerContext
{
}

public sealed partial class ForgeEditor
{
	private const string SessionStore = "session.json";
	private byte[]? _sessionSaved;
	private int _sessionTabs;
	private int _sessionActive;
	private bool _sessionPlaying;
	private DateTime _sessionAt;
	private bool _resumePlay;
	private bool _sessionRestoring;

	/// <summary>Lets the particle emulator say what to keep of its state; leaves the value alone when it has none.</summary>
	partial void ParticleSnapshot(ref JsonElement? snapshot);

	/// <summary>Gives the particle emulator the state it kept.</summary>
	partial void RestoreParticle(JsonElement snapshot);

	private SessionData SessionSnapshot()
	{
		var session = new SessionData { Playing = PlayMode, NewCounter = NewCounter };
		JsonElement? particle = null;
		ParticleSnapshot(ref particle);
		session.Particle = particle;
		var kept = Docs.FindAll(doc => doc.Panel is null);
		var groups = kept.Select(doc => doc.Group).OfType<TabGroup>().Distinct().ToList();
		session.Groups = groups.Count == 0 ? null : groups.ConvertAll(group => new SessionGroup { Name = group.Name, Color = group.Color, Own = group.Own?.Value, Collapsed = group.Collapsed });
		var front = Active >= 0 && Active < Docs.Count ? Docs.FindLastIndex(Active, doc => doc.Panel is null) : -1;
		for (var index = 0; index < kept.Count; index++)
		{
			var doc = kept[index];
			var tab = new SessionTab { Kind = doc.Kind, Title = doc.Title, Group = doc.Group is null ? null : groups.IndexOf(doc.Group) };
			if (doc.Level is { } level)
			{
				tab.Title = level.Name;
				tab.Path = level.Path == "" ? null : level.Path;
				tab.Dirty = level.Dirty;
				tab.Zoom = level.Zoom;
				tab.PanX = level.PanX;
				tab.PanY = level.PanY;
				if (level.GMap is null || level.Path == "")
					tab.Data = level.Data();
			}
			else if (doc.Gani is { } animation)
			{
				tab.Path = doc.GaniPath == "" ? null : doc.GaniPath;
				tab.Dirty = doc.GaniDirty;
				tab.Data = animation.Encode();
			}
			else if (doc.Tileset is { } tileset)
			{
				(tab.Path, tab.Dirty, tab.Data) = (tileset.Path == "" ? null : tileset.Path, tileset.Dirty, AptFormat.Write(tileset.Rules));
			}
			else if (doc.Package is { } package)
			{
				(tab.Path, tab.Dirty, tab.Data) = (package.Path == "" ? null : package.Path, package.Dirty, ApuFormat.Write(package.Package));
			}
			else if (doc.Kind == DocKind.Motion)
			{
				tab.Data = MotionSetup();
			}
			else if (doc.Script is { } script)
			{
				var text = script.Editor.Text;
				tab.Path = script.Path == "" ? null : script.Path;
				tab.Dirty = script.Dirty;
				tab.Script = new SessionScript
				{
					Text = text, Server = script.Server, Kind = script.Remote?.Kind, Name = script.Remote?.Name ?? "", Id = script.Remote?.Id ?? 0, Opened = (script.Opened?.Text ?? (IsServerText(script.Path) ? script.Original : null)) is { } opened && opened != text ? opened : null,
					Image = script.Opened?.Image ?? "", Plain = script.Plain, Returns = script.Returns, Owner = script.Owner is null ? null : kept.IndexOf(script.Owner), Npc = script.Npc,
				};
			}
			if ((front >= 0 && doc == Docs[front]) || (Active < 0 && doc == _behind))
				session.Active = index;
			session.Tabs.Add(tab);
		}
		return session;
	}

	/// <summary>Records the open tabs so the next start can reopen them; false when that failed.</summary>
	public bool SaveSession()
	{
		if (_sessionRestoring)
			return true;
		var data = JsonSerializer.SerializeToUtf8Bytes(SessionSnapshot(), SessionJson.Default.SessionData);
		if (_sessionSaved is not null && _sessionSaved.AsSpan().SequenceEqual(data))
			return true;
		if (!Host.WriteStore(SessionStore, data))
			return false;
		_sessionSaved = data;
		return true;
	}

	/// <summary>Closes the program; the open tabs come back with their changes, so only what the session cannot keep is asked about.</summary>
	private void CloseProgram()
	{
		var kept = SaveSession();
		AskAbout([.. Docs.Where(doc => doc.Level is { Dirty: true, GMap: not null, Path: not "" } || (!kept && McpAppDocUnsaved(doc)))], "Close the program", () => AskToStopBackup("Close the program", Host.Close));
	}

	private void FinishSessionFrame(DateTime now)
	{
		if (_resumePlay)
		{
			_resumePlay = false;
			TogglePlay();
		}
		var changed = Docs.Count != _sessionTabs || Active != _sessionActive || PlayMode != _sessionPlaying;
		if (!changed && now - _sessionAt < TimeSpan.FromSeconds(5))
			return;
		_sessionTabs = Docs.Count;
		_sessionActive = Active;
		_sessionPlaying = PlayMode;
		_sessionAt = now;
		SaveSession();
	}

	private void RestoreSession()
	{
		if (Host.ReadStore(SessionStore) is not { Length: > 0 } data)
			return;
		SessionData? session;
		try
		{
			session = JsonSerializer.Deserialize(data, SessionJson.Default.SessionData);
		}
		catch (JsonException)
		{
			return;
		}
		if (session is null)
			return;
		if (session.Particle is { } particle)
			RestoreParticle(particle);
		_sessionRestoring = true;
		Fire(async () =>
		{
			try
			{
				await RestoreTabs(session).ConfigureAwait(true);
			}
			finally
			{
				_sessionRestoring = _compactSettled = false;
			}
		});
	}

	private async System.Threading.Tasks.Task RestoreTabs(SessionData session)
	{
		{
			var previous = Docs.ToList();
			var previousActive = Active;
			Docs.Clear();
			Active = -1;
			var restored = new Doc?[session.Tabs.Count];
			var groups = (session.Groups ?? []).ConvertAll(group => new TabGroup { Name = group.Name, Color = group.Color, Own = group.Own is { } own ? Rgba.Rgb(own) : null, Collapsed = group.Collapsed });
			foreach (var inLevel in new[] { false, true })
			{
				for (var index = 0; index < session.Tabs.Count; index++)
				{
					var tab = session.Tabs[index];
					if (tab.Script?.Owner is not null != inLevel || !(tab.Script is { } script ? RestoreScript(tab, script, restored) : await RestoreTab(tab).ConfigureAwait(true)))
						continue;
					var doc = restored[index] = Docs[^1];
					doc.Group = tab.Group is { } place && place >= 0 && place < groups.Count ? groups[place] : null;
					(doc.Edits, doc.EditedAt) = (IsUnsaved(doc) ? EditsOf(doc) : null, null);
				}
			}
			var others = Docs.Where(doc => Array.IndexOf(restored, doc) < 0).ToList();
			Docs.Clear();
			Docs.AddRange(restored.OfType<Doc>().Concat(others));
			var active = session.Active >= 0 && session.Active < restored.Length && restored[session.Active] is { } shown ? Docs.IndexOf(shown) : -1;
			if (Docs.Count == 0)
			{
				Docs.AddRange(previous);
				Active = previousActive;
				return;
			}
			Active = active;
			if (active < 0)
				Active = Docs.Count - 1;
			else
				_resumePlay = session.Playing && Docs[active].Level is not null;
			NewCounter = Math.Max(NewCounter, session.NewCounter);
		}
	}

	private static bool IsServerText(string path) => ServerPath.TryParse(path, out _, out var file) && ServerTexts.Is(file);

	private bool RestoreScript(SessionTab tab, SessionScript script, Doc?[] restored)
	{
		Doc? owner = null;
		if (script.Owner is { } index)
		{
			owner = index >= 0 && index < restored.Length ? restored[index] : null;
			if (owner?.Level is not { } level || script.Npc < 0 || script.Npc >= level.Level.Objects.Count)
				return false;
		}
		var editor = NewScriptEditor(script.Text);
		if (script.Plain)
			editor.Tokens = TextColors(tab.Path ?? "", editor.Text);
		editor.ReadOnly = ServerPath.TryParse(tab.Path ?? "", out _, out var file) && ServerTexts.IsFixed(file);
		OpenDocument(new Doc
		{
			Kind = DocKind.Script,
			Title = tab.Title,
			Script = new ScriptDoc
			{
				Owner = owner!, Npc = script.Npc, Server = script.Server, Remote = script.Kind is { } kind ? new ServerScript(kind, script.Name, script.Id) : null, Path = tab.Path ?? "", Plain = script.Plain, Returns = script.Returns,
				Original = IsServerText(tab.Path ?? "") ? script.Opened ?? script.Text : null, Opened = script.Kind is null ? null : new ServerScriptText(script.Opened ?? script.Text, script.Image), Editor = editor, Dirty = tab.Dirty,
			},
		});
		return true;
	}

	private async System.Threading.Tasks.Task<bool> RestoreTab(SessionTab tab)
	{
		switch (tab.Kind)
		{
			case DocKind.Level:
				LevelDocument level;
				try
				{
					if (tab.Data is null)
					{
						level = await LevelDocument.OpenAsync(Assets, Art, Storage, tab.Path ?? "").ConfigureAwait(true) ?? throw new System.IO.FileNotFoundException(tab.Path);
					}
					else
					{
						var name = string.IsNullOrEmpty(tab.Path) ? tab.Title : tab.Path;
						level = string.IsNullOrEmpty(tab.Path) && FileTypes.IsMap(name) ? LoadBundledLevel(GoPath.Join("levels", name), tab.Data) : LevelDocument.Load(Assets, Art, tab.Data, name);
					}
				}
				catch (Exception failure) when (failure is System.IO.IOException or UnauthorizedAccessException or LevelFormatException or ArgumentException)
				{
					return false;
				}
				level.Path = tab.Path ?? "";
				level.Name = tab.Title;
				level.Dirty = tab.Dirty && tab.Data is not null;
				level.Zoom = tab.Zoom;
				level.PanX = tab.PanX;
				level.PanY = tab.PanY;
				OpenDocument(new Doc { Kind = DocKind.Level, Title = tab.Title, Level = level });
				return true;
			case DocKind.Gani:
				try
				{
					OpenGani(tab.Title.TrimStart('*'), tab.Data ?? [], tab.Path ?? "");
				}
				catch (Exception failure) when (failure is ArgumentException or FormatException or InvalidOperationException)
				{
					return false;
				}
				Docs[^1].Title = tab.Title;
				Docs[^1].GaniDirty = tab.Dirty;
				return true;
			case DocKind.Tileset:
				try
				{
					OpenTileset(tab.Title, tab.Path ?? "", AptFormat.Read(tab.Data ?? []), tab.Dirty);
				}
				catch (LevelFormatException)
				{
					return false;
				}
				return true;
			case DocKind.Package:
				try
				{
					OpenPackage(tab.Title, tab.Path ?? "", ApuFormat.Read(tab.Data ?? []), tab.Dirty);
				}
				catch (LevelFormatException)
				{
					return false;
				}
				return true;
			case DocKind.Particle or DocKind.LevelGen or DocKind.MapGen or DocKind.Setshape or DocKind.Beautify or DocKind.Convert:
				OpenDocument(new Doc { Kind = tab.Kind, Title = tab.Title });
				return true;
			case DocKind.Motion when Host is IMotionHost:
				OpenDocument(new Doc { Kind = tab.Kind, Title = tab.Title });
				if (tab.Data is not null)
					UseMotionSetup(tab.Data);
				return true;
			default:
				return false;
		}
	}
}
