using System;
using System.Reflection;
using System.Runtime.Versioning;
using System.Windows;

[assembly: TargetFramework(".NETFramework,Version=v4.8", FrameworkDisplayName = ".NET Framework 4.8")]
[assembly: AssemblyTitle("Mudar Emojis")]
[assembly: AssemblyDescription("Troca os emojis do Windows pelos do iPhone")]
[assembly: AssemblyCompany("Mikeedev")]
[assembly: AssemblyProduct("Mudar Emojis")]
[assembly: AssemblyCopyright("Copyright © 2026 Mikeedev")]
[assembly: AssemblyVersion("1.0.2.0")]
[assembly: AssemblyFileVersion("1.0.2.0")]
[assembly: AssemblyInformationalVersion("1.0.2")]

namespace EmojisApple
{
    static class Program
    {
        static bool quiet;

        // --demo: simula a instalação. --shot DIR: salva um PNG de cada estado e fecha.
        [STAThread]
        static int Main(string[] args)
        {
            var app = new Application { ShutdownMode = ShutdownMode.OnMainWindowClose };
            app.DispatcherUnhandledException += (s, e) => { Crash(e.Exception); e.Handled = true; app.Shutdown(1); };
            AppDomain.CurrentDomain.UnhandledException += (s, e) => Crash(e.ExceptionObject as Exception);
            Assets.Load();
            string shot = Arg(args, "--shot");
            quiet = shot != null;
            bool demo = shot != null || Array.IndexOf(args, "--demo") >= 0;
            IInstaller installer = demo ? (IInstaller)new SimulatedInstaller() : new RealInstaller();
            var ui = new MainUi(installer, demo);
            if (shot != null)
            {
                ui.Win.WindowStartupLocation = WindowStartupLocation.Manual;
                ui.Win.Left = -20000; ui.Win.Top = -20000; ui.Win.ShowActivated = false;
                ui.Win.ContentRendered += delegate { ui.Shoot(shot); app.Shutdown(); };
            }
            app.Run(ui.Win);
            return 0;
        }

        static void Crash(Exception ex)
        {
            string log = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "EmojisApple", "erro.txt");
            try
            {
                System.IO.Directory.CreateDirectory(System.IO.Path.GetDirectoryName(log));
                System.IO.File.WriteAllText(log, DateTime.Now.ToString("s") + Environment.NewLine + ex);
            }
            catch { }
            if (!quiet) MessageBox.Show("Algo deu errado e o app precisa fechar.\n\nDetalhes salvos em:\n" + log,
                "Mudar Emojis", MessageBoxButton.OK, MessageBoxImage.Error);
        }

        static string Arg(string[] args, string name)
        {
            int i = Array.IndexOf(args, name);
            return i >= 0 && i + 1 < args.Length ? args[i + 1] : null;
        }
    }
}
