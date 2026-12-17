using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;

using static DBDProceduralPlanner.Localization;






namespace DBDProceduralPlanner
{
    /*
        * A planner project: a map and the template it started from, as JSON. One row of cells per line, a cell is its PackedTileIndex
        * when a tile is painted there and null when it's empty, exactly what the game's tile map stores.
    */
    public static class ProjectFile
    {
        public const string Extension = ".dbdplan";
        private const string formatName = "DBDProceduralPlanner";
        private const int formatVersion = 1;


        public static void Save(TileMap map, string path)
        {
            JsonWriterOptions options = new JsonWriterOptions();
            options.Indented = true;

            using (MemoryStream stream = new MemoryStream())
            {
                using (Utf8JsonWriter writer = new Utf8JsonWriter(stream, options))
                {
                    writer.WriteStartObject();
                    writer.WriteString("format", formatName);
                    writer.WriteNumber("version", formatVersion);
                    writer.WriteString("name", map.Name);
                    writer.WriteString("template", map.TemplatePath);
                    if (map.TemplateSource.Length > 0)
                        writer.WriteString("templateSource", map.TemplateSource);
                    if (map.IsDraft)
                        writer.WriteBoolean("draft", true);
                    writer.WriteNumber("width", map.Width);
                    writer.WriteNumber("height", map.Height);

                    writer.WriteStartArray("layers");
                    foreach (TileLayer layer in map.Layers)
                    {
                        writer.WriteStartObject();
                        writer.WriteString("name", layer.Name);

                        writer.WriteStartArray("rows");
                        for (int y = 0; y < map.Height; y++)
                            writer.WriteRawValue(FormatRow(layer, y, map.Width));
                        writer.WriteEndArray();

                        writer.WriteEndObject();
                    }
                    writer.WriteEndArray();

                    writer.WriteEndObject();
                }

                /* Written next to the target first, so a failed write never leaves half a project behind. */
                string temporaryPath = path + ".tmp";
                File.WriteAllBytes(temporaryPath, stream.ToArray());
                File.Move(temporaryPath, path, true);
            }
        }


        private static string FormatRow(TileLayer layer, int y, int width)
        {
            StringBuilder row = new StringBuilder("[");

            for (int x = 0; x < width; x++)
            {
                int index = y * width + x;
                if (x > 0)
                    row.Append(", ");

                row.Append(layer.Painted[index] ? layer.Cells[index].ToString() : "null");
            }

            return row.Append(']').ToString();
        }






        /* Throws a TemplateException with a localized message when the file isn't a project this version can read. */
        public static TileMap Load(string path)
        {
            JsonDocument document;
            try
            {
                document = JsonDocument.Parse(File.ReadAllText(path));
            }
            catch (JsonException ex)
            {
                throw new TemplateException(T("ErrorProjectJson", ex.Message));
            }


            using (document)
            {
                JsonElement root = document.RootElement;
                if (root.ValueKind != JsonValueKind.Object || GetString(root, "format") != formatName)
                    throw new TemplateException(T("ErrorNotProject"));

                int version = GetInt(root, "version", 0);
                if (version < 1 || version > formatVersion)
                    throw new TemplateException(T("ErrorProjectVersion", version));


                int width = GetInt(root, "width", 0);
                int height = GetInt(root, "height", 0);
                if (width < 1 || height < 1 || width > TileMap.MaximumSide || height > TileMap.MaximumSide)
                    throw new TemplateException(T("ErrorMapSize", width, height, TileMap.MaximumSide));

                JsonElement layersElement;
                if (root.TryGetProperty("layers", out layersElement) == false || layersElement.ValueKind != JsonValueKind.Array)
                    throw new TemplateException(T("ErrorNoLayers"));


                List<TileLayer> layers = new List<TileLayer>();
                foreach (JsonElement layerElement in layersElement.EnumerateArray())
                    layers.Add(ReadLayer(layerElement, layers.Count, width, height));

                string name = GetString(root, "name");
                TileMap map = TileMap.FromLayers(name.Length > 0 ? name : Path.GetFileNameWithoutExtension(path), width, height, layers);
                map.TemplatePath = GetString(root, "template");
                map.TemplateSource = GetString(root, "templateSource");

                JsonElement draft;
                map.IsDraft = root.TryGetProperty("draft", out draft) && draft.ValueKind == JsonValueKind.True;

                return map;
            }
        }


        /* Rows past the map, cells past a row and anything that isn't a number are left empty. */
        private static TileLayer ReadLayer(JsonElement layerElement, int index, int width, int height)
        {
            string name = layerElement.ValueKind == JsonValueKind.Object ? GetString(layerElement, "name") : "";
            TileLayer layer = new TileLayer(name.Length > 0 ? name : TileMap.GetDefaultLayerName(index), width * height);

            JsonElement rows;
            if (layerElement.ValueKind != JsonValueKind.Object || layerElement.TryGetProperty("rows", out rows) == false || rows.ValueKind != JsonValueKind.Array)
                return layer;


            int y = 0;
            foreach (JsonElement row in rows.EnumerateArray())
            {
                if (y >= height)
                    break;

                if (row.ValueKind == JsonValueKind.Array)
                {
                    int x = 0;
                    foreach (JsonElement cell in row.EnumerateArray())
                    {
                        int packed;
                        if (x < width && cell.ValueKind == JsonValueKind.Number && cell.TryGetInt32(out packed))
                        {
                            layer.Painted[y * width + x] = true;
                            layer.Cells[y * width + x] = packed;
                        }

                        x++;
                    }
                }

                y++;
            }

            return layer;
        }


        private static string GetString(JsonElement element, string name)
        {
            JsonElement value;
            return element.TryGetProperty(name, out value) && value.ValueKind == JsonValueKind.String ? value.GetString() ?? "" : "";
        }


        private static int GetInt(JsonElement element, string name, int fallback)
        {
            JsonElement value;
            int number;
            return element.TryGetProperty(name, out value) && value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out number) ? number : fallback;
        }
    }
}
