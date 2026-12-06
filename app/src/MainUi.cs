using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Reflection;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Shell;
using System.Windows.Threading;
using Path = System.IO.Path;

namespace EmojisApple
{
    enum Phase { Ready, Working, Done, Installed, RestoreDone, Error }

    sealed class MainUi
    {
        static readonly int[] Samples = { 0x1F602, 0x1F979, 0x1F525, 0x1F44D, 0x2764, 0x1F60D, 0x1F680, 0x1F355 };
        public const string FontUrl = "https://github.com/samuelngs/apple-emoji-ttf/releases/latest/download/AppleColorEmoji-Windows.ttf";
        static readonly string Version = "v" + Assembly.GetExecutingAssembly().GetName().Version.ToString(3);

        public readonly Window Win;
        readonly IInstaller installer;
        readonly bool demo;
        readonly Border root, progTrack, progFill;
        readonly Grid progInner, progDarkHost;
        readonly TextBlock emojisValue, errorText, progText, progTextDark;
        readonly Button primary, ghost, later;
        readonly Image winImg, appleImg;
        readonly FrameworkElement winCol, arrow;
        readonly DispatcherTimer cycle = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2.6) };
        List<ImageSource[]> pairs = new List<ImageSource[]>();   // [windows, apple]
        int current;
        Phase phase;

        static readonly IEasingFunction Ease = new CubicEase { EasingMode = EasingMode.EaseOut };

        public MainUi(IInstaller installer, bool demo)
        {
            this.installer = installer;
            this.demo = demo;
            string xaml;
            using (var s = Assembly.GetExecutingAssembly().GetManifestResourceStream("EmojisApple.Ui.xaml"))
            using (var r = new StreamReader(s)) xaml = r.ReadToEnd();
            Win = (Window)XamlReader.Parse(xaml);
            Win.FontFamily = Assets.Poppins;
            Win.TaskbarItemInfo = new TaskbarItemInfo();

            root = Find<Border>("Root"); progTrack = Find<Border>("ProgTrack"); progFill = Find<Border>("ProgFill");
            progInner = Find<Grid>("ProgInner"); progDarkHost = Find<Grid>("ProgDarkHost");
            emojisValue = Find<TextBlock>("EmojisValue");
            errorText = Find<TextBlock>("ErrorText"); progText = Find<TextBlock>("ProgText"); progTextDark = Find<TextBlock>("ProgTextDark");
            primary = Find<Button>("Primary"); ghost = Find<Button>("Ghost"); later = Find<Button>("Later");
            winImg = Find<Image>("WinImg"); appleImg = Find<Image>("AppleImg");
            winCol = Find<FrameworkElement>("WinCol"); arrow = Find<FrameworkElement>("Arrow");
            foreach (var img in new[] { winImg, appleImg })
            {
                img.RenderTransform = new ScaleTransform(1, 1);
                RenderOptions.SetBitmapScalingMode(img, BitmapScalingMode.HighQuality);
            }
            Find<TextBlock>("VersionTag").Text = "  ·  " + Version;

            BuildTitle();
            WireEvents();

            if (!demo && SystemState.AppleInstalled()) Apply(Phase.Installed, false);
            else if (!demo && SystemState.SwapPending("seguiemj_original_pending")) Apply(Phase.RestoreDone, false);
            else if (!demo && SystemState.SwapPending("seguiemj_apple_pending")) Apply(Phase.Done, false);
            else Apply(Phase.Ready, false);

            cycle.Tick += delegate { ShowPair(current + 1, true); };
            Win.Loaded += delegate { Entrance(); LoadPairsAsync(); };
        }

        T Find<T>(string name) where T : class { return (T)Win.FindName(name); }

        void BuildTitle()
        {
            var host = Find<StackPanel>("TitleHost");
            host.Children.Add(new TrackedText(Assets.ExtraBold, 30, -0.03, Brushes.White, "MUDAR EMOJIS"));
        }

        void WireEvents()
        {
            root.MouseLeftButtonDown += delegate(object s, MouseButtonEventArgs e) { if (e.ButtonState == MouseButtonState.Pressed) Win.DragMove(); };
            Find<Button>("MinBtn").Click += delegate { Win.WindowState = WindowState.Minimized; };
            Find<Button>("CloseBtn").Click += delegate { Win.Close(); };
            Win.KeyDown += delegate(object s, KeyEventArgs e) { if (e.Key == Key.Escape && phase != Phase.Working) Win.Close(); };

            var credit = Find<Button>("Credit");
            var tag = Find<TextBlock>("VersionTag");
            credit.Click += delegate { Process.Start("https://www.mikeedev.com"); };
            credit.MouseEnter += delegate { tag.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(0.7, TimeSpan.FromMilliseconds(200))); };
            credit.MouseLeave += delegate { tag.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(0, TimeSpan.FromMilliseconds(200))); };

            primary.Click += delegate
            {
                if (phase == Phase.Ready || phase == Phase.Error) RunInstall();
                else Reboot();
            };
            ghost.Click += delegate { RunRestore(); };
            later.Click += delegate { Win.Close(); };
            progInner.SizeChanged += delegate { progDarkHost.Width = progInner.ActualWidth; };
        }

        async void LoadPairsAsync()
        {
            List<ImageSource[]> loaded = null;
            try { loaded = await Task.Run(() => LoadPairs()); } catch { }
            if (loaded == null || loaded.Count == 0) return;
            pairs = loaded;
            ShowPair(0, true);
            if (pairs.Count > 1) cycle.Start();
        }

        static List<ImageSource[]> LoadPairs()
        {
            WindowsEmoji win = WindowsEmoji.TryLoad(SystemState.SysFont)
                               ?? WindowsEmoji.TryLoad(Path.Combine(SystemState.WorkDir, @"backup\seguiemj.ttf"));
            string cache = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "EmojisApple", "preview");
            Directory.CreateDirectory(cache);
            AppleFont apple = null;
            var result = new List<ImageSource[]>();
            foreach (int cp in Samples)
            {
                string cached = Path.Combine(cache, cp.ToString("x") + ".png");
                byte[] png = File.Exists(cached) ? File.ReadAllBytes(cached) : null;
                if (png == null)
                {
                    if (apple == null) apple = OpenAppleFont();
                    png = apple.GetPng(cp);
                    if (png != null) File.WriteAllBytes(cached, png);
                }
                if (png == null) continue;
                result.Add(new[] { win == null ? null : win.Render(cp), Bitmap(png) });
            }
            return result;
        }

        static AppleFont OpenAppleFont()
        {
            foreach (string local in new[] { SystemState.SysFont, Path.Combine(SystemState.WorkDir, "AppleColorEmoji-Windows.ttf") })
                if (File.Exists(local) && AppleFont.IsColorBitmapFont(local)) return new AppleFont(local);
            ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
            return new AppleFont(new HttpSource(FontUrl));
        }

        static ImageSource Bitmap(byte[] png)
        {
            var bmp = new BitmapImage();
            bmp.BeginInit();
            bmp.CacheOption = BitmapCacheOption.OnLoad;
            bmp.StreamSource = new MemoryStream(png);
            bmp.EndInit();
            bmp.Freeze();
            return bmp;
        }

        void ShowPair(int index, bool animate)
        {
            if (pairs.Count == 0) return;
            current = (index % pairs.Count + pairs.Count) % pairs.Count;
            var pair = pairs[current];
            bool hasWin = pair[0] != null;
            winCol.Visibility = arrow.Visibility = hasWin ? Visibility.Visible : Visibility.Collapsed;
            Swap(winImg, pair[0], animate, 0);
            Swap(appleImg, pair[1], animate, 110);
        }

        static void Swap(Image img, ImageSource src, bool animate, int delayMs)
        {
            var sc = (ScaleTransform)img.RenderTransform;
            if (!animate || img.Source == null)
            {
                img.Source = src;
                if (!animate) { img.BeginAnimation(UIElement.OpacityProperty, null); img.Opacity = 1; return; }
                Pop(img, delayMs);
                return;
            }
            var fade = new DoubleAnimation(0, TimeSpan.FromMilliseconds(150)) { BeginTime = TimeSpan.FromMilliseconds(delayMs) };
            fade.Completed += delegate { img.Source = src; Pop(img, 0); };
            img.BeginAnimation(UIElement.OpacityProperty, fade);
            sc.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(0.8, fade.Duration) { BeginTime = fade.BeginTime });
            sc.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(0.8, fade.Duration) { BeginTime = fade.BeginTime });
        }

        static void Pop(Image img, int delayMs)
        {
            var sc = (ScaleTransform)img.RenderTransform;
            var delay = TimeSpan.FromMilliseconds(delayMs);
            img.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(220)) { BeginTime = delay });
            var pop = new DoubleAnimation(0.6, 1, TimeSpan.FromMilliseconds(420))
            { BeginTime = delay, EasingFunction = new BackEase { EasingMode = EasingMode.EaseOut, Amplitude = 0.45 } };
            sc.BeginAnimation(ScaleTransform.ScaleXProperty, pop);
            sc.BeginAnimation(ScaleTransform.ScaleYProperty, pop);
        }

        void Apply(Phase p, bool animate)
        {
            phase = p;
            bool working = p == Phase.Working;
            progTrack.Visibility = working ? Visibility.Visible : Visibility.Collapsed;
            primary.Visibility = !working && p != Phase.Installed ? Visibility.Visible : Visibility.Collapsed;
            ghost.Visibility = p == Phase.Installed ? Visibility.Visible : Visibility.Collapsed;
            later.Visibility = p == Phase.Done || p == Phase.RestoreDone ? Visibility.Visible : Visibility.Collapsed;
            errorText.Visibility = p == Phase.Error ? Visibility.Visible : Visibility.Collapsed;
            Win.TaskbarItemInfo.ProgressState = working ? TaskbarItemProgressState.Normal : TaskbarItemProgressState.None;

            switch (p)
            {
                case Phase.Ready: emojisValue.Text = "windows"; primary.Content = "Instalar"; break;
                case Phase.Error: primary.Content = "Tentar de novo"; break;
                case Phase.Done: emojisValue.Text = "windows  ·  apple ao reiniciar"; primary.Content = "Reiniciar agora"; break;
                case Phase.Installed: emojisValue.Text = "apple"; ghost.Content = "Voltar pros emojis do Windows"; break;
                case Phase.RestoreDone: emojisValue.Text = "apple  ·  windows ao reiniciar"; primary.Content = "Reiniciar agora"; break;
            }
            if (animate && p == Phase.Done && appleImg.Source != null) Pop(appleImg, 0);
        }

        void ShowStep(Step s, bool animate)
        {
            progText.Text = progTextDark.Text = s.Text;
            double full = progInner.ActualWidth;
            double target = s.Fraction < 0 ? full : Math.Max(0, Math.Min(1, s.Fraction)) * full;
            if (animate) progFill.BeginAnimation(FrameworkElement.WidthProperty, new DoubleAnimation(target, TimeSpan.FromMilliseconds(180)) { EasingFunction = Ease });
            else { progFill.BeginAnimation(FrameworkElement.WidthProperty, null); progFill.Width = target; }
            Win.TaskbarItemInfo.ProgressState = s.Fraction < 0 ? TaskbarItemProgressState.Indeterminate : TaskbarItemProgressState.Normal;
            Win.TaskbarItemInfo.ProgressValue = Math.Max(0, s.Fraction);
        }

        async void RunInstall()
        {
            progFill.BeginAnimation(FrameworkElement.WidthProperty, null);
            progFill.Width = 0;
            Apply(Phase.Working, true);
            try
            {
                await installer.Install(new Progress<Step>(s => ShowStep(s, true)));
                Apply(Phase.Done, true);
            }
            catch (Exception ex)
            {
                errorText.Text = ex.Message;
                Apply(Phase.Error, true);
            }
        }

        async void RunRestore()
        {
            progFill.BeginAnimation(FrameworkElement.WidthProperty, null);
            Apply(Phase.Working, true);
            try
            {
                await installer.Restore(new Progress<Step>(s => ShowStep(s, true)));
                Apply(Phase.RestoreDone, true);
            }
            catch (Exception ex)
            {
                errorText.Text = ex.Message;
                Apply(Phase.Error, true);
            }
        }

        void Reboot()
        {
            if (demo) { Win.Close(); return; }
            Process.Start(new ProcessStartInfo("shutdown.exe", "/r /t 0") { CreateNoWindow = true, UseShellExecute = false });
        }

        void Entrance()
        {
            var content = (FrameworkElement)Win.Content;
            var tt = new TranslateTransform(0, 10);
            content.RenderTransform = tt;
            content.Opacity = 0;
            content.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(1, TimeSpan.FromMilliseconds(380)) { EasingFunction = Ease });
            var slide = new DoubleAnimation(0, TimeSpan.FromMilliseconds(600)) { EasingFunction = Ease };
            slide.Completed += delegate
            {
                content.BeginAnimation(UIElement.OpacityProperty, null); content.Opacity = 1;
                content.RenderTransform = null;   // texto nítido (ClearType) só sem transformação no caminho
            };
            tt.BeginAnimation(TranslateTransform.YProperty, slide);
        }

        public void Shoot(string dir)
        {
            Directory.CreateDirectory(dir);
            pairs = LoadPairs();
            var content = (FrameworkElement)Win.Content;
            content.BeginAnimation(UIElement.OpacityProperty, null); content.Opacity = 1; content.RenderTransform = null;
            ShowPair(0, false);
            Shot(dir, "1-inicio", Phase.Ready, null, null);
            ShowPair(2, false);
            Shot(dir, "2-baixando", Phase.Working, new Step(0.42, "103 / 245 MB"), null);
            Shot(dir, "3-pronto", Phase.Done, null, null);
            ShowPair(4, false);
            Shot(dir, "4-instalado", Phase.Installed, null, null);
            for (int i = 0; i < pairs.Count; i++) { ShowPair(i, false); Shot(dir, "par-" + i, Phase.Ready, null, null); }
        }

        void Shot(string dir, string name, Phase p, Step step, string error)
        {
            if (error != null) errorText.Text = error;
            Apply(p, false);
            Win.UpdateLayout();
            if (step != null) { ShowStep(step, false); Win.UpdateLayout(); }
            var rtb = new RenderTargetBitmap((int)(Win.ActualWidth * 2), (int)(Win.ActualHeight * 2), 192, 192, PixelFormats.Pbgra32);
            rtb.Render((Visual)Win.Content);
            var enc = new PngBitmapEncoder();
            enc.Frames.Add(BitmapFrame.Create(rtb));
            using (var f = File.Create(Path.Combine(dir, name + ".png"))) enc.Save(f);
        }
    }
}
