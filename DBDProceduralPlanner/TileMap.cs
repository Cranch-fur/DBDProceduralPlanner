using System;
using System.Collections.Generic;
using System.Linq;






namespace DBDProceduralPlanner
{
    /* Layer 0 of a tile map. The value the game reads is the tile index + 1, an empty cell is 0. */
    public enum TileType
    {
        None,
        Blocker,
        Any,
        Forest,
        Building,
        Maze,
        Landmark,
        Signature
    }






    /* Layer 1, its cells also hold the rotation in their flip flags. */
    public enum PathType
    {
        None,
        Straight,
        DeadEnd,
        Corner,
        Crossroads,
        TJunction,
        OrientationOnly,
        Unspecified,
        OrientedCrossroads
    }






    /* Layer 2. */
    public enum Density
    {
        Unspecified,
        Light,
        Moderate,
        Heavy,
        Empty
    }






    /* One layer of a tile map: the PackedTileIndex of every cell, row by row, and whether a tile set is painted there. */
    public sealed class TileLayer
    {
        /* PackedTileIndex of an empty cell. */
        public const int EmptyCell = -1;


        public string Name { get; set; }
        public int[] Cells { get; private set; }
        public bool[] Painted { get; private set; }


        public TileLayer(string name, int cellCount)
        {
            this.Name = name;
            this.Cells = Enumerable.Repeat(EmptyCell, cellCount).ToArray();
            this.Painted = new bool[cellCount];
        }


        public TileLayer Clone()
        {
            TileLayer copy = new TileLayer(this.Name, 0);
            copy.Cells = (int[])this.Cells.Clone();
            copy.Painted = (bool[])this.Painted.Clone();

            return copy;
        }


        public bool HasSameCells(TileLayer other)
        {
            return this.Cells.SequenceEqual(other.Cells) && this.Painted.SequenceEqual(other.Painted);
        }


        /* Keeps what fits, anchored to the top-left corner. */
        public void Resize(int oldWidth, int oldHeight, int newWidth, int newHeight)
        {
            int[] cells = Enumerable.Repeat(EmptyCell, newWidth * newHeight).ToArray();
            bool[] painted = new bool[newWidth * newHeight];

            for (int y = 0; y < Math.Min(oldHeight, newHeight); y++)
            {
                for (int x = 0; x < Math.Min(oldWidth, newWidth); x++)
                {
                    cells[y * newWidth + x] = this.Cells[y * oldWidth + x];
                    painted[y * newWidth + x] = this.Painted[y * oldWidth + x];
                }
            }

            this.Cells = cells;
            this.Painted = painted;
        }
    }






    /*
        * A Dead by Daylight level layout: a Paper2D tile map whose first four layers are Type, Path (+ rotation), Density and Number.
        * Layers are read by position, never by name, like the game does.
    */
    public sealed class TileMap
    {
        public const int TypeLayer = 0;
        public const int PathLayer = 1;
        public const int DensityLayer = 2;
        public const int NumberLayer = 3;

        /* An optional fifth layer: the tile variation (ETileVariation) the tile's ActorVariationSpawners spawn. Most maps have no such layer. */
        public const int VariationLayer = 4;
        public const int MinimumLayerCount = 4;

        /* Only the low 8 bits of a Number are read, so the highest is 256 and the last realm (26) has Numbers 251 - 256. */
        public const int MaximumNumber = 256;
        public const int MaximumRealm = 26;
        public const int NumbersPerRealm = 10;

        /* The game's tiles are 16 m squares (1600 Unreal units). The game has no fixed size limit; the planner stops at the float index limit. */
        public const int CellSizeMeters = 16;
        public const int MaximumSide = 4096;

        private static readonly string[] defaultLayerNames = new string[] { "Base", "Paths", "Types", "Numbers" };


        public string Name { get; set; }

        /* The package it was read from, e.g. "DeadByDaylight/Content/.../Completed/01-Industrial/Ind_CoalTower.uasset". Empty for a new map. */
        public string TemplatePath { get; set; } = "";

        /* The archive of that package when more than one has it (a map a mod replaces), empty otherwise; see TemplateInfo.Source. */
        public string TemplateSource { get; set; } = "";

        /*
            * The map's Draft switch: the level generation leaves a draft map out, it's only loaded on purpose, through DBD_BuildFromMap.
            * Kept as the package has it; a new map isn't one.
        */
        public bool IsDraft { get; set; }

        public int Width { get; private set; }
        public int Height { get; private set; }
        public List<TileLayer> Layers { get; private set; } = new List<TileLayer>();


        public TileMap(string name, int width, int height)
        {
            this.Name = name;
            this.Width = Math.Clamp(width, 1, MaximumSide);
            this.Height = Math.Clamp(height, 1, MaximumSide);

            for (int i = 0; i < MinimumLayerCount; i++)
                this.Layers.Add(new TileLayer(defaultLayerNames[i], this.Width * this.Height));
        }


        /* A map read from the game or a project file: the layers as they were stored, with empty ones added up to four. */
        public static TileMap FromLayers(string name, int width, int height, IEnumerable<TileLayer> layers)
        {
            TileMap map = new TileMap(name, width, height);
            map.Layers = layers.ToList();

            while (map.Layers.Count < MinimumLayerCount)
                map.Layers.Add(new TileLayer(defaultLayerNames[map.Layers.Count], map.Width * map.Height));

            return map;
        }


        public static string GetDefaultLayerName(int index)
        {
            return index < defaultLayerNames.Length ? defaultLayerNames[index] : "Extra";
        }


        public TileMap Clone()
        {
            TileMap copy = new TileMap(this.Name, this.Width, this.Height);
            copy.TemplatePath = this.TemplatePath;
            copy.TemplateSource = this.TemplateSource;
            copy.IsDraft = this.IsDraft;
            copy.Layers = this.Layers.Select(layer => layer.Clone()).ToList();

            return copy;
        }


        public bool HasSameCells(TileMap other)
        {
            if (other == null || this.Width != other.Width || this.Height != other.Height || this.Layers.Count != other.Layers.Count)
                return false;

            for (int i = 0; i < this.Layers.Count; i++)
            {
                if (this.Layers[i].HasSameCells(other.Layers[i]) == false)
                    return false;
            }

            return true;
        }


        public bool IsInside(int x, int y)
        {
            return x >= 0 && y >= 0 && x < this.Width && y < this.Height;
        }


        public void Resize(int newWidth, int newHeight)
        {
            newWidth = Math.Clamp(newWidth, 1, MaximumSide);
            newHeight = Math.Clamp(newHeight, 1, MaximumSide);

            foreach (TileLayer layer in this.Layers)
                layer.Resize(this.Width, this.Height, newWidth, newHeight);

            this.Width = newWidth;
            this.Height = newHeight;
        }






        /* As the game reads it: tile index + 1 for a painted cell. An empty cell keeps its raw index, which is -1 (read as 0) or 0. */
        public int GetLayerValue(int layer, int x, int y)
        {
            TileLayer tileLayer = this.Layers[layer];
            int index = y * this.Width + x;
            int packed = tileLayer.Cells[index];

            if (tileLayer.Painted[index])
                return (packed & 0xFF) + 1;

            return packed == TileLayer.EmptyCell ? 0 : packed & 0xFF;
        }


        private void SetLayerValue(int layer, int x, int y, int value, int flags)
        {
            TileLayer tileLayer = this.Layers[layer];
            int index = y * this.Width + x;

            tileLayer.Painted[index] = value > 0;
            tileLayer.Cells[index] = value > 0 ? ((value - 1) & 0xFF) | flags : TileLayer.EmptyCell;
        }


        /* Values the program doesn't know are kept as they are, these return them as None. */
        public TileType GetTileType(int x, int y)
        {
            int value = this.GetLayerValue(TypeLayer, x, y);
            return Enum.IsDefined(typeof(TileType), value) ? (TileType)value : TileType.None;
        }


        public void SetTileType(int x, int y, TileType type)
        {
            this.SetLayerValue(TypeLayer, x, y, (int)type, 0);
        }


        public PathType GetPath(int x, int y)
        {
            int value = this.GetLayerValue(PathLayer, x, y);
            return Enum.IsDefined(typeof(PathType), value) ? (PathType)value : PathType.None;
        }


        /* flags = PackedTileIndex >> 28: 0x6 is 270, 0xA is 90, 0xC is 180, anything else 0. -1 when the Path cell is empty (no constraint). */
        public int GetRotation(int x, int y)
        {
            TileLayer tileLayer = this.Layers[PathLayer];
            int index = y * this.Width + x;
            if (tileLayer.Painted[index] == false)
                return -1;

            switch ((tileLayer.Cells[index] >> 28) & 0xF)
            {
                case 0x6: return 270;
                case 0xA: return 90;
                case 0xC: return 180;
                default: return 0;
            }
        }


        public void SetPath(int x, int y, PathType path, int rotation)
        {
            this.SetLayerValue(PathLayer, x, y, (int)path, GetRotationFlags(rotation));
        }


        public Density GetDensity(int x, int y)
        {
            int value = this.GetLayerValue(DensityLayer, x, y);
            return Enum.IsDefined(typeof(Density), value) ? (Density)value : Density.Unspecified;
        }


        public void SetDensity(int x, int y, Density density)
        {
            this.SetLayerValue(DensityLayer, x, y, (int)density, 0);
        }


        public int GetNumber(int x, int y)
        {
            return this.GetLayerValue(NumberLayer, x, y);
        }


        /* The cell's tile variation: 0 None, 1 BlueTag, 2 PinkTag, 3 YellowTag, 4 GreenTag, 5 Empty; 0 when the map has no Variation layer. */
        public int GetVariation(int x, int y)
        {
            return this.Layers.Count > VariationLayer ? this.GetLayerValue(VariationLayer, x, y) : 0;
        }


        public void SetNumber(int x, int y, int number)
        {
            this.SetLayerValue(NumberLayer, x, y, Math.Clamp(number, 0, MaximumNumber), 0);
        }


        public void ClearCell(int x, int y)
        {
            for (int layer = 0; layer < this.Layers.Count; layer++)
                this.SetLayerValue(layer, x, y, 0, 0);
        }


        /* Every layer's raw packed value and painted flag for one cell, and writing them back (for the eyedropper & moving cells). */
        public int[] GetCellPacked(int x, int y)
        {
            int index = y * this.Width + x;
            int[] values = new int[this.Layers.Count];
            for (int layer = 0; layer < this.Layers.Count; layer++)
                values[layer] = this.Layers[layer].Cells[index];

            return values;
        }


        public bool[] GetCellPainted(int x, int y)
        {
            int index = y * this.Width + x;
            bool[] values = new bool[this.Layers.Count];
            for (int layer = 0; layer < this.Layers.Count; layer++)
                values[layer] = this.Layers[layer].Painted[index];

            return values;
        }


        public void SetCellPacked(int x, int y, int[] packed, bool[] painted)
        {
            int index = y * this.Width + x;
            for (int layer = 0; layer < this.Layers.Count; layer++)
            {
                this.Layers[layer].Cells[index] = packed != null && layer < packed.Length ? packed[layer] : TileLayer.EmptyCell;
                this.Layers[layer].Painted[index] = painted != null && layer < painted.Length && painted[layer];
            }
        }


        /* Restores every cell from a same-size snapshot, used while previewing a move. */
        public void CopyCellsFrom(TileMap source)
        {
            if (source == null || source.Width != this.Width || source.Height != this.Height || source.Layers.Count != this.Layers.Count)
                return;

            for (int layer = 0; layer < this.Layers.Count; layer++)
            {
                Array.Copy(source.Layers[layer].Cells, this.Layers[layer].Cells, this.Layers[layer].Cells.Length);
                Array.Copy(source.Layers[layer].Painted, this.Layers[layer].Painted, this.Layers[layer].Painted.Length);
            }
        }


        /* Moves the chosen cells by dx/dy cells, preserving all layers; cells left behind become empty. */
        public void MoveCells(IEnumerable<int> cells, int dx, int dy)
        {
            List<(int X, int Y, int[] Packed, bool[] Painted)> states = new List<(int X, int Y, int[] Packed, bool[] Painted)>();
            foreach (int cell in cells)
            {
                int x = cell % this.Width;
                int y = cell / this.Width;
                if (this.IsInside(x, y) == false)
                    continue;

                states.Add((x, y, this.GetCellPacked(x, y), this.GetCellPainted(x, y)));
            }

            foreach ((int X, int Y, int[] Packed, bool[] Painted) state in states)
                this.ClearCell(state.X, state.Y);

            foreach ((int X, int Y, int[] Packed, bool[] Painted) state in states)
            {
                int x = state.X + dx;
                int y = state.Y + dy;
                if (this.IsInside(x, y))
                    this.SetCellPacked(x, y, state.Packed, state.Painted);
            }
        }


        /* The game takes the highest realm found in the Numbers layer, 0 when there's none. */
        public int GetMapRealm()
        {
            int realm = 0;

            for (int y = 0; y < this.Height; y++)
            {
                for (int x = 0; x < this.Width; x++)
                    realm = Math.Max(realm, GetRealmOfNumber(this.GetNumber(x, y)));
            }

            return realm;
        }






        /* The editor's rotate and flip tools set these flags, the game turns them back into degrees. */
        private static int GetRotationFlags(int rotation)
        {
            switch (rotation)
            {
                case 90: return unchecked((int)(0xAu << 28));
                case 180: return unchecked((int)(0xCu << 28));
                case 270: return 0x6 << 28;
                default: return 0;
            }
        }


        /* Number 1 - 10 is realm 1, 11 - 20 realm 2 and so on. */
        public static int GetRealmOfNumber(int number)
        {
            return number <= 0 ? 0 : (number - 1) / NumbersPerRealm + 1;
        }


        public static int GetNumberForSlot(int realm, int slot)
        {
            return (realm - 1) * NumbersPerRealm + slot;
        }


        /* 1 - 10 within the realm. */
        public static int GetSlotOfNumber(int number)
        {
            return number <= 0 ? 0 : (number - 1) % NumbersPerRealm + 1;
        }


        /* The last realm only has room for slots 1 - 6, its 7 - 10 would go past Number 256. */
        public static bool IsSlotAvailable(int realm, int slot)
        {
            return GetNumberForSlot(realm, slot) <= MaximumNumber;
        }
    }
}
