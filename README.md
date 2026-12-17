![DBD Procedural Planner](banner.png)

# DBD Procedural Planner

A tool for looking at and editing the procedural maps of Dead by Daylight. It reads the map layouts straight from your game files, shows them in 2D and in 3D with the game's own tiles, and lets you change them.

Version 1.1.0

## Getting started

1. Under **Game**, pick the game's `Paks` folder and its engine version. Add the AES key and a mappings file (`.usmap`) if your game version needs them.
2. Press **Load archives**. The game's maps appear under **Templates**.
3. Click a map to open it, or press **New map** to start from scratch.

When a mod's archive replaces a map, the map is listed once per archive, with the archive's name. The copy the game doesn't load is marked as overridden, and each copy opens its own file.

## Looking around

- **2D** shows every cell as a tile with an icon: buildings, forests, mazes, landmarks and border fences.
- **2D numbers** shows the raw values behind each cell.
- **3D** builds the map as a scene you can fly around. Tick **Game tiles** to see the real tiles of the game and their spawn points (generators, hooks, totems and so on). Leave it off for quick placeholder blocks.
- **Legacy tiles** matches tiles by the rules of old game versions (1.x, such as 1.6.2). Tick it when the archives you loaded are from such a version.
- **Clock** puts the hours 1 to 12 and the directions N, E, S and W around the map, the way competitive players call out positions. 12 o'clock is north.

## Editing

- Pick a tool on the right: **Stamps** place whole pieces (a main building, a shack, a forest…), the other tools change one detail of a cell.
- Left click paints and right click erases. Stamps are centered on the mouse, in 2D and 3D.
- Ctrl+click (or the **Select** tool) selects a cell and shows everything about it under **Details**. There you can also choose which game tile it gets.
- In 3D, dragging turns the camera, so it never paints by accident.
- Undo and redo work as usual (Ctrl+Z, Ctrl+Y).

## Saving your work

**Export…** offers two file types:

- **Planner project**: your map, to open again later with **Import…**.
- **Game package** (`.uasset` with its `.uexp`): the map written back into the game's own file, ready to pack into a mod. Size changes are included. If the game keeps its maps in IoStore form, the tool asks for the map's `.uasset` converted from it.

## How the game builds its maps

Is explained in [README_Tiles.md](README_Tiles.md).
