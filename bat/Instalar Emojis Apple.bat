<# :
@echo off
set "EMOJI_BAT=%~f0"
fltmc >nul 2>&1 || goto :elevate
powershell -NoProfile -ExecutionPolicy Bypass -Command "iex ([IO.File]::ReadAllText($env:EMOJI_BAT, [Text.Encoding]::UTF8))"
exit /b
:elevate
powershell -NoProfile -Command "Start-Process -Verb RunAs -FilePath $env:EMOJI_BAT"
exit /b
#>
# Troca os emojis do Windows 10/11 pelos da Apple (fonte do projeto github.com/samuelngs/apple-emoji-ttf).
# Windows: substitui seguiemj.ttf no proximo boot. Firefox: instala uma versao OpenType-SVG da mesma fonte
# na pasta de fontes do proprio Firefox (ele nao desenha o formato CBDT no Windows).

$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'
[Console]::OutputEncoding = [Text.Encoding]::UTF8
$Host.UI.RawUI.WindowTitle = 'Emojis da Apple no Windows'

$url    = 'https://github.com/samuelngs/apple-emoji-ttf/releases/latest/download/AppleColorEmoji-Windows.ttf'
$work   = Join-Path $env:ProgramData 'EmojisApple'
$sys    = Join-Path $env:WINDIR 'Fonts\seguiemj.ttf'
$new    = Join-Path $work 'AppleColorEmoji-Windows.ttf'
$backup = Join-Path $work 'backup\seguiemj.ttf'

$cs = @'
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;

public static class AppleEmoji
{
    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    static extern bool MoveFileEx(string from, string to, int flags);

    // Windows keeps fonts open, so locked files are swapped by the system at the next boot.
    public static void ReplaceAtReboot(string from, string to)
    {
        if (!MoveFileEx(from, to, 0x1 | 0x4))
            throw new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error());
    }

    public static bool DeleteAtReboot(string path) { return MoveFileEx(path, null, 0x4); }

    static int U16(byte[] d, long o) { return (d[o] << 8) | d[o + 1]; }
    static long U32(byte[] d, long o) { return ((long)d[o] << 24) | ((long)d[o + 1] << 16) | ((long)d[o + 2] << 8) | d[o + 3]; }
    static void W16(Stream s, long v) { s.WriteByte((byte)(v >> 8)); s.WriteByte((byte)v); }
    static void W32(Stream s, long v) { W16(s, v >> 16); W16(s, v); }

    // CBDT color-bitmap font -> OpenType-SVG font (largest strike, one <image> per glyph),
    // written once per family name. Returns the number of emoji converted.
    public static int ConvertToSvg(string src, string[] dsts, string[] families)
    {
        byte[] d = File.ReadAllBytes(src);
        var tables = new SortedDictionary<string, long[]>(StringComparer.Ordinal);
        for (int i = 0, n = U16(d, 4); i < n; i++)
        {
            int r = 12 + 16 * i;
            tables[Encoding.ASCII.GetString(d, r, 4)] = new long[] { U32(d, r + 8), U32(d, r + 12) };
        }
        if (!tables.ContainsKey("CBLC") || !tables.ContainsKey("CBDT"))
            throw new Exception("a fonte baixada nao tem imagens CBDT");
        long cblc = tables["CBLC"][0], cbdt = tables["CBDT"][0];
        int upem = U16(d, tables["head"][0] + 18);

        long best = -1; int ppem = 0;
        for (long s = 0, n = U32(d, cblc + 4); s < n; s++)
        {
            long rec = cblc + 8 + 48 * s;
            if (d[rec + 45] > ppem) { ppem = d[rec + 45]; best = rec; }
        }
        double scale = (double)upem / ppem;
        long arr = cblc + U32(d, best);

        var docs = new SortedDictionary<int, byte[]>();
        for (long k = 0, numSub = U32(d, best + 8); k < numSub; k++)
        {
            long e = arr + 8 * k;
            int first = U16(d, e), last = U16(d, e + 2);
            long sub = arr + U32(d, e + 4);
            int indexFormat = U16(d, sub), imageFormat = U16(d, sub + 2);
            long imgBase = cbdt + U32(d, sub + 4);
            long big = -1;
            var glyphs = new List<long[]>();   // gid, offset, length
            if (indexFormat == 1 || indexFormat == 3)
            {
                int w = indexFormat == 1 ? 4 : 2;
                for (int g = first; g <= last; g++)
                {
                    long at = sub + 8 + w * (g - first);
                    long a = w == 4 ? U32(d, at) : U16(d, at), b = w == 4 ? U32(d, at + w) : U16(d, at + w);
                    if (b > a) glyphs.Add(new long[] { g, imgBase + a, b - a });
                }
            }
            else if (indexFormat == 2)
            {
                long size = U32(d, sub + 8); big = sub + 12;
                for (int g = first; g <= last; g++) glyphs.Add(new long[] { g, imgBase + size * (g - first), size });
            }
            else if (indexFormat == 4)
            {
                long p = sub + 12;
                for (long j = 0, num = U32(d, sub + 8); j < num; j++)
                {
                    long a = U16(d, p + 4 * j + 2), b = U16(d, p + 4 * (j + 1) + 2);
                    if (b > a) glyphs.Add(new long[] { U16(d, p + 4 * j), imgBase + a, b - a });
                }
            }
            else if (indexFormat == 5)
            {
                long size = U32(d, sub + 8); big = sub + 12;
                for (long j = 0, num = U32(d, sub + 20); j < num; j++)
                    glyphs.Add(new long[] { U16(d, sub + 24 + 2 * j), imgBase + size * j, size });
            }

            foreach (var gl in glyphs)
            {
                int gid = (int)gl[0]; long p = gl[1], m, png, len;
                if (docs.ContainsKey(gid)) continue;
                if (imageFormat == 17) { m = p; len = U32(d, p + 5); png = p + 9; }
                else if (imageFormat == 18) { m = p; len = U32(d, p + 8); png = p + 12; }
                else if (imageFormat == 19 && big >= 0) { m = big; len = U32(d, p); png = p + 4; }
                else continue;
                int h = d[m], wd = d[m + 1], bx = (sbyte)d[m + 2], by = (sbyte)d[m + 3];
                string svg = string.Format(CultureInfo.InvariantCulture,
                    "<svg xmlns=\"http://www.w3.org/2000/svg\" xmlns:xlink=\"http://www.w3.org/1999/xlink\">" +
                    "<image id=\"glyph{0}\" x=\"{1:0.##}\" y=\"{2:0.##}\" width=\"{3:0.##}\" height=\"{4:0.##}\" " +
                    "preserveAspectRatio=\"none\" xlink:href=\"data:image/png;base64,{5}\"/></svg>",
                    gid, bx * scale, -by * scale, wd * scale, h * scale, Convert.ToBase64String(d, (int)png, (int)len));
                docs[gid] = Encoding.UTF8.GetBytes(svg);
            }
        }
        if (docs.Count == 0) throw new Exception("nenhum emoji encontrado na fonte");

        var st = new MemoryStream();
        W16(st, 0); W32(st, 10); W32(st, 0); W16(st, docs.Count);
        long off = 2 + 12L * docs.Count;
        foreach (var kv in docs) { W16(st, kv.Key); W16(st, kv.Key); W32(st, off); W32(st, kv.Value.Length); off += kv.Value.Length; }
        foreach (var kv in docs) st.Write(kv.Value, 0, kv.Value.Length);
        byte[] svgTable = st.ToArray();

        var drop = new HashSet<string> { "CBDT", "CBLC", "morx", "feat", "trak", "bgcl", "DSIG", "name", "SVG " };
        for (int f = 0; f < dsts.Length; f++)
        {
            var t = new SortedDictionary<string, byte[]>(StringComparer.Ordinal);
            foreach (var kv in tables)
            {
                if (drop.Contains(kv.Key)) continue;
                var b = new byte[kv.Value[1]];
                Array.Copy(d, kv.Value[0], b, 0, b.Length);
                t[kv.Key] = b;
            }
            t["SVG "] = svgTable;
            t["name"] = BuildName(families[f]);
            t["head"][8] = t["head"][9] = t["head"][10] = t["head"][11] = 0;
            WriteFont(dsts[f], U32(d, 0), t);
        }
        return docs.Count;
    }

    static byte[] BuildName(string family)
    {
        string ps = family.Replace(" ", "");
        string[] v = { null, family, "Regular", ps + "-Regular", family, "Version 1.0", ps };
        var ms = new MemoryStream(); var strs = new MemoryStream();
        W16(ms, 0); W16(ms, 6); W16(ms, 6 + 12 * 6);
        for (int id = 1; id <= 6; id++)
        {
            byte[] s = Encoding.BigEndianUnicode.GetBytes(v[id]);
            W16(ms, 3); W16(ms, 1); W16(ms, 0x409); W16(ms, id); W16(ms, s.Length); W16(ms, strs.Length);
            strs.Write(s, 0, s.Length);
        }
        strs.WriteTo(ms);
        return ms.ToArray();
    }

    static long Checksum(byte[] b)
    {
        long sum = 0;
        for (int i = 0; i < b.Length; i += 4)
        {
            long v = 0;
            for (int j = 0; j < 4; j++) v = (v << 8) | (i + j < b.Length ? b[i + j] : 0u);
            sum = (sum + v) & 0xFFFFFFFF;
        }
        return sum;
    }

    static void WriteFont(string path, long sfnt, SortedDictionary<string, byte[]> t)
    {
        int n = t.Count, pow = 1, sel = 0;
        while (pow * 2 <= n) { pow *= 2; sel++; }
        var ms = new MemoryStream();
        W32(ms, sfnt); W16(ms, n); W16(ms, pow * 16); W16(ms, sel); W16(ms, n * 16 - pow * 16);
        long off = 12 + 16L * n, headOff = 0;
        foreach (var kv in t)
        {
            ms.Write(Encoding.ASCII.GetBytes(kv.Key), 0, 4);
            W32(ms, Checksum(kv.Value)); W32(ms, off); W32(ms, kv.Value.Length);
            if (kv.Key == "head") headOff = off;
            off += (kv.Value.Length + 3) & ~3L;
        }
        foreach (var kv in t)
        {
            ms.Write(kv.Value, 0, kv.Value.Length);
            for (int p = kv.Value.Length; (p & 3) != 0; p++) ms.WriteByte(0);
        }
        byte[] all = ms.ToArray();
        long adj = (0xB1B0AFBA - Checksum(all)) & 0xFFFFFFFF;
        for (int i = 0; i < 4; i++) all[headOff + 8 + i] = (byte)(adj >> (24 - 8 * i));
        File.WriteAllBytes(path, all);
    }
}
'@

function Step($n, $text) { Write-Host ''; Write-Host "[$n/4] $text" -ForegroundColor Cyan }

# Firefox e navegadores baseados nele trazem a propria pasta "fonts" (com TwemojiMozilla.ttf).
function Get-FirefoxFontDirs {
    $roots = @($env:ProgramFiles, ${env:ProgramFiles(x86)}, $env:LOCALAPPDATA, "$env:LOCALAPPDATA\Programs") |
        Where-Object { $_ -and (Test-Path $_) } | Select-Object -Unique
    foreach ($r in $roots) {
        Get-ChildItem $r -Directory -ErrorAction SilentlyContinue | ForEach-Object {
            $f = Join-Path $_.FullName 'fonts'
            if (Test-Path (Join-Path $f 'TwemojiMozilla.ttf')) { $f }
        }
    }
}

# O cache de fontes do Windows pode continuar mostrando os emojis antigos: limpa agora e de novo no boot.
function Clear-FontCache {
    $dir = Join-Path $env:WINDIR 'ServiceProfiles\LocalService\AppData\Local\FontCache'
    $fnt = Join-Path $env:WINDIR 'System32\FNTCACHE.DAT'
    Stop-Service FontCache -Force -ErrorAction SilentlyContinue
    Remove-Item "$dir\*" -Recurse -Force -ErrorAction SilentlyContinue
    Remove-Item $fnt -Force -ErrorAction SilentlyContinue
    Start-Service FontCache -ErrorAction SilentlyContinue
    foreach ($f in @($fnt) + @(Get-ChildItem $dir -File -ErrorAction SilentlyContinue | ForEach-Object FullName)) {
        if (Test-Path $f) { [void][AppleEmoji]::DeleteAtReboot($f) }
    }
}

try {
    Write-Host 'Emojis da Apple no Windows' -ForegroundColor White
    New-Item -ItemType Directory -Force (Split-Path $backup) | Out-Null
    Add-Type -TypeDefinition $cs

    Step 1 'Baixando os emojis da Apple (uns 250 MB)...'
    & curl.exe -L --fail -# -o $new $url
    if ($LASTEXITCODE -ne 0 -or -not (Test-Path $new)) {
        [Net.ServicePointManager]::SecurityProtocol = [Net.SecurityProtocolType]::Tls12
        Invoke-WebRequest $url -OutFile $new -UseBasicParsing
    }
    if ((Get-Item $new).Length -lt 10MB) { throw 'O download veio incompleto. Rode de novo.' }

    Step 2 'Guardando os emojis originais do Windows...'
    if (Test-Path $backup) { Write-Host '  Backup ja existe, mantendo o original.' }
    elseif ((Get-Item $sys).Length -eq (Get-Item $new).Length) { Write-Host '  O Windows ja esta com os emojis da Apple.' }
    else { Copy-Item $sys $backup; Write-Host "  Backup em $backup" }

    Step 3 'Trocando os emojis do Windows...'
    # O seguiemj.ttf pertence ao TrustedInstaller: sem tomar posse, a troca no boot falha sem aviso.
    takeown /f $sys /a | Out-Null
    if ($LASTEXITCODE -ne 0) { throw 'Nao consegui tomar posse do arquivo de emojis do Windows.' }
    icacls $sys /grant '*S-1-5-32-544:F' '*S-1-5-18:F' | Out-Null   # Administradores e SYSTEM
    if ($LASTEXITCODE -ne 0) { throw 'Nao consegui liberar o arquivo de emojis do Windows.' }
    $staged = Join-Path $env:WINDIR 'Fonts\seguiemj_apple_pending.ttf'
    Copy-Item $new $staged -Force
    [AppleEmoji]::ReplaceAtReboot($staged, $sys)
    $pending = (Get-ItemProperty 'HKLM:\SYSTEM\CurrentControlSet\Control\Session Manager' -Name PendingFileRenameOperations -ErrorAction SilentlyContinue).PendingFileRenameOperations
    if (-not ($pending -match 'seguiemj_apple_pending')) { throw 'A troca nao ficou agendada no Windows.' }
    Clear-FontCache
    Write-Host '  Feito. A troca acontece quando o PC reiniciar.'

    Step 4 'Firefox...'
    $ffDirs = @(Get-FirefoxFontDirs)
    if ($ffDirs.Count -eq 0) { Write-Host '  Nenhum Firefox encontrado, pulando.' }
    else {
        $out = @((Join-Path $work 'AppleColorEmoji-Firefox.ttf'), (Join-Path $work 'SegoeUIEmoji-Firefox.ttf'))
        $count = [AppleEmoji]::ConvertToSvg($new, $out, @('Apple Color Emoji', 'Segoe UI Emoji'))
        Write-Host "  $count emojis convertidos."
        foreach ($dir in $ffDirs) {
            foreach ($f in $out) {
                $dest = Join-Path $dir (Split-Path $f -Leaf)
                try { Copy-Item $f $dest -Force }
                catch {   # Firefox aberto segurando a fonte antiga: troca no boot
                    Copy-Item $f "$dest.pending" -Force
                    [AppleEmoji]::ReplaceAtReboot("$dest.pending", $dest)
                }
            }
            Write-Host "  Instalado em $dir"
        }
        Remove-Item $out
    }
    Remove-Item $new

    Write-Host ''
    Write-Host 'Pronto! Reinicie o PC pra ver os emojis novos.' -ForegroundColor Green
    if ((Read-Host 'Reiniciar agora? (S/N)') -match '^[sS]') { Restart-Computer -Force }
} catch {
    Write-Host ''
    Write-Host "ERRO: $($_.Exception.Message)" -ForegroundColor Red
    Read-Host 'Aperte Enter pra fechar' | Out-Null
}
