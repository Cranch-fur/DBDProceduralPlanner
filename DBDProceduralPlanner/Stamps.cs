using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;






namespace DBDProceduralPlanner
{
    /* What a stamp places, whatever realm it's used in. */
    public enum StampKind
    {
        MainBuilding,
        Shack,
        Landmark,
        Maze,
        Forest,
        Border,
        Signature,
        Any,
        Clear
    }






    /* A ready-made piece of a level: the kind of piece, and the values the planner paints for it when the game's tiles can't tell. */
    public sealed class Stamp
    {
        /* Localization key of its name. */
        public string NameKey { get; private set; }
        public TileIcon Icon { get; private set; }
        public StampKind Kind { get; private set; }

        /* None: the stamp clears every layer. */
        public TileType Type { get; private set; }

        /* The slot (Number = (realm - 1) * 10 + slot) and footprint used without the game's tiles. */
        public int Slot { get; private set; }
        public int Width { get; private set; }
        public int Height { get; private set; }


        public Stamp(string nameKey, TileIcon icon, StampKind kind, TileType type, int slot, int width, int height)
        {
            this.NameKey = nameKey;
            this.Icon = icon;
            this.Kind = kind;
            this.Type = type;
            this.Slot = slot;
            this.Width = width;
            this.Height = height;
        }
    }






    /* What a stamp paints in one realm: the Type, slot and Path one of the game's tiles asks for, or the stamp's own guess. */
    public sealed class StampRecipe
    {
        public TileType Type { get; set; }
        public int Slot { get; set; }
        public PathType Path { get; set; } = PathType.None;

        /* The footprint at 0°. */
        public int Width { get; set; } = 1;
        public int Height { get; set; } = 1;

        /* The game tile the values come from, null when they're the stamp's guess (the archives aren't loaded, or the realm has no such tile). */
        public TileInfo Tile { get; set; }


        /* A stamp with a path is laid the way the brush is turned: a quarter turn swaps its sides. */
        public Size GetFootprint(int rotation)
        {
            bool isTurned = this.Path != PathType.None && (rotation / 90) % 2 == 1;
            return isTurned ? new Size(this.Height, this.Width) : new Size(this.Width, this.Height);
        }
    }






    public static class Stamps
    {
        /*
            * The guesses used without the game's tiles follow Ind_CoalTower: 2 is the 2 x 2 main building, 1 the shack, 6 the Blocker border,
            * 5 the landmark and the Forest and Maze filler. Signature and Any have no official example. Other realms use other slots, which is why
            * a stamp takes its values from the game's tiles whenever they're loaded.
        */
        private static readonly Stamp[] stamps = new Stamp[]
        {
            new Stamp("StampMainBuilding", TileIcon.Building, StampKind.MainBuilding, TileType.Building, 2, 2, 2),
            new Stamp("StampShack", TileIcon.Cabin, StampKind.Shack, TileType.Building, 1, 1, 1),
            new Stamp("StampLandmark", TileIcon.Flag, StampKind.Landmark, TileType.Landmark, 5, 1, 1),
            new Stamp("StampMaze", TileIcon.Maze, StampKind.Maze, TileType.Maze, 5, 1, 1),
            new Stamp("StampForest", TileIcon.Tree, StampKind.Forest, TileType.Forest, 5, 1, 1),
            new Stamp("StampBorder", TileIcon.Fence, StampKind.Border, TileType.Blocker, 6, 1, 1),
            new Stamp("StampSignature", TileIcon.Star, StampKind.Signature, TileType.Signature, 3, 1, 1),
            new Stamp("StampAny", TileIcon.Any, StampKind.Any, TileType.Any, 5, 1, 1),
            new Stamp("StampClear", TileIcon.Eraser, StampKind.Clear, TileType.None, 0, 1, 1)
        };


        public static IReadOnlyList<Stamp> All
        {
            get { return stamps; }
        }


        /* The stamp that places a piece of this Type and size: a lone Building cell is the shack, a larger one the main building. */
        public static Stamp Find(TileType type, int cellCount)
        {
            if (type == TileType.None)
                return null;

            if (type == TileType.Building)
                return stamps.First(stamp => stamp.Kind == (cellCount > 1 ? StampKind.MainBuilding : StampKind.Shack));

            return stamps.FirstOrDefault(stamp => stamp.Type == type);
        }


        /* The stamp kinds whose realm has concrete structure tiles to choose from: main building, shack, landmark, maze, signature. */
        public static bool HasVariants(Stamp stamp)
        {
            return stamp != null && (stamp.Kind == StampKind.MainBuilding || stamp.Kind == StampKind.Shack || stamp.Kind == StampKind.Landmark || stamp.Kind == StampKind.Maze || stamp.Kind == StampKind.Signature);
        }


        private static bool MatchesKind(Stamp stamp, TileInfo tile)
        {
            switch (stamp.Kind)
            {
                case StampKind.MainBuilding:
                    return tile.Type == TileType.Building && tile.IsMainBuilding;

                case StampKind.Shack:
                    return tile.Type == TileType.Building && tile.IsMainBuilding == false && tile.Width == 1 && tile.Height == 1;

                default:
                    return tile.Type == stamp.Type;
            }
        }


        /* The concrete tiles of the stamp's kind in the realm, from this map and from the other maps that share the realm. */
        public static List<TileInfo> GetVariantTiles(Stamp stamp, int realm, TileCatalog catalog)
        {
            List<TileInfo> variants = new List<TileInfo>();
            if (stamp == null || catalog == null || HasVariants(stamp) == false)
                return variants;

            foreach (TileInfo tile in catalog.GetRealmTiles(realm))
            {
                if (tile.IsExit || tile.IsPlaceHolder || tile.Number < 0 || tile.Slot < 1 || tile.Slot > TileMap.NumbersPerRealm || MatchesKind(stamp, tile) == false)
                    continue;

                variants.Add(tile);
            }

            return variants.OrderBy(tile => tile.Slot).ThenBy(tile => tile.Name, StringComparer.OrdinalIgnoreCase).ToList();
        }


        /*
            * What the stamp paints in the realm. The game picks a tile by Type, Number, Path and Density together (a shack and a main building
            * may share a Number and differ by Path alone), and the slots differ from realm to realm, so the values are taken from the realm's own
            * tiles of that kind:
            * - Main building: the largest tile with BasementType MainBuilding.
            * - Shack: a 1 x 1 Building that isn't the main building, one with a basement first.
            * - Any: a forest's slot and path, Any taking forests too.
            * - Anything else: the slot and path most of the realm's tiles of that Type ask for, a 1 x 1 tile first.
            * A chosen structure tile (another map's main building, a shack, a landmark, a maze or a signature) takes its values directly.
            * Density is left Unspecified, which the game reads as any. Escape tiles are left out: the game places them itself.
        */
        public static StampRecipe GetRecipe(Stamp stamp, int realm, TileCatalog catalog, TileInfo chosenTile = null)
        {
            StampRecipe guess = new StampRecipe();
            guess.Type = stamp.Type;
            guess.Slot = stamp.Slot;
            guess.Width = stamp.Width;
            guess.Height = stamp.Height;

            if (stamp.Kind == StampKind.Clear || catalog == null)
                return guess;

            if (chosenTile != null && HasVariants(stamp) && chosenTile.Realm == realm && chosenTile.Slot >= 1 && chosenTile.Slot <= TileMap.NumbersPerRealm && MatchesKind(stamp, chosenTile))
            {
                StampRecipe chosenRecipe = new StampRecipe();
                chosenRecipe.Type = stamp.Type;
                chosenRecipe.Slot = chosenTile.Slot;
                chosenRecipe.Path = chosenTile.Path;
                chosenRecipe.Width = chosenTile.Width;
                chosenRecipe.Height = chosenTile.Height;
                chosenRecipe.Tile = chosenTile;
                return chosenRecipe;
            }

            List<TileInfo> tiles = catalog.GetRealmTiles(realm).Where(tile => tile.IsExit == false && tile.IsPlaceHolder == false && tile.Number >= 0 && tile.Slot >= 1 && tile.Slot <= TileMap.NumbersPerRealm).ToList();
            List<TileInfo> kind;
            switch (stamp.Kind)
            {
                case StampKind.MainBuilding:
                    kind = tiles.Where(tile => tile.Type == TileType.Building && tile.IsMainBuilding).ToList();
                    if (kind.Count == 0)
                        kind = tiles.Where(tile => tile.Type == TileType.Building && tile.Width * tile.Height > 1).ToList();
                    break;

                case StampKind.Shack:
                    kind = tiles.Where(tile => tile.Type == TileType.Building && tile.IsMainBuilding == false && tile.Width == 1 && tile.Height == 1).ToList();
                    break;

                case StampKind.Any:
                    kind = tiles.Where(tile => tile.Type == TileType.Forest || tile.Type == TileType.Any).ToList();
                    break;

                default:
                    kind = tiles.Where(tile => tile.Type == stamp.Type).ToList();
                    break;
            }

            if (kind.Count == 0)
                return guess;


            bool isMainBuilding = stamp.Kind == StampKind.MainBuilding;
            IGrouping<Tuple<int, PathType>, TileInfo> best = kind.GroupBy(tile => Tuple.Create(tile.Slot, tile.Path))
                .OrderByDescending(group => isMainBuilding ? group.Max(tile => tile.Width * tile.Height) : 0)
                .ThenByDescending(group => group.Any(tile => tile.Width == 1 && tile.Height == 1) ? 1 : 0)
                .ThenByDescending(group => stamp.Kind == StampKind.Shack && group.Any(tile => tile.BasementType.Length > 0) ? 1 : 0)
                .ThenByDescending(group => group.Count())
                .ThenBy(group => group.Key.Item2 == PathType.None ? 0 : 1)
                .ThenBy(group => group.Key.Item1)
                .First();

            /* The main building as large as its largest tile, anything else as small as its smallest. */
            TileInfo example = isMainBuilding
                ? best.OrderByDescending(tile => tile.Width * tile.Height).ThenBy(tile => tile.Name, StringComparer.OrdinalIgnoreCase).First()
                : best.OrderBy(tile => tile.Width * tile.Height).ThenBy(tile => tile.BasementType.Length > 0 ? 0 : 1).ThenBy(tile => tile.Name, StringComparer.OrdinalIgnoreCase).First();

            StampRecipe recipe = new StampRecipe();
            recipe.Type = stamp.Type;
            recipe.Slot = best.Key.Item1;
            recipe.Path = best.Key.Item2;
            recipe.Width = example.Width;
            recipe.Height = example.Height;
            recipe.Tile = example;
            return recipe;
        }


        /*
            * The stamp's top-left corner goes on the cell, cells outside the map are skipped. Every layer is written, so a stamp over an old piece
            * leaves nothing of it behind: Type, the Number of the slot in the realm, the Path (turned as the brush is, none when the tiles have
            * none) and Density Unspecified.
        */
        public static void Apply(TileMap map, StampRecipe recipe, int x, int y, int realm, int rotation)
        {
            Size footprint = recipe.GetFootprint(rotation);
            for (int offsetY = 0; offsetY < footprint.Height; offsetY++)
            {
                for (int offsetX = 0; offsetX < footprint.Width; offsetX++)
                {
                    int cellX = x + offsetX;
                    int cellY = y + offsetY;
                    if (map.IsInside(cellX, cellY) == false)
                        continue;

                    if (recipe.Type == TileType.None)
                    {
                        map.ClearCell(cellX, cellY);
                        continue;
                    }

                    map.SetTileType(cellX, cellY, recipe.Type);
                    map.SetNumber(cellX, cellY, TileMap.GetNumberForSlot(realm, recipe.Slot));
                    map.SetPath(cellX, cellY, recipe.Path, recipe.Path == PathType.None ? 0 : rotation);
                    map.SetDensity(cellX, cellY, Density.Unspecified);
                }
            }
        }


        /*
            * A building is a shack or a main building by its shape: a lone cell is a shack, anything larger the main building.
            * Slots can't tell them apart: Ion_Level_01 gives both 171, Brl_Temple gives the shack 71 and the main building 77.
            * Everything else gets its icon by its Type alone.
        */
        public static TileIcon GetIcon(TileType type, int cellCount)
        {
            switch (type)
            {
                case TileType.Blocker: return TileIcon.Fence;
                case TileType.Any: return TileIcon.Any;
                case TileType.Forest: return TileIcon.Tree;
                case TileType.Maze: return TileIcon.Maze;
                case TileType.Landmark: return TileIcon.Flag;
                case TileType.Signature: return TileIcon.Star;
                default: return cellCount == 1 ? TileIcon.Cabin : TileIcon.Building;
            }
        }
    }
}
