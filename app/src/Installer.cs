using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Runtime.InteropServices;
using System.ServiceProcess;
using System.Threading.Tasks;
using Path = System.IO.Path;

namespace EmojisApple
{
    sealed class RealInstaller : IInstaller
    {
        const int MoveReplace = 0x1, MoveDelayUntilReboot = 0x4;
        const string AppleMarker = "seguiemj_apple_pending", OriginalMarker = "seguiemj_original_pending";
        static readonly string[] FirefoxFiles = { "AppleColorEmoji-Firefox.ttf", "SegoeUIEmoji-Firefox.ttf" };
        static readonly string[] FirefoxFamilies = { "Apple Color Emoji", "Segoe UI Emoji" };

        [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        static extern bool MoveFileEx(string from, string to, int flags);

        static string FontsDir { get { return Path.GetDirectoryName(SystemState.SysFont); } }
        static string Backup { get { return Path.Combine(SystemState.WorkDir, @"backup\seguiemj.ttf"); } }

        public Task Install(IProgress<Step> p)
        {
            return Task.Run(() =>
            {
                string font = Path.Combine(SystemState.WorkDir, "AppleColorEmoji-Windows.ttf");
                Directory.CreateDirectory(Path.GetDirectoryName(Backup));
                Download(MainUi.FontUrl, font, p);

                p.Report(new Step(-1, "instalando"));
                if (!AppleFont.IsColorBitmapFont(font))
                    throw new Exception("O arquivo baixado não é a fonte de emojis. Tenta de novo.");
                if (!File.Exists(Backup) && !AppleFont.IsColorBitmapFont(SystemState.SysFont))
                    File.Copy(SystemState.SysFont, Backup);

                ScheduleSwap(font, AppleMarker);
                InstallFirefox(font);
                File.Delete(font);
            });
        }

        public Task Restore(IProgress<Step> p)
        {
            return Task.Run(() =>
            {
                p.Report(new Step(-1, "voltando"));
                if (File.Exists(Backup)) ScheduleSwap(Backup, OriginalMarker);
                else if (Run("sfc.exe", "/scanfile=\"" + SystemState.SysFont + "\"") != 0)
                    throw new Exception("Não achei o backup e o Windows não conseguiu reparar a fonte original.");

                foreach (string dir in SystemState.FirefoxFontDirs())
                    foreach (string name in FirefoxFiles)
                    {
                        string f = Path.Combine(dir, name);
                        if (!File.Exists(f)) continue;
                        try { File.Delete(f); }
                        catch (IOException) { MoveFileEx(f, null, MoveDelayUntilReboot); }
                    }
            });
        }

        static void Download(string url, string dest, IProgress<Step> p)
        {
            ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
            string part = dest + ".part";
            try
            {
                var req = (HttpWebRequest)WebRequest.Create(url);
                req.UserAgent = "EmojisApple";
                req.Timeout = 30000;
                req.ReadWriteTimeout = 30000;
                using (var res = req.GetResponse())
                using (var input = res.GetResponseStream())
                using (var output = File.Create(part))
                {
                    long total = res.ContentLength, done = 0;
                    var buf = new byte[1 << 16];
                    var clock = Stopwatch.StartNew();
                    int n;
                    while ((n = input.Read(buf, 0, buf.Length)) > 0)
                    {
                        output.Write(buf, 0, n);
                        done += n;
                        if (clock.ElapsedMilliseconds < 80 && done != total) continue;
                        clock.Restart();
                        p.Report(total > 0
                            ? new Step((double)done / total, string.Format("{0:0} / {1:0} MB", done / 1048576.0, total / 1048576.0))
                            : new Step(-1, string.Format("{0:0} MB", done / 1048576.0)));
                    }
                    if (total > 0 && done != total) throw new WebException("incompleto");
                }
            }
            catch (WebException)
            {
                TryDelete(part);
                throw new Exception("Não consegui baixar os emojis. Confere a internet e tenta de novo.");
            }
            if (new FileInfo(part).Length < 10 << 20)
            {
                TryDelete(part);
                throw new Exception("O download veio incompleto. Tenta de novo.");
            }
            if (File.Exists(dest)) File.Delete(dest);
            File.Move(part, dest);
        }

        // seguiemj.ttf fica aberto enquanto o Windows roda e pertence ao TrustedInstaller:
        // sem tomar posse antes, a troca no boot falha sem aviso nenhum.
        static void ScheduleSwap(string source, string marker)
        {
            string sys = SystemState.SysFont;
            if (Run("takeown.exe", "/f \"" + sys + "\" /a") != 0)
                throw new Exception("O Windows não deixou mexer no arquivo de emojis.");
            if (Run("icacls.exe", "\"" + sys + "\" /grant *S-1-5-32-544:F *S-1-5-18:F") != 0)
                throw new Exception("O Windows não deixou liberar o arquivo de emojis.");

            string staged = Path.Combine(FontsDir, marker + ".ttf");
            File.Copy(source, staged, true);
            if (!MoveFileEx(staged, sys, MoveReplace | MoveDelayUntilReboot))
                throw new Win32Exception(Marshal.GetLastWin32Error());
            if (!SystemState.SwapPending(marker))
                throw new Exception("A troca não ficou agendada no Windows.");
            ClearFontCache();
        }

        static void ClearFontCache()
        {
            string windir = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
            string dir = Path.Combine(windir, @"ServiceProfiles\LocalService\AppData\Local\FontCache");
            string fnt = Path.Combine(windir, @"System32\FNTCACHE.DAT");

            var files = new List<string> { fnt };
            try { files.AddRange(Directory.GetFiles(dir)); } catch { }

            try
            {
                using (var svc = new ServiceController("FontCache"))
                {
                    if (svc.Status == ServiceControllerStatus.Running)
                    {
                        svc.Stop();
                        svc.WaitForStatus(ServiceControllerStatus.Stopped, TimeSpan.FromSeconds(10));
                    }
                    foreach (string f in files) TryDelete(f);
                    svc.Start();
                }
            }
            catch { }

            foreach (string f in files)
                if (File.Exists(f)) MoveFileEx(f, null, MoveDelayUntilReboot);
        }

        static void InstallFirefox(string font)
        {
            var dirs = SystemState.FirefoxFontDirs();
            if (dirs.Count == 0) return;

            var outs = new string[FirefoxFiles.Length];
            for (int i = 0; i < outs.Length; i++) outs[i] = Path.Combine(SystemState.WorkDir, FirefoxFiles[i]);
            AppleFont.ConvertToSvg(font, outs, FirefoxFamilies);

            foreach (string dir in dirs)
                foreach (string f in outs)
                {
                    string dest = Path.Combine(dir, Path.GetFileName(f));
                    try { File.Copy(f, dest, true); }
                    catch (IOException)
                    {
                        File.Copy(f, dest + ".pending", true);
                        MoveFileEx(dest + ".pending", dest, MoveReplace | MoveDelayUntilReboot);
                    }
                }
            foreach (string f in outs) TryDelete(f);
        }

        static int Run(string exe, string args)
        {
            var psi = new ProcessStartInfo(exe, args)
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
            };
            using (var proc = Process.Start(psi))
            {
                proc.OutputDataReceived += delegate { };
                proc.ErrorDataReceived += delegate { };
                proc.BeginOutputReadLine();
                proc.BeginErrorReadLine();
                proc.WaitForExit();
                return proc.ExitCode;
            }
        }

        static void TryDelete(string path)
        {
            try { if (File.Exists(path)) File.Delete(path); } catch { }
        }
    }
}
