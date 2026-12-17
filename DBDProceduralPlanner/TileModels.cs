using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Numerics;
using System.Reflection;
using System.Threading;

using CUE4Parse.FileProvider;
using CUE4Parse.UE4.Assets.Exports;
using CUE4Parse.UE4.Assets.Exports.Component.StaticMesh;
using CUE4Parse.UE4.Assets.Exports.StaticMesh;
using CUE4Parse.UE4.Assets.Objects;
using CUE4Parse.UE4.Objects.Core.Math;
using CUE4Parse.UE4.Objects.UObject;
using CUE4Parse.UE4.Versions;

using PackageAsset = UAssetAPI.UAsset;
using PackageExportData = UAssetAPI.ExportTypes.Export;






namespace DBDProceduralPlanner
{
    /* One LOD of a static mesh in its own space, in Unreal units (cm, z up): positions and normals three floats per vertex, triangles three indices each. */
    public sealed class MeshGeometry
    {
        public string Name { get; set; } = "";
        public float[] Positions { get; set; } = new float[0];
        public float[] Normals { get; set; } = new float[0];
        public int[] Indices { get; set; } = new int[0];
        public Color Color { get; set; } = Color.Gray;
    }






    /* A mesh placed somewhere: Transform takes the mesh's own space to the space of whatever holds it (row vectors, like Unreal and System.Numerics). */
    public sealed class MeshInstance
    {
        public MeshGeometry Mesh { get; private set; }
        public Matrix4x4 Transform { get; private set; }


        public MeshInstance(MeshGeometry mesh, Matrix4x4 transform)
        {
            this.Mesh = mesh;
            this.Transform = transform;
        }
    }






    /* A place where something can spawn, in the space of whatever holds it: Transform places the spawner (turned, unscaled) there. */
    public sealed class SpawnPoint
    {
        public SpawnKind Kind { get; private set; }
        public Matrix4x4 Transform { get; private set; }


        public Vector3 Position
        {
            get { return this.Transform.Translation; }
        }


        /*
            * Moves the stand-in model off the spawn point in the spawner's own space (cm), before Transform: a pallet stands at whichever end of
            * its gap is free. The marker stays on the spawn point.
        */
        public Matrix4x4 ModelOffset { get; private set; }


        public SpawnPoint(SpawnKind kind, Matrix4x4 transform) : this(kind, transform, Matrix4x4.Identity)
        {
        }


        public SpawnPoint(SpawnKind kind, Matrix4x4 transform, Matrix4x4 modelOffset)
        {
            this.Kind = kind;
            this.Transform = transform;
            this.ModelOffset = modelOffset;
        }
    }






    /* What a tile blueprint draws, in the tile's own space: its origin is the middle of the tile, x east and y south at 0°, z up, in cm. */
    public sealed class TileModel
    {
        public List<MeshInstance> Parts { get; private set; } = new List<MeshInstance>();

        /* Where generators, totems, hooks and the like can spawn. Only tiles have them, not the blueprints they spawn. */
        public List<SpawnPoint> Spawns { get; private set; } = new List<SpawnPoint>();

        /*
            * A border tile's fence arms, by the side of the tile they run to at 0° (see TileModelReader.BorderSides), drawn only where the
            * neighbor on that side is a border tile too, so fences join up from tile to tile.
        */
        public Dictionary<int, List<MeshInstance>> BorderParts { get; private set; } = new Dictionary<int, List<MeshInstance>>();

        /*
            * What the tile's ActorVariationSpawners spawn, by tile variation (ETileVariation): the game spawns, for each spawner, the actor its
            * Variations list gives for the variation the map sets on the tile's top-left cell (the fifth layer), nothing when it gives none.
        */
        public Dictionary<int, List<MeshInstance>> VariationParts { get; private set; } = new Dictionary<int, List<MeshInstance>>();
    }






    /* The tiles picked for a map, placed in the 3D view's space: one cell is one unit, x east, y up, z south. */
    public sealed class TileScene
    {
        public List<MeshInstance> Instances { get; private set; } = new List<MeshInstance>();

        /* The tiles' spawn points in the view's space. */
        public List<SpawnPoint> Spawns { get; private set; } = new List<SpawnPoint>();

        /* Cells a tile was drawn on; the block-out leaves them alone. */
        public bool[] CoveredCells { get; set; } = new bool[0];

        public int PlacedCount { get; set; }
        public int EmptyCount { get; set; }

        /* Groups some tile fits, but every one of them is used up on this map: they keep the block-out. */
        public int UsedUpCount { get; set; }

        /* The map, matches and roll the scene was made for. */
        public TileMap Map { get; set; }
        public TileMatches Matches { get; set; }
        public int Seed { get; set; }

        /* Counts the user's own choices of tile, so a scene made before the last one is known to be out of date. */
        public int ChoiceVersion { get; set; }


        public IEnumerable<MeshGeometry> Meshes
        {
            get { return this.Instances.Select(instance => instance.Mesh).Distinct(); }
        }
    }






    /*
        * Reads what tile blueprints draw: their static meshes, the instances of their instanced meshes and the blueprints they spawn as child actors
        * (trees, buildings), each where its component sits under its parent component. Hidden components, effects, decals, lights, sounds and
        * gameplay spawners are left out. Meshes and models are kept once read, so the same tree in fifty tiles is read once.
        *
        * This is the part of the planner that leans most on CUE4Parse's classes (UStaticMesh render data, instanced component data); if a CUE4Parse
        * update renames them, this file is the only one to change.
    */
    public sealed class TileModelReader
    {
        private const int maximumChildDepth = 3;
        private const int foliageTriangleBudget = 1500;
        private const int triangleBudget = 8000;

        private static readonly string[] meshComponentTypes = new string[] { "StaticMeshComponent", "InstancedStaticMeshComponent", "HierarchicalInstancedStaticMeshComponent", "FoliageInstancedStaticMeshComponent" };
        private static readonly string[] skippedActorNames = new string[] { "BP_Effect", "Mist", "Collision", "NavLink", "Decal", "Clipper", "Audio", "Spawner" };
        private static readonly string[] skippedMeshNames = new string[] { "Grass", "Weed", "Clover", "_shadow", "Blocker", "Collision" };

        private readonly DefaultFileProvider provider;
        private readonly EGame game;
        private readonly object sync = new object();

        /* Packages read again with UAssetAPI for the instances the archive reader leaves out, null for those that couldn't be read. */
        private readonly Dictionary<string, PackageAsset> storedPackages = new Dictionary<string, PackageAsset>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, MeshGeometry> meshes = new Dictionary<string, MeshGeometry>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, TileModel> models = new Dictionary<string, TileModel>(StringComparer.OrdinalIgnoreCase);
        private Dictionary<string, UObject> baseSpawners = null;
        private Dictionary<string, UObject> baseComponents = null;
        private Dictionary<string, string> baseAttachments = null;


        public TileModelReader(GameArchive archive)
        {
            this.provider = archive.Provider;
            this.game = archive.Game;
        }


        /* What a blueprint package draws, empty when it can't be read. Safe to call from any thread, one call at a time is expected. */
        public TileModel GetModel(string packagePath)
        {
            lock (this.sync)
            {
                return this.GetModel(packagePath, 0);
            }
        }


        private TileModel GetModel(string packagePath, int depth)
        {
            TileModel model;
            if (this.models.TryGetValue(packagePath, out model))
                return model;

            model = new TileModel();
            this.models[packagePath] = model;

            try
            {
                this.ReadActor(packagePath, model, depth);
            }
            catch (Exception)
            {
                /* A package CUE4Parse can't read draws nothing; the cell falls back to the block-out when the whole tile is empty. */
                model.Parts.Clear();
                model.Spawns.Clear();
            }

            return model;
        }






        private void ReadActor(string packagePath, TileModel model, int depth)
        {
            List<UObject> exports = GameArchive.LoadExports(this.provider, packagePath);
            Dictionary<string, UObject> components = GetComponents(exports);
            Dictionary<string, string> variables = FindVariableNames(exports);

            /*
                * Components and attachments of the whole family: this blueprint's, then each parent's (a realm's tile base, then TileBase01) for
                * what this one doesn't have. A component a tile only moves, such as TileBase01's totem spawner, keeps the attachment the parent
                * gave it (the totem hangs under TileSpawnPoint_16), and its parent is placed where the tile moved that one to.
            */
            Dictionary<string, UObject> family = new Dictionary<string, UObject>(components, StringComparer.Ordinal);
            Dictionary<string, string> attachments = FindParents(exports);
            List<Dictionary<string, UObject>> parentLevels = new List<Dictionary<string, UObject>>();
            Dictionary<string, UObject> inheritedSpawners = new Dictionary<string, UObject>(StringComparer.Ordinal);
            List<List<UObject>> lineage = new List<List<UObject>>();
            lineage.Add(exports);
            string parentPath = GameArchive.GetParentPackage(exports);

            for (int level = 0; parentPath != null && level < 6; level++)
            {
                List<UObject> parentExports;
                try
                {
                    parentExports = GameArchive.LoadExports(this.provider, parentPath);
                }
                catch (Exception)
                {
                    break;
                }

                Dictionary<string, UObject> parentComponents = GetComponents(parentExports);
                lineage.Add(parentExports);
                parentLevels.Add(parentComponents);
                Merge(family, parentComponents);
                Merge(attachments, FindParents(parentExports));
                Merge(variables, FindVariableNames(parentExports));
                Merge(inheritedSpawners, parentComponents.Values.Where(IsSpawner).ToDictionary(spawner => spawner.Name, spawner => spawner, StringComparer.Ordinal));

                parentPath = GameArchive.GetParentPackage(parentExports);
            }

            /* The base tiles too, by name, in case the parent chain couldn't be followed. */
            if (depth == 0)
            {
                this.LoadBaseTiles();
                Merge(family, this.baseComponents);
                Merge(attachments, this.baseAttachments);
                Merge(inheritedSpawners, this.baseSpawners);
            }


            /* The actor's root sits where the actor is placed: whatever transform its template stores is left out, as Unreal leaves it out. */
            Dictionary<string, Matrix4x4> placed = new Dictionary<string, Matrix4x4>(StringComparer.Ordinal);
            string root = FindBlueprintRoot(lineage);
            if (root.Length > 0)
                placed[root] = Matrix4x4.Identity;

            this.AddComponents(components.Values, family, attachments, placed, model, depth);

            HashSet<string> seen = new HashSet<string>(components.Keys, StringComparer.Ordinal);
            foreach (Dictionary<string, UObject> parentComponents in parentLevels)
            {
                this.AddComponents(parentComponents.Values.Where(component => seen.Contains(component.Name) == false), family, attachments, placed, model, depth);
                seen.UnionWith(parentComponents.Keys);
            }

            if (depth == 0)
            {
                this.AddSpawns(components, family, attachments, placed, variables, inheritedSpawners, model);
                DropTotems(model);
                PlacePallets(model);
            }
        }


        /*
            * Totem spawners float: tiles place them a few meters up and the game sets the totem down on whatever is below. Each totem is dropped
            * straight down onto the highest upward-facing surface of the tile under it (a floor, a rock, the ground), the ground plane (z 0) when
            * nothing is there. A totem already standing on a floor stays where it is.
        */
        private static void DropTotems(TileModel model)
        {
            for (int i = 0; i < model.Spawns.Count; i++)
            {
                SpawnPoint spawn = model.Spawns[i];
                if (spawn.Kind != SpawnKind.Totem)
                    continue;

                Vector3 start = spawn.Position + new Vector3(0f, 0f, totemStepHeight);
                float floor = float.NegativeInfinity;
                foreach (MeshInstance part in model.Parts)
                {
                    if (foliageNames.Any(foliage => part.Mesh.Name.IndexOf(foliage, StringComparison.OrdinalIgnoreCase) >= 0))
                        continue;

                    float hit;
                    if (TryHitDown(part, start, out hit) && hit > floor)
                        floor = hit;
                }

                /* Nothing under it: the ground plane. A floor or a dip below it still counts. */
                if (float.IsNegativeInfinity(floor))
                    floor = 0f;

                if (Math.Abs(spawn.Position.Z - floor) < 1f)
                    continue;

                Matrix4x4 transform = spawn.Transform;
                transform.M43 = floor;
                model.Spawns[i] = new SpawnPoint(spawn.Kind, transform);
            }
        }


        /*
            * A standing pallet leans on the wall at one end of the gap it falls across, but the tile doesn't say which end, and an obstacle
            * wider than the gap (a pickup, a car) reaches past the end the model is hinged on. Each pallet tries both ends, then moves in
            * towards the middle 10 cm at a time, and stands where its boards neither cut through nor sit inside any of the tile's meshes;
            * where every place does, it takes the one that does least. Plants don't count: a pallet stands in a bush.
        */
        private static void PlacePallets(TileModel model)
        {
            Dictionary<MeshGeometry, Vector3[]> bounds = new Dictionary<MeshGeometry, Vector3[]>();
            for (int i = 0; i < model.Spawns.Count; i++)
            {
                SpawnPoint spawn = model.Spawns[i];
                if (spawn.Kind != SpawnKind.Pallet)
                    continue;

                Matrix4x4 toSpawn;
                if (Matrix4x4.Invert(spawn.Transform, out toSpawn) == false)
                    continue;

                List<List<Vector3>> triangles = GetTrianglesNear(model, spawn, toSpawn, bounds);
                if (triangles.Count == 0)
                    continue;

                Matrix4x4 best = Matrix4x4.Identity;
                int bestHits = int.MaxValue;
                for (int shift = 0; shift <= palletMaxShift && bestHits > 0; shift += palletShiftStep)
                {
                    foreach (bool isFlipped in new bool[] { false, true })
                    {
                        Matrix4x4 offset = (isFlipped ? Matrix4x4.CreateRotationZ((float)Math.PI) : Matrix4x4.Identity) * Matrix4x4.CreateTranslation(0f, isFlipped ? -shift : shift, 0f);
                        int hits = CountPalletHits(triangles, offset);
                        if (hits < bestHits)
                        {
                            best = offset;
                            bestHits = hits;
                        }

                        if (hits == 0)
                            break;
                    }
                }

                model.Spawns[i] = new SpawnPoint(spawn.Kind, spawn.Transform, best);
            }
        }


        /* How far in from the end of its gap a pallet may move to stand clear, and in what steps, in cm. */
        private const int palletMaxShift = 70;
        private const int palletShiftStep = 10;


        /*
            * The triangles of the tile's meshes (plants aside) close enough to a pallet spawner to matter, in the spawner's own space, three
            * points each, a list for each mesh. Everything above the pallet is kept: it tells whether the pallet is inside the mesh.
        */
        private static List<List<Vector3>> GetTrianglesNear(TileModel model, SpawnPoint spawn, Matrix4x4 toSpawn, Dictionary<MeshGeometry, Vector3[]> bounds)
        {
            const float reach = 350f;
            Vector2 near = new Vector2(160f, 260f);
            List<List<Vector3>> parts = new List<List<Vector3>>();

            foreach (MeshInstance part in model.Parts)
            {
                if (foliageNames.Any(foliage => part.Mesh.Name.IndexOf(foliage, StringComparison.OrdinalIgnoreCase) >= 0))
                    continue;

                /* The part's box in the tile's space, skipped when it's nowhere near. */
                Vector3[] box;
                if (bounds.TryGetValue(part.Mesh, out box) == false)
                {
                    box = GetBounds(part.Mesh.Positions);
                    bounds[part.Mesh] = box;
                }

                if (box == null)
                    continue;

                Vector3 min = new Vector3(float.MaxValue);
                Vector3 max = new Vector3(float.MinValue);
                for (int corner = 0; corner < 8; corner++)
                {
                    Vector3 point = Vector3.Transform(new Vector3((corner & 1) == 0 ? box[0].X : box[1].X, (corner & 2) == 0 ? box[0].Y : box[1].Y, (corner & 4) == 0 ? box[0].Z : box[1].Z), part.Transform);
                    min = Vector3.Min(min, point);
                    max = Vector3.Max(max, point);
                }

                Vector3 closest = Vector3.Clamp(spawn.Position, min, max);
                if (Vector2.DistanceSquared(new Vector2(closest.X, closest.Y), new Vector2(spawn.Position.X, spawn.Position.Y)) > reach * reach || max.Z < spawn.Position.Z - 10f)
                    continue;

                List<Vector3> triangles = new List<Vector3>();

                Matrix4x4 toLocal = part.Transform * toSpawn;
                float[] positions = part.Mesh.Positions;
                int[] indices = part.Mesh.Indices;
                for (int i = 0; i + 2 < indices.Length; i += 3)
                {
                    Vector3 a = Vector3.Transform(GetVertex(positions, indices[i]), toLocal);
                    Vector3 b = Vector3.Transform(GetVertex(positions, indices[i + 1]), toLocal);
                    Vector3 c = Vector3.Transform(GetVertex(positions, indices[i + 2]), toLocal);
                    Vector3 low = Vector3.Min(a, Vector3.Min(b, c));
                    Vector3 high = Vector3.Max(a, Vector3.Max(b, c));
                    if (high.X < -near.X || low.X > near.X || high.Y < -near.Y || low.Y > near.Y || high.Z < -10f)
                        continue;

                    triangles.Add(a);
                    triangles.Add(b);
                    triangles.Add(c);
                }

                if (triangles.Count > 0)
                    parts.Add(triangles);
            }

            return parts;
        }


        /* The smallest and largest corner of a mesh's points, null when it has none. */
        private static Vector3[] GetBounds(float[] positions)
        {
            if (positions.Length < 3)
                return null;

            Vector3 min = new Vector3(float.MaxValue);
            Vector3 max = new Vector3(float.MinValue);
            for (int i = 0; i + 2 < positions.Length; i += 3)
            {
                Vector3 point = new Vector3(positions[i], positions[i + 1], positions[i + 2]);
                min = Vector3.Min(min, point);
                max = Vector3.Max(max, point);
            }

            return new Vector3[] { min, max };
        }


        /*
            * How much the standing pallet, moved by the offset, runs into the meshes (triangles in the spawner's space, a list for each): one
            * for each triangle that cuts through its boards, ten for each of nine points across its boards that's inside a mesh.
        */
        private static int CountPalletHits(List<List<Vector3>> parts, Matrix4x4 offset)
        {
            Matrix4x4 toTile = SpawnModels.PalletPlacement * Matrix4x4.CreateScale(100f) * offset;
            Matrix4x4 toPallet;
            if (Matrix4x4.Invert(toTile, out toPallet) == false)
                return 0;

            /* The boards in the pallet's own space (meters), shrunk a little: where it rests on the ground and touches the wall it leans on is fine. */
            Vector3 center = SpawnModels.PalletBoardsCenter;
            Vector3 half = SpawnModels.PalletBoardsHalfSize - new Vector3(0.05f, 0.1f, 0.02f);
            int hits = 0;
            foreach (List<Vector3> triangles in parts)
            {
                for (int i = 0; i + 2 < triangles.Count; i += 3)
                {
                    if (TriangleTouchesBox(Vector3.Transform(triangles[i], toPallet) - center, Vector3.Transform(triangles[i + 1], toPallet) - center, Vector3.Transform(triangles[i + 2], toPallet) - center, half))
                        hits++;
                }
            }

            foreach (float x in new float[] { -0.8f, 0f, 0.8f })
            {
                foreach (float y in new float[] { -0.5f, 0f, 0.5f })
                {
                    Vector3 point = Vector3.Transform(center + new Vector3(x * half.X, y * half.Y, 0f), toTile);
                    if (parts.Any(triangles => IsInside(triangles, point)))
                        hits += 10;
                }
            }

            return hits;
        }


        /*
            * Whether a point is inside a mesh: a ray straight up from it crosses the mesh an odd number of times. Looking up, not down, a car or
            * a rock with no underside still counts, and a slab overhead (a floor, a roof with a ceiling) doesn't.
        */
        private static bool IsInside(List<Vector3> triangles, Vector3 point)
        {
            int crossings = 0;
            for (int i = 0; i + 2 < triangles.Count; i += 3)
            {
                Vector3 a = triangles[i];
                Vector3 b = triangles[i + 1];
                Vector3 c = triangles[i + 2];
                if (Math.Max(a.Z, Math.Max(b.Z, c.Z)) < point.Z)
                    continue;

                /* Where the point is over the triangle, seen from above, half-open so a ray through a shared edge crosses once. */
                float area = (b.X - a.X) * (c.Y - a.Y) - (c.X - a.X) * (b.Y - a.Y);
                if (Math.Abs(area) < 1e-6f)
                    continue;

                float u = ((point.X - a.X) * (c.Y - a.Y) - (c.X - a.X) * (point.Y - a.Y)) / area;
                float v = ((b.X - a.X) * (point.Y - a.Y) - (point.X - a.X) * (b.Y - a.Y)) / area;
                if (u < 0f || v < 0f || u + v >= 1f)
                    continue;

                if (a.Z + u * (b.Z - a.Z) + v * (c.Z - a.Z) > point.Z)
                    crossings++;
            }

            return crossings % 2 == 1;
        }


        /* Whether a triangle meets a box centered on the origin (separating axes: the box's three, the triangle's normal, nine edge crossings). */
        private static bool TriangleTouchesBox(Vector3 a, Vector3 b, Vector3 c, Vector3 half)
        {
            if (Math.Max(a.X, Math.Max(b.X, c.X)) < -half.X || Math.Min(a.X, Math.Min(b.X, c.X)) > half.X)
                return false;
            if (Math.Max(a.Y, Math.Max(b.Y, c.Y)) < -half.Y || Math.Min(a.Y, Math.Min(b.Y, c.Y)) > half.Y)
                return false;
            if (Math.Max(a.Z, Math.Max(b.Z, c.Z)) < -half.Z || Math.Min(a.Z, Math.Min(b.Z, c.Z)) > half.Z)
                return false;

            Vector3[] edges = new Vector3[] { b - a, c - b, a - c };
            Vector3 normal = Vector3.Cross(edges[0], edges[1]);
            if (Separates(normal, a, b, c, half))
                return false;

            foreach (Vector3 edge in edges)
            {
                if (Separates(Vector3.Cross(Vector3.UnitX, edge), a, b, c, half) || Separates(Vector3.Cross(Vector3.UnitY, edge), a, b, c, half) || Separates(Vector3.Cross(Vector3.UnitZ, edge), a, b, c, half))
                    return false;
            }

            return true;
        }


        private static bool Separates(Vector3 axis, Vector3 a, Vector3 b, Vector3 c, Vector3 half)
        {
            if (axis.LengthSquared() < 1e-12f)
                return false;

            float pa = Vector3.Dot(axis, a);
            float pb = Vector3.Dot(axis, b);
            float pc = Vector3.Dot(axis, c);
            float radius = half.X * Math.Abs(axis.X) + half.Y * Math.Abs(axis.Y) + half.Z * Math.Abs(axis.Z);
            return Math.Min(pa, Math.Min(pb, pc)) > radius || Math.Max(pa, Math.Max(pb, pc)) < -radius;
        }


        /* Plants a totem falls through: it never stands on a bush or a tree. */
        private static readonly string[] foliageNames = new string[] { "Bush", "Fern", "Tree", "Pine", "Larch", "Leaf", "Leaves", "Foliage", "Plant", "Ivy", "Branch", "Grass" };


        /* How far above a totem spawner a surface may be and still count as under it, in cm: a floor it's sunk into a little. */
        private const float totemStepHeight = 30f;


        /* The height where a ray straight down from start first meets an upward-facing triangle of the part, in the tile's space. */
        private static bool TryHitDown(MeshInstance part, Vector3 start, out float hitHeight)
        {
            hitHeight = float.NegativeInfinity;
            Matrix4x4 inverse;
            if (Matrix4x4.Invert(part.Transform, out inverse) == false)
                return false;

            /* The ray in the mesh's own space: affine maps keep the ray's parameter, so the height comes back from start.Z - t. */
            Vector3 origin = Vector3.Transform(start, inverse);
            Vector3 direction = Vector3.TransformNormal(-Vector3.UnitZ, inverse);
            float[] positions = part.Mesh.Positions;
            int[] indices = part.Mesh.Indices;
            float best = float.PositiveInfinity;

            for (int i = 0; i + 2 < indices.Length; i += 3)
            {
                Vector3 a = GetVertex(positions, indices[i]);
                Vector3 b = GetVertex(positions, indices[i + 1]);
                Vector3 c = GetVertex(positions, indices[i + 2]);

                /* Möller–Trumbore. */
                Vector3 edge1 = b - a;
                Vector3 edge2 = c - a;
                Vector3 p = Vector3.Cross(direction, edge2);
                float determinant = Vector3.Dot(edge1, p);
                if (Math.Abs(determinant) < 1e-9f)
                    continue;

                float inverseDeterminant = 1f / determinant;
                Vector3 toOrigin = origin - a;
                float u = Vector3.Dot(toOrigin, p) * inverseDeterminant;
                if (u < 0f || u > 1f)
                    continue;

                Vector3 q = Vector3.Cross(toOrigin, edge1);
                float v = Vector3.Dot(direction, q) * inverseDeterminant;
                if (v < 0f || u + v > 1f)
                    continue;

                float t = Vector3.Dot(edge2, q) * inverseDeterminant;
                if (t < 0f || t >= best)
                    continue;

                /* Only flat-ish surfaces count, whichever way the mesh winds them: a wall doesn't hold a totem. */
                Vector3 normal = Vector3.TransformNormal(Vector3.Cross(edge1, edge2), part.Transform);
                if (normal.LengthSquared() < 1e-12f || Vector3.Normalize(normal).Z < 0.5f && Vector3.Normalize(normal).Z > -0.5f)
                    continue;

                best = t;
            }

            if (float.IsPositiveInfinity(best))
                return false;

            hitHeight = start.Z - best;
            return true;
        }


        private static Vector3 GetVertex(float[] positions, int index)
        {
            return new Vector3(positions[index * 3], positions[index * 3 + 1], positions[index * 3 + 2]);
        }


        /* Adds what the target doesn't have yet: the nearer blueprint wins. */
        private static void Merge<T>(Dictionary<string, T> target, Dictionary<string, T> source)
        {
            foreach (KeyValuePair<string, T> pair in source)
            {
                if (target.ContainsKey(pair.Key) == false)
                    target[pair.Key] = pair.Value;
            }
        }


        /* A package's exports by name, construction script nodes aside. */
        private static Dictionary<string, UObject> GetComponents(List<UObject> exports)
        {
            Dictionary<string, UObject> components = new Dictionary<string, UObject>(StringComparer.Ordinal);
            foreach (UObject export in exports)
            {
                if (export.Name != null && export.ExportType != "SCS_Node" && components.ContainsKey(export.Name) == false)
                    components[export.Name] = export;
            }

            return components;
        }


        /* Draws the meshes and child actors among the given components, each under its parent components. */
        private void AddComponents(IEnumerable<UObject> toDraw, Dictionary<string, UObject> components, Dictionary<string, string> parents, Dictionary<string, Matrix4x4> placed, TileModel model, int depth)
        {
            foreach (UObject component in toDraw.ToList())
            {
                bool isMesh = meshComponentTypes.Contains(component.ExportType);
                bool isChildActor = component.ExportType == "ChildActorComponent";
                bool isVariation = component.ExportType == "ActorVariationSpawner";
                if ((isMesh == false && isChildActor == false && isVariation == false) || IsHidden(component))
                    continue;

                Matrix4x4 transform = GetPlacement(component.Name, components, parents, placed, 0);

                /* Only a tile's own variation spawners count: SetupTileVariation goes through the spawned tile's. */
                if (isVariation)
                {
                    if (depth == 0)
                        this.AddVariations(component, transform, model);
                    continue;
                }

                if (isMesh)
                    this.AddMeshComponent(component, transform, model);
                else if (depth < maximumChildDepth)
                    this.AddChildActor(component, transform, model, depth);
            }
        }


        /* The sides of a tile at 0°, as border tiles name their fence spawners: Up is north (-y), Right east (+x), Down south (+y), Left west (-x). */
        public static readonly string[] BorderSides = new string[] { "Up", "Right", "Down", "Left" };


        /* What the blueprint calls each component (the construction script's variable names), by the component's name. */
        private static Dictionary<string, string> FindVariableNames(List<UObject> exports)
        {
            Dictionary<string, string> names = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (UObject node in exports.Where(export => export.ExportType == "SCS_Node"))
            {
                /* InternalVariableName in newer engines, VariableName in 4.13. */
                string template = GetReferenceName(node.GetOrDefault<FPackageIndex>("ComponentTemplate", null));
                string variable = GameArchive.GetPropertyText(node, "InternalVariableName");
                if (variable.Length == 0)
                    variable = GameArchive.GetPropertyText(node, "VariableName");
                if (template.Length > 0 && variable.Length > 0)
                    names[template] = variable;
            }

            return names;
        }


        /*
            * The side a border tile's spawner fills, from its variable name: exactly ActorSpawnerFenceUp, ActorSpawnerEdgeRight and so on, the
            * spawners BorderTile switches by its neighbors. -1 for any other spawner, copies included: Boreal's corner names its always-on fence
            * pieces ActorSpawnerFenceRight2 and ActorSpawnerFenceRight3 although they run north and east.
        */
        private static int GetBorderSide(string variable)
        {
            for (int side = 0; side < BorderSides.Length; side++)
            {
                if (string.Equals(variable, "ActorSpawnerFence" + BorderSides[side], StringComparison.OrdinalIgnoreCase)
                    || string.Equals(variable, "ActorSpawnerEdge" + BorderSides[side], StringComparison.OrdinalIgnoreCase))
                    return side;
            }

            return -1;
        }


        /* Blueprints a border tile builds its wall from, when a plain spawner places them. */
        private static readonly string[] fencePieceNames = new string[] { "Fence", "Pillar", "Post", "Wall" };


        /*
            * A spawner without a gameplay Type that places a piece of wall: Boreal's border tiles build their fences this way (BP_TL_Bd_Fence71
            * spawns BP_BRL_Fence_01 at x ±400 and BP_BRL_Pillar_02 at 0 and 800), and the game spawns them always. Edge objects (trees the game
            * switches on only now and then), vaults and breakable walls aren't pieces of wall.
        */
        private static bool IsFencePiece(UObject own, UObject inherited, string variable)
        {
            if (variable.StartsWith("EdgeObject", StringComparison.OrdinalIgnoreCase) || variable.IndexOf("Vault", StringComparison.OrdinalIgnoreCase) >= 0)
                return false;

            string element = GetSceneElement(own);
            if (element.Length == 0)
                element = GetSceneElement(inherited);

            string className = element.Substring(element.LastIndexOf('/') + 1);
            if (className.IndexOf("Breakable", StringComparison.OrdinalIgnoreCase) >= 0 || className.IndexOf("Vault", StringComparison.OrdinalIgnoreCase) >= 0)
                return false;

            return fencePieceNames.Any(name => className.IndexOf(name, StringComparison.OrdinalIgnoreCase) >= 0);
        }


        private static bool IsSpawner(UObject component)
        {
            return component != null && (component.ExportType == "ActorSpawner" || component.ExportType == "TileSpawnPoint");
        }


        /*
            * A tile's spawners are mostly its parents' (a realm's tile base, then TileBase01 or BP_BorderTileBase) moved somewhere else: the tile
            * stores only what it changes, usually the location. What a spawner is comes from the tile when it sets it, from the nearest parent's
            * spawner of the same name otherwise. Inherited spawners the tile doesn't change are where the parent puts them.
        */
        private void AddSpawns(Dictionary<string, UObject> components, Dictionary<string, UObject> family, Dictionary<string, string> parents, Dictionary<string, Matrix4x4> placed, Dictionary<string, string> variables, Dictionary<string, UObject> inheritedSpawners, TileModel model)
        {
            HashSet<string> names = new HashSet<string>(components.Values.Where(IsSpawner).Select(component => component.Name), StringComparer.Ordinal);
            names.UnionWith(inheritedSpawners.Keys);

            foreach (string name in names)
            {
                UObject own;
                if (components.TryGetValue(name, out own) && IsSpawner(own) == false)
                    own = null;

                UObject inherited;
                inheritedSpawners.TryGetValue(name, out inherited);

                /* A border tile's fence arm or end post: off until the level generation finds a border tile on that side. */
                string variable;
                int side = variables.TryGetValue(name, out variable) ? GetBorderSide(variable) : -1;
                if (side >= 0)
                {
                    TileModel arm = this.GetSpawnedModel(own, inherited);
                    if (arm == null)
                        continue;

                    List<MeshInstance> parts;
                    if (model.BorderParts.TryGetValue(side, out parts) == false)
                    {
                        parts = new List<MeshInstance>();
                        model.BorderParts[side] = parts;
                    }

                    Matrix4x4 armPlacement = GetPlacement(name, family, parents, placed, 0);
                    foreach (MeshInstance part in arm.Parts)
                        parts.Add(new MeshInstance(part.Mesh, part.Transform * armPlacement));
                    continue;
                }

                UObject source = own ?? inherited;
                string typeName = source.ExportType == "TileSpawnPoint" ? "TileSpawnPointType" : "Type";
                string typeText = GameArchive.GetPropertyText(own, typeName);
                if (typeText.Length == 0)
                    typeText = GameArchive.GetPropertyText(inherited, typeName);

                string visualization = GameArchive.GetPropertyText(own, "Visualization");
                if (visualization.Length == 0)
                    visualization = GameArchive.GetPropertyText(inherited, "Visualization");

                SpawnKind kind = SpawnKinds.Parse(source.ExportType, typeText, visualization);
                bool isProp = source.ExportType == "ActorSpawner" && SpawnKinds.IsDrawnAsModel(typeText);
                if (source.ExportType == "ActorSpawner" && kind == SpawnKind.None && typeText.Length == 0)
                    isProp = IsFencePiece(own, inherited, variable ?? name);
                if (kind == SpawnKind.None && isProp == false)
                    continue;

                /* Its own place (the tile's override, or the parent's), then up its attachments, wherever the tile moved those. */
                Matrix4x4 transform = GetPlacement(name, family, parents, placed, 0);

                if (kind != SpawnKind.None)
                    model.Spawns.Add(new SpawnPoint(kind, WithoutScale(transform)));

                if (isProp)
                    this.AddSpawnedActor(own, inherited, typeText, transform, model);
            }
        }


        /*
            * The prop a spawner puts in the tile (the exit gate) is drawn from the blueprint it spawns, the first of its ActivatedSceneElement list.
            * The exit is switched on by the level generation, so it's drawn even when it's off by default.
        */
        private void AddSpawnedActor(UObject own, UObject inherited, string typeText, Matrix4x4 transform, TileModel model)
        {
            string activated = GameArchive.GetPropertyText(own, "ActivatedByDefault");
            if (activated.Length == 0)
                activated = GameArchive.GetPropertyText(inherited, "ActivatedByDefault");

            if (string.Equals(activated, "False", StringComparison.OrdinalIgnoreCase) && SpawnKinds.IsExit(typeText) == false)
                return;

            TileModel actor = this.GetSpawnedModel(own, inherited);
            if (actor == null)
                return;

            foreach (MeshInstance part in actor.Parts)
                model.Parts.Add(new MeshInstance(part.Mesh, part.Transform * transform));
        }


        /* What a spawner spawns, read like a child actor; null when it names nothing drawable. */
        private TileModel GetSpawnedModel(UObject own, UObject inherited)
        {
            string element = GetSceneElement(own);
            if (element.Length == 0)
                element = GetSceneElement(inherited);

            return this.GetModelOfClass(element);
        }


        /* A soft object path as text. Where its ToString isn't the path, its AssetPathName member is read instead. */
        private static string GetSoftPathText(object softPath)
        {
            string text = softPath.ToString() ?? "";
            if (text.StartsWith("/", StringComparison.Ordinal))
                return text;

            const BindingFlags flags = BindingFlags.Public | BindingFlags.Instance;
            PropertyInfo property = softPath.GetType().GetProperty("AssetPathName", flags);
            FieldInfo field = softPath.GetType().GetField("AssetPathName", flags);
            object assetPath = property != null ? property.GetValue(softPath) : (field != null ? field.GetValue(softPath) : null);

            return assetPath == null ? "" : assetPath.ToString() ?? "";
        }


        /* The class path of the first scene element a spawner can spawn, empty when it has none. */
        private static string GetSceneElement(UObject spawner)
        {
            if (spawner == null)
                return "";

            FStructFallback[] elements = spawner.GetOrDefault<FStructFallback[]>("ActivatedSceneElement", new FStructFallback[0]);
            foreach (FStructFallback element in elements)
            {
                if (element == null)
                    continue;

                /* A soft path reads as "<asset path>" or "<asset path>:<sub path>". */
                foreach (FPropertyTag property in element.Properties)
                {
                    if (string.Equals(property.Name.Text, "SceneElement", StringComparison.OrdinalIgnoreCase) == false || property.Tag == null || property.Tag.GenericValue == null)
                        continue;

                    string text = GetSoftPathText(property.Tag.GenericValue);
                    int subPath = text.IndexOf(':');
                    if (subPath >= 0)
                        text = text.Substring(0, subPath);

                    if (text.Length > 0 && text != "None")
                        return text;
                }
            }

            return "";
        }


        /* A transform's turn and place without its scale: spawners are often scaled to size their editor preview, the stand-in models aren't. */
        private static Matrix4x4 WithoutScale(Matrix4x4 transform)
        {
            Vector3 x = SafeNormalize(new Vector3(transform.M11, transform.M12, transform.M13), Vector3.UnitX);
            Vector3 y = SafeNormalize(new Vector3(transform.M21, transform.M22, transform.M23), Vector3.UnitY);
            Vector3 z = SafeNormalize(new Vector3(transform.M31, transform.M32, transform.M33), Vector3.UnitZ);

            return new Matrix4x4(
                x.X, x.Y, x.Z, 0f,
                y.X, y.Y, y.Z, 0f,
                z.X, z.Y, z.Z, 0f,
                transform.M41, transform.M42, transform.M43, 1f);
        }


        private static Vector3 SafeNormalize(Vector3 vector, Vector3 fallback)
        {
            return vector.LengthSquared() > 1e-8f ? Vector3.Normalize(vector) : fallback;
        }


        /* The components, attachments and spawners of the base tiles (TileBase01, BP_BorderTileBase), by name, read once. */
        private void LoadBaseTiles()
        {
            if (this.baseSpawners != null)
                return;

            this.baseSpawners = new Dictionary<string, UObject>(StringComparer.Ordinal);
            this.baseComponents = new Dictionary<string, UObject>(StringComparer.Ordinal);
            this.baseAttachments = new Dictionary<string, string>(StringComparer.Ordinal);
            string[] baseNames = new string[] { "/Blueprints/Tiles/TileBase01.uasset", "/Blueprints/Tiles/BP_BorderTileBase.uasset" };
            List<string> paths = this.provider.Files.Values.Select(file => file.Path).ToList();

            foreach (string baseName in baseNames)
            {
                string path = paths.FirstOrDefault(candidate => candidate.EndsWith(baseName, StringComparison.OrdinalIgnoreCase));
                if (path == null)
                    continue;

                try
                {
                    List<UObject> exports = GameArchive.LoadExports(this.provider, path);
                    Dictionary<string, UObject> components = GetComponents(exports);
                    Merge(this.baseComponents, components);
                    Merge(this.baseAttachments, FindParents(exports));
                    Merge(this.baseSpawners, components.Values.Where(IsSpawner).ToDictionary(spawner => spawner.Name, spawner => spawner, StringComparer.Ordinal));
                }
                catch (Exception)
                {
                    /* Without a base tile, spawners the tiles only move can't be told apart: they're left out. */
                }
            }
        }


        /*
            * The blueprint's construction script lists every component as a node; a node's children are attached to its component.
            * Components attached to the parent blueprint's own groups (Deco, Blockers…) have no node parent: those groups sit at the origin.
        */
        private static Dictionary<string, string> FindParents(List<UObject> exports)
        {
            Dictionary<string, string> templateOfNode = new Dictionary<string, string>(StringComparer.Ordinal);
            List<UObject> nodes = exports.Where(export => export.ExportType == "SCS_Node").ToList();

            foreach (UObject node in nodes)
            {
                string template = GetReferenceName(node.GetOrDefault<FPackageIndex>("ComponentTemplate", null));
                if (node.Name != null && template.Length > 0)
                    templateOfNode[node.Name] = template;
            }


            Dictionary<string, string> parents = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (UObject node in nodes)
            {
                string parentTemplate;
                if (node.Name == null || templateOfNode.TryGetValue(node.Name, out parentTemplate) == false)
                    continue;

                foreach (FPackageIndex child in node.GetOrDefault<FPackageIndex[]>("ChildNodes", new FPackageIndex[0]))
                {
                    string childTemplate;
                    if (templateOfNode.TryGetValue(GetReferenceName(child), out childTemplate))
                        parents[childTemplate] = parentTemplate;
                }
            }

            return parents;
        }


        /*
            * The component a blueprint actor is rooted on when its construction script makes the root: the first root node, without a parent, of
            * the eldest blueprint in the lineage (nearest first) whose script has one. Unreal places that component at the actor's own transform
            * and ignores the location and rotation its template stores: BP_COM_ExitGate_01's Root stores (-180, 600), which moved the whole exit
            * building 6 m sideways. Empty when a native class gives the actor its root (BP_EscapeBase's rootComponent): Unreal keeps a native
            * root's stored transform, and so does the planner.
        */
        private static string FindBlueprintRoot(List<List<UObject>> lineage)
        {
            foreach (List<UObject> exports in lineage)
            {
                UObject defaults = exports.FirstOrDefault(export => export.Name != null && export.Name.StartsWith("Default__", StringComparison.Ordinal));
                if (GameArchive.GetPropertyText(defaults, "RootComponent").Length > 0)
                    return "";
            }

            string root = "";
            foreach (List<UObject> exports in lineage)
            {
                UObject script = exports.FirstOrDefault(export => export.ExportType == "SimpleConstructionScript");
                if (script == null)
                    continue;

                foreach (FPackageIndex reference in script.GetOrDefault<FPackageIndex[]>("RootNodes", new FPackageIndex[0]))
                {
                    UObject node;
                    if (reference == null || reference.IsNull || reference.TryLoad(out node) == false || node == null)
                        continue;

                    if (GameArchive.GetPropertyText(node, "ParentComponentOrVariableName").Length > 0)
                        continue;

                    string template = GetReferenceName(node.GetOrDefault<FPackageIndex>("ComponentTemplate", null));
                    if (template.Length > 0)
                        root = template;
                    break;
                }
            }

            return root;
        }


        private static string GetReferenceName(FPackageIndex reference)
        {
            UObject target;
            if (reference == null || reference.IsNull || reference.TryLoad(out target) == false || target == null)
                return "";

            return target.Name ?? "";
        }


        /* A component's place in the blueprint: its own relative transform, then its parent's, up to the root. */
        private static Matrix4x4 GetPlacement(string name, Dictionary<string, UObject> components, Dictionary<string, string> parents, Dictionary<string, Matrix4x4> placed, int depth)
        {
            Matrix4x4 placement;
            if (placed.TryGetValue(name, out placement))
                return placement;

            UObject component;
            placement = components.TryGetValue(name, out component) ? GetRelativeTransform(component) : Matrix4x4.Identity;

            string parent;
            if (depth < 32 && parents.TryGetValue(name, out parent))
                placement = placement * GetPlacement(parent, components, parents, placed, depth + 1);

            placed[name] = placement;
            return placement;
        }


        private static Matrix4x4 GetRelativeTransform(UObject component)
        {
            FVector location = component.GetOrDefault<FVector>("RelativeLocation", new FVector(0f, 0f, 0f));
            FRotator rotation = component.GetOrDefault<FRotator>("RelativeRotation", new FRotator(0f, 0f, 0f));
            FVector scale = component.GetOrDefault<FVector>("RelativeScale3D", new FVector(1f, 1f, 1f));

            return Matrix4x4.CreateScale((float)scale.X, (float)scale.Y, (float)scale.Z)
                * CreateRotator((float)rotation.Pitch, (float)rotation.Yaw, (float)rotation.Roll)
                * Matrix4x4.CreateTranslation((float)location.X, (float)location.Y, (float)location.Z);
        }


        private static bool IsHidden(UObject component)
        {
            return component.GetOrDefault<bool>("bHiddenInGame", false) || component.GetOrDefault<bool>("bVisible", true) == false;
        }






        private void AddMeshComponent(UObject component, Matrix4x4 transform, TileModel model)
        {
            MeshGeometry mesh = this.GetMesh(component.GetOrDefault<FPackageIndex>("StaticMesh", null));
            if (mesh == null)
                return;

            /* An instanced component draws its mesh once per instance and never at its own place; without its instance data it draws nothing. */
            UInstancedStaticMeshComponent instanced = component as UInstancedStaticMeshComponent;
            if (component.ExportType == "StaticMeshComponent" && instanced == null)
            {
                model.Parts.Add(new MeshInstance(mesh, transform));
                return;
            }

            if (instanced != null && instanced.PerInstanceSMData != null && instanced.PerInstanceSMData.Length > 0)
            {
                foreach (FTransform instance in instanced.PerInstanceSMData.Select(data => data.TransformData))
                    model.Parts.Add(new MeshInstance(mesh, CreateTransform(instance) * transform));

                return;
            }

            foreach (Matrix4x4 instance in this.ReadStoredInstances(component))
                model.Parts.Add(new MeshInstance(mesh, instance * transform));
        }


        /*
            * The instances of an instanced component as its package stores them, for engines whose instance data the archive reader leaves
            * out (4.13 stores each instance as a matrix with two light map offsets).
            * They follow the component's properties as one bulk array: its element size (64, or 80 with the offsets), its count, then the
            * elements, each starting with the instance's matrix. The array is found by its shape, and by its count when the component says
            * how many instances it has.
        */
        private List<Matrix4x4> ReadStoredInstances(UObject component)
        {
            List<Matrix4x4> instances = new List<Matrix4x4>();
            byte[] data = this.GetStoredData(component);
            if (data == null || data.Length < 8)
                return instances;

            int expectedCount = component.GetOrDefault<int>("NumBuiltInstances", -1);
            for (int offset = 0; offset + 8 <= data.Length; offset++)
            {
                int elementSize = BitConverter.ToInt32(data, offset);
                if (elementSize != 64 && elementSize != 80)
                    continue;

                int count = BitConverter.ToInt32(data, offset + 4);
                if (count <= 0 || (expectedCount > 0 && count != expectedCount) || (long)count * elementSize > data.Length - offset - 8)
                    continue;

                List<Matrix4x4> found = new List<Matrix4x4>();
                for (int i = 0; i < count; i++)
                {
                    Matrix4x4 matrix;
                    if (TryReadInstanceMatrix(data, offset + 8 + i * elementSize, out matrix) == false)
                        break;

                    found.Add(matrix);
                }

                if (found.Count == count)
                    return found;
            }

            return instances;
        }


        /* An Unreal FMatrix: rows of four floats, the last one the translation, the last column 0, 0, 0, 1. */
        private static bool TryReadInstanceMatrix(byte[] data, int offset, out Matrix4x4 matrix)
        {
            float[] values = new float[16];
            for (int i = 0; i < 16; i++)
            {
                values[i] = BitConverter.ToSingle(data, offset + i * 4);
                if (float.IsFinite(values[i]) == false)
                {
                    matrix = Matrix4x4.Identity;
                    return false;
                }
            }

            matrix = new Matrix4x4(values[0], values[1], values[2], values[3], values[4], values[5], values[6], values[7], values[8], values[9], values[10], values[11], values[12], values[13], values[14], values[15]);

            bool isAffine = Math.Abs(values[3]) < 0.001f && Math.Abs(values[7]) < 0.001f && Math.Abs(values[11]) < 0.001f && Math.Abs(values[15] - 1f) < 0.001f;
            bool isScaled = new Vector3(values[0], values[1], values[2]).Length() > 0.001f && new Vector3(values[4], values[5], values[6]).Length() > 0.001f && new Vector3(values[8], values[9], values[10]).Length() > 0.001f;
            bool isNear = Math.Abs(values[12]) < 100000f && Math.Abs(values[13]) < 100000f && Math.Abs(values[14]) < 100000f;

            return isAffine && isScaled && isNear;
        }


        /* What the package stores after a component's properties, read with UAssetAPI; null when the package or the component can't be read. */
        private byte[] GetStoredData(UObject component)
        {
            if (component.Owner == null)
                return null;

            string packagePath = component.Owner.Name;
            PackageAsset asset;
            if (this.storedPackages.TryGetValue(packagePath, out asset) == false)
            {
                asset = this.ReadStoredPackage(packagePath);
                this.storedPackages[packagePath] = asset;
            }

            if (asset == null)
                return null;

            PackageExportData export = asset.Exports.FirstOrDefault(candidate => candidate.ObjectName != null && string.Equals(candidate.ObjectName.ToString(), component.Name, StringComparison.Ordinal));
            return export == null ? null : export.Extras;
        }


        private PackageAsset ReadStoredPackage(string packagePath)
        {
            try
            {
                IReadOnlyDictionary<string, byte[]> files;
                if (this.provider.TrySavePackage(packagePath, out files) == false && this.provider.TrySavePackage(packagePath + ".uasset", out files) == false)
                    return null;

                byte[] uasset = files.Where(file => file.Key.EndsWith(".uasset", StringComparison.OrdinalIgnoreCase)).Select(file => file.Value).FirstOrDefault();
                byte[] uexp = files.Where(file => file.Key.EndsWith(".uexp", StringComparison.OrdinalIgnoreCase)).Select(file => file.Value).FirstOrDefault();
                if (PackageExport.IsClassicPackage(uasset) == false)
                    return null;

                bool isSplit = uexp != null && uexp.Length > 0;
                using (System.IO.MemoryStream stream = new System.IO.MemoryStream())
                {
                    stream.Write(uasset, 0, uasset.Length);
                    if (isSplit)
                        stream.Write(uexp, 0, uexp.Length);

                    stream.Position = 0;
                    return new PackageAsset(new UAssetAPI.AssetBinaryReader(stream, null), PackageExport.GetEngineVersion(this.game), null, isSplit);
                }
            }
            catch (Exception)
            {
                return null;
            }
        }


        /* ETileVariation's values by name, in the order of the enum. */
        private static readonly string[] variationNames = new string[] { "None", "BlueTag", "PinkTag", "YellowTag", "GreenTag", "Empty" };


        /*
            * The actors an ActorVariationSpawner can spawn, one per variation: each entry of its Variations list pairs an ETileVariation with an
            * actor class (a soft class path), whatever the members are called.
        */
        private void AddVariations(UObject spawner, Matrix4x4 transform, TileModel model)
        {
            foreach (FStructFallback entry in spawner.GetOrDefault<FStructFallback[]>("Variations", new FStructFallback[0]))
            {
                if (entry == null)
                    continue;

                int variation = -1;
                string classPath = "";
                foreach (FPropertyTag property in entry.Properties)
                {
                    object value = property.Tag == null ? null : property.Tag.GenericValue;
                    if (value == null)
                        continue;

                    string text = value.ToString() ?? "";
                    int parsed = ParseVariation(text);
                    if (parsed >= 0 && variation < 0)
                    {
                        variation = parsed;
                        continue;
                    }

                    string softPath = GetSoftPathText(value);
                    int subPath = softPath.IndexOf(':');
                    if (subPath >= 0)
                        softPath = softPath.Substring(0, subPath);

                    if (classPath.Length == 0 && softPath.StartsWith("/", StringComparison.Ordinal))
                        classPath = softPath;
                }

                TileModel actor = variation < 0 ? null : this.GetModelOfClass(classPath);
                if (actor == null)
                    continue;

                List<MeshInstance> parts;
                if (model.VariationParts.TryGetValue(variation, out parts) == false)
                {
                    parts = new List<MeshInstance>();
                    model.VariationParts[variation] = parts;
                }

                foreach (MeshInstance part in actor.Parts)
                    parts.Add(new MeshInstance(part.Mesh, part.Transform * transform));
            }
        }


        /* "ETileVariation::PinkTag", "PinkTag" or a byte value as the enum's value, -1 for anything else. */
        private static int ParseVariation(string text)
        {
            string name = text.Substring(text.LastIndexOf(':') + 1);
            int index = Array.FindIndex(variationNames, known => string.Equals(known, name, StringComparison.OrdinalIgnoreCase));
            if (index >= 0)
                return index;

            int number;
            return int.TryParse(text, out number) && number >= 0 && number < variationNames.Length ? number : -1;
        }


        /* What an actor class spawns as a model: "/Game/…/BP_X.BP_X_C" lives in the package "/Game/…/BP_X". Null when it names nothing drawable. */
        private TileModel GetModelOfClass(string element)
        {
            int dot = element.LastIndexOf('.');
            string packagePath = dot > element.LastIndexOf('/') ? element.Substring(0, dot) : element;
            string className = packagePath.Substring(packagePath.LastIndexOf('/') + 1);
            if (packagePath.Length == 0 || skippedActorNames.Any(skipped => className.IndexOf(skipped, StringComparison.OrdinalIgnoreCase) >= 0))
                return null;

            return this.GetModel(packagePath, 1);
        }


        private void AddChildActor(UObject component, Matrix4x4 transform, TileModel model, int depth)
        {
            UObject actorClass;
            FPackageIndex reference = component.GetOrDefault<FPackageIndex>("ChildActorClass", null);
            if (reference == null || reference.IsNull || reference.TryLoad(out actorClass) == false || actorClass == null || actorClass.Owner == null)
                return;

            string className = actorClass.Name ?? "";
            if (skippedActorNames.Any(skipped => className.IndexOf(skipped, StringComparison.OrdinalIgnoreCase) >= 0))
                return;

            /* A blueprint class lives in the package of the same name. */
            TileModel child = this.GetModel(actorClass.Owner.Name, depth + 1);
            foreach (MeshInstance part in child.Parts)
                model.Parts.Add(new MeshInstance(part.Mesh, part.Transform * transform));
        }


        private static Matrix4x4 CreateTransform(FTransform transform)
        {
            Quaternion rotation = new Quaternion((float)transform.Rotation.X, (float)transform.Rotation.Y, (float)transform.Rotation.Z, (float)transform.Rotation.W);

            return Matrix4x4.CreateScale((float)transform.Scale3D.X, (float)transform.Scale3D.Y, (float)transform.Scale3D.Z)
                * Matrix4x4.CreateFromQuaternion(rotation)
                * Matrix4x4.CreateTranslation((float)transform.Translation.X, (float)transform.Translation.Y, (float)transform.Translation.Z);
        }


        /* Unreal's rotator as a matrix (FRotationMatrix): yaw turns x towards y, which is clockwise seen from above with y pointing south. */
        public static Matrix4x4 CreateRotator(float pitchDegrees, float yawDegrees, float rollDegrees)
        {
            double pitch = pitchDegrees * Math.PI / 180.0;
            double yaw = yawDegrees * Math.PI / 180.0;
            double roll = rollDegrees * Math.PI / 180.0;

            float sp = (float)Math.Sin(pitch);
            float cp = (float)Math.Cos(pitch);
            float sy = (float)Math.Sin(yaw);
            float cy = (float)Math.Cos(yaw);
            float sr = (float)Math.Sin(roll);
            float cr = (float)Math.Cos(roll);

            return new Matrix4x4(
                cp * cy, cp * sy, sp, 0f,
                sr * sp * cy - cr * sy, sr * sp * sy + cr * cy, -sr * cp, 0f,
                -(cr * sp * cy + sr * sy), cy * sr - cr * sp * sy, cr * cp, 0f,
                0f, 0f, 0f, 1f);
        }






        /* A mesh read once and kept, null when it can't be read, has no render data or is grass (thousands of instances, nothing to see from above). */
        private MeshGeometry GetMesh(FPackageIndex reference)
        {
            UObject meshObject;
            if (reference == null || reference.IsNull || reference.TryLoad(out meshObject) == false || meshObject == null)
                return null;

            string key = (meshObject.Owner == null ? "" : meshObject.Owner.Name) + "." + meshObject.Name;
            MeshGeometry mesh;
            if (this.meshes.TryGetValue(key, out mesh))
                return mesh;

            mesh = null;
            string name = meshObject.Name ?? "";
            if (skippedMeshNames.Any(skipped => name.IndexOf(skipped, StringComparison.OrdinalIgnoreCase) >= 0) == false)
            {
                try
                {
                    mesh = ReadMesh(meshObject as UStaticMesh, name);
                }
                catch (Exception)
                {
                    mesh = null;
                }
            }

            this.meshes[key] = mesh;
            return mesh;
        }


        /* The most detailed LOD within the triangle budget, the least detailed one when none is. Normals are worked out from the triangles. */
        private static MeshGeometry ReadMesh(UStaticMesh staticMesh, string name)
        {
            if (staticMesh == null || staticMesh.RenderData == null || staticMesh.RenderData.LODs == null)
                return null;

            int budget = IsFoliage(name) ? foliageTriangleBudget : triangleBudget;
            FStaticMeshLODResources chosen = null;
            int[] chosenIndices = null;

            foreach (FStaticMeshLODResources lod in staticMesh.RenderData.LODs)
            {
                if (lod == null || lod.PositionVertexBuffer == null || lod.PositionVertexBuffer.Verts == null || lod.IndexBuffer == null)
                    continue;

                int[] indices = ReadIndices(lod);
                if (indices.Length < 3)
                    continue;

                chosen = lod;
                chosenIndices = indices;
                if (indices.Length / 3 <= budget)
                    break;
            }

            if (chosen == null)
                return null;


            FVector[] vertices = chosen.PositionVertexBuffer.Verts;
            float[] positions = new float[vertices.Length * 3];
            for (int i = 0; i < vertices.Length; i++)
            {
                positions[i * 3] = (float)vertices[i].X;
                positions[i * 3 + 1] = (float)vertices[i].Y;
                positions[i * 3 + 2] = (float)vertices[i].Z;
            }

            List<int> triangles = new List<int>(chosenIndices.Length);
            for (int i = 0; i + 2 < chosenIndices.Length; i += 3)
            {
                if (chosenIndices[i] < vertices.Length && chosenIndices[i + 1] < vertices.Length && chosenIndices[i + 2] < vertices.Length)
                {
                    triangles.Add(chosenIndices[i]);
                    triangles.Add(chosenIndices[i + 1]);
                    triangles.Add(chosenIndices[i + 2]);
                }
            }


            MeshGeometry mesh = new MeshGeometry();
            mesh.Name = name;
            mesh.Positions = positions;
            mesh.Indices = triangles.ToArray();
            mesh.Normals = ComputeNormals(positions, mesh.Indices);
            mesh.Color = GetMeshColor(name);
            return mesh;
        }


        /*
            * The LOD's indices. CUE4Parse has stored them in different shapes over its versions (16 and 32 bit arrays, raw bytes, an indexer),
            * so whatever the installed version offers is looked up by its type rather than by its name.
        */
        private static int[] ReadIndices(FStaticMeshLODResources lod)
        {
            object buffer = lod.IndexBuffer;
            const BindingFlags flags = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance;
            List<KeyValuePair<string, object>> values = new List<KeyValuePair<string, object>>();

            foreach (FieldInfo field in buffer.GetType().GetFields(flags))
                values.Add(new KeyValuePair<string, object>(field.Name, field.GetValue(buffer)));

            foreach (PropertyInfo property in buffer.GetType().GetProperties(flags))
            {
                if (property.GetIndexParameters().Length == 0 && property.CanRead)
                    values.Add(new KeyValuePair<string, object>(property.Name, property.GetValue(buffer)));
            }


            /* Typed arrays first, the larger one wins when both are filled. */
            int[] best = new int[0];
            foreach (object value in values.Select(pair => pair.Value))
            {
                int[] indices = null;
                if (value is uint[])
                    indices = ((uint[])value).Select(index => (int)index).ToArray();
                else if (value is ushort[])
                    indices = ((ushort[])value).Select(index => (int)index).ToArray();
                else if (value is int[])
                    indices = (int[])value;

                if (indices != null && indices.Length > best.Length)
                    best = indices;
            }

            if (best.Length > 0)
                return best;


            /* Raw storage, with a flag saying whether it holds 32 bit indices. */
            byte[] storage = values.Select(pair => pair.Value).OfType<byte[]>().OrderByDescending(bytes => bytes.Length).FirstOrDefault();
            if (storage != null && storage.Length > 0)
            {
                bool is32Bit = values.Where(pair => pair.Value is bool && pair.Key.IndexOf("32", StringComparison.Ordinal) >= 0).Select(pair => (bool)pair.Value).FirstOrDefault();
                int size = is32Bit ? 4 : 2;
                int[] indices = new int[storage.Length / size];
                for (int i = 0; i < indices.Length; i++)
                    indices[i] = is32Bit ? BitConverter.ToInt32(storage, i * size) : BitConverter.ToUInt16(storage, i * size);

                return indices;
            }


            /* An indexer with a Length or Count. */
            PropertyInfo indexer = buffer.GetType().GetProperties(flags).FirstOrDefault(property => property.GetIndexParameters().Length == 1 && property.GetIndexParameters()[0].ParameterType == typeof(int));
            object countValue = values.Where(pair => pair.Key == "Length" || pair.Key == "Count" || pair.Key == "Num").Select(pair => pair.Value).FirstOrDefault(value => value is int);
            if (indexer != null && countValue != null)
            {
                int[] indices = new int[(int)countValue];
                for (int i = 0; i < indices.Length; i++)
                    indices[i] = Convert.ToInt32(indexer.GetValue(buffer, new object[] { i }));

                return indices;
            }

            return new int[0];
        }


        /*
            * Every vertex gets the area-weighted average of the faces around it. Which way the faces wind isn't trusted: the normals are turned
            * to point away from the middle of the mesh, or up for a flat mesh such as the ground, because the view lights only the side a normal points to.
        */
        private static float[] ComputeNormals(float[] positions, int[] indices)
        {
            Vector3[] sums = new Vector3[positions.Length / 3];
            Vector3 minimum = new Vector3(float.MaxValue);
            Vector3 maximum = new Vector3(float.MinValue);
            for (int i = 0; i < sums.Length; i++)
            {
                Vector3 position = new Vector3(positions[i * 3], positions[i * 3 + 1], positions[i * 3 + 2]);
                minimum = Vector3.Min(minimum, position);
                maximum = Vector3.Max(maximum, position);
            }

            Vector3 middle = (minimum + maximum) / 2f;
            double outward = 0;
            double upward = 0;

            for (int i = 0; i + 2 < indices.Length; i += 3)
            {
                Vector3 a = new Vector3(positions[indices[i] * 3], positions[indices[i] * 3 + 1], positions[indices[i] * 3 + 2]);
                Vector3 b = new Vector3(positions[indices[i + 1] * 3], positions[indices[i + 1] * 3 + 1], positions[indices[i + 1] * 3 + 2]);
                Vector3 c = new Vector3(positions[indices[i + 2] * 3], positions[indices[i + 2] * 3 + 1], positions[indices[i + 2] * 3 + 2]);
                Vector3 face = Vector3.Cross(b - a, c - a);

                sums[indices[i]] += face;
                sums[indices[i + 1]] += face;
                sums[indices[i + 2]] += face;
                outward += Vector3.Dot(face, (a + b + c) / 3f - middle);
                upward += face.Z;
            }

            Vector3 size = maximum - minimum;
            bool isFlat = size.Z < 0.1f * Math.Max(size.X, size.Y);
            float sign = (isFlat ? upward : outward) < 0 ? -1f : 1f;

            float[] normals = new float[positions.Length];
            for (int i = 0; i < sums.Length; i++)
            {
                Vector3 normal = sums[i].LengthSquared() > 0f ? Vector3.Normalize(sums[i]) * sign : Vector3.UnitZ;
                normals[i * 3] = normal.X;
                normals[i * 3 + 1] = normal.Y;
                normals[i * 3 + 2] = normal.Z;
            }

            return normals;
        }


        private static bool IsFoliage(string name)
        {
            return ContainsAny(name, "Tree", "Bush", "Fern", "Plant", "Leaves", "Foliage", "Shrub", "Corn", "Hedge");
        }


        /* The planner draws no textures: a mesh gets a color from what its name says it is. */
        private static Color GetMeshColor(string name)
        {
            if (ContainsAny(name, "Leaves", "Leaf", "Fern", "Plant", "Bush", "Shrub", "Hedge", "Foliage", "Corn", "Moss"))
                return Color.FromArgb(86, 128, 62);
            if (ContainsAny(name, "Tree", "Trunk", "Log", "Stump", "Branch", "Root"))
                return Color.FromArgb(104, 88, 70);
            if (ContainsAny(name, "Rock", "Stone", "Cliff", "Boulder", "Concrete", "Brick", "Gravel"))
                return Color.FromArgb(132, 130, 126);
            if (ContainsAny(name, "_GT_", "Ground", "Terrain", "Dirt", "Mud", "Soil"))
                return Color.FromArgb(112, 98, 78);
            if (ContainsAny(name, "Wood", "Plank", "Pallet", "Fence", "Crate", "Barrel", "Shack", "Cabin", "Barn", "Lumber"))
                return Color.FromArgb(138, 106, 76);
            if (ContainsAny(name, "Metal", "Pipe", "Tank", "Rail", "Car", "Truck", "Machine", "Generator", "Tower", "Iron", "Steel"))
                return Color.FromArgb(110, 116, 124);
            if (ContainsAny(name, "Water", "Puddle"))
                return Color.FromArgb(76, 104, 128);
            if (ContainsAny(name, "Roof", "Shingle"))
                return Color.FromArgb(120, 84, 72);

            return Color.FromArgb(150, 146, 138);
        }


        private static bool ContainsAny(string text, params string[] words)
        {
            return words.Any(word => text.IndexOf(word, StringComparison.OrdinalIgnoreCase) >= 0);
        }
    }






    /* Places one tile per group of a map, the one the user chose for it or one picked by Weight with the given roll, where the 3D view draws them. */
    public static class TileSceneBuilder
    {
        /* Unreal units in one cell: ProceduralTileWidth and ProceduralTileHeight of ProceduralGenerationData, 16 m. */
        public const float CellSize = 1600f;


        /* Unreal (x east, y south, z up, cm) to the 3D view (x east, y up, z south, cells). */
        private static readonly Matrix4x4 toScene = new Matrix4x4(
            1f / CellSize, 0f, 0f, 0f,
            0f, 0f, 1f / CellSize, 0f,
            0f, 1f / CellSize, 0f, 0f,
            0f, 0f, 0f, 1f);


        /* The game puts two exit gates on every map. */
        public const int ExitCount = 2;


        /* The tile the user chose for a group (by its first cell) while it still fits there, null otherwise. chosenTiles maps a cell index to a package path. */
        public static TileInfo GetChosenTile(TileGroup group, IReadOnlyDictionary<int, string> chosenTiles)
        {
            string chosenPath;
            if (chosenTiles == null || group.Cells.Count == 0 || chosenTiles.TryGetValue(group.Cells[0], out chosenPath) == false)
                return null;

            return group.Candidates.FirstOrDefault(tile => string.Equals(tile.PackagePath, chosenPath, StringComparison.OrdinalIgnoreCase));
        }


        /*
            * The tile every group shows, picked in the game's order (SpawnRequiredTiles, then FillMatrix):
            * - The user's choices first.
            * - The exits, as SpawnEscape places them: the realm's and the common escape tiles, the largest first, each tried on every cell in a
            *   random order with that cell as its top-left corner, turned and allowed as AEscapeTile::CheckSpawnCondition says (a straight
            *   piece of wall, never a corner; see TileCatalog.PlaceEscape) and keeping its spacing. Two of them, fewer when the user chose some.
            *   An escape tile can cover several cells; groups it takes cells from are covered again around it.
            * - Every other group in reading order, by Weight among its tiles that aren't escape tiles, haven't reached their use limit (MaximumCount,
            *   once for a main building) and keep their spacing (MinimumSpacing, MaximumSpacing). When none of them can, the game moves on to smaller
            *   tiles: the group is covered again with them (TileCatalog.Split), and only keeps its block-out when nothing smaller fits either
            *   (UsedUpCount counts those). The smaller groups are keys of the result, not groups of the matches.
        */
        public static Dictionary<TileGroup, TileInfo> PickTiles(TileMap map, TileMatches matches, int seed, IReadOnlyDictionary<int, string> chosenTiles)
        {
            Dictionary<TileGroup, TileInfo> picks = new Dictionary<TileGroup, TileInfo>();
            Dictionary<TileInfo, int> uses = new Dictionary<TileInfo, int>();
            List<TileGroup> open = new List<TileGroup>();
            int chosenExits = 0;

            foreach (TileGroup group in matches.Groups.Where(group => group.AsksForTile && group.Candidates.Count > 0))
            {
                TileInfo chosen = GetChosenTile(group, chosenTiles);
                if (chosen == null)
                {
                    open.Add(group);
                    continue;
                }

                Place(picks, uses, group, chosen);
                if (chosen.IsExit)
                    chosenExits++;
            }


            if (matches.Catalog != null)
            {
                int exitsLeft = Math.Max(0, ExitCount - chosenExits);
                List<TileGroup> exits = PlaceExits(map, matches.Catalog, seed, exitsLeft, picks, uses);

                /* Groups an escape tile took cells from: what's left of them is covered again, around the escape tile. */
                HashSet<int> exitCells = new HashSet<int>(exits.SelectMany(exit => exit.Cells));
                foreach (TileGroup group in open.Where(group => group.Cells.Any(exitCells.Contains)).ToList())
                {
                    open.Remove(group);
                    List<int> rest = group.Cells.Where(cell => exitCells.Contains(cell) == false).ToList();
                    if (rest.Count > 0)
                        open.AddRange(matches.Catalog.Cover(map, rest, int.MaxValue).Where(part => part.Candidates.Count > 0));
                }
            }


            foreach (TileGroup group in open.OrderBy(group => group.Y).ThenBy(group => group.X))
                PickGroup(map, matches, seed, group, picks, uses);

            return picks;
        }


        /* Up to count escape tiles, each the first that goes somewhere: largest tiles first, cells in a random order (the roll's). */
        private static List<TileGroup> PlaceExits(TileMap map, TileCatalog catalog, int seed, int count, Dictionary<TileGroup, TileInfo> picks, Dictionary<TileInfo, int> uses)
        {
            List<TileGroup> exits = new List<TileGroup>();
            bool[] covered = new bool[map.Width * map.Height];
            foreach (int cell in picks.Keys.SelectMany(group => group.Cells))
                covered[cell] = true;

            List<TileInfo> escapes = catalog.GetEscapeTiles(map.GetMapRealm());
            for (int index = 0; index < count; index++)
            {
                List<int> cells = Enumerable.Range(0, covered.Length).OrderBy(cell => TileGroup.Hash(cell, seed + 7919 + index * 104729)).ToList();
                TileGroup placed = null;
                foreach (TileInfo tile in escapes.Where(escape => GetUses(uses, escape) < escape.UseLimit))
                {
                    foreach (int cell in cells)
                    {
                        if (covered[cell])
                            continue;

                        TileGroup exit = catalog.PlaceEscape(map, tile, cell % map.Width, cell / map.Width, covered);
                        if (exit != null && IsSpaced(picks, exit, tile))
                        {
                            placed = exit;
                            break;
                        }
                    }

                    if (placed != null)
                        break;
                }

                if (placed == null)
                    break;

                Place(picks, uses, placed, placed.Candidates[0]);
                foreach (int cell in placed.Cells)
                    covered[cell] = true;

                exits.Add(placed);
            }

            return exits;
        }


        /* One group, or the smaller groups it's covered again with when none of its tiles can go there. */
        private static void PickGroup(TileMap map, TileMatches matches, int seed, TileGroup group, Dictionary<TileGroup, TileInfo> picks, Dictionary<TileInfo, int> uses)
        {
            Func<TileInfo, bool> allowed = candidate => candidate.IsExit == false && GetUses(uses, candidate) < candidate.UseLimit && IsSpaced(picks, group, candidate);
            if (group.Candidates.Any(allowed))
            {
                Place(picks, uses, group, group.Pick(seed, allowed));
                return;
            }

            if (matches.Catalog == null)
                return;

            foreach (TileGroup part in matches.Catalog.Split(map, group).Where(part => part.Candidates.Count > 0).OrderBy(part => part.Y).ThenBy(part => part.X))
                PickGroup(map, matches, seed, part, picks, uses);
        }


        private static void Place(Dictionary<TileGroup, TileInfo> picks, Dictionary<TileInfo, int> uses, TileGroup group, TileInfo tile)
        {
            picks[group] = tile;
            CountUse(uses, tile);
        }


        /*
            * Whether a tile keeps its spacing at the group's top-left cell, as CheckSpacingConditions and HasTileInRange count it: cells around it,
            * as far as the spacing in every direction, holding a tile of the same blueprint (with TypeSpacing, of the same Type).
            * No such tile within MinimumSpacing; and once there is one on the map, one within MaximumSpacing + 1.
        */
        private static bool IsSpaced(Dictionary<TileGroup, TileInfo> picks, TileGroup group, TileInfo tile)
        {
            if (tile.MinimumSpacing <= 0 && tile.MaximumSpacing <= 0)
                return true;

            List<TileGroup> kin = picks.Where(pick => tile.TypeSpacing ? pick.Value.Type == tile.Type : string.Equals(pick.Value.PackagePath, tile.PackagePath, StringComparison.OrdinalIgnoreCase))
                .Select(pick => pick.Key).ToList();

            if (tile.MinimumSpacing > 0 && kin.Any(other => GetDistance(group, other) <= tile.MinimumSpacing))
                return false;

            if (tile.MaximumSpacing > 0 && kin.Count > 0 && kin.Any(other => GetDistance(group, other) <= tile.MaximumSpacing + 1) == false)
                return false;

            return true;
        }


        /* Cells from the group's top-left cell to the nearest cell of the other group, diagonal steps counting one. */
        private static int GetDistance(TileGroup group, TileGroup other)
        {
            int dx = Math.Max(0, Math.Max(other.X - group.X, group.X - (other.X + other.Width - 1)));
            int dy = Math.Max(0, Math.Max(other.Y - group.Y, group.Y - (other.Y + other.Height - 1)));
            return Math.Max(dx, dy);
        }


        /* The pick that covers a cell, with the group it was picked for (a smaller one when the cell's group was covered again). */
        public static bool TryFindPick(Dictionary<TileGroup, TileInfo> picks, int cell, out TileGroup pickedGroup, out TileInfo tile)
        {
            foreach (KeyValuePair<TileGroup, TileInfo> pick in picks)
            {
                if (pick.Key.Cells.Contains(cell))
                {
                    pickedGroup = pick.Key;
                    tile = pick.Value;
                    return true;
                }
            }

            pickedGroup = null;
            tile = null;
            return false;
        }


        /*
            * The rotation a tile is placed with: the cell's, turned further at random the way the game turns it (TileGroup.GetRotationFor).
            * An escape tile too, as the game places it with the cell's rotation: at 0° it leads out north and its gate opens south, into the level,
            * and the templates turn border cells so their facing points out of the map (north on the top row, west on the left column).
            * Only on a cell without a rotation (no path), where the game would turn it at random, it's turned so its gate faces the playable area.
        */
        public static int GetPlacedRotation(TileMap map, TileGroup group, TileInfo tile, int seed)
        {
            int inward = tile.IsExit && group.IsRotationFixed == false ? GetGateInward(map, group) : -1;
            if (inward < 0)
                return group.GetRotationFor(tile, seed);

            const int facing = 2;
            return ((inward - facing + 4) % 4) * 90;
        }


        /*
            * The side (0 north, 1 east, 2 south, 3 west) an exit gate in the group should face: across from the way out on a straight piece of wall;
            * elsewhere (corners, notches, cells the user chose) the playable neighbor with the most playable cells behind it, ties going to the side
            * whose opposite is outside; with no playable neighbor at all, the playable area's middle. -1 only when the map has no playable cell.
        */
        public static int GetGateInward(TileMap map, TileGroup group)
        {
            int x = group.X + (group.Width - 1) / 2;
            int y = group.Y + (group.Height - 1) / 2;

            int exitSide = GetExitSide(map, x, y);
            if (exitSide >= 0)
                return (exitSide + 2) % 4;

            int[,] directions = new int[,] { { 0, -1 }, { 1, 0 }, { 0, 1 }, { -1, 0 } };
            int best = -1;
            int bestScore = 0;
            for (int i = 0; i < 4; i++)
            {
                int dx = directions[i, 0];
                int dy = directions[i, 1];
                int stepX = i == 1 ? group.X + group.Width : i == 3 ? group.X - 1 : x;
                int stepY = i == 2 ? group.Y + group.Height : i == 0 ? group.Y - 1 : y;
                if (IsPlayable(map, stepX, stepY) == false)
                    continue;

                int score = 0;
                for (int cellX = stepX, cellY = stepY; map.IsInside(cellX, cellY); cellX += dx, cellY += dy)
                {
                    if (IsPlayable(map, cellX, cellY))
                        score += 2;
                }

                if (IsOutside(map, x - dx, y - dy))
                    score++;

                if (score > bestScore)
                {
                    bestScore = score;
                    best = i;
                }
            }

            if (best >= 0)
                return best;

            double sumX = 0;
            double sumY = 0;
            int count = 0;
            for (int cellY = 0; cellY < map.Height; cellY++)
            {
                for (int cellX = 0; cellX < map.Width; cellX++)
                {
                    if (IsPlayable(map, cellX, cellY))
                    {
                        sumX += cellX - x;
                        sumY += cellY - y;
                        count++;
                    }
                }
            }

            if (count == 0)
                return -1;

            return Math.Abs(sumX) >= Math.Abs(sumY) ? (sumX >= 0 ? 1 : 3) : (sumY >= 0 ? 2 : 0);
        }


        /* Whether the cell next to a border tile, on the given side of the tile turned by rotation, is a border tile too. */
        private static bool IsBorderJoined(TileMap map, TileGroup group, int rotation, int side)
        {
            int[,] offsets = new int[,] { { 0, -1 }, { 1, 0 }, { 0, 1 }, { -1, 0 } };
            int dx = offsets[side, 0];
            int dy = offsets[side, 1];

            /* A quarter turn clockwise, with y pointing south: east becomes south, north becomes east. */
            for (int turn = 0; turn < (rotation / 90) % 4; turn++)
            {
                int turned = -dy;
                dy = dx;
                dx = turned;
            }

            int x = group.X + dx;
            int y = group.Y + dy;
            return map.IsInside(x, y) && map.GetTileType(x, y) == TileType.Blocker;
        }


        private static void CountUse(Dictionary<TileInfo, int> uses, TileInfo tile)
        {
            uses[tile] = GetUses(uses, tile) + 1;
        }


        private static int GetUses(Dictionary<TileInfo, int> uses, TileInfo tile)
        {
            int count;
            return uses.TryGetValue(tile, out count) ? count : 0;
        }


        /*
            * The side (0 north, 1 east, 2 south, 3 west) an exit in this cell would lead out through, -1 when the game wouldn't put one there
            * (TileCatalog.GetEscapeRotation, the game's own rule: a straight piece of wall, never a corner). The block-out puts its gates there
            * when no game tiles are drawn.
        */
        public static int GetExitSide(TileMap map, int x, int y)
        {
            switch (TileCatalog.GetEscapeRotation(map, x, y))
            {
                case 0: return 0;
                case 90: return 1;
                case 180: return 2;
                case 270: return 3;
                default: return -1;
            }
        }


        private static bool IsOutside(TileMap map, int x, int y)
        {
            return map.IsInside(x, y) == false || map.GetTileType(x, y) == TileType.None;
        }


        private static bool IsPlayable(TileMap map, int x, int y)
        {
            return map.IsInside(x, y) && map.GetTileType(x, y) != TileType.None && map.GetTileType(x, y) != TileType.Blocker;
        }


        public static TileScene Build(TileMap map, TileMatches matches, TileModelReader reader, int seed, IReadOnlyDictionary<int, string> chosenTiles, int choiceVersion, Action<int, int> progress, CancellationToken cancellation)
        {
            TileScene scene = new TileScene();
            scene.Map = map;
            scene.Matches = matches;
            scene.Seed = seed;
            scene.ChoiceVersion = choiceVersion;
            scene.CoveredCells = new bool[map.Width * map.Height];

            Dictionary<TileGroup, TileInfo> picks = PickTiles(map, matches, seed, chosenTiles);
            List<TileGroup> groups = picks.Keys.ToList();
            HashSet<int> pickedCells = new HashSet<int>(groups.SelectMany(group => group.Cells));
            scene.UsedUpCount = matches.Groups.Count(group => group.AsksForTile && group.Candidates.Count > 0 && group.Cells.Any(pickedCells.Contains) == false);

            for (int i = 0; i < groups.Count; i++)
            {
                cancellation.ThrowIfCancellationRequested();

                TileGroup group = groups[i];
                TileInfo tile = picks[group];
                TileModel model = reader.GetModel(tile.PackagePath);

                if (model.Parts.Count == 0)
                {
                    scene.EmptyCount++;
                }
                else
                {
                    /* A tile's origin is its middle; it turns about it with the cell's rotation. */
                    float centerX = (group.X + group.Width / 2f) * CellSize;
                    float centerY = (group.Y + group.Height / 2f) * CellSize;
                    int rotation = GetPlacedRotation(map, group, tile, seed);
                    Matrix4x4 placement = TileModelReader.CreateRotator(0f, rotation, 0f) * Matrix4x4.CreateTranslation(centerX, centerY, 0f) * toScene;

                    foreach (MeshInstance part in model.Parts)
                        scene.Instances.Add(new MeshInstance(part.Mesh, part.Transform * placement));

                    List<MeshInstance> variationParts;
                    if (model.VariationParts.TryGetValue(map.GetVariation(group.X, group.Y), out variationParts))
                    {
                        foreach (MeshInstance part in variationParts)
                            scene.Instances.Add(new MeshInstance(part.Mesh, part.Transform * placement));
                    }

                    foreach (KeyValuePair<int, List<MeshInstance>> border in model.BorderParts)
                    {
                        if (IsBorderJoined(map, group, rotation, border.Key))
                        {
                            foreach (MeshInstance part in border.Value)
                                scene.Instances.Add(new MeshInstance(part.Mesh, part.Transform * placement));
                        }
                    }

                    /* Border tiles inherit the base tile's spawners but the game never spawns anything on them, except an escape tile's exit gate. */
                    foreach (SpawnPoint spawn in model.Spawns)
                    {
                        if (tile.Type != TileType.Blocker || spawn.Kind == SpawnKind.ExitGate)
                            scene.Spawns.Add(new SpawnPoint(spawn.Kind, spawn.Transform * placement, spawn.ModelOffset));
                    }

                    foreach (int cell in group.Cells)
                        scene.CoveredCells[cell] = true;

                    scene.PlacedCount++;
                }

                if (progress != null)
                    progress(i + 1, groups.Count);
            }

            return scene;
        }
    }
}
