![DBD Procedural Planner](banner.png)

# DBD Procedural Planner

A tool for browsing and editing the procedural maps of Dead by Daylight using the files already on your computer. It reads each map straight from the game's archives and shows it in 2D or 3D with the game's own tiles, so you can inspect an existing layout, change it and save it back.

## Getting started

**Point the tool at your game.** Open the **Game** section and choose the game's `Paks` folder and engine version. Add the AES key and a mappings file (`.usmap`) if your version needs them.

**Load the maps.** Press **Load archives**, and the maps found in the archives will appear under **Templates**. Click one to open it, or press **New map** to start from a blank layout.

If a mod archive replaces a map, the same map appears once for each archive that contains it, with the archive's name next to it. The copy the game doesn't load is marked as overridden, and each copy opens its own file.

## Looking around

There are three ways to view a map:

| View | What it shows |
| --- | --- |
| **2D** | Every cell as a tile with an icon for its type: buildings, forests, mazes, landmarks and border fences. |
| **2D numbers** | The raw values stored in each cell. |
| **3D** | The map as a scene you can fly around. Turn on **Game tiles** to see the real tiles and their spawn points (generators, hooks, totems and so on), or leave it off for quick placeholder blocks. |

In 2D, **Auto scale** shrinks the map to fit the view. Turn it off to pick a fixed scale or type your own, and scroll bars appear when the map no longer fits.

A few switches change how the map is read. **Legacy tiles** matches tiles using the rules of older game versions (such as 1.6.2), so tick it when your archives come from one of those builds. **Clock** puts the hours 1 to 12 and the directions N, E, S and W around the map, the way players call out positions in a match — 12 o'clock is north.

## Editing

Pick a tool on the right to start editing. **Stamps** place whole pieces such as a main building, a shack or a forest, while the other tools change one detail of a cell.

| Action | What it does |
| --- | --- |
| Left click / right click | Paint / erase a cell; stamps are centered on the mouse in both 2D and 3D. |
| Ctrl+click or **Select** | Select a cell and show everything about it under **Details**, where you can also choose which game tile it gets. |
| Drag in 3D | Turns the camera instead of painting, so you won't change anything by accident. |
| Ctrl+Z / Ctrl+Y | Undo / redo. |

The **Map** section shows the map's size in meters and, for maps opened from the archives, the weight of its package files. Changing the width or height and pressing **Resize** keeps existing cells anchored to the top-left corner.

> **Large maps:** the planner warns when a map grows past the usual sizes — very large maps can be hard on memory and performance.

## Saving your work

**Export…** offers two file types:

| Format | Best for |
| --- | --- |
| **Planner project** | Saving your map so you can open it again later with **Import…**. |
| **Game package** (`.uasset` + `.uexp`) | Writing the map back into the game's own file, ready to pack into a mod; includes any size changes. |

If the game keeps its maps in IoStore form, the tool will ask for the map's `.uasset` converted from it.

## How the game builds its maps

This is explained in [README_Tiles.md](README_Tiles.md).
