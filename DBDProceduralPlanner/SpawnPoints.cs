using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;

using LightWinUI3;






namespace DBDProceduralPlanner
{
    /* What a tile's spawner can put in its place. Spawners of other kinds (crows, edge props, lights, quadrants) aren't shown. */
    public enum SpawnKind
    {
        None,
        Generator,
        Totem,
        Hook,
        Basement,
        Chest,
        Hatch,
        ExitGate,
        Pallet,
        BreakableWall,
        Locker,
        Window,
        Survivor,
        Killer,
        KillerItem
    }






    /* How spawners are told apart, and the color of each kind's marker. */
    public static class SpawnKinds
    {
        private static readonly Dictionary<SpawnKind, Color> colors = new Dictionary<SpawnKind, Color>
        {
            { SpawnKind.Generator, Color.FromArgb(255, 204, 0) },
            { SpawnKind.Totem, Color.FromArgb(232, 226, 200) },
            { SpawnKind.Hook, Color.FromArgb(230, 40, 40) },
            { SpawnKind.Basement, Color.FromArgb(140, 20, 30) },
            { SpawnKind.Chest, Color.FromArgb(176, 120, 48) },
            { SpawnKind.Hatch, Color.FromArgb(0, 200, 190) },
            { SpawnKind.ExitGate, Color.FromArgb(60, 220, 90) },
            { SpawnKind.Pallet, Color.FromArgb(255, 140, 30) },
            { SpawnKind.BreakableWall, Color.FromArgb(150, 130, 110) },
            { SpawnKind.Locker, Color.FromArgb(70, 150, 120) },
            { SpawnKind.Window, Color.FromArgb(120, 190, 255) },
            { SpawnKind.Survivor, Color.FromArgb(40, 110, 255) },
            { SpawnKind.Killer, Color.FromArgb(200, 40, 200) },
            { SpawnKind.KillerItem, Color.FromArgb(140, 80, 200) }
        };


        /* Every kind shown in the legend, in its order. */
        public static IReadOnlyList<SpawnKind> All
        {
            get { return colors.Keys.ToList(); }
        }


        /* Every kind starts hidden: the 3D view opens on the tiles alone, and the legend switches kinds on one by one. */
        public static bool IsShownByDefault(SpawnKind kind)
        {
            return false;
        }


        /*
            * Spawners whose prop is drawn as a model: only the exit gate. Edge objects (trees, boulders, crates) are left out: the level generation
            * switches on only a few of them, which ones isn't known, and drawing them all buried every map in trees.
        */
        public static bool IsDrawnAsModel(string typeText)
        {
            return IsExit(typeText);
        }


        /* The game's name for the exit gate spawner isn't known for sure: any type naming an escape or an exit, the hatch aside. */
        public static bool IsExit(string typeText)
        {
            string type = TileCatalog.GetEnumValueName(typeText).ToLowerInvariant();
            return (type.Contains("escape") || type.Contains("exit")) && type.Contains("hatch") == false;
        }


        public static Color GetColor(SpawnKind kind)
        {
            Color color;
            return colors.TryGetValue(kind, out color) ? color : Color.Gray;
        }


        /*
            * A TileSpawnPoint says what it is in TileSpawnPointType (InteractableObject is the generator), an ActorSpawner in Type
            * (EGameplayElementType). Lockers and windows set no Type: their Visualization class names them.
        */
        public static SpawnKind Parse(string componentType, string typeText, string visualization)
        {
            string type = TileCatalog.GetEnumValueName(typeText).ToLowerInvariant();
            string shown = (visualization ?? "").ToLowerInvariant();

            if (componentType == "TileSpawnPoint")
            {
                switch (type)
                {
                    case "survivor":
                        return SpawnKind.Survivor;
                    case "killer":
                        return SpawnKind.Killer;
                    case "killeritem":
                        return SpawnKind.KillerItem;
                    case "interactableobject":
                    case "generator":
                        return SpawnKind.Generator;
                    default:
                        return shown.Contains("generator") ? SpawnKind.Generator : SpawnKind.None;
                }
            }

            if (IsExit(typeText))
                return SpawnKind.ExitGate;

            switch (type)
            {
                case "hatch":
                    return SpawnKind.Hatch;
                case "searchable":
                    return SpawnKind.Chest;
                case "totems":
                case "totem":
                    return SpawnKind.Totem;
                case "meatlocker_small":
                    return SpawnKind.Hook;
                case "meatlocker_big":
                    return SpawnKind.Basement;
                case "bookshelves":
                    return SpawnKind.Pallet;
                case "breakablewalls":
                    return SpawnKind.BreakableWall;
                case "generator":
                case "generators":
                    return SpawnKind.Generator;
                case "":
                    break;
                default:
                    return SpawnKind.None;
            }

            if (shown.Contains("closet") || shown.Contains("locker"))
                return SpawnKind.Locker;
            if (shown.Contains("window"))
                return SpawnKind.Window;
            if (shown.Contains("generator"))
                return SpawnKind.Generator;

            return SpawnKind.None;
        }
    }






    /* The kinds of spawn points as colored dots with their names; a click shows or hides a kind in the 3D view. */
    [ToolboxItem(false)]
    public class SpawnLegend : Control
    {
        private readonly HashSet<SpawnKind> visibleKinds = new HashSet<SpawnKind>(SpawnKinds.All.Where(SpawnKinds.IsShownByDefault));
        private readonly Dictionary<SpawnKind, string> names = new Dictionary<SpawnKind, string>();
        private string header = "";


        [Category("Appearance")]
        [Description("Text above the kinds.")]
        [DefaultValue("")]
        [Localizable(true)]
        public string Header
        {
            get { return this.header; }
            set
            {
                this.header = value ?? "";
                this.Invalidate();
            }
        }


        /* The kinds shown in the 3D view. */
        [Browsable(false)]
        public IReadOnlyCollection<SpawnKind> VisibleKinds
        {
            get { return this.visibleKinds; }
        }


        [Category("Behavior")]
        [Description("A kind was shown or hidden.")]
        public event EventHandler VisibleKindsChanged;


        public SpawnLegend()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            this.TabStop = false;
            this.Cursor = Cursors.Hand;
            Theme.Changed += Theme_Changed;
        }


        public void SetName(SpawnKind kind, string name)
        {
            this.names[kind] = name;
            this.Invalidate();
        }


        /* The height that fits the header and every kind, two to a row. */
        public int GetPreferredHeight()
        {
            int rows = (SpawnKinds.All.Count + 1) / 2;
            return this.RowHeight * (rows + 1);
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


        private int RowHeight
        {
            get { return (int)Math.Round(20 * this.DeviceDpi / 96f); }
        }


        private Rectangle GetItemBounds(int index)
        {
            int columnWidth = this.ClientSize.Width / 2;
            return new Rectangle((index % 2) * columnWidth, this.RowHeight * (index / 2 + 1), columnWidth, this.RowHeight);
        }






        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics graphics = e.Graphics;
            Color surface = Rendering.GetSurfaceColor(this.Parent ?? this);
            Font font = Typography.GetFont(TextStyle.Caption);

            using (SolidBrush backgroundBrush = new SolidBrush(surface))
            {
                graphics.FillRectangle(backgroundBrush, this.ClientRectangle);
            }

            Rendering.DrawText(graphics, this.header, font, new Rectangle(0, 0, this.ClientSize.Width, this.RowHeight), Theme.Palette.TextSecondary, surface, TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);


            graphics.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            int dot = (int)Math.Round(10 * this.DeviceDpi / 96f);

            for (int i = 0; i < SpawnKinds.All.Count; i++)
            {
                SpawnKind kind = SpawnKinds.All[i];
                bool isVisible = this.visibleKinds.Contains(kind);
                Rectangle item = this.GetItemBounds(i);
                Rectangle dotBounds = new Rectangle(item.Left + 1, item.Top + (item.Height - dot) / 2, dot, dot);

                if (isVisible)
                {
                    using (SolidBrush dotBrush = new SolidBrush(SpawnKinds.GetColor(kind)))
                    {
                        graphics.FillEllipse(dotBrush, dotBounds);
                    }
                }
                else
                {
                    using (Pen dotPen = new Pen(SpawnKinds.GetColor(kind), 1.5f))
                    {
                        graphics.DrawEllipse(dotPen, dotBounds);
                    }
                }

                string name;
                if (this.names.TryGetValue(kind, out name) == false)
                    name = kind.ToString();

                Rectangle textBounds = new Rectangle(dotBounds.Right + dot / 2, item.Top, Math.Max(0, item.Right - dotBounds.Right - dot / 2), item.Height);
                Rendering.DrawText(graphics, name, font, textBounds, isVisible ? Theme.Palette.TextPrimary : Theme.Palette.TextDisabled, surface, TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);
            }
        }


        protected override void OnMouseClick(MouseEventArgs e)
        {
            base.OnMouseClick(e);

            if (e.Button != MouseButtons.Left)
                return;

            for (int i = 0; i < SpawnKinds.All.Count; i++)
            {
                if (this.GetItemBounds(i).Contains(e.Location) == false)
                    continue;

                SpawnKind kind = SpawnKinds.All[i];
                if (this.visibleKinds.Remove(kind) == false)
                    this.visibleKinds.Add(kind);

                this.Invalidate();

                EventHandler handler = this.VisibleKindsChanged;
                if (handler != null)
                    handler(this, EventArgs.Empty);
                return;
            }
        }
    }
}
