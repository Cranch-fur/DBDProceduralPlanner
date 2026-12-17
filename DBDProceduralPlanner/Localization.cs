using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.Json;






namespace DBDProceduralPlanner
{
    public sealed class Language
    {
        public string Code { get; private set; }
        public string NativeName { get; private set; }
        public IReadOnlyDictionary<string, string> Strings { get; private set; }


        public Language(string code, string nativeName, IReadOnlyDictionary<string, string> strings)
        {
            this.Code = code;
            this.NativeName = nativeName;
            this.Strings = strings;
        }


        public bool IsRightToLeft
        {
            get { return this.Code == "ar" || this.Code == "ur"; }
        }


        public override string ToString()
        {
            return this.NativeName;
        }
    }






    /*
        * Interface strings, one embedded JSON file per language in the Languages folder.
        * A string missing from a translation falls back to English.
    */
    public static class Localization
    {
        private static readonly string[] languageOrder = new string[] { "en", "zh", "hi", "es", "ar", "fr", "bn", "pt", "ru", "id", "ur", "de", "ja", "mr", "vi", "te", "ha", "tr" };
        private static readonly Language english;


        public static IReadOnlyList<Language> Languages { get; private set; }
        public static Language Current { get; set; }


        static Localization()
        {
            Languages = languageOrder.Select(LoadLanguage).Where(language => language != null).ToList();
            english = Languages.First(language => language.Code == "en");
            Current = english;
        }


        private static Language LoadLanguage(string code)
        {
            using (Stream stream = Assembly.GetExecutingAssembly().GetManifestResourceStream($"Languages.{code}.json"))
            {
                if (stream == null)
                    return null;

                Dictionary<string, string> strings = JsonSerializer.Deserialize<Dictionary<string, string>>(stream) ?? new Dictionary<string, string>();

                string nativeName;
                if (strings.TryGetValue("_name", out nativeName) == false)
                    nativeName = code;

                return new Language(code, nativeName, strings);
            }
        }


        /* The language Windows is set to, English when it isn't one of ours. */
        public static Language SystemDefault()
        {
            string systemCode = CultureInfo.CurrentUICulture.TwoLetterISOLanguageName;
            return Languages.FirstOrDefault(language => language.Code == systemCode) ?? english;
        }


        public static string T(string key)
        {
            string value;
            if (Current.Strings.TryGetValue(key, out value))
                return value;

            if (english.Strings.TryGetValue(key, out value))
                return value;

            return key;
        }


        public static string T(string key, params object[] args)
        {
            return string.Format(T(key), args);
        }
    }
}
