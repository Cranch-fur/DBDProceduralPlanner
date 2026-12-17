using System;
using System.Collections.Generic;
using System.Linq;






namespace DBDProceduralPlanner
{
    /* Connected cells of one structure, or a single cell. */
    public sealed class MapPiece
    {
        /* Indices, y * width + x, in reading order. */
        public List<int> Cells { get; private set; } = new List<int>();

        public TileType Type { get; set; }
        public int Number { get; set; }

        /* The largest square inside the piece: its top-left cell and its side in cells. */
        public int SquareX { get; set; }
        public int SquareY { get; set; }
        public int SquareSide { get; set; } = 1;
    }






    /*
        * Structures (Building, Landmark, Signature) that touch and share a Number are one piece: they're drawn as one shape,
        * with the icon in the largest square the piece fully covers, so it never spills onto cells that aren't part of it.
    */
    public sealed class MapPieces
    {
        public List<MapPiece> Pieces { get; private set; } = new List<MapPiece>();

        /* For every cell, the index of its piece. */
        public int[] PieceOfCell { get; private set; }


        public static bool IsStructure(TileType type)
        {
            return type == TileType.Building || type == TileType.Landmark || type == TileType.Signature;
        }


        public MapPieces(TileMap map)
        {
            int width = map.Width;
            int height = map.Height;
            this.PieceOfCell = Enumerable.Repeat(-1, width * height).ToArray();


            for (int start = 0; start < width * height; start++)
            {
                if (this.PieceOfCell[start] >= 0)
                    continue;

                int pieceIndex = this.Pieces.Count;
                MapPiece piece = new MapPiece();
                piece.Type = map.GetTileType(start % width, start / width);
                piece.Number = map.GetNumber(start % width, start / width);
                piece.SquareX = start % width;
                piece.SquareY = start / width;
                this.Pieces.Add(piece);


                /* Structures grow over touching cells with the same Type and Number, everything else stays one cell. Without a Number it isn't a piece yet. */
                Stack<int> pending = new Stack<int>();
                pending.Push(start);
                this.PieceOfCell[start] = pieceIndex;

                while (pending.Count > 0)
                {
                    int cell = pending.Pop();
                    piece.Cells.Add(cell);

                    if (IsStructure(piece.Type) == false || piece.Number == 0)
                        continue;

                    int cellX = cell % width;
                    int cellY = cell / width;
                    int[,] offsets = new int[,] { { 1, 0 }, { -1, 0 }, { 0, 1 }, { 0, -1 } };
                    for (int i = 0; i < 4; i++)
                    {
                        int nextX = cellX + offsets[i, 0];
                        int nextY = cellY + offsets[i, 1];
                        if (map.IsInside(nextX, nextY) == false)
                            continue;

                        int next = nextY * width + nextX;
                        if (this.PieceOfCell[next] >= 0 || map.GetTileType(nextX, nextY) != piece.Type || map.GetNumber(nextX, nextY) != piece.Number)
                            continue;

                        this.PieceOfCell[next] = pieceIndex;
                        pending.Push(next);
                    }
                }

                piece.Cells.Sort();

                /* A single cell is its own square, only larger pieces need the search. */
                if (piece.Cells.Count > 1)
                    this.FindLargestSquare(piece, pieceIndex, width);
            }
        }


        /*
            * The largest square of cells that all belong to the piece. When several are as large, the one closest to the middle
            * of the piece wins, so an L of three cells gets its icon in the corner cell. Sides are kept per cell of the piece only.
        */
        private void FindLargestSquare(MapPiece piece, int pieceIndex, int width)
        {
            double centerX = piece.Cells.Average(cell => cell % width + 0.5);
            double centerY = piece.Cells.Average(cell => cell / width + 0.5);

            /* side[cell] = the largest square inside the piece with this cell as its bottom-right corner. Cells are visited in reading order. */
            Dictionary<int, int> side = new Dictionary<int, int>();
            double bestDistance = 0;
            piece.SquareSide = 0;

            foreach (int cell in piece.Cells)
            {
                int x = cell % width;
                int y = cell / width;

                int cellSide = 1 + Math.Min(this.SideAt(side, pieceIndex, x - 1, y, width), Math.Min(this.SideAt(side, pieceIndex, x, y - 1, width), this.SideAt(side, pieceIndex, x - 1, y - 1, width)));
                side[cell] = cellSide;

                double squareCenterX = x + 1 - cellSide / 2.0;
                double squareCenterY = y + 1 - cellSide / 2.0;
                double distance = (squareCenterX - centerX) * (squareCenterX - centerX) + (squareCenterY - centerY) * (squareCenterY - centerY);

                if (cellSide > piece.SquareSide || (cellSide == piece.SquareSide && distance < bestDistance - 0.001))
                {
                    piece.SquareSide = cellSide;
                    piece.SquareX = x - cellSide + 1;
                    piece.SquareY = y - cellSide + 1;
                    bestDistance = distance;
                }
            }
        }


        private int SideAt(Dictionary<int, int> side, int pieceIndex, int x, int y, int width)
        {
            if (x < 0 || y < 0 || x >= width)
                return 0;

            int index = y * width + x;
            int value;
            return this.PieceOfCell[index] == pieceIndex && side.TryGetValue(index, out value) ? value : 0;
        }
    }
}
