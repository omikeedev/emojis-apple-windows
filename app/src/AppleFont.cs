// Fonte CBDT (um PNG por glifo): leitura dos PNGs e conversão pra OpenType-SVG, que o Firefox desenha no Windows.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Net;
using System.Text;

namespace EmojisApple
{
    sealed class GlyphEntry
    {
        public int Gid, Length, Format;
        public long Offset;   // posição absoluta no arquivo
        public byte[] Big;    // métricas compartilhadas (índices de formato 2 e 5)
    }

    interface IByteSource { byte[] Read(long offset, int length); }

    sealed class FileSource : IByteSource
    {
        readonly string path;
        public FileSource(string path) { this.path = path; }
        public byte[] Read(long offset, int length)
        {
            using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                return Sfnt.ReadAt(fs, offset, length);
        }
    }

    sealed class HttpSource : IByteSource
    {
        readonly string url;
        public HttpSource(string url) { this.url = url; }
        public byte[] Read(long offset, int length)
        {
            var req = (HttpWebRequest)WebRequest.Create(url);
            req.UserAgent = "EmojisApple";
            req.Timeout = 15000;
            req.AddRange(offset, offset + length - 1);
            using (var resp = (HttpWebResponse)req.GetResponse())
            {
                if (resp.StatusCode != HttpStatusCode.PartialContent) throw new IOException("o servidor não mandou só o pedaço pedido");
                using (var s = resp.GetResponseStream()) return Sfnt.ReadAt(s, -1, length);
            }
        }
    }

    sealed class AppleFont
    {
        readonly IByteSource src;
        readonly Dictionary<int, GlyphEntry> glyphs;
        readonly byte[] cmap;

        public AppleFont(string path) : this(new FileSource(path)) { }

        public AppleFont(IByteSource src)
        {
            this.src = src;
            var tables = Sfnt.ReadDirectory(src);
            if (!tables.ContainsKey("CBLC") || !tables.ContainsKey("CBDT"))
                throw new InvalidDataException("a fonte não tem emojis coloridos (CBDT)");
            cmap = src.Read(tables["cmap"][0], (int)tables["cmap"][1]);
            int ppem;
            glyphs = ParseIndex(src.Read(tables["CBLC"][0], (int)tables["CBLC"][1]), tables["CBDT"][0], out ppem);
        }

        public static bool IsColorBitmapFont(string path)
        {
            try
            {
                var t = Sfnt.ReadDirectory(new FileSource(path));
                return t.ContainsKey("CBDT") && t.ContainsKey("CBLC");
            }
            catch { return false; }
        }

        public byte[] GetPng(int codepoint)
        {
            int gid = GlyphFor(codepoint);
            GlyphEntry e;
            if (gid == 0 || !glyphs.TryGetValue(gid, out e)) return null;
            byte[] buf = src.Read(e.Offset, e.Length);
            long png; int len, w, h, bx, by;
            if (!Decode(buf, 0, e, out png, out len, out w, out h, out bx, out by)) return null;
            var o = new byte[len];
            Array.Copy(buf, png, o, 0, len);
            return o;
        }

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
                throw new InvalidDataException("a fonte não tem emojis coloridos (CBDT)");
            var cblc = Slice(d, tables["CBLC"]);
            int ppem;
            var index = ParseIndex(cblc, tables["CBDT"][0], out ppem);
            double scale = (double)U16(d, tables["head"][0] + 18) / ppem;

            var docs = new SortedDictionary<int, byte[]>();
            foreach (var e in index.Values)
            {
                long png; int len, w, h, bx, by;
                if (!Decode(d, e.Offset, e, out png, out len, out w, out h, out bx, out by)) continue;
                string svg = string.Format(CultureInfo.InvariantCulture,
                    "<svg xmlns=\"http://www.w3.org/2000/svg\" xmlns:xlink=\"http://www.w3.org/1999/xlink\">" +
                    "<image id=\"glyph{0}\" x=\"{1:0.##}\" y=\"{2:0.##}\" width=\"{3:0.##}\" height=\"{4:0.##}\" " +
                    "preserveAspectRatio=\"none\" xlink:href=\"data:image/png;base64,{5}\"/></svg>",
                    e.Gid, bx * scale, -by * scale, w * scale, h * scale, Convert.ToBase64String(d, (int)png, len));
                docs[e.Gid] = Encoding.UTF8.GetBytes(svg);
            }
            if (docs.Count == 0) throw new InvalidDataException("nenhum emoji encontrado na fonte");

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
                    if (!drop.Contains(kv.Key)) t[kv.Key] = Slice(d, kv.Value);
                t["SVG "] = svgTable;
                t["name"] = BuildName(families[f]);
                t["head"][8] = t["head"][9] = t["head"][10] = t["head"][11] = 0;
                WriteFont(dsts[f], U32(d, 0), t);
            }
            return docs.Count;
        }

        static byte[] Slice(byte[] d, long[] t)
        {
            var b = new byte[t[1]];
            Array.Copy(d, t[0], b, 0, b.Length);
            return b;
        }

        // Índice do maior tamanho de bitmap: glifo -> posição do PNG no arquivo.
        static Dictionary<int, GlyphEntry> ParseIndex(byte[] c, long cbdtOff, out int ppem)
        {
            long best = -1; ppem = 0;
            for (long s = 0, n = U32(c, 4); s < n; s++)
            {
                long rec = 8 + 48 * s;
                if (c[rec + 45] > ppem) { ppem = c[rec + 45]; best = rec; }
            }
            var map = new Dictionary<int, GlyphEntry>();
            long arr = U32(c, best);
            for (long k = 0, num = U32(c, best + 8); k < num; k++)
            {
                long e = arr + 8 * k;
                int first = U16(c, e), last = U16(c, e + 2);
                long sub = arr + U32(c, e + 4);
                int indexFormat = U16(c, sub), imageFormat = U16(c, sub + 2);
                long imgBase = cbdtOff + U32(c, sub + 4);
                byte[] big = null;
                var found = new List<long[]>();   // gid, offset relativo, tamanho
                if (indexFormat == 1 || indexFormat == 3)
                {
                    int w = indexFormat == 1 ? 4 : 2;
                    for (int g = first; g <= last; g++)
                    {
                        long at = sub + 8 + w * (g - first);
                        long a = w == 4 ? U32(c, at) : U16(c, at), b = w == 4 ? U32(c, at + w) : U16(c, at + w);
                        found.Add(new long[] { g, a, b - a });
                    }
                }
                else if (indexFormat == 2)
                {
                    long size = U32(c, sub + 8); big = new byte[8]; Array.Copy(c, sub + 12, big, 0, 8);
                    for (int g = first; g <= last; g++) found.Add(new long[] { g, size * (g - first), size });
                }
                else if (indexFormat == 4)
                {
                    long p = sub + 12;
                    for (long j = 0, cnt = U32(c, sub + 8); j < cnt; j++)
                    {
                        long a = U16(c, p + 4 * j + 2), b = U16(c, p + 4 * (j + 1) + 2);
                        found.Add(new long[] { U16(c, p + 4 * j), a, b - a });
                    }
                }
                else if (indexFormat == 5)
                {
                    long size = U32(c, sub + 8); big = new byte[8]; Array.Copy(c, sub + 12, big, 0, 8);
                    for (long j = 0, cnt = U32(c, sub + 20); j < cnt; j++)
                        found.Add(new long[] { U16(c, sub + 24 + 2 * j), size * j, size });
                }
                foreach (var f in found)
                {
                    int gid = (int)f[0];
                    if (f[2] > 0 && !map.ContainsKey(gid))
                        map[gid] = new GlyphEntry { Gid = gid, Offset = imgBase + f[1], Length = (int)f[2], Format = imageFormat, Big = big };
                }
            }
            return map;
        }

        static bool Decode(byte[] b, long s, GlyphEntry e, out long png, out int len, out int w, out int h, out int bx, out int by)
        {
            png = 0; len = 0; w = h = bx = by = 0;
            byte[] m; long mo;
            if (e.Format == 17) { m = b; mo = s; len = (int)U32(b, s + 5); png = s + 9; }
            else if (e.Format == 18) { m = b; mo = s; len = (int)U32(b, s + 8); png = s + 12; }
            else if (e.Format == 19 && e.Big != null) { m = e.Big; mo = 0; len = (int)U32(b, s); png = s + 4; }
            else return false;
            h = m[mo]; w = m[mo + 1]; bx = (sbyte)m[mo + 2]; by = (sbyte)m[mo + 3];
            return len > 0 && png + len <= b.Length;
        }

        int GlyphFor(int cp)
        {
            long f12 = -1, f4 = -1;
            for (int i = 0, n = U16(cmap, 2); i < n; i++)
            {
                int plat = U16(cmap, 4 + 8 * i), enc = U16(cmap, 6 + 8 * i);
                long off = U32(cmap, 8 + 8 * i);
                int fmt = U16(cmap, off);
                if (fmt == 12 && (plat == 0 || (plat == 3 && enc == 10)) && f12 < 0) f12 = off;
                if (fmt == 4 && (plat == 0 || (plat == 3 && enc == 1)) && f4 < 0) f4 = off;
            }
            if (f12 >= 0)
            {
                for (long g = 0, n = U32(cmap, f12 + 12); g < n; g++)
                {
                    long p = f12 + 16 + 12 * g;
                    long s = U32(cmap, p), e = U32(cmap, p + 4);
                    if (cp >= s && cp <= e) return (int)(U32(cmap, p + 8) + cp - s);
                }
            }
            if (f4 >= 0 && cp <= 0xFFFF)
            {
                int segX2 = U16(cmap, f4 + 6);
                long ends = f4 + 14, starts = ends + segX2 + 2, deltas = starts + segX2, ros = deltas + segX2;
                for (int i = 0; i < segX2 / 2; i++)
                {
                    if (cp > U16(cmap, ends + 2 * i)) continue;
                    int start = U16(cmap, starts + 2 * i);
                    if (cp < start) return 0;
                    int delta = (short)U16(cmap, deltas + 2 * i), ro = U16(cmap, ros + 2 * i);
                    if (ro == 0) return (cp + delta) & 0xFFFF;
                    int g = U16(cmap, ros + 2 * i + ro + 2 * (cp - start));
                    return g == 0 ? 0 : (g + delta) & 0xFFFF;
                }
            }
            return 0;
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

        static int U16(byte[] d, long o) { return Sfnt.U16(d, o); }
        static long U32(byte[] d, long o) { return Sfnt.U32(d, o); }
        static void W16(Stream s, long v) { s.WriteByte((byte)(v >> 8)); s.WriteByte((byte)v); }
        static void W32(Stream s, long v) { W16(s, v >> 16); W16(s, v); }
    }

    static class Sfnt
    {
        public static Dictionary<string, long[]> ReadDirectory(IByteSource src)
        {
            byte[] hdr = src.Read(0, 12);
            int n = U16(hdr, 4);
            byte[] dir = src.Read(12, 16 * n);
            var t = new Dictionary<string, long[]>(StringComparer.Ordinal);
            for (int i = 0; i < n; i++)
                t[Encoding.ASCII.GetString(dir, 16 * i, 4)] = new long[] { U32(dir, 16 * i + 8), U32(dir, 16 * i + 12) };
            return t;
        }

        // offset < 0: lê da posição atual (streams de rede não têm posição).
        public static byte[] ReadAt(Stream s, long offset, int length)
        {
            var b = new byte[length];
            if (offset >= 0) s.Position = offset;
            int got = 0;
            while (got < length)
            {
                int r = s.Read(b, got, length - got);
                if (r <= 0) throw new EndOfStreamException();
                got += r;
            }
            return b;
        }

        public static int U16(byte[] d, long o) { return (d[o] << 8) | d[o + 1]; }
        public static long U32(byte[] d, long o) { return ((long)d[o] << 24) | ((long)d[o + 1] << 16) | ((long)d[o + 2] << 8) | d[o + 3]; }
        public static int U24(byte[] d, long o) { return (d[o] << 16) | (d[o + 1] << 8) | d[o + 2]; }
        public static double F2Dot14(byte[] d, long o) { return (short)U16(d, o) / 16384.0; }
        public static double Fixed(byte[] d, long o) { return (int)U32(d, o) / 65536.0; }
        public static short FWord(byte[] d, long o) { return (short)U16(d, o); }
    }
}
