using System;
using System.Collections.Generic;
using System.Numerics;






namespace DBDProceduralPlanner
{
    /* One mark around the map: an hour of the clock, or a cardinal direction on the same spot as 12, 3, 6 and 9. */
    public sealed class CompassMark
    {
        public string Text { get; private set; }

        /* Cardinal directions sit one step further out than the hours. */
        public bool IsCardinal { get; private set; }

        /* Which way it lies from the map's center, one unit long, in cells: x to the east, y to the south. */
        public Vector2 Direction { get; private set; }


        public CompassMark(string text, bool isCardinal, Vector2 direction)
        {
            this.Text = text;
            this.IsCardinal = isCardinal;
            this.Direction = direction;
        }
    }






    /*
        * The clock competitive players call out positions with, and the four cardinal directions, around the map.
        * 12 o'clock is north, the top of the map in 2D, and the hours go clockwise from there.
    */
    public static class Compass
    {
        /* The twelve hours, then north, east, south and west; the names of the directions come from the language. */
        public static List<CompassMark> GetMarks(string north, string east, string south, string west)
        {
            List<CompassMark> marks = new List<CompassMark>();

            for (int hour = 1; hour <= 12; hour++)
                marks.Add(new CompassMark(hour.ToString(), false, GetDirection(hour * 30f)));

            string[] cardinals = { north, east, south, west };
            for (int i = 0; i < cardinals.Length; i++)
                marks.Add(new CompassMark(cardinals[i], true, GetDirection(i * 90f)));

            return marks;
        }


        /* Degrees clockwise from north. */
        private static Vector2 GetDirection(float degrees)
        {
            double radians = degrees * Math.PI / 180.0;
            return new Vector2((float)Math.Sin(radians), -(float)Math.Cos(radians));
        }


        /*
            * Where a mark goes: from the center along its direction to the edge of the map grown by margin on every side.
            * A rectangle rather than a circle keeps the marks close to long, narrow maps too.
        */
        public static Vector2 GetPosition(Vector2 center, float halfWidth, float halfHeight, Vector2 direction, float margin)
        {
            float reachX = halfWidth + margin;
            float reachY = halfHeight + margin;
            float scaleX = Math.Abs(direction.X) > 0.0001f ? reachX / Math.Abs(direction.X) : float.MaxValue;
            float scaleY = Math.Abs(direction.Y) > 0.0001f ? reachY / Math.Abs(direction.Y) : float.MaxValue;
            return center + direction * Math.Min(scaleX, scaleY);
        }
    }
}
