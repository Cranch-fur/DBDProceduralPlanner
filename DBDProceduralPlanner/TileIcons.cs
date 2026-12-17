using System;
using System.Drawing;
using System.Drawing.Drawing2D;






namespace DBDProceduralPlanner
{
    public enum TileIcon
    {
        Fence,
        Any,
        Tree,
        Building,
        Cabin,
        Maze,
        Flag,
        Star,
        Eraser,
        Rotate
    }






    /*
        * The tile icons in one style, like Material Symbols (rounded, outlined): drawn on a 24 x 24 grid with 2 units wide strokes
        * and round ends, so they stay sharp at any size.
    */
    public static class TileIcons
    {
        private const float gridSize = 24f;
        private const float strokeWidth = 2f;


        private static void AddPolyline(GraphicsPath path, bool isClosed, params float[] coordinates)
        {
            PointF[] points = new PointF[coordinates.Length / 2];
            for (int i = 0; i < points.Length; i++)
                points[i] = new PointF(coordinates[i * 2], coordinates[i * 2 + 1]);

            path.StartFigure();
            path.AddLines(points);

            if (isClosed)
                path.CloseFigure();
        }


        private static void AddStar(GraphicsPath path, float centerX, float centerY, float outerRadius, float innerRadius)
        {
            PointF[] points = new PointF[10];
            for (int i = 0; i < 10; i++)
            {
                double angle = -Math.PI / 2 + i * Math.PI / 5;
                float radius = i % 2 == 0 ? outerRadius : innerRadius;
                points[i] = new PointF(centerX + (float)Math.Cos(angle) * radius, centerY + (float)Math.Sin(angle) * radius);
            }

            path.StartFigure();
            path.AddPolygon(points);
        }


        /* Strokes are drawn with the round pen, fills are filled. Coordinates are on the 24 x 24 grid. */
        private static void BuildIcon(TileIcon icon, GraphicsPath strokes, GraphicsPath fills)
        {
            switch (icon)
            {
                case TileIcon.Fence: /* Three pointed pickets joined by two rails. */
                    AddPolyline(strokes, true, 3, 20.5f, 3, 7, 5, 4, 7, 7, 7, 20.5f);
                    AddPolyline(strokes, true, 10, 20.5f, 10, 7, 12, 4, 14, 7, 14, 20.5f);
                    AddPolyline(strokes, true, 17, 20.5f, 17, 7, 19, 4, 21, 7, 21, 20.5f);
                    AddPolyline(strokes, false, 7, 10.5f, 10, 10.5f);
                    AddPolyline(strokes, false, 14, 10.5f, 17, 10.5f);
                    AddPolyline(strokes, false, 7, 16, 10, 16);
                    AddPolyline(strokes, false, 14, 16, 17, 16);
                    break;

                case TileIcon.Any: /* A wildcard asterisk. */
                    AddPolyline(strokes, false, 12, 3.5f, 12, 20.5f);
                    AddPolyline(strokes, false, 4.6f, 7.75f, 19.4f, 16.25f);
                    AddPolyline(strokes, false, 4.6f, 16.25f, 19.4f, 7.75f);
                    break;

                case TileIcon.Tree: /* A pine tree. */
                    AddPolyline(strokes, true, 12, 2.5f, 17.5f, 9.5f, 15, 9.5f, 19.5f, 16, 4.5f, 16, 9, 9.5f, 6.5f, 9.5f);
                    AddPolyline(strokes, false, 12, 16, 12, 21.5f);
                    break;

                case TileIcon.Building: /* A tall building with windows: the main building. */
                    AddPolyline(strokes, false, 5, 21, 5, 3, 19, 3, 19, 21);
                    AddPolyline(strokes, false, 3, 21, 21, 21);
                    AddPolyline(strokes, false, 10, 21, 10, 17, 14, 17, 14, 21);
                    fills.AddRectangle(new RectangleF(8, 6, 2.5f, 2.5f));
                    fills.AddRectangle(new RectangleF(13.5f, 6, 2.5f, 2.5f));
                    fills.AddRectangle(new RectangleF(8, 11, 2.5f, 2.5f));
                    fills.AddRectangle(new RectangleF(13.5f, 11, 2.5f, 2.5f));
                    break;

                case TileIcon.Cabin: /* A small cabin with a pitched roof and a chimney: the shack. */
                    AddPolyline(strokes, false, 2.5f, 11.5f, 12, 3.5f, 21.5f, 11.5f);
                    AddPolyline(strokes, false, 16, 7.2f, 16, 3.5f, 18.5f, 3.5f, 18.5f, 9.3f);
                    AddPolyline(strokes, false, 5.5f, 9.5f, 5.5f, 20.5f, 18.5f, 20.5f, 18.5f, 11);
                    AddPolyline(strokes, false, 10, 20.5f, 10, 15, 14, 15, 14, 20.5f);
                    break;

                case TileIcon.Maze: /* A square maze with an open entrance. */
                    AddPolyline(strokes, false, 10, 4, 4, 4, 4, 20, 20, 20, 20, 4, 14, 4);
                    AddPolyline(strokes, false, 14, 4, 14, 8, 8, 8, 8, 16, 16, 16, 16, 12, 12, 12);
                    break;

                case TileIcon.Flag: /* A flag on a pole: a landmark. */
                    AddPolyline(strokes, false, 6, 21.5f, 6, 3);
                    AddPolyline(strokes, false, 6, 4, 18.5f, 4, 15.5f, 8.5f, 18.5f, 13, 6, 13);
                    break;

                case TileIcon.Star: /* A star: a signature piece. */
                    AddStar(strokes, 12, 12.8f, 9.5f, 4.2f);
                    break;

                case TileIcon.Eraser: /* An eraser on a line. */
                    AddPolyline(strokes, true, 8, 20, 3.5f, 15.5f, 13, 6, 20.5f, 13.5f, 14, 20);
                    AddPolyline(strokes, false, 8.2f, 10.8f, 15.7f, 18.3f);
                    AddPolyline(strokes, false, 14, 20, 21, 20);
                    break;

                case TileIcon.Rotate: /* A clockwise circular arrow. */
                    strokes.StartFigure();
                    strokes.AddArc(4.5f, 4.5f, 15, 15, -60, -270);
                    AddPolyline(strokes, false, 18.5f, 3.5f, 18.5f, 8, 14, 8);
                    break;
            }
        }


        /* The icon fills the bounds' largest centered square. Rotation is in degrees, clockwise around the center. */
        public static void Draw(Graphics graphics, TileIcon icon, RectangleF bounds, Color color, float rotation = 0f)
        {
            float size = Math.Min(bounds.Width, bounds.Height);
            if (size <= 1f)
                return;


            using (GraphicsPath strokes = new GraphicsPath())
            using (GraphicsPath fills = new GraphicsPath())
            using (SolidBrush brush = new SolidBrush(color))
            using (Pen pen = new Pen(color, strokeWidth))
            {
                BuildIcon(icon, strokes, fills);

                pen.StartCap = LineCap.Round;
                pen.EndCap = LineCap.Round;
                pen.LineJoin = LineJoin.Round;

                GraphicsState stateBeforeIcon = graphics.Save();
                graphics.SmoothingMode = SmoothingMode.AntiAlias;

                float scale = size / gridSize;
                graphics.TranslateTransform(bounds.X + bounds.Width / 2f, bounds.Y + bounds.Height / 2f);
                graphics.RotateTransform(rotation);
                graphics.ScaleTransform(scale, scale);
                graphics.TranslateTransform(-gridSize / 2f, -gridSize / 2f);

                graphics.FillPath(brush, fills);
                graphics.DrawPath(pen, strokes);

                graphics.Restore(stateBeforeIcon);
            }
        }
    }
}
