# How Dead by Daylight builds a map from tiles

Every procedural map in Dead by Daylight is built at the start of a match from two things: a **template**, a small grid that says what each part of the map should be, and a library of **tiles**, ready-made 16 × 16 m pieces of level (a patch of forest, a house, a piece of fence). The game walks over the template and puts a fitting tile on every cell.

This page explains how that works, as far as it is known. The data was gathered from a decompilation of Dead by Daylight 1.6.2, and checked against the code, files and logs of Dead by Daylight 5.7.2, 6.7.2 and 10.0.0. Where something is a guess, it says so.

If you only want to use the planner, the main [README](README.md) is enough.

## The template

A template is a Paper2D tile map in `ProceduralLevelGeneration/TiledMaps/Completed/`. It's a grid of cells, usually around 8 × 8 to 12 × 12, and each cell is **16 m** square. Columns run east, rows run south: cell (0, 0) is the north-west corner.

The grid has four layers, sometimes five. Each layer stores one number per cell:

| Layer | What it says | Values |
| --- | --- | --- |
| 0 · Type | What kind of piece goes here | 0 None (empty, outside the map), 1 Blocker (border wall), 2 Any, 3 Forest, 4 Building, 5 Maze, 6 Landmark, 7 Signature |
| 1 · Path | Which way the walkable space runs, and the cell's rotation | 0 None, 1 Straight, 2 Dead end, 3 Corner, 4 Crossroads, 5 T-junction, 6 Orientation only, 7 Unspecified (8 Oriented crossroads in newer versions) |
| 2 · Density | How cluttered the cell should be | 0 Unspecified, 1 Light, 2 Moderate, 3 Heavy, 4 Empty |
| 3 · Number | Which group of tiles the cell wants | 0 means "any", otherwise a number such as 14 or 121 |
| 4 · Variation (optional) | Which version of some props to show | 0 None, 1 Blue tag, 2 Pink tag, 3 Yellow tag, 4 Green tag, 5 Empty |

The value of a painted cell is the tile index in the tile set **plus one**, so an empty cell reads as 0.

### Rotation

The rotation lives on the **Path** layer, in the flip flags of the cell (the top bits of its `PackedTileIndex`): `0xA` is 90°, `0xC` is 180°, `0x6` is 270°, anything else 0°. Rotation turns clockwise, seen from above.

A cell **without a path** has no rotation at all. That matters later: such a cell lets the game turn its tile any way it likes.

**Orientation only** is a trick: it gives a cell a rotation without asking for a path. Once the rotation is read, the cell counts as having no path.

### Which realm a map belongs to

A cell's Number also names the realm (the game calls it a *theme*): realm = Number ÷ 10, rounded up. So 1 – 10 is realm 1 (The MacMillan Estate), 11 – 20 realm 2 (Autohaven Wreckers), 121 realm 13, and so on. The map's realm is the **highest** realm among all its Numbers.

The realms themselves are listed in a data table, `LevelGen_ThemePropertiesDB`: each row has a name, a tile folder (`TilePath`, such as `01-Industrial`) and a number. **Common** is realm 0, with the folder `00-Common`.

## How the game finds a map

A template sitting in `TiledMaps/Completed/` isn't enough by itself: the game only knows maps listed in its **Asset Registry** (`AssetRegistry.bin`). A new or renamed template therefore also has to be added to the Asset Registry, or the game won't see it.

In **5.7.2 and 6.7.2**, `UContentScheduleManager` caches the available map list in `_availableMapLibrary` (`+0x138`). `GetAvailableMaps()` calls `LoadMapLibrary()` when `_availableMapLibrary` is null or the cached map dictionary (`+0x48`) is empty; `LoadMapLibrary()` clears that dictionary and reads the Asset Registry again. If the manager hasn't been created yet or `_availableMapLibrary` is still null, there is no cache to reset — the first load reads the current Asset Registry. In **1.6.2**, `GetAvailableLevels()` reads the Asset Registry on every call and has no such cache.

A specific template can also be forced with `DBD_BuildFromMap`. In 6.7.2 it writes `UDBDGameInstance::PaperTileAssetName` (`+0x2A8`); `AProceduralLevelBuilder::PostInitializeComponents` copies the name into the builder (`+0x5E0`), sets `UseForcedMap` (`+0x8A4`) and clears the GameInstance field. It must be called before the level builder is initialized — before match/`ProceduralLevel` loading. In 1.6.2 the name is written to `GameInstance + 0x188`.

## The tiles

A tile is a blueprint in `Blueprints/Tiles/<realm folder>/`. Besides its meshes, it describes itself with a few settings:

- **Type**, **Path**, **Density**, **Number**: what kind of cell it fits.
- **Dimension**: its size in cells, such as 1 × 1 or 2 × 1.
- **Weight**: how likely it is to be picked (newer versions).
- **Maximum count**: how many times it may appear on one map (0 = no limit).
- **Minimum spacing** and **Maximum spacing**: how close it must stay to, or keep away from, others of its kind.
- **Type spacing**: whether spacing counts tiles of the same blueprint (off) or of the same Type (on).

For a map, the game loads the tiles of the map's realm **plus the Common tiles**, and nothing else.

The template doesn't reference a specific tile blueprint: its cells only store `Type`, `Path`, `Density` and `Number`, and the game picks whichever loaded tiles fit. Structures that differ from map to map within one realm (main buildings, shacks, landmarks and so on) are therefore told apart by those cell values, their size and the tile's own settings. Asking for another map's main building in the same realm works only by giving the cells values that match that tile, provided it is in the loaded realm tiles.

Main-building tiles are marked with `BasementType = MainBuilding` and are treated as one-per-map (the planner caps each such tile at one); shack tiles have `MaximumCount = 1` and `MinimumSpacing = 1`. Repeating the same main-building or shack blueprint therefore won't place several copies.

### When a tile fits a cell

A tile fits a cell when all of these hold:

1. **Type**: the same. A cell of Type *Any* takes any real piece (Forest, Building, Maze, Landmark, Signature, or an Any tile), but never a Blocker.
2. **Number**: the same. A cell with Number 0 takes any Number, and a tile that stores −1 fits any Number.
3. **Density**: the same, unless either side is *Unspecified*.
4. **Path**: the same. *Unspecified* counts as *None* on both sides.

The path is part of what a tile **is**, not only decoration. Two cells with the same Number can ask for completely different tiles: on one map the main building and the shack share Number 121, and the only difference is that the main building's cells say *Corner* and the shack's cell says *None*.

## Building the map, step by step

The game builds in this order:

1. **Exits first.** The exit gate tiles are placed before anything else (see below).
2. **Then everything else, cell by cell**, in reading order: row by row from the top, left to right in each row.

### Filling a cell

At every cell that has a Type and no tile yet:

1. Collect every tile that fits the cell.
2. Shuffle them, then sort them **largest first**.
3. Try them in that order, with the current cell as the tile's **top-left corner**. The first one that passes every check below is placed.

The checks for one tile are:

- **Size**: every cell the tile would cover must be free and must itself fit the tile (same Type, Number, Density, Path). A 2 × 2 house only goes where four matching cells are free.
- **Spacing**: no tile of its kind within *Minimum spacing* cells (in any direction, diagonals included). And once there is one of its kind on the map, the new one must be within *Maximum spacing* + 1 cells of one.
- **Count**: it hasn't reached its *Maximum count* yet.

If the largest tiles don't pass, the game moves on to smaller ones at the same cell. The cells that a smaller tile leaves free are filled later, when the walk reaches them.

### Turning a tile

How a tile is turned depends on the cell:

- **Cell with a path**: the tile takes the cell's rotation. On top of that:
  - a **Crossroads** cell gets an extra random quarter turn;
  - a **Straight** cell gets a random half turn (0° or 180°), except on Blocker cells.
- **Cell without a path**: the game picks a rotation at random, among those where the tile still fits: any quarter turn for a square tile, either end for a long one.

So forests, mazes and landmarks without a path look different every match, even on the same template.

### Where a tile ends up

A tile's own origin is its middle. The game places it at the middle of the cells it covers, turned as above. A 2 × 1 tile laid on cells (3, 4) and (4, 4) sits on the line between them.

## Exit gates

Exit gates come from special **escape tiles**. They are kept apart from the normal tiles and never placed by the cell-by-cell walk. Today most of them are in `00-Common`, such as `BP_TL_Bd_Escape00`, and some realms have their own, some of them 3 to 5 cells long.

For each of the two gates:

1. The escape tiles are tried largest first.
2. For each one, every cell that fits it (same Type, Density and Path; the Number doesn't matter) is tried in a random order, as the tile's top-left corner.
3. The tile is only allowed where it makes sense as a gate in a **straight piece of wall**:
   - the cell's two neighbors **along the wall** are both Blocker cells;
   - on one side across the wall is the **playable area** (any Type above Blocker);
   - on the other side is the **outside** (an empty cell, or the edge of the map).

   That rules out every corner, inner or outer.
4. The tile is turned so the gate faces the playable area: **0°** when the playable side is south, **180°** north, **270°** east, **90°** west. This ignores whatever rotation the cell has.
5. The usual size, spacing and count checks apply. The Common escape tiles keep at least 2 – 3 cells from each other.

The gate itself is an actor (`BP_EscapeBase` and its realm versions) placed by a spawner inside the escape tile. Its origin is not the middle of the gate: the closed doors sit 0.2 – 4.2 m to one side of it.

## Variations

If a template has a fifth layer, each cell can ask for a **variation**. Some tiles contain *variation spawners* that list one prop per variation. When the tile is placed, each such spawner puts down the prop for the variation of the tile's top-left cell, or nothing when it lists none.

## A few engine details that matter

- **A spawned blueprint ignores its root's own position.** When Unreal spawns a blueprint actor, its root component goes exactly where the actor is placed; any position stored on that root is ignored. (A root that comes from C++ code keeps its stored position.) The Industrial exit building stores a 6 m offset on its root that the game never uses.
- **Units**: one cell is 1600 Unreal units (cm). Inside a tile, x runs east and y south at 0°, z up.

## What is still a guess

- The older code had no **Weight**: among tiles of the same size, the pick was purely random. Newer tiles store a Weight, and the planner assumes it makes the random pick favor them.
- Today's escape tiles carry a "spawn priority" (10, 30011, 50011…). It looks like it grows with tile size, which would match "largest first".
- Tiles in realm folders store their Number either as the slot (1 – 10) or the full Number. A value up to 10 is taken as the slot within the tile's realm.
- Old versions (engine 4.13, such as 1.6.2) compare Numbers as they are: their generic shack in `00-Common` stores Number 1 and fits the map's cell numbered 1. Newer versions have a shack per map, numbered like the main building, and their common shack stores no Number. In the planner, tick **Legacy tiles** to use the old rules.
- How many exits a map gets came from a curve in older versions; today it is always two gates (and a hatch).

---

## For AI agents

Same information, condensed for programmatic use. Untagged facts come from the decompiled game code (`AProceduralLevelBuilder`, `UTileBank`, `FTileProperties`, `AEscapeTile`, `UMapData`). Tags: **[modern]** = current game assets/logs; **[assumed]** = planner assumption.

### Coordinates and units
- Grid cell = 1600 UU (`ProceduralTileWidth/Height` [modern]). Cell `(X, Y)`: X = column (east +), Y = row (south +). Index = `Y * MapWidth + X`.
- Yaw degrees, clockwise from above (UE: +yaw turns +X toward +Y).
- Tile world location [`SpawnTile`]: `coord * 1600 + MapOffset + (dimAlongAxis - 1) * 1600 / 2` per axis, dims swapped when yaw ∈ {90, 270}; i.e. tile origin = center of covered rectangle. Rotation = `FRotator(0, orientation, 0)`.

### Template decode [`SetMapData`-like loop]
```
value(layer, x, y) = (TileSet != null ? 1 : 0) + (PackedTileIndex != -1 ? PackedTileIndex & 0xFF : 0)
Type     = value(0)          // ETileType: None0 Blocker1 Any2 Forest3 Building4 Maze5 Landmark6 Signature7
PathType = value(1)          // EPathType: None0 Straight1 DeadEnd2 Corner3 Crossroads4 TJunction5 OrientationOnly6 Unspecified7 (+OrientedCrossroads8 modern)
Density  = value(2)          // EDensity: Unspecified0 Light1 Moderate2 Heavy3 Empty4
Number   = value(3)
Variation= layers > 4 ? value(4) : 0   // ETileVariation: None0 BlueTag1 PinkTag2 YellowTag3 GreenTag4 Empty5
flags    = PathCell.PackedTileIndex >>> 28
Rotation = PathType == None ? -1 : flags == 0x6 ? 270 : flags == 0xA ? 90 : flags == 0xC ? 180 : 0
if PathType == OrientationOnly: PathType = None   // after Rotation is read
CheckPathTileRotation:
  Crossroads:                    Rotation = max(Rotation,0) + rand{0,90,180,270}
  Straight && Type != Blocker:   Rotation = max(Rotation,0) + rand{0,180}
  Rotation %= 360
```

### Map discovery & loading
- Templates are assets in `ProceduralLevelGeneration/TiledMaps/Completed/`; the game only sees maps listed in `AssetRegistry.bin` (`AssetRegistry`), so a new/renamed template needs an Asset Registry entry.
- [5.7.2 / 6.7.2] `UDBDGameInstance::ContentScheduleManager` is at `+0x320` (5.7.2) / `+0x328` (6.7.2); `UContentScheduleManager::_availableMapLibrary` is at `+0x138`; the cached map dictionary is at `+0x48`. `GetAvailableMaps()` reloads when `_availableMapLibrary == null` or the dictionary count is 0; `LoadMapLibrary()` clears the dictionary and rereads `AssetRegistry`. If the manager or `_availableMapLibrary` isn't created yet, the first load reads the current `AssetRegistry`.
- [1.6.2] `GetAvailableLevels()` (`0x1403af5c0`) reads `AssetRegistry` on each call; there is no cache to reset.
- `DBD_BuildFromMap`: [6.7.2] writes `UDBDGameInstance::PaperTileAssetName` (`+0x2A8`, write at `0x1447534ff`); `AProceduralLevelBuilder::PostInitializeComponents` (`0x144ad6d50`) copies it to builder `+0x5E0`, sets `UseForcedMap` (`+0x8A4`) and clears the GameInstance field; call before builder initialization/match load. [1.6.2] writes `GameInstance + 0x188`; `SelectLevel` is `0x1403c8690`.
- Template cells store no tile blueprint reference; matching uses `Type`/`Path`/`Density`/`Number` + size. Same-realm structures can differ by those values; main-building tiles use `BasementType = MainBuilding` (planner limit: one per tile), shack tiles have `MaximumCount = 1`, `MinimumSpacing = 1`.

### Theme selection
- `theme(cell) = ceil(Number / 10)`; map theme = max over cells, excluding the common theme number and values > max theme.
- Theme table [modern]: DataTable `LevelGen_ThemePropertiesDB` rows `{Name, TilePath, MapPath, ThemeNumber, ...}`; `Common` → `TilePath "00-Common"`, `ThemeNumber 0`. The older code kept the same struct (`FThemeProperties`) in `ProceduralGenerationData.ThemeProperties`.
- Tiles loaded = tile blueprints whose path contains the map theme's `TilePath` OR the common `TilePath`.

### Tile bank [`UTileBank::AddTile`]
- `AEscapeTile` subclasses → `escapeTiles[escapeType]` for each `AvailableEscapeTypes`; NOT in the normal bank.
- Others → `bank[tile.Type]`; additionally, if `tile.Type > Any` → also `bank[Any]`.

### Equivalence [`FTileProperties::EquivalentProperties(cell, tile, placeholder, ignorePath)`]
```
typeOk    = cell.Type != Any ? (cell.Type >= Any && tile.Type == Any) || cell.Type == tile.Type
                             : tile.Type >= Any            // bank lookup already restricts by cell.Type
numberOk  = placeholder || cell.Number in {0,-1} || tile.Number == -1 || cell.Number == tile.Number
densityOk = placeholder || cell.Density == Unspecified || tile.Density == Unspecified || equal
pathOk    = placeholder || ignorePath || norm(cell.Path) == norm(tile.Path)   // norm: Unspecified -> None
rotOk     = placeholder || cell.Rotation == -1 || tile.Rotation == -1 || equal // tile rotation is always -1
```
- Number semantics [assumed, modern]: tile `Number <= 10` = slot in its folder's realm (`Number = (realm-1)*10 + slot`); `> 10` = absolute.
- Legacy (planner switch "Legacy tiles"; e.g. 1.6.2 on 4.13): plain equality as above; bank = map theme + common only. 1.6.2 `00-Common/BP_TL_St_16x16_Shack01`: Building, Number 1, MaximumCount 1, MinimumSpacing 1. [modern] 6.7.2 `BP_TL_St_Shack01` (+`_Tutorial`): Building, Number unset (0), same limits; per-map shacks live in realm folders.
- `PlaceHolder` tiles: skip Number/Density/Path checks; FSortForBiggestSize puts them after all non-placeholders (then TestTile first, then size desc).

### Build order [`ChangeBuildingState` sequence]
`GetAvailableTiles → TileAssetLoaded (fill bank) → SpawnRequiredTiles (SpawnEscapeStrategies, SpawnKillerLair) → FillMatrix → SpawnInterTileElements → ...`

### FillMatrix
```
for Y in rows, X in cols (row-major, GetNextTileCoord):
  if matrix[X,Y] occupied or cell.Type == None: continue
  cands = bank[cell.Type].filter(EquivalentProperties(cell, t, t.PlaceHolder, ignorePath=false))
  shuffle(cands); sortDesc(cands, area)           // FSortForBiggestSize; ties stay shuffled
  AttemptSpawn(cands, (X,Y))
AttemptSpawn: for t in cands:
  orientation = cell.Rotation
  if t.CanSpawn(coord, map, &orientation)          // AEscapeTile override; base true
   && CheckTileSizeRequirement(t, coord, &orientation)
   && CheckSpacingConditions(t, coord)
   && CheckPopulationConditions(t):                // count(class) < MaximumCount or MaximumCount == 0
     SpawnTile(coord, t, orientation); return true
```
- `CheckTileSizeRequirement`: dims = (Dimension.X, Dimension.Y), swapped if orientation ∈ {90,270}. If orientation < 0: options = {0,180} if fits unturned, + {90,270} if fits turned; orientation = random(options). Fit (`CheckSizeRequirement`) = every covered cell in map, unoccupied, and equivalent to the tile (Type, Number, Density, Path with cell 7→0 and tile Unspecified→None). 1×1 skips the check.
- `CheckSpacingConditions`: `MinimumSpacing > 0 && HasTileInRange(coord, MinimumSpacing, t)` → fail. `MaximumSpacing > 0 && count(kin) > 0 && !HasTileInRange(coord, MaximumSpacing + 1, t)` → fail. Kin = same class, or same Type if `TypeSpacing`. Range = Chebyshev square around coord, excluding coord.
- Weight [modern, assumed]: weighted random among same-size candidates (decompiled code had none: uniform shuffle).

### Escapes [`SpawnEscape`, `AEscapeTile::CheckSpawnCondition`]
```
for each escape to place (modern: 2 doors + hatch):
  for t in escapeTiles[type] (modern: priority order, appears = largest first):
    coords = shuffle(cells where Type/Density/Path equivalent, Number=-1)
    for c in coords: if !occupied(c) && AttemptSpawn([t], c): done
CheckSpawnCondition(c) -> orientation:
  E=(x+1,y) W=(x-1,y) S=(x,y+1) N=(x,y-1); playable = Type > Blocker; outside = missing or None
  if E,W are Blocker: S playable && N outside -> 0 ; N playable && S outside -> 180 ; else fail
  elif N,S are Blocker: E playable && W outside -> 270 ; W playable && E outside -> 90 ; else fail
  else fail
```
- [modern] Escape tiles: `00-Common/BP_BaseEscapeTile` (Dimension 1×1, MinimumSpacing 2, MaximumSpacing 5, `AvailableEscapeTypes [EscapeDoor]`), `BP_TL_Bd_Escape00` (Blocker, spacing 3/4), `BP_TL_St_16x32_Escape01` (1×2), realm ones (e.g. Eclipse 1×3..1×5).
- Gate actor: tile `ActorSpawner` whose `ActivatedSceneElement` lists an entry of `ProceduralGenerationData.EscapeTypeActors` (e.g. `BP_IND_Escape_01`, parent `BP_EscapeBase`). In escape tiles: spawner at (40.5, 0, 0), yaw −90. `BP_EscapeBase` has a native root; door collision panels at actor Y −420..−20 (center −220); switch ≈ (−390, −360).

### Variations [`SetupTileVariation`, `UActorVariationSpawner`]
- After `SpawnTile`, for each `UActorVariationSpawner` on the tile: spawn the actor of the `Variations` entry whose key == variation of the tile's top-left cell; none if no entry.

### Component placement rules (UE)
- Component world = relative transform × parent chain (SCS `ChildNodes`, or `ParentComponentOrVariableName` for inherited parents).
- Blueprint SCS root (first parentless `RootNodes` entry of the eldest blueprint, when no native `RootComponent`): stored relative location/rotation IGNORED on spawn. Native root: stored transform kept. Example: `BP_COM_ExitGate_01.Root` stores (−180, 600, 0), unused in game.
- Hidden: `bHiddenInGame` or `bVisible == false`.
