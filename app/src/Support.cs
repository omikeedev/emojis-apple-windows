using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media;
using Microsoft.Win32;

namespace EmojisApple
{
    // WPF não tem letter-spacing.
    sealed class TrackedText : FrameworkElement
    {
        readonly GlyphTypeface face;
        readonly double size, track;
        readonly Brush brush;
        readonly string text;

        public TrackedText(GlyphTypeface face, double size, double trackEm, Brush brush, string text)
        {
            this.face = face; this.size = size; this.track = trackEm * size; this.brush = brush; this.text = text;
        }

        double Baseline { get { return Math.Round(face.CapsHeight * size); } }

        protected override Size MeasureOverride(Size available)
        {
            double w = 0;
            for (int i = 0; i < text.Length; i++) w += Advance(text[i]) + (i < text.Length - 1 ? track : 0);
            return new Size(Math.Ceiling(w), Baseline + Math.Ceiling(size * 0.22));
        }

        protected override void OnRender(DrawingContext dc)
        {
            var idx = new List<ushort>(); var adv = new List<double>();
            for (int i = 0; i < text.Length; i++)
            {
                idx.Add(Glyph(text[i]));
                adv.Add(Advance(text[i]) + (i < text.Length - 1 ? track : 0));
            }
            var run = new GlyphRun(face, 0, false, size, (float)VisualTreeHelper.GetDpi(this).PixelsPerDip,
                idx, new Point(0, Baseline), adv, null, null, null, null, null, null);
            dc.DrawGlyphRun(brush, run);
        }

        ushort Glyph(char c)
        {
            ushort g;
            return face.CharacterToGlyphMap.TryGetValue(c, out g) ? g : (ushort)0;
        }

        double Advance(char c) { return face.AdvanceWidths[Glyph(c)] * size; }
    }

    static class Assets
    {
        public static FontFamily Poppins;
        public static GlyphTypeface ExtraBold;

        public static void Load()
        {
            string dir = Path.Combine(Path.GetTempPath(), "EmojisApple", "fonts-1");
            Directory.CreateDirectory(dir);
            var asm = Assembly.GetExecutingAssembly();
            foreach (string n in new[] { "Poppins-Regular.ttf", "Poppins-Medium.ttf", "Poppins-SemiBold.ttf", "Poppins-ExtraBold.ttf" })
            {
                string p = Path.Combine(dir, n);
                if (File.Exists(p)) continue;
                using (var s = asm.GetManifestResourceStream("EmojisApple." + n))
                using (var f = File.Create(p)) s.CopyTo(f);
            }
            Poppins = new FontFamily(new Uri("file:///" + dir.Replace('\\', '/') + "/"), "./#Poppins");
            ExtraBold = new GlyphTypeface(new Uri(Path.Combine(dir, "Poppins-ExtraBold.ttf")));
        }
    }

    static class SystemState
    {
        public static readonly string SysFont =
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), @"Fonts\seguiemj.ttf");
        public static readonly string WorkDir =
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "EmojisApple");

        public static bool AppleInstalled() { return AppleFont.IsColorBitmapFont(SysFont); }

        public static bool SwapPending(string marker)
        {
            using (var k = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\Session Manager"))
            {
                var v = k == null ? null : k.GetValue("PendingFileRenameOperations") as string[];
                return v != null && v.Any(x => x.IndexOf(marker, StringComparison.OrdinalIgnoreCase) >= 0);
            }
        }

        // Firefox e derivados trazem a própria pasta de fontes, com TwemojiMozilla.ttf.
        public static List<string> FirefoxFontDirs()
        {
            var roots = new[] {
                Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
                Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs"),
            };
            var found = new List<string>();
            foreach (string r in roots.Where(x => !string.IsNullOrEmpty(x) && Directory.Exists(x)).Distinct())
            {
                string[] subs;
                try { subs = Directory.GetDirectories(r); } catch { continue; }
                foreach (string s in subs)
                {
                    string f = Path.Combine(s, "fonts");
                    if (File.Exists(Path.Combine(f, "TwemojiMozilla.ttf")) && !found.Contains(f)) found.Add(f);
                }
            }
            return found;
        }
    }

    sealed class Step
    {
        public double Fraction;   // -1 = indeterminado
        public string Text;
        public Step(double fraction, string text) { Fraction = fraction; Text = text; }
    }

    interface IInstaller
    {
        Task Install(IProgress<Step> progress);
        Task Restore(IProgress<Step> progress);
    }

    sealed class SimulatedInstaller : IInstaller
    {
        public async Task Install(IProgress<Step> p)
        {
            const double total = 244.5;
            for (int i = 0; i <= 100; i++)
            {
                p.Report(new Step(i / 100.0, string.Format("{0:0} / {1:0} MB", total * i / 100, total)));
                await Task.Delay(28);
            }
            p.Report(new Step(-1, "instalando"));
            await Task.Delay(1100);
        }

        public async Task Restore(IProgress<Step> p)
        {
            p.Report(new Step(-1, "voltando"));
            await Task.Delay(900);
        }
    }
}
