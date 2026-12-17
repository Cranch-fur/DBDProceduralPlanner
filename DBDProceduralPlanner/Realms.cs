using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;






namespace DBDProceduralPlanner
{
    /* One row of the game's realm table (LevelGen_ThemePropertiesDB): a ThemeNumber and the maps built from its tiles. */
    public sealed class Realm
    {
        /* ThemeNumber, the realm a tile map's Numbers point to. */
        public int Number { get; private set; }

        /* Its folder in TiledMaps/Completed/ without the number, e.g. "Industrial". */
        public string Codename { get; private set; }

        /* ThemeName in ProceduralMaps, e.g. "The MacMillan Estate". */
        public string Name { get; private set; }

        /* Start of its maps' MapId, e.g. "Ind" for Ind_CoalTower. Empty when it has no procedural maps. */
        public string Prefix { get; private set; }

        /* Its procedural maps, as the game shows them. */
        public string Maps { get; private set; }


        public Realm(int number, string codename, string name, string prefix, string maps)
        {
            this.Number = number;
            this.Codename = codename;
            this.Name = name;
            this.Prefix = prefix;
            this.Maps = maps;
        }
    }






    /*
        * Realms 1 - 26. Folder numbers come from ProceduralLevelGeneration/TiledMaps/Completed/ and the realm plugins (Plugins/Realms/Realm_26Liminal),
        * names and maps from Data/ProceduralMaps. 11 is the tutorial (GYM), 26 is the last number a Number can reach.
        * A realm the list doesn't know is added from its folder name when the archives load.
    */
    public static class Realms
    {
        private static readonly Regex realmFolder = new Regex(@"/(?:Realm_(?<number>\d+)(?<name>[A-Za-z]+)|(?:Tiles|Completed)/(?<number>\d+)-(?<name>[A-Za-z]+))/", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        private static Realm[] realms = new Realm[]
        {
            new Realm(1, "Industrial", "The MacMillan Estate", "Ind", "Ironworks of Misery, Coal Tower, Suffocation Pit, Shelter Woods, Groaning Storehouse"),
            new Realm(2, "Junkyard", "Autohaven Wreckers", "Jnk", "Wretched Shop, Azarov’s Resting Place, Blood Lodge, Wreckers’ Yard, Gas Heaven"),
            new Realm(3, "Farm", "Coldwind Farm", "Frm", "The Thompson House, Rancid Abattoir, Torment Creek, Rotten Fields, Fractured Cowshed"),
            new Realm(4, "Asylum", "Crotus Prenn Asylum", "Asy", "Disturbed Ward, Father Campbell’s Chapel"),
            new Realm(5, "Suburbs", "Haddonfield", "", ""),
            new Realm(6, "Swamp", "Backwater Swamp", "Swp", "The Pale Rose, Grim Pantry"),
            new Realm(7, "Hospital", "Léry’s Memorial Institute", "Hos", "Treatment Theater"),
            new Realm(8, "Boreal", "Red Forest", "Brl", "Mother’s Dwelling, The Temple of Purgation"),
            new Realm(9, "England", "Springwood", "Eng", "Badham Preschool I – V"),
            new Realm(10, "Finland", "Gideon Meat Plant", "Fin", "The Game"),
            new Realm(11, "GYM", "Tutorial", "", ""),
            new Realm(12, "Haiti", "Yamaoka Estate", "Hti", "Family Residence, Sanctum of Wrath"),
            new Realm(13, "Kenya", "Ormond", "Kny", "Mount Ormond Resort"),
            new Realm(14, "Qatar", "Hawkins National Laboratory", "Qat", "The Underground Complex"),
            new Realm(15, "Ukraine", "Grave of Glenvale", "Ukr", "Dead Dawg Saloon"),
            new Realm(16, "Wales", "Silent Hill", "Wal", "Midwich Elementary School"),
            new Realm(17, "Eclipse", "Raccoon City", "Ecl", "Raccoon City Police Station East Wing, West Wing"),
            new Realm(18, "Ion", "Forsaken Boneyard", "Ion", "Eyrie of Crows, Dead Sands"),
            new Realm(19, "Meteor", "Withered Isle", "Mtr", "Garden of Joy"),
            new Realm(20, "Quantum", "The Decimated Borgo", "Qtm", "The Shattered Square, Forgotten Ruins"),
            new Realm(21, "Umbra", "Dvarka Deepwood", "Uba", "Toba Landing"),
            new Realm(22, "Wormhole", "Dvarka Deepwood", "Wrm", "Nostromo Wreckage"),
            new Realm(23, "Applepie", "Withered Isle", "Apl", "Greenville Square, Freddy Fazbear’s Pizza, Fallen Refuge"),
            new Realm(24, "Gelato", "Ormond", "Glo", "Ormond Lake Mine"),
            new Realm(25, "Quiche", "Sleepless District", "Qui", "Trickster’s Delusion"),
            new Realm(26, "Liminal", "Liminal", "", "")
        };


        public static IReadOnlyList<Realm> All
        {
            get { return realms; }
        }


        /*
            * Adds the realms that have folders in the archives but aren't in the list, named after their folder, e.g. "Realm_27Something".
            * Runs once per load, off the interface thread; the list is swapped whole so readers never see half of it.
        */
        public static void Discover(IEnumerable<string> paths)
        {
            Dictionary<int, string> found = new Dictionary<int, string>();

            foreach (string path in paths)
            {
                Match match = realmFolder.Match(path);
                int number;
                if (match.Success == false || int.TryParse(match.Groups["number"].Value, out number) == false)
                    continue;

                if (number > 0 && number <= TileMap.MaximumRealm && found.ContainsKey(number) == false && realms.Any(realm => realm.Number == number) == false)
                    found[number] = match.Groups["name"].Value;
            }

            if (found.Count == 0)
                return;

            List<Realm> merged = realms.ToList();
            foreach (KeyValuePair<int, string> pair in found)
                merged.Add(new Realm(pair.Key, pair.Value, pair.Value, "", ""));

            realms = merged.OrderBy(realm => realm.Number).ToArray();
        }


        /* Null for a number no realm uses. */
        public static Realm Find(int number)
        {
            return realms.FirstOrDefault(realm => realm.Number == number);
        }


        /* MapIds are "<Prefix>_<Name>" in any letter case, e.g. ind_storehouse. 0 when the prefix matches no realm. */
        public static int FindByMapName(string mapName)
        {
            int separator = mapName.IndexOf('_');
            if (separator <= 0)
                return 0;

            string prefix = mapName.Substring(0, separator);
            Realm realm = realms.FirstOrDefault(candidate => candidate.Prefix.Length > 0 && string.Equals(candidate.Prefix, prefix, StringComparison.OrdinalIgnoreCase));

            return realm == null ? 0 : realm.Number;
        }


        /* A folder of TiledMaps/Completed/ is "<Number>-<Codename>", e.g. "01-Industrial". 0 when it doesn't start with a number. */
        public static int FindByFolder(string folderName)
        {
            int dash = folderName.IndexOf('-');
            string numberText = dash > 0 ? folderName.Substring(0, dash) : folderName;

            int number;
            return int.TryParse(numberText, out number) ? number : 0;
        }
    }
}
