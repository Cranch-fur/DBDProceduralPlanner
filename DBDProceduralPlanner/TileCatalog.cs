using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Text.RegularExpressions;






namespace DBDProceduralPlanner
{
    /*
        * One tile blueprint of Blueprints/Tiles/<Number>-<Name>/, described by the properties its class default object sets.
        * The realm comes from the folder number, Number is only the slot inside that realm.
    */
    public sealed class TileInfo
    {
        /* The package, e.g. "DeadByDaylight/Content/Blueprints/Tiles/01-Industrial/BP_TL_Fr_16x16_HD01.uasset". */
        public string PackagePath { get; set; } = "";

        /* The package name, e.g. "BP_TL_Fr_16x16_HD01". */
        public string Name { get; set; } = "";

        /* Its folder, e.g. "01-Industrial". */
        public string Folder { get; set; } = "";

        public int Realm { get; set; }
        public int Slot { get; set; }

        /* Number as the tile stores it, before it's split into realm and slot. */
        public int Number { get; set; }

        public TileType Type { get; set; } = TileType.None;
        public PathType Path { get; set; } = PathType.None;
        public Density Density { get; set; } = Density.Unspecified;

        /* The values as the game names them, e.g. "Forest", shown as they are so a name the planner doesn't know still shows up. */
        public string TypeName { get; set; } = "";
        public string PathName { get; set; } = "";
        public string DensityName { get; set; } = "";
        public string BasementType { get; set; } = "";

        /* Dimension: cells along the tile's own X (east at 0°) and Y (south at 0°). */
        public int Width { get; set; } = 1;
        public int Height { get; set; } = 1;

        /* Weight isn't stored when it's left at the default of the native Tile class, which isn't known: such tiles count as 1. */
        public float Weight { get; set; } = 1f;
        public bool HasWeight { get; set; }
        public int MaximumCount { get; set; }

        /*
            * Spacing, in cells around the tile's top-left cell, counted against tiles of the same blueprint or, with TypeSpacing, of the same Type:
            * none may be within MinimumSpacing; once there is one, the next must be within MaximumSpacing + 1 of one. 0 sets no rule.
        */
        public int MinimumSpacing { get; set; }
        public int MaximumSpacing { get; set; }
        public bool TypeSpacing { get; set; }

        /*
            * A tile of the common theme (00-Common), which the game loads for every map besides the map's own realm. Its Realm is the common
            * theme's number when ProceduralGenerationData names it, 0 otherwise.
        */
        public bool IsCommon { get; set; }

        /*
            * A stand-in tile (the PlaceHolder switch): it fits any cell of its Type, whatever the cell's Number, Density and Path, and the game
            * only takes it when no other tile fits, as FSortForBiggestSize puts it behind all of them.
        */
        public bool IsPlaceHolder { get; set; }

        /*
            * A border tile (the game's BorderTile class, which has the Borders list): its fence arms join the border tiles beside it, so it's never
            * turned at random: ABorderTile::CheckSpawnCondition keeps it at 0° when the cell gives no rotation.
        */
        public bool IsBorderTile { get; set; }


        /* A main building: the one with the basement under it. A map has one, so each main building tile is used at most once. */
        public bool IsMainBuilding
        {
            get { return this.BasementType.IndexOf("MainBuilding", StringComparison.OrdinalIgnoreCase) >= 0; }
        }


        /* How often the tile may appear on one map: its MaximumCount, once for a main building, no limit when neither says. */
        public int UseLimit
        {
            get
            {
                int limit = this.MaximumCount > 0 ? this.MaximumCount : int.MaxValue;
                return this.IsMainBuilding ? Math.Min(limit, 1) : limit;
            }
        }


        /* An escape tile, the border tile with the exit gate (BP_TL_Bd_Escape01): the game places exactly two of them. */
        public bool IsExit
        {
            get { return this.Name.IndexOf("Escape", StringComparison.OrdinalIgnoreCase) >= 0; }
        }


        public override string ToString()
        {
            return this.Name;
        }
    }






    /* Cells the game fills with one tile: a structure piece, or a single cell of anything else. */
    public sealed class TileGroup
    {
        /* Indices, y * width + x. */
        public List<int> Cells { get; private set; } = new List<int>();

        /* The rectangle around the cells. */
        public int X { get; set; }
        public int Y { get; set; }
        public int Width { get; set; } = 1;
        public int Height { get; set; } = 1;

        /* The cell's rotation, 0, 90, 180 or 270, clockwise seen from above. */
        public int Rotation { get; set; }

        /* Whether the cell sets the rotation (it has a path); without one the game turns the tile at random, whichever ways it fits. */
        public bool IsRotationFixed { get; set; }

        /* What the top-left cell asks for: the game turns straight paths and crossroads further at random. */
        public PathType Path { get; set; } = PathType.None;
        public TileType Type { get; set; } = TileType.None;

        public List<TileInfo> Candidates { get; private set; } = new List<TileInfo>();

        /* Whether the cells ask for a tile at all: they have a Type. A cell without a Number takes any of the map's realm. */
        public bool AsksForTile { get; set; }


        /*
            * The rotation a tile is placed with, as the game turns it (CheckPathTileRotation, CheckTileSizeRequirement):
            * - A cell without a path: any way the tile still covers the group's rectangle, at random (a square tile any quarter, a long one
            *   either end).
            * - A cell with a path: its rotation, then crossroads a further random quarter (square tiles) and straight paths a random half turn,
            *   except on a Blocker.
            * A tile that only fits the rectangle turned the other way is turned a quarter more. The seed keeps the turn the same until a re-roll.
        */
        public int GetRotationFor(TileInfo tile, int seed)
        {
            bool fitsTurned = tile.Width == this.Height && tile.Height == this.Width;
            bool fitsStraight = tile.Width == this.Width && tile.Height == this.Height;
            int turns = (int)(Hash(this.Cells.Count > 0 ? this.Cells[0] : 0, seed ^ 0x2F6B1D) * 4) % 4;

            if (this.IsRotationFixed == false)
            {
                if (tile.IsBorderTile && fitsStraight)
                    return 0;

                if (fitsStraight && fitsTurned)
                    return turns * 90;

                return (fitsStraight ? 0 : 90) + (turns % 2) * 180;
            }

            int rotation = this.Rotation;
            bool isTurned = (rotation / 90) % 2 == 1;
            if ((isTurned && fitsStraight && fitsTurned == false) || (isTurned == false && fitsTurned && fitsStraight == false))
                rotation += 90;

            if (this.Path == PathType.Crossroads && fitsStraight && fitsTurned)
                rotation += turns * 90;
            else if (this.Path == PathType.Straight && this.Type != TileType.Blocker)
                rotation += (turns % 2) * 180;

            return rotation % 360;
        }


        /*
            * One candidate, picked by Weight. The same seed always picks the same tile for the same group, so the 3D view only changes
            * when the map does or when the user asks for another roll.
        */
        public TileInfo Pick(int seed)
        {
            return this.Pick(seed, null);
        }


        /* The same, among the candidates allowed passes; all of them when it passes none. */
        public TileInfo Pick(int seed, Func<TileInfo, bool> allowed)
        {
            List<TileInfo> candidates = allowed == null ? this.Candidates : this.Candidates.Where(allowed).ToList();
            if (candidates.Count == 0)
                candidates = this.Candidates;

            if (candidates.Count == 0)
                return null;

            double total = candidates.Sum(tile => (double)Math.Max(0f, tile.Weight));
            double roll = Hash(this.Cells[0], seed) * (total > 0 ? total : candidates.Count);

            foreach (TileInfo tile in candidates)
            {
                roll -= total > 0 ? Math.Max(0f, tile.Weight) : 1.0;
                if (roll < 0)
                    return tile;
            }

            return candidates[candidates.Count - 1];
        }


        /* A number from 0 to 1 that looks random but is always the same for the same cell and seed. */
        internal static double Hash(int cell, int seed)
        {
            unchecked
            {
                uint hash = (uint)(cell * 73856093) ^ (uint)(seed * 19349663) ^ 0x9E3779B9u;
                hash ^= hash >> 16;
                hash *= 0x7FEB352Du;
                hash ^= hash >> 15;
                hash *= 0x846CA68Bu;
                hash ^= hash >> 16;
                return (hash & 0xFFFFFF) / (double)0x1000000;
            }
        }
    }






    /* The tile groups of a map and, for every cell, its group. */
    public sealed class TileMatches
    {
        public List<TileGroup> Groups { get; private set; } = new List<TileGroup>();
        public int[] GroupOfCell { get; private set; }

        /* The catalog the groups were found with, for covering a group again with smaller tiles (see TileCatalog.Split). */
        public TileCatalog Catalog { get; set; }


        public TileMatches(int cellCount)
        {
            this.GroupOfCell = Enumerable.Repeat(-1, cellCount).ToArray();
        }


        /* Null for a cell outside the map. */
        public TileGroup GetGroup(TileMap map, int x, int y)
        {
            if (map.IsInside(x, y) == false)
                return null;

            int index = this.GroupOfCell[y * map.Width + x];
            return index < 0 ? null : this.Groups[index];
        }


        /* A cell that asks for a tile no tile of the game fits. */
        public bool IsUnmatched(int cell)
        {
            int index = cell >= 0 && cell < this.GroupOfCell.Length ? this.GroupOfCell[cell] : -1;
            return index >= 0 && this.Groups[index].AsksForTile && this.Groups[index].Candidates.Count == 0;
        }


        public int UnmatchedCount
        {
            get { return this.Groups.Where(group => group.AsksForTile && group.Candidates.Count == 0).Sum(group => group.Cells.Count); }
        }
    }






    /*
        * Every tile of the game, and which of them fit a cell of a map. A tile fits when it comes from the realm folder of the cell's Number,
        * sets the same slot, Type and Path, the same Density when both name one, and every cell it covers asks for the same.
    */
    public sealed class TileCatalog
    {
        /* ".../Tiles/01-Industrial/BP_TL_Fr_16x16_HD01.uasset", in the base game or a realm plugin, subfolders allowed. */
        private static readonly Regex tilePackage = new Regex(@"/Tiles/(?<folder>(?<realm>\d+)-[^/]+)/(?:[^/]+/)*(?<name>BP_[^/]+)\.uasset$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        private readonly List<TileInfo> tiles;

        /* Tiles by realm: a cell only ever takes tiles of the realm its Number (or the map) points to, and the common ones. */
        private readonly Dictionary<int, List<TileInfo>> tilesByRealm;
        private readonly List<TileInfo> commonTiles;


        public IReadOnlyList<TileInfo> Tiles
        {
            get { return this.tiles; }
        }


        /* The tiles of a realm, for telling the user what a realm has when nothing fits. */
        public IEnumerable<TileInfo> GetRealmTiles(int realm)
        {
            return this.tiles.Where(tile => tile.Realm == realm);
        }


        /* Packages that couldn't be read or aren't tiles. */
        public int SkippedCount { get; private set; }


        /*
            * Old game versions (DBD 1.x, engine 4.13) compare a tile's Number with the cell's as they are, and only load the map's own realm and
            * the common tiles. Newer ones keep realm tiles numbered by their slot within the realm (1 - 10), the cell by the full Number.
            * Set by the Legacy tiles switch; matches found before it changed are found again.
        */
        public bool IsLegacy { get; set; }


        public TileCatalog(IEnumerable<TileInfo> tiles, int skippedCount)
        {
            this.tiles = tiles.OrderBy(tile => tile.Realm).ThenBy(tile => tile.Slot).ThenBy(tile => tile.Name, StringComparer.OrdinalIgnoreCase).ToList();
            this.tilesByRealm = this.tiles.GroupBy(tile => tile.Realm).ToDictionary(group => group.Key, group => group.ToList());
            this.commonTiles = this.tiles.Where(tile => tile.IsCommon).ToList();
            this.SkippedCount = skippedCount;
        }


        /*
            * Whether a package looks like a tile of a numbered realm folder, and that folder. 00-Common counts too (realm 0): the game loads its
            * tiles for every map.
        */
        public static bool IsTilePackage(string path, out string folder, out int realm, out string name)
        {
            folder = "";
            realm = 0;
            name = "";

            Match match = tilePackage.Match(path.Replace('\\', '/'));
            if (match.Success == false || int.TryParse(match.Groups["realm"].Value, out realm) == false || realm < 0)
                return false;

            folder = match.Groups["folder"].Value;
            name = match.Groups["name"].Value;
            return true;
        }


        /* "ETileType::Forest" is "Forest". */
        public static string GetEnumValueName(string text)
        {
            if (string.IsNullOrEmpty(text))
                return "";

            int separator = text.LastIndexOf("::", StringComparison.Ordinal);
            return separator >= 0 ? text.Substring(separator + 2) : text;
        }


        /* The game's ETileType names, with the names the tiles' file prefixes suggest for the same thing. */
        public static TileType ParseTileType(string name)
        {
            TileType type;
            if (Enum.TryParse(name, true, out type) && Enum.IsDefined(typeof(TileType), type))
                return type;

            switch (name.ToLowerInvariant())
            {
                case "box":
                case "wall":
                    return TileType.Maze;
                case "hill":
                    return TileType.Landmark;
                case "border":
                case "fence":
                    return TileType.Blocker;
                case "structure":
                case "main":
                    return TileType.Building;
                case "unique":
                    return TileType.Signature;
                default:
                    return TileType.None;
            }
        }


        public static PathType ParsePath(string name)
        {
            PathType path;
            return name.Length > 0 && Enum.TryParse(name, true, out path) && Enum.IsDefined(typeof(PathType), path) ? path : PathType.None;
        }


        public static Density ParseDensity(string name)
        {
            Density density;
            return name.Length > 0 && Enum.TryParse(name, true, out density) && Enum.IsDefined(typeof(Density), density) ? density : Density.Unspecified;
        }






        /*
            * The groups of a map and the tiles that fit each of them, filled the way the game's ProceduralLevelBuilder fills its matrix:
            * cell by cell in reading order, each cell not yet covered by a tile takes the largest tile that fits with that cell as its top-left
            * corner. A tile fits when every cell it covers is free and asks for what the tile is (see IsCellMatch). A cell with a path has a
            * rotation, and the tile is laid the way that rotation says; a cell without one takes the tile either way round, the game picks one at
            * random, the planner lays it the straight way when that fits.
            *
            * The group holds every tile of that size that fits there; which of them is drawn is the pick (by Weight). A cell no tile fits is a
            * group of its own, with none.
        */
        public TileMatches FindMatches(TileMap map)
        {
            TileMatches matches = new TileMatches(map.Width * map.Height);
            matches.Catalog = this;
            int width = map.Width;
            int mapRealm = map.GetMapRealm();
            bool[] covered = new bool[map.Width * map.Height];

            for (int cell = 0; cell < covered.Length; cell++)
            {
                if (covered[cell])
                    continue;

                TileGroup group = this.CoverFrom(map, cell % width, cell / width, mapRealm, covered);
                foreach (int groupCell in group.Cells)
                    covered[groupCell] = true;

                AddGroup(matches, group);
            }

            return matches;
        }


        private static void AddGroup(TileMatches matches, TileGroup group)
        {
            int groupIndex = matches.Groups.Count;
            matches.Groups.Add(group);
            foreach (int cell in group.Cells)
                matches.GroupOfCell[cell] = groupIndex;
        }


        /*
            * The group's cells covered again, as if none of its tiles were there: the game moves on to smaller tiles when every tile of the largest
            * size is used up or too close to its kind (AttemptSpawn), and fills the cells left over from where they come in reading order.
            * Empty when the group is a single cell or no smaller tile fits.
        */
        public List<TileGroup> Split(TileMap map, TileGroup group)
        {
            int area = group.Width * group.Height;
            if (area <= 1)
                return new List<TileGroup>();

            List<TileGroup> parts = this.Cover(map, group.Cells, area);
            return parts.Any(part => part.Candidates.Count > 0) ? parts : new List<TileGroup>();
        }


        /*
            * Some cells covered on their own, in reading order, the rest of the map left alone: what's left of a group when an escape tile
            * takes some of its cells. Only tiles smaller than areaBelow, int.MaxValue for any.
        */
        public List<TileGroup> Cover(TileMap map, IEnumerable<int> cells, int areaBelow)
        {
            List<TileGroup> parts = new List<TileGroup>();
            int mapRealm = map.GetMapRealm();
            bool[] covered = Enumerable.Repeat(true, map.Width * map.Height).ToArray();
            List<int> ordered = cells.OrderBy(index => index).ToList();
            foreach (int cell in ordered)
                covered[cell] = false;

            foreach (int cell in ordered)
            {
                if (covered[cell])
                    continue;

                TileGroup part = this.CoverFrom(map, cell % map.Width, cell / map.Width, mapRealm, covered, areaBelow);
                foreach (int partCell in part.Cells)
                    covered[partCell] = true;

                parts.Add(part);
            }

            return parts;
        }


        /* The escape tiles the game has for a map: its realm's and the common ones, the largest first, as the game tries them. */
        public List<TileInfo> GetEscapeTiles(int mapRealm)
        {
            return this.tiles.Where(tile => tile.IsExit && (tile.IsCommon || tile.Realm == mapRealm))
                .OrderByDescending(tile => tile.Width * tile.Height).ThenBy(tile => tile.Name, StringComparer.OrdinalIgnoreCase).ToList();
        }


        /*
            * Where AEscapeTile::CheckSpawnCondition lets an escape tile go, and how it turns it: the cell's two neighbors along the wall are
            * Blocker cells, one neighbor across it is playable (Any or a real piece) and the other outside (off the map or empty). The tile is
            * turned so the playable side is in front of the gate: 0° when it's south, 180° north, 270° east, 90° west. -1 anywhere else, so
            * never on a corner.
        */
        public static int GetEscapeRotation(TileMap map, int x, int y)
        {
            bool isWallAlongX = IsBlocker(map, x + 1, y) && IsBlocker(map, x - 1, y);
            bool isWallAlongY = IsBlocker(map, x, y + 1) && IsBlocker(map, x, y - 1);

            if (isWallAlongX)
            {
                if (IsPlayable(map, x, y + 1) && IsOutside(map, x, y - 1))
                    return 0;
                if (IsPlayable(map, x, y - 1) && IsOutside(map, x, y + 1))
                    return 180;
                return -1;
            }

            if (isWallAlongY)
            {
                if (IsPlayable(map, x + 1, y) && IsOutside(map, x - 1, y))
                    return 270;
                if (IsPlayable(map, x - 1, y) && IsOutside(map, x + 1, y))
                    return 90;
            }

            return -1;
        }


        private static bool IsBlocker(TileMap map, int x, int y)
        {
            return map.IsInside(x, y) && map.GetTileType(x, y) == TileType.Blocker;
        }


        private static bool IsPlayable(TileMap map, int x, int y)
        {
            return map.IsInside(x, y) && map.GetTileType(x, y) > TileType.Blocker;
        }


        private static bool IsOutside(TileMap map, int x, int y)
        {
            return map.IsInside(x, y) == false || map.GetTileType(x, y) == TileType.None;
        }


        /*
            * An escape tile placed as SpawnEscape places it: from the cell as its top-left corner, turned as GetEscapeRotation says, every cell
            * it covers free and asking for what the tile is (any Number). Null when it can't go there.
        */
        public TileGroup PlaceEscape(TileMap map, TileInfo tile, int x, int y, bool[] covered)
        {
            int rotation = GetEscapeRotation(map, x, y);
            if (rotation < 0)
                return null;

            bool isTurned = rotation == 90 || rotation == 270;
            Size size = isTurned ? new Size(tile.Height, tile.Width) : new Size(tile.Width, tile.Height);
            if (IsFree(map, x, y, size, tile, map.GetMapRealm(), covered) == false)
                return null;

            TileGroup group = new TileGroup();
            group.X = x;
            group.Y = y;
            group.Width = size.Width;
            group.Height = size.Height;
            group.Rotation = rotation;
            group.IsRotationFixed = true;
            group.Type = map.GetTileType(x, y);
            group.AsksForTile = true;
            for (int row = y; row < y + size.Height; row++)
            {
                for (int column = x; column < x + size.Width; column++)
                    group.Cells.Add(row * map.Width + column);
            }

            group.Candidates.Add(tile);
            return group;
        }


        /* The group starting at a cell: the largest tile that fits from there, with every tile of that size that fits the same way, or the cell alone. */
        private TileGroup CoverFrom(TileMap map, int x, int y, int mapRealm, bool[] covered)
        {
            return this.CoverFrom(map, x, y, mapRealm, covered, int.MaxValue);
        }


        /* The same, with tiles smaller than the given area only. */
        private TileGroup CoverFrom(TileMap map, int x, int y, int mapRealm, bool[] covered, int areaBelow)
        {
            int width = map.Width;
            int cellRotation = map.GetRotation(x, y);

            TileGroup group = new TileGroup();
            group.X = x;
            group.Y = y;
            group.Rotation = Math.Max(0, cellRotation);
            group.IsRotationFixed = cellRotation >= 0;
            group.Path = map.GetPath(x, y);
            group.Type = map.GetTileType(x, y);
            group.AsksForTile = group.Type != TileType.None;

            List<TileInfo> fitting = group.AsksForTile ? this.FindCandidates(map, x, y, mapRealm).ToList() : new List<TileInfo>();
            bool isTurned = (group.Rotation / 90) % 2 == 1;
            int bestArea = 0;
            Size bestSize = new Size(1, 1);
            List<TileInfo> best = new List<TileInfo>();

            /*
                * Escape tiles aren't in the game's tile bank: they don't shape groups, SpawnEscape places them (see PlaceEscape).
                * Stand-in tiles only when no other tile fits, as the game sorts them behind all others.
            */
            foreach (bool isPlaceHolder in new bool[] { false, true })
            {
                if (best.Count > 0)
                    break;

                foreach (TileInfo tile in fitting.Where(candidate => candidate.IsExit == false && candidate.IsPlaceHolder == isPlaceHolder && candidate.Width * candidate.Height < areaBelow).OrderByDescending(candidate => candidate.Width * candidate.Height))
                {
                    int area = tile.Width * tile.Height;
                    if (area < bestArea)
                        break;

                    /* The way the cell's rotation lays the tile; without a rotation, straight first, then turned. */
                    Size straight = new Size(tile.Width, tile.Height);
                    Size turned = new Size(tile.Height, tile.Width);
                    Size[] sizes = group.IsRotationFixed ? new Size[] { isTurned ? turned : straight } : new Size[] { straight, turned };
                    foreach (Size size in sizes)
                    {
                        if (bestArea > 0 && size != bestSize)
                            continue;

                        if (IsFree(map, x, y, size, tile, mapRealm, covered) == false)
                            continue;

                        bestArea = area;
                        bestSize = size;
                        best.Add(tile);
                        break;
                    }
                }
            }

            group.Width = bestSize.Width;
            group.Height = bestSize.Height;
            for (int row = y; row < y + group.Height; row++)
            {
                for (int column = x; column < x + group.Width; column++)
                    group.Cells.Add(row * width + column);
            }

            /* Escape tiles of the same shape stay in the list, so one can still be picked here by hand. */
            group.Candidates.AddRange(best);
            foreach (TileInfo tile in fitting.Where(candidate => candidate.IsExit && candidate.Width * candidate.Height == group.Width * group.Height))
            {
                Size straight = new Size(tile.Width, tile.Height);
                Size turned = new Size(tile.Height, tile.Width);
                if ((straight == bestSize || turned == bestSize) && IsFree(map, x, y, bestSize, tile, mapRealm, covered))
                    group.Candidates.Add(tile);
            }

            return group;
        }


        /* Whether every cell of the rectangle is on the map, not covered by another tile yet, and asks for what the tile is. */
        private bool IsFree(TileMap map, int x, int y, Size size, TileInfo tile, int mapRealm, bool[] covered)
        {
            for (int row = y; row < y + size.Height; row++)
            {
                for (int column = x; column < x + size.Width; column++)
                {
                    if (map.IsInside(column, row) == false || covered[row * map.Width + column])
                        return false;

                    if (IsCellMatch(map, column, row, tile, mapRealm) == false)
                        return false;
                }
            }

            return true;
        }


        /* The tiles that fit what a cell asks for, whatever their size. */
        private IEnumerable<TileInfo> FindCandidates(TileMap map, int x, int y, int mapRealm)
        {
            int number = map.GetNumber(x, y);
            int realm = number > 0 && this.IsLegacy == false ? TileMap.GetRealmOfNumber(number) : mapRealm;
            if (realm <= 0)
                yield break;

            /* The realm's own tiles, then the common ones the game loads for every map. */
            List<TileInfo> realmTiles;
            if (this.tilesByRealm.TryGetValue(realm, out realmTiles) == false)
                realmTiles = new List<TileInfo>();

            foreach (TileInfo tile in realmTiles.Concat(this.commonTiles.Where(common => common.Realm != realm)))
            {
                if (IsCellMatch(map, x, y, tile, mapRealm))
                    yield return tile;
            }
        }


        /*
            * Whether a cell asks for what a tile is, as the game's FTileProperties::EquivalentProperties and CheckSizeRequirement decide it:
            * - Type: the same, or the cell is Any and the tile is Any or a real piece (Forest, Building, Maze, Landmark, Signature), never a Blocker.
            * - Number: the same, unless the cell has none (0), which takes any Number of the map's realm, or the tile stores -1. An escape tile
            *   takes any Number (SpawnEscape matches it with -1). Legacy versions compare the Numbers as they are (see IsLegacy); newer ones
            *   take a realm tile's Number as its slot within the realm, and a common tile only by -1 or a cell without a Number.
            * - Density: the same, unless either is Unspecified.
            * - Path: the same, Unspecified counting as None on both sides and Orientation only as None on the cell (it only turns the tile).
            *   Oriented crossroads (newer than that code) is taken to ask for crossroads.
        */
        private bool IsCellMatch(TileMap map, int x, int y, TileInfo tile, int mapRealm)
        {
            TileType type = map.GetTileType(x, y);
            if (type == TileType.None)
                return false;

            if (type == TileType.Any ? (tile.Type == TileType.Any || tile.Type >= TileType.Forest) == false : tile.Type != type)
                return false;

            /* A stand-in skips the other checks (EquivalentProperties with placeHolder set). */
            if (tile.IsPlaceHolder)
                return tile.IsCommon || tile.Realm == mapRealm;

            int number = map.GetNumber(x, y);
            bool isAnyNumber = tile.Number < 0 || tile.IsExit;
            if (this.IsLegacy)
            {
                /* The map's realm and the common tiles are all that's loaded; a cell with a Number takes the tiles storing that very Number. */
                if (tile.IsCommon == false && tile.Realm != mapRealm)
                    return false;

                if (number > 0 && isAnyNumber == false && tile.Number != number)
                    return false;
            }
            else if (number > 0)
            {
                if (isAnyNumber == false && (tile.Realm != TileMap.GetRealmOfNumber(number) || tile.Slot != TileMap.GetSlotOfNumber(number)))
                    return false;

                if (isAnyNumber && tile.IsCommon == false && tile.Realm != TileMap.GetRealmOfNumber(number))
                    return false;
            }
            else if (tile.IsCommon == false && tile.Realm != mapRealm)
            {
                return false;
            }

            Density density = map.GetDensity(x, y);
            if (density != Density.Unspecified && tile.Density != Density.Unspecified && tile.Density != density)
                return false;

            return GetMatchedPath(map.GetPath(x, y), true) == GetMatchedPath(tile.Path, false);
        }


        /* The path a cell or a tile is compared by. */
        private static PathType GetMatchedPath(PathType path, bool isCell)
        {
            switch (path)
            {
                case PathType.Unspecified:
                    return PathType.None;
                case PathType.OrientationOnly:
                    return isCell ? PathType.None : path;
                case PathType.OrientedCrossroads:
                    return PathType.Crossroads;
                default:
                    return path;
            }
        }
    }
}
