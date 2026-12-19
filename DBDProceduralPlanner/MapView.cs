using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

using LightWinUI3;






namespace DBDProceduralPlanner
{
    public enum MapViewMode
    {
        /* Tiles as the game will place them: shapes, icons, roads and facing. */
        Icons,

        /* The raw values the game reads from each layer. */
        Numbers
    }






    /* A cell of the map and the mouse button that acted on it. */
    public sealed class MapCellEventArgs : EventArgs
    {
        public int X { get; private set; }
        public int Y { get; private set; }
        public MouseButtons Button { get; private set; }


        public MapCellEventArgs(int x, int y, MouseButtons button)
        {
            this.X = x;
            this.Y = y;
            this.Button = button;
        }
    }






    /*
        * The 2D map. It only shows the map and reports what the mouse does on its cells, the form decides what that paints.
        * A drag reports every cell it crosses, even when the mouse moves faster than one cell at a time.
    */
    [ToolboxItem(false)]
    public class MapView : Control
    {
        /* The smallest and largest scale of the manual scale mode, in percent of the standard tile size. */
        public const int MinimumScalePercent = 10;
        public const int MaximumScalePercent = 400;

        private TileMap map = null;
        private TileMatches matches = null;
        private MapViewMode mode = MapViewMode.Icons;
        private int brushWidth = 1;
        private int brushHeight = 1;
        private bool isSelecting = false;
        private bool isControlHeld = false;
        private bool isCompassShown = false;
        private List<CompassMark> compassMarks = new List<CompassMark>();
        private Rectangle selection = Rectangle.Empty;
        private int[] selectedCells = Array.Empty<int>();
        private string emptyText = "";

        private bool isAutoScale = true;
        private int scalePercent = 100;
        private int scrollX = 0;
        private int scrollY = 0;
        private int maximumScrollX = 0;
        private int maximumScrollY = 0;

        /* The part of the view the map is drawn in: the client area less the scroll bars shown in manual scale. */
        private Rectangle viewport = Rectangle.Empty;

        /* The scroll bar lanes and thumbs, drawn and hit-tested by the view itself. */
        private Rectangle horizontalBar = Rectangle.Empty;
        private Rectangle verticalBar = Rectangle.Empty;
        private RectangleF horizontalThumb = RectangleF.Empty;
        private RectangleF verticalThumb = RectangleF.Empty;

        /* Which thumb is being dragged: 0 none, 1 horizontal, 2 vertical; and where it was grabbed. */
        private int scrollDrag = 0;
        private float scrollDragOffset = 0f;

        /* The bars expand from a thin thumb to the full WinUI track while the pointer is over them or a thumb is dragged. */
        private readonly AnimatedValue horizontalExpansion;
        private readonly AnimatedValue verticalExpansion;

        private float cellSize = 0f;
        private float originX = 0f;
        private float originY = 0f;

        /* Where the mouse is, in cells with fractions; the brush footprint is centered on it. */
        private float mouseCellX = -1f;
        private float mouseCellY = -1f;

        private MouseButtons dragButton = MouseButtons.None;
        private int lastDragX = -1;
        private int lastDragY = -1;


        [Category("Behavior")]
        [Description("The map shown, nothing is drawn but the empty text while it's null.")]
        [Browsable(false)]
        [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
        public TileMap Map
        {
            get { return this.map; }
            set
            {
                this.map = value;
                this.scrollX = 0;
                this.scrollY = 0;
                this.SetHover(-1, -1);
                this.UpdateLayout();
                this.Invalidate();
            }
        }


        [Category("Appearance")]
        [Description("Icons shows the tiles as the game places them, Numbers the raw values of every layer.")]
        [DefaultValue(MapViewMode.Icons)]
        public MapViewMode Mode
        {
            get { return this.mode; }
            set
            {
                this.mode = value;
                this.Invalidate();
            }
        }


        [Category("Appearance")]
        [Description("Shrinks the map to fit the view while on. Off keeps the tiles at ScalePercent and adds scroll bars where the map doesn't fit.")]
        [DefaultValue(true)]
        public bool IsAutoScale
        {
            get { return this.isAutoScale; }
            set
            {
                if (this.isAutoScale == value)
                    return;

                this.isAutoScale = value;
                this.scrollX = 0;
                this.scrollY = 0;
                this.UpdateLayout();
                this.Invalidate();
            }
        }


        [Category("Appearance")]
        [Description("Tile size in percent of the standard size while auto scale is off; 100 is the standard tile size.")]
        [DefaultValue(100)]
        public int ScalePercent
        {
            get { return this.scalePercent; }
            set
            {
                int clamped = Math.Clamp(value, MinimumScalePercent, MaximumScalePercent);
                if (clamped == this.scalePercent)
                    return;

                /* The point in the middle of the view stays there, as far as the scroll bars reach. */
                bool isAnchored = this.isAutoScale == false && this.map != null && this.cellSize > 0f && this.viewport.Width > 0 && this.viewport.Height > 0;
                float centerCellX = 0f;
                float centerCellY = 0f;
                if (isAnchored)
                {
                    centerCellX = (this.viewport.Left + this.viewport.Width / 2f - this.originX) / this.cellSize;
                    centerCellY = (this.viewport.Top + this.viewport.Height / 2f - this.originY) / this.cellSize;
                }

                this.scalePercent = clamped;
                this.UpdateLayout();

                if (isAnchored)
                {
                    float baseX = this.originX + this.scrollX;
                    float baseY = this.originY + this.scrollY;
                    int desiredX = (int)Math.Round(baseX - (this.viewport.Left + this.viewport.Width / 2f - centerCellX * this.cellSize));
                    int desiredY = (int)Math.Round(baseY - (this.viewport.Top + this.viewport.Height / 2f - centerCellY * this.cellSize));
                    this.scrollX = desiredX;
                    this.scrollY = desiredY;
                    this.UpdateLayout();
                }

                this.Invalidate();
            }
        }


        [Category("Appearance")]
        [Description("Width in cells of the footprint drawn under the mouse.")]
        [DefaultValue(1)]
        public int BrushWidth
        {
            get { return this.brushWidth; }
            set
            {
                this.brushWidth = Math.Max(1, value);
                this.BrushX = this.map == null || this.HoverX < 0 ? -1 : GetFootprintStart(this.mouseCellX, this.brushWidth, this.map.Width);
                this.Invalidate();
            }
        }


        [Category("Appearance")]
        [Description("Height in cells of the footprint drawn under the mouse.")]
        [DefaultValue(1)]
        public int BrushHeight
        {
            get { return this.brushHeight; }
            set
            {
                this.brushHeight = Math.Max(1, value);
                this.BrushY = this.map == null || this.HoverY < 0 ? -1 : GetFootprintStart(this.mouseCellY, this.brushHeight, this.map.Height);
                this.Invalidate();
            }
        }


        [Category("Behavior")]
        [Description("The game's tiles that fit each cell; cells that ask for a tile none fits get a warning outline. Null marks nothing.")]
        [Browsable(false)]
        [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
        public TileMatches Matches
        {
            get { return this.matches; }
            set
            {
                this.matches = value;
                this.Invalidate();
            }
        }


        [Category("Appearance")]
        [Description("Text shown in the middle while there's no map.")]
        [DefaultValue("")]
        [Localizable(true)]
        public string EmptyText
        {
            get { return this.emptyText; }
            set
            {
                this.emptyText = value ?? "";
                this.Invalidate();
            }
        }


        [Category("Behavior")]
        [Description("Whether a left click selects the cell instead of painting it. Ctrl + left click always selects.")]
        [DefaultValue(false)]
        public bool IsSelecting
        {
            get { return this.isSelecting; }
            set
            {
                this.isSelecting = value;
                this.UpdateCursor();
                this.Invalidate();
            }
        }


        [Category("Appearance")]
        [Description("Draws the hours of the clock and the cardinal directions around the map, 12 o'clock and north at the top.")]
        [DefaultValue(false)]
        public bool IsCompassShown
        {
            get { return this.isCompassShown; }
            set
            {
                this.isCompassShown = value;
                this.Invalidate();
            }
        }


        /* The marks drawn around the map while the compass is shown, their texts in the current language. */
        [Browsable(false)]
        [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
        public List<CompassMark> CompassMarks
        {
            get { return this.compassMarks; }
            set
            {
                this.compassMarks = value ?? new List<CompassMark>();
                this.Invalidate();
            }
        }


        [Category("Appearance")]
        [Description("Cells outlined as selected, in cells. Empty selects nothing.")]
        [Browsable(false)]
        [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
        public Rectangle Selection
        {
            get { return this.selection; }
            set
            {
                if (this.selection == value)
                    return;

                this.selection = value;
                this.Invalidate();
            }
        }


        /* Several selected cells, drawn one by one; takes precedence over Selection while it has entries. */
        [Category("Appearance")]
        [Description("Cell indices outlined as selected; empty uses Selection instead.")]
        [Browsable(false)]
        [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
        public int[] SelectedCells
        {
            get { return this.selectedCells; }
            set
            {
                this.selectedCells = value ?? Array.Empty<int>();
                this.Invalidate();
            }
        }


        /* The cell under the mouse, -1 when there's none. */
        [Browsable(false)]
        public int HoverX { get; private set; } = -1;

        [Browsable(false)]
        public int HoverY { get; private set; } = -1;


        /* The top-left cell of the brush footprint, centered on the mouse and kept inside the map; -1 when the mouse is off the map. */
        [Browsable(false)]
        public int BrushX { get; private set; } = -1;

        [Browsable(false)]
        public int BrushY { get; private set; } = -1;


        [Category("Mouse")]
        [Description("A left or right button went down on a cell: a stroke starts.")]
        public event EventHandler<MapCellEventArgs> CellPressed;

        [Category("Mouse")]
        [Description("A stroke went over another cell.")]
        public event EventHandler<MapCellEventArgs> CellDragged;

        [Category("Mouse")]
        [Description("The stroke ended: its button went up or the mouse was taken by another window.")]
        public event EventHandler StrokeEnded;

        [Category("Mouse")]
        [Description("The middle button clicked a cell.")]
        public event EventHandler<MapCellEventArgs> CellPicked;

        [Category("Mouse")]
        [Description("A cell was clicked to select it: a left click while selecting, or Ctrl + left click.")]
        public event EventHandler<MapCellEventArgs> CellClicked;

        [Category("Mouse")]
        [Description("The mouse went over another cell, or off the map.")]
        public event EventHandler HoverChanged;


        public MapView()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw | ControlStyles.Selectable, true);
            this.TabStop = false;
            this.horizontalExpansion = new AnimatedValue(this, 0f);
            this.verticalExpansion = new AnimatedValue(this, 0f);
            Theme.Changed += Theme_Changed;
        }


        protected override void Dispose(bool disposing)
        {
            if (disposing)
                Theme.Changed -= Theme_Changed;

            base.Dispose(disposing);
        }


        private void Theme_Changed(object sender, EventArgs e)
        {
            this.Invalidate();
        }


        private float Dp(float value)
        {
            return value * this.DeviceDpi / 96f;
        }






        /*
            * Square cells: as large as fit with auto scale, otherwise the chosen percent of the standard size.
            * In manual scale the scroll bars appear on the axes the map doesn't fit on, and the map is centered on the axes it does fit on.
        */
        private void UpdateLayout()
        {
            this.viewport = this.ClientRectangle;
            this.horizontalBar = Rectangle.Empty;
            this.verticalBar = Rectangle.Empty;
            this.horizontalThumb = RectangleF.Empty;
            this.verticalThumb = RectangleF.Empty;
            this.maximumScrollX = 0;
            this.maximumScrollY = 0;

            if (this.map == null)
            {
                this.cellSize = 0f;
                return;
            }

            if (this.isAutoScale)
            {
                this.scrollX = 0;
                this.scrollY = 0;

                /* The clock and the directions take a band around the map. */
                Rectangle area = this.ClientRectangle;
                if (this.isCompassShown)
                    area.Inflate(-this.GetCompassBand(), -this.GetCompassBand());

                this.cellSize = Math.Min(area.Width / (float)this.map.Width, area.Height / (float)this.map.Height);
                this.cellSize = (float)Math.Floor(Math.Max(4f, Math.Min(this.cellSize, this.Dp(112f))));

                this.originX = area.Left + (float)Math.Floor((area.Width - this.cellSize * this.map.Width) / 2f);
                this.originY = area.Top + (float)Math.Floor((area.Height - this.cellSize * this.map.Height) / 2f);
                return;
            }


            /* The standard size is the largest cell auto scale uses, 112 pixels at 96 DPI. */
            this.cellSize = (float)Math.Floor(Math.Max(4f, this.Dp(112f) * this.scalePercent / 100f));

            float band = this.isCompassShown ? this.GetCompassBand() : 0f;
            float contentWidth = this.map.Width * this.cellSize + band * 2f;
            float contentHeight = this.map.Height * this.cellSize + band * 2f;
            int barSize = (int)Math.Round(this.Dp(16f));

            /* A bar on one side takes room from the other, so the second check counts the first bar already. */
            bool hasVertical = contentHeight > this.ClientSize.Height;
            bool hasHorizontal = contentWidth > this.ClientSize.Width - (hasVertical ? barSize : 0);
            if (hasHorizontal)
                hasVertical = contentHeight > this.ClientSize.Height - barSize;

            this.viewport = new Rectangle(0, 0, this.ClientSize.Width - (hasVertical ? barSize : 0), this.ClientSize.Height - (hasHorizontal ? barSize : 0));

            this.maximumScrollX = Math.Max(0, (int)Math.Ceiling(contentWidth - this.viewport.Width));
            this.maximumScrollY = Math.Max(0, (int)Math.Ceiling(contentHeight - this.viewport.Height));
            this.scrollX = Math.Clamp(this.scrollX, 0, this.maximumScrollX);
            this.scrollY = Math.Clamp(this.scrollY, 0, this.maximumScrollY);

            /* Axes that fit are centered, the others start at the edge and follow their scroll bar. */
            float baseX = this.viewport.Left + (contentWidth <= this.viewport.Width ? (float)Math.Floor((this.viewport.Width - contentWidth) / 2f) : 0f) + band;
            float baseY = this.viewport.Top + (contentHeight <= this.viewport.Height ? (float)Math.Floor((this.viewport.Height - contentHeight) / 2f) : 0f) + band;
            this.originX = baseX - this.scrollX;
            this.originY = baseY - this.scrollY;

            if (hasHorizontal)
                this.horizontalBar = new Rectangle(0, this.ClientSize.Height - barSize, Math.Max(0, this.ClientSize.Width - (hasVertical ? barSize : 0)), barSize);
            if (hasVertical)
                this.verticalBar = new Rectangle(this.ClientSize.Width - barSize, 0, barSize, Math.Max(0, this.ClientSize.Height - (hasHorizontal ? barSize : 0)));

            this.horizontalThumb = this.MeasureThumb(this.horizontalBar, true, contentWidth, this.viewport.Width, this.scrollX, this.maximumScrollX);
            this.verticalThumb = this.MeasureThumb(this.verticalBar, false, contentHeight, this.viewport.Height, this.scrollY, this.maximumScrollY);
        }


        /* Where the thumb of a bar sits and how long it is: a share of the track between the arrows, equal to the visible part of the content. */
        private RectangleF MeasureThumb(Rectangle bar, bool isHorizontal, float contentSize, int viewSize, int scroll, int maximumScroll)
        {
            if (bar.IsEmpty || contentSize <= 0f)
                return RectangleF.Empty;

            float arrowLength = this.Dp(16f);
            float barLength = isHorizontal ? bar.Width : bar.Height;
            float trackLength = Math.Max(1f, barLength - arrowLength * 2f);
            float thumbLength = Math.Max(this.Dp(24f), Math.Min(trackLength, trackLength * viewSize / contentSize));
            float fraction = maximumScroll <= 0 ? 0f : Math.Clamp((float)scroll / maximumScroll, 0f, 1f);
            float start = arrowLength + (trackLength - thumbLength) * fraction;

            if (isHorizontal)
                return new RectangleF(bar.Left + start, bar.Top, thumbLength, bar.Height);

            return new RectangleF(bar.Left, bar.Top + start, bar.Width, thumbLength);
        }


        /* A click on an arrow moves one step, a click on the track beside the thumb moves a page. */
        private bool StartScrollDrag(Point point)
        {
            float arrowLength = this.Dp(16f);
            int step = Math.Max((int)Math.Round(this.Dp(32f)), (int)Math.Round(this.cellSize));

            if (this.horizontalBar.Contains(point))
            {
                if (point.X >= this.horizontalThumb.Left && point.X <= this.horizontalThumb.Right)
                {
                    this.scrollDrag = 1;
                    this.scrollDragOffset = point.X - this.horizontalThumb.Left;
                    this.Capture = true;
                }
                else if (point.X < this.horizontalBar.Left + arrowLength)
                    this.ScrollBy(-step, 0);
                else if (point.X > this.horizontalBar.Right - arrowLength)
                    this.ScrollBy(step, 0);
                else
                    this.ScrollBy(point.X < this.horizontalThumb.Left ? -this.viewport.Width : this.viewport.Width, 0);

                return true;
            }

            if (this.verticalBar.Contains(point))
            {
                if (point.Y >= this.verticalThumb.Top && point.Y <= this.verticalThumb.Bottom)
                {
                    this.scrollDrag = 2;
                    this.scrollDragOffset = point.Y - this.verticalThumb.Top;
                    this.Capture = true;
                }
                else if (point.Y < this.verticalBar.Top + arrowLength)
                    this.ScrollBy(0, -step);
                else if (point.Y > this.verticalBar.Bottom - arrowLength)
                    this.ScrollBy(0, step);
                else
                    this.ScrollBy(0, point.Y < this.verticalThumb.Top ? -this.viewport.Height : this.viewport.Height);

                return true;
            }

            return false;
        }


        private void DragScroll(Point point)
        {
            float arrowLength = this.Dp(16f);

            if (this.scrollDrag == 1)
            {
                float trackStart = this.horizontalBar.Left + arrowLength;
                float travel = Math.Max(1f, this.horizontalBar.Width - arrowLength * 2f - this.horizontalThumb.Width);
                float fraction = Math.Clamp((point.X - this.scrollDragOffset - trackStart) / travel, 0f, 1f);
                this.SetScroll((int)Math.Round(fraction * this.maximumScrollX), this.scrollY);
            }
            else if (this.scrollDrag == 2)
            {
                float trackStart = this.verticalBar.Top + arrowLength;
                float travel = Math.Max(1f, this.verticalBar.Height - arrowLength * 2f - this.verticalThumb.Height);
                float fraction = Math.Clamp((point.Y - this.scrollDragOffset - trackStart) / travel, 0f, 1f);
                this.SetScroll(this.scrollX, (int)Math.Round(fraction * this.maximumScrollY));
            }
        }


        /* The bar under the pointer, or the one being dragged, expands to its full WinUI track; the other one stays a thin thumb. */
        private void UpdateScrollHover(Point point)
        {
            bool isOverHorizontal = this.scrollDrag == 1 || (this.scrollDrag == 0 && this.horizontalBar.Contains(point));
            bool isOverVertical = this.scrollDrag == 2 || (this.scrollDrag == 0 && this.verticalBar.Contains(point));
            this.horizontalExpansion.Set(isOverHorizontal ? 1f : 0f, true);
            this.verticalExpansion.Set(isOverVertical ? 1f : 0f, true);
        }


        private void ScrollBy(int deltaX, int deltaY)
        {
            this.SetScroll(this.scrollX + deltaX, this.scrollY + deltaY);
        }


        private void SetScroll(int newScrollX, int newScrollY)
        {
            int clampedX = Math.Clamp(newScrollX, 0, this.maximumScrollX);
            int clampedY = Math.Clamp(newScrollY, 0, this.maximumScrollY);
            if (clampedX == this.scrollX && clampedY == this.scrollY)
                return;

            this.scrollX = clampedX;
            this.scrollY = clampedY;
            this.UpdateLayout();
            this.Invalidate();
        }


        protected override void OnMouseWheel(MouseEventArgs e)
        {
            if (this.isAutoScale == false && this.map != null && (this.verticalBar.IsEmpty == false || this.horizontalBar.IsEmpty == false))
            {
                bool isHorizontal = (Control.ModifierKeys & Keys.Shift) == Keys.Shift;
                int notches = Math.Max(1, Math.Abs(e.Delta) / SystemInformation.MouseWheelScrollDelta);
                int direction = e.Delta > 0 ? -1 : 1;
                int lines = SystemInformation.MouseWheelScrollLines;

                if (isHorizontal && this.horizontalBar.IsEmpty == false)
                {
                    int step = lines > 0 ? (int)Math.Round(this.cellSize) * lines : Math.Max(1, this.viewport.Width / 4);
                    this.ScrollBy(direction * notches * step, 0);
                }
                else if (this.verticalBar.IsEmpty == false)
                {
                    int step = lines > 0 ? (int)Math.Round(this.cellSize) * lines : Math.Max(1, this.viewport.Height / 4);
                    this.ScrollBy(0, direction * notches * step);
                }
                return;
            }

            base.OnMouseWheel(e);
        }


        private bool GetCellAt(Point point, out int cellX, out int cellY)
        {
            cellX = -1;
            cellY = -1;
            if (this.map == null || this.cellSize <= 0f || this.viewport.Contains(point) == false || point.X < this.originX || point.Y < this.originY)
                return false;

            cellX = (int)((point.X - this.originX) / this.cellSize);
            cellY = (int)((point.Y - this.originY) / this.cellSize);
            return cellX < this.map.Width && cellY < this.map.Height;
        }


        /*
            * The top-left cell of a footprint centered on a point given in cells: a 2 x 2 stamp dropped where four cells meet covers those four.
            * It's kept inside the map, so a stamp near the edge lands whole instead of partly or not at all.
        */
        public static int GetFootprintStart(float position, int size, int mapSize)
        {
            int start = (int)Math.Floor(position - size / 2f + 0.5f);
            return Math.Max(0, Math.Min(start, mapSize - size));
        }


        private int GetCompassBand()
        {
            return (int)Math.Round(this.Dp(46f));
        }


        /* The visible tile of a cell: the cell minus half the gap on every side. */
        private RectangleF GetCellBounds(int x, int y)
        {
            float gap = this.GetGap();
            return new RectangleF(this.originX + x * this.cellSize + gap / 2f, this.originY + y * this.cellSize + gap / 2f, this.cellSize - gap, this.cellSize - gap);
        }


        private float GetGap()
        {
            return Math.Max(this.Dp(2f), this.cellSize * 0.06f);
        }


        private float GetRadius()
        {
            return this.cellSize * 0.16f;
        }


        private static RectangleF Inflate(RectangleF bounds, float amount)
        {
            return new RectangleF(bounds.X - amount, bounds.Y - amount, bounds.Width + amount * 2f, bounds.Height + amount * 2f);
        }






        /* A click on the map takes the keyboard from the fields, so the tool keys work. */
        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            this.Focus();

            /* Scroll bar presses never paint, even if the bars cover the edge of the map. */
            this.UpdateLayout();
            if (e.Button == MouseButtons.Left && this.StartScrollDrag(e.Location))
            {
                this.UpdateScrollHover(e.Location);
                return;
            }

            int cellX;
            int cellY;
            if (this.GetCellAt(e.Location, out cellX, out cellY) == false)
                return;


            if (e.Button == MouseButtons.Middle)
            {
                EventHandler<MapCellEventArgs> pickHandler = this.CellPicked;
                if (pickHandler != null)
                    pickHandler(this, new MapCellEventArgs(cellX, cellY, e.Button));
                return;
            }

            if (e.Button == MouseButtons.Left && this.dragButton == MouseButtons.None && this.IsSelectLook() && this.isSelecting == false)
            {
                EventHandler<MapCellEventArgs> clickHandler = this.CellClicked;
                if (clickHandler != null)
                    clickHandler(this, new MapCellEventArgs(cellX, cellY, e.Button));
                return;
            }

            if ((e.Button != MouseButtons.Left && e.Button != MouseButtons.Right) || this.dragButton != MouseButtons.None)
                return;


            /* A stroke paints where the footprint is, not just the cell under the mouse. */
            this.UpdateMouseCell(e.Location);
            this.dragButton = e.Button;
            this.lastDragX = this.BrushX;
            this.lastDragY = this.BrushY;

            EventHandler<MapCellEventArgs> handler = this.CellPressed;
            if (handler != null)
                handler(this, new MapCellEventArgs(this.BrushX, this.BrushY, e.Button));
        }


        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);

            if (this.scrollDrag != 0)
            {
                this.DragScroll(e.Location);
                return;
            }

            this.UpdateScrollHover(e.Location);

            int cellX;
            int cellY;
            bool isOverCell = this.GetCellAt(e.Location, out cellX, out cellY);
            this.UpdateMouseCell(e.Location);
            this.SetHover(isOverCell ? cellX : -1, isOverCell ? cellY : -1);
            this.RefreshModifierKeys();

            if (this.dragButton != MouseButtons.None && isOverCell && (this.BrushX != this.lastDragX || this.BrushY != this.lastDragY))
                this.DragTo(this.BrushX, this.BrushY);
        }


        /* Every cell on the line from the last one, so a fast drag leaves no gaps. */
        private void DragTo(int cellX, int cellY)
        {
            int x = this.lastDragX;
            int y = this.lastDragY;
            int stepsX = Math.Abs(cellX - x);
            int stepsY = Math.Abs(cellY - y);
            int directionX = Math.Sign(cellX - x);
            int directionY = Math.Sign(cellY - y);
            int error = stepsX - stepsY;

            EventHandler<MapCellEventArgs> handler = this.CellDragged;
            while (x != cellX || y != cellY)
            {
                int doubled = error * 2;
                if (doubled > -stepsY)
                {
                    error -= stepsY;
                    x += directionX;
                }

                if (doubled < stepsX)
                {
                    error += stepsX;
                    y += directionY;
                }

                if (handler != null)
                    handler(this, new MapCellEventArgs(x, y, this.dragButton));
            }

            this.lastDragX = cellX;
            this.lastDragY = cellY;
        }


        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);

            if (this.scrollDrag != 0)
            {
                this.scrollDrag = 0;
                this.Capture = false;
                this.UpdateScrollHover(e.Location);
                this.Invalidate();
                return;
            }

            if (e.Button == this.dragButton)
                this.EndStroke();
        }


        /* Lost the mouse, e.g. Alt+Tab while painting: the stroke ends where it is. */
        protected override void OnMouseCaptureChanged(EventArgs e)
        {
            base.OnMouseCaptureChanged(e);

            if (this.Capture == false)
            {
                this.scrollDrag = 0;
                this.EndStroke();
            }
        }


        private void EndStroke()
        {
            if (this.dragButton == MouseButtons.None)
                return;

            this.dragButton = MouseButtons.None;
            this.UpdateCursor();
            this.Invalidate();

            EventHandler handler = this.StrokeEnded;
            if (handler != null)
                handler(this, EventArgs.Empty);
        }


        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);

            if (this.scrollDrag == 0)
            {
                this.horizontalExpansion.Set(0f, true);
                this.verticalExpansion.Set(0f, true);
            }

            if (this.dragButton == MouseButtons.None)
                this.SetHover(-1, -1);
        }


        /* The mouse in cells with fractions, and the footprint centered on it; a footprint that moves is drawn again. */
        private void UpdateMouseCell(Point point)
        {
            if (this.map == null || this.cellSize <= 0f)
                return;

            this.mouseCellX = (point.X - this.originX) / this.cellSize;
            this.mouseCellY = (point.Y - this.originY) / this.cellSize;

            int brushX = GetFootprintStart(this.mouseCellX, this.brushWidth, this.map.Width);
            int brushY = GetFootprintStart(this.mouseCellY, this.brushHeight, this.map.Height);
            if (brushX != this.BrushX || brushY != this.BrushY)
            {
                this.BrushX = brushX;
                this.BrushY = brushY;
                this.Invalidate();
            }
        }


        /* While selecting, or holding Ctrl when no stroke is going on, a click selects: the outline and the cursor say so. */
        private bool IsSelectLook()
        {
            return this.isSelecting || (this.isControlHeld && this.dragButton == MouseButtons.None);
        }


        /* Ctrl went down or up; the form calls this too, as the map doesn't have the keyboard while a field does. */
        public void RefreshModifierKeys()
        {
            bool isHeld = (Control.ModifierKeys & Keys.Control) == Keys.Control;
            if (isHeld == this.isControlHeld)
                return;

            this.isControlHeld = isHeld;
            this.UpdateCursor();
            this.Invalidate();
        }


        private void UpdateCursor()
        {
            this.Cursor = this.HoverX >= 0 ? (this.IsSelectLook() ? Cursors.Hand : Cursors.Cross) : Cursors.Default;
        }


        private void SetHover(int x, int y)
        {
            if (x == this.HoverX && y == this.HoverY)
                return;

            this.HoverX = x;
            this.HoverY = y;
            if (x < 0)
            {
                this.BrushX = -1;
                this.BrushY = -1;
            }

            this.UpdateCursor();
            this.Invalidate();

            EventHandler handler = this.HoverChanged;
            if (handler != null)
                handler(this, EventArgs.Empty);
        }






        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics graphics = e.Graphics;
            Color surface = Rendering.GetSurfaceColor(this.Parent ?? this);

            using (SolidBrush backgroundBrush = new SolidBrush(surface))
            {
                graphics.FillRectangle(backgroundBrush, this.ClientRectangle);
            }

            this.UpdateLayout();
            if (this.map == null)
            {
                Rendering.DrawText(graphics, this.emptyText, Typography.GetFont(TextStyle.Body), this.ClientRectangle, Theme.Palette.TextSecondary, surface, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.WordBreak);
                return;
            }


            graphics.SmoothingMode = SmoothingMode.AntiAlias;
            graphics.PixelOffsetMode = PixelOffsetMode.Half;

            /* In manual scale the map is clipped to the viewport, so nothing shows under the scroll bars. */
            GraphicsState clipState = graphics.Save();
            graphics.SetClip(this.viewport);

            if (this.mode == MapViewMode.Numbers)
            {
                for (int y = 0; y < this.map.Height; y++)
                {
                    for (int x = 0; x < this.map.Width; x++)
                        this.DrawNumbersCell(graphics, x, y, surface);
                }

                this.DrawUnmatched(graphics);
                this.DrawSelection(graphics);
                this.DrawHover(graphics);
                this.DrawCompass(graphics, surface);
                graphics.Restore(clipState);
                this.DrawScrollBars(graphics, surface);
                return;
            }


            MapPieces pieces = new MapPieces(this.map);
            TileColors tileColors = TileColors.Current;

            /* Shapes, then roads over them, then icons, then what each cell says about rotation and density. */
            for (int i = 0; i < pieces.Pieces.Count; i++)
                this.DrawPieceShape(graphics, pieces, i);

            for (int y = 0; y < this.map.Height; y++)
            {
                for (int x = 0; x < this.map.Width; x++)
                {
                    PathType path = this.map.GetPath(x, y);
                    if (path != PathType.None && path != PathType.OrientationOnly)
                        DrawPathShape(graphics, path, Math.Max(0, this.map.GetRotation(x, y)), this.GetCellBounds(x, y), TileColors.WithAlpha(tileColors.GetIcon(this.map.GetTileType(x, y)), 0.30f));
                }
            }

            foreach (MapPiece piece in pieces.Pieces)
                this.DrawPieceIcon(graphics, piece);

            for (int y = 0; y < this.map.Height; y++)
            {
                for (int x = 0; x < this.map.Width; x++)
                    this.DrawCellOverlays(graphics, x, y);
            }

            this.DrawUnmatched(graphics);
            this.DrawSelection(graphics);
            this.DrawHover(graphics);
            this.DrawCompass(graphics, surface);
            graphics.Restore(clipState);
            this.DrawScrollBars(graphics, surface);
        }


        /* The scroll bars of manual scale, drawn like LightScrollBar: a thin thumb at rest that opens into the WinUI track with arrows. */
        private void DrawScrollBars(Graphics graphics, Color surface)
        {
            if (this.horizontalBar.IsEmpty == false)
                this.DrawScrollBar(graphics, surface, this.horizontalBar, this.horizontalThumb, true, this.horizontalExpansion.Value);

            if (this.verticalBar.IsEmpty == false)
                this.DrawScrollBar(graphics, surface, this.verticalBar, this.verticalThumb, false, this.verticalExpansion.Value);
        }


        private void DrawScrollBar(Graphics graphics, Color surface, Rectangle bar, RectangleF thumbLane, bool isHorizontal, float expanded)
        {
            Palette palette = Theme.Palette;
            float scale = this.DeviceDpi / 96f;
            float arrowLength = this.Dp(16f);
            Color trackColor = palette.FlyoutBackground;
            Color arrowColor = Rendering.Compose(palette.ControlStrongFillDefault, Rendering.Compose(trackColor, surface));
            Color thumbColor = palette.ControlStrongFillDefault;
            float across = isHorizontal ? bar.Height : bar.Width;

            if (expanded > 0.01f)
            {
                Rendering.FillRoundedRectangle(graphics, Color.FromArgb((int)Math.Round(trackColor.A * expanded), trackColor), bar, 6f * scale);

                Color arrowShown = Color.FromArgb((int)Math.Round(255 * expanded), arrowColor);
                float half = arrowLength / 2f;
                if (isHorizontal)
                {
                    DrawScrollArrow(graphics, new PointF(bar.Left + half, bar.Top + across / 2f), 0, arrowShown, scale);
                    DrawScrollArrow(graphics, new PointF(bar.Right - half, bar.Top + across / 2f), 1, arrowShown, scale);
                }
                else
                {
                    DrawScrollArrow(graphics, new PointF(bar.Left + across / 2f, bar.Top + half), 2, arrowShown, scale);
                    DrawScrollArrow(graphics, new PointF(bar.Left + across / 2f, bar.Bottom - half), 3, arrowShown, scale);
                }
            }


            /* The thin thumb rests near the outer edge, the expanded one sits in the middle, as in LightScrollBar. */
            float thickness = (2f + 4f * expanded) * scale;
            float offset = (across - thickness) / 2f + (across / 2f - 4f * scale) * (1f - expanded) * 0.5f;
            float thumbStart = isHorizontal ? thumbLane.Left - bar.Left : thumbLane.Top - bar.Top;
            float thumbLength = isHorizontal ? thumbLane.Width : thumbLane.Height;
            RectangleF thumbBounds = isHorizontal
                                         ? new RectangleF(bar.Left + thumbStart, bar.Top + offset, thumbLength, thickness)
                                         : new RectangleF(bar.Left + offset, bar.Top + thumbStart, thickness, thumbLength);

            Rendering.FillRoundedRectangle(graphics, thumbColor, thumbBounds, thickness / 2f);
        }


        /* The small triangles at the ends of an open scroll bar: 0 left, 1 right, 2 up, 3 down. */
        private static void DrawScrollArrow(Graphics graphics, PointF center, int direction, Color color, float scale)
        {
            float size = 4f * scale;
            PointF[] points;
            switch (direction)
            {
                case 0:
                    points = new PointF[] { new PointF(center.X - size / 2f, center.Y), new PointF(center.X + size / 2f, center.Y - size), new PointF(center.X + size / 2f, center.Y + size) };
                    break;

                case 1:
                    points = new PointF[] { new PointF(center.X + size / 2f, center.Y), new PointF(center.X - size / 2f, center.Y - size), new PointF(center.X - size / 2f, center.Y + size) };
                    break;

                case 2:
                    points = new PointF[] { new PointF(center.X, center.Y - size / 2f), new PointF(center.X + size, center.Y + size / 2f), new PointF(center.X - size, center.Y + size / 2f) };
                    break;

                default:
                    points = new PointF[] { new PointF(center.X, center.Y + size / 2f), new PointF(center.X + size, center.Y - size / 2f), new PointF(center.X - size, center.Y - size / 2f) };
                    break;
            }

            using (SolidBrush brush = new SolidBrush(color))
            {
                graphics.FillPolygon(brush, points);
            }
        }


        /* Cells with a Type and a Number no tile of the game fits: a dashed outline in the critical color. Matches made for another map are ignored. */
        private void DrawUnmatched(Graphics graphics)
        {
            if (this.matches == null || this.matches.GroupOfCell.Length != this.map.Width * this.map.Height)
                return;

            using (Pen warningPen = new Pen(Theme.Palette.Critical, this.Dp(2f)))
            {
                warningPen.DashStyle = DashStyle.Dash;

                for (int cell = 0; cell < this.matches.GroupOfCell.Length; cell++)
                {
                    if (this.matches.IsUnmatched(cell) == false)
                        continue;

                    using (GraphicsPath outline = Rendering.CreateRoundedRectangle(Inflate(this.GetCellBounds(cell % this.map.Width, cell / this.map.Width), -this.Dp(3f)), this.GetRadius()))
                    {
                        graphics.DrawPath(warningPen, outline);
                    }
                }
            }
        }


        /* Every cell of the piece as a rounded tile, with bridges over the gaps between its cells so the piece reads as one shape. */
        private void DrawPieceShape(Graphics graphics, MapPieces pieces, int pieceIndex)
        {
            MapPiece piece = pieces.Pieces[pieceIndex];
            TileColors tileColors = TileColors.Current;
            int width = this.map.Width;
            int firstCell = piece.Cells[0];
            float radius = this.GetRadius();


            /* Type None: no tile is spawned there, only a dashed outline marks the cell. */
            if (piece.Type == TileType.None)
            {
                using (GraphicsPath outline = Rendering.CreateRoundedRectangle(Inflate(this.GetCellBounds(firstCell % width, firstCell / width), -this.Dp(0.5f)), radius))
                using (Pen dashedPen = new Pen(tileColors.EmptyOutline, this.Dp(1f)))
                {
                    dashedPen.DashStyle = DashStyle.Dash;
                    graphics.DrawPath(dashedPen, outline);
                }
                return;
            }


            /* Type alone (Number still 0): a pale tile with a dashed border, the game can't pick a tile for it until it gets a Number. */
            if (piece.Number == 0)
            {
                RectangleF cellBounds = Inflate(this.GetCellBounds(firstCell % width, firstCell / width), -this.Dp(1f));
                Rendering.FillRoundedRectangle(graphics, TileColors.WithAlpha(tileColors.GetFill(piece.Type), 0.45f), cellBounds, radius);

                using (GraphicsPath outline = Rendering.CreateRoundedRectangle(cellBounds, radius))
                using (Pen dashedPen = new Pen(TileColors.WithAlpha(tileColors.GetIcon(piece.Type), 0.7f), this.Dp(1.5f)))
                {
                    dashedPen.DashStyle = DashStyle.Dash;
                    graphics.DrawPath(dashedPen, outline);
                }
                return;
            }


            Color fill = tileColors.GetFill(piece.Type);
            using (SolidBrush fillBrush = new SolidBrush(fill))
            {
                foreach (int cell in piece.Cells)
                {
                    int x = cell % width;
                    int y = cell / width;
                    RectangleF cellBounds = this.GetCellBounds(x, y);
                    Rendering.FillRoundedRectangle(graphics, fill, cellBounds, radius);

                    bool hasRight = this.IsInPiece(pieces, pieceIndex, x + 1, y);
                    bool hasBelow = this.IsInPiece(pieces, pieceIndex, x, y + 1);

                    if (hasRight)
                    {
                        RectangleF next = this.GetCellBounds(x + 1, y);
                        float left = cellBounds.Right - radius;
                        graphics.FillRectangle(fillBrush, left, cellBounds.Y, next.X + radius - left, cellBounds.Height);
                    }

                    if (hasBelow)
                    {
                        RectangleF next = this.GetCellBounds(x, y + 1);
                        float top = cellBounds.Bottom - radius;
                        graphics.FillRectangle(fillBrush, cellBounds.X, top, cellBounds.Width, next.Y + radius - top);
                    }

                    /* The small square where four cells of the piece meet. */
                    if (hasRight && hasBelow && this.IsInPiece(pieces, pieceIndex, x + 1, y + 1))
                    {
                        RectangleF diagonal = this.GetCellBounds(x + 1, y + 1);
                        float left = cellBounds.Right - radius;
                        float top = cellBounds.Bottom - radius;
                        graphics.FillRectangle(fillBrush, left, top, diagonal.X + radius - left, diagonal.Y + radius - top);
                    }
                }
            }
        }


        private bool IsInPiece(MapPieces pieces, int pieceIndex, int x, int y)
        {
            return this.map.IsInside(x, y) && pieces.PieceOfCell[y * this.map.Width + x] == pieceIndex;
        }


        /* The icon in the piece's largest square, always upright: the facing triangles show the rotation. */
        private void DrawPieceIcon(Graphics graphics, MapPiece piece)
        {
            if (piece.Type == TileType.None)
                return;

            TileColors tileColors = TileColors.Current;
            Color iconColor = piece.Number == 0 ? TileColors.WithAlpha(tileColors.GetIcon(piece.Type), 0.6f) : tileColors.GetIcon(piece.Type);

            RectangleF topLeft = this.GetCellBounds(piece.SquareX, piece.SquareY);
            RectangleF bottomRight = this.GetCellBounds(piece.SquareX + piece.SquareSide - 1, piece.SquareY + piece.SquareSide - 1);
            RectangleF square = RectangleF.FromLTRB(topLeft.Left, topLeft.Top, bottomRight.Right, bottomRight.Bottom);

            float iconSize = square.Width * (piece.SquareSide == 1 ? 0.52f : 0.44f);
            RectangleF iconBounds = new RectangleF(square.X + (square.Width - iconSize) / 2f, square.Y + (square.Height - iconSize) / 2f, iconSize, iconSize);
            TileIcons.Draw(graphics, Stamps.GetIcon(piece.Type, piece.Cells.Count), iconBounds, iconColor);


            /* The Number in the corner of structures: a shack and a main building may share it, or not, from map to map. */
            bool isLabelled = MapPieces.IsStructure(piece.Type);
            if (isLabelled && piece.Number > 0 && this.cellSize >= this.Dp(36f))
            {
                int firstCell = piece.Cells[0];
                RectangleF firstBounds = this.GetCellBounds(firstCell % this.map.Width, firstCell / this.map.Width);
                Rectangle labelBounds = Rectangle.Round(new RectangleF(firstBounds.X + this.Dp(6f), firstBounds.Y + this.Dp(3f), firstBounds.Width - this.Dp(12f), this.Dp(16f)));

                Color fill = tileColors.GetFill(piece.Type);
                Rendering.DrawText(graphics, piece.Number.ToString(), Typography.GetFont(TextStyle.Caption), labelBounds, TileColors.Blend(fill, iconColor, 0.75f), fill, TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
            }
        }


        /* Rotation and density of one cell, drawn over everything else. */
        private void DrawCellOverlays(Graphics graphics, int x, int y)
        {
            TileColors tileColors = TileColors.Current;
            RectangleF cellBounds = this.GetCellBounds(x, y);
            TileType type = this.map.GetTileType(x, y);
            PathType path = this.map.GetPath(x, y);
            int rotation = this.map.GetRotation(x, y);


            if (rotation >= 0)
            {
                DrawFacing(graphics, rotation, cellBounds, tileColors.Facing, false);

                /* What the game adds on top: straight paths may be flipped, crossroads get any quarter turn. */
                if (path == PathType.Straight && type != TileType.Blocker)
                    DrawFacing(graphics, (rotation + 180) % 360, cellBounds, tileColors.Facing, true);

                if (path == PathType.Crossroads && this.cellSize >= this.Dp(28f))
                {
                    float badgeSize = cellBounds.Width * 0.24f;
                    RectangleF badgeBounds = new RectangleF(cellBounds.Right - badgeSize - cellBounds.Width * 0.06f, cellBounds.Y + cellBounds.Height * 0.06f, badgeSize, badgeSize);
                    TileIcons.Draw(graphics, TileIcon.Rotate, badgeBounds, tileColors.Facing);
                }
            }


            Density density = this.map.GetDensity(x, y);
            if (density != Density.Unspecified)
                DrawDensity(graphics, density, cellBounds, TileColors.WithAlpha(tileColors.GetIcon(type), 0.8f));
        }


        /* The raw values: Number in the middle, Type, Path (with rotation) and Density in the corners. Unknown values show as they are. */
        private void DrawNumbersCell(Graphics graphics, int x, int y, Color surface)
        {
            TileColors tileColors = TileColors.Current;
            RectangleF cellBounds = this.GetCellBounds(x, y);
            TileType type = this.map.GetTileType(x, y);

            Color fill = type == TileType.None ? TileColors.Blend(surface, Theme.Palette.TextPrimary, 0.06f) : tileColors.GetFill(type);
            Color textColor = type == TileType.None ? Theme.Palette.TextSecondary : tileColors.GetIcon(type);
            Color minorColor = TileColors.Blend(fill, textColor, 0.7f);
            Rendering.FillRoundedRectangle(graphics, fill, cellBounds, this.GetRadius());

            Rectangle bounds = Rectangle.Round(cellBounds);
            Font numberFont = Typography.GetFont(this.cellSize >= this.Dp(40f) ? TextStyle.BodyStrong : TextStyle.Caption);
            Rendering.DrawText(graphics, this.map.GetNumber(x, y).ToString(), numberFont, bounds, textColor, fill, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
            if (this.cellSize < this.Dp(52f))
                return;


            Font minorFont = Typography.GetFont(TextStyle.Caption);
            int inset = (int)this.Dp(5f);
            int lineHeight = (int)this.Dp(16f);
            Rectangle topLine = new Rectangle(bounds.X + inset, bounds.Y + (int)this.Dp(2f), bounds.Width - inset * 2, lineHeight);
            Rectangle bottomLine = new Rectangle(bounds.X + inset, bounds.Bottom - lineHeight - (int)this.Dp(2f), bounds.Width - inset * 2, lineHeight);

            string pathText = "P" + this.map.GetLayerValue(TileMap.PathLayer, x, y);
            int rotation = this.map.GetRotation(x, y);
            if (rotation > 0)
                pathText += " " + rotation + "°";

            TextFormatFlags flags = TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding;
            Rendering.DrawText(graphics, "T" + this.map.GetLayerValue(TileMap.TypeLayer, x, y), minorFont, topLine, minorColor, fill, flags | TextFormatFlags.Left);
            Rendering.DrawText(graphics, pathText, minorFont, topLine, minorColor, fill, flags | TextFormatFlags.Right);
            Rendering.DrawText(graphics, "D" + this.map.GetLayerValue(TileMap.DensityLayer, x, y), minorFont, bottomLine, minorColor, fill, flags | TextFormatFlags.Left);
        }


        /* The selected cells: a thick outline in the accent color, like the 3D view's, a little outside the tiles so it doesn't hide them. */
        private void DrawSelection(Graphics graphics)
        {
            if (this.selectedCells.Length > 0)
            {
                foreach (int cell in this.selectedCells)
                {
                    int x = cell % this.map.Width;
                    int y = cell / this.map.Width;
                    if (this.map.IsInside(x, y) == false)
                        continue;

                    RectangleF cellBounds = Inflate(this.GetCellBounds(x, y), this.GetGap() / 2f);
                    Rendering.DrawRoundedRectangle(graphics, Theme.Palette.AccentDefault, cellBounds, this.GetRadius() + this.GetGap() / 2f, this.Dp(3f));
                }
                return;
            }

            if (this.selection.IsEmpty)
                return;

            int lastX = Math.Min(this.selection.Right, this.map.Width) - 1;
            int lastY = Math.Min(this.selection.Bottom, this.map.Height) - 1;
            if (this.selection.X < 0 || this.selection.Y < 0 || lastX < this.selection.X || lastY < this.selection.Y)
                return;

            RectangleF first = this.GetCellBounds(this.selection.X, this.selection.Y);
            RectangleF last = this.GetCellBounds(lastX, lastY);
            RectangleF bounds = Inflate(RectangleF.FromLTRB(first.Left, first.Top, last.Right, last.Bottom), this.GetGap() / 2f);
            Rendering.DrawRoundedRectangle(graphics, Theme.Palette.AccentDefault, bounds, this.GetRadius() + this.GetGap() / 2f, this.Dp(3f));
        }


        /*
            * The brush footprint centered on the mouse, filled and outlined thinly.
            * While a click would select: the cell under the mouse only, outlined thick and unfilled like the selection, so Ctrl visibly changes what a click does.
        */
        private void DrawHover(Graphics graphics)
        {
            if (this.HoverX < 0 || this.HoverY < 0)
                return;

            Color accent = Theme.Palette.AccentDefault;
            if (this.IsSelectLook())
            {
                RectangleF cell = Inflate(this.GetCellBounds(this.HoverX, this.HoverY), this.GetGap() / 2f);
                Rendering.DrawRoundedRectangle(graphics, TileColors.WithAlpha(accent, 0.85f), cell, this.GetRadius() + this.GetGap() / 2f, this.Dp(2.5f));
                return;
            }

            if (this.BrushX < 0 || this.BrushY < 0)
                return;

            int lastX = Math.Min(this.BrushX + this.brushWidth, this.map.Width) - 1;
            int lastY = Math.Min(this.BrushY + this.brushHeight, this.map.Height) - 1;
            RectangleF first = this.GetCellBounds(this.BrushX, this.BrushY);
            RectangleF last = this.GetCellBounds(lastX, lastY);
            RectangleF footprint = RectangleF.FromLTRB(first.Left, first.Top, last.Right, last.Bottom);

            Rendering.FillRoundedRectangle(graphics, TileColors.WithAlpha(accent, 0.14f), footprint, this.GetRadius());
            Rendering.DrawRoundedRectangle(graphics, accent, Inflate(footprint, this.Dp(1f)), this.GetRadius() + this.Dp(1f), this.Dp(2f));
        }


        /* The hours around the map, the cardinal directions a step further out in the accent color, over everything else. */
        private void DrawCompass(Graphics graphics, Color surface)
        {
            if (this.isCompassShown == false || this.compassMarks.Count == 0)
                return;

            float halfWidth = this.cellSize * this.map.Width / 2f;
            float halfHeight = this.cellSize * this.map.Height / 2f;
            System.Numerics.Vector2 center = new System.Numerics.Vector2(this.originX + halfWidth, this.originY + halfHeight);
            float band = this.GetCompassBand();

            Font hourFont = Typography.GetFont(TextStyle.Caption);
            Font cardinalFont = Typography.GetFont(TextStyle.BodyStrong);
            foreach (CompassMark mark in this.compassMarks)
            {
                System.Numerics.Vector2 position = Compass.GetPosition(center, halfWidth, halfHeight, mark.Direction, mark.IsCardinal ? band * 0.72f : band * 0.30f);
                Font font = mark.IsCardinal ? cardinalFont : hourFont;
                Color color = mark.IsCardinal ? Theme.Palette.AccentDefault : Theme.Palette.TextSecondary;

                Size size = TextRenderer.MeasureText(mark.Text, font, Size.Empty, TextFormatFlags.NoPadding);
                Rectangle bounds = new Rectangle((int)Math.Round(position.X - size.Width / 2f), (int)Math.Round(position.Y - size.Height / 2f), size.Width, size.Height);
                Rendering.DrawText(graphics, mark.Text, font, bounds, color, surface, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
            }
        }






        /*
            * Roads from the middle of the cell to the sides the path opens to, turned clockwise by the rotation.
            * At 0 degrees: Straight runs north - south, Dead end opens north, Corner north and west, T-junction east, south and west.
            * Straight and Corner follow the game's path tiles (BP_TL_Pt_16x16_StraightHD01 and CornerHD01: the corner keeps its objects on the east
            * and south sides); Dead end and T-junction tiles haven't been looked at, they keep the planner's own guess.
        */
        public static int GetPathSides(PathType path, int rotation)
        {
            const int north = 1;
            const int east = 2;
            const int south = 4;
            const int west = 8;

            int sides = 0;
            switch (path)
            {
                case PathType.Straight: sides = north | south; break;
                case PathType.DeadEnd: sides = north; break;
                case PathType.Corner: sides = north | west; break;
                case PathType.TJunction: sides = east | south | west; break;
                case PathType.Crossroads:
                case PathType.OrientedCrossroads: sides = north | east | south | west; break;
                default: break;
            }

            for (int turn = 0; turn < (rotation / 90) % 4; turn++)
                sides = ((sides << 1) | (sides >> 3)) & 0xF;

            return sides;
        }


        public static void DrawPathShape(Graphics graphics, PathType path, int rotation, RectangleF cell, Color color)
        {
            int sides = GetPathSides(path, rotation);
            float centerX = cell.X + cell.Width / 2f;
            float centerY = cell.Y + cell.Height / 2f;
            float roadWidth = cell.Width * 0.18f;

            using (Pen roadPen = new Pen(color, roadWidth))
            {
                roadPen.StartCap = LineCap.Round;
                roadPen.EndCap = LineCap.Flat;

                if ((sides & 1) != 0)
                    graphics.DrawLine(roadPen, centerX, centerY, centerX, cell.Y);
                if ((sides & 2) != 0)
                    graphics.DrawLine(roadPen, centerX, centerY, cell.Right, centerY);
                if ((sides & 4) != 0)
                    graphics.DrawLine(roadPen, centerX, centerY, centerX, cell.Bottom);
                if ((sides & 8) != 0)
                    graphics.DrawLine(roadPen, centerX, centerY, cell.X, centerY);
            }

            /* Unspecified opens nowhere: a ring in the middle. */
            if (sides == 0 && path != PathType.None)
            {
                float ringSize = roadWidth * 1.6f;
                using (Pen ringPen = new Pen(color, roadWidth * 0.5f))
                {
                    graphics.DrawEllipse(ringPen, centerX - ringSize / 2f, centerY - ringSize / 2f, ringSize, ringSize);
                }
            }
        }


        /* A small triangle on the side the cell faces: north at 0 degrees, clockwise. Hollow for a facing the game may also pick. */
        public static void DrawFacing(Graphics graphics, int rotation, RectangleF cell, Color color, bool isHollow)
        {
            float size = cell.Width * 0.15f;
            float edgeDistance = cell.Height / 2f - cell.Height * 0.07f - size * 0.5f;

            GraphicsState stateBeforeFacing = graphics.Save();
            graphics.TranslateTransform(cell.X + cell.Width / 2f, cell.Y + cell.Height / 2f);
            graphics.RotateTransform(rotation);

            PointF[] triangle = new PointF[]
            {
                new PointF(0f, -edgeDistance - size * 0.5f),
                new PointF(size * 0.65f, -edgeDistance + size * 0.5f),
                new PointF(-size * 0.65f, -edgeDistance + size * 0.5f)
            };

            if (isHollow)
            {
                using (Pen trianglePen = new Pen(color, Math.Max(1f, size * 0.16f)))
                {
                    trianglePen.LineJoin = LineJoin.Round;
                    graphics.DrawPolygon(trianglePen, triangle);
                }
            }
            else
            {
                using (SolidBrush triangleBrush = new SolidBrush(color))
                {
                    graphics.FillPolygon(triangleBrush, triangle);
                }
            }

            graphics.Restore(stateBeforeFacing);
        }


        /* Dots in the bottom-right corner: one to three for Light to Heavy, a ring for Empty. */
        public static void DrawDensity(Graphics graphics, Density density, RectangleF area, Color color)
        {
            float dotSize = Math.Max(2f, area.Width * 0.08f);
            float spacing = dotSize * 1.6f;
            float right = area.Right - area.Width * 0.10f;
            float top = area.Bottom - area.Height * 0.10f - dotSize;

            if (density == Density.Empty)
            {
                using (Pen ringPen = new Pen(color, Math.Max(1f, dotSize * 0.25f)))
                {
                    graphics.DrawEllipse(ringPen, right - dotSize, top, dotSize, dotSize);
                }
                return;
            }

            using (SolidBrush dotBrush = new SolidBrush(color))
            {
                for (int i = 0; i < (int)density; i++)
                    graphics.FillEllipse(dotBrush, right - dotSize - i * spacing, top, dotSize, dotSize);
            }
        }
    }
}
