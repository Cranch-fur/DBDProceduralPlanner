using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows.Forms;

using LightWinUI3;






namespace DBDProceduralPlanner
{
    internal static class Program
    {
        static void ExceptionHandler(object sender, ThreadExceptionEventArgs e)
        {
            string exceptionData = e.Exception.ToString();


            try
            {
                string logFile = Path.Combine(Path.GetTempPath(), $"[{DateTime.UtcNow.ToString("yyyy-MM-dd HH-mm-ss")}] DBDProceduralPlanner Fatal Error.txt");
                File.WriteAllText(logFile, exceptionData);
            }
            catch
            {
                /* The message box below still shows the error. */
            }

            LightMessageBox.Show(exceptionData, "DBDProceduralPlanner Fatal Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }




        [STAThread]
        static void Main(string[] arguments)
        {
            /* Visual styles, default text rendering and per-monitor DPI, as set in the project file. */
            ApplicationConfiguration.Initialize();
            Application.ThreadException += new ThreadExceptionEventHandler(ExceptionHandler);


            /* The language picked last time, or the system language, English when it isn't supported. */
            Settings.Load();
            Localization.Current = Localization.Languages.FirstOrDefault(language => language.Code == Settings.LanguageCode) ?? Localization.SystemDefault();


            /* A project passed on the command line (or dropped on the .exe) opens right away. */
            string startupProject = arguments.Length > 0 ? arguments[0] : "";
            Application.Run(new MainForm(startupProject));
        }
    }
}
