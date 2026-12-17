using System;
using System.IO;
using System.Threading.Tasks;

using CUE4Parse.Compression;

using static DBDProceduralPlanner.Localization;






namespace DBDProceduralPlanner
{
    /* Oodle decompresses most Unreal Engine archives, CUE4Parse needs it before anything is read. */
    public static class Oodle
    {
        /* The current library first, the older one FModel used to ship second. */
        private static readonly string[] dllNames = new string[] { "oodle-data-shared.dll", "oo2core_9_win64.dll" };


        /* Uses a DLL next to the program, CUE4Parse downloads one when there's none. */
        public static async Task<bool> EnsureInitializedAsync(Action<string> log)
        {
            string dllPath = null;

            foreach (string dllName in dllNames)
            {
                string candidate = Path.Combine(AppContext.BaseDirectory, dllName);
                if (File.Exists(candidate))
                {
                    dllPath = candidate;
                    break;
                }
            }

            if (dllPath == null)
                log(T("OodleDownloading", dllNames[0]));


            try
            {
                await Task.Run(() => OodleHelper.Initialize(dllPath));
                return true;
            }
            catch (Exception ex)
            {
                log(T("Error", ex.Message));
                log(T("OodleFailed", dllNames[0]));
                return false;
            }
        }
    }
}
