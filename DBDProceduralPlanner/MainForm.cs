using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

using CUE4Parse.UE4.Versions;

using LightWinUI3;

using static DBDProceduralPlanner.Localization;






namespace DBDProceduralPlanner
{
    public enum Tool
    {
        Stamp,
        Type,
        Path,
        Density,
        Number,

        /* Clicks select a cell to see its details and choose its tile, nothing is painted. */
        Select,

        /* Paints the whole cell copied with the eyedropper. */
        Cell,

        /* Copies every property of the clicked cell into the Cell tool. */
        Eyedropper
    }






    public sealed partial class MainForm : LightForm
    {
        private const string productName = "DBD Procedural Planner";
        private const int maximumUndoSteps = 200;

        private static readonly ThemeMode[] themeModes = new ThemeMode[] { ThemeMode.Light, ThemeMode.Dark, ThemeMode.Black };
        /* Each list starts with the empty value (P0, D0, T0): templates leave most cells' Path and Density empty, and a tile asks for that too. */
        private static readonly TileType[] brushTypes = new TileType[] { TileType.None, TileType.Blocker, TileType.Any, TileType.Forest, TileType.Building, TileType.Maze, TileType.Landmark, TileType.Signature };
        private static readonly PathType[] brushPaths = new PathType[] { PathType.None, PathType.Straight, PathType.DeadEnd, PathType.Corner, PathType.Crossroads, PathType.TJunction, PathType.OrientationOnly, PathType.Unspecified, PathType.OrientedCrossroads };
        private static readonly Density[] brushDensities = new Density[] { Density.Unspecified, Density.Light, Density.Moderate, Density.Heavy, Density.Empty };

        /* The preset scales of the 2D view, in percent of the standard tile size; any other value between MapView's limits can be typed. */
        private static readonly int[] scalePercents = new int[] { 100, 90, 80, 70, 60, 50, 40, 30, 20, 10 };

        /* Map side lengths where the size warning starts: larger than usual, giant, beyond reasonable, extreme. */
        private const int largeMapSide = 16;
        private const int giantMapSide = 64;
        private const int unreasonableMapSide = 256;
        private const int extremeMapSide = 1024;


        private GameArchive archive = null;
        private bool isOodleReady = false;
        private bool isBuilt = false;
        private bool isWorking = false;
        private bool isUpdatingInterface = false;
        private bool isFillingTree = false;


        /* The map being edited, its file and its history. */
        private TileMap map = null;
        /* The map as it was opened, for telling its own tiles from tiles of other maps in the same realm. */
        private TileMap nativeMap = null;
        private readonly HashSet<string> nativeTiles = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private string projectPath = "";
        private long mapFileSize = 0;
        private bool isModified = false;

        /* The map as it was opened or last exported: back to it by undo, editing or renaming, it no longer counts as changed. */
        private TileMap savedMap = null;
        private readonly List<TileMap> undoStack = new List<TileMap>();
        private readonly List<TileMap> redoStack = new List<TileMap>();
        private TileMap strokeStart = null;

        /* The draft warning, closed for the map of this package until another one is opened; the full text on hover when it's cut short. */
        private string draftClosedPath = null;
        private readonly LightToolTip draftToolTip = new LightToolTip();


        /* What a click on the map paints. */
        private Tool tool = Tool.Stamp;
        private ModifierWatcher modifierWatcher = null;
        private int scalePercent = 100;
        private int stampIndex = 0;
        private string chosenVariantPath = "";
        private TileType brushType = TileType.Forest;
        private PathType brushPath = PathType.Straight;
        private Density brushDensity = Density.Light;
        private int rotation = 0;
        private int realm = 1;
        private int slot = 5;

        /* The whole cell copied by the eyedropper: raw layer values to paint back exactly, and readable values for its hint. */
        private int[] copiedCellPacked = null;
        private bool[] copiedCellPainted = null;
        private TileType copiedCellType = TileType.None;
        private PathType copiedCellPath = PathType.None;
        private int copiedCellRotation = -1;
        private Density copiedCellDensity = Density.Unspecified;
        private int copiedCellNumber = 0;

        private enum SelectionDragMode
        {
            None,
            Rectangle,
            Move
        }

        /* Multi-selection and drag state for the Select tool: rectangle selection or moving the selected cells. */
        private readonly HashSet<int> selectedCells = new HashSet<int>();
        private SelectionDragMode selectionDragMode = SelectionDragMode.None;
        private Point selectionDragStart = Point.Empty;
        private Rectangle selectionDragRectangle = Rectangle.Empty;
        private bool selectionDragMoved = false;
        private bool selectionDragAdditive = false;
        private List<int> selectionMoveStartCells = null;
        private TileMap selectionMoveStartMap = null;
        private int selectionMoveOffsetX = 0;
        private int selectionMoveOffsetY = 0;


        /* The game's tiles, which of them fit the map's cells, and the ones picked for the 3D view. */
        private TileCatalog catalog = null;
        private TileModelReader modelReader = null;
        private TileMatches matches = null;
        private CancellationTokenSource catalogCancellation = null;
        private CancellationTokenSource sceneCancellation = null;
        private readonly System.Windows.Forms.Timer sceneTimer = new System.Windows.Forms.Timer();
        private bool isReadingTiles = false;
        private bool isTileStripShown = false;
        private int tileSeed = 1;


        /*
            * Tiles the user chose in 3D, by the first cell of their group, as package paths. They outlast re-rolls and edits as long as the tile
            * still fits the group starting at that cell. The selected cell is the one whose tiles the list offers.
        */
        private readonly Dictionary<int, string> chosenTiles = new Dictionary<int, string>();
        private int choiceVersion = 0;
        private int matchesVersion = 0;
        private Point selectedCell = new Point(-1, -1);
        private string detailsKey = null;
        private int mapEditVersion = 0;
        private List<TileInfo> listedTiles = null;
        private string listedKey = "";
        private bool isFillingList = false;






        public MainForm() : this("")
        {
        }


        public MainForm(string startupProject)
        {
            this.InitializeComponent();
            this.isBuilt = true;
            this.Icon = LoadIcon();

            this.FillLists();
            this.HookEvents();
            this.compassBox.Checked = Settings.IsCompassShown;
            this.legacyTilesBox.Checked = Settings.IsLegacyTiles;
            this.modifierWatcher = new ModifierWatcher(this.RefreshModifierKeys);
            Application.AddMessageFilter(this.modifierWatcher);
            this.FormClosed += (sender, e) => Application.RemoveMessageFilter(this.modifierWatcher);
            this.ApplyMetrics();
            this.ApplyLanguage();
            this.SelectTool(Tool.Stamp);
            this.SetMap(null, "");
            this.SetBusy(false);
            this.SetStatus(InfoBarSeverity.Informational, T("Ready"));

            if (startupProject.Length > 0 && File.Exists(startupProject))
                this.Shown += (sender, e) => this.ImportProject(startupProject);
        }


        private float ScaleFactor
        {
            get { return this.DeviceDpi / 96f; }
        }


        private int Dip(int value)
        {
            return (int)Math.Round(value * this.ScaleFactor);
        }


        private static Icon LoadIcon()
        {
            using (Stream stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("Icon.ico"))
            {
                return stream == null ? null : new Icon(stream);
            }
        }






        private void FillLists()
        {
            foreach (Language language in Languages)
                this.languageBox.Items.Add(language);

            this.languageBox.SelectedItem = Current;

            /* The theme picked last time, or the Windows setting, white or dark. */
            Theme.Mode = Settings.Theme ?? (Theme.IsSystemDark() ? ThemeMode.Dark : ThemeMode.Light);


            /* Several names share a value, only the first name of every value is listed. */
            List<string> engineNames = Enum.GetValues(typeof(EGame)).Cast<EGame>().Distinct().Select(game => game.ToString()).ToList();
            foreach (string engineName in engineNames)
                this.engineBox.Items.Add(engineName);

            foreach (int percent in scalePercents)
                this.scaleBox.Items.Add(percent + "%");
            this.scaleBox.SelectedIndex = Array.IndexOf(scalePercents, this.scalePercent);

            /* No engine is picked for the user: the one remembered from the last load, or none until they choose. */
            this.engineBox.Text = Settings.EngineVersion;
            this.paksBox.Text = Settings.PaksFolder;
            this.aesBox.Text = Settings.AesKey;
            this.mappingsBox.Text = Settings.MappingsPath;
        }


        private void HookEvents()
        {
            this.themeBox.SelectedIndexChanged += ThemeBox_SelectedIndexChanged;
            this.draftBar.Closed += DraftBar_Closed;
            this.undraftButton.Click += UndraftButton_Click;
            this.languageBox.SelectedIndexChanged += LanguageBox_SelectedIndexChanged;
            this.engineBox.TextChanged += EngineBox_TextChanged;
            this.engineBox.SelectedIndexChanged += EngineBox_TextChanged;
            this.paksBox.TextChanged += PaksBox_TextChanged;
            this.paksBrowseButton.Click += PaksBrowseButton_Click;
            this.mappingsBrowseButton.Click += MappingsBrowseButton_Click;
            this.loadButton.Click += LoadButton_Click;

            this.templateSearchBox.TextChanged += TemplateSearchBox_TextChanged;
            this.templateTree.AfterSelect += TemplateTree_AfterSelect;
            this.newMapButton.Click += NewMapButton_Click;
            this.importButton.Click += ImportButton_Click;
            this.exportButton.Click += ExportButton_Click;

            this.view2DButton.CheckedChanged += ViewButton_CheckedChanged;
            this.viewNumbersButton.CheckedChanged += ViewButton_CheckedChanged;
            this.view3DButton.CheckedChanged += ViewButton_CheckedChanged;
            this.undoButton.Click += UndoButton_Click;
            this.redoButton.Click += RedoButton_Click;
            this.revertButton.Click += RevertButton_Click;

            this.mapView.CellPressed += MapView_CellPressed;
            this.mapView.CellDragged += MapView_CellDragged;
            this.mapView.StrokeEnded += MapView_StrokeEnded;
            this.mapView.CellPicked += MapView_CellPicked;
            this.mapView.HoverChanged += MapView_HoverChanged;
            this.sceneView.HoverChanged += SceneView_HoverChanged;
            this.realTilesBox.CheckedChanged += RealTilesBox_CheckedChanged;
            this.legacyTilesBox.CheckedChanged += LegacyTilesBox_CheckedChanged;
            this.freeCameraBox.CheckedChanged += FreeCameraBox_CheckedChanged;
            this.spawnLegend.VisibleKindsChanged += SpawnLegend_VisibleKindsChanged;
            this.sceneView.CellClicked += SceneView_CellClicked;
            this.sceneView.CellPainted += SceneView_CellPainted;
            this.compassBox.CheckedChanged += CompassBox_CheckedChanged;
            this.autoScaleBox.CheckedChanged += AutoScaleBox_CheckedChanged;
            this.scaleBox.SelectedIndexChanged += ScaleBox_SelectedIndexChanged;
            this.scaleBox.TextChanged += ScaleBox_TextChanged;
            this.scaleBox.TextSubmitted += ScaleBox_TextSubmitted;
            this.matchesList.SelectedIndexChanged += MatchesList_SelectedIndexChanged;
            this.rerollButton.Click += RerollButton_Click;
            this.sceneTimer.Tick += SceneTimer_Tick;

            this.toolStampButton.CheckedChanged += ToolButton_CheckedChanged;
            this.toolTypeButton.CheckedChanged += ToolButton_CheckedChanged;
            this.toolPathButton.CheckedChanged += ToolButton_CheckedChanged;
            this.toolDensityButton.CheckedChanged += ToolButton_CheckedChanged;
            this.toolNumberButton.CheckedChanged += ToolButton_CheckedChanged;
            this.toolSelectButton.CheckedChanged += ToolButton_CheckedChanged;
            this.toolCellButton.CheckedChanged += ToolButton_CheckedChanged;
            this.toolEyedropperButton.CheckedChanged += ToolButton_CheckedChanged;
            this.mapView.CellClicked += MapView_CellClicked;
            this.matchesHint.SizeChanged += MatchesHint_SizeChanged;
            this.brushBox.SelectedIndexChanged += BrushBox_SelectedIndexChanged;
            this.variantBox.SelectedIndexChanged += VariantBox_SelectedIndexChanged;
            this.rotationBox.SelectedIndexChanged += RotationBox_SelectedIndexChanged;
            this.realmBox.SelectedIndexChanged += RealmBox_SelectedIndexChanged;
            this.slotBox.ValueChanged += SlotBox_ValueChanged;

            this.nameBox.TextChanged += NameBox_TextChanged;
            this.nameBox.KeyDown += NameBox_KeyDown;
            this.renameButton.Click += RenameButton_Click;
            this.widthBox.ValueChanged += SizeBox_ValueChanged;
            this.heightBox.ValueChanged += SizeBox_ValueChanged;
            this.resizeButton.Click += ResizeButton_Click;

            this.FormClosing += MainForm_FormClosing;
        }






        /* Sizes in pixels for the current DPI, set again when the window moves to a monitor with another scale. */
        private void ApplyMetrics()
        {
            /* Text boxes and buttons only start at the WinUI 32 pixels, combo boxes keep them by themselves. */
            int fieldHeight = this.Dip(32);

            foreach (Control field in new Control[] { this.paksBox, this.aesBox, this.mappingsBox, this.templateSearchBox, this.nameBox, this.widthBox, this.heightBox, this.slotBox })
                field.Height = fieldHeight;

            foreach (Control button in new Control[] { this.paksBrowseButton, this.mappingsBrowseButton, this.loadButton, this.newMapButton, this.importButton, this.exportButton, this.undoButton, this.redoButton, this.revertButton, this.resizeButton, this.renameButton, this.rerollButton })
                button.Height = fieldHeight;

            this.themeBox.Width = this.Dip(140);
            this.languageBox.Width = this.Dip(200);
            this.scaleBox.Width = this.Dip(96);
            this.variantBox.DropDownWidth = this.Dip(360);
            this.statusBar.Height = this.Dip(48);

            foreach (LightCard card in new LightCard[] { this.gameCard, this.templatesCard, this.toolsCard, this.mapCard })
                card.Padding = new Padding(this.Dip(16), this.Dip(14), this.Dip(16), this.Dip(16));

            this.canvasCard.Padding = new Padding(this.Dip(16), this.Dip(14), this.Dip(16), this.Dip(12));

            this.MinimumSize = new Size(this.Dip(1100), this.Dip(760));
            if (this.IsHandleCreated == false)
                this.Size = new Size(this.Dip(1440), this.Dip(900));
        }


        protected override void OnDpiChanged(DpiChangedEventArgs e)
        {
            base.OnDpiChanged(e);

            if (this.isBuilt == false)
                return;

            this.ApplyMetrics();
            this.ApplyLanguage();
        }


        /* Three columns under the theme and language row: the game and its templates, the map, the tools. */
        protected override void OnLayout(LayoutEventArgs levent)
        {
            base.OnLayout(levent);

            /* LightForm lays the window out before InitializeComponent has created the controls. */
            if (this.isBuilt == false)
                return;


            Rectangle area = this.ClientRectangle;
            int margin = this.Dip(24);
            int gap = this.Dip(12);
            int top = area.Top + this.Dip(16);
            int bottom = area.Bottom - margin;


            /* The window title already names the tool, the top row holds the theme on the left and the language on the right. */
            this.languageBox.Location = new Point(area.Right - margin - this.languageBox.Width, top);
            this.languageLabel.Location = new Point(this.languageBox.Left - this.Dip(8) - this.languageLabel.Width, top + (this.languageBox.Height - this.languageLabel.Height) / 2);
            this.themeLabel.Location = new Point(margin, top + (this.themeBox.Height - this.themeLabel.Height) / 2);
            this.themeBox.Location = new Point(this.themeLabel.Right + this.Dip(8), top);

            /* A draft map's warning fills the room between the theme and the language, its Undraft button at its right. */
            int draftLeft = this.themeBox.Right + this.Dip(24);
            int draftRight = this.languageLabel.Left - this.Dip(24);
            this.undraftButton.Location = new Point(draftRight - this.undraftButton.Width, top + (this.languageBox.Height - this.undraftButton.Height) / 2);
            this.draftBar.SetBounds(draftLeft, top, Math.Max(0, this.undraftButton.Left - this.Dip(8) - draftLeft), this.languageBox.Height);
            top = this.languageBox.Bottom + this.Dip(16);


            int leftWidth = this.Dip(320);
            int rightWidth = this.Dip(300);
            int leftX = margin;
            int rightX = area.Right - margin - rightWidth;
            int centerX = leftX + leftWidth + gap;
            int centerWidth = Math.Max(this.Dip(200), rightX - gap - centerX);


            this.gameCard.SetBounds(leftX, top, leftWidth, this.gameCard.Height);
            this.LayOutGameCard();
            this.templatesCard.SetBounds(leftX, this.gameCard.Bottom + gap, leftWidth, Math.Max(this.Dip(160), bottom - this.gameCard.Bottom - gap));
            this.LayOutTemplatesCard();

            this.toolsCard.SetBounds(rightX, top, rightWidth, this.toolsCard.Height);
            this.LayOutToolsCard();
            this.mapCard.SetBounds(rightX, this.toolsCard.Bottom + gap, rightWidth, this.mapCard.Height);
            this.LayOutMapCard();

            this.statusBar.SetBounds(centerX, bottom - this.statusBar.Height, centerWidth, this.statusBar.Height);
            this.canvasCard.SetBounds(centerX, top, centerWidth, Math.Max(this.Dip(200), this.statusBar.Top - gap - top));
            this.LayOutCanvasCard();
        }


        /* A label over its field, an optional button beside the field and an optional hint under it. Returns the top of the next row. */
        private int PlaceField(Rectangle content, int y, Control label, Control field, Control button, Control hint)
        {
            if (label != null)
            {
                label.Location = new Point(content.Left, y);
                y = label.Bottom + this.Dip(6);
            }

            int buttonSpace = button != null ? button.Width + this.Dip(8) : 0;
            field.SetBounds(content.Left, y, content.Width - buttonSpace, field.Height);
            if (button != null)
                button.Location = new Point(content.Right - button.Width, y);
            y = field.Bottom;

            if (hint != null)
            {
                hint.SetBounds(content.Left, y + this.Dip(4), content.Width, hint.Height);
                y = hint.Bottom;
            }

            return y + this.Dip(12);
        }


        /* The card's height follows what's in it. */
        private void FitCardHeight(LightCard card, int contentBottom)
        {
            int height = contentBottom - this.Dip(12) + card.Padding.Bottom;
            if (card.Height != height)
                card.Height = height;
        }


        private void LayOutGameCard()
        {
            Rectangle content = this.gameCard.DisplayRectangle;
            int y = content.Top;

            y = this.PlaceField(content, y, this.paksLabel, this.paksBox, this.paksBrowseButton, null);
            y = this.PlaceField(content, y, this.engineLabel, this.engineBox, null, null);
            y = this.PlaceField(content, y, this.aesLabel, this.aesBox, null, this.aesHint);
            y = this.PlaceField(content, y, this.mappingsLabel, this.mappingsBox, this.mappingsBrowseButton, this.mappingsHint);

            this.loadButton.Location = new Point(content.Left, y);
            this.FitCardHeight(this.gameCard, this.loadButton.Bottom + this.Dip(12));
        }


        private void LayOutTemplatesCard()
        {
            Rectangle content = this.templatesCard.DisplayRectangle;
            int gap = this.Dip(8);

            this.templateSearchBox.SetBounds(content.Left, content.Top, content.Width, this.templateSearchBox.Height);

            int buttonWidth = (content.Width - gap * 2) / 3;
            int buttonTop = content.Bottom - this.newMapButton.Height;
            this.newMapButton.SetBounds(content.Left, buttonTop, buttonWidth, this.newMapButton.Height);
            this.importButton.SetBounds(content.Left + buttonWidth + gap, buttonTop, buttonWidth, this.importButton.Height);
            this.exportButton.SetBounds(content.Right - buttonWidth, buttonTop, buttonWidth, this.exportButton.Height);

            int treeTop = this.templateSearchBox.Bottom + gap;
            this.templateTree.SetBounds(content.Left, treeTop, content.Width, Math.Max(0, buttonTop - gap - treeTop));
        }


        private void LayOutToolsCard()
        {
            Rectangle content = this.toolsCard.DisplayRectangle;
            int y = content.Top;

            /* Tools two per row. */
            LightRadioButton[] toolButtons = this.GetToolButtons();
            int columnWidth = content.Width / 2;
            int rowHeight = this.toolStampButton.Height + this.Dip(4);
            for (int i = 0; i < toolButtons.Length; i++)
                toolButtons[i].Location = new Point(content.Left + (i % 2) * columnWidth, y + (i / 2) * rowHeight);

            y = toolButtons[toolButtons.Length - 1].Bottom + this.Dip(16);

            /* Only the rows of the current tool, the same ones UpdateToolPanel shows. */
            bool isStamp = this.tool == Tool.Stamp;
            bool isNumber = this.tool == Tool.Number;
            bool isCell = this.tool == Tool.Cell || this.tool == Tool.Eyedropper;
            bool hasBrush = isNumber == false && this.tool != Tool.Select && isCell == false;

            if (hasBrush)
                y = this.PlaceField(content, y, this.brushLabel, this.brushBox, null, isStamp ? this.brushHint : null);
            if (isCell)
            {
                this.brushHint.SetBounds(content.Left, y, content.Width, this.brushHint.Height);
                y = this.brushHint.Bottom + this.Dip(12);
            }
            if (this.variantBox.Visible)
                y = this.PlaceField(content, y, this.variantLabel, this.variantBox, null, null);
            if (this.tool == Tool.Select)
            {
                this.selectHint.SetBounds(content.Left, y, content.Width, this.selectHint.Height);
                y = this.selectHint.Bottom + this.Dip(12);
            }
            if (this.IsRotationShown())
                y = this.PlaceField(content, y, this.rotationLabel, this.rotationBox, null, this.HasRotationNote() ? this.rotationHint : null);
            if (isStamp || isNumber)
                y = this.PlaceField(content, y, this.realmLabel, this.realmBox, null, this.realmHint);
            if (isNumber)
                y = this.PlaceField(content, y, this.slotLabel, this.slotBox, null, this.slotHint);

            this.FitCardHeight(this.toolsCard, y);
        }


        private void LayOutMapCard()
        {
            Rectangle content = this.mapCard.DisplayRectangle;
            int y = this.PlaceField(content, content.Top, this.nameLabel, this.nameBox, this.renameButton, null);

            int halfWidth = (content.Width - this.Dip(12)) / 2;
            this.widthLabel.Location = new Point(content.Left, y);
            this.heightLabel.Location = new Point(content.Left + halfWidth + this.Dip(12), y);
            y = Math.Max(this.widthLabel.Bottom, this.heightLabel.Bottom) + this.Dip(6);
            this.widthBox.SetBounds(content.Left, y, halfWidth, this.widthBox.Height);
            this.heightBox.SetBounds(content.Right - halfWidth, y, halfWidth, this.heightBox.Height);
            y = this.widthBox.Bottom + this.Dip(12);

            this.resizeButton.Location = new Point(content.Left, y);
            y = this.resizeButton.Bottom + this.Dip(8);
            if (this.mapSizeHint.Visible)
            {
                this.mapSizeHint.SetBounds(content.Left, y, content.Width, this.mapSizeHint.Height);
                y = this.mapSizeHint.Bottom + this.Dip(2);
            }
            if (this.mapFileSizeHint.Visible)
            {
                this.mapFileSizeHint.SetBounds(content.Left, y, content.Width, this.mapFileSizeHint.Height);
                y = this.mapFileSizeHint.Bottom + this.Dip(2);
            }
            this.mapRealmHint.SetBounds(content.Left, y, content.Width, this.mapRealmHint.Height);
            y = this.mapRealmHint.Bottom;
            if (this.mapSizeWarning.Visible)
            {
                this.mapSizeWarning.SetBounds(content.Left, y + this.Dip(4), content.Width, this.mapSizeWarning.Height);
                y = this.mapSizeWarning.Bottom;
            }

            this.FitCardHeight(this.mapCard, y + this.Dip(12));
        }


        /* The view switch and the history buttons, the map, then what's under the mouse. */
        private void LayOutCanvasCard()
        {
            Rectangle content = this.canvasCard.DisplayRectangle;
            int rowHeight = this.undoButton.Height;

            int x = content.Left;
            foreach (LightRadioButton viewButton in new LightRadioButton[] { this.view2DButton, this.viewNumbersButton, this.view3DButton })
            {
                viewButton.Location = new Point(x, content.Top + (rowHeight - viewButton.Height) / 2);
                x = viewButton.Right + this.Dip(16);
            }

            int right = content.Right;
            foreach (LightButton button in new LightButton[] { this.revertButton, this.redoButton, this.undoButton })
            {
                button.Location = new Point(right - button.Width, content.Top);
                right = button.Left - this.Dip(8);
            }

            /*
                * The switches sit after the views, set apart from them a little: the game's tiles and the camera only belong to 3D, the clock to both,
                * auto scale and its scale box to 2D. When they don't fit before the history buttons in this language, they get a row of their own under the views.
            */
            List<Control> switches = new List<Control>();
            foreach (Control box in new Control[] { this.realTilesBox, this.legacyTilesBox, this.freeCameraBox, this.compassBox, this.autoScaleBox, this.scaleBox })
            {
                if (box.Visible)
                    switches.Add(box);
            }

            int switchesWidth = switches.Sum(box => box.Width) + this.Dip(16) * Math.Max(0, switches.Count - 1);
            bool isSwitchRow = x + this.Dip(16) + switchesWidth > right;
            int switchX = isSwitchRow ? content.Left : x + this.Dip(16);
            int switchTop = isSwitchRow ? content.Top + rowHeight + this.Dip(8) : content.Top;
            foreach (Control box in switches)
            {
                box.Location = new Point(switchX, switchTop + (rowHeight - box.Height) / 2);
                switchX = box.Right + this.Dip(16);
            }

            if (isSwitchRow)
                rowHeight = rowHeight * 2 + this.Dip(8);


            /* Two lines for the hints when the longest of them doesn't fit on one in this language, so the map doesn't jump while hovering. */
            int footerHeight = this.Dip(24);
            foreach (string hint in new string[] { "HintMap", "HintScene", "HintSceneFree" })
            {
                if (TextRenderer.MeasureText(T(hint), this.hoverLabel.Font).Width > content.Width)
                    footerHeight = this.Dip(40);
            }

            int viewTop = content.Top + rowHeight + this.Dip(12);
            int viewHeight = Math.Max(0, content.Height - rowHeight - this.Dip(12) - footerHeight - this.Dip(8));

            /* The game's tiles get a strip on the right once the archives have tiles to show. */
            int stripWidth = this.isTileStripShown ? Math.Min(this.Dip(260), content.Width / 3) : 0;
            int viewWidth = stripWidth > 0 ? content.Width - stripWidth - this.Dip(16) : content.Width;

            Rectangle view = new Rectangle(content.Left, viewTop, Math.Max(0, viewWidth), viewHeight);
            this.mapView.Bounds = view;
            this.sceneView.Bounds = view;
            this.hoverLabel.SetBounds(content.Left, content.Bottom - footerHeight, content.Width, footerHeight);

            if (stripWidth > 0)
            {
                /* Top down: the game's tiles (label, hint, list); bottom up: the 3D controls, then the selected cell's details over them. */
                int stripLeft = content.Right - stripWidth;
                this.matchesLabel.Location = new Point(stripLeft, viewTop);
                this.matchesHint.SetBounds(stripLeft, this.matchesLabel.Bottom + this.Dip(6), stripWidth, this.matchesHint.Height);

                int bottom = viewTop + viewHeight;
                this.rerollButton.Location = new Point(stripLeft, bottom - this.rerollButton.Height);
                int controlsTop = this.rerollButton.Visible ? this.rerollButton.Top : bottom + this.Dip(12);

                this.spawnLegend.Width = stripWidth;
                this.spawnLegend.Height = this.spawnLegend.GetPreferredHeight();
                this.spawnLegend.Location = new Point(stripLeft, controlsTop - this.Dip(12) - this.spawnLegend.Height);

                int detailsBottom = this.spawnLegend.Visible ? this.spawnLegend.Top - this.Dip(12) : controlsTop - this.Dip(12);
                int listTop = this.matchesList.Visible ? this.matchesHint.Bottom + this.Dip(8) : viewTop;
                int listBottom = detailsBottom;

                if (this.detailsBox.Visible)
                {
                    /* Without the game's tiles the details take the whole strip, with them about two fifths of it. */
                    int available = detailsBottom - listTop;
                    int detailsHeight = this.matchesList.Visible ? Math.Max(this.Dip(96), Math.Min(this.Dip(260), available * 2 / 5)) : available - this.detailsLabel.Height - this.Dip(6);
                    this.detailsBox.SetBounds(stripLeft, detailsBottom - detailsHeight, stripWidth, Math.Max(0, detailsHeight));
                    this.detailsLabel.Location = new Point(stripLeft, this.detailsBox.Top - this.Dip(6) - this.detailsLabel.Height);
                    listBottom = this.detailsLabel.Top - this.Dip(4);
                }

                this.matchesList.SetBounds(stripLeft, listTop, stripWidth, Math.Max(0, listBottom - this.Dip(8) - listTop));
            }
        }






        private const int EM_SETCUEBANNER = 0x1501;

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern IntPtr SendMessage(IntPtr window, int message, IntPtr wParam, string lParam);


        /* LightComboBox hands its hint to the text field only when that is created: a language picked later is sent here. */
        private void RefreshPlaceholder(LightComboBox comboBox)
        {
            foreach (TextBox textBox in comboBox.Controls.OfType<TextBox>())
            {
                if (textBox.IsHandleCreated)
                    SendMessage(textBox.Handle, EM_SETCUEBANNER, new IntPtr(1), comboBox.PlaceholderText);
            }

            comboBox.Invalidate(true);
        }


        private void ApplyLanguage()
        {
            bool isRightToLeft = Current.IsRightToLeft;
            this.RightToLeft = isRightToLeft ? RightToLeft.Yes : RightToLeft.No;
            this.RightToLeftLayout = isRightToLeft;

            LightMessageBox.OkText = T("OK");
            LightMessageBox.YesText = T("Yes");
            LightMessageBox.NoText = T("No");
            LightMessageBox.CancelText = T("Cancel");


            this.isUpdatingInterface = true;

            this.languageLabel.Text = T("Language");
            this.themeLabel.Text = T("Theme");
            this.draftBar.Title = T("DraftTitle");
            this.draftBar.Message = T("DraftMessage");
            this.draftToolTip.SetToolTip(this.draftBar, T("DraftMessage"));
            this.undraftButton.Text = T("Undraft");
            this.draftToolTip.SetToolTip(this.undraftButton, T("UndraftTip"));
            this.draftToolTip.SetToolTip(this.legacyTilesBox, T("LegacyTilesTip"));
            this.themeBox.Items.Clear();
            this.themeBox.Items.Add(T("ThemeLight"));
            this.themeBox.Items.Add(T("ThemeDark"));
            this.themeBox.Items.Add(T("ThemeBlack"));
            this.themeBox.SelectedIndex = Array.IndexOf(themeModes, Theme.Mode);

            this.gameCard.Header = T("Game");
            this.paksLabel.Text = T("PaksFolder");
            this.engineLabel.Text = T("EngineVersion");
            this.engineBox.PlaceholderText = T("EnginePlaceholder");
            this.RefreshPlaceholder(this.engineBox);
            this.aesLabel.Text = T("AesKey");
            this.aesHint.Text = T("AesHint");
            this.mappingsLabel.Text = T("Mappings");
            this.loadButton.Text = T("Load");
            this.paksBrowseButton.Text = T("Browse");
            this.mappingsBrowseButton.Text = T("Browse");

            this.templatesCard.Header = T("Templates");
            this.templateSearchBox.PlaceholderText = T("SearchTemplates");
            this.newMapButton.Text = T("NewMap");
            this.importButton.Text = T("Import");
            this.exportButton.Text = T("Export");

            this.view2DButton.Text = T("View2D");
            this.viewNumbersButton.Text = T("ViewNumbers");
            this.view3DButton.Text = T("View3D");
            this.undoButton.Text = T("Undo");
            this.redoButton.Text = T("Redo");
            this.revertButton.Text = T("Revert");
            this.matchesLabel.Text = T("GameTiles");
            this.realTilesBox.Text = T("RealTiles");
            this.legacyTilesBox.Text = T("LegacyTiles");
            this.freeCameraBox.Text = T("FreeCamera");
            this.compassBox.Text = T("Compass");
            this.autoScaleBox.Text = T("AutoScale");
            this.scaleBox.Text = this.scalePercent + "%";
            List<CompassMark> marks = Compass.GetMarks(T("CompassNorth"), T("CompassEast"), T("CompassSouth"), T("CompassWest"));
            this.mapView.CompassMarks = marks;
            this.sceneView.CompassMarks = marks;
            this.rerollButton.Text = T("Reroll");
            this.spawnLegend.Header = T("SpawnPoints");
            foreach (SpawnKind kind in SpawnKinds.All)
                this.spawnLegend.SetName(kind, T("Spawn" + kind));
            this.mapView.EmptyText = T("NoMapText");
            this.sceneView.EmptyText = T("NoMapText");
            this.sceneView.UnavailableText = T("SceneUnavailable");

            this.toolsCard.Header = T("Tools");
            this.toolStampButton.Text = T("ToolStamps");
            this.toolTypeButton.Text = T("ToolType");
            this.toolPathButton.Text = T("ToolPath");
            this.toolDensityButton.Text = T("ToolDensity");
            this.toolNumberButton.Text = T("ToolNumber");
            this.toolSelectButton.Text = T("ToolSelect");
            this.toolCellButton.Text = T("ToolCell");
            this.toolEyedropperButton.Text = T("ToolEyedropper");
            this.selectHint.Text = T("SelectHint");
            this.detailsLabel.Text = T("Details");
            this.detailsKey = null;
            this.brushLabel.Text = T("Brush");
            this.variantLabel.Text = T("TileVariant");
            this.rotationLabel.Text = T("Rotation");
            this.realmLabel.Text = T("Realm");
            this.slotLabel.Text = T("Slot");

            this.rotationBox.Items.Clear();
            for (int angle = 0; angle < 360; angle += 90)
                this.rotationBox.Items.Add(angle + "°");
            this.rotationBox.SelectedIndex = this.rotation / 90;

            this.realmBox.Items.Clear();
            for (int number = 1; number <= TileMap.MaximumRealm; number++)
                this.realmBox.Items.Add(number + " · " + GetRealmName(number));
            this.realmBox.SelectedIndex = this.realm - 1;

            this.mapCard.Header = T("MapSize");
            this.nameLabel.Text = T("MapName");
            this.widthLabel.Text = T("Width");
            this.heightLabel.Text = T("Height");
            this.resizeButton.Text = T("Resize");
            this.renameButton.Text = T("Rename");

            this.isUpdatingInterface = false;


            /* Buttons fit their text, never narrower than the WinUI minimum. */
            foreach (LightButton browseButton in new LightButton[] { this.paksBrowseButton, this.mappingsBrowseButton })
                FitWidth(browseButton, this.Dip(96));

            foreach (LightButton button in new LightButton[] { this.loadButton, this.resizeButton, this.renameButton, this.undoButton, this.redoButton, this.revertButton, this.rerollButton, this.undraftButton })
                FitWidth(button, this.Dip(88));

            FitWidth(this.realTilesBox, 0);
            FitWidth(this.legacyTilesBox, 0);
            FitWidth(this.freeCameraBox, 0);
            FitWidth(this.compassBox, 0);
            FitWidth(this.autoScaleBox, 0);

            foreach (LightRadioButton radioButton in new LightRadioButton[] { this.view2DButton, this.viewNumbersButton, this.view3DButton, this.toolCellButton, this.toolEyedropperButton })
                FitWidth(radioButton, 0);


            this.UpdateMappingsHint();
            this.UpdateToolPanel();
            this.UpdateMapInterface();
            this.UpdateHoverText();
            this.listedKey = "";
            this.UpdateTilePanel();
            this.UpdateScaleControls();
            this.PerformLayout();
        }


        /* Light controls report their preferred size but don't resize themselves, these fit them after a text change. */
        private static void FitWidth(Control control, int minimumWidth)
        {
            control.Width = Math.Max(minimumWidth, control.GetPreferredSize(Size.Empty).Width);
        }


        private static string GetRealmName(int number)
        {
            Realm realm = Realms.Find(number);
            if (realm == null)
                return T("RealmNumbered", number);

            return realm.Codename == realm.Name ? realm.Name : realm.Codename + " · " + realm.Name;
        }


        private void LanguageBox_SelectedIndexChanged(object sender, EventArgs e)
        {
            Language language = this.languageBox.SelectedItem as Language;
            if (language == null || language == Current)
                return;

            Current = language;
            Settings.SetLanguage(language.Code);
            this.ApplyLanguage();
        }


        /* The list is filled again on every language change, only a different theme counts as a choice. */
        private void ThemeBox_SelectedIndexChanged(object sender, EventArgs e)
        {
            if (this.isUpdatingInterface || this.themeBox.SelectedIndex < 0 || themeModes[this.themeBox.SelectedIndex] == Theme.Mode)
                return;

            Theme.Mode = themeModes[this.themeBox.SelectedIndex];
            Settings.SetTheme(Theme.Mode);
        }






        private bool TryGetEngine(out EGame game)
        {
            return Enum.TryParse(this.engineBox.Text.Trim(), true, out game) && Enum.IsDefined(typeof(EGame), game);
        }


        private static bool IsUnrealEngine5(EGame game)
        {
            return game >= EGame.GAME_UE5_0;
        }


        private void EngineBox_TextChanged(object sender, EventArgs e)
        {
            this.UpdateMappingsHint();
            this.UpdateLoadButton();
        }


        private void PaksBox_TextChanged(object sender, EventArgs e)
        {
            this.UpdateLoadButton();
        }


        private void UpdateLoadButton()
        {
            EGame game;
            this.loadButton.Enabled = this.isWorking == false && Directory.Exists(this.paksBox.Text.Trim()) && this.TryGetEngine(out game);
        }


        private void UpdateMappingsHint()
        {
            EGame game;
            bool hasEngine = this.TryGetEngine(out game);
            bool isUnrealEngine5 = hasEngine && IsUnrealEngine5(game);

            this.mappingsHint.Text = T(hasEngine == false ? "MappingsPickEngine" : (isUnrealEngine5 ? "MappingsRequired" : "MappingsNotNeeded"));
            this.mappingsHint.IsHighlighted = isUnrealEngine5;
        }


        private void PaksBrowseButton_Click(object sender, EventArgs e)
        {
            using (FolderBrowserDialog dialog = new FolderBrowserDialog())
            {
                dialog.Description = T("SelectPaksFolder");
                dialog.UseDescriptionForTitle = true;

                if (Directory.Exists(this.paksBox.Text))
                    dialog.InitialDirectory = this.paksBox.Text;

                if (dialog.ShowDialog(this) == DialogResult.OK)
                    this.paksBox.Text = dialog.SelectedPath;
            }
        }


        private void MappingsBrowseButton_Click(object sender, EventArgs e)
        {
            using (OpenFileDialog dialog = new OpenFileDialog())
            {
                dialog.Filter = $"{T("MappingsFilter")} (*.usmap)|*.usmap|*.*|*.*";

                if (File.Exists(this.mappingsBox.Text))
                    dialog.InitialDirectory = Path.GetDirectoryName(this.mappingsBox.Text);

                if (dialog.ShowDialog(this) == DialogResult.OK)
                    this.mappingsBox.Text = dialog.FileName;
            }
        }


        private async void LoadButton_Click(object sender, EventArgs e)
        {
            await this.LoadArchivesAsync();
        }


        private async Task LoadArchivesAsync()
        {
            string paksDirectory = this.paksBox.Text.Trim();
            if (Directory.Exists(paksDirectory) == false)
            {
                this.ShowError(T("ErrorPaksFolder"));
                return;
            }

            EGame game;
            if (this.TryGetEngine(out game) == false)
            {
                this.ShowError(T("Error", this.engineBox.Text));
                return;
            }


            string mappingsPath = this.mappingsBox.Text.Trim();
            string aesKey = this.aesBox.Text.Trim();

            /* Unreal Engine 5 builds use unversioned properties, their assets can't be read without mappings. */
            if (IsUnrealEngine5(game) && File.Exists(mappingsPath) == false)
            {
                this.ShowError(T("ErrorNoMappings"));
                return;
            }


            this.SetBusy(true);

            try
            {
                if (this.isOodleReady == false)
                    this.isOodleReady = await Oodle.EnsureInitializedAsync(this.Log);

                this.SetStatus(InfoBarSeverity.Informational, T("Loading"));

                if (this.archive != null)
                    this.archive.Dispose();

                this.archive = null;
                this.ResetTiles();
                this.FillTemplateTree();


                GameArchive newArchive = await Task.Run(() => GameArchive.Open(paksDirectory, game, aesKey, mappingsPath, this.Log));
                if (newArchive.FileCount == 0)
                {
                    newArchive.Dispose();
                    this.SetStatus(InfoBarSeverity.Warning, T("NothingLoaded"));
                    return;
                }


                this.archive = newArchive;
                Settings.SetArchive(paksDirectory, this.engineBox.Text.Trim(), aesKey, mappingsPath);
                this.FillTemplateTree();

                if (newArchive.Templates.Count == 0)
                    this.SetStatus(InfoBarSeverity.Warning, T("NoTemplates", newArchive.FileCount));
                else
                    this.SetStatus(InfoBarSeverity.Success, T("Loaded", newArchive.FileCount, newArchive.Templates.Count));
            }
            catch (Exception ex)
            {
                this.SetStatus(InfoBarSeverity.Error, T("Error", ex.Message));
            }
            finally
            {
                this.SetBusy(false);
                this.UpdateMapInterface();
            }

            /* The tiles are read after the templates are listed: a template can be opened in the meantime. */
            if (this.archive != null)
                await this.ReadTilesAsync(this.archive);
        }






        /* Templates by folder, e.g. "01-Industrial · The MacMillan Estate", narrowed down by the search text. */
        private void FillTemplateTree()
        {
            this.isFillingTree = true;
            this.templateTree.BeginUpdate();
            this.templateTree.Nodes.Clear();

            if (this.archive != null)
            {
                string search = this.templateSearchBox.Text.Trim();

                foreach (IGrouping<string, TemplateInfo> folder in this.archive.Templates.GroupBy(template => template.Folder))
                {
                    string folderText = GetFolderText(folder.Key);
                    bool isFolderMatch = search.Length == 0 || folderText.IndexOf(search, StringComparison.OrdinalIgnoreCase) >= 0;

                    List<TemplateInfo> templates = folder.Where(template => isFolderMatch || template.Name.IndexOf(search, StringComparison.OrdinalIgnoreCase) >= 0).ToList();
                    if (templates.Count == 0)
                        continue;

                    TreeNode folderNode = this.templateTree.Nodes.Add(folderText);
                    foreach (TemplateInfo template in templates)
                    {
                        TreeNode templateNode = folderNode.Nodes.Add(GetTemplateText(template));
                        templateNode.Tag = template;
                        templateNode.ToolTipText = template.Source.Length > 0 ? template.Path + Environment.NewLine + template.Source : template.Path;

                        if (this.map != null && template.IsSame(this.map.TemplatePath, this.map.TemplateSource))
                            this.templateTree.SelectedNode = templateNode;
                    }

                    if (search.Length > 0)
                        folderNode.Expand();
                }
            }

            this.templateTree.EndUpdate();
            this.isFillingTree = false;
        }


        /* A map several archives have (one a mod) shows each archive; the copies the game doesn't load are marked. */
        private static string GetTemplateText(TemplateInfo template)
        {
            if (template.Source.Length == 0)
                return template.Name;

            string text = template.Name + " · " + template.Source;
            return template.IsOverridden ? text + " · " + T("TemplateOverridden") : text;
        }


        private static string GetFolderText(string folder)
        {
            if (folder.Length == 0)
                return T("TemplatesOther");

            Realm realm = Realms.Find(Realms.FindByFolder(folder));
            return realm == null ? folder : folder + " · " + realm.Name;
        }


        private void TemplateSearchBox_TextChanged(object sender, EventArgs e)
        {
            this.FillTemplateTree();
        }


        private async void TemplateTree_AfterSelect(object sender, TreeViewEventArgs e)
        {
            TemplateInfo template = e.Node == null ? null : e.Node.Tag as TemplateInfo;
            if (this.isFillingTree || template == null || this.archive == null)
                return;

            if (this.map != null && template.IsSame(this.map.TemplatePath, this.map.TemplateSource) && this.isModified == false)
                return;

            await this.OpenTemplateAsync(template);
        }


        private async Task OpenTemplateAsync(TemplateInfo template)
        {
            if (this.ConfirmDiscard() == false)
                return;

            GameArchive activeArchive = this.archive;
            this.SetBusy(true);
            this.SetStatus(InfoBarSeverity.Informational, T("ReadingTemplate", template.Name));

            try
            {
                TileMap loadedMap = await Task.Run(() => activeArchive.ReadTemplate(template));
                this.SetMap(loadedMap, "");

                int mapRealm = loadedMap.GetMapRealm();
                if (mapRealm <= 0)
                    mapRealm = template.Realm > 0 ? template.Realm : Realms.FindByMapName(loadedMap.Name);
                if (mapRealm > 0)
                    this.SelectRealm(mapRealm);

                this.SetStatus(InfoBarSeverity.Success, T("TemplateOpened", template.Name, loadedMap.Width, loadedMap.Height));
            }
            catch (TemplateException ex)
            {
                this.SetStatus(InfoBarSeverity.Error, ex.Message);
                this.ShowError(T("OpenFailed", template.Name) + Environment.NewLine + ex.Message);
            }
            catch (Exception ex)
            {
                this.SetStatus(InfoBarSeverity.Error, T("Error", ex.Message));
            }
            finally
            {
                this.SetBusy(false);
            }
        }


        /* Back to the template as the game has it, undoable. */
        private async void RevertButton_Click(object sender, EventArgs e)
        {
            TemplateInfo template = this.FindTemplate();
            if (this.map == null || template == null)
                return;

            TileMap before = this.map.Clone();
            GameArchive activeArchive = this.archive;

            try
            {
                TileMap original = await Task.Run(() => activeArchive.ReadTemplate(template));
                original.Name = this.map.Name;

                if (original.HasSameCells(this.map))
                    return;

                this.PushUndo(before);
                this.map = original;
                this.nativeMap = original.Clone();
                this.nativeTiles.Clear();
                this.UpdateNativeTiles();
                this.mapFileSize = this.GetTemplateFileSize();
                this.OnMapEdited(true);
                this.SetStatus(InfoBarSeverity.Success, T("Reverted", template.Name));
            }
            catch (Exception ex)
            {
                this.SetStatus(InfoBarSeverity.Error, ex.Message);
            }
        }


        /* The template the map came from, when the loaded archives have it. */
        private TemplateInfo FindTemplate()
        {
            if (this.archive == null || this.map == null || this.map.TemplatePath.Length == 0)
                return null;

            /* The copy the map was read from; a project from before copies were told apart (or whose archive is gone) takes the one the game loads. */
            return this.archive.Templates.FirstOrDefault(template => template.IsSame(this.map.TemplatePath, this.map.TemplateSource))
                ?? this.archive.Templates.FirstOrDefault(template => template.IsOverridden == false && string.Equals(template.Path, this.map.TemplatePath, StringComparison.OrdinalIgnoreCase));
        }






        private void NewMapButton_Click(object sender, EventArgs e)
        {
            if (this.ConfirmDiscard() == false)
                return;

            this.SetMap(new TileMap("NewMap", 8, 8), "");
            this.SetStatus(InfoBarSeverity.Success, T("MapCreated"));
        }


        private void ImportButton_Click(object sender, EventArgs e)
        {
            using (OpenFileDialog dialog = new OpenFileDialog())
            {
                dialog.Filter = $"{T("ProjectFilter")} (*{ProjectFile.Extension})|*{ProjectFile.Extension}|*.*|*.*";

                if (this.projectPath.Length > 0)
                    dialog.InitialDirectory = Path.GetDirectoryName(this.projectPath);

                if (dialog.ShowDialog(this) == DialogResult.OK)
                    this.ImportProject(dialog.FileName);
            }
        }


        private void ImportProject(string path)
        {
            if (this.ConfirmDiscard() == false)
                return;

            try
            {
                TileMap importedMap = ProjectFile.Load(path);
                this.SetMap(importedMap, path);

                int mapRealm = importedMap.GetMapRealm();
                if (mapRealm <= 0)
                    mapRealm = Realms.FindByMapName(importedMap.Name);
                if (mapRealm > 0)
                    this.SelectRealm(mapRealm);

                this.FillTemplateTree();
                this.SetStatus(InfoBarSeverity.Success, T("ProjectImported", Path.GetFileName(path)));
            }
            catch (TemplateException ex)
            {
                this.ShowError(T("ImportFailed") + Environment.NewLine + ex.Message);
            }
            catch (Exception ex)
            {
                this.ShowError(T("ImportFailed") + Environment.NewLine + ex.Message);
            }
        }


        private void ExportButton_Click(object sender, EventArgs e)
        {
            this.ExportProject(true);
        }


        /*
            * Asks where to save, the last project file is offered. False when cancelled or the file couldn't be written.
            * The second file type writes the game's own package of the map instead (.uasset and .uexp), for a mod. It isn't offered when saving
            * before the map is closed: a package can't be opened in the planner again, so it wouldn't keep the changes for later.
        */
        private bool ExportProject(bool allowPackage)
        {
            if (this.map == null)
                return false;

            this.CommitPendingRename();

            using (SaveFileDialog dialog = new SaveFileDialog())
            {
                dialog.Filter = $"{T("ProjectFilter")} (*{ProjectFile.Extension})|*{ProjectFile.Extension}";
                if (allowPackage)
                    dialog.Filter += $"|{T("PackageFilter")} (*.uasset)|*.uasset";
                dialog.DefaultExt = ProjectFile.Extension.TrimStart('.');
                dialog.FileName = this.projectPath.Length > 0 ? Path.GetFileName(this.projectPath) : this.map.Name + ProjectFile.Extension;

                if (this.projectPath.Length > 0)
                    dialog.InitialDirectory = Path.GetDirectoryName(this.projectPath);

                if (dialog.ShowDialog(this) != DialogResult.OK)
                    return false;

                if (allowPackage && (dialog.FilterIndex == 2 || dialog.FileName.EndsWith(".uasset", StringComparison.OrdinalIgnoreCase)))
                    return this.ExportPackage(Path.ChangeExtension(dialog.FileName, ".uasset"));

                /* Saving before closing: a name typed with .uasset still becomes a project. */
                if (allowPackage == false && dialog.FileName.EndsWith(ProjectFile.Extension, StringComparison.OrdinalIgnoreCase) == false)
                    dialog.FileName = Path.ChangeExtension(dialog.FileName, ProjectFile.Extension);


                try
                {
                    ProjectFile.Save(this.map, dialog.FileName);
                }
                catch (Exception ex)
                {
                    this.ShowError(T("ExportFailed") + Environment.NewLine + ex.Message);
                    return false;
                }

                this.projectPath = dialog.FileName;
                this.MarkSaved();
                this.UpdateMapInterface();
                this.SetStatus(InfoBarSeverity.Success, T("ProjectExported", Path.GetFileName(dialog.FileName)));
                return true;
            }
        }


        /*
            * The map into the game's package of it: the one in the archives when they keep it as a .uasset and .uexp,
            * otherwise one picked on disk (an IoStore game's package converted to .uasset / .uexp, for one).
            * Like a project, it counts as saving the changes: closing the map afterwards doesn't ask again.
            * The package is written under the map's current name (the chosen file name); PackageExport renames the map object to match.
        */
        private bool ExportPackage(string path)
        {
            EGame game;
            if (this.TryGetEngine(out game) == false)
            {
                this.ShowError(T("PackageNeedsEngine"));
                return false;
            }


            byte[] uasset = null;
            byte[] uexp = null;
            TemplateInfo template = this.FindTemplate();
            bool hasGamePackage = template != null && this.archive.TryGetPackageFiles(template, out uasset, out uexp) && PackageExport.IsClassicPackage(uasset);
            if (hasGamePackage == false)
            {
                using (OpenFileDialog baseDialog = new OpenFileDialog())
                {
                    baseDialog.Title = T("PackagePickBase", this.map.Name);
                    baseDialog.Filter = $"{T("PackageFilter")} (*.uasset)|*.uasset";
                    if (baseDialog.ShowDialog(this) != DialogResult.OK)
                        return false;

                    try
                    {
                        uasset = File.ReadAllBytes(baseDialog.FileName);
                        string uexpPath = Path.ChangeExtension(baseDialog.FileName, ".uexp");
                        uexp = File.Exists(uexpPath) ? File.ReadAllBytes(uexpPath) : null;
                    }
                    catch (Exception ex)
                    {
                        this.ShowError(T("ExportFailed") + Environment.NewLine + ex.Message);
                        return false;
                    }
                }
            }


            Cursor previousCursor = this.Cursor;
            this.Cursor = Cursors.WaitCursor;
            try
            {
                Func<int, string> findTileSet = this.archive == null ? null : new Func<int, string>(this.archive.FindLayerTileSet);
                PackageExport.Write(this.map, uasset, uexp, game, this.mappingsBox.Text.Trim(), findTileSet, path);
            }
            catch (Exception ex)
            {
                this.ShowError(T("ExportPackageFailed") + Environment.NewLine + ex.Message);
                return false;
            }
            finally
            {
                this.Cursor = previousCursor;
            }

            this.mapFileSize = new FileInfo(path).Length;
            if (uexp != null && uexp.Length > 0)
            {
                string uexpPath = Path.ChangeExtension(path, ".uexp");
                if (File.Exists(uexpPath))
                    this.mapFileSize += new FileInfo(uexpPath).Length;
            }

            this.MarkSaved();
            this.UpdateMapInterface();
            this.SetStatus(InfoBarSeverity.Success, T("PackageExported", Path.GetFileName(path), Path.GetFileName(Path.ChangeExtension(path, ".uexp"))));
            return true;
        }






        /* Anything that replaces the map asks first while it has changes that weren't exported, as a project or a package. */
        private bool ConfirmDiscard()
        {
            if (this.map == null)
                return true;

            this.CommitPendingRename();

            if (this.isModified == false)
                return true;

            DialogResult answer = LightMessageBox.Show(this, T("DiscardMessage", this.map.Name), T("DiscardTitle"), MessageBoxButtons.YesNoCancel, MessageBoxIcon.Warning);
            if (answer == DialogResult.Yes)
                return this.ExportProject(false);

            return answer == DialogResult.No;
        }


        private void MainForm_FormClosing(object sender, FormClosingEventArgs e)
        {
            if (e.CloseReason == CloseReason.UserClosing && this.ConfirmDiscard() == false)
            {
                e.Cancel = true;
                return;
            }

            this.sceneTimer.Stop();
            this.ResetTiles();

            if (this.archive != null)
                this.archive.Dispose();
        }






        /* A new map replaces the old one: its history starts empty. */
        private void SetMap(TileMap newMap, string path)
        {
            this.map = newMap;
            this.nativeMap = newMap == null ? null : newMap.Clone();
            this.nativeTiles.Clear();
            this.projectPath = path;
            this.mapFileSize = this.GetTemplateFileSize();
            this.MarkSaved();
            this.undoStack.Clear();
            this.redoStack.Clear();
            this.strokeStart = null;

            this.mapView.Map = newMap;
            this.sceneView.Map = newMap;
            this.sceneView.Tiles = null;
            this.sceneView.ResetCamera();
            this.chosenTiles.Clear();
            this.choiceVersion++;
            this.selectedCells.Clear();
            this.selectedCell = new Point(-1, -1);
            this.selectionDragMode = SelectionDragMode.None;
            this.selectionMoveStartCells = null;
            this.selectionMoveStartMap = null;

            this.UpdateNativeTiles();
            this.UpdateMatches();
            this.UpdateMapInterface();
            this.UpdateHoverText();
        }


        /* The map as it is now becomes the one to compare with: nothing to export until it differs again. */
        private void MarkSaved()
        {
            this.savedMap = this.map == null ? null : this.map.Clone();
            this.isModified = false;
        }


        /* Cells, size, name and Draft switch against the map as it was opened or last exported. */
        private bool IsChangedSinceSave()
        {
            if (this.map == null)
                return false;

            if (this.savedMap == null)
                return true;

            return this.map.HasSameCells(this.savedMap) == false || this.map.IsDraft != this.savedMap.IsDraft || string.Equals(this.map.Name, this.savedMap.Name, StringComparison.Ordinal) == false;
        }


        /* After any change to the cells or the size: both views and everything showing the map. */
        private void OnMapEdited(bool isReplaced)
        {
            this.isModified = this.IsChangedSinceSave();
            this.mapEditVersion++;

            if (isReplaced)
                this.mapView.Map = this.map;
            else
                this.mapView.Invalidate();

            this.sceneView.Map = this.map;
            this.UpdateMatches();
            this.UpdateMapInterface();
            this.UpdateHoverText();
        }


        private void UpdateMapInterface()
        {
            bool hasMap = this.map != null;

            this.isUpdatingInterface = true;
            this.canvasCard.Header = hasMap ? this.map.Name + (this.map.IsDraft ? "  ·  " + T("DraftTag") : "") + (this.isModified ? "  •" : "") : T("NoMap");
            this.nameBox.Text = hasMap ? this.map.Name : "";
            this.widthBox.Value = hasMap ? this.map.Width : 8;
            this.heightBox.Value = hasMap ? this.map.Height : 8;
            this.isUpdatingInterface = false;

            foreach (Control control in new Control[] { this.nameBox, this.widthBox, this.heightBox, this.renameButton, this.exportButton })
                control.Enabled = hasMap && this.isWorking == false;
            this.UpdateRenameButton();

            this.resizeButton.Enabled = hasMap && this.isWorking == false && ((int)this.widthBox.Value != this.map.Width || (int)this.heightBox.Value != this.map.Height);
            this.undoButton.Enabled = this.undoStack.Count > 0;
            this.redoButton.Enabled = this.redoStack.Count > 0;
            this.revertButton.Enabled = this.isWorking == false && this.FindTemplate() != null;


            int mapRealm = hasMap ? this.map.GetMapRealm() : 0;
            this.mapRealmHint.Text = hasMap ? (mapRealm > 0 ? T("MapRealm", mapRealm + " · " + GetRealmName(mapRealm)) : T("MapNoRealm")) : "";
            this.UpdateMapSizeHints();

            /* Only for a draft map, and not after it was closed for this map. */
            this.draftBar.Visible = hasMap && this.map.IsDraft && this.map.TemplatePath != this.draftClosedPath;
            this.undraftButton.Visible = this.draftBar.Visible;

            string title = (hasMap ? this.map.Name : T("NoMap")) + " — " + productName;
            this.Text = this.isModified ? "• " + title : title;
        }


        /* The weight of the package the map was read from in the loaded archives, zero when it isn't there. */
        private long GetTemplateFileSize()
        {
            if (this.archive == null)
                return 0;

            TemplateInfo template = this.FindTemplate();
            return template == null ? 0 : this.archive.GetPackageSize(template);
        }


        /* The size the fields ask for, in metres, the package's file weight and a warning when that size is far past the maps the game ships. */
        private void UpdateMapSizeHints()
        {
            bool hasMap = this.map != null;
            int width = (int)this.widthBox.Value;
            int height = (int)this.heightBox.Value;

            if (hasMap && this.mapFileSize <= 0)
                this.mapFileSize = this.GetTemplateFileSize();

            this.mapSizeHint.Visible = hasMap;
            this.mapSizeHint.Text = hasMap ? T("MapDimensions", width * TileMap.CellSizeMeters, height * TileMap.CellSizeMeters) : "";

            this.mapFileSizeHint.Visible = hasMap && this.mapFileSize > 0;
            this.mapFileSizeHint.Text = hasMap && this.mapFileSize > 0 ? T("MapFileSize", FormatFileSize(this.mapFileSize)) : "";

            int largestSide = Math.Max(width, height);
            string warningKey = "";
            HintSeverity severity = HintSeverity.Normal;
            if (largestSide >= extremeMapSide)
            {
                warningKey = "MapSizeWarningExtreme";
                severity = HintSeverity.Critical;
            }
            else if (largestSide >= unreasonableMapSide)
            {
                warningKey = "MapSizeWarningUnreasonable";
                severity = HintSeverity.Critical;
            }
            else if (largestSide >= giantMapSide)
            {
                warningKey = "MapSizeWarningGiant";
                severity = HintSeverity.Caution;
            }
            else if (largestSide >= largeMapSide)
            {
                warningKey = "MapSizeWarningLarge";
                severity = HintSeverity.Caution;
            }

            this.mapSizeWarning.Visible = hasMap && warningKey.Length > 0;
            this.mapSizeWarning.Text = hasMap && warningKey.Length > 0 ? T(warningKey) : "";
            this.mapSizeWarning.Severity = severity;

            if (this.isBuilt)
                this.LayOutMapCard();
        }


        /* Bytes as a short size: 512 B, 10.44 KB, 3.2 MB. */
        private static string FormatFileSize(long bytes)
        {
            string[] units = new string[] { "B", "KB", "MB", "GB", "TB" };
            double value = Math.Max(0, bytes);
            int unit = 0;
            while (value >= 1024 && unit < units.Length - 1)
            {
                value /= 1024;
                unit++;
            }

            return value.ToString(unit == 0 ? "0" : "0.##", CultureInfo.InvariantCulture) + " " + units[unit];
        }


        private void DraftBar_Closed(object sender, EventArgs e)
        {
            if (this.map != null)
                this.draftClosedPath = this.map.TemplatePath;

            this.undraftButton.Visible = false;
        }


        /*
            * Clears the map's Draft switch, as one step to undo, so random map selection can pick it: a project keeps it, and a game package
            * written with Export carries it into the game.
        */
        private void UndraftButton_Click(object sender, EventArgs e)
        {
            if (this.map == null || this.map.IsDraft == false || this.isWorking)
                return;

            this.PushUndo(this.map.Clone());
            this.map.IsDraft = false;
            this.OnMapEdited(false);
            this.SetStatus(InfoBarSeverity.Success, T("Undrafted", this.map.Name));
        }


        private void NameBox_TextChanged(object sender, EventArgs e)
        {
            if (this.isUpdatingInterface)
                return;

            this.UpdateRenameButton();
        }


        private void NameBox_KeyDown(object sender, KeyEventArgs e)
        {
            if (e.KeyCode != Keys.Enter)
                return;

            e.SuppressKeyPress = true;
            this.RenameMapFromBox(true);
        }


        private void RenameButton_Click(object sender, EventArgs e)
        {
            this.RenameMapFromBox(true);
        }


        /* A name typed in nameBox but not confirmed yet is applied before saving, exporting or closing. */
        private void CommitPendingRename()
        {
            if (this.renameButton.Enabled)
                this.RenameMapFromBox(true);
        }


        private void UpdateRenameButton()
        {
            string name = this.nameBox.Text.Trim();
            this.renameButton.Enabled = this.map != null && this.isWorking == false && name.Length > 0 && string.Equals(name, this.map.Name, StringComparison.Ordinal) == false;
        }


        /* The name is applied when Rename is pressed (or Enter is hit), so the title and the export dialog follow the new name. */
        private void RenameMapFromBox(bool warnAboutRegistry)
        {
            if (this.map == null || this.isWorking)
                return;

            string name = this.nameBox.Text.Trim();
            if (name.Length == 0)
            {
                this.nameBox.Text = this.map.Name;
                return;
            }

            if (string.Equals(name, this.map.Name, StringComparison.Ordinal))
                return;

            if (warnAboutRegistry)
            {
                DialogResult answer = LightMessageBox.Show(this, T("RenameWarningMessage", this.map.Name, name), T("RenameWarningTitle"), MessageBoxButtons.YesNo, MessageBoxIcon.Warning);
                if (answer != DialogResult.Yes)
                {
                    this.nameBox.Text = this.map.Name;
                    this.UpdateRenameButton();
                    return;
                }
            }

            this.map.Name = name;
            this.isModified = this.IsChangedSinceSave();
            this.UpdateMapInterface();
            this.SetStatus(InfoBarSeverity.Success, T("Renamed", name));
        }


        private void SizeBox_ValueChanged(object sender, EventArgs e)
        {
            if (this.isUpdatingInterface)
                return;

            if (this.map != null)
                this.resizeButton.Enabled = (int)this.widthBox.Value != this.map.Width || (int)this.heightBox.Value != this.map.Height;

            this.UpdateMapSizeHints();
        }


        /* Keeps what fits, anchored to the top-left corner. Undoable. */
        private void ResizeButton_Click(object sender, EventArgs e)
        {
            if (this.map == null)
                return;

            int newWidth = (int)this.widthBox.Value;
            int newHeight = (int)this.heightBox.Value;
            if (newWidth == this.map.Width && newHeight == this.map.Height)
                return;

            this.PushUndo(this.map.Clone());
            this.map.Resize(newWidth, newHeight);
            this.OnMapEdited(true);
            this.sceneView.ResetCamera();
            this.SetStatus(InfoBarSeverity.Success, T("Resized", this.map.Width, this.map.Height));
        }






        private void PushUndo(TileMap state)
        {
            this.undoStack.Add(state);
            if (this.undoStack.Count > maximumUndoSteps)
                this.undoStack.RemoveAt(0);

            this.redoStack.Clear();
        }


        private void Undo()
        {
            if (this.undoStack.Count == 0 || this.strokeStart != null)
                return;

            this.redoStack.Add(this.map);
            this.map = this.undoStack[this.undoStack.Count - 1];
            this.undoStack.RemoveAt(this.undoStack.Count - 1);
            this.OnMapEdited(true);
        }


        private void Redo()
        {
            if (this.redoStack.Count == 0 || this.strokeStart != null)
                return;

            this.undoStack.Add(this.map);
            this.map = this.redoStack[this.redoStack.Count - 1];
            this.redoStack.RemoveAt(this.redoStack.Count - 1);
            this.OnMapEdited(true);
        }


        private void UndoButton_Click(object sender, EventArgs e)
        {
            this.Undo();
        }


        private void RedoButton_Click(object sender, EventArgs e)
        {
            this.Redo();
        }






        /* A drag starts: the map as it was is kept, the whole drag becomes one undo step. */
        private void MapView_CellPressed(object sender, MapCellEventArgs e)
        {
            if (this.map == null || this.isWorking)
                return;

            /* The Select tool paints nothing: right click lets go, left click/drag selects or moves the selection. */
            if (this.tool == Tool.Select)
            {
                if (e.Button == MouseButtons.Right)
                    this.ClearSelection();
                else
                    this.BeginSelectionDrag(e.X, e.Y);
                return;
            }

            if (this.tool == Tool.Eyedropper)
            {
                if (e.Button == MouseButtons.Left)
                    this.CopyCellFromMap(e.X, e.Y, true);
                return;
            }

            this.strokeStart = this.map.Clone();
            this.ApplyBrushAt(e.X, e.Y, e.Button == MouseButtons.Right);
        }


        private void MapView_CellDragged(object sender, MapCellEventArgs e)
        {
            if (this.tool == Tool.Select)
            {
                this.UpdateSelectionDrag(e.X, e.Y);
                return;
            }

            if (this.strokeStart == null)
                return;

            this.ApplyBrushAt(e.X, e.Y, e.Button == MouseButtons.Right);
        }


        private void MapView_StrokeEnded(object sender, EventArgs e)
        {
            if (this.tool == Tool.Select && this.selectionDragMode != SelectionDragMode.None)
            {
                this.EndSelectionDrag();
                return;
            }

            if (this.strokeStart == null)
                return;

            TileMap before = this.strokeStart;
            this.strokeStart = null;

            if (before.HasSameCells(this.map) == false)
            {
                this.PushUndo(before);
                this.OnMapEdited(false);
            }
        }


        /* Right mouse button erases: stamps clear the whole cell, the layer tools only their layer. */
        private void ApplyBrushAt(int x, int y, bool isErasing)
        {
            if (this.map.IsInside(x, y) == false)
                return;

            switch (this.tool)
            {
                case Tool.Stamp:
                    if (isErasing)
                        this.map.ClearCell(x, y);
                    else
                        Stamps.Apply(this.map, this.GetStampRecipe(), x, y, this.realm, this.rotation);
                    break;

                case Tool.Type:
                    this.map.SetTileType(x, y, isErasing ? TileType.None : this.brushType);
                    break;

                case Tool.Path:
                    this.map.SetPath(x, y, isErasing ? PathType.None : this.brushPath, this.rotation);
                    break;

                case Tool.Density:
                    this.map.SetDensity(x, y, isErasing ? Density.Unspecified : this.brushDensity);
                    break;

                case Tool.Number:
                    this.map.SetNumber(x, y, isErasing ? 0 : TileMap.GetNumberForSlot(this.realm, this.slot));
                    break;

                case Tool.Cell:
                    if (isErasing)
                        this.map.ClearCell(x, y);
                    else if (this.copiedCellPacked != null)
                        this.map.SetCellPacked(x, y, this.copiedCellPacked, this.copiedCellPainted);
                    break;
            }

            this.mapView.Invalidate();
            this.mapEditVersion++;
            this.UpdateHoverText();
            this.UpdateDetails();
        }


        /* Copies every layer of a cell into the Cell tool; switching to it lets the copied cell be painted right away. */
        private void CopyCellFromMap(int x, int y, bool switchToCell)
        {
            if (this.map == null || this.map.IsInside(x, y) == false)
                return;

            this.copiedCellPacked = this.map.GetCellPacked(x, y);
            this.copiedCellPainted = this.map.GetCellPainted(x, y);
            this.copiedCellType = this.map.GetTileType(x, y);
            this.copiedCellPath = this.map.GetPath(x, y);
            this.copiedCellRotation = this.map.GetRotation(x, y);
            this.copiedCellDensity = this.map.GetDensity(x, y);
            this.copiedCellNumber = this.map.GetNumber(x, y);

            if (switchToCell)
                this.SelectTool(Tool.Cell);
            else
                this.UpdateToolPanel();

            this.SetStatus(InfoBarSeverity.Success, T("CellCopied"));
        }


        /* Middle click: the brush takes what the cell has, for the current tool. */
        private void MapView_CellPicked(object sender, MapCellEventArgs e)
        {
            if (this.map == null)
                return;

            int number = this.map.GetNumber(e.X, e.Y);
            if (number > 0)
            {
                this.SelectRealm(TileMap.GetRealmOfNumber(number));
                this.slot = TileMap.GetSlotOfNumber(number);
            }

            TileType type = this.map.GetTileType(e.X, e.Y);
            PathType path = this.map.GetPath(e.X, e.Y);
            Density density = this.map.GetDensity(e.X, e.Y);

            switch (this.tool)
            {
                case Tool.Stamp:
                    MapPieces pieces = new MapPieces(this.map);
                    MapPiece piece = pieces.Pieces[pieces.PieceOfCell[e.Y * this.map.Width + e.X]];
                    Stamp stamp = Stamps.Find(type, piece.Cells.Count);
                    if (stamp != null)
                        this.stampIndex = Stamps.All.ToList().IndexOf(stamp);
                    if (path != PathType.None)
                        this.rotation = Math.Max(0, this.map.GetRotation(e.X, e.Y));
                    break;

                case Tool.Type:
                    this.brushType = type;
                    break;

                case Tool.Path:
                    this.brushPath = path;
                    if (path != PathType.None)
                        this.rotation = Math.Max(0, this.map.GetRotation(e.X, e.Y));
                    break;

                case Tool.Density:
                    this.brushDensity = density;
                    break;

                case Tool.Cell:
                    this.CopyCellFromMap(e.X, e.Y, false);
                    break;

                case Tool.Eyedropper:
                    this.CopyCellFromMap(e.X, e.Y, true);
                    break;
            }

            this.UpdateToolPanel();
        }


        private void MapView_HoverChanged(object sender, EventArgs e)
        {
            this.UpdateHoverText();
            this.UpdateTilePanel();
        }


        private void SceneView_HoverChanged(object sender, EventArgs e)
        {
            this.UpdateHoverText();
            this.UpdateTilePanel();
        }


        /* Everything the game reads from the cell under the mouse, in words. */
        private void UpdateHoverText()
        {
            bool isScene = this.sceneView.Visible;
            int x = isScene ? this.sceneView.HoverX : this.mapView.HoverX;
            int y = isScene ? this.sceneView.HoverY : this.mapView.HoverY;

            if (this.map == null || this.map.IsInside(x, y) == false)
            {
                this.hoverLabel.Text = this.map == null ? "" : T(isScene ? (this.sceneView.CameraMode == SceneCameraMode.Free ? "HintSceneFree" : "HintScene") : "HintMap");
                return;
            }


            List<string> parts = new List<string>();
            parts.Add(T("Cell", x, y));
            parts.Add(T("Type" + this.map.GetTileType(x, y)));

            int number = this.map.GetNumber(x, y);
            if (number > 0)
                parts.Add(T("NumberValue", number));
            else if (this.map.GetTileType(x, y) != TileType.None)
                parts.Add(T("CellTypeOnly"));

            PathType path = this.map.GetPath(x, y);
            int cellRotation = this.map.GetRotation(x, y);
            if (path != PathType.None || cellRotation >= 0)
                parts.Add(T("Path" + path) + " " + Math.Max(0, cellRotation) + "°");

            Density density = this.map.GetDensity(x, y);
            if (density != Density.Unspecified)
                parts.Add(T("Density" + density));

            this.hoverLabel.Text = string.Join("  ·  ", parts);
        }






        /* Forgets the tiles of the archives that are going away, and stops whatever was still reading them. */
        private void ResetTiles()
        {
            if (this.catalogCancellation != null)
                this.catalogCancellation.Cancel();

            if (this.sceneCancellation != null)
                this.sceneCancellation.Cancel();

            this.catalogCancellation = null;
            this.sceneCancellation = null;
            this.catalog = null;
            this.nativeTiles.Clear();
            this.modelReader = null;
            this.matches = null;
            this.isReadingTiles = false;
            this.mapView.Matches = null;
            this.sceneView.Tiles = null;
            this.UpdateTilePanel();
            this.UpdateToolPanel();
        }


        private async Task ReadTilesAsync(GameArchive source)
        {
            if (source.TilePackageCount == 0)
            {
                this.SetStatus(InfoBarSeverity.Warning, T("NoTiles"));
                return;
            }


            CancellationTokenSource cancellation = new CancellationTokenSource();
            this.catalogCancellation = cancellation;
            this.isReadingTiles = true;
            this.UpdateTilePanel();

            try
            {
                Action<int, int> progress = (done, total) => this.SetStatus(InfoBarSeverity.Informational, T("TilesReading", done, total));
                TileCatalog newCatalog = await Task.Run(() => source.ReadTiles(progress, cancellation.Token));
                if (cancellation.IsCancellationRequested || source != this.archive)
                    return;

                newCatalog.IsLegacy = this.legacyTilesBox.Checked;
                this.catalog = newCatalog;
                this.UpdateNativeTiles();
                this.modelReader = new TileModelReader(source);
                this.UpdateToolPanel();

                int unknownTypes = newCatalog.Tiles.Count(tile => tile.Type == TileType.None);
                if (newCatalog.Tiles.Count == 0)
                    this.SetStatus(InfoBarSeverity.Warning, T("TilesNoneRead", newCatalog.SkippedCount));
                else if (unknownTypes > 0)
                    this.SetStatus(InfoBarSeverity.Warning, T("TilesReadUnknown", newCatalog.Tiles.Count, newCatalog.SkippedCount, unknownTypes));
                else
                    this.SetStatus(InfoBarSeverity.Success, T("TilesRead", newCatalog.Tiles.Count, newCatalog.SkippedCount) + " " + T("TilesRealms", string.Join(", ", newCatalog.Tiles.Select(tile => tile.Realm).Distinct().OrderBy(number => number))));
            }
            catch (OperationCanceledException)
            {
                return;
            }
            catch (Exception ex)
            {
                this.SetStatus(InfoBarSeverity.Error, T("Error", ex.Message));
            }
            finally
            {
                if (this.catalogCancellation == cancellation)
                {
                    this.catalogCancellation = null;
                    this.isReadingTiles = false;
                }

                cancellation.Dispose();
            }

            this.UpdateMatches();
            this.UpdateTilePanel();
        }


        /* The tiles the map's original template asks for: its own tiles, which stay uncolored even after the cells are changed. */
        private void UpdateNativeTiles()
        {
            this.nativeTiles.Clear();
            if (this.catalog == null || this.nativeMap == null)
                return;

            TileMatches matches = this.catalog.FindMatches(this.nativeMap);
            foreach (TileGroup group in matches.Groups)
            {
                foreach (TileInfo tile in group.Candidates)
                    this.nativeTiles.Add(tile.PackagePath);
            }
        }


        /* Which tiles fit which cells, worked out again after every change to the map. Cheap: tiles are kept by realm and slot. */
        private void UpdateMatches()
        {
            this.matches = this.catalog != null && this.map != null ? this.catalog.FindMatches(this.map) : null;
            this.matchesVersion++;
            this.mapView.Matches = this.matches;
            this.UpdateSelection();
            this.UpdateTilePanel();
            this.ScheduleTileScene(350);
        }


        /* The strip beside the map: the tiles that fit the cell under the mouse, the one the 3D view picked marked with a dot. */
        private void UpdateTilePanel()
        {
            bool hasTiles = this.catalog != null || this.isReadingTiles;
            foreach (Control control in new Control[] { this.matchesLabel, this.matchesHint, this.matchesList })
                control.Visible = hasTiles;

            bool hasDetails = this.map != null;
            this.detailsLabel.Visible = hasDetails;
            this.detailsBox.Visible = hasDetails;
            this.UpdateDetails();

            /* Re-rolling the game's tiles and their spawn points only concern the 3D view while it draws them. */
            bool isSceneShown = hasTiles && this.view3DButton.Checked && this.realTilesBox.Checked;
            if (this.rerollButton.Visible != isSceneShown)
            {
                this.rerollButton.Visible = isSceneShown;
                this.PerformLayout();
            }

            /* Spawn points come with the tiles' blueprints: without the game's tiles there are none to show. */
            bool hasLegend = isSceneShown;
            if (this.spawnLegend.Visible != hasLegend)
            {
                this.spawnLegend.Visible = hasLegend;
                this.PerformLayout();
            }

            this.rerollButton.Enabled = this.catalog != null && this.realTilesBox.Checked;
            this.realTilesBox.Enabled = this.catalog != null;

            /* The rules tiles are matched by concern every view, so the switch shows whenever there are tiles. */
            if (this.legacyTilesBox.Visible != hasTiles)
            {
                this.legacyTilesBox.Visible = hasTiles;
                this.PerformLayout();
            }

            if (this.isTileStripShown != (hasTiles || hasDetails))
            {
                this.isTileStripShown = hasTiles || hasDetails;
                this.PerformLayout();
            }


            /* A selected cell wins over the mouse, in 2D as in 3D: its list stays put so a tile can be picked from it. */
            bool isScene = this.sceneView.Visible;
            TileGroup selected = this.GetSelectedGroup();
            int x = isScene ? this.sceneView.HoverX : this.mapView.HoverX;
            int y = isScene ? this.sceneView.HoverY : this.mapView.HoverY;
            TileGroup group = selected ?? (this.matches == null || this.map == null ? null : this.matches.GetGroup(this.map, x, y));

            /* Rebuilding the list on every mouse move would scroll it back to the top: only when what it shows changes. */
            string key = string.Join("|", this.catalog == null ? -1 : this.catalog.Tiles.Count, this.isReadingTiles, this.matchesVersion, group == null ? -1 : group.Cells[0], selected != null, isScene, this.tileSeed, this.choiceVersion, this.realTilesBox.Checked);
            if (key == this.listedKey)
                return;

            this.listedKey = key;
            this.listedTiles = null;
            this.isFillingList = true;
            this.matchesList.BeginUpdate();
            this.matchesList.Items.Clear();

            if (this.catalog == null)
            {
                this.matchesHint.Text = this.isReadingTiles ? T("TilesReadingHint") : "";
                this.matchesList.EndUpdate();
                this.isFillingList = false;
                return;
            }

            if (group == null)
            {
                int unmatched = this.matches == null ? 0 : this.matches.UnmatchedCount;
                this.matchesHint.Text = unmatched > 0 ? T("TilesUnmatchedSummary", unmatched) : T("TilesPointHint", this.catalog.Tiles.Count);
            }
            else if (group.AsksForTile == false)
            {
                this.matchesHint.Text = T("TilesNotAsked");
            }
            else if (group.Candidates.Count == 0)
            {
                this.matchesHint.Text = group.Cells.Count != group.Width * group.Height ? T("TilesNotRectangle") : T("TilesNoneFit", this.DescribeRequest(group)) + " " + this.DescribeRealmTiles(group);
            }
            else
            {
                /* The picks of the whole map: whether this cell got one of the two escape tiles depends on the others. */
                TileInfo picked;
                Dictionary<TileGroup, TileInfo> picks = TileSceneBuilder.PickTiles(this.map, this.matches, this.tileSeed, this.chosenTiles);
                picks.TryGetValue(group, out picked);
                TileGroup smallerGroup = null;
                TileInfo smallerTile = null;
                bool isCovered = picked == null && TileSceneBuilder.TryFindPick(picks, group.Cells[0], out smallerGroup, out smallerTile);
                bool isExitCell = isCovered && smallerTile != null && smallerTile.IsExit;
                bool isSplit = isCovered && isExitCell == false;
                string chosenPath;
                bool isChosen = picked != null && this.chosenTiles.TryGetValue(group.Cells[0], out chosenPath) && string.Equals(picked.PackagePath, chosenPath, StringComparison.OrdinalIgnoreCase);
                double total = group.Candidates.Sum(tile => (double)Math.Max(0f, tile.Weight));

                if (selected != null)
                {
                    this.matchesHint.Text = T(isChosen ? "TilesSelectedChosen" : "TilesSelected", group.Candidates.Count, this.DescribeRequest(group));
                    this.listedTiles = new List<TileInfo>();
                    this.listedTiles.Add(null);
                    this.matchesList.Items.Add((isChosen ? "    " : "● ") + T("TileRandomPick"));
                }
                else
                {
                    this.matchesHint.Text = T(isScene ? "TilesFitScene" : "TilesFit", group.Candidates.Count, this.DescribeRequest(group));
                }

                /* Every tile that fits is used up elsewhere on the map: the area keeps its block-out unless one is picked here by hand. */
                /* A cell an escape tile took keeps the usual hint: the details name the escape tile. */
                if (picked == null && isExitCell == false)
                    this.matchesHint.Text = T(isSplit ? "TilesSplit" : "TilesUsedUp", group.Candidates.Count, this.DescribeRequest(group));

                foreach (TileInfo tile in group.Candidates)
                {
                    double chance = total > 0 ? Math.Max(0f, tile.Weight) / total : 1.0 / group.Candidates.Count;
                    string prefix = tile == picked && this.realTilesBox.Checked ? "● " : "    ";
                    string details = T("TileDetails", tile.Width, tile.Height, Math.Round(chance * 100));
                    if (tile.MaximumCount > 0)
                        details += " · " + T("TileMaximum", tile.MaximumCount);

                    this.matchesList.Items.Add(prefix + tile.Name + "  ·  " + details);
                    if (this.listedTiles != null)
                        this.listedTiles.Add(tile);
                }

                if (this.listedTiles != null)
                    this.matchesList.SelectedIndex = isChosen ? this.listedTiles.IndexOf(picked) : 0;
            }

            this.matchesList.EndUpdate();
            this.isFillingList = false;
        }


        /*
            * Everything known about the selected cell: what each layer stores (the raw PackedTileIndex and the value the game reads), what that
            * means, the piece and the tile group it's part of, and the game tile it gets with that tile's own settings. Kept as plain lines in a
            * read-only box, so names and paths can be copied.
        */
        private void UpdateDetails()
        {
            string key = string.Join("|", this.selectedCell, this.selectedCells.Count, this.matchesVersion, this.mapEditVersion, this.tileSeed, this.choiceVersion, this.realTilesBox.Checked, this.catalog == null ? -1 : this.catalog.Tiles.Count, Current == null ? "" : Current.Code);
            if (key == this.detailsKey)
                return;

            this.detailsKey = key;
            this.detailsBox.Text = this.DescribeSelectedCell();
        }


        private string DescribeSelectedCell()
        {
            int x = this.selectedCell.X;
            int y = this.selectedCell.Y;
            if (this.map == null || this.map.IsInside(x, y) == false)
                return T("DetailsHint");

            List<string> lines = new List<string>();
            if (this.selectedCells.Count > 1)
                lines.Add(T("SelectedCellsCount", this.selectedCells.Count));
            lines.Add(T("Cell", x, y));

            /* Each layer: its meaning, then what the file stores. */
            string[] layerKeys = new string[] { "DetailsLayerType", "DetailsLayerPath", "DetailsLayerDensity", "DetailsLayerNumber" };
            for (int layer = 0; layer < Math.Min(4, this.map.Layers.Count); layer++)
            {
                int value = this.map.GetLayerValue(layer, x, y);
                string meaning;
                switch (layer)
                {
                    case TileMap.TypeLayer:
                        meaning = T("Type" + this.map.GetTileType(x, y));
                        break;
                    case TileMap.PathLayer:
                        meaning = T("Path" + this.map.GetPath(x, y)) + (this.map.GetRotation(x, y) >= 0 ? " " + this.map.GetRotation(x, y) + "°" : "");
                        break;
                    case TileMap.DensityLayer:
                        meaning = T("Density" + this.map.GetDensity(x, y));
                        break;
                    default:
                        int number = this.map.GetNumber(x, y);
                        if (number > 0)
                        {
                            int realmNumber = TileMap.GetRealmOfNumber(number);
                            Realm realmInfo = Realms.Find(realmNumber);
                            meaning = T("DetailsNumber", number, realmNumber, realmInfo == null ? T("RealmUnused") : realmInfo.Name, TileMap.GetSlotOfNumber(number));
                        }
                        else
                        {
                            meaning = T("DetailsNone");
                        }
                        break;
                }

                TileLayer tileLayer = this.map.Layers[layer];
                int index = y * this.map.Width + x;
                lines.Add(T(layerKeys[layer], meaning));
                string flags = tileLayer.Painted[index] ? "0x" + ((tileLayer.Cells[index] >> 28) & 0xF).ToString("X") : "—";
                lines.Add("    " + T("DetailsRaw", value, tileLayer.Cells[index], flags));
            }

            /* The optional fifth layer: which variation the tile's variation spawners spawn. */
            if (this.map.Layers.Count > TileMap.VariationLayer)
            {
                string[] variationNames = new string[] { "None", "BlueTag", "PinkTag", "YellowTag", "GreenTag", "Empty" };
                int variation = this.map.GetVariation(x, y);
                lines.Add(T("DetailsLayerVariation", variation < variationNames.Length ? variationNames[variation] : variation.ToString()));
            }

            /* The piece the 2D view draws the cell as. */
            MapPieces pieces = new MapPieces(this.map);
            MapPiece piece = pieces.Pieces[pieces.PieceOfCell[y * this.map.Width + x]];
            if (piece.Cells.Count > 1)
                lines.Add(T("DetailsPiece", piece.Cells.Count));

            /* The tile the cell asks for, and the one it gets. */
            lines.Add("");
            TileGroup group = this.matches == null ? null : this.matches.GetGroup(this.map, x, y);
            if (this.catalog == null)
            {
                lines.Add(T("DetailsNoTiles"));
            }
            else if (group == null || group.AsksForTile == false)
            {
                lines.Add(T("TilesNotAsked"));
            }
            else
            {
                lines.Add(T("DetailsGroup", group.X, group.Y, group.Width, group.Height, group.Candidates.Count));

                /* The tile on this cell: the group's own, or a smaller one when the group's tiles couldn't go there. */
                TileGroup pickedGroup;
                TileInfo picked;
                TileSceneBuilder.TryFindPick(TileSceneBuilder.PickTiles(this.map, this.matches, this.tileSeed, this.chosenTiles), y * this.map.Width + x, out pickedGroup, out picked);
                if (picked == null)
                {
                    lines.Add(group.Candidates.Count == 0 ? T("DetailsNoTileFits") : T("DetailsUsedUp"));
                }
                else
                {
                    string chosenPath;
                    bool isChosen = this.chosenTiles.TryGetValue(pickedGroup.Cells[0], out chosenPath) && string.Equals(picked.PackagePath, chosenPath, StringComparison.OrdinalIgnoreCase);
                    double total = pickedGroup.Candidates.Sum(tile => (double)Math.Max(0f, tile.Weight));
                    double chance = total > 0 ? Math.Max(0f, picked.Weight) / total : 1.0 / Math.Max(1, pickedGroup.Candidates.Count);

                    if (pickedGroup != group && picked.IsExit == false)
                        lines.Add(T("DetailsSplit", pickedGroup.X, pickedGroup.Y, pickedGroup.Width, pickedGroup.Height));

                    lines.Add(T(isChosen ? "DetailsTileChosen" : "DetailsTilePicked", picked.Name));
                    lines.Add("    " + T("DetailsTileFolder", picked.Folder));
                    lines.Add("    " + T("DetailsTilePackage", picked.PackagePath));
                    lines.Add("    " + T("DetailsTileType", picked.TypeName.Length > 0 ? picked.TypeName : T("Type" + picked.Type)));
                    lines.Add("    " + T("DetailsTileNumber", picked.Number, picked.Slot, picked.Realm));
                    lines.Add("    " + T("DetailsTilePath", picked.PathName.Length > 0 ? picked.PathName : T("Path" + picked.Path), TileSceneBuilder.GetPlacedRotation(this.map, pickedGroup, picked, this.tileSeed)));
                    lines.Add("    " + T("DetailsTileDensity", picked.DensityName.Length > 0 ? picked.DensityName : T("Density" + picked.Density)));
                    lines.Add("    " + T("DetailsTileSize", picked.Width, picked.Height));
                    lines.Add("    " + T(picked.HasWeight ? "DetailsTileWeight" : "DetailsTileWeightDefault", picked.Weight, Math.Round(chance * 100)));
                    lines.Add("    " + (picked.MaximumCount > 0 ? T("DetailsTileMaximum", picked.MaximumCount) : T("DetailsTileNoMaximum")));
                    if (picked.MinimumSpacing > 0 || picked.MaximumSpacing > 0)
                        lines.Add("    " + T("DetailsTileSpacing", picked.MinimumSpacing, picked.MaximumSpacing > 0 ? picked.MaximumSpacing.ToString() : "—", picked.TypeSpacing ? T("Type" + picked.Type) : picked.Name));
                    if (picked.BasementType.Length > 0)
                        lines.Add("    " + T("DetailsTileBasement", picked.BasementType));
                    if (picked.IsExit)
                        lines.Add("    " + T("DetailsTileExit"));
                }
            }

            return string.Join(Environment.NewLine, lines);
        }


        /* The group of the selected cell, null when nothing is selected, several cells are selected or the cell asks for no tile any longer. */
        private TileGroup GetSelectedGroup()
        {
            if (this.matches == null || this.map == null || this.selectedCells.Count > 1)
                return null;

            TileGroup group = this.matches.GetGroup(this.map, this.selectedCell.X, this.selectedCell.Y);
            return group != null && group.AsksForTile && group.Candidates.Count > 0 ? group : null;
        }


        /* Bounding rectangle of the selected cells, empty when nothing is selected. */
        private Rectangle GetSelectionBounds()
        {
            if (this.map == null || this.selectedCells.Count == 0)
                return Rectangle.Empty;

            int minX = int.MaxValue;
            int minY = int.MaxValue;
            int maxX = -1;
            int maxY = -1;
            foreach (int cell in this.selectedCells)
            {
                int x = cell % this.map.Width;
                int y = cell / this.map.Width;
                minX = Math.Min(minX, x);
                minY = Math.Min(minY, y);
                maxX = Math.Max(maxX, x);
                maxY = Math.Max(maxY, y);
            }

            return maxX < 0 ? Rectangle.Empty : new Rectangle(minX, minY, maxX - minX + 1, maxY - minY + 1);
        }


        /*
            * Both views outline the selected cells, with the whole group when one cell asks for a tile: a building is chosen as one tile.
            * Several selected cells are outlined one by one in 2D and by their bounds in 3D; the selection goes when a cell leaves the map.
        */
        private void UpdateSelection()
        {
            if (this.map == null)
            {
                this.selectedCells.Clear();
                this.selectedCell = new Point(-1, -1);
                this.mapView.Selection = Rectangle.Empty;
                this.mapView.SelectedCells = Array.Empty<int>();
                this.sceneView.Selection = Rectangle.Empty;
                return;
            }

            int cellCount = this.map.Width * this.map.Height;
            this.selectedCells.RemoveWhere(cell => cell < 0 || cell >= cellCount);
            int selectedIndex = this.selectedCell.Y * this.map.Width + this.selectedCell.X;
            if (this.selectedCell.X < 0 || this.selectedCells.Contains(selectedIndex) == false)
            {
                this.selectedCell = new Point(-1, -1);
                if (this.selectedCells.Count > 0)
                {
                    int first = this.selectedCells.Min();
                    this.selectedCell = new Point(first % this.map.Width, first / this.map.Width);
                }
            }

            if (this.selectedCells.Count == 0)
            {
                this.selectedCell = new Point(-1, -1);
                this.mapView.Selection = Rectangle.Empty;
                this.mapView.SelectedCells = Array.Empty<int>();
                this.sceneView.Selection = Rectangle.Empty;
                return;
            }

            if (this.selectedCells.Count > 1)
            {
                this.mapView.Selection = Rectangle.Empty;
                this.mapView.SelectedCells = this.selectedCells.ToArray();
                this.sceneView.Selection = this.GetSelectionBounds();
                return;
            }

            TileGroup group = this.GetSelectedGroup();
            Rectangle selection = Rectangle.Empty;
            if (group != null)
                selection = new Rectangle(group.X, group.Y, group.Width, group.Height);
            else if (this.selectedCell.X >= 0)
                selection = new Rectangle(this.selectedCell.X, this.selectedCell.Y, 1, 1);

            this.mapView.SelectedCells = Array.Empty<int>();
            this.mapView.Selection = selection;
            this.sceneView.Selection = selection;
        }


        /* Clicking the selected cell again lets go of it, as does (-1, -1). */
        private void SelectCell(int x, int y)
        {
            if (this.map == null || x < 0 || y < 0 || this.map.IsInside(x, y) == false)
            {
                this.selectedCells.Clear();
                this.selectedCell = new Point(-1, -1);
            }
            else
            {
                int index = y * this.map.Width + x;
                bool wasOnlyCell = this.selectedCells.Count == 1 && this.selectedCells.Contains(index);
                this.selectedCells.Clear();
                if (wasOnlyCell == false)
                    this.selectedCells.Add(index);
                this.selectedCell = wasOnlyCell ? new Point(-1, -1) : new Point(x, y);
            }

            this.UpdateSelection();
            this.UpdateTilePanel();
        }


        private void ClearSelection()
        {
            this.selectedCells.Clear();
            this.selectedCell = new Point(-1, -1);
            this.UpdateSelection();
            this.UpdateTilePanel();
        }


        /* A press with Select starts either moving the current selection or dragging a selection rectangle; a click is handled on release. */
        private void BeginSelectionDrag(int x, int y)
        {
            if (this.map == null || this.map.IsInside(x, y) == false)
                return;

            this.selectionDragStart = new Point(x, y);
            this.selectionDragRectangle = new Rectangle(x, y, 1, 1);
            this.selectionDragMoved = false;
            this.selectionDragAdditive = (Control.ModifierKeys & Keys.Shift) == Keys.Shift;
            int index = y * this.map.Width + x;
            if (this.selectionDragAdditive == false && this.selectedCells.Contains(index))
            {
                this.selectionDragMode = SelectionDragMode.Move;
                this.selectionMoveStartCells = this.selectedCells.ToList();
                this.selectionMoveStartMap = this.map.Clone();
                this.selectionMoveOffsetX = 0;
                this.selectionMoveOffsetY = 0;
            }
            else
            {
                this.selectionDragMode = SelectionDragMode.Rectangle;
                this.selectionMoveStartCells = null;
                this.selectionMoveStartMap = null;
            }
        }


        private void UpdateSelectionDrag(int x, int y)
        {
            if (this.map == null || this.selectionDragMode == SelectionDragMode.None)
                return;

            if (this.selectionDragMode == SelectionDragMode.Rectangle)
            {
                int left = Math.Min(this.selectionDragStart.X, x);
                int top = Math.Min(this.selectionDragStart.Y, y);
                int right = Math.Max(this.selectionDragStart.X, x);
                int bottom = Math.Max(this.selectionDragStart.Y, y);
                this.selectionDragRectangle = new Rectangle(left, top, right - left + 1, bottom - top + 1);
                if (this.selectionDragRectangle.Width > 1 || this.selectionDragRectangle.Height > 1)
                    this.selectionDragMoved = true;

                this.mapView.SelectedCells = Array.Empty<int>();
                this.mapView.Selection = this.selectionDragRectangle;
                this.sceneView.Selection = this.selectionDragRectangle;
                return;
            }

            int dx = x - this.selectionDragStart.X;
            int dy = y - this.selectionDragStart.Y;
            this.ClampMoveOffset(ref dx, ref dy);
            if (dx == this.selectionMoveOffsetX && dy == this.selectionMoveOffsetY)
                return;

            this.selectionDragMoved = true;
            this.selectionMoveOffsetX = dx;
            this.selectionMoveOffsetY = dy;
            this.map.CopyCellsFrom(this.selectionMoveStartMap);
            this.map.MoveCells(this.selectionMoveStartCells, dx, dy);

            this.selectedCells.Clear();
            foreach (int cell in this.selectionMoveStartCells)
            {
                int movedX = cell % this.map.Width + dx;
                int movedY = cell / this.map.Width + dy;
                if (this.map.IsInside(movedX, movedY))
                    this.selectedCells.Add(movedY * this.map.Width + movedX);
            }

            this.mapView.SelectedCells = this.selectedCells.ToArray();
            this.mapView.Selection = Rectangle.Empty;
            this.sceneView.Selection = this.GetSelectionBounds();
            this.mapEditVersion++;
            this.mapView.Invalidate();
            this.sceneView.Invalidate();
            this.UpdateHoverText();
            this.UpdateDetails();
        }


        private void ClampMoveOffset(ref int dx, ref int dy)
        {
            if (this.map == null || this.selectionMoveStartCells == null || this.selectionMoveStartCells.Count == 0)
                return;

            int minX = int.MaxValue;
            int minY = int.MaxValue;
            int maxX = -1;
            int maxY = -1;
            foreach (int cell in this.selectionMoveStartCells)
            {
                int x = cell % this.map.Width;
                int y = cell / this.map.Width;
                minX = Math.Min(minX, x);
                minY = Math.Min(minY, y);
                maxX = Math.Max(maxX, x);
                maxY = Math.Max(maxY, y);
            }

            dx = Math.Clamp(dx, -minX, this.map.Width - 1 - maxX);
            dy = Math.Clamp(dy, -minY, this.map.Height - 1 - maxY);
        }


        private void EndSelectionDrag()
        {
            if (this.selectionDragMode == SelectionDragMode.None)
                return;

            SelectionDragMode mode = this.selectionDragMode;
            bool moved = this.selectionDragMoved;
            this.selectionDragMode = SelectionDragMode.None;

            if (mode == SelectionDragMode.Move && moved)
            {
                TileMap before = this.selectionMoveStartMap;
                this.selectionMoveStartCells = null;
                this.selectionMoveStartMap = null;
                this.selectedCell = new Point(-1, -1);
                this.PushUndo(before);
                this.OnMapEdited(false);
                this.SetStatus(InfoBarSeverity.Success, T("MovedCells", this.selectedCells.Count));
                return;
            }

            if (mode == SelectionDragMode.Rectangle && moved)
            {
                this.selectionMoveStartCells = null;
                this.selectionMoveStartMap = null;
                if (this.selectionDragAdditive == false)
                    this.selectedCells.Clear();

                for (int y = this.selectionDragRectangle.Top; y < this.selectionDragRectangle.Bottom; y++)
                {
                    for (int x = this.selectionDragRectangle.Left; x < this.selectionDragRectangle.Right; x++)
                    {
                        if (this.map.IsInside(x, y))
                            this.selectedCells.Add(y * this.map.Width + x);
                    }
                }

                this.selectedCell = new Point(-1, -1);
                this.UpdateSelection();
                this.UpdateTilePanel();
                return;
            }

            this.selectionMoveStartCells = null;
            this.selectionMoveStartMap = null;
            int startX = this.selectionDragStart.X;
            int startY = this.selectionDragStart.Y;

            /* Clicking inside a multi-selection without dragging keeps it; a single selected cell still toggles off. */
            if (mode == SelectionDragMode.Move && this.selectedCells.Count > 1)
                return;

            if (this.selectionDragAdditive)
            {
                if (this.map.IsInside(startX, startY))
                {
                    int index = startY * this.map.Width + startX;
                    if (this.selectedCells.Contains(index))
                        this.selectedCells.Remove(index);
                    else
                        this.selectedCells.Add(index);
                }
                this.selectedCell = this.selectedCells.Contains(startY * this.map.Width + startX) ? new Point(startX, startY) : new Point(-1, -1);
                this.UpdateSelection();
                this.UpdateTilePanel();
            }
            else
            {
                this.SelectCell(startX, startY);
            }
        }


        /* A click in 3D paints like a press in 2D, as one step to undo. */
        private void SceneView_CellPainted(object sender, MapCellEventArgs e)
        {
            if (this.map == null || this.isWorking || this.tool == Tool.Select)
                return;

            if (this.tool == Tool.Eyedropper)
            {
                this.CopyCellFromMap(e.X, e.Y, true);
                return;
            }

            this.strokeStart = this.map.Clone();
            this.ApplyBrushAt(e.X, e.Y, false);
            this.MapView_StrokeEnded(this, EventArgs.Empty);
        }


        /* As in 2D: a click selects the cell, a second click on it lets go, a click off the map too. */
        private void SceneView_CellClicked(object sender, MapCellEventArgs e)
        {
            if (this.map == null || this.isWorking)
                return;

            this.SelectCell(e.X, e.Y);
        }


        private void MapView_CellClicked(object sender, MapCellEventArgs e)
        {
            if (this.map == null || this.isWorking)
                return;

            this.SelectCell(e.X, e.Y);
        }


        /* The hint over the tile list wraps to as many lines as its text needs: the list moves down with it instead of hiding under it. */
        private void MatchesHint_SizeChanged(object sender, EventArgs e)
        {
            this.LayOutCanvasCard();
        }


        /* Picking a line of the selected cell's list draws that tile there; the first line goes back to the roll's pick. */
        private void MatchesList_SelectedIndexChanged(object sender, EventArgs e)
        {
            TileGroup group = this.GetSelectedGroup();
            int index = this.matchesList.SelectedIndex;
            if (this.isFillingList || this.listedTiles == null || group == null || index < 0 || index >= this.listedTiles.Count)
                return;

            TileInfo tile = this.listedTiles[index];
            if (tile == null)
                this.chosenTiles.Remove(group.Cells[0]);
            else
                this.chosenTiles[group.Cells[0]] = tile.PackagePath;

            this.choiceVersion++;
            this.UpdateTilePanel();
            this.ScheduleTileScene(0);
        }


        /* What the catalog has for the group's realm, so a realm whose tiles weren't found, or use other slots, shows as such. */
        private string DescribeRealmTiles(TileGroup group)
        {
            /* A cell without a Number takes the tiles of the map's realm. */
            int number = this.map.GetNumber(group.Cells[0] % this.map.Width, group.Cells[0] / this.map.Width);
            int realmNumber = number > 0 ? TileMap.GetRealmOfNumber(number) : this.map.GetMapRealm();
            List<TileInfo> realmTiles = this.catalog.GetRealmTiles(realmNumber).ToList();
            if (realmTiles.Count == 0)
                return T("TilesRealmNone");

            string folders = string.Join(", ", realmTiles.Select(tile => tile.Folder).Distinct());
            string slots = string.Join(", ", realmTiles.Select(tile => tile.Slot).Distinct().OrderBy(slot => slot));
            return T("TilesRealmSummary", realmTiles.Count, folders, slots);
        }


        /* What the cells ask for, e.g. "Forest · slot 5 of 01-Industrial · Heavy · 1 × 1". */
        private string DescribeRequest(TileGroup group)
        {
            int x = group.Cells[0] % this.map.Width;
            int y = group.Cells[0] / this.map.Width;
            int number = this.map.GetNumber(x, y);

            List<string> parts = new List<string>();
            parts.Add(T("Type" + this.map.GetTileType(x, y)));
            if (number > 0)
                parts.Add(T("TileSlot", TileMap.GetSlotOfNumber(number), GetRealmName(TileMap.GetRealmOfNumber(number))));
            else
                parts.Add(T("CellTypeOnly") + " · " + GetRealmName(this.map.GetMapRealm()));

            PathType path = this.map.GetPath(x, y);
            if (path != PathType.None)
                parts.Add(T("Path" + path));

            Density density = this.map.GetDensity(x, y);
            if (density != Density.Unspecified)
                parts.Add(T("Density" + density));

            parts.Add(group.Width + " × " + group.Height);
            return string.Join(" · ", parts);
        }


        /* The 3D view's tiles are picked again a moment after the last change, so a burst of edits reads the meshes once. */
        private void ScheduleTileScene(int delay)
        {
            this.sceneTimer.Stop();
            this.sceneTimer.Interval = Math.Max(1, delay);
            this.sceneTimer.Start();
        }


        private async void SceneTimer_Tick(object sender, EventArgs e)
        {
            this.sceneTimer.Stop();
            await this.BuildTileSceneAsync();
        }


        /* Reads the picked tiles' meshes off the interface thread; a newer build cancels an older one. Only while the 3D view is shown. */
        private async Task BuildTileSceneAsync()
        {
            if (this.sceneView.Visible == false)
                return;

            if (this.sceneCancellation != null)
                this.sceneCancellation.Cancel();

            if (this.catalog == null || this.modelReader == null || this.matches == null || this.map == null || this.realTilesBox.Checked == false)
            {
                this.sceneView.Tiles = null;
                return;
            }

            if (this.sceneView.Tiles != null && this.sceneView.Tiles.Map == this.map && this.sceneView.Tiles.Seed == this.tileSeed && this.sceneView.Tiles.Matches == this.matches && this.sceneView.Tiles.ChoiceVersion == this.choiceVersion)
                return;


            CancellationTokenSource cancellation = new CancellationTokenSource();
            this.sceneCancellation = cancellation;

            TileMap sceneMap = this.map;
            TileMatches sceneMatches = this.matches;
            TileModelReader reader = this.modelReader;
            int seed = this.tileSeed;
            int choices = this.choiceVersion;
            Dictionary<int, string> chosen = new Dictionary<int, string>(this.chosenTiles);

            try
            {
                Action<int, int> progress = (done, total) => this.SetStatus(InfoBarSeverity.Informational, T("TilesPlacing", done, total));
                TileScene scene = await Task.Run(() => TileSceneBuilder.Build(sceneMap, sceneMatches, reader, seed, chosen, choices, progress, cancellation.Token));
                if (cancellation.IsCancellationRequested || sceneMatches != this.matches)
                    return;

                this.sceneView.Tiles = scene;

                int unmatched = sceneMatches.UnmatchedCount;
                InfoBarSeverity severity = unmatched > 0 || scene.EmptyCount > 0 || scene.UsedUpCount > 0 ? InfoBarSeverity.Warning : InfoBarSeverity.Success;
                string status = T("TilesPlaced", scene.PlacedCount, unmatched, scene.EmptyCount);
                if (scene.UsedUpCount > 0)
                    status += " " + T("TilesUsedUpStatus", scene.UsedUpCount);

                this.SetStatus(severity, status);
            }
            catch (OperationCanceledException)
            {
                return;
            }
            catch (Exception ex)
            {
                this.SetStatus(InfoBarSeverity.Error, T("Error", ex.Message));
            }
            finally
            {
                if (this.sceneCancellation == cancellation)
                    this.sceneCancellation = null;

                cancellation.Dispose();
            }
        }


        /* Inspect or free camera; the free one takes the keyboard, so the 3D view gets the focus. */
        private void FreeCameraBox_CheckedChanged(object sender, EventArgs e)
        {
            this.sceneView.CameraMode = this.freeCameraBox.Checked ? SceneCameraMode.Free : SceneCameraMode.Inspect;
            this.UpdateHoverText();

            if (this.freeCameraBox.Checked && this.sceneView.Visible)
                this.sceneView.Focus();
        }


        private void SpawnLegend_VisibleKindsChanged(object sender, EventArgs e)
        {
            this.sceneView.VisibleSpawnKinds = this.spawnLegend.VisibleKinds;
        }


        private void RealTilesBox_CheckedChanged(object sender, EventArgs e)
        {
            this.UpdateTilePanel();
            this.ScheduleTileScene(0);
        }


        /* Old game versions' matching rules (TileCatalog.IsLegacy): the tiles are matched again at once. */
        private void LegacyTilesBox_CheckedChanged(object sender, EventArgs e)
        {
            Settings.SetLegacyTiles(this.legacyTilesBox.Checked);
            if (this.catalog == null)
                return;

            this.catalog.IsLegacy = this.legacyTilesBox.Checked;
            this.UpdateNativeTiles();
            this.UpdateMatches();
        }


        private void CompassBox_CheckedChanged(object sender, EventArgs e)
        {
            this.mapView.IsCompassShown = this.compassBox.Checked;
            this.sceneView.IsCompassShown = this.compassBox.Checked;
            Settings.SetCompassShown(this.compassBox.Checked);
        }


        /* On: the 2D view shrinks the map to fit. Off: the scale box appears and the tiles keep the chosen size with scroll bars where they don't fit. */
        private void AutoScaleBox_CheckedChanged(object sender, EventArgs e)
        {
            this.mapView.IsAutoScale = this.autoScaleBox.Checked;
            this.UpdateScaleControls();
            this.PerformLayout();
        }


        /* The 3D view has no auto scale switch or scale box; in 2D they show to the right of the clock. */
        private void UpdateScaleControls()
        {
            bool is2D = this.view3DButton.Checked == false;
            this.autoScaleBox.Visible = is2D;
            this.scaleBox.Visible = is2D && this.autoScaleBox.Checked == false;
        }


        private void ScaleBox_SelectedIndexChanged(object sender, EventArgs e)
        {
            if (this.isUpdatingInterface || this.scaleBox.SelectedIndex < 0 || this.scaleBox.SelectedIndex >= scalePercents.Length)
                return;

            this.SetScale(scalePercents[this.scaleBox.SelectedIndex]);
        }


        /* Typing a value applies it as it's typed; a number that isn't in the presets is kept as it is. */
        private void ScaleBox_TextChanged(object sender, EventArgs e)
        {
            if (this.isUpdatingInterface)
                return;

            int percent;
            if (TryParseScale(this.scaleBox.Text, out percent))
                this.SetScale(percent);
        }


        /* Enter puts the typed value in the "85%" form and clamps it to the allowed range. */
        private void ScaleBox_TextSubmitted(object sender, EventArgs e)
        {
            int percent;
            if (TryParseScale(this.scaleBox.Text, out percent))
                this.SetScale(percent);

            this.isUpdatingInterface = true;
            this.scaleBox.Text = this.scalePercent + "%";
            this.isUpdatingInterface = false;
        }


        private void SetScale(int percent)
        {
            percent = Math.Clamp(percent, MapView.MinimumScalePercent, MapView.MaximumScalePercent);
            if (percent == this.scalePercent)
                return;

            this.scalePercent = percent;
            this.mapView.ScalePercent = percent;
        }


        /* A whole number of percent, with or without the % sign, kept between MapView's limits. */
        private static bool TryParseScale(string text, out int percent)
        {
            percent = 0;
            string cleaned = (text ?? "").Trim().TrimEnd('%').Trim();

            int value;
            if (int.TryParse(cleaned, out value) == false || value <= 0)
                return false;

            percent = Math.Clamp(value, MapView.MinimumScalePercent, MapView.MaximumScalePercent);
            return true;
        }


        /* Ctrl turns a click into selecting: both views show it as soon as it's held, wherever the keyboard is. */
        private void RefreshModifierKeys()
        {
            this.mapView.RefreshModifierKeys();
            this.sceneView.RefreshModifierKeys();
        }


        /* Another pick among the tiles that fit, for every cell at once. */
        private void RerollButton_Click(object sender, EventArgs e)
        {
            this.tileSeed++;
            this.UpdateTilePanel();
            this.ScheduleTileScene(0);
        }






        private void ViewButton_CheckedChanged(object sender, EventArgs e)
        {
            LightRadioButton button = sender as LightRadioButton;
            if (button == null || button.Checked == false)
                return;

            bool isScene = button == this.view3DButton;
            this.mapView.Mode = button == this.viewNumbersButton ? MapViewMode.Numbers : MapViewMode.Icons;
            this.mapView.Visible = isScene == false;
            this.sceneView.Visible = isScene;
            this.freeCameraBox.Visible = isScene;
            this.realTilesBox.Visible = isScene;
            this.UpdateScaleControls();

            /* Showing or hiding a switch only lays out the card it's on; the row is placed by the window's layout, so it runs again. */
            this.PerformLayout();
            this.UpdateHoverText();
            this.UpdateTilePanel();

            if (isScene)
                this.ScheduleTileScene(0);
        }


        /* 2D, 2D numbers, 3D and around again. */
        private void CycleView()
        {
            if (this.view2DButton.Checked)
                this.viewNumbersButton.Checked = true;
            else if (this.viewNumbersButton.Checked)
                this.view3DButton.Checked = true;
            else
                this.view2DButton.Checked = true;
        }


        private void ToolButton_CheckedChanged(object sender, EventArgs e)
        {
            LightRadioButton button = sender as LightRadioButton;
            if (this.isUpdatingInterface || button == null || button.Checked == false)
                return;

            LightRadioButton[] toolButtons = this.GetToolButtons();
            this.SelectTool((Tool)Array.IndexOf(toolButtons, button));
        }


        /* In the order of Tool. */
        private LightRadioButton[] GetToolButtons()
        {
            return new LightRadioButton[] { this.toolStampButton, this.toolTypeButton, this.toolPathButton, this.toolDensityButton, this.toolNumberButton, this.toolSelectButton, this.toolCellButton, this.toolEyedropperButton };
        }


        private void SelectTool(Tool newTool)
        {
            this.tool = newTool;
            this.UpdateToolPanel();
        }


        private void SelectRealm(int newRealm)
        {
            this.realm = Math.Clamp(newRealm, 1, TileMap.MaximumRealm);
            this.UpdateToolPanel();
        }


        private void RotateBrush()
        {
            this.rotation = (this.rotation + 90) % 360;
            this.UpdateToolPanel();
        }


        /* The tool's brush list and only the settings it uses: rotation for paths, realm for stamps and Numbers, slot for Numbers. */
        private void UpdateToolPanel()
        {
            this.isUpdatingInterface = true;

            LightRadioButton[] toolButtons = this.GetToolButtons();
            toolButtons[(int)this.tool].Checked = true;


            this.brushBox.Items.Clear();
            int selectedBrush = 0;
            switch (this.tool)
            {
                case Tool.Stamp:
                    foreach (Stamp stamp in Stamps.All)
                        this.brushBox.Items.Add(T(stamp.NameKey));
                    selectedBrush = this.stampIndex;
                    break;

                case Tool.Type:
                    foreach (TileType type in brushTypes)
                        this.brushBox.Items.Add(T("Type" + type));
                    selectedBrush = Array.IndexOf(brushTypes, this.brushType);
                    break;

                case Tool.Path:
                    foreach (PathType path in brushPaths)
                        this.brushBox.Items.Add(T("Path" + path));
                    selectedBrush = Array.IndexOf(brushPaths, this.brushPath);
                    break;

                case Tool.Density:
                    foreach (Density density in brushDensities)
                        this.brushBox.Items.Add(T("Density" + density));
                    selectedBrush = Array.IndexOf(brushDensities, this.brushDensity);
                    break;

                case Tool.Cell:
                case Tool.Eyedropper:
                    break;
            }

            if (this.brushBox.Items.Count > 0)
                this.brushBox.SelectedIndex = Math.Max(0, selectedBrush);


            bool isStamp = this.tool == Tool.Stamp;
            bool isPath = this.tool == Tool.Path;
            bool isNumber = this.tool == Tool.Number;
            bool isCell = this.tool == Tool.Cell || this.tool == Tool.Eyedropper;

            bool isSelect = this.tool == Tool.Select;
            bool showVariants = isStamp && Stamps.HasVariants(Stamps.All[this.stampIndex]);
            this.brushLabel.Visible = isNumber == false && isSelect == false && isCell == false;
            this.brushBox.Visible = isNumber == false && isSelect == false && isCell == false;
            this.variantLabel.Visible = showVariants;
            this.variantBox.Visible = showVariants;
            this.selectHint.Visible = isSelect;
            this.brushHint.Visible = isStamp || isCell;
            this.rotationLabel.Visible = this.IsRotationShown();
            this.rotationBox.Visible = this.IsRotationShown();
            this.rotationHint.Visible = this.IsRotationShown() && this.HasRotationNote();
            this.realmLabel.Visible = isStamp || isNumber;
            this.realmBox.Visible = isStamp || isNumber;
            this.realmHint.Visible = isStamp || isNumber;
            this.slotLabel.Visible = isNumber;
            this.slotBox.Visible = isNumber;
            this.slotHint.Visible = isNumber;


            if (showVariants)
            {
                this.variantBox.Items.Clear();
                this.variantBox.Items.Add(T("StampAutoVariant"));
                List<TileInfo> variants = Stamps.GetVariantTiles(Stamps.All[this.stampIndex], this.realm, this.catalog);
                int selectedVariant = 0;
                for (int i = 0; i < variants.Count; i++)
                {
                    TileInfo tile = variants[i];
                    bool isOther = this.nativeTiles.Count > 0 && this.nativeTiles.Contains(tile.PackagePath) == false;
                    string origin = T(isOther ? "TileFromOtherMap" : "TileFromThisMap");
                    this.variantBox.Items.Add((isOther ? "◇ " : "") + tile.Name + "  ·  " + origin);
                    if (this.chosenVariantPath.Length > 0 && string.Equals(tile.PackagePath, this.chosenVariantPath, StringComparison.OrdinalIgnoreCase))
                        selectedVariant = i + 1;
                }

                if (selectedVariant == 0)
                    this.chosenVariantPath = "";
                if (this.variantBox.Items.Count > 0)
                    this.variantBox.SelectedIndex = selectedVariant;
            }

            if (isStamp)
            {
                StampRecipe recipe = this.GetStampRecipe();
                if (recipe.Type == TileType.None)
                {
                    this.brushHint.Text = T("StampClearHint");
                }
                else
                {
                    Size footprint = recipe.GetFootprint(this.rotation);
                    string hint = T("StampHint", T("Type" + recipe.Type), recipe.Slot, footprint.Width, footprint.Height, TileMap.GetNumberForSlot(this.realm, recipe.Slot));
                    if (recipe.Path != PathType.None)
                        hint += " · " + T("Path" + recipe.Path);
                    hint += Environment.NewLine + (recipe.Tile != null ? T("StampFromTile", recipe.Tile.Name) : T("StampGuessed"));
                    if (recipe.Tile != null && this.nativeTiles.Count > 0 && this.nativeTiles.Contains(recipe.Tile.PackagePath) == false)
                        hint += " · " + T("TileFromOtherMap");
                    this.brushHint.Text = hint;
                }
            }
            else if (this.tool == Tool.Eyedropper)
            {
                this.brushHint.Text = T("EyedropperHint");
            }
            else if (this.tool == Tool.Cell)
            {
                if (this.copiedCellPacked == null)
                {
                    this.brushHint.Text = T("CellBrushEmptyHint");
                }
                else
                {
                    List<string> parts = new List<string>();
                    parts.Add(T("Type" + this.copiedCellType));
                    parts.Add(this.copiedCellNumber > 0 ? T("NumberValue", this.copiedCellNumber) : T("CellTypeOnly"));
                    if (this.copiedCellPath != PathType.None || this.copiedCellRotation >= 0)
                        parts.Add(T("Path" + this.copiedCellPath) + (this.copiedCellRotation >= 0 ? " " + this.copiedCellRotation + "°" : ""));
                    if (this.copiedCellDensity != Density.Unspecified)
                        parts.Add(T("Density" + this.copiedCellDensity));
                    this.brushHint.Text = T("CellBrushHint", string.Join(" · ", parts));
                }
            }

            this.rotationBox.SelectedIndex = this.rotation / 90;
            this.rotationHint.Text = T(this.GetRotatedPath() == PathType.Crossroads ? "NoteRandomCrossroads" : "NoteRandomStraight");

            this.realmBox.SelectedIndex = this.realm - 1;
            Realm realmInfo = Realms.Find(this.realm);
            this.realmHint.Text = realmInfo == null ? T("RealmUnused") : (realmInfo.Maps.Length > 0 ? realmInfo.Maps : T("RealmNoMaps"));
            if (this.realm == TileMap.MaximumRealm)
                this.realmHint.Text += " " + T("RealmLastHint");

            /* The last realm only has slots 1 - 6, Numbers stop at 256. */
            int maximumSlot = TileMap.IsSlotAvailable(this.realm, TileMap.NumbersPerRealm) ? TileMap.NumbersPerRealm : TileMap.MaximumNumber - TileMap.GetNumberForSlot(this.realm, 0);
            this.slot = Math.Clamp(this.slot, 1, maximumSlot);
            this.slotBox.Maximum = maximumSlot;
            this.slotBox.Value = this.slot;
            this.slotHint.Text = T("SlotHint", TileMap.GetNumberForSlot(this.realm, this.slot));

            this.isUpdatingInterface = false;


            this.mapView.IsSelecting = this.tool == Tool.Select;
            Size brushSize = isStamp ? this.GetStampRecipe().GetFootprint(this.rotation) : new Size(1, 1);
            this.mapView.BrushWidth = brushSize.Width;
            this.mapView.BrushHeight = brushSize.Height;
            this.sceneView.IsSelecting = this.mapView.IsSelecting;
            this.sceneView.BrushWidth = this.mapView.BrushWidth;
            this.sceneView.BrushHeight = this.mapView.BrushHeight;
            this.PerformLayout();
        }


        /* The game turns straight paths and crossroads on its own, their brush says so. */
        private bool HasRotationNote()
        {
            PathType path = this.GetRotatedPath();
            return path == PathType.Straight || path == PathType.Crossroads;
        }


        /* The path the rotation turns: the Path brush's, or the one the stamp paints. None when the brush has nothing to turn. */
        private PathType GetRotatedPath()
        {
            if (this.tool == Tool.Path)
                return this.brushPath;

            return this.tool == Tool.Stamp ? this.GetStampRecipe().Path : PathType.None;
        }


        /* The rotation row: for paths, and for a stamp that paints one (a main building faces the way its path is turned). */
        private bool IsRotationShown()
        {
            return (this.tool == Tool.Path && this.brushPath != PathType.None) || (this.tool == Tool.Stamp && this.GetStampRecipe().Path != PathType.None);
        }


        /* What the current stamp paints in the current realm, from the game's tiles when they're loaded. */
        private StampRecipe GetStampRecipe()
        {
            TileInfo chosen = null;
            if (this.chosenVariantPath.Length > 0 && this.catalog != null)
                chosen = this.catalog.Tiles.FirstOrDefault(tile => string.Equals(tile.PackagePath, this.chosenVariantPath, StringComparison.OrdinalIgnoreCase));

            return Stamps.GetRecipe(Stamps.All[this.stampIndex], this.realm, this.catalog, chosen);
        }


        private void BrushBox_SelectedIndexChanged(object sender, EventArgs e)
        {
            int index = this.brushBox.SelectedIndex;
            if (this.isUpdatingInterface || index < 0)
                return;

            switch (this.tool)
            {
                case Tool.Stamp: this.stampIndex = index; break;
                case Tool.Type: this.brushType = brushTypes[index]; break;
                case Tool.Path: this.brushPath = brushPaths[index]; break;
                case Tool.Density: this.brushDensity = brushDensities[index]; break;
            }

            this.UpdateToolPanel();
        }


        private void VariantBox_SelectedIndexChanged(object sender, EventArgs e)
        {
            if (this.isUpdatingInterface || this.tool != Tool.Stamp)
                return;

            int index = this.variantBox.SelectedIndex;
            List<TileInfo> variants = Stamps.GetVariantTiles(Stamps.All[this.stampIndex], this.realm, this.catalog);
            if (index <= 0 || index - 1 >= variants.Count)
                this.chosenVariantPath = "";
            else
                this.chosenVariantPath = variants[index - 1].PackagePath;

            this.UpdateToolPanel();
        }


        private void RotationBox_SelectedIndexChanged(object sender, EventArgs e)
        {
            if (this.isUpdatingInterface || this.rotationBox.SelectedIndex < 0)
                return;

            this.rotation = this.rotationBox.SelectedIndex * 90;

            /* A turned stamp may lie the other way round. */
            this.UpdateToolPanel();
        }


        private void RealmBox_SelectedIndexChanged(object sender, EventArgs e)
        {
            if (this.isUpdatingInterface || this.realmBox.SelectedIndex < 0)
                return;

            this.SelectRealm(this.realmBox.SelectedIndex + 1);
        }


        private void SlotBox_ValueChanged(object sender, EventArgs e)
        {
            if (this.isUpdatingInterface)
                return;

            this.slot = (int)this.slotBox.Value;
            this.slotHint.Text = T("SlotHint", TileMap.GetNumberForSlot(this.realm, this.slot));
        }






        /*
            * Ctrl+Z / Ctrl+Y undo and redo, Ctrl+N, Ctrl+O and Ctrl+S start, import and export a map.
            * Without Ctrl: 1 - 5 pick a tool, R turns the path brush, V switches the view. While typing in a field, keys stay with the field.
        */
        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
            bool isTyping = this.IsTypingInText();
            bool isInList = this.IsFocusIn(typeof(TreeView)) || this.IsFocusIn(typeof(ListBox));
            Keys key = keyData & Keys.KeyCode;
            Keys modifiers = keyData & Keys.Modifiers;


            if (modifiers == Keys.Control)
            {
                switch (key)
                {
                    case Keys.Z when isTyping == false: this.Undo(); return true;
                    case Keys.Y when isTyping == false: this.Redo(); return true;
                    case Keys.N: this.NewMapButton_Click(this, EventArgs.Empty); return true;
                    case Keys.O: this.ImportButton_Click(this, EventArgs.Empty); return true;
                    case Keys.S: this.ExportProject(true); return true;
                }
            }

            if (modifiers == (Keys.Control | Keys.Shift) && key == Keys.Z && isTyping == false)
            {
                this.Redo();
                return true;
            }

            /* The template list finds templates by their first letters, single keys stay with it. */
            if (modifiers == Keys.None && isTyping == false && isInList == false && this.isWorking == false)
            {
                if (key >= Keys.D1 && key <= Keys.D8)
                {
                    this.SelectTool((Tool)(key - Keys.D1));
                    return true;
                }

                if (key >= Keys.NumPad1 && key <= Keys.NumPad8)
                {
                    this.SelectTool((Tool)(key - Keys.NumPad1));
                    return true;
                }

                if (key == Keys.R)
                {
                    this.RotateBrush();
                    return true;
                }

                if (key == Keys.V)
                {
                    this.CycleView();
                    return true;
                }

                if (key == Keys.F && this.sceneView.Visible)
                {
                    this.freeCameraBox.Checked = this.freeCameraBox.Checked == false;
                    return true;
                }

                if (key == Keys.Escape && (this.selectedCell.X >= 0 || this.selectedCells.Count > 0))
                {
                    this.ClearSelection();
                    return true;
                }
            }

            return base.ProcessCmdKey(ref msg, keyData);
        }


        /* A text box or an editable combo box has the keyboard. */
        private bool IsTypingInText()
        {
            for (Control current = this.GetFocusedControl(); current != null; current = current.Parent)
            {
                if (current is TextBoxBase || current is LightInputHost || (current is LightComboBox && ((LightComboBox)current).IsEditable))
                    return true;
            }

            return false;
        }


        private bool IsFocusIn(Type controlType)
        {
            for (Control current = this.GetFocusedControl(); current != null; current = current.Parent)
            {
                if (controlType.IsInstanceOfType(current))
                    return true;
            }

            return false;
        }


        private Control GetFocusedControl()
        {
            Control focused = this.ActiveControl;
            while (focused is ContainerControl && ((ContainerControl)focused).ActiveControl != null)
                focused = ((ContainerControl)focused).ActiveControl;

            return focused;
        }






        /* Everything that reads the archives or the map is locked while archives load or a template is read. */
        private void SetBusy(bool busy)
        {
            this.isWorking = busy;

            foreach (Control control in new Control[] { this.paksBox, this.paksBrowseButton, this.engineBox, this.aesBox, this.mappingsBox, this.mappingsBrowseButton, this.templateTree, this.templateSearchBox, this.newMapButton, this.importButton })
                control.Enabled = busy == false;

            this.UpdateLoadButton();
            this.UpdateMapInterface();
            this.UseWaitCursor = busy;
        }


        private void SetStatus(InfoBarSeverity severity, string message)
        {
            if (this.InvokeRequired)
            {
                this.BeginInvoke(new Action(() => this.SetStatus(severity, message)));
                return;
            }

            this.statusBar.Severity = severity;
            this.statusBar.Message = message;
        }


        /* Progress notes from the archive loader, which may run on another thread. */
        private void Log(string message)
        {
            this.SetStatus(InfoBarSeverity.Informational, message);
        }


        private void ShowError(string message)
        {
            LightMessageBox.Show(this, message, T("ErrorTitle"), MessageBoxButtons.OK, MessageBoxIcon.Error);
        }


        /* Sees Ctrl go down and up whichever control has the keyboard, before that control does. */
        private sealed class ModifierWatcher : IMessageFilter
        {
            private const int WM_KEYDOWN = 0x0100;
            private const int WM_KEYUP = 0x0101;
            private const int WM_SYSKEYDOWN = 0x0104;
            private const int WM_SYSKEYUP = 0x0105;

            private readonly Action changed;


            public ModifierWatcher(Action changed)
            {
                this.changed = changed;
            }


            public bool PreFilterMessage(ref Message message)
            {
                bool isKey = message.Msg == WM_KEYDOWN || message.Msg == WM_KEYUP || message.Msg == WM_SYSKEYDOWN || message.Msg == WM_SYSKEYUP;
                if (isKey && ((Keys)(int)message.WParam.ToInt64() & Keys.KeyCode) == Keys.ControlKey)
                    this.changed();

                return false;
            }
        }
    }
}
