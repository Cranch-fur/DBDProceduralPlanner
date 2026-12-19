using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

using CUE4Parse.UE4.Versions;

using UAssetAPI;
using UAssetAPI.ExportTypes;
using UAssetAPI.PropertyTypes.Objects;
using UAssetAPI.PropertyTypes.Structs;
using UAssetAPI.UnrealTypes;
using UAssetAPI.Unversioned;

using static DBDProceduralPlanner.Localization;






namespace DBDProceduralPlanner
{
    /*
        * Writes the map back into the game's own package of it, as a .uasset and its .uexp, ready to be packed into a mod.
        * The package comes from the game: everything in it is kept as it was, only the map's size, its Draft switch and its layers' cells are
        * written anew.
        * It needs the classic package of the map (.uasset with its .uexp); IoStore packages (.utoc / .ucas) can't be written to.
    */
    public static class PackageExport
    {
        /* Every .uasset starts with this, IoStore packages don't. */
        private const uint packageTag = 0x9E2A83C1;

        /* Paper2D's order of the properties written here, for adding one that the package left at its default. */
        private static readonly string[] mapPropertyOrder = { "MapWidth", "MapHeight", "TileWidth", "TileHeight" };
        private static readonly string[] layerPropertyOrder = { "LayerName", "LayerWidth", "LayerHeight", "bHiddenInEditor", "bHiddenInGame", "bLayerCollides", "bOverrideCollisionThickness", "bOverrideCollisionOffset", "CollisionThicknessOverride", "CollisionOffsetOverride", "LayerColor", "AllocatedWidth", "AllocatedHeight", "AllocatedCells", "TileSet", "AllocatedGrid" };


        public static bool IsClassicPackage(byte[] uasset)
        {
            return uasset != null && uasset.Length >= 4 && BitConverter.ToUInt32(uasset, 0) == packageTag;
        }


        /* The engine version UAssetAPI reads the package as, from the one picked for the archives: a game's own version is its engine's. */
        public static EngineVersion GetEngineVersion(EGame game)
        {
            uint value = Convert.ToUInt32(game);
            int major = (int)(value >> 24);
            int minor = (int)((value >> 16) & 0xFF);

            EngineVersion version;
            if (Enum.TryParse("VER_UE" + major + "_" + minor, out version))
                return version;

            /* Newer than UAssetAPI knows: the newest it knows of that engine. */
            List<EngineVersion> sameMajor = Enum.GetValues<EngineVersion>().Where(known => known.ToString().StartsWith("VER_UE" + major + "_", StringComparison.Ordinal)).ToList();
            if (sameMajor.Count == 0)
                throw new TemplateException(T("ErrorUassetEngine", game));

            return sameMajor.Max();
        }


        /*
            * Writes path (a .uasset) and the .uexp next to it, from the game's package of the map.
            * findTileSet gives the tile set a layer paints with when the package has no painted cell in that layer to take it from:
            * the layer's index in, the object's path out ("/Game/…/DbD_PathTiles.DbD_PathTiles"), or null when it isn't known.
        */
        public static void Write(TileMap map, byte[] uassetBytes, byte[] uexpBytes, EGame game, string mappingsPath, Func<int, string> findTileSet, string path)
        {
            if (IsClassicPackage(uassetBytes) == false)
                throw new TemplateException(T("ErrorUassetIoStore"));

            Usmap mappings = null;
            if (IsUnrealEngine5(game) && File.Exists(mappingsPath))
                mappings = new Usmap(mappingsPath);

            bool isSplit = uexpBytes != null && uexpBytes.Length > 0;
            UAsset asset = null;
            NormalExport mapExport = null;
            List<NormalExport> layerExports = null;
            Exception readError = null;

            /* The game's own version first; a package converted or rewritten by another tool may carry another header version. */
            foreach (EngineVersion version in GetReadVersions(uassetBytes, game))
            {
                UAsset candidate;
                try
                {
                    using (MemoryStream stream = new MemoryStream())
                    {
                        stream.Write(uassetBytes, 0, uassetBytes.Length);
                        if (isSplit)
                            stream.Write(uexpBytes, 0, uexpBytes.Length);

                        stream.Position = 0;
                        candidate = new UAsset(new AssetBinaryReader(stream, null), version, mappings, isSplit);
                    }
                }
                catch (Exception ex)
                {
                    if (readError == null)
                        readError = ex;
                    continue;
                }

                NormalExport candidateMap = candidate.Exports.OfType<NormalExport>().FirstOrDefault(export => export.GetExportClassType().ToString() == "PaperTileMap");
                List<NormalExport> candidateLayers = GetLayerExports(candidate, candidateMap);
                bool isComplete = candidateMap != null && candidateLayers.Count == map.Layers.Count && candidateLayers.All(export => export != null);
                if (asset == null || isComplete)
                {
                    asset = candidate;
                    mapExport = candidateMap;
                    layerExports = candidateLayers;
                }

                if (isComplete)
                    break;
            }

            if (asset == null)
                throw new TemplateException(T("ErrorUassetRead", readError != null ? readError.Message : ""));

            if (asset.HasUnversionedProperties && mappings == null)
                throw new TemplateException(T("ErrorUassetMappings"));

            if (mapExport == null)
                throw new TemplateException(T("ErrorNoTileMap"));

            if (layerExports.Count != map.Layers.Count || layerExports.Any(export => export == null))
                throw new TemplateException(T("ErrorUassetLayers", layerExports.Count, map.Layers.Count));


            RenameMap(asset, mapExport, Path.GetFileNameWithoutExtension(path));
            SetInt(asset, mapExport.Data, "MapWidth", map.Width, mapPropertyOrder);
            SetInt(asset, mapExport.Data, "MapHeight", map.Height, mapPropertyOrder);
            SetDraft(asset, mapExport.Data, map.IsDraft);

            for (int i = 0; i < layerExports.Count; i++)
                WriteLayer(asset, layerExports[i], map, i, findTileSet);


            MemoryStream uassetOut = null;
            MemoryStream uexpOut = null;
            try
            {
                asset.UseSeparateBulkDataFiles = isSplit;
                asset.Write(out uassetOut, out uexpOut);

                string uexpPath = Path.ChangeExtension(path, ".uexp");
                WriteAtomically(path, uassetOut.ToArray());
                if (isSplit)
                    WriteAtomically(uexpPath, uexpOut.ToArray());
            }
            finally
            {
                if (uassetOut != null)
                    uassetOut.Dispose();

                if (uexpOut != null)
                    uexpOut.Dispose();
            }
        }


        /* The layers the map lists, in order; null entries stand for references that aren't layer exports. */
        private static List<NormalExport> GetLayerExports(UAsset asset, NormalExport mapExport)
        {
            if (mapExport == null)
                return new List<NormalExport>();

            ArrayPropertyData layerArray = Find<ArrayPropertyData>(mapExport.Data, "TileLayers");
            return layerArray == null ? new List<NormalExport>() : layerArray.Value.OfType<ObjectPropertyData>().Select(reference => reference.Value != null && reference.Value.IsExport() ? reference.Value.ToExport(asset) as NormalExport : null).ToList();
        }


        /*
            * The engine version to read the package as, the game's own first. Cooked packages are unversioned (their header versions are zero),
            * so a package written by another tool with the newer UE4 header (legacy -7) has to be read as a later UE4 version.
        */
        private static List<EngineVersion> GetReadVersions(byte[] uassetBytes, EGame game)
        {
            List<EngineVersion> versions = new List<EngineVersion>();
            EngineVersion primary = GetEngineVersion(game);
            versions.Add(primary);

            int legacyFileVersion = uassetBytes.Length >= 8 ? BitConverter.ToInt32(uassetBytes, 4) : 0;
            int lowest = 9;
            int highest = 27;
            if (legacyFileVersion == -6)
                highest = 13;
            else if (legacyFileVersion == -7)
                lowest = 14;

            List<EngineVersion> candidates = new List<EngineVersion>();
            if (legacyFileVersion <= -8)
            {
                foreach (EngineVersion version in Enum.GetValues<EngineVersion>())
                {
                    string text = version.ToString();
                    if (text.StartsWith("VER_UE5_", StringComparison.Ordinal) && char.IsDigit(text[text.Length - 1]))
                        candidates.Add(version);
                }
            }
            else
            {
                for (int number = highest; number >= lowest; number--)
                {
                    EngineVersion version;
                    if (Enum.TryParse("VER_UE4_" + number, out version))
                        candidates.Add(version);
                }
            }

            foreach (EngineVersion candidate in candidates.OrderByDescending(version => (int)version))
            {
                if (versions.Contains(candidate) == false)
                    versions.Add(candidate);
            }

            return versions;
        }


        /*
            * The map is the object named after its package, so saved under another file name its object is renamed with it, or the game
            * wouldn't find the map in the package (FModel then takes another export for the asset and the game fails to load it).
            * The name is changed in the package's name list, which renames everything using it (the layers' outer included); package paths
            * ending in the old name, the asset registry record and soft package references are changed with it.
        */
        private static void RenameMap(UAsset asset, NormalExport mapExport, string name)
        {
            string oldName = mapExport.ObjectName.Value.Value;
            if (string.IsNullOrEmpty(name) || string.Equals(oldName, name, StringComparison.Ordinal))
                return;

            IReadOnlyList<FString> names = asset.GetNameMapIndexList();
            for (int i = 0; i < names.Count; i++)
            {
                string renamed = RenameName(names[i].Value, oldName, name);
                if (renamed != null)
                    asset.SetNameReference(i, new FString(renamed));
            }

            mapExport.ObjectName = Name(asset, name);

            if (asset.FolderName != null && asset.FolderName.Value != null)
            {
                string renamed = RenameName(asset.FolderName.Value, oldName, name);
                if (renamed != null)
                    asset.FolderName = new FString(renamed);
            }

            if (asset.AssetRegistryRecords != null)
            {
                foreach (FAssetRegistryRecord record in asset.AssetRegistryRecords)
                {
                    if (string.Equals(record.ClassName, oldName, StringComparison.Ordinal))
                        record.ClassName = name;
                }
            }

            if (asset.SoftPackageReferenceList != null)
            {
                for (int i = 0; i < asset.SoftPackageReferenceList.Count; i++)
                {
                    string renamed = RenameName(asset.SoftPackageReferenceList[i].Value, oldName, name);
                    if (renamed != null)
                        asset.SoftPackageReferenceList[i] = new FString(renamed);
                }
            }
        }


        /* The old map name on its own or as the last part of a package path becomes the new name; anything else is left as it is. */
        private static string RenameName(string text, string oldName, string name)
        {
            if (string.IsNullOrEmpty(text))
                return null;

            if (string.Equals(text, oldName, StringComparison.Ordinal))
                return name;

            if (text.EndsWith("/" + oldName, StringComparison.Ordinal))
                return text.Substring(0, text.Length - oldName.Length) + name;

            return null;
        }


        private static bool IsUnrealEngine5(EGame game)
        {
            return (Convert.ToUInt32(game) >> 24) >= 5;
        }


        /*
            * Size and cells of one layer. Every cell is written with both its tile set and its index, the empty ones with none and -1:
            * values equal to Paper2D's defaults are read the same written out or not.
        */
        private static void WriteLayer(UAsset asset, NormalExport layerExport, TileMap map, int layerIndex, Func<int, string> findTileSet)
        {
            TileLayer layer = map.Layers[layerIndex];
            SetInt(asset, layerExport.Data, "LayerWidth", map.Width, layerPropertyOrder);
            SetInt(asset, layerExport.Data, "LayerHeight", map.Height, layerPropertyOrder);
            SetInt(asset, layerExport.Data, "AllocatedWidth", map.Width, layerPropertyOrder);
            SetInt(asset, layerExport.Data, "AllocatedHeight", map.Height, layerPropertyOrder);

            ArrayPropertyData cells = Find<ArrayPropertyData>(layerExport.Data, "AllocatedCells");
            if (cells == null)
            {
                cells = new ArrayPropertyData(Name(asset, "AllocatedCells"));
                cells.ArrayType = Name(asset, "StructProperty");
                Insert(layerExport.Data, cells, layerPropertyOrder);
            }


            /* The tile set painted cells of this layer use: the one the package already has, else the one the game uses for this layer. */
            FPackageIndex tileSet = cells.Value == null ? null : cells.Value.OfType<StructPropertyData>().Select(cell => Find<ObjectPropertyData>(cell.Value, "TileSet")).Where(reference => reference != null && reference.Value != null && reference.Value.Index != 0).Select(reference => reference.Value).FirstOrDefault();
            if (tileSet == null && layer.Painted.Any(isPainted => isPainted))
            {
                string tileSetPath = findTileSet == null ? null : findTileSet(layerIndex);
                if (string.IsNullOrEmpty(tileSetPath))
                    throw new TemplateException(T("ErrorUassetTileSet", layerIndex + 1));

                tileSet = AddTileSetImport(asset, tileSetPath);
            }


            StructPropertyData sample = cells.Value == null ? null : cells.Value.OfType<StructPropertyData>().FirstOrDefault();
            FName structType = sample != null ? sample.StructType : Name(asset, "PaperTileInfo");
            FName cellsName = cells.Name;
            if (cells.DummyStruct == null)
                cells.DummyStruct = new StructPropertyData(cellsName, structType);

            PropertyData[] values = new PropertyData[map.Width * map.Height];
            for (int index = 0; index < values.Length; index++)
            {
                bool isPainted = layer.Painted[index];

                ObjectPropertyData tileSetValue = new ObjectPropertyData(Name(asset, "TileSet"));
                tileSetValue.Value = isPainted ? tileSet : FPackageIndex.FromRawIndex(0);

                IntPropertyData indexValue = new IntPropertyData(Name(asset, "PackedTileIndex"));
                indexValue.Value = isPainted ? layer.Cells[index] : TileLayer.EmptyCell;

                StructPropertyData cell = new StructPropertyData(cellsName, structType);
                cell.Value = new List<PropertyData> { tileSetValue, indexValue };
                values[index] = cell;
            }

            cells.Value = values;
        }


        /* "/Game/Folder/Name.Name": the package import, then the tile set inside it, each added once. */
        private static FPackageIndex AddTileSetImport(UAsset asset, string objectPath)
        {
            int dot = objectPath.LastIndexOf('.');
            string packageName = dot > 0 ? objectPath.Substring(0, dot) : objectPath;
            string objectName = dot > 0 ? objectPath.Substring(dot + 1) : objectPath.Substring(objectPath.LastIndexOf('/') + 1);

            FPackageIndex packageIndex = FindImport(asset, packageName, null);
            if (packageIndex == null)
                packageIndex = asset.AddImport(new Import(Name(asset, "/Script/CoreUObject"), Name(asset, "Package"), FPackageIndex.FromRawIndex(0), Name(asset, packageName), false));

            FPackageIndex tileSetIndex = FindImport(asset, objectName, packageIndex);
            if (tileSetIndex == null)
                tileSetIndex = asset.AddImport(new Import(Name(asset, "/Script/Paper2D"), Name(asset, "PaperTileSet"), packageIndex, Name(asset, objectName), false));

            return tileSetIndex;
        }


        private static FPackageIndex FindImport(UAsset asset, string objectName, FPackageIndex outer)
        {
            for (int i = 0; i < asset.Imports.Count; i++)
            {
                Import import = asset.Imports[i];
                bool isSameOuter = outer == null ? import.OuterIndex == null || import.OuterIndex.Index == 0 : import.OuterIndex != null && import.OuterIndex.Index == outer.Index;
                if (isSameOuter && string.Equals(import.ObjectName.ToString(), objectName, StringComparison.OrdinalIgnoreCase))
                    return FPackageIndex.FromImport(i);
            }

            return null;
        }


        /* Sets an int property, adding it where Paper2D declares it when the package left it out. */
        private static void SetInt(UAsset asset, List<PropertyData> data, string name, int value, string[] order)
        {
            IntPropertyData property = Find<IntPropertyData>(data, name);
            if (property == null)
            {
                property = new IntPropertyData(Name(asset, name));
                Insert(data, property, order);
            }

            property.Value = value;
        }


        /* The map's Draft switch: written when it's on, left out when it's off, which is its default, so an undrafted map reads as one. */
        private static void SetDraft(UAsset asset, List<PropertyData> data, bool isDraft)
        {
            BoolPropertyData property = Find<BoolPropertyData>(data, "Draft");
            if (isDraft == false)
            {
                if (property != null)
                    data.Remove(property);
                return;
            }

            if (property == null)
            {
                property = new BoolPropertyData(Name(asset, "Draft"));
                data.Add(property);
            }

            property.Value = true;
        }


        /* Before the first property Paper2D declares after it, else last. */
        private static void Insert(List<PropertyData> data, PropertyData property, string[] order)
        {
            int rank = Array.IndexOf(order, property.Name.ToString());
            int position = data.Count;
            for (int i = 0; i < data.Count; i++)
            {
                int otherRank = Array.IndexOf(order, data[i].Name.ToString());
                if (rank >= 0 && otherRank > rank)
                {
                    position = i;
                    break;
                }
            }

            data.Insert(position, property);
        }


        private static T Find<T>(IEnumerable<PropertyData> data, string name) where T : PropertyData
        {
            return data == null ? null : data.OfType<T>().FirstOrDefault(property => property.Name != null && property.Name.ToString() == name);
        }


        /* A name of the package's name map, added to it if it isn't there yet. */
        private static FName Name(UAsset asset, string text)
        {
            asset.AddNameReference(new FString(text));
            return new FName(asset, text, 0);
        }


        private static void WriteAtomically(string path, byte[] bytes)
        {
            string temporaryPath = path + ".tmp";
            File.WriteAllBytes(temporaryPath, bytes);
            File.Move(temporaryPath, path, true);
        }
    }
}
