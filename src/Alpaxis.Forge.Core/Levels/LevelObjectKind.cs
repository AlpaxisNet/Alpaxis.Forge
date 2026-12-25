namespace Alpaxis.Forge.Levels;

/// <summary>The kind of an object placed in a level.</summary>
public enum LevelObjectKind
{
	/// <summary>A link to another level.</summary>
	Link,

	/// <summary>A sign with text.</summary>
	Sign,

	/// <summary>A chest holding an item.</summary>
	Chest,

	/// <summary>An enemy with three verses of speech.</summary>
	Baddy,

	/// <summary>A scripted object.</summary>
	Npc,

	/// <summary>A named place where links and scripts let a player arrive.</summary>
	Spot,

	/// <summary>A note for the people who build the level; players never see it.</summary>
	Note,

	/// <summary>A named rectangle; scripts hear when a player enters or leaves it.</summary>
	Area,
}
