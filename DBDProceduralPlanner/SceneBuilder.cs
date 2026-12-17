using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Numerics;






namespace DBDProceduralPlanner
{
    /* Triangles and lines of a 3D scene: per vertex its position, normal and color (x, y, z, nx, ny, nz, r, g, b, a). */
    public sealed class SceneGeometry
    {
        public const int Stride = 10;

        public List<float> OpaqueTriangles { get; private set; } = new List<float>();
        public List<float> TransparentTriangles { get; private set; } = new List<float>();

        /* Per vertex: x, y, z, r, g, b, a. */
        public List<float> Lines { get; private set; } = new List<float>();
    }






    /*
        * A block-out of a tile map: a rough 3D picture of what each cell asks the game for, not the game's own tiles.
        * One cell is one unit, x goes east and z south like the 2D map's columns and rows, y is up.
        * Forests are pine trees as many as the density says, mazes are low walls, blockers are fences that join up (with two exit gates when
        * no game tiles are drawn), the main building is a house with a pitched roof, a shack a small plank hut, landmarks a flag on a plinth,
        * signature pieces a tall octagon.
        * Paths are roads on the ground.
        * Cells the game's own tiles are drawn on (covered cells) are left out.
    */
    public sealed class SceneBuilder
    {
        private const float roadHeight = 0.012f;
        private const float markHeight = 0.02f;

        /* Real sizes in cells (16 m): a 2.4 m fence, a 6.4 m wide and 3.8 m high exit gate, house walls of 5.8 m. */
        private const float fenceHeight = 0.15f;
        private const float fencePost = 0.018f;
        private const float gateHalfWidth = 0.2f;
        private const float gateHeight = 0.24f;
        private const float houseWallHeight = 0.36f;

        private readonly TileMap map;
        private readonly TileColors colors;
        private readonly Color groundColor;
        private readonly Color gridColor;
        private readonly bool[] coveredCells;
        private readonly SceneGeometry geometry = new SceneGeometry();

        /* Border cells drawn as exit gates, by cell index, with the side the exit leads out through. */
        private Dictionary<int, int> exitSides = new Dictionary<int, int>();


        /* coveredCells may be null: nothing is covered. */
        public SceneBuilder(TileMap map, TileColors colors, Color groundColor, Color gridColor, bool[] coveredCells)
        {
            this.map = map;
            this.colors = colors;
            this.groundColor = groundColor;
            this.gridColor = gridColor;
            this.coveredCells = coveredCells != null && coveredCells.Length == map.Width * map.Height ? coveredCells : null;
        }


        public SceneGeometry Build()
        {
            MapPieces pieces = new MapPieces(this.map);
            this.exitSides = this.ChooseExits();

            for (int y = 0; y < this.map.Height; y++)
            {
                for (int x = 0; x < this.map.Width; x++)
                {
                    if (this.IsCovered(y * this.map.Width + x))
                        continue;

                    this.AddGround(x, y);
                    this.AddRoad(x, y);
                    this.AddContent(x, y);
                    this.AddFacing(x, y);
                }
            }

            foreach (MapPiece piece in pieces.Pieces)
            {
                if (MapPieces.IsStructure(piece.Type) && piece.Cells.Any(this.IsCovered) == false)
                    this.AddStructure(piece, pieces);
            }

            this.AddGrid();
            return this.geometry;
        }






        private bool IsCovered(int cell)
        {
            return this.coveredCells != null && this.coveredCells[cell];
        }


        /*
            * Two border cells that could hold an exit gate (see TileSceneBuilder.GetExitSide), the second far from the first. Only for a block-out
            * of the whole map: once the game's tiles are drawn, the escape tiles they picked show the exits.
        */
        private Dictionary<int, int> ChooseExits()
        {
            Dictionary<int, int> exits = new Dictionary<int, int>();
            if (this.coveredCells != null && this.coveredCells.Any(cell => cell))
                return exits;

            int width = this.map.Width;
            List<int> cells = new List<int>();
            for (int cell = 0; cell < width * this.map.Height; cell++)
            {
                int x = cell % width;
                int y = cell / width;
                if (this.map.GetTileType(x, y) == TileType.Blocker && this.map.GetNumber(x, y) > 0 && TileSceneBuilder.GetExitSide(this.map, x, y) >= 0)
                    cells.Add(cell);
            }

            List<int> order = cells.OrderBy(cell => TileGroup.Hash(cell, 7919)).ToList();
            while (exits.Count < TileSceneBuilder.ExitCount && order.Count > 0)
            {
                int next = order[0];
                if (exits.Count > 0)
                {
                    Func<int, double> distance = cell => exits.Keys.Min(other => Math.Sqrt(Math.Pow(cell % width - other % width, 2) + Math.Pow(cell / width - other / width, 2)));
                    double farthest = order.Max(distance);
                    next = order.First(cell => distance(cell) >= farthest / 2);
                }

                exits[next] = TileSceneBuilder.GetExitSide(this.map, next % width, next / width);
                order.Remove(next);
            }

            return exits;
        }


        /* The same random-looking numbers every time for the same cell, so the scene doesn't change between redraws. */
        private static float Noise(int x, int y, int salt)
        {
            unchecked
            {
                uint hash = (uint)(x * 73856093) ^ (uint)(y * 19349663) ^ (uint)(salt * 83492791);
                hash ^= hash >> 13;
                hash *= 0x5BD1E995;
                hash ^= hash >> 15;
                return (hash & 0xFFFF) / 65535f;
            }
        }


        private static Color Shade(Color color, float amount)
        {
            return amount >= 0 ? TileColors.Blend(color, Color.White, amount) : TileColors.Blend(color, Color.Black, -amount);
        }


        private void AddVertex(List<float> target, Vector3 position, Vector3 normal, Color color)
        {
            target.Add(position.X);
            target.Add(position.Y);
            target.Add(position.Z);
            target.Add(normal.X);
            target.Add(normal.Y);
            target.Add(normal.Z);
            target.Add(color.R / 255f);
            target.Add(color.G / 255f);
            target.Add(color.B / 255f);
            target.Add(color.A / 255f);
        }


        /* One triangle, its normal worked out from its corners (counter-clockwise seen from outside). */
        private void AddTriangle(Vector3 a, Vector3 b, Vector3 c, Color color)
        {
            Vector3 normal = Vector3.Cross(b - a, c - a);
            normal = normal.LengthSquared() > 0f ? Vector3.Normalize(normal) : Vector3.UnitY;

            List<float> target = color.A < 255 ? this.geometry.TransparentTriangles : this.geometry.OpaqueTriangles;
            this.AddVertex(target, a, normal, color);
            this.AddVertex(target, b, normal, color);
            this.AddVertex(target, c, normal, color);
        }


        private void AddQuad(Vector3 a, Vector3 b, Vector3 c, Vector3 d, Color color)
        {
            this.AddTriangle(a, b, c, color);
            this.AddTriangle(a, c, d, color);
        }


        private void AddLine(Vector3 from, Vector3 to, Color color)
        {
            foreach (Vector3 point in new Vector3[] { from, to })
            {
                this.geometry.Lines.Add(point.X);
                this.geometry.Lines.Add(point.Y);
                this.geometry.Lines.Add(point.Z);
                this.geometry.Lines.Add(color.R / 255f);
                this.geometry.Lines.Add(color.G / 255f);
                this.geometry.Lines.Add(color.B / 255f);
                this.geometry.Lines.Add(color.A / 255f);
            }
        }


        /* A box turned around its vertical axis (degrees, clockwise seen from above), without its bottom. The top can have its own color. */
        private void AddBox(float centerX, float centerZ, float halfWidth, float halfDepth, float bottom, float top, float angle, Color sideColor, Color topColor)
        {
            double radians = angle * Math.PI / 180.0;
            float cos = (float)Math.Cos(radians);
            float sin = (float)Math.Sin(radians);

            Vector2[] corners = new Vector2[]
            {
                new Vector2(-halfWidth, -halfDepth),
                new Vector2(halfWidth, -halfDepth),
                new Vector2(halfWidth, halfDepth),
                new Vector2(-halfWidth, halfDepth)
            };

            Vector3[] lower = new Vector3[4];
            Vector3[] upper = new Vector3[4];
            for (int i = 0; i < 4; i++)
            {
                float x = centerX + corners[i].X * cos - corners[i].Y * sin;
                float z = centerZ + corners[i].X * sin + corners[i].Y * cos;
                lower[i] = new Vector3(x, bottom, z);
                upper[i] = new Vector3(x, top, z);
            }

            this.AddQuad(upper[0], upper[3], upper[2], upper[1], topColor);
            for (int i = 0; i < 4; i++)
            {
                int next = (i + 1) % 4;
                this.AddQuad(lower[i], lower[next], upper[next], upper[i], sideColor);
            }
        }


        private void AddBox(float centerX, float centerZ, float halfWidth, float halfDepth, float bottom, float top, Color color)
        {
            this.AddBox(centerX, centerZ, halfWidth, halfDepth, bottom, top, 0f, color, Shade(color, 0.12f));
        }


        /* A prism with a flat top, round enough with eight or more sides. */
        private void AddPrism(float centerX, float centerZ, float radius, float bottom, float top, int sides, Color sideColor, Color topColor)
        {
            Vector3 topCenter = new Vector3(centerX, top, centerZ);

            for (int i = 0; i < sides; i++)
            {
                double angle = i * 2.0 * Math.PI / sides;
                double nextAngle = (i + 1) * 2.0 * Math.PI / sides;
                Vector3 lower = new Vector3(centerX + radius * (float)Math.Cos(angle), bottom, centerZ + radius * (float)Math.Sin(angle));
                Vector3 nextLower = new Vector3(centerX + radius * (float)Math.Cos(nextAngle), bottom, centerZ + radius * (float)Math.Sin(nextAngle));
                Vector3 upper = new Vector3(lower.X, top, lower.Z);
                Vector3 nextUpper = new Vector3(nextLower.X, top, nextLower.Z);

                this.AddQuad(lower, upper, nextUpper, nextLower, sideColor);
                this.AddTriangle(topCenter, nextUpper, upper, topColor);
            }
        }


        private void AddCone(float centerX, float centerZ, float radius, float bottom, float top, int sides, Color color)
        {
            Vector3 apex = new Vector3(centerX, top, centerZ);

            for (int i = 0; i < sides; i++)
            {
                double angle = i * 2.0 * Math.PI / sides;
                double nextAngle = (i + 1) * 2.0 * Math.PI / sides;
                Vector3 corner = new Vector3(centerX + radius * (float)Math.Cos(angle), bottom, centerZ + radius * (float)Math.Sin(angle));
                Vector3 nextCorner = new Vector3(centerX + radius * (float)Math.Cos(nextAngle), bottom, centerZ + radius * (float)Math.Sin(nextAngle));

                this.AddTriangle(corner, apex, nextCorner, color);
            }
        }


        private void AddTree(float centerX, float centerZ, float scale)
        {
            Color trunk = Color.FromArgb(255, 110, 82, 58);
            Color needles = TileColors.Blend(this.colors.GetFill(TileType.Forest), this.colors.GetIcon(TileType.Forest), 0.55f);

            this.AddPrism(centerX, centerZ, 0.025f * scale, 0f, 0.16f * scale, 6, trunk, trunk);
            this.AddCone(centerX, centerZ, 0.15f * scale, 0.12f * scale, 0.48f * scale, 8, needles);
            this.AddCone(centerX, centerZ, 0.11f * scale, 0.32f * scale, 0.66f * scale, 8, Shade(needles, 0.08f));
        }


        private void AddBush(float centerX, float centerZ, Color color)
        {
            this.AddCone(centerX, centerZ, 0.07f, 0f, 0.12f, 6, color);
        }






        /* The cell's ground in its Type's color, a dim one where no tile is spawned. */
        private void AddGround(int x, int y)
        {
            TileType type = this.map.GetTileType(x, y);
            Color color = type == TileType.None ? this.groundColor : this.colors.GetFill(type);

            /* Type alone (no Number): see-through, the game can't pick a tile for it yet. */
            if (type != TileType.None && this.map.GetNumber(x, y) == 0)
                color = TileColors.WithAlpha(color, 0.55f);

            this.AddQuad(new Vector3(x, 0f, y), new Vector3(x, 0f, y + 1), new Vector3(x + 1, 0f, y + 1), new Vector3(x + 1, 0f, y), color);
        }


        /* Roads from the middle of the cell to the sides the path opens to. */
        private void AddRoad(int x, int y)
        {
            PathType path = this.map.GetPath(x, y);
            if (path == PathType.None || path == PathType.OrientationOnly)
                return;

            int sides = MapView.GetPathSides(path, Math.Max(0, this.map.GetRotation(x, y)));
            float centerX = x + 0.5f;
            float centerZ = y + 0.5f;
            float half = 0.11f;
            Color road = this.colors.Road;

            this.AddQuad(new Vector3(centerX - half, roadHeight, centerZ - half), new Vector3(centerX - half, roadHeight, centerZ + half), new Vector3(centerX + half, roadHeight, centerZ + half), new Vector3(centerX + half, roadHeight, centerZ - half), road);

            if ((sides & 1) != 0)
                this.AddQuad(new Vector3(centerX - half, roadHeight, y), new Vector3(centerX - half, roadHeight, centerZ), new Vector3(centerX + half, roadHeight, centerZ), new Vector3(centerX + half, roadHeight, y), road);
            if ((sides & 2) != 0)
                this.AddQuad(new Vector3(centerX, roadHeight, centerZ - half), new Vector3(centerX, roadHeight, centerZ + half), new Vector3(x + 1, roadHeight, centerZ + half), new Vector3(x + 1, roadHeight, centerZ - half), road);
            if ((sides & 4) != 0)
                this.AddQuad(new Vector3(centerX - half, roadHeight, centerZ), new Vector3(centerX - half, roadHeight, y + 1), new Vector3(centerX + half, roadHeight, y + 1), new Vector3(centerX + half, roadHeight, centerZ), road);
            if ((sides & 8) != 0)
                this.AddQuad(new Vector3(x, roadHeight, centerZ - half), new Vector3(x, roadHeight, centerZ + half), new Vector3(centerX, roadHeight, centerZ + half), new Vector3(centerX, roadHeight, centerZ - half), road);
        }


        /* A triangle on the ground pointing to the side the cell faces: north at 0 degrees, clockwise. */
        private void AddFacing(int x, int y)
        {
            int rotation = this.map.GetRotation(x, y);
            if (rotation < 0)
                return;

            double radians = rotation * Math.PI / 180.0;
            float cos = (float)Math.Cos(radians);
            float sin = (float)Math.Sin(radians);
            Vector2[] triangle = new Vector2[] { new Vector2(0f, -0.44f), new Vector2(-0.09f, -0.32f), new Vector2(0.09f, -0.32f) };

            Vector3[] points = new Vector3[3];
            for (int i = 0; i < 3; i++)
                points[i] = new Vector3(x + 0.5f + triangle[i].X * cos - triangle[i].Y * sin, markHeight, y + 0.5f + triangle[i].X * sin + triangle[i].Y * cos);

            this.AddTriangle(points[0], points[1], points[2], this.colors.Facing);
        }


        /* Everything but the structures, which are built per piece. */
        private void AddContent(int x, int y)
        {
            TileType type = this.map.GetTileType(x, y);
            Density density = this.map.GetDensity(x, y);
            int rotation = Math.Max(0, this.map.GetRotation(x, y));
            float centerX = x + 0.5f;
            float centerZ = y + 0.5f;
            bool hasNumber = this.map.GetNumber(x, y) > 0;
            Color fill = this.colors.GetFill(type);
            Color icon = this.colors.GetIcon(type);


            switch (type)
            {
                case TileType.Blocker:
                {
                    Color wood = TileColors.Blend(fill, icon, 0.35f);
                    int exitSide;
                    this.AddFence(x, y, hasNumber ? wood : TileColors.WithAlpha(wood, 0.5f), this.exitSides.TryGetValue(y * this.map.Width + x, out exitSide) ? exitSide : -1);
                    break;
                }

                case TileType.Forest:
                {
                    int treeCount = density == Density.Empty ? 0 : density == Density.Light ? 2 : density == Density.Moderate ? 4 : density == Density.Heavy ? 7 : 3;
                    for (int i = 0; i < treeCount; i++)
                    {
                        float treeX = x + 0.15f + Noise(x, y, i * 2) * 0.7f;
                        float treeZ = y + 0.15f + Noise(x, y, i * 2 + 1) * 0.7f;
                        this.AddTree(treeX, treeZ, 0.8f + Noise(x, y, i + 40) * 0.5f);
                    }
                    break;
                }

                case TileType.Maze:
                {
                    /* An L of low walls with a short wall beside it, turned with the cell. */
                    Color wall = TileColors.Blend(fill, icon, 0.4f);
                    if (hasNumber == false)
                        wall = TileColors.WithAlpha(wall, 0.5f);

                    float wallHeight = 0.38f;
                    double radians = rotation * Math.PI / 180.0;
                    float cos = (float)Math.Cos(radians);
                    float sin = (float)Math.Sin(radians);
                    float[,] walls = new float[,] { { -0.1f, -0.25f, 0.28f, 0.035f, 0f }, { -0.36f, 0.02f, 0.035f, 0.3f, 0f }, { 0.22f, 0.2f, 0.035f, 0.16f, 0f } };

                    for (int i = 0; i < walls.GetLength(0); i++)
                    {
                        float offsetX = walls[i, 0] * cos - walls[i, 1] * sin;
                        float offsetZ = walls[i, 0] * sin + walls[i, 1] * cos;
                        this.AddBox(centerX + offsetX, centerZ + offsetZ, walls[i, 2], walls[i, 3], 0f, wallHeight, rotation, wall, Shade(wall, 0.12f));
                    }
                    break;
                }

                case TileType.Any:
                {
                    /* Any tile fits: a see-through block. */
                    this.AddBox(centerX, centerZ, 0.3f, 0.3f, 0f, 0.5f, TileColors.WithAlpha(TileColors.Blend(fill, icon, 0.3f), 0.45f));
                    break;
                }

                default:
                    break;
            }


            /* Density on cells that aren't forests, mazes or walls: a few bushes near the edges. A maze shows its walls alone. */
            if (type != TileType.Forest && type != TileType.Maze && type != TileType.Blocker && density != Density.Unspecified && density != Density.Empty)
            {
                Color bush = TileColors.Blend(this.colors.GetFill(TileType.Forest), this.colors.GetIcon(TileType.Forest), 0.4f);
                for (int i = 0; i < (int)density; i++)
                {
                    float angle = (float)(Noise(x, y, i + 90) * Math.PI * 2);
                    this.AddBush(centerX + (float)Math.Cos(angle) * 0.38f, centerZ + (float)Math.Sin(angle) * 0.38f, bush);
                }
            }
        }


        /*
            * Buildings, landmarks and signature pieces. A piece with a Number is one solid block over all its cells (a 2 x 2 building is one house);
            * without a Number every cell is a low see-through block.
        */
        private void AddStructure(MapPiece piece, MapPieces pieces)
        {
            int width = this.map.Width;
            Color fill = this.colors.GetFill(piece.Type);
            Color icon = this.colors.GetIcon(piece.Type);
            Color walls = TileColors.Blend(fill, icon, 0.25f);
            Color roof = TileColors.Blend(fill, icon, 0.55f);

            if (piece.Number == 0)
            {
                foreach (int cell in piece.Cells)
                    this.AddBox(cell % width + 0.5f, cell / width + 0.5f, 0.38f, 0.38f, 0f, 0.35f, TileColors.WithAlpha(walls, 0.45f));
                return;
            }


            float squareCenterX = piece.SquareX + piece.SquareSide / 2f;
            float squareCenterZ = piece.SquareY + piece.SquareSide / 2f;

            switch (piece.Type)
            {
                case TileType.Building:
                {
                    int left = piece.Cells.Min(cell => cell % width);
                    int top = piece.Cells.Min(cell => cell / width);
                    int right = piece.Cells.Max(cell => cell % width) + 1;
                    int bottom = piece.Cells.Max(cell => cell / width) + 1;
                    int facing = Math.Max(0, this.map.GetRotation(piece.Cells[0] % width, piece.Cells[0] / width)) / 90;

                    /*
                        * A lone cell is the shack, a small hut that can't pass for the main building. A larger rectangular piece is a house with a
                        * pitched roof; an odd-shaped one gets a block per cell under a flat roof.
                    */
                    if (piece.Cells.Count == 1)
                    {
                        this.AddShack(left, top, facing, walls, roof);
                    }
                    else if (piece.Cells.Count == (right - left) * (bottom - top))
                    {
                        this.AddHouse(left + 0.1f, top + 0.1f, right - 0.1f, bottom - 0.1f, facing, walls, roof);
                    }
                    else
                    {
                        foreach (int cell in piece.Cells)
                            this.AddPieceCellBox(cell, piece, pieces, 0.1f, houseWallHeight, walls, roof);

                        this.AddBox(squareCenterX + piece.SquareSide * 0.2f, squareCenterZ - piece.SquareSide * 0.15f, 0.04f, 0.04f, houseWallHeight, houseWallHeight + 0.16f, roof);
                    }
                    break;
                }

                case TileType.Landmark:
                {
                    /*
                        * A landmark is the place a map is found by, whatever the realm: a marker rather than any one realm's building. A stepped
                        * stone plinth with a tall pole and a pennant flag in the landmark color, like the 2D icon, sized to the largest square.
                    */
                    foreach (int cell in piece.Cells)
                        this.AddPieceCellBox(cell, piece, pieces, 0.06f, 0.03f, walls, walls);

                    float side = piece.SquareSide;
                    Color stone = TileColors.Blend(walls, Color.FromArgb(255, 140, 136, 128), 0.6f);
                    Color pole = Color.FromArgb(255, 70, 66, 62);
                    Color flag = icon;
                    float poleTop = 0.95f * side + 0.1f;

                    this.AddBox(squareCenterX, squareCenterZ, 0.26f * side, 0.26f * side, 0.03f, 0.09f, 0f, Shade(stone, -0.1f), stone);
                    this.AddBox(squareCenterX, squareCenterZ, 0.17f * side, 0.17f * side, 0.09f, 0.16f, 0f, Shade(stone, -0.05f), Shade(stone, 0.06f));
                    this.AddPrism(squareCenterX, squareCenterZ, 0.018f * side + 0.008f, 0.16f, poleTop, 8, pole, Shade(pole, 0.2f));
                    this.AddPrism(squareCenterX, squareCenterZ, 0.03f * side + 0.01f, poleTop, poleTop + 0.03f, 8, Shade(pole, 0.2f), Shade(pole, 0.3f));

                    /* The pennant: a triangle off the pole near its top, both faces drawn. */
                    float flagTop = poleTop - 0.02f;
                    float flagBottom = flagTop - 0.22f * side;
                    Vector3 hoistTop = new Vector3(squareCenterX, flagTop, squareCenterZ);
                    Vector3 hoistBottom = new Vector3(squareCenterX, flagBottom, squareCenterZ);
                    Vector3 tip = new Vector3(squareCenterX + 0.32f * side, (flagTop + flagBottom) / 2f - 0.02f, squareCenterZ + 0.04f * side);
                    this.AddTriangle(hoistTop, hoistBottom, tip, flag);
                    this.AddTriangle(hoistBottom, hoistTop, tip, Shade(flag, -0.12f));
                    break;
                }

                case TileType.Signature:
                {
                    foreach (int cell in piece.Cells)
                        this.AddPieceCellBox(cell, piece, pieces, 0.1f, 0.18f, walls, walls);

                    float radius = 0.34f * piece.SquareSide;
                    this.AddPrism(squareCenterX, squareCenterZ, radius, 0.18f, 0.8f, 8, walls, roof);
                    this.AddCone(squareCenterX, squareCenterZ, radius, 0.8f, 1.1f, 8, roof);
                    break;
                }

                default:
                    break;
            }
        }


        /*
            * A fence along a border cell: a post in the middle and a panel with a post at its end towards every neighbor that is a border cell
            * too, so fences join up like the game's border tiles. A lone border cell gets a panel across it. An exit gate (exitSide 0 - 3) stands
            * in the fence: two concrete pillars with a lintel and two metal doors, its power lever on the inside face of the left pillar.
        */
        private void AddFence(int x, int y, Color wood, int exitSide)
        {
            float centerX = x + 0.5f;
            float centerZ = y + 0.5f;
            int[,] offsets = new int[,] { { 0, -1 }, { 1, 0 }, { 0, 1 }, { -1, 0 } };
            float gap = exitSide >= 0 ? gateHalfWidth + 0.04f : 0f;
            bool hasArm = false;

            for (int side = 0; side < 4; side++)
            {
                int neighborX = x + offsets[side, 0];
                int neighborY = y + offsets[side, 1];
                if (this.map.IsInside(neighborX, neighborY) == false || this.map.GetTileType(neighborX, neighborY) != TileType.Blocker)
                    continue;

                hasArm = true;
                this.AddFenceRun(centerX, centerZ, offsets[side, 0], offsets[side, 1], gap, 0.5f, wood);
            }

            if (exitSide >= 0)
            {
                this.AddGate(centerX, centerZ, exitSide);
                return;
            }

            if (hasArm == false)
            {
                this.AddFenceRun(centerX, centerZ, -1, 0, 0f, 0.42f, wood);
                this.AddFenceRun(centerX, centerZ, 1, 0, 0f, 0.42f, wood);
            }

            this.AddBox(centerX, centerZ, fencePost, fencePost, 0f, fenceHeight + 0.02f, Shade(wood, 0.1f));
        }


        /* A fence panel from 'from' to 'to' cells away from the middle of a cell, in one of the four directions, with a post at its far end. */
        private void AddFenceRun(float centerX, float centerZ, int directionX, int directionZ, float from, float to, Color wood)
        {
            float middle = (from + to) / 2f;
            float half = (to - from) / 2f;
            float panelX = centerX + directionX * middle;
            float panelZ = centerZ + directionZ * middle;
            float halfWidth = directionX != 0 ? half : 0.012f;
            float halfDepth = directionZ != 0 ? half : 0.012f;

            this.AddBox(panelX, panelZ, halfWidth, halfDepth, 0.015f, fenceHeight, wood);
            this.AddBox(centerX + directionX * to, centerZ + directionZ * to, fencePost, fencePost, 0f, fenceHeight + 0.02f, Shade(wood, 0.1f));
        }


        private void AddGate(float centerX, float centerZ, int exitSide)
        {
            Color concrete = Color.FromArgb(255, 150, 146, 138);
            Color metal = Color.FromArgb(255, 96, 102, 110);
            Color light = Color.FromArgb(255, 70, 200, 90);

            /* The wall runs across the way out: east - west for an exit to the north or south, north - south otherwise. */
            bool alongX = exitSide == 0 || exitSide == 2;
            float wallX = alongX ? 1f : 0f;
            float wallZ = alongX ? 0f : 1f;
            float pillar = 0.035f;

            for (int end = -1; end <= 1; end += 2)
            {
                float pillarX = centerX + wallX * gateHalfWidth * end;
                float pillarZ = centerZ + wallZ * gateHalfWidth * end;
                this.AddBox(pillarX, pillarZ, pillar, pillar, 0f, gateHeight, concrete);

                float doorX = centerX + wallX * gateHalfWidth * 0.5f * end;
                float doorZ = centerZ + wallZ * gateHalfWidth * 0.5f * end;
                this.AddBox(doorX, doorZ, alongX ? gateHalfWidth * 0.48f : 0.01f, alongX ? 0.01f : gateHalfWidth * 0.48f, 0.01f, gateHeight - 0.03f, metal);
            }

            this.AddBox(centerX, centerZ, alongX ? gateHalfWidth + pillar : pillar, alongX ? pillar : gateHalfWidth + pillar, gateHeight, gateHeight + 0.035f, concrete);

            /*
                * The power lever box hangs on the inside face of the left pillar, left as seen from inside the map looking out, as in the game:
                * a box at waist height with the lever on its front and the lights above it.
            */
            int[,] offsets = new int[,] { { 0, -1 }, { 1, 0 }, { 0, 1 }, { -1, 0 } };
            float outwardX = offsets[exitSide, 0];
            float outwardZ = offsets[exitSide, 1];
            float leftX = outwardZ;
            float leftZ = -outwardX;
            float leftEnd = leftX * wallX + leftZ * wallZ >= 0f ? 1f : -1f;
            float leverPillarX = centerX + wallX * gateHalfWidth * leftEnd;
            float leverPillarZ = centerZ + wallZ * gateHalfWidth * leftEnd;

            Color lever = Color.FromArgb(255, 58, 60, 64);
            float boxDepth = 0.012f;
            float boxX = leverPillarX - outwardX * (pillar + boxDepth);
            float boxZ = leverPillarZ - outwardZ * (pillar + boxDepth);
            this.AddBox(boxX, boxZ, alongX ? 0.026f : boxDepth, alongX ? boxDepth : 0.026f, 0.07f, 0.13f, metal);

            float handleX = boxX - outwardX * (boxDepth + 0.006f);
            float handleZ = boxZ - outwardZ * (boxDepth + 0.006f);
            this.AddBox(handleX, handleZ, alongX ? 0.005f : 0.006f, alongX ? 0.006f : 0.005f, 0.085f, 0.12f, lever);

            float lightX = boxX - outwardX * 0.002f;
            float lightZ = boxZ - outwardZ * 0.002f;
            this.AddBox(lightX, lightZ, alongX ? 0.02f : boxDepth, alongX ? boxDepth : 0.02f, 0.135f, 0.148f, light);
        }


        /*
            * Walls up to houseWallHeight under a pitched roof whose ridge runs along the longer side, with a chimney and a door on the side the
            * piece faces (0 north, 1 east, 2 south, 3 west).
        */
        private void AddHouse(float left, float top, float right, float bottom, int facing, Color walls, Color roof)
        {
            float centerX = (left + right) / 2f;
            float centerZ = (top + bottom) / 2f;
            float eaves = houseWallHeight;
            float overhang = 0.04f;
            bool ridgeAlongX = right - left >= bottom - top;
            float span = ridgeAlongX ? bottom - top : right - left;
            float ridge = eaves + Math.Min(0.32f, span * 0.38f);

            this.AddBox(centerX, centerZ, (right - left) / 2f, (bottom - top) / 2f, 0f, eaves, 0f, walls, walls);

            Color slope = roof;
            Color otherSlope = Shade(roof, 0.1f);
            if (ridgeAlongX)
            {
                float x0 = left - overhang;
                float x1 = right + overhang;
                this.AddQuad(new Vector3(x0, eaves, top - overhang), new Vector3(x0, ridge, centerZ), new Vector3(x1, ridge, centerZ), new Vector3(x1, eaves, top - overhang), slope);
                this.AddQuad(new Vector3(x1, eaves, bottom + overhang), new Vector3(x1, ridge, centerZ), new Vector3(x0, ridge, centerZ), new Vector3(x0, eaves, bottom + overhang), otherSlope);
                this.AddTriangle(new Vector3(left, eaves, top), new Vector3(left, eaves, bottom), new Vector3(left, ridge, centerZ), walls);
                this.AddTriangle(new Vector3(right, eaves, bottom), new Vector3(right, eaves, top), new Vector3(right, ridge, centerZ), walls);
            }
            else
            {
                float z0 = top - overhang;
                float z1 = bottom + overhang;
                this.AddQuad(new Vector3(left - overhang, eaves, z1), new Vector3(centerX, ridge, z1), new Vector3(centerX, ridge, z0), new Vector3(left - overhang, eaves, z0), slope);
                this.AddQuad(new Vector3(right + overhang, eaves, z0), new Vector3(centerX, ridge, z0), new Vector3(centerX, ridge, z1), new Vector3(right + overhang, eaves, z1), otherSlope);
                this.AddTriangle(new Vector3(right, eaves, top), new Vector3(left, eaves, top), new Vector3(centerX, ridge, top), walls);
                this.AddTriangle(new Vector3(left, eaves, bottom), new Vector3(right, eaves, bottom), new Vector3(centerX, ridge, bottom), walls);
            }

            float chimneyX = ridgeAlongX ? left + (right - left) * 0.7f : centerX + (right - left) * 0.2f;
            float chimneyZ = ridgeAlongX ? centerZ - (bottom - top) * 0.2f : top + (bottom - top) * 0.3f;
            this.AddBox(chimneyX, chimneyZ, 0.035f, 0.035f, eaves, ridge + 0.08f, Shade(roof, 0.2f));

            Color door = Shade(walls, 0.45f);
            float doorHalf = 0.04f;
            switch (facing % 4)
            {
                case 0: this.AddBox(centerX, top - 0.005f, doorHalf, 0.01f, 0f, 0.14f, door); break;
                case 1: this.AddBox(right + 0.005f, centerZ, 0.01f, doorHalf, 0f, 0.14f, door); break;
                case 2: this.AddBox(centerX, bottom + 0.005f, doorHalf, 0.01f, 0f, 0.14f, door); break;
                default: this.AddBox(left - 0.005f, centerZ, 0.01f, doorHalf, 0f, 0.14f, door); break;
            }
        }


        /*
            * The shack on one cell: a small plank hut, lower than the main building and well inside its cell, under a lean-to roof of sheet metal
            * that slopes down to its front (the side the piece faces, 0 north, 1 east, 2 south, 3 west), with an open doorway there, a window on
            * one side, corner posts and a pallet leaning by the door.
        */
        private void AddShack(int x, int y, int facing, Color walls, Color roof)
        {
            int[,] offsets = new int[,] { { 0, -1 }, { 1, 0 }, { 0, 1 }, { -1, 0 } };
            Vector2 outward = new Vector2(offsets[facing % 4, 0], offsets[facing % 4, 1]);
            Vector2 across = new Vector2(-outward.Y, outward.X);
            Vector2 center = new Vector2(x + 0.5f, y + 0.5f);
            bool isFrontAlongX = outward.Y != 0f;

            const float half = 0.24f;
            const float frontHeight = 0.2f;
            const float backHeight = 0.28f;
            const float overhang = 0.04f;

            Color planks = Shade(TileColors.Blend(walls, Color.FromArgb(255, 112, 86, 60), 0.5f), -0.08f);
            Color posts = Shade(planks, -0.25f);
            Color sheet = TileColors.Blend(roof, Color.FromArgb(255, 122, 126, 130), 0.6f);
            Color opening = Shade(planks, -0.7f);

            /* A point of the hut: along its front (a, + towards the front) and across it (b), at a height. */
            Func<float, float, float, Vector3> at = (along, sideways, height) => new Vector3(center.X + outward.X * along + across.X * sideways, height, center.Y + outward.Y * along + across.Y * sideways);

            this.AddBox(center.X, center.Y, half, half, 0f, frontHeight, 0f, planks, planks);
            foreach (float b in new float[] { -half, half })
                this.AddTriangle(at(half, b, frontHeight), at(-half, b, frontHeight), at(-half, b, backHeight), planks);
            this.AddQuad(at(-half, -half, frontHeight), at(-half, half, frontHeight), at(-half, half, backHeight), at(-half, -half, backHeight), planks);

            float roofEdge = half + overhang;
            float slope = (backHeight - frontHeight) / (2f * half);
            this.AddQuad(at(roofEdge, -roofEdge, frontHeight - slope * overhang), at(roofEdge, roofEdge, frontHeight - slope * overhang), at(-roofEdge, roofEdge, backHeight + slope * overhang), at(-roofEdge, -roofEdge, backHeight + slope * overhang), sheet);

            foreach (float a in new float[] { -half, half })
            {
                foreach (float b in new float[] { -half, half })
                {
                    Vector3 corner = at(a, b, 0f);
                    this.AddBox(corner.X, corner.Z, 0.014f, 0.014f, 0f, a > 0f ? frontHeight : backHeight, posts);
                }
            }

            /* The doorway and the window as dark openings just in front of the planks. */
            Vector3 door = at(half + 0.004f, -0.07f, 0f);
            this.AddBox(door.X, door.Z, isFrontAlongX ? 0.05f : 0.005f, isFrontAlongX ? 0.005f : 0.05f, 0f, 0.15f, opening);

            Vector3 window = at(0f, half + 0.004f, 0f);
            this.AddBox(window.X, window.Z, isFrontAlongX ? 0.005f : 0.045f, isFrontAlongX ? 0.045f : 0.005f, 0.09f, 0.15f, opening);

            Vector3 pallet = at(half + 0.03f, 0.13f, 0f);
            this.AddBox(pallet.X, pallet.Z, isFrontAlongX ? 0.05f : 0.008f, isFrontAlongX ? 0.008f : 0.05f, 0f, 0.12f, Shade(planks, 0.2f));
        }


        /* A block over one cell of a piece, reaching the neighbouring cells of the same piece so the piece has no gaps. */
        private void AddPieceCellBox(int cell, MapPiece piece, MapPieces pieces, float inset, float height, Color sideColor, Color topColor)
        {
            int width = this.map.Width;
            int x = cell % width;
            int y = cell / width;
            int pieceIndex = pieces.PieceOfCell[cell];

            float left = this.IsSamePiece(pieces, pieceIndex, x - 1, y) ? x : x + inset;
            float right = this.IsSamePiece(pieces, pieceIndex, x + 1, y) ? x + 1 : x + 1 - inset;
            float top = this.IsSamePiece(pieces, pieceIndex, x, y - 1) ? y : y + inset;
            float bottom = this.IsSamePiece(pieces, pieceIndex, x, y + 1) ? y + 1 : y + 1 - inset;

            this.AddBox((left + right) / 2f, (top + bottom) / 2f, (right - left) / 2f, (bottom - top) / 2f, 0f, height, 0f, sideColor, topColor);
        }


        private bool IsSamePiece(MapPieces pieces, int pieceIndex, int x, int y)
        {
            return this.map.IsInside(x, y) && pieces.PieceOfCell[y * this.map.Width + x] == pieceIndex;
        }


        /* Thin lines between the cells, just above the ground. */
        private void AddGrid()
        {
            float lineHeight = 0.004f;

            for (int x = 0; x <= this.map.Width; x++)
                this.AddLine(new Vector3(x, lineHeight, 0f), new Vector3(x, lineHeight, this.map.Height), this.gridColor);

            for (int y = 0; y <= this.map.Height; y++)
                this.AddLine(new Vector3(0f, lineHeight, y), new Vector3(this.map.Width, lineHeight, y), this.gridColor);
        }
    }
}
