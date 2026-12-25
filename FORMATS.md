Alpaxis has three text formats of its own: `.apx` for levels, `.apa` for animations and `.apm` for maps made of levels. `.nw`, `.gani` and `.gmap` files stay readable and are saved in the format they have; Save As with another extension converts.

## Text rules for all three

- UTF-8. Lines end with LF when written; CRLF and a byte order mark are accepted when read.
- The first line is the format's word and its version: `APXLEVEL 1`, `APXANI 1` or `APXMAP 1`. Levels and maps also have a [version 2](#version-2). A reader refuses a version higher than its own. A new element or a new named value does not raise the version: readers skip what they do not know, together with its block.
- Every other line that is not empty is an element: a name, then values divided by blanks or tabs, then named values as `key=value`. The order of named values does not matter. The first of two equal keys counts.
- A value needs double quotes when it is empty or holds anything besides ASCII letters, digits and `_ - . , / + * # $ @`. Inside quotes `\"` is a quote, `\\` a backslash and `\n` a line break.
- An element whose line ends with `:` has a block: all lines up to a line that is exactly `end`. Each line of the block begins with one tab that does not belong to its content; a line without the tab is taken as it is. Empty lines belong to the block. An indented `end` is content. A block without its `end` is an error.
- There are no comments. Names and keys are case sensitive.
- Whole numbers and decimals use a dot and no thousands marks. A value left out has the default given below.
- Every file can say who made it and what it is: `about author=Mara text="Harbour, winter version"`. Both values can be left out. The game skips the line.

## Level (.apx)

```
APXLEVEL 1
tileset "my tiles.png" type=1
settings music=town.ogg volume=0.6 light=0.4 weather=rain pk=no sparring=no zoom=1
layer 0:
	0 0 f/f/f/f/
	0 1 f/f/f/f/
end
layer 1 name=roofs above=yes opacity=0.8 color=1,0.8,0.6 fade=yes:
	12 7 HaHb//Hd
end
link x=30 y=63 width=4 height=1 to="old house.apx" newx=playerx newy=2
sign x=10 y=12:
	Welcome to the town!
	Mind the well.
end
link x=10 y=0 width=2 height=1 to=town.apx at=front_door newx=30 newy=12
spot front_door x=30 y=12 dir=down
note "Mara: the bridge is not finished" x=12 y=5
chest x=5 y=6 item=greenrupee sign=1
baddy x=20 y=11.5 type=2:
	Ha!

	Ouch
end
npc x=10.5 y=20 image=door.png:
	function onCreated() {
		this.x = 5;
	}
end
npc door_guard x=10 y=24 image=guard.png class=npc_guard:
	this.guardrange = 5;
end
area shop x=20 y=10 width=12 height=8
heights:
	0 0 0 0 0 0 0 0 0
end
```

| Element | Meaning |
| --- | --- |
| `tileset <image>` | The tileset. `type` is its tile type table, default 0 |
| `settings` | What the level sets itself; see below |
| `layer <number>:` | Rows `x y tiles`: the first tile's position and then two characters for each tile, the same base64 tile numbers as in `.nw` (`A`-`Z`, `a`-`z`, `0`-`9`, `+`, `/`; first character times 64 plus the second). Layer 0 is the ground. Above layer 0 the pair `//` is no tile, and rows and row ends without tiles are left out |
| `link` | `x`, `y`, `width` (1), `height` (1), `to` (file name with extension), `at` (name of a spot of that level, none), `newx`, `newy` (a number, `playerx` or `playery`; 0), `newlayer` (0), `layer` (0). With `at` the player arrives at the spot. `newx` and `newy` count when the level has no such spot or is not an `.apx` |
| `spot <name>` | A named place to arrive at. `x`, `y` (the position of the player, as `newx` and `newy`), `dir` (`up`, `left`, `down` or `right`: where the player looks; without it they keep looking the same way), `layer` (0). The name has letters, digits, `_` and `-`, and belongs to one spot of the level; the first of two equal ones counts. Scripts warp to `town.apx#front_door` |
| `note <text>` | A note for the people who build the level: `x`, `y`, `layer` (0). Only the editor shows it. Servers skip it and never send it to players |
| `sign` | `x`, `y`, `layer` (0); the block is the text |
| `chest` | `x`, `y`, `item` (`greenrupee`), `sign` (number of the sign that is shown, -1 for none), `layer` (0) |
| `baddy` | `x`, `y`, `type` (0), `layer` (0); the block has up to three verses: on sight, when hurt, on attack. An empty line is a verse without text |
| `npc` or `npc <name>` | `x`, `y`, `image` (none), `class` (none), `layer` (0); the block is the script. The name has letters, digits, `_` and `-`; scripts find the NPC by it, and of two equal ones in a level the first counts. With `class` the NPC takes part in that shared script as with `join`, after its own script, which then holds only what differs |
| `area <name>` | A rectangle: `x`, `y`, `width` (1), `height` (1). Scripts hear when a player enters or leaves it. A player is inside while the middle of the body, at `x + 1.5` and `y + 2`, is. The name follows the rules of a spot, and belongs to one area of the level. Areas may lie over each other. What reaches over the edge of the level does not count |
| `heights:` | Nine rows of nine heights, divided by blanks |

Positions are in tiles and may have a fraction. The order of signs in the file is the number a chest uses.

### Looks of layers

| Value of `layer` | Meaning |
| --- | --- |
| `name` | A name for people and scripts |
| `opacity` | How solid the layer is, from 0 (not to be seen) to 1 (1) |
| `color` | `red,green,blue` from 0 to 1. Every pixel of the layer is multiplied with it: `1,1,1` changes nothing, `0.5,0.5,0.8` looks like night (1,1,1) |
| `above` | `yes`: the layer is drawn over players, NPCs and everything else in the level (`no`). Layer 0 is the ground and never lies above |
| `fade` | `yes`: a layer above players fades out in a quarter of a second while the middle of the player's body, at `x + 1.5` and `y + 2`, is under one of its tiles, and comes back after that (`no`). Each player sees this for themselves |

A layer with one of these is written even when it has no tiles. These are the values a level starts with; scripts may change them.

### Settings

| Value | Meaning |
| --- | --- |
| `music` | The music file. `music=""` is silence |
| `volume` | How loud the music is, from 0 to 1 |
| `light` | How bright it is, from 0 (dark) to 1 (day) |
| `weather` | `none`, `rain`, `snow`, `fog`, `storm`, or another word that scripts know |
| `pk`, `sparring` | `yes` or `no`: whether players can hurt each other, and whether they can spar |
| `zoom` | How near the camera is, from 0.1 to 10; 1 is the usual distance |

A value that is left out comes from the zone the level is in, then from the `defaults` of the map, then from the server. So does a value out of its range or one that cannot be read.

## Animation (.apa)

```
APXANI 1
loop
next idle
use walk.apa
default HEAD head19.png
sprite 0 SPRITES at=0,0 size=24,12 name=shadow
sprite 5 "my sword.png" at=0,32 size=32,16 zoom=1.5 rotate=0.5 color=1,0.5,0,0.8 mode=1
sprite 6 HEAD at=0,64 size=32,32
attach 5 6 at=3,-4 behind
frame wait=3:
	up 0 12,36 5 8,-9
	left 0 12,36 PARAM1 1,2
	down 0 12,36
	right 0 12,36
	sound step.wav at=1.5,2 after=2
	hit body at=8,16 size=32,32
	hit sword down at=8,40 size=24,12
	point hand down at=22,30
	event step
end
frame time=16:
	down 0 12,36
end
script:
	function onPlayerEnters() {
	}
end
```

| Element | Meaning |
| --- | --- |
| `loop` | Begins again after the last frame |
| `continuous` | Setting the same animation again does not restart it |
| `onedirection` | Frames have one row, `all`, for every direction |
| `antialias` | Smooth pictures |
| `rotateprojectile` | A shot is turned to its angle |
| `smooth` | Sprites and points slide from one frame to the next instead of jumping. A sprite goes to the place of the same sprite in the next frame, the second one of a number to the second one and so on; one that is missing there stays where it is. The last frame goes over to the first when the animation loops. Hit boxes do not slide |
| `layer <number>` | Drawing layer of an animation that is an attribute of another |
| `next <name>` | Animation that follows at the end when it does not loop, without an extension |
| `use <file>` | Takes the sprites of another `.apa`, so that frames can place them by their numbers. A sprite of the file itself wins over a shared one of its number, and among several `use` lines the first one that has the number wins. Only one step deep: `use` lines of the other file do not count. Its frames, defaults and script are not taken. A `.gani` cannot be used |
| `default <TYPE> <image>` | Picture for a type such as `HEAD`, `ATTR1` or `PARAM1` while it has none |
| `sprite <number> <image>` | `at=left,top` and `size=width,height` in the picture. The image is a file name or one of `BODY`, `HEAD`, `SHIELD`, `SWORD`, `HORSE`, `SPRITES`, `PICS`, `ATTRn`, `PARAMn`. `name` is a description. `zoom`, `stretchx`, `stretchy` (1), `rotate` in radians (0), `color=red,green,blue,alpha` (1,1,1,1), `mode` (blend mode) |
| `attach <sprite> <other>` | Draws the other sprite at `at=x,y` with the first one, in front of it or, with the value `behind`, behind it |
| `frame:` | One frame. `wait` is the number of extra ticks of 0.05 seconds (0): a frame lasts `1 + wait` ticks. `time=<milliseconds>` in its place gives any other length |
| `movie` | The file is a movie with `length` ticks (100) and `actor` elements instead of frames |
| `actor <KIND> <name>:` | An actor of a movie: `CHAR`, `SPRITE`, `SOUND` or `TEXT`. Rows `time settings`, with the settings as in the `FRAME` lines of a `.gani` movie |
| `script:` | The script of the animation |

Rows of a frame are `up`, `left`, `down`, `right` or `all`, then pairs `sprite x,y` in drawing order, the first at the back. The sprite is a number, `ATTRn` or `PARAMn`. A direction without a row shows nothing. `sound <file>` plays at `at=x,y` in tiles (1.5,2) on tick `after` of the frame (0 is its first tick).

| Row | Meaning |
| --- | --- |
| `hit <name> <direction>` | A box at `at=x,y` with `size=width,height`, in pixels from the origin of the animation. `body` is where someone can be hit; any other name, such as `sword`, hits. It counts for this frame only. An animation without `hit` rows hits as it always did |
| `point <name> <direction>` | A place at `at=x,y` for hats, weapons and effects. A frame without the point keeps the last one |
| `event <name>` | Client scripts are told when the frame begins |

Without a direction (`up`, `left`, `down` or `right`), a box or point counts for all of them; with `onedirection` it never has one.

## Map (.apm)

```
APXMAP 1
size 3 2
minimap world_mini.png
levels:
	world_a-1.apx world_b-1.apx world_c-1.apx
	world_a-2.apx - world_c-2.apx
end
```

This map is three levels wide and two high, and it has a hole in the second row:

| | Column 1 | Column 2 | Column 3 |
| --- | --- | --- | --- |
| **Row 1** | `world_a-1.apx` | `world_b-1.apx` | `world_c-1.apx` |
| **Row 2** | `world_a-2.apx` | no level | `world_c-2.apx` |

### Rows and gaps in `levels:`

- Each line is one row of the map, the first line the northernmost. The names in a line go from west to east.
- **`-` is a gap: there is no level at that place.** It keeps the place, so the names after it stay in their columns. Without the `-` above, `world_c-2.apx` would move into column 2.
- A gap is what an empty name is in a `.gmap`. These two rows mean the same:

```
.apm    world_a-2.apx - world_c-2.apx
.gmap   "world_a-2.nw","","world_c-2.nw"
```

- A gap is not an empty level and names no file. Readers store no name for it, load nothing, ask for no file and report nothing as missing.
- `-` counts only as a whole word. The hyphen in `world_a-2.apx` is part of the name.
- Several gaps are several hyphens: `- - world_c-3.apx` has a level only in column 3.
- A line with fewer names than the map is wide ends in gaps. An empty line is a row of gaps, and so is every row that is missing at the end. Names beyond the width and lines beyond the height are left out.
- Writers put a `-` for every gap, also at the end of a row, so that each line has as many words as the map is wide.
- A name with a blank in it stands in quotes, as everywhere: `world_a-1.apx "old house.apx" -` is a level, a level and a gap.

| Element | Meaning |
| --- | --- |
| `size <width> <height>` | Size in levels, each at least 1. Writers put it first; readers take it from any place and refuse a map without it |
| `image <file>`, `minimap <file>` | Pictures of the map |
| `tileset <image>` | Tileset of the whole map |
| `generated <name>` | Name pattern of the levels, as `GENERATED` in a `.gmap` |
| `tilemap <file> [<file>]` | Tile map, as `TILEMAP` in a `.gmap` |
| `defaults` | What every level of the map takes over that neither it nor its zone sets; the values of `settings` |
| `zone <name>` | A block of levels with a name and settings. `from=column,row` and `to=column,row` are its corners, counted from 1, and both belong to it. The rest are the values of `settings`. Where zones overlap the last one in the file counts, also for what it leaves out |
| `mark <name>` | A place players see on their map screen: `level=<file>` of the map, `x` and `y` in tiles of that level, `icon=<file>` (the usual pin). A mark whose level is not on the map is not shown |
| `loadall` | The server loads all levels at once |
| `noautomap` | The client draws no map pictures of its own |
| `terrain` | `seed`, `base`, `evenborders`, `height`, `chaos`, `levelheight`, `levelchaos` of generated ground |
| `levels:` | One line for each row of the map, names divided by blanks, `-` for a gap (a place without a level); see below |
| `loadfirst:` | Names of the levels that are loaded at the start |
| `heightmap:` | `height + 1` rows of `width + 1` numbers |
| `seeds:` | `height` rows of `width` whole numbers |
| `heights <level>:` | Nine rows of nine heights for one level |

## Version 2

`APXLEVEL 2` and `APXMAP 2` are the formats above with a few more elements that an older reader could not leave out without showing something wrong. A writer uses 2 only for a file that has one of them, so every other file stays readable for older readers. A reader of version 2 reads version 1 as well. Animations have no version 2.

```
APXLEVEL 2
size 120 40
tileset tiles1.png
tileset winter.png id=2 type=1
layer 0:
	0 0 f/f/f/f/
end
turns 0:
	12 7 0124
end
layer 1 tileset=2:
	12 7 HaHbHc
end
```

| Element of a level | Meaning |
| --- | --- |
| `size <width> <height>` | The size of the level in tiles, each from 1 to 1024; without it 64 64. The levels of a map are always 64x64: a level of another size cannot be used on one, and the editor leaves its place empty and its file alone |
| `tileset <image> id=<number>` | A further tileset with a number from 1 on. `type` is its own tile type table (0). The `tileset` without `id` is the first one, which every layer uses that names no other |
| `tileset=<number>` of `layer` | The layer is drawn with the tileset of that number, and its tiles take their walls and water from the table of that tileset. When there is none of that number, or its picture is missing, the first tileset counts |
| `turns <layer>:` | Rows `x y digits`: the first tile's position and then one digit for each tile. A digit is the sum of 1 (mirrored left to right), 2 (mirrored top to bottom) and 4 (turned clockwise by 90 degrees, after the mirroring). Rows and row ends without turned tiles are left out |

A turned tile blocks as the tile does that it is made of. Animated tiles of the ground, such as water, are turned in each of their pictures.

```
APXMAP 2
size 2 1
levels:
	world_a-1.apx world_b-1.apx
end
levels floor=1:
	- world_b-1_f1.apx
end
```

| Element of a map | Meaning |
| --- | --- |
| `levels floor=<number>:` | A floor above (1, 2 and so on) or below (-1, -2 and so on) the usual one, with rows and gaps as in `levels:` and the same width and height. Without `floor` it is floor 0. The same place on two floors lies one above the other. Generated ground belongs to floor 0 |

## Only in these formats

Spots, areas, notes, `settings`, the looks of layers, turned tiles, tilesets of layers, other sizes than 64x64, links with `at` and the names and classes of NPCs exist only in `.apx` files, `about` only in the three formats, `defaults`, `zone`, `mark` and floors only in `.apm` files, and shared sprites (`use`), hit boxes, points, events, `smooth` and `time` only in `.apa` files. The first line of a file decides, not its name. In an `.nw` such a line is an unknown line and nothing reads it. The editor greys these things out in older files, and it lists what would be lost before it saves a file as one of them. An `.apa` saved as `.gani` gets copies of the sprites it shares.

## Names

- Levels and maps are always named with their extension: `town.apx` and `town.nw` are two levels.
- Scripts name animations without an extension. `walk` means `walk.apa` and, when there is none, `walk.gani`.
- A map may hold `.apx` and `.nw` levels side by side.
