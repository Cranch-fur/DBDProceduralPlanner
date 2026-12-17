using System;
using System.Drawing;

using LightWinUI3;






namespace DBDProceduralPlanner
{
    /* Colors of the map: one fill and one icon color per tile type, for the light and the dark themes. They stay the same for every accent and tell the Types apart. */
    public sealed class TileColors
    {
        /* Per TileType: None, Blocker, Any, Forest, Building, Maze, Landmark, Signature. */
        private static readonly TileColors light = new TileColors
        (
            new int[] { 0xF2EFEE, 0xE3DEDD, 0xE6DEFF, 0xCBEDC3, 0xFFDBC8, 0xF3E2A2, 0xCFE5FF, 0xFFD7EF },
            new int[] { 0x857371, 0x4E4544, 0x46397A, 0x1F5223, 0x6B3A16, 0x594800, 0x12477A, 0x73275F },
            0xD8C2BF, 0x9B3F3B, 0xD8CFC4
        );

        private static readonly TileColors dark = new TileColors
        (
            new int[] { 0x2B2726, 0x463F3E, 0x3E3570, 0x23502B, 0x6A3B1A, 0x534711, 0x1B4876, 0x6A2A59 },
            new int[] { 0xA08C8A, 0xE6DFDD, 0xE6DEFF, 0xB9EEB2, 0xFFDBC8, 0xF3E2A2, 0xD1E4FF, 0xFFD7EF },
            0x534341, 0xFFB3AD, 0x6B6157
        );


        private readonly Color[] fills;
        private readonly Color[] icons;


        /* Type None: no tile is spawned there, a dashed outline marks the cell. */
        public Color EmptyOutline { get; private set; }

        /* The triangle showing a cell's rotation. */
        public Color Facing { get; private set; }

        /* Roads in the 3D view. */
        public Color Road { get; private set; }


        private TileColors(int[] fills, int[] icons, int emptyOutline, int facing, int road)
        {
            this.fills = Array.ConvertAll(fills, FromRgb);
            this.icons = Array.ConvertAll(icons, FromRgb);
            this.EmptyOutline = FromRgb(emptyOutline);
            this.Facing = FromRgb(facing);
            this.Road = FromRgb(road);
        }


        public static TileColors Current
        {
            get { return Theme.IsDark ? dark : light; }
        }


        private static Color FromRgb(int rgb)
        {
            return Color.FromArgb(255, (rgb >> 16) & 0xFF, (rgb >> 8) & 0xFF, rgb & 0xFF);
        }


        public Color GetFill(TileType type)
        {
            return this.fills[(int)type];
        }


        public Color GetIcon(TileType type)
        {
            return this.icons[(int)type];
        }


        /* The color with its alpha multiplied by the opacity (0 - 1). */
        public static Color WithAlpha(Color color, float opacity)
        {
            return Color.FromArgb((int)Math.Round(color.A * Math.Clamp(opacity, 0f, 1f)), color);
        }


        /* An opaque color: the foreground laid over the background at the given amount (0 - 1). */
        public static Color Blend(Color background, Color foreground, float amount)
        {
            amount = Math.Clamp(amount * foreground.A / 255f, 0f, 1f);

            return Color.FromArgb
            (
                (int)Math.Round(background.R + (foreground.R - background.R) * amount),
                (int)Math.Round(background.G + (foreground.G - background.G) * amount),
                (int)Math.Round(background.B + (foreground.B - background.B) * amount)
            );
        }
    }
}
