using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Drawing;
using System.Linq;
using System.Numerics;
using System.Windows.Forms;

using LightWinUI3;






namespace DBDProceduralPlanner
{
    /* Inspect turns the camera around a point on the ground; Free flies it like a game camera, with WASD and the mouse. */
    public enum SceneCameraMode
    {
        Inspect,
        Free
    }






    /*
        * The 3D view: the map's block-out drawn with OpenGL, looked at from an orbiting camera, with the game's own tiles on the cells they were picked for.
        * Inspect camera: left drag turns the camera around the map, right or middle drag moves it, the wheel zooms.
        * Free camera: W, A, S, D move, Q and E go down and up, Shift is faster, a drag with any button looks around, the wheel sets the speed.
        * A left click paints the brush like in 2D, centered on the mouse; Ctrl + click (or any click with the Select tool) selects the cell.
        * A press only becomes a click when the mouse barely moved, so turning the camera never paints. A double click looks at the whole map again.
    */
    [ToolboxItem(false)]
    public class SceneView : Control
    {
        private const float fieldOfView = 45f;
        private const float nearPlane = 0.05f;
        private const float farPlane = 1000f;
        private const float minimumPitch = 0.12f;
        private const float maximumPitch = 1.53f;

        /* Spawn markers in cells (16 m): a pin about 2.4 m high with a diamond 0.7 m across on top. */
        private const float markerHeight = 0.15f;
        private const float markerRadius = 0.022f;

        private TileMap map = null;
        private TileScene tiles = null;
        private string emptyText = "";
        private string unavailableText = "";

        private IntPtr deviceContext = IntPtr.Zero;
        private IntPtr renderContext = IntPtr.Zero;
        private bool isAvailable = false;
        private bool isSceneDirty = true;
        private uint sceneLists = 0;
        private Color clearColor = Color.Black;

        /* One display list per mesh of the tiles, and one that places them all; made again only when the tiles change. */
        private readonly Dictionary<MeshGeometry, uint> meshLists = new Dictionary<MeshGeometry, uint>();
        private uint tilesList = 0;
        private TileScene compiledTiles = null;

        /* The spawn markers, drawn solid and once more faintly through whatever hides them. */
        private uint spawnLists = 0;
        private bool isSpawnDirty = true;
        private readonly HashSet<SpawnKind> visibleSpawnKinds = new HashSet<SpawnKind>(SpawnKinds.All.Where(SpawnKinds.IsShownByDefault));

        private float yaw = 0.5f;
        private float pitch = 0.9f;
        private float distance = 10f;
        private Vector2 target = Vector2.Zero;
        private int cameraMapWidth = 0;
        private int cameraMapHeight = 0;

        /* The free camera: where it is, which way it looks (the same angles as the orbit, pitch above 0 looks down), cells per second. */
        private SceneCameraMode cameraMode = SceneCameraMode.Inspect;
        private Vector3 freePosition = Vector3.Zero;

        /* How far below the ground the free camera may go, in cells (16 m each). */
        private const float minimumFreeHeight = -3f;
        private float freeYaw = 0.5f;
        private float freePitch = 0.9f;
        private float freeSpeed = 2f;
        private readonly HashSet<Keys> heldKeys = new HashSet<Keys>();
        private readonly Timer flightTimer = new Timer();
        private readonly Stopwatch flightClock = new Stopwatch();

        private MouseButtons dragButton = MouseButtons.None;
        private Point lastMouse = Point.Empty;
        private Point pressPoint = Point.Empty;
        private Rectangle selection = Rectangle.Empty;

        /* The brush: its footprint is drawn under the mouse and painted by a click, centered on where the mouse meets the ground. */
        private int brushWidth = 1;
        private int brushHeight = 1;
        private bool isSelecting = false;
        private bool isControlHeld = false;
        private Vector2 mouseGround = new Vector2(-1f, -1f);

        /* The clock and the cardinal directions around the map, one texture of text each, drawn over everything. */
        private bool isCompassShown = false;
        private List<CompassMark> compassMarks = new List<CompassMark>();
        private readonly List<uint> compassTextures = new List<uint>();
        private readonly List<Size> compassSizes = new List<Size>();
        private bool isCompassDirty = true;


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
                this.InvalidateScene();
            }
        }


        [Category("Behavior")]
        [Description("The game's tiles picked for the map, drawn instead of the block-out on the cells they cover. Null draws the block-out only.")]
        [Browsable(false)]
        [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
        public TileScene Tiles
        {
            get { return this.tiles; }
            set
            {
                this.tiles = value;
                this.InvalidateScene();
            }
        }


        [Category("Behavior")]
        [Description("The kinds of spawn points marked on the tiles.")]
        [Browsable(false)]
        [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
        public IEnumerable<SpawnKind> VisibleSpawnKinds
        {
            get { return this.visibleSpawnKinds; }
            set
            {
                this.visibleSpawnKinds.Clear();
                if (value != null)
                    this.visibleSpawnKinds.UnionWith(value);

                this.isSpawnDirty = true;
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


        [Category("Appearance")]
        [Description("Text shown when OpenGL can't be started on this computer.")]
        [DefaultValue("")]
        [Localizable(true)]
        public string UnavailableText
        {
            get { return this.unavailableText; }
            set
            {
                this.unavailableText = value ?? "";
                this.Invalidate();
            }
        }


        /* The cell under the mouse on the ground, -1 when there's none. */
        [Browsable(false)]
        public int HoverX { get; private set; } = -1;

        [Browsable(false)]
        public int HoverY { get; private set; } = -1;


        /* The selected cells, as a rectangle of cells; empty when nothing is selected. */
        [Category("Behavior")]
        [Description("The cells drawn as selected, a rectangle of cells. Empty selects nothing.")]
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


        [Category("Appearance")]
        [Description("Width in cells of the brush footprint drawn under the mouse and painted by a click.")]
        [DefaultValue(1)]
        public int BrushWidth
        {
            get { return this.brushWidth; }
            set
            {
                this.brushWidth = Math.Max(1, value);
                this.Invalidate();
            }
        }


        [Category("Appearance")]
        [Description("Height in cells of the brush footprint drawn under the mouse and painted by a click.")]
        [DefaultValue(1)]
        public int BrushHeight
        {
            get { return this.brushHeight; }
            set
            {
                this.brushHeight = Math.Max(1, value);
                this.Invalidate();
            }
        }


        [Category("Behavior")]
        [Description("Whether a click selects the cell instead of painting it. Ctrl + click always selects.")]
        [DefaultValue(false)]
        public bool IsSelecting
        {
            get { return this.isSelecting; }
            set
            {
                this.isSelecting = value;
                this.Invalidate();
            }
        }


        [Category("Appearance")]
        [Description("Draws the hours of the clock and the cardinal directions around the map, over everything, 12 o'clock and north being north.")]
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
                this.isCompassDirty = true;
                this.Invalidate();
            }
        }


        [Category("Behavior")]
        [Description("Inspect turns the camera around a point on the ground, Free flies it with W, A, S, D and the mouse.")]
        [DefaultValue(SceneCameraMode.Inspect)]
        public SceneCameraMode CameraMode
        {
            get { return this.cameraMode; }
            set
            {
                if (this.cameraMode == value)
                    return;

                /* The view stays where it is: the free camera starts at the orbit's eye, the orbit turns around the ground point the free camera looks at. */
                if (value == SceneCameraMode.Free)
                    this.CopyOrbitToFree();
                else
                    this.CopyFreeToOrbit();

                this.cameraMode = value;
                this.heldKeys.Clear();
                this.flightTimer.Stop();
                this.Invalidate();
            }
        }


        [Category("Mouse")]
        [Description("The mouse went over another cell of the ground, or off the map.")]
        public event EventHandler HoverChanged;


        [Category("Mouse")]
        [Description("A click that selects: Ctrl + left click, or a left click with the Select tool. The cell under the mouse, or -1, -1 off the map.")]
        public event EventHandler<MapCellEventArgs> CellClicked;


        [Category("Mouse")]
        [Description("A left click that paints: the top-left cell of the brush footprint, centered on the mouse and kept inside the map.")]
        public event EventHandler<MapCellEventArgs> CellPainted;


        public SceneView()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.Opaque | ControlStyles.ResizeRedraw | ControlStyles.Selectable, true);
            SetStyle(ControlStyles.OptimizedDoubleBuffer, false);
            this.TabStop = false;
            Theme.Changed += Theme_Changed;

            this.flightTimer.Interval = 15;
            this.flightTimer.Tick += FlightTimer_Tick;
        }


        /* OpenGL needs the window to keep its own device context. */
        protected override CreateParams CreateParams
        {
            get
            {
                const int ownDeviceContext = 0x0020;

                CreateParams parameters = base.CreateParams;
                parameters.ClassStyle |= ownDeviceContext;
                return parameters;
            }
        }


        /* Marks the scene for rebuilding, e.g. after the map was edited. */
        public void InvalidateScene()
        {
            this.isSceneDirty = true;
            this.Invalidate();
        }


        /* Looks at the whole map from the south, a little to the side. */
        public void ResetCamera()
        {
            int width = this.map == null ? 1 : this.map.Width;
            int height = this.map == null ? 1 : this.map.Height;

            this.yaw = 0.45f;
            this.pitch = 0.95f;
            this.distance = Math.Max(width, height) * 1.35f + 2f;
            this.target = new Vector2(width / 2f, height / 2f);
            this.cameraMapWidth = width;
            this.cameraMapHeight = height;

            if (this.cameraMode == SceneCameraMode.Free)
                this.CopyOrbitToFree();

            this.Invalidate();
        }


        private void CopyOrbitToFree()
        {
            this.freePosition = this.GetOrbitEye();
            this.freeYaw = this.yaw;
            this.freePitch = this.pitch;
        }


        private void CopyFreeToOrbit()
        {
            Vector3 forward = this.GetForward();
            this.yaw = this.freeYaw;
            this.pitch = Math.Clamp(this.freePitch, minimumPitch, maximumPitch);

            /* Looking at the ground: orbit around where the view meets it. Looking up: around a point a little ahead. */
            float reach = forward.Y < -0.05f && this.freePosition.Y > 0f ? -this.freePosition.Y / forward.Y : 8f;
            Vector3 ground = this.freePosition + forward * reach;
            this.target = new Vector2(ground.X, ground.Z);
            this.distance = Math.Clamp(Vector3.Distance(this.freePosition, new Vector3(ground.X, 0f, ground.Z)), 1.5f, 300f);
        }


        private void Theme_Changed(object sender, EventArgs e)
        {
            this.isCompassDirty = true;
            this.InvalidateScene();
        }






        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);

            if (this.IsDesignMode() == false)
                this.isAvailable = this.CreateRenderContext();
        }


        /* The clock's text is drawn into textures at the screen's scale: on another scale it's drawn again. */
        protected override void OnDpiChangedAfterParent(EventArgs e)
        {
            base.OnDpiChangedAfterParent(e);
            this.isCompassDirty = true;
            this.Invalidate();
        }


        protected override void OnHandleDestroyed(EventArgs e)
        {
            this.DestroyRenderContext();
            base.OnHandleDestroyed(e);
        }


        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                Theme.Changed -= Theme_Changed;
                this.flightTimer.Dispose();
            }

            base.Dispose(disposing);
        }


        private bool IsDesignMode()
        {
            return this.DesignMode || LicenseManager.UsageMode == LicenseUsageMode.Designtime;
        }


        private bool CreateRenderContext()
        {
            try
            {
                /* gdi32 picks pixel formats through opengl32, which has to be loaded first. */
                OpenGL.LoadLibrary("opengl32.dll");

                this.deviceContext = OpenGL.GetDC(this.Handle);
                if (this.deviceContext == IntPtr.Zero)
                    return false;


                OpenGL.PixelFormatDescriptor descriptor = new OpenGL.PixelFormatDescriptor();
                descriptor.Size = 40;
                descriptor.Version = 1;
                descriptor.Flags = OpenGL.DrawToWindow | OpenGL.SupportOpenGL | OpenGL.DoubleBuffer;
                descriptor.PixelType = OpenGL.TypeRgba;
                descriptor.ColorBits = 32;
                descriptor.DepthBits = 24;
                descriptor.LayerType = OpenGL.MainPlane;

                int format = OpenGL.ChoosePixelFormat(this.deviceContext, ref descriptor);
                if (format == 0 || OpenGL.SetPixelFormat(this.deviceContext, format, ref descriptor) == false)
                    return false;

                this.renderContext = OpenGL.wglCreateContext(this.deviceContext);
                return this.renderContext != IntPtr.Zero;
            }
            catch (Exception)
            {
                /* No opengl32.dll or no driver: the view says so instead of drawing. */
                return false;
            }
        }


        private void DestroyRenderContext()
        {
            if (this.renderContext != IntPtr.Zero)
            {
                if (OpenGL.wglMakeCurrent(this.deviceContext, this.renderContext))
                {
                    if (this.sceneLists != 0)
                        OpenGL.glDeleteLists(this.sceneLists, 3);

                    this.DeleteTileLists();
                    if (this.spawnLists != 0)
                        OpenGL.glDeleteLists(this.spawnLists, 2);

                    this.DeleteCompassTextures();
                }

                OpenGL.wglMakeCurrent(IntPtr.Zero, IntPtr.Zero);
                OpenGL.wglDeleteContext(this.renderContext);
                this.renderContext = IntPtr.Zero;
            }

            if (this.deviceContext != IntPtr.Zero)
            {
                OpenGL.ReleaseDC(this.Handle, this.deviceContext);
                this.deviceContext = IntPtr.Zero;
            }

            this.sceneLists = 0;
            this.meshLists.Clear();
            this.tilesList = 0;
            this.compiledTiles = null;
            this.spawnLists = 0;
            this.compassTextures.Clear();
            this.compassSizes.Clear();
            this.isCompassDirty = true;
            this.isSpawnDirty = true;
            this.isSceneDirty = true;
            this.isAvailable = false;
        }






        protected override void OnPaint(PaintEventArgs e)
        {
            Color surface = Rendering.GetSurfaceColor(this.Parent ?? this);

            if (this.isAvailable == false || this.map == null || OpenGL.wglMakeCurrent(this.deviceContext, this.renderContext) == false)
            {
                string text = this.map == null || this.IsDesignMode() ? this.emptyText : this.unavailableText;
                using (SolidBrush backgroundBrush = new SolidBrush(surface))
                {
                    e.Graphics.FillRectangle(backgroundBrush, this.ClientRectangle);
                }

                Rendering.DrawText(e.Graphics, text, Typography.GetFont(TextStyle.Body), this.ClientRectangle, Theme.Palette.TextSecondary, surface, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.WordBreak);
                return;
            }


            if (this.cameraMapWidth != this.map.Width || this.cameraMapHeight != this.map.Height)
                this.ResetCamera();

            if (this.isSceneDirty || surface.ToArgb() != this.clearColor.ToArgb())
            {
                this.clearColor = surface;
                this.BuildScene();
            }

            this.Render();
            OpenGL.SwapBuffers(this.deviceContext);
        }


        /* The scene in three display lists: opaque triangles, see-through triangles and lines, compiled once per change. */
        private void BuildScene()
        {
            Color ground = TileColors.Blend(this.clearColor, Theme.Palette.TextPrimary, 0.06f);
            Color grid = TileColors.WithAlpha(Theme.Palette.TextPrimary, 0.18f);
            TileScene currentTiles = this.GetCurrentTiles();
            SceneGeometry geometry = new SceneBuilder(this.map, TileColors.Current, ground, grid, currentTiles == null ? null : currentTiles.CoveredCells).Build();

            if (this.sceneLists == 0)
                this.sceneLists = OpenGL.glGenLists(3);


            OpenGL.glNewList(this.sceneLists, OpenGL.Compile);
            EmitTriangles(geometry.OpaqueTriangles);
            OpenGL.glEndList();

            OpenGL.glNewList(this.sceneLists + 1, OpenGL.Compile);
            EmitTriangles(geometry.TransparentTriangles);
            OpenGL.glEndList();

            OpenGL.glNewList(this.sceneLists + 2, OpenGL.Compile);
            OpenGL.glBegin(OpenGL.Lines);
            for (int i = 0; i + 7 <= geometry.Lines.Count; i += 7)
            {
                OpenGL.glColor4f(geometry.Lines[i + 3], geometry.Lines[i + 4], geometry.Lines[i + 5], geometry.Lines[i + 6]);
                OpenGL.glVertex3f(geometry.Lines[i], geometry.Lines[i + 1], geometry.Lines[i + 2]);
            }
            OpenGL.glEnd();
            OpenGL.glEndList();

            if (currentTiles != this.compiledTiles)
            {
                this.CompileTiles(currentTiles);
                this.isSpawnDirty = true;
            }

            this.isSceneDirty = false;
        }


        /* A small diamond on a pin over every spawn point of a shown kind. */
        private void CompileSpawns()
        {
            if (this.spawnLists == 0)
                this.spawnLists = OpenGL.glGenLists(2);

            List<SpawnPoint> spawns = this.compiledTiles == null ? new List<SpawnPoint>() : this.compiledTiles.Spawns.Where(spawn => this.visibleSpawnKinds.Contains(spawn.Kind)).ToList();

            for (int pass = 0; pass < 2; pass++)
            {
                float alpha = pass == 0 ? 1f : 0.35f;
                OpenGL.glNewList(this.spawnLists + (uint)pass, OpenGL.Compile);

                /* The stand-in models only in the solid pass: seen through trees they'd be clutter, the faint markers are enough. */
                if (pass == 0)
                {
                    foreach (SpawnPoint spawn in spawns)
                    {
                        Matrix4x4 m = spawn.ModelOffset * spawn.Transform;
                        OpenGL.glPushMatrix();
                        OpenGL.glMultMatrixf(new float[] { m.M11, m.M12, m.M13, m.M14, m.M21, m.M22, m.M23, m.M24, m.M31, m.M32, m.M33, m.M34, m.M41, m.M42, m.M43, m.M44 });
                        OpenGL.glBegin(OpenGL.Triangles);
                        SpawnModels.Emit(spawn.Kind);
                        OpenGL.glEnd();
                        OpenGL.glPopMatrix();
                    }
                }

                OpenGL.glNormal3f(0f, 1f, 0f);
                OpenGL.glBegin(OpenGL.Lines);
                foreach (SpawnPoint spawn in spawns)
                {
                    Color color = SpawnKinds.GetColor(spawn.Kind);
                    OpenGL.glColor4f(color.R / 255f, color.G / 255f, color.B / 255f, alpha);
                    OpenGL.glVertex3f(spawn.Position.X, spawn.Position.Y + GetMarkerBase(spawn.Kind), spawn.Position.Z);
                    OpenGL.glVertex3f(spawn.Position.X, spawn.Position.Y + GetMarkerHeight(spawn.Kind), spawn.Position.Z);
                }
                OpenGL.glEnd();

                OpenGL.glBegin(OpenGL.Triangles);
                foreach (SpawnPoint spawn in spawns)
                {
                    Color color = SpawnKinds.GetColor(spawn.Kind);
                    OpenGL.glColor4f(color.R / 255f, color.G / 255f, color.B / 255f, alpha);
                    EmitDiamond(new Vector3(spawn.Position.X, spawn.Position.Y + GetMarkerHeight(spawn.Kind), spawn.Position.Z), markerRadius);
                }
                OpenGL.glEnd();

                OpenGL.glEndList();
            }

            this.isSpawnDirty = false;
        }


        /* The pin starts on top of the stand-in model and the diamond floats a little above it, never lower than the plain marker height. */
        private static float GetMarkerBase(SpawnKind kind)
        {
            return SpawnModels.GetHeight(kind) * 100f / TileSceneBuilder.CellSize;
        }


        private static float GetMarkerHeight(SpawnKind kind)
        {
            return Math.Max(markerHeight, GetMarkerBase(kind) + markerHeight * 0.6f);
        }


        /* Eight triangles around a center: top and bottom points, four around the middle. */
        private static void EmitDiamond(Vector3 center, float radius)
        {
            Vector3[] middle = new Vector3[]
            {
                center + new Vector3(radius, 0f, 0f),
                center + new Vector3(0f, 0f, radius),
                center + new Vector3(-radius, 0f, 0f),
                center + new Vector3(0f, 0f, -radius)
            };
            Vector3 top = center + new Vector3(0f, radius * 1.4f, 0f);
            Vector3 bottom = center - new Vector3(0f, radius * 1.4f, 0f);

            for (int i = 0; i < 4; i++)
            {
                Vector3 a = middle[i];
                Vector3 b = middle[(i + 1) % 4];
                EmitFace(top, b, a);
                EmitFace(bottom, a, b);
            }
        }


        private static void EmitFace(Vector3 a, Vector3 b, Vector3 c)
        {
            Vector3 normal = Vector3.Normalize(Vector3.Cross(b - a, c - a));
            OpenGL.glNormal3f(normal.X, normal.Y, normal.Z);
            OpenGL.glVertex3f(a.X, a.Y, a.Z);
            OpenGL.glVertex3f(b.X, b.Y, b.Z);
            OpenGL.glVertex3f(c.X, c.Y, c.Z);
        }


        /* Tiles made for another map (the map was edited since) aren't drawn: the block-out shows until the new ones are ready. */
        private TileScene GetCurrentTiles()
        {
            return this.tiles != null && this.tiles.Map == this.map && this.tiles.CoveredCells.Length == this.map.Width * this.map.Height ? this.tiles : null;
        }


        private void CompileTiles(TileScene scene)
        {
            this.DeleteTileLists();
            this.compiledTiles = scene;
            if (scene == null || scene.Instances.Count == 0)
                return;


            foreach (MeshGeometry mesh in scene.Meshes)
            {
                uint list = OpenGL.glGenLists(1);
                OpenGL.glNewList(list, OpenGL.Compile);
                OpenGL.glColor4f(mesh.Color.R / 255f, mesh.Color.G / 255f, mesh.Color.B / 255f, 1f);
                OpenGL.glBegin(OpenGL.Triangles);
                foreach (int index in mesh.Indices)
                {
                    OpenGL.glNormal3f(mesh.Normals[index * 3], mesh.Normals[index * 3 + 1], mesh.Normals[index * 3 + 2]);
                    OpenGL.glVertex3f(mesh.Positions[index * 3], mesh.Positions[index * 3 + 1], mesh.Positions[index * 3 + 2]);
                }
                OpenGL.glEnd();
                OpenGL.glEndList();
                this.meshLists[mesh] = list;
            }


            /* System.Numerics matrices use row vectors; laid out row by row they are exactly the column-major matrix OpenGL expects. */
            this.tilesList = OpenGL.glGenLists(1);
            OpenGL.glNewList(this.tilesList, OpenGL.Compile);
            foreach (MeshInstance instance in scene.Instances)
            {
                Matrix4x4 m = instance.Transform;
                OpenGL.glPushMatrix();
                OpenGL.glMultMatrixf(new float[] { m.M11, m.M12, m.M13, m.M14, m.M21, m.M22, m.M23, m.M24, m.M31, m.M32, m.M33, m.M34, m.M41, m.M42, m.M43, m.M44 });
                OpenGL.glCallList(this.meshLists[instance.Mesh]);
                OpenGL.glPopMatrix();
            }
            OpenGL.glEndList();
        }


        private void DeleteTileLists()
        {
            foreach (uint list in this.meshLists.Values)
                OpenGL.glDeleteLists(list, 1);

            if (this.tilesList != 0)
                OpenGL.glDeleteLists(this.tilesList, 1);

            this.meshLists.Clear();
            this.tilesList = 0;
            this.compiledTiles = null;
        }


        private static void EmitTriangles(List<float> vertices)
        {
            OpenGL.glBegin(OpenGL.Triangles);
            for (int i = 0; i + SceneGeometry.Stride <= vertices.Count; i += SceneGeometry.Stride)
            {
                OpenGL.glNormal3f(vertices[i + 3], vertices[i + 4], vertices[i + 5]);
                OpenGL.glColor4f(vertices[i + 6], vertices[i + 7], vertices[i + 8], vertices[i + 9]);
                OpenGL.glVertex3f(vertices[i], vertices[i + 1], vertices[i + 2]);
            }
            OpenGL.glEnd();
        }


        private void Render()
        {
            int width = Math.Max(1, this.ClientSize.Width);
            int height = Math.Max(1, this.ClientSize.Height);

            OpenGL.glViewport(0, 0, width, height);
            OpenGL.glClearColor(this.clearColor.R / 255f, this.clearColor.G / 255f, this.clearColor.B / 255f, 1f);
            OpenGL.glClear(OpenGL.ColorBufferBit | OpenGL.DepthBufferBit);

            OpenGL.glMatrixMode(OpenGL.Projection);
            OpenGL.glLoadMatrixf(CreatePerspective(fieldOfView, width / (float)height, nearPlane, farPlane));

            Vector3 eye = this.GetEye();
            OpenGL.glMatrixMode(OpenGL.ModelView);
            OpenGL.glLoadMatrixf(CreateLookAt(eye, eye + this.GetForward(), Vector3.UnitY));


            /* One sun from the south-east, plus soft light from everywhere; both sides of every face are lit. */
            OpenGL.glEnable(OpenGL.DepthTest);
            OpenGL.glDepthFunc(OpenGL.LessOrEqual);
            OpenGL.glDisable(OpenGL.CullFace);
            OpenGL.glShadeModel(OpenGL.Smooth);
            OpenGL.glEnable(OpenGL.Normalize);
            OpenGL.glEnable(OpenGL.Lighting);
            OpenGL.glEnable(OpenGL.Light0);
            OpenGL.glLightModelfv(OpenGL.LightModelAmbient, new float[] { 0.38f, 0.38f, 0.40f, 1f });
            OpenGL.glLightModelfv(OpenGL.LightModelTwoSide, new float[] { 1f });
            OpenGL.glLightfv(OpenGL.Light0, OpenGL.Position, new float[] { 0.45f, 1f, 0.6f, 0f });
            OpenGL.glLightfv(OpenGL.Light0, OpenGL.Diffuse, new float[] { 0.72f, 0.70f, 0.66f, 1f });
            OpenGL.glLightfv(OpenGL.Light0, OpenGL.Ambient, new float[] { 0f, 0f, 0f, 1f });
            OpenGL.glEnable(OpenGL.ColorMaterial);
            OpenGL.glColorMaterial(OpenGL.FrontAndBack, OpenGL.AmbientAndDiffuse);

            OpenGL.glEnable(OpenGL.PolygonOffsetFill);
            OpenGL.glPolygonOffset(1f, 1f);
            OpenGL.glCallList(this.sceneLists);
            OpenGL.glDisable(OpenGL.PolygonOffsetFill);

            /* The tiles' normals were turned to face outwards, so only that side is lit, whichever way the mirrored axes wind the faces. */
            if (this.tilesList != 0)
            {
                OpenGL.glLightModelfv(OpenGL.LightModelTwoSide, new float[] { 0f });
                OpenGL.glCallList(this.tilesList);
                OpenGL.glLightModelfv(OpenGL.LightModelTwoSide, new float[] { 1f });
            }


            /* Lines and the hovered cell without lighting, then see-through blocks last without writing depth. */
            OpenGL.glDisable(OpenGL.Lighting);
            OpenGL.glEnable(OpenGL.Blend);
            OpenGL.glBlendFunc(OpenGL.SourceAlpha, OpenGL.OneMinusSourceAlpha);
            OpenGL.glEnable(OpenGL.LineSmooth);
            OpenGL.glLineWidth(1f);
            OpenGL.glCallList(this.sceneLists + 2);
            this.DrawHover();

            OpenGL.glEnable(OpenGL.Lighting);
            OpenGL.glDepthMask(0);
            OpenGL.glCallList(this.sceneLists + 1);
            OpenGL.glDepthMask(1);

            this.DrawSelection();

            /* Spawn markers last: solid where they can be seen, faint through trees and roofs. */
            if (this.isSpawnDirty)
                this.CompileSpawns();

            OpenGL.glLightModelfv(OpenGL.LightModelTwoSide, new float[] { 0f });
            OpenGL.glLineWidth(2f);
            OpenGL.glCallList(this.spawnLists);
            OpenGL.glDisable(OpenGL.DepthTest);
            OpenGL.glCallList(this.spawnLists + 1);
            OpenGL.glEnable(OpenGL.DepthTest);
            OpenGL.glLineWidth(1f);
            OpenGL.glLightModelfv(OpenGL.LightModelTwoSide, new float[] { 1f });

            this.DrawCompass(width, height);
            OpenGL.glDisable(OpenGL.Blend);
        }


        /* Text in a texture once, with a soft halo of the background around it so it reads over tiles and ground alike. */
        private void CompileCompass()
        {
            this.DeleteCompassTextures();
            this.isCompassDirty = false;

            Color halo = this.clearColor;
            foreach (CompassMark mark in this.compassMarks)
            {
                Font font = Typography.GetFont(mark.IsCardinal ? TextStyle.Subtitle : TextStyle.BodyStrong);
                Color color = mark.IsCardinal ? Theme.Palette.AccentDefault : Theme.Palette.TextPrimary;
                Size textSize = TextRenderer.MeasureText(mark.Text, font, Size.Empty, TextFormatFlags.NoPadding);
                int padding = (int)Math.Ceiling(4 * this.DeviceDpi / 96f);
                int width = NextPowerOfTwo(textSize.Width + padding * 2);
                int height = NextPowerOfTwo(textSize.Height + padding * 2);

                byte[] pixels = new byte[width * height * 4];
                using (Bitmap bitmap = new Bitmap(width, height, System.Drawing.Imaging.PixelFormat.Format32bppArgb))
                {
                    using (Graphics graphics = Graphics.FromImage(bitmap))
                    using (System.Drawing.Drawing2D.GraphicsPath path = new System.Drawing.Drawing2D.GraphicsPath())
                    using (Pen haloPen = new Pen(Color.FromArgb(220, halo), padding * 1.4f))
                    using (SolidBrush textBrush = new SolidBrush(color))
                    using (StringFormat format = new StringFormat(StringFormat.GenericTypographic))
                    {
                        graphics.Clear(Color.Transparent);
                        graphics.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
                        format.Alignment = StringAlignment.Center;
                        format.LineAlignment = StringAlignment.Center;

                        /*
                            * The size TextRenderer gives the text (the 2D view's labels), turned from a line height into the em size the path
                            * takes: a bitmap's own DPI is always 96, so it would stay the same size whatever the screen's scale.
                        */
                        float emSize = textSize.Height * font.FontFamily.GetEmHeight(font.Style) / (float)Math.Max(1, font.FontFamily.GetLineSpacing(font.Style));
                        path.AddString(mark.Text, font.FontFamily, (int)font.Style, emSize, new RectangleF(0, 0, width, height), format);
                        haloPen.LineJoin = System.Drawing.Drawing2D.LineJoin.Round;
                        graphics.DrawPath(haloPen, path);
                        graphics.FillPath(textBrush, path);
                    }

                    for (int y = 0; y < height; y++)
                    {
                        for (int x = 0; x < width; x++)
                        {
                            Color pixel = bitmap.GetPixel(x, y);
                            int index = (y * width + x) * 4;
                            pixels[index] = pixel.R;
                            pixels[index + 1] = pixel.G;
                            pixels[index + 2] = pixel.B;
                            pixels[index + 3] = pixel.A;
                        }
                    }
                }

                uint[] texture = new uint[1];
                OpenGL.glGenTextures(1, texture);
                OpenGL.glBindTexture(OpenGL.Texture2D, texture[0]);
                OpenGL.glTexParameteri(OpenGL.Texture2D, OpenGL.TextureMinFilter, OpenGL.Linear);
                OpenGL.glTexParameteri(OpenGL.Texture2D, OpenGL.TextureMagFilter, OpenGL.Linear);
                OpenGL.glTexParameteri(OpenGL.Texture2D, OpenGL.TextureWrapS, OpenGL.Clamp);
                OpenGL.glTexParameteri(OpenGL.Texture2D, OpenGL.TextureWrapT, OpenGL.Clamp);
                OpenGL.glPixelStorei(OpenGL.UnpackAlignment, 1);
                OpenGL.glTexImage2D(OpenGL.Texture2D, 0, (int)OpenGL.Rgba, width, height, 0, OpenGL.Rgba, OpenGL.UnsignedByte, pixels);
                OpenGL.glBindTexture(OpenGL.Texture2D, 0);

                this.compassTextures.Add(texture[0]);
                this.compassSizes.Add(new Size(width, height));
            }
        }


        private void DeleteCompassTextures()
        {
            if (this.compassTextures.Count > 0)
                OpenGL.glDeleteTextures(this.compassTextures.Count, this.compassTextures.ToArray());

            this.compassTextures.Clear();
            this.compassSizes.Clear();
        }


        /* Old drivers only take textures whose sides are powers of two. */
        private static int NextPowerOfTwo(int value)
        {
            int result = 1;
            while (result < value)
                result *= 2;

            return result;
        }


        /*
            * Each mark sits on the ground around the map and moves with the camera, but is drawn flat on the screen at one size, over everything,
            * like the spawn markers seen through walls. Marks behind the camera aren't drawn.
        */
        private void DrawCompass(int width, int height)
        {
            if (this.isCompassShown == false || this.compassMarks.Count == 0)
                return;

            if (this.isCompassDirty || this.compassTextures.Count != this.compassMarks.Count)
                this.CompileCompass();

            float[] projection = CreatePerspective(fieldOfView, width / (float)height, nearPlane, farPlane);
            Vector3 eye = this.GetEye();
            float[] view = CreateLookAt(eye, eye + this.GetForward(), Vector3.UnitY);

            Vector2 center = new Vector2(this.map.Width / 2f, this.map.Height / 2f);
            List<PointF> positions = new List<PointF>();
            foreach (CompassMark mark in this.compassMarks)
            {
                Vector2 ground = Compass.GetPosition(center, this.map.Width / 2f, this.map.Height / 2f, mark.Direction, mark.IsCardinal ? 1.15f : 0.45f);
                PointF screen;
                positions.Add(Project(new Vector3(ground.X, 0.02f, ground.Y), view, projection, width, height, out screen) ? screen : new PointF(float.NaN, float.NaN));
            }


            OpenGL.glMatrixMode(OpenGL.Projection);
            OpenGL.glLoadIdentity();
            OpenGL.glOrtho(0, width, height, 0, -1, 1);
            OpenGL.glMatrixMode(OpenGL.ModelView);
            OpenGL.glLoadIdentity();

            OpenGL.glDisable(OpenGL.Lighting);
            OpenGL.glDisable(OpenGL.DepthTest);
            OpenGL.glEnable(OpenGL.Blend);
            OpenGL.glBlendFunc(OpenGL.SourceAlpha, OpenGL.OneMinusSourceAlpha);
            OpenGL.glEnable(OpenGL.Texture2D);
            OpenGL.glColor4f(1f, 1f, 1f, 1f);

            for (int i = 0; i < positions.Count; i++)
            {
                if (float.IsNaN(positions[i].X))
                    continue;

                float left = (float)Math.Round(positions[i].X - this.compassSizes[i].Width / 2f);
                float top = (float)Math.Round(positions[i].Y - this.compassSizes[i].Height / 2f);
                float right = left + this.compassSizes[i].Width;
                float bottom = top + this.compassSizes[i].Height;

                OpenGL.glBindTexture(OpenGL.Texture2D, this.compassTextures[i]);
                OpenGL.glBegin(OpenGL.Quads);
                OpenGL.glTexCoord2f(0f, 0f);
                OpenGL.glVertex2f(left, top);
                OpenGL.glTexCoord2f(1f, 0f);
                OpenGL.glVertex2f(right, top);
                OpenGL.glTexCoord2f(1f, 1f);
                OpenGL.glVertex2f(right, bottom);
                OpenGL.glTexCoord2f(0f, 1f);
                OpenGL.glVertex2f(left, bottom);
                OpenGL.glEnd();
            }

            OpenGL.glBindTexture(OpenGL.Texture2D, 0);
            OpenGL.glDisable(OpenGL.Texture2D);
            OpenGL.glEnable(OpenGL.DepthTest);
        }


        /* A point of the world on the screen, in pixels from the top-left; false when it's behind the camera. Matrices are column-major. */
        private static bool Project(Vector3 point, float[] view, float[] projection, int width, int height, out PointF screen)
        {
            screen = PointF.Empty;
            float[] eyeSpace = Transform(view, new float[] { point.X, point.Y, point.Z, 1f });
            float[] clip = Transform(projection, eyeSpace);
            if (clip[3] <= 0.0001f)
                return false;

            float normalizedX = clip[0] / clip[3];
            float normalizedY = clip[1] / clip[3];
            screen = new PointF((normalizedX + 1f) / 2f * width, (1f - normalizedY) / 2f * height);
            return true;
        }


        private static float[] Transform(float[] matrix, float[] vector)
        {
            float[] result = new float[4];
            for (int row = 0; row < 4; row++)
                result[row] = matrix[row] * vector[0] + matrix[4 + row] * vector[1] + matrix[8 + row] * vector[2] + matrix[12 + row] * vector[3];

            return result;
        }


        /* The selected cells in the accent color, seen through everything so a tile never hides its own outline. */
        private void DrawSelection()
        {
            if (this.selection.IsEmpty)
                return;

            Color accent = Theme.Palette.AccentDefault;
            float red = accent.R / 255f;
            float green = accent.G / 255f;
            float blue = accent.B / 255f;
            float height = 0.04f;

            OpenGL.glDisable(OpenGL.Lighting);
            OpenGL.glDisable(OpenGL.DepthTest);

            OpenGL.glColor4f(red, green, blue, 0.16f);
            OpenGL.glBegin(OpenGL.Triangles);
            OpenGL.glVertex3f(this.selection.Left, height, this.selection.Top);
            OpenGL.glVertex3f(this.selection.Right, height, this.selection.Top);
            OpenGL.glVertex3f(this.selection.Right, height, this.selection.Bottom);
            OpenGL.glVertex3f(this.selection.Left, height, this.selection.Top);
            OpenGL.glVertex3f(this.selection.Right, height, this.selection.Bottom);
            OpenGL.glVertex3f(this.selection.Left, height, this.selection.Bottom);
            OpenGL.glEnd();

            OpenGL.glLineWidth(3f);
            OpenGL.glColor4f(red, green, blue, 1f);
            OpenGL.glBegin(OpenGL.LineLoop);
            OpenGL.glVertex3f(this.selection.Left, height, this.selection.Top);
            OpenGL.glVertex3f(this.selection.Right, height, this.selection.Top);
            OpenGL.glVertex3f(this.selection.Right, height, this.selection.Bottom);
            OpenGL.glVertex3f(this.selection.Left, height, this.selection.Bottom);
            OpenGL.glEnd();
            OpenGL.glLineWidth(1f);

            OpenGL.glEnable(OpenGL.DepthTest);
            OpenGL.glEnable(OpenGL.Lighting);
        }


        /* The brush footprint a click paints, centered on the mouse; while a click would select, only the cell under the mouse, outlined thicker. */
        private void DrawHover()
        {
            if (this.HoverX < 0 || this.HoverY < 0)
                return;

            Color accent = Theme.Palette.AccentDefault;
            float height = 0.03f;
            bool isSelectLook = this.IsSelectLook();
            Rectangle footprint = isSelectLook ? new Rectangle(this.HoverX, this.HoverY, 1, 1) : this.GetBrushFootprint();

            OpenGL.glLineWidth(isSelectLook ? 3.5f : 2.5f);
            OpenGL.glColor4f(accent.R / 255f, accent.G / 255f, accent.B / 255f, 1f);
            OpenGL.glBegin(OpenGL.LineLoop);
            OpenGL.glVertex3f(footprint.Left, height, footprint.Top);
            OpenGL.glVertex3f(footprint.Right, height, footprint.Top);
            OpenGL.glVertex3f(footprint.Right, height, footprint.Bottom);
            OpenGL.glVertex3f(footprint.Left, height, footprint.Bottom);
            OpenGL.glEnd();
            OpenGL.glLineWidth(1f);
        }


        private Rectangle GetBrushFootprint()
        {
            int x = MapView.GetFootprintStart(this.mouseGround.X, this.brushWidth, this.map.Width);
            int y = MapView.GetFootprintStart(this.mouseGround.Y, this.brushHeight, this.map.Height);
            return new Rectangle(x, y, Math.Min(this.brushWidth, this.map.Width), Math.Min(this.brushHeight, this.map.Height));
        }


        private bool IsSelectLook()
        {
            return this.isSelecting || this.isControlHeld;
        }


        /* Ctrl went down or up; the form calls this too, as the view doesn't always have the keyboard. */
        public void RefreshModifierKeys()
        {
            bool isHeld = (Control.ModifierKeys & Keys.Control) == Keys.Control;
            if (isHeld == this.isControlHeld)
                return;

            this.isControlHeld = isHeld;
            this.Invalidate();
        }






        private Vector3 GetEye()
        {
            return this.cameraMode == SceneCameraMode.Free ? this.freePosition : this.GetOrbitEye();
        }


        /* Which way the camera looks, one unit long. */
        private Vector3 GetForward()
        {
            if (this.cameraMode == SceneCameraMode.Inspect)
                return Vector3.Normalize(new Vector3(this.target.X, 0f, this.target.Y) - this.GetOrbitEye());

            float horizontal = (float)Math.Cos(this.freePitch);
            return -new Vector3(horizontal * (float)Math.Sin(this.freeYaw), (float)Math.Sin(this.freePitch), horizontal * (float)Math.Cos(this.freeYaw));
        }


        private Vector3 GetOrbitEye()
        {
            float horizontal = this.distance * (float)Math.Cos(this.pitch);
            return new Vector3(this.target.X + horizontal * (float)Math.Sin(this.yaw), this.distance * (float)Math.Sin(this.pitch), this.target.Y + horizontal * (float)Math.Cos(this.yaw));
        }


        /* Column-major, as OpenGL reads it. */
        private static float[] CreatePerspective(float fieldOfViewDegrees, float aspect, float near, float far)
        {
            float focal = 1f / (float)Math.Tan(fieldOfViewDegrees * Math.PI / 360.0);

            return new float[]
            {
                focal / aspect, 0f, 0f, 0f,
                0f, focal, 0f, 0f,
                0f, 0f, (far + near) / (near - far), -1f,
                0f, 0f, 2f * far * near / (near - far), 0f
            };
        }


        private static float[] CreateLookAt(Vector3 eye, Vector3 center, Vector3 up)
        {
            Vector3 forward = Vector3.Normalize(center - eye);
            Vector3 side = Vector3.Normalize(Vector3.Cross(forward, up));
            Vector3 cameraUp = Vector3.Cross(side, forward);

            return new float[]
            {
                side.X, cameraUp.X, -forward.X, 0f,
                side.Y, cameraUp.Y, -forward.Y, 0f,
                side.Z, cameraUp.Z, -forward.Z, 0f,
                -Vector3.Dot(side, eye), -Vector3.Dot(cameraUp, eye), Vector3.Dot(forward, eye), 1f
            };
        }


        /* Where the ray under the mouse meets the ground, false when it points at the sky. */
        private bool GetGroundPoint(Point mouse, out Vector2 point)
        {
            point = Vector2.Zero;
            int width = Math.Max(1, this.ClientSize.Width);
            int height = Math.Max(1, this.ClientSize.Height);

            Vector3 eye = this.GetEye();
            Vector3 forward = this.GetForward();
            Vector3 side = Vector3.Normalize(Vector3.Cross(forward, Vector3.UnitY));
            Vector3 cameraUp = Vector3.Cross(side, forward);

            float tangent = (float)Math.Tan(fieldOfView * Math.PI / 360.0);
            float screenX = (2f * mouse.X / width - 1f) * tangent * width / height;
            float screenY = (1f - 2f * mouse.Y / height) * tangent;
            Vector3 direction = forward + side * screenX + cameraUp * screenY;

            if (direction.Y >= -0.0001f)
                return false;

            float distanceToGround = -eye.Y / direction.Y;
            point = new Vector2(eye.X + direction.X * distanceToGround, eye.Z + direction.Z * distanceToGround);
            return true;
        }






        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);

            if (this.dragButton == MouseButtons.None)
            {
                this.dragButton = e.Button;
                this.lastMouse = e.Location;
                this.pressPoint = e.Location;
            }

            this.Focus();
        }


        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);

            int deltaX = e.X - this.lastMouse.X;
            int deltaY = e.Y - this.lastMouse.Y;
            this.lastMouse = e.Location;
            this.RefreshModifierKeys();

            if (this.cameraMode == SceneCameraMode.Free)
            {
                /* Any button looks around; moving the mouse down looks down, as in a game. */
                if (this.dragButton != MouseButtons.None)
                {
                    this.freeYaw -= deltaX * 0.005f;
                    this.freePitch = Math.Clamp(this.freePitch + deltaY * 0.005f, -1.5f, 1.5f);
                    this.Invalidate();
                }
            }
            else if (this.dragButton == MouseButtons.Left)
            {
                this.yaw -= deltaX * 0.008f;
                this.pitch = Math.Clamp(this.pitch + deltaY * 0.006f, minimumPitch, maximumPitch);
                this.Invalidate();
            }
            else if (this.dragButton == MouseButtons.Right || this.dragButton == MouseButtons.Middle)
            {
                /* The ground moves with the mouse, the faster the further away the camera is. */
                float speed = this.distance * 0.0018f;
                Vector2 right = new Vector2((float)Math.Cos(this.yaw), -(float)Math.Sin(this.yaw));
                Vector2 away = new Vector2(-(float)Math.Sin(this.yaw), -(float)Math.Cos(this.yaw));
                this.target -= right * deltaX * speed;
                this.target += away * deltaY * speed;
                this.Invalidate();
            }

            this.UpdateHover(e.Location);
        }


        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);

            /* A left press released close to where it started is a click, not a turn of the camera. */
            int slack = (int)Math.Round(4 * this.DeviceDpi / 96f);
            bool isClick = e.Button == MouseButtons.Left && this.dragButton == MouseButtons.Left && Math.Abs(e.X - this.pressPoint.X) <= slack && Math.Abs(e.Y - this.pressPoint.Y) <= slack;

            if (e.Button == this.dragButton)
                this.dragButton = MouseButtons.None;

            if (isClick)
            {
                this.UpdateHover(e.Location);
                this.RefreshModifierKeys();

                /* Off the map a click lets go of the selection, whichever tool is picked. */
                if (this.IsSelectLook() || this.HoverX < 0)
                {
                    EventHandler<MapCellEventArgs> handler = this.CellClicked;
                    if (handler != null)
                        handler(this, new MapCellEventArgs(this.HoverX, this.HoverY, e.Button));
                }
                else
                {
                    Rectangle footprint = this.GetBrushFootprint();
                    EventHandler<MapCellEventArgs> paintHandler = this.CellPainted;
                    if (paintHandler != null)
                        paintHandler(this, new MapCellEventArgs(footprint.X, footprint.Y, e.Button));
                }
            }
        }


        protected override void OnMouseCaptureChanged(EventArgs e)
        {
            base.OnMouseCaptureChanged(e);

            if (this.Capture == false)
                this.dragButton = MouseButtons.None;
        }


        protected override void OnMouseWheel(MouseEventArgs e)
        {
            base.OnMouseWheel(e);

            if (this.cameraMode == SceneCameraMode.Free)
            {
                this.freeSpeed = Math.Clamp(this.freeSpeed * (float)Math.Pow(1.2, e.Delta / 120.0), 0.25f, 40f);
                return;
            }

            this.distance = Math.Clamp(this.distance * (float)Math.Pow(0.88, e.Delta / 120.0), 1.5f, 300f);
            this.Invalidate();
        }


        private static readonly Keys[] flightKeys = new Keys[] { Keys.W, Keys.A, Keys.S, Keys.D, Keys.Q, Keys.E, Keys.Up, Keys.Down, Keys.Left, Keys.Right, Keys.PageUp, Keys.PageDown };


        /* The arrow keys move the free camera too, so they have to reach the control. */
        protected override bool IsInputKey(Keys keyData)
        {
            Keys key = keyData & Keys.KeyCode;
            if (this.cameraMode == SceneCameraMode.Free && flightKeys.Contains(key))
                return true;

            return base.IsInputKey(keyData);
        }


        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);

            if (this.cameraMode != SceneCameraMode.Free || flightKeys.Contains(e.KeyCode) == false || e.Control || e.Alt)
                return;

            this.heldKeys.Add(e.KeyCode);
            e.Handled = true;

            if (this.flightTimer.Enabled == false)
            {
                this.flightClock.Restart();
                this.flightTimer.Start();
            }
        }


        protected override void OnKeyUp(KeyEventArgs e)
        {
            base.OnKeyUp(e);
            this.heldKeys.Remove(e.KeyCode);
        }


        /* Keys released while another window had the focus never come back up: forget them all. */
        protected override void OnLostFocus(EventArgs e)
        {
            base.OnLostFocus(e);
            this.heldKeys.Clear();
            this.flightTimer.Stop();
        }


        /* Moves the free camera by the time since the last tick, so its speed doesn't depend on how often the timer fires. */
        private void FlightTimer_Tick(object sender, EventArgs e)
        {
            float seconds = Math.Min(0.1f, (float)this.flightClock.Elapsed.TotalSeconds);
            this.flightClock.Restart();

            if (this.heldKeys.Count == 0 || this.cameraMode != SceneCameraMode.Free)
            {
                this.flightTimer.Stop();
                return;
            }

            /* W and S move along the ground in the direction the camera faces, whatever its pitch, like walking. */
            Vector3 ahead = new Vector3(-(float)Math.Sin(this.freeYaw), 0f, -(float)Math.Cos(this.freeYaw));
            Vector3 right = new Vector3((float)Math.Cos(this.freeYaw), 0f, -(float)Math.Sin(this.freeYaw));
            Vector3 move = Vector3.Zero;

            if (this.IsHeld(Keys.W, Keys.Up))
                move += ahead;
            if (this.IsHeld(Keys.S, Keys.Down))
                move -= ahead;
            if (this.IsHeld(Keys.D, Keys.Right))
                move += right;
            if (this.IsHeld(Keys.A, Keys.Left))
                move -= right;
            if (this.IsHeld(Keys.E, Keys.PageUp))
                move += Vector3.UnitY;
            if (this.IsHeld(Keys.Q, Keys.PageDown))
                move -= Vector3.UnitY;

            if (move.LengthSquared() == 0f)
                return;

            float speed = this.freeSpeed * ((ModifierKeys & Keys.Shift) == Keys.Shift ? 3f : 1f);
            this.freePosition += Vector3.Normalize(move) * speed * seconds;
            /* Below the ground too, down to a few cells, to look at basements and what tiles hide under the floor. */
            this.freePosition.Y = Math.Max(minimumFreeHeight, this.freePosition.Y);
            this.Invalidate();
        }


        private bool IsHeld(Keys first, Keys second)
        {
            return this.heldKeys.Contains(first) || this.heldKeys.Contains(second);
        }


        protected override void OnMouseDoubleClick(MouseEventArgs e)
        {
            base.OnMouseDoubleClick(e);

            if (e.Button == MouseButtons.Left)
                this.ResetCamera();
        }


        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            this.SetHover(-1, -1);
        }


        private void UpdateHover(Point mouse)
        {
            Vector2 point;
            if (this.map == null || this.GetGroundPoint(mouse, out point) == false)
            {
                this.SetHover(-1, -1);
                return;
            }

            /* The footprint follows the mouse within a cell too, so it's drawn again when it moved. */
            if (this.map != null && (this.brushWidth > 1 || this.brushHeight > 1))
            {
                Vector2 before = this.mouseGround;
                this.mouseGround = point;
                if (MapView.GetFootprintStart(before.X, this.brushWidth, this.map.Width) != MapView.GetFootprintStart(point.X, this.brushWidth, this.map.Width) || MapView.GetFootprintStart(before.Y, this.brushHeight, this.map.Height) != MapView.GetFootprintStart(point.Y, this.brushHeight, this.map.Height))
                    this.Invalidate();
            }
            else
            {
                this.mouseGround = point;
            }

            int x = (int)Math.Floor(point.X);
            int y = (int)Math.Floor(point.Y);
            if (this.map.IsInside(x, y))
                this.SetHover(x, y);
            else
                this.SetHover(-1, -1);
        }


        private void SetHover(int x, int y)
        {
            if (x == this.HoverX && y == this.HoverY)
                return;

            this.HoverX = x;
            this.HoverY = y;
            this.Invalidate();

            EventHandler handler = this.HoverChanged;
            if (handler != null)
                handler(this, EventArgs.Empty);
        }
    }
}
