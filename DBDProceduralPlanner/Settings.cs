using System;

using Microsoft.Win32;

using LightWinUI3;






namespace DBDProceduralPlanner
{
    /*
        * What the window remembers between runs, in HKEY_CURRENT_USER\SOFTWARE\DBDProceduralPlanner:
        * the theme, the language and how the game's archives were opened last time.
    */
    public static class Settings
    {
        private const string keyPath = @"SOFTWARE\DBDProceduralPlanner";


        /* Empty until a language was picked, the Windows language is used then. */
        public static string LanguageCode { get; private set; } = "";


        /* Null until a theme was picked, the Windows setting is followed then. */
        public static ThemeMode? Theme { get; private set; } = null;


        public static string PaksFolder { get; private set; } = "";
        public static string EngineVersion { get; private set; } = "";
        public static string AesKey { get; private set; } = "";
        public static string MappingsPath { get; private set; } = "";


        /* The clock and the cardinal directions around the map, off until turned on. */
        public static bool IsCompassShown { get; private set; } = false;

        /* Tiles matched by the rules of old game versions (see TileCatalog.IsLegacy), off until turned on. */
        public static bool IsLegacyTiles { get; private set; } = false;


        public static void Load()
        {
            try
            {
                using (RegistryKey key = Registry.CurrentUser.OpenSubKey(keyPath))
                {
                    if (key == null)
                        return;

                    LanguageCode = Convert.ToString(key.GetValue("Language", ""));
                    PaksFolder = Convert.ToString(key.GetValue("PaksFolder", ""));
                    EngineVersion = Convert.ToString(key.GetValue("EngineVersion", ""));
                    AesKey = Convert.ToString(key.GetValue("AesKey", ""));
                    MappingsPath = Convert.ToString(key.GetValue("MappingsPath", ""));
                    IsCompassShown = Convert.ToString(key.GetValue("Compass", "")) == "1";
                    IsLegacyTiles = Convert.ToString(key.GetValue("LegacyTiles", "")) == "1";

                    ThemeMode theme;
                    string themeName = Convert.ToString(key.GetValue("Theme", ""));
                    if (Enum.TryParse(themeName, true, out theme) && Enum.IsDefined(typeof(ThemeMode), theme) && theme != ThemeMode.System)
                        Theme = theme;
                }
            }
            catch
            {
                /* An unreadable key is treated like a missing one. */
            }
        }


        public static void SetLanguage(string code)
        {
            if (code == LanguageCode)
                return;

            LanguageCode = code;
            Save("Language", code);
        }


        public static void SetTheme(ThemeMode theme)
        {
            if (Theme.HasValue && Theme.Value == theme)
                return;

            Theme = theme;
            Save("Theme", theme.ToString());
        }


        public static void SetCompassShown(bool isShown)
        {
            if (isShown == IsCompassShown)
                return;

            IsCompassShown = isShown;
            Save("Compass", isShown ? "1" : "0");
        }


        public static void SetLegacyTiles(bool isLegacy)
        {
            if (isLegacy == IsLegacyTiles)
                return;

            IsLegacyTiles = isLegacy;
            Save("LegacyTiles", isLegacy ? "1" : "0");
        }


        /* Saved once the archives were opened with them. */
        public static void SetArchive(string paksFolder, string engineVersion, string aesKey, string mappingsPath)
        {
            PaksFolder = paksFolder;
            EngineVersion = engineVersion;
            AesKey = aesKey;
            MappingsPath = mappingsPath;

            Save("PaksFolder", paksFolder);
            Save("EngineVersion", engineVersion);
            Save("AesKey", aesKey);
            Save("MappingsPath", mappingsPath);
        }


        private static void Save(string name, string value)
        {
            try
            {
                using (RegistryKey key = Registry.CurrentUser.CreateSubKey(keyPath))
                {
                    key.SetValue(name, value, RegistryValueKind.String);
                }
            }
            catch
            {
                /* A value that can't be written only costs the choice on the next run. */
            }
        }
    }
}
