using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;

using CUE4Parse.Encryption.Aes;
using CUE4Parse.FileProvider;
using CUE4Parse.FileProvider.Objects;
using CUE4Parse.UE4.Assets;
using CUE4Parse.UE4.Assets.Exports;
using CUE4Parse.UE4.Assets.Exports.Engine;
using CUE4Parse.UE4.Assets.Objects;
using CUE4Parse.UE4.Objects.Core.Math;
using CUE4Parse.UE4.Objects.Core.Misc;
using CUE4Parse.UE4.Objects.UObject;
using CUE4Parse.UE4.Versions;

using static DBDProceduralPlanner.Localization;






namespace DBDProceduralPlanner
{
    /* A tile map found in the game's archives. */
    public sealed class TemplateInfo
    {
        /* The package, e.g. "DeadByDaylight/Content/ProceduralLevelGeneration/TiledMaps/Completed/01-Industrial/Ind_CoalTower.uasset". */
        public string Path { get; private set; }

        /* Its folder under Completed/, e.g. "01-Industrial". Empty when it sits in Completed/ itself. */
        public string Folder { get; private set; }

        /* The package name, e.g. "Ind_CoalTower". */
        public string Name { get; private set; }

        /* The realm its folder number says, 0 when it has none. */
        public int Realm { get; private set; }

        /*
            * The archive it comes from (e.g. "pakchunk9500-WindowsNoEditor.pak") when more than one archive has a package at this path, as a mod
            * that replaces a map does; empty otherwise.
        */
        public string Source { get; private set; } = "";

        /* Another archive's package at the same path is the one the game loads: this one is only read when picked by hand. */
        public bool IsOverridden { get; private set; }

        /* This copy's own files: the .uasset and the .uexp from the same archive (null when it has none). */
        internal GameFile File { get; private set; }
        internal GameFile Companion { get; private set; }


        public TemplateInfo(string path, string folder, string name)
        {
            this.Path = path;
            this.Folder = folder;
            this.Name = name;
            this.Realm = folder.Length > 0 ? Realms.FindByFolder(folder) : 0;
        }


        internal TemplateInfo(string path, string folder, string name, GameFile file, GameFile companion, string source, bool isOverridden) : this(path, folder, name)
        {
            this.File = file;
            this.Companion = companion;
            this.Source = source;
            this.IsOverridden = isOverridden;
        }


        /* The same copy: the path, and the archive when more than one has it. */
        public bool IsSame(string path, string source)
        {
            return string.Equals(this.Path, path, StringComparison.OrdinalIgnoreCase) && string.Equals(this.Source, source ?? "", StringComparison.OrdinalIgnoreCase);
        }


        public override string ToString()
        {
            return this.Name;
        }
    }






    /* Why a tile map couldn't be read, with a localized message. */
    public sealed class TemplateException : Exception
    {
        public TemplateException(string message) : base(message)
        {
        }
    }






    /*
        * One theme of ProceduralGenerationData's ThemeProperties: the realm number the maps' Numbers point to, and the folder its tiles are in.
        * The game finds a tile's theme by looking for TilePath in the tile's path; "Common" is the theme loaded for every map.
    */
    public sealed class ThemeInfo
    {
        public string Name { get; set; } = "";
        public string TilePath { get; set; } = "";
        public int Number { get; set; }


        public bool IsCommon
        {
            get { return string.Equals(this.Name, "Common", StringComparison.OrdinalIgnoreCase); }
        }
    }






    /*
        * The game's archives, read with CUE4Parse: the tile maps of ProceduralLevelGeneration/TiledMaps/Completed/ (base game and plugins),
        * and the cells of the one picked. Nothing is ever written to the archives.
    */
    public sealed class GameArchive : IDisposable
    {
        private const string templateFolder = "/ProceduralLevelGeneration/TiledMaps/Completed/";

        private readonly DefaultFileProvider provider;
        private readonly List<string> tilePaths;
        private readonly Dictionary<int, string> layerTileSets = new Dictionary<int, string>();
        private List<ThemeInfo> themes = new List<ThemeInfo>();


        public IReadOnlyList<TemplateInfo> Templates { get; private set; }
        public int FileCount { get; private set; }

        /* The engine version the archives were opened as. */
        public EGame Game { get; private set; }


        /* Tile blueprints found in numbered realm folders, read by ReadTiles. */
        public int TilePackageCount
        {
            get { return this.tilePaths.Count; }
        }


        /* The provider for TileModelReader, which loads the tiles' meshes. */
        internal DefaultFileProvider Provider
        {
            get { return this.provider; }
        }


        private GameArchive(DefaultFileProvider provider)
        {
            this.provider = provider;

            /* Packages a mod replaces are listed once per archive; everything but the templates is read by path, so once. */
            List<GameFile> files = provider.Files.Values.ToList();
            List<string> paths = files.Select(file => file.Path).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            this.FileCount = paths.Count;
            this.Templates = FindTemplates(provider, files);

            string folder;
            int realm;
            string name;
            this.tilePaths = paths.Where(path => TileCatalog.IsTilePackage(path, out folder, out realm, out name)).OrderBy(path => path, StringComparer.OrdinalIgnoreCase).ToList();

            Realms.Discover(paths);
        }


        /* Mounts the archives of a Paks folder. Runs for a while, call it off the interface thread; log may be called from that thread too. */
        public static GameArchive Open(string paksDirectory, EGame game, string aesKey, string mappingsPath, Action<string> log)
        {
            DefaultFileProvider provider = new DefaultFileProvider(paksDirectory, SearchOption.AllDirectories, new VersionContainer(game), StringComparer.OrdinalIgnoreCase);

            if (mappingsPath.Length > 0)
            {
                try
                {
                    Mappings.Load(provider, mappingsPath);
                    log(T("MappingsLoaded", System.IO.Path.GetFileName(mappingsPath)));
                }
                catch (Exception ex)
                {
                    log(T("MappingsFailed", ex.Message));
                }
            }

            provider.Initialize();

            if (aesKey.Length > 0)
            {
                try
                {
                    provider.SubmitKey(new FGuid(), new FAesKey(aesKey));
                }
                catch (Exception ex)
                {
                    log(T("AesRejected", ex.Message));
                }
            }

            provider.Mount();

            GameArchive archive = new GameArchive(provider);
            archive.Game = game;
            return archive;
        }


        public void Dispose()
        {
            this.provider.Dispose();
        }






        /* Every package under a Completed/ folder, sorted by folder then name. */
        /*
            * One template per package, and one per archive when several archives have the same path (a mod replacing a map): each copy keeps its
            * own files, the one the game loads (the archive reader's pick) unmarked, the others marked as overridden.
        */
        private static List<TemplateInfo> FindTemplates(DefaultFileProvider provider, List<GameFile> files)
        {
            List<TemplateInfo> templates = new List<TemplateInfo>();
            ILookup<string, GameFile> filesByPath = files.ToLookup(file => file.Path, StringComparer.OrdinalIgnoreCase);

            foreach (IGrouping<string, GameFile> copies in filesByPath)
            {
                string path = copies.Key;
                if (path.EndsWith(".uasset", StringComparison.OrdinalIgnoreCase) == false)
                    continue;

                int folderIndex = path.IndexOf(templateFolder, StringComparison.OrdinalIgnoreCase);
                if (folderIndex < 0)
                    continue;


                string rest = path.Substring(folderIndex + templateFolder.Length);
                int slash = rest.LastIndexOf('/');
                string folder = slash > 0 ? rest.Substring(0, slash) : "";
                string name = System.IO.Path.GetFileNameWithoutExtension(rest);

                List<GameFile> list = copies.ToList();
                if (list.Count == 1)
                {
                    templates.Add(new TemplateInfo(path, folder, name, list[0], null, "", false));
                    continue;
                }

                /* The game loads the archive reader's pick; when it can't be told apart, the archive mounted last. */
                GameFile loaded;
                if (provider.Files.TryGetValue(path, out loaded) == false || list.Any(copy => ReferenceEquals(copy, loaded)) == false)
                    loaded = list[list.Count - 1];

                string uexpPath = System.IO.Path.ChangeExtension(path, ".uexp");
                foreach (GameFile copy in list)
                {
                    string source = GetSourceName(copy);
                    GameFile companion = filesByPath[uexpPath].FirstOrDefault(candidate => string.Equals(GetSourceName(candidate), source, StringComparison.OrdinalIgnoreCase));
                    templates.Add(new TemplateInfo(path, folder, name, copy, companion, source, ReferenceEquals(copy, loaded) == false));
                }
            }

            return templates.OrderBy(template => template.Folder, StringComparer.OrdinalIgnoreCase).ThenBy(template => template.Name, StringComparer.OrdinalIgnoreCase).ThenBy(template => template.IsOverridden).ToList();
        }


        /* The archive file a package was found in, e.g. "pakchunk0-WindowsNoEditor.pak"; read by name, as archive entries keep it as Vfs.Name. */
        private static string GetSourceName(GameFile file)
        {
            try
            {
                PropertyInfo vfsProperty = file.GetType().GetProperty("Vfs");
                object vfs = vfsProperty == null ? null : vfsProperty.GetValue(file);
                PropertyInfo nameProperty = vfs == null ? null : vfs.GetType().GetProperty("Name");
                string name = nameProperty == null ? null : nameProperty.GetValue(vfs) as string;
                return name == null ? "" : System.IO.Path.GetFileName(name);
            }
            catch (Exception)
            {
                return "";
            }
        }






        /*
            * Reads the PaperTileMap of a package and its layers, in the order the map lists them: that order is what the game reads.
            * Properties left at their defaults aren't stored, so the defaults of Paper2D fill them in (a map is 4 x 4, an empty cell -1).
        */
        public TileMap ReadTemplate(TemplateInfo template)
        {
            List<UObject> exports;
            try
            {
                exports = template.IsOverridden ? this.LoadCopyExports(template) : LoadExports(this.provider, template.Path);
            }
            catch (Exception ex)
            {
                throw new TemplateException(T("ErrorPackage", ex.Message));
            }


            UObject mapObject = exports.FirstOrDefault(export => export.ExportType == "PaperTileMap");
            if (mapObject == null)
                throw new TemplateException(T("ErrorNoTileMap"));

            int width = mapObject.GetOrDefault<int>("MapWidth", 4);
            int height = mapObject.GetOrDefault<int>("MapHeight", 4);
            if (width < 1 || height < 1 || width > TileMap.MaximumSide || height > TileMap.MaximumSide)
                throw new TemplateException(T("ErrorMapSize", width, height, TileMap.MaximumSide));

            FPackageIndex[] layerReferences = mapObject.GetOrDefault<FPackageIndex[]>("TileLayers", new FPackageIndex[0]);
            if (layerReferences.Length == 0)
                throw new TemplateException(T("ErrorNoLayers"));


            List<TileLayer> layers = new List<TileLayer>();
            foreach (FPackageIndex reference in layerReferences)
            {
                UObject layerObject;
                if (reference == null || reference.IsNull || reference.TryLoad(out layerObject) == false || layerObject == null)
                    throw new TemplateException(T("ErrorMissingLayer", layers.Count));

                layers.Add(ReadLayer(layerObject, layers.Count, width, height));
            }


            TileMap map = TileMap.FromLayers(template.Name, width, height, layers);
            map.TemplatePath = template.Path;
            map.TemplateSource = template.Source;
            map.IsDraft = mapObject.GetOrDefault<bool>("Draft", false);
            return map;
        }


        /*
            * The package of a template as its own archive stores it: the .uasset and its .uexp, the .uexp null when there's none.
            * A copy another archive overrides is read from its own files, as reading by path gives the one the game loads.
        */
        public bool TryGetPackageFiles(TemplateInfo template, out byte[] uasset, out byte[] uexp)
        {
            if (template.IsOverridden == false || template.File == null)
                return this.TryGetPackageFiles(template.Path, out uasset, out uexp);

            uasset = null;
            uexp = null;
            try
            {
                uasset = template.File.Read();
                uexp = template.Companion == null ? null : template.Companion.Read();
            }
            catch (Exception)
            {
                return false;
            }

            return uasset != null;
        }


        /*
            * The package's weight as the archives keep it: its .uasset plus its .uexp when it has one.
            * Zero when the template has no file (e.g. a map that came from a project, not an archive).
        */
        public long GetPackageSize(TemplateInfo template)
        {
            if (template == null || template.File == null)
                return 0;

            long size = Math.Max(0, template.File.Size);
            GameFile companion = template.Companion;
            if (companion == null)
            {
                string uexpPath = Path.ChangeExtension(template.Path, ".uexp");
                if (this.provider.Files.TryGetValue(uexpPath, out GameFile found))
                    companion = found;
            }

            if (companion != null)
                size += Math.Max(0, companion.Size);

            return size;
        }


        /* The package of a template as the archives store it: the .uasset and its .uexp, the .uexp null when there's none. */
        public bool TryGetPackageFiles(string path, out byte[] uasset, out byte[] uexp)
        {
            uasset = null;
            uexp = null;

            IReadOnlyDictionary<string, byte[]> files;
            try
            {
                if (this.provider.TrySavePackage(path, out files) == false)
                    return false;
            }
            catch (Exception)
            {
                return false;
            }

            foreach (KeyValuePair<string, byte[]> file in files)
            {
                if (file.Key.EndsWith(".uasset", StringComparison.OrdinalIgnoreCase))
                    uasset = file.Value;
                else if (file.Key.EndsWith(".uexp", StringComparison.OrdinalIgnoreCase))
                    uexp = file.Value;
            }

            return uasset != null;
        }


        /*
            * The tile set the game's maps paint a layer with ("/Game/…/DbD_PathTiles.DbD_PathTiles"): the first template with a painted cell
            * in that layer tells. Null when none has one. Remembered once found.
        */
        public string FindLayerTileSet(int layerIndex)
        {
            string known;
            if (this.layerTileSets.TryGetValue(layerIndex, out known))
                return known;

            foreach (TemplateInfo template in this.Templates)
            {
                try
                {
                    UObject mapObject = LoadExports(this.provider, template.Path).FirstOrDefault(export => export.ExportType == "PaperTileMap");
                    FPackageIndex[] layerReferences = mapObject == null ? new FPackageIndex[0] : mapObject.GetOrDefault<FPackageIndex[]>("TileLayers", new FPackageIndex[0]);
                    UObject layerObject;
                    if (layerIndex >= layerReferences.Length || layerReferences[layerIndex] == null || layerReferences[layerIndex].TryLoad(out layerObject) == false || layerObject == null)
                        continue;

                    foreach (FStructFallback cell in layerObject.GetOrDefault<FStructFallback[]>("AllocatedCells", new FStructFallback[0]))
                    {
                        FPackageIndex tileSet = cell == null ? null : cell.GetOrDefault<FPackageIndex>("TileSet", null);
                        if (tileSet == null || tileSet.IsNull || tileSet.ResolvedObject == null)
                            continue;

                        string path = tileSet.ResolvedObject.GetPathName();
                        this.layerTileSets[layerIndex] = path;
                        return path;
                    }
                }
                catch (Exception)
                {
                    /* A template that can't be read can't tell; the next one may. */
                }
            }

            return null;
        }


        /* Cells are stored row by row, AllocatedWidth cells per row. A cell with a tile set is painted. */
        private static TileLayer ReadLayer(UObject layerObject, int index, int width, int height)
        {
            TileLayer layer = new TileLayer(layerObject.Name ?? TileMap.GetDefaultLayerName(index), width * height);

            int allocatedWidth = layerObject.GetOrDefault<int>("AllocatedWidth", 0);
            if (allocatedWidth <= 0)
                allocatedWidth = layerObject.GetOrDefault<int>("LayerWidth", width);

            FStructFallback[] cells = layerObject.GetOrDefault<FStructFallback[]>("AllocatedCells", new FStructFallback[0]);
            if (allocatedWidth <= 0)
                return layer;


            for (int i = 0; i < cells.Length; i++)
            {
                int x = i % allocatedWidth;
                int y = i / allocatedWidth;
                if (x >= width || y >= height || cells[i] == null)
                    continue;

                FPackageIndex tileSet = cells[i].GetOrDefault<FPackageIndex>("TileSet", null);
                bool isPainted = tileSet != null && tileSet.IsNull == false;

                layer.Painted[y * width + x] = isPainted;
                layer.Cells[y * width + x] = cells[i].GetOrDefault<int>("PackedTileIndex", TileLayer.EmptyCell);
            }

            return layer;
        }






        /*
            * Reads every tile blueprint's class default object. Each package takes a moment, so this runs off the interface thread and reports
            * how far it got; packages that can't be read or aren't tiles are counted and skipped.
        */
        public TileCatalog ReadTiles(Action<int, int> progress, CancellationToken cancellation)
        {
            List<TileInfo> tiles = new List<TileInfo>();
            int skipped = 0;
            this.themes = this.ReadThemes();

            for (int i = 0; i < this.tilePaths.Count; i++)
            {
                cancellation.ThrowIfCancellationRequested();

                TileInfo tile = null;
                try
                {
                    tile = this.ReadTile(this.tilePaths[i]);
                }
                catch (Exception)
                {
                    tile = null;
                }

                if (tile == null)
                    skipped++;
                else
                    tiles.Add(tile);

                if (progress != null && (i % 20 == 19 || i == this.tilePaths.Count - 1))
                    progress(i + 1, this.tilePaths.Count);
            }

            return new TileCatalog(tiles, skipped);
        }


        /*
            * The themes the game knows, empty when none can be read: tiles then take their realm from their folder's number, and common tiles
            * have none. Older builds keep them in ProceduralGenerationData's ThemeProperties, newer ones in the LevelGen_ThemePropertiesDB
            * data table (a row per theme: Name, TilePath, ThemeNumber; Common is 0).
        */
        private List<ThemeInfo> ReadThemes()
        {
            List<ThemeInfo> found = new List<ThemeInfo>();
            List<string> paths = this.provider.Files.Values.Select(file => file.Path)
                .Where(path => path.EndsWith(".uasset", StringComparison.OrdinalIgnoreCase)
                    && (Path.GetFileName(path).IndexOf("ProceduralGenerationData", StringComparison.OrdinalIgnoreCase) >= 0 || Path.GetFileName(path).IndexOf("ThemeProperties", StringComparison.OrdinalIgnoreCase) >= 0))
                .ToList();

            foreach (string path in paths)
            {
                try
                {
                    foreach (UObject export in LoadExports(this.provider, path))
                    {
                        UDataTable table = export as UDataTable;
                        IEnumerable<FStructFallback> entries = table != null && table.RowMap != null ? (IEnumerable<FStructFallback>)table.RowMap.Values : export.GetOrDefault<FStructFallback[]>("ThemeProperties", new FStructFallback[0]);
                        foreach (FStructFallback entry in entries)
                        {
                            if (entry == null)
                                continue;

                            ThemeInfo theme = new ThemeInfo();
                            theme.Name = GetStructText(entry, "Name");
                            theme.TilePath = GetStructText(entry, "TilePath").Replace('\\', '/').Trim();
                            theme.Number = entry.GetOrDefault<int>("ThemeNumber", 0);
                            if (theme.TilePath.Length > 0 && found.Any(known => known.Name == theme.Name && known.TilePath == theme.TilePath) == false)
                                found.Add(theme);
                        }
                    }
                }
                catch (Exception)
                {
                    /* Another asset of that name may still have them. */
                }
            }

            return found;
        }


        /* The theme whose TilePath the package's path contains, the longest such path when several do; null when none does. */
        private ThemeInfo FindTheme(string packagePath)
        {
            string path = packagePath.Replace('\\', '/');
            ThemeInfo best = null;
            foreach (ThemeInfo theme in this.themes)
            {
                /* "/Game/Blueprints/Tiles/01-Industrial" is ".../Content/Blueprints/Tiles/01-Industrial" in the archives. */
                string needle = theme.TilePath.StartsWith("/Game/", StringComparison.OrdinalIgnoreCase) ? theme.TilePath.Substring(5) : theme.TilePath;
                if (needle.Trim('/').Length == 0 || path.IndexOf(needle, StringComparison.OrdinalIgnoreCase) < 0)
                    continue;

                if (best == null || theme.TilePath.Length > best.TilePath.Length)
                    best = theme;
            }

            return best;
        }


        private static string GetStructText(FStructFallback source, string name)
        {
            foreach (FPropertyTag property in source.Properties)
            {
                if (string.Equals(property.Name.Text, name, StringComparison.OrdinalIgnoreCase) == false)
                    continue;

                object value = property.Tag == null ? null : property.Tag.GenericValue;
                return value == null ? "" : value.ToString() ?? "";
            }

            return "";
        }


        /* Null when the package has no class default object that sets a Type: it isn't a tile. */
        private TileInfo ReadTile(string path)
        {
            string folder;
            int realm;
            string name;
            if (TileCatalog.IsTilePackage(path, out folder, out realm, out name) == false)
                return null;

            /* A tile stores only what it changes from its parent blueprint (a realm's own tile base, say): read the parents too. */
            List<UObject> chain = this.GetDefaultsChain(path);
            if (chain.Count == 0)
                return null;

            string typeName = TileCatalog.GetEnumValueName(GetInheritedText(chain, "Type"));
            if (typeName.Length == 0)
                return null;


            TileInfo tile = new TileInfo();
            tile.PackagePath = path;
            tile.Name = name;
            tile.Folder = folder;
            /*
                * Number may be the slot (1 - 10) or the whole Number the maps use, (realm - 1) * 10 + slot: in Industrial (realm 1) the two are the same,
                * so a value past 10 is taken as the whole Number and names the realm itself; the folder only names the realm of a bare slot.
            */
            /* The realm of the theme ProceduralGenerationData gives the tile's folder, the folder's own number when it gives none. */
            ThemeInfo theme = this.FindTheme(path);
            tile.IsCommon = theme != null ? theme.IsCommon : realm == 0;
            int folderRealm = theme != null ? Math.Max(0, theme.Number) : realm;

            tile.Number = GetInheritedSource(chain, "Number").GetOrDefault<int>("Number", 0);
            tile.Realm = tile.Number > TileMap.NumbersPerRealm ? TileMap.GetRealmOfNumber(tile.Number) : folderRealm;
            tile.Slot = tile.Number > TileMap.NumbersPerRealm ? TileMap.GetSlotOfNumber(tile.Number) : tile.Number;

            tile.TypeName = typeName;
            tile.PathName = TileCatalog.GetEnumValueName(GetInheritedText(chain, "Path"));
            tile.DensityName = TileCatalog.GetEnumValueName(GetInheritedText(chain, "Density"));
            tile.BasementType = TileCatalog.GetEnumValueName(GetInheritedText(chain, "BasementType"));
            tile.Type = TileCatalog.ParseTileType(tile.TypeName);
            tile.Path = TileCatalog.ParsePath(tile.PathName);
            tile.Density = TileCatalog.ParseDensity(tile.DensityName);

            FVector2D dimension = GetInheritedSource(chain, "Dimension").GetOrDefault<FVector2D>("Dimension", new FVector2D(1f, 1f));
            tile.Width = Math.Max(1, (int)Math.Round((double)dimension.X));
            tile.Height = Math.Max(1, (int)Math.Round((double)dimension.Y));

            tile.HasWeight = GetInheritedText(chain, "Weight").Length > 0;
            tile.Weight = GetInheritedSource(chain, "Weight").GetOrDefault<float>("Weight", 1f);
            tile.MaximumCount = GetInheritedSource(chain, "MaximumCount").GetOrDefault<int>("MaximumCount", 0);
            tile.MinimumSpacing = GetInheritedSource(chain, "MinimumSpacing").GetOrDefault<int>("MinimumSpacing", 0);
            tile.MaximumSpacing = GetInheritedSource(chain, "MaximumSpacing").GetOrDefault<int>("MaximumSpacing", 0);
            tile.TypeSpacing = GetInheritedSource(chain, "TypeSpacing").GetOrDefault<bool>("TypeSpacing", false);
            tile.IsPlaceHolder = GetInheritedSource(chain, "PlaceHolder").GetOrDefault<bool>("PlaceHolder", false);
            tile.IsBorderTile = chain.Any(defaults => defaults.Properties.Any(property => string.Equals(property.Name.Text, "Borders", StringComparison.OrdinalIgnoreCase)));
            return tile;
        }


        /* The class default objects of a blueprint and of each blueprint it derives from, nearest first; at most 8 deep. */
        private List<UObject> GetDefaultsChain(string path)
        {
            List<UObject> chain = new List<UObject>();
            string packagePath = path;

            while (packagePath != null && chain.Count < 8)
            {
                List<UObject> exports = LoadExports(this.provider, packagePath);
                UObject defaults = exports.FirstOrDefault(export => export.Name != null && export.Name.StartsWith("Default__", StringComparison.Ordinal));
                if (defaults == null)
                    break;

                chain.Add(defaults);
                packagePath = GetParentPackage(exports);
            }

            return chain;
        }


        /*
            * Every export of a package that CUE4Parse can read, each read on its own and the others skipped. Reading them all in one go lost the
            * whole package to a single object of a class it can't parse, such as a Houdini spline mesh or a Niagara data interface: Quiche's market
            * and border fences were left out of the catalog that way, and their cells found no tile.
        */
        internal static List<UObject> LoadExports(DefaultFileProvider provider, string path)
        {
            return LoadExports(provider.LoadPackage(path));
        }


        private static List<UObject> LoadExports(IPackage package)
        {
            List<UObject> exports = new List<UObject>();
            foreach (Lazy<UObject> export in package.ExportsLazy)
            {
                try
                {
                    UObject loaded = export.Value;
                    if (loaded != null)
                        exports.Add(loaded);
                }
                catch (Exception)
                {
                    /* Left out: what the planner reads (class defaults, placed components) rarely depends on it. */
                }
            }

            return exports;
        }


        /*
            * The exports of a template copy another archive overrides, read from that copy's own .uasset and .uexp: the archive reader would pair
            * the files by path, which gives the copy the game loads. CUE4Parse's Package is built from the two readers the way its constructor
            * takes them (found by their types, as its other arguments vary between versions); when that fails, the archive reader loads the file.
        */
        private List<UObject> LoadCopyExports(TemplateInfo template)
        {
            Type packageType = typeof(IPackage).Assembly.GetType("CUE4Parse.UE4.Assets.Package");
            Type archiveType = typeof(IPackage).Assembly.GetType("CUE4Parse.UE4.Readers.FArchive");
            if (packageType != null && archiveType != null)
            {
                foreach (ConstructorInfo constructor in packageType.GetConstructors().OrderBy(candidate => candidate.GetParameters().Length))
                {
                    ParameterInfo[] parameters = constructor.GetParameters();
                    if (parameters.Length < 2 || parameters[0].ParameterType.IsAssignableFrom(archiveType) == false || parameters[1].ParameterType.IsAssignableFrom(archiveType) == false)
                        continue;

                    try
                    {
                        object[] arguments = new object[parameters.Length];
                        arguments[0] = template.File.CreateReader();
                        arguments[1] = template.Companion == null ? null : template.Companion.CreateReader();
                        for (int i = 2; i < parameters.Length; i++)
                            arguments[i] = this.GetPackageArgument(parameters[i]);

                        return LoadExports((IPackage)constructor.Invoke(arguments));
                    }
                    catch (Exception)
                    {
                        /* The next constructor, then the archive reader. */
                    }
                }
            }

            MethodInfo loadPackage = this.provider.GetType().GetMethods().FirstOrDefault(method => method.Name == "LoadPackage" && method.GetParameters().Length == 1 && method.GetParameters()[0].ParameterType.IsAssignableFrom(template.File.GetType()));
            if (loadPackage == null)
                throw new TemplateException(T("ErrorPackage", template.Path));

            return LoadExports((IPackage)loadPackage.Invoke(this.provider, new object[] { template.File }));
        }


        /* A Package constructor argument besides the two readers: the provider, its mappings, or the argument's default. */
        private object GetPackageArgument(ParameterInfo parameter)
        {
            Type type = parameter.ParameterType;
            if (type.IsAssignableFrom(this.provider.GetType()))
                return this.provider;

            PropertyInfo mappings = this.provider.GetType().GetProperty("MappingsForGame");
            if (mappings != null && type.IsAssignableFrom(mappings.PropertyType))
                return mappings.GetValue(this.provider);

            if (parameter.HasDefaultValue)
                return parameter.DefaultValue;

            return type.IsValueType ? Activator.CreateInstance(type) : null;
        }


        /* The nearest object of the chain that stores the property, the first one when none does (its default then applies). */
        private static UObject GetInheritedSource(List<UObject> chain, string name)
        {
            return chain.FirstOrDefault(defaults => GetPropertyText(defaults, name).Length > 0) ?? chain[0];
        }


        private static string GetInheritedText(List<UObject> chain, string name)
        {
            return GetPropertyText(GetInheritedSource(chain, name), name);
        }


        /*
            * The package of the blueprint a blueprint derives from, null when it derives from a native class (/Script/...). The parent is the
            * class export's SuperStruct, which CUE4Parse has kept in different shapes over its versions, so it's looked up by name.
        */
        internal static string GetParentPackage(IEnumerable<UObject> exports)
        {
            UObject blueprintClass = exports.FirstOrDefault(export => export.ExportType == "BlueprintGeneratedClass");
            if (blueprintClass == null)
                return null;

            UObject parent = ResolveReference(GetMember(blueprintClass, "SuperStruct"));
            if (parent == null || parent.Owner == null || string.IsNullOrEmpty(parent.Owner.Name))
                return null;

            string packageName = parent.Owner.Name;
            return packageName.StartsWith("/Script/", StringComparison.OrdinalIgnoreCase) ? null : packageName;
        }


        private static object GetMember(object source, string name)
        {
            const BindingFlags flags = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance;
            for (Type type = source.GetType(); type != null; type = type.BaseType)
            {
                FieldInfo field = type.GetField(name, flags | BindingFlags.DeclaredOnly);
                if (field != null)
                    return field.GetValue(source);

                PropertyInfo property = type.GetProperty(name, flags | BindingFlags.DeclaredOnly);
                if (property != null && property.GetIndexParameters().Length == 0)
                    return property.GetValue(source);
            }

            return null;
        }


        /* An object reference in any of CUE4Parse's shapes (FPackageIndex, an object already loaded, a lazy one, a resolved one) as the object. */
        private static UObject ResolveReference(object reference)
        {
            if (reference == null)
                return null;

            UObject loaded = reference as UObject;
            if (loaded != null)
                return loaded;

            FPackageIndex index = reference as FPackageIndex;
            if (index != null)
            {
                UObject target;
                try
                {
                    return index.IsNull == false && index.TryLoad(out target) ? target : null;
                }
                catch (Exception)
                {
                    return null;
                }
            }

            try
            {
                PropertyInfo value = reference.GetType().GetProperty("Value");
                if (value != null && value.GetIndexParameters().Length == 0)
                    return value.GetValue(reference) as UObject;

                MethodInfo load = reference.GetType().GetMethod("Load", Type.EmptyTypes);
                return load == null ? null : load.Invoke(reference, null) as UObject;
            }
            catch (Exception)
            {
                return null;
            }
        }


        /* A property as text, e.g. "ETileType::Forest" for an enum. Empty when the object doesn't store it or there's no object. */
        internal static string GetPropertyText(UObject source, string name)
        {
            if (source == null)
                return "";

            foreach (FPropertyTag property in source.Properties)
            {
                if (string.Equals(property.Name.Text, name, StringComparison.OrdinalIgnoreCase) == false)
                    continue;

                object value = property.Tag == null ? null : property.Tag.GenericValue;
                return value == null ? "" : value.ToString() ?? "";
            }

            return "";
        }
    }
}
