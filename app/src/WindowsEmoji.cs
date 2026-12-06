// Segoe UI Emoji -> DrawingImage. Windows 10 usa COLR v0, Windows 11 usa COLR v1.
using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Media;

namespace EmojisApple
{
    sealed class WindowsEmoji
    {
        readonly byte[] c;          // tabela COLR
        readonly Color[] palette;   // CPAL, paleta 0
        readonly GlyphTypeface face;
        readonly int upem, version;
        readonly Dictionary<int, long> paints = new Dictionary<int, long>();   // v1: glifo -> pintura
        readonly Dictionary<int, int[]> layersV0 = new Dictionary<int, int[]>(); // v0: glifo -> 1ª camada, nº
        readonly Dictionary<int, Rect> clips = new Dictionary<int, Rect>();
        readonly Dictionary<int, Geometry> outlines = new Dictionary<int, Geometry>();
        long layerList, layerRecordsV0;
        static readonly Rect Everything = new Rect(-30000, -30000, 60000, 60000);

        WindowsEmoji(string path, Dictionary<string, long[]> t, IByteSource src)
        {
            c = src.Read(t["COLR"][0], (int)t["COLR"][1]);
            byte[] cpal = src.Read(t["CPAL"][0], (int)t["CPAL"][1]);
            upem = Sfnt.U16(src.Read(t["head"][0], 54), 18);
            face = new GlyphTypeface(new Uri(path));

            int entries = Sfnt.U16(cpal, 2);
            long colors = Sfnt.U32(cpal, 8);
            int first = Sfnt.U16(cpal, 12);
            palette = new Color[entries];
            for (int i = 0; i < entries; i++)
            {
                long o = colors + 4 * (first + i);
                palette[i] = Color.FromArgb(cpal[o + 3], cpal[o + 2], cpal[o + 1], cpal[o]);
            }

            version = Sfnt.U16(c, 0);
            int numBase = Sfnt.U16(c, 2);
            long baseRecs = Sfnt.U32(c, 4);
            layerRecordsV0 = Sfnt.U32(c, 8);
            for (int i = 0; i < numBase; i++)
            {
                long o = baseRecs + 6 * i;
                layersV0[Sfnt.U16(c, o)] = new[] { Sfnt.U16(c, o + 2), Sfnt.U16(c, o + 4) };
            }
            if (version >= 1)
            {
                long baseList = Sfnt.U32(c, 14);
                layerList = Sfnt.U32(c, 18);
                long clipList = Sfnt.U32(c, 22);
                if (baseList != 0)
                    for (long i = 0, n = Sfnt.U32(c, baseList); i < n; i++)
                    {
                        long o = baseList + 4 + 6 * i;
                        paints[Sfnt.U16(c, o)] = baseList + Sfnt.U32(c, o + 2);
                    }
                if (clipList != 0)
                    for (long i = 0, n = Sfnt.U32(c, clipList + 1); i < n; i++)
                    {
                        long o = clipList + 5 + 7 * i;
                        long box = clipList + Sfnt.U24(c, o + 4);
                        var r = new Rect(new Point(Sfnt.FWord(c, box + 1), Sfnt.FWord(c, box + 3)),
                                         new Point(Sfnt.FWord(c, box + 5), Sfnt.FWord(c, box + 7)));
                        for (int g = Sfnt.U16(c, o); g <= Sfnt.U16(c, o + 2); g++) clips[g] = r;
                    }
            }
        }

        public static WindowsEmoji TryLoad(string path)
        {
            try
            {
                var src = new FileSource(path);
                var t = Sfnt.ReadDirectory(src);
                if (!t.ContainsKey("COLR") || !t.ContainsKey("CPAL")) return null;
                return new WindowsEmoji(path, t, src);
            }
            catch { return null; }
        }

        public ImageSource Render(int codepoint)
        {
            ushort gid;
            if (!face.CharacterToGlyphMap.TryGetValue(codepoint, out gid)) return null;
            long paint;
            bool v1 = paints.TryGetValue(gid, out paint);
            if (!v1 && !layersV0.ContainsKey(gid)) return null;

            Rect box;
            if (!clips.TryGetValue(gid, out box))
                box = new Rect(0, -0.25 * upem, face.AdvanceWidths[gid] * upem, 1.25 * upem);

            var group = new DrawingGroup();
            using (var dc = group.Open())
            {
                dc.PushTransform(new ScaleTransform(1, -1));   // fonte (y pra cima) -> tela (y pra baixo)
                dc.PushClip(new RectangleGeometry(box));
                dc.DrawRectangle(Brushes.Transparent, null, box);
                if (v1) Paint(dc, paint, 0);
                else
                {
                    int[] l = layersV0[gid];
                    for (int i = 0; i < l[1]; i++)
                    {
                        long o = layerRecordsV0 + 4 * (l[0] + i);
                        dc.DrawGeometry(new SolidColorBrush(Pal(Sfnt.U16(c, o + 2), 1)), null, Outline(Sfnt.U16(c, o)));
                    }
                }
                dc.Pop(); dc.Pop();
            }
            group.Freeze();
            var img = new DrawingImage(group);
            img.Freeze();
            return img;
        }

        void Paint(DrawingContext dc, long p, int depth)
        {
            if (depth > 48) return;
            switch (c[p])
            {
                case 1:   // camadas
                {
                    int n = c[p + 1]; long first = Sfnt.U32(c, p + 2);
                    for (int i = 0; i < n; i++) Paint(dc, layerList + Sfnt.U32(c, layerList + 4 + 4 * (first + i)), depth + 1);
                    break;
                }
                case 2: Fill(dc, new SolidColorBrush(Pal(Sfnt.U16(c, p + 1), Sfnt.F2Dot14(c, p + 3)))); break;
                case 4: Fill(dc, Linear(p)); break;
                case 6: Fill(dc, Radial(p)); break;
                case 10:  // glifo: recorta pelo contorno e pinta dentro
                    dc.PushClip(Outline(Sfnt.U16(c, p + 4)));
                    Paint(dc, p + Sfnt.U24(c, p + 1), depth + 1);
                    dc.Pop();
                    break;
                case 11:
                {
                    long q;
                    if (paints.TryGetValue(Sfnt.U16(c, p + 1), out q)) Paint(dc, q, depth + 1);
                    break;
                }
                case 12:
                {
                    long m = p + Sfnt.U24(c, p + 4);
                    Transformed(dc, new Matrix(Sfnt.Fixed(c, m), Sfnt.Fixed(c, m + 4), Sfnt.Fixed(c, m + 8),
                        Sfnt.Fixed(c, m + 12), Sfnt.Fixed(c, m + 16), Sfnt.Fixed(c, m + 20)), p, depth);
                    break;
                }
                case 14: Transformed(dc, new Matrix(1, 0, 0, 1, Sfnt.FWord(c, p + 4), Sfnt.FWord(c, p + 6)), p, depth); break;
                case 16: Transformed(dc, Scale(Sfnt.F2Dot14(c, p + 4), Sfnt.F2Dot14(c, p + 6), 0, 0), p, depth); break;
                case 18: Transformed(dc, Scale(Sfnt.F2Dot14(c, p + 4), Sfnt.F2Dot14(c, p + 6), Sfnt.FWord(c, p + 8), Sfnt.FWord(c, p + 10)), p, depth); break;
                case 20: { double s = Sfnt.F2Dot14(c, p + 4); Transformed(dc, Scale(s, s, 0, 0), p, depth); break; }
                case 22: { double s = Sfnt.F2Dot14(c, p + 4); Transformed(dc, Scale(s, s, Sfnt.FWord(c, p + 6), Sfnt.FWord(c, p + 8)), p, depth); break; }
                case 24: Transformed(dc, Rotate(Sfnt.F2Dot14(c, p + 4) * 180, 0, 0), p, depth); break;
                case 26: Transformed(dc, Rotate(Sfnt.F2Dot14(c, p + 4) * 180, Sfnt.FWord(c, p + 6), Sfnt.FWord(c, p + 8)), p, depth); break;
                case 28: case 30: Paint(dc, p + Sfnt.U24(c, p + 1), depth + 1); break;   // inclinação: não usada na Segoe
                case 32:  // composição: aproximada como "por cima"
                    Paint(dc, p + Sfnt.U24(c, p + 5), depth + 1);
                    Paint(dc, p + Sfnt.U24(c, p + 1), depth + 1);
                    break;
            }
        }

        void Transformed(DrawingContext dc, Matrix m, long p, int depth)
        {
            dc.PushTransform(new MatrixTransform(m));
            Paint(dc, p + Sfnt.U24(c, p + 1), depth + 1);
            dc.Pop();
        }

        static Matrix Scale(double sx, double sy, double cx, double cy)
        {
            var m = Matrix.Identity; m.ScaleAt(sx, sy, cx, cy); return m;
        }

        static Matrix Rotate(double deg, double cx, double cy)
        {
            var m = Matrix.Identity; m.RotateAt(deg, cx, cy); return m;
        }

        static void Fill(DrawingContext dc, Brush b) { if (b != null) dc.DrawRectangle(b, null, Everything); }

        Brush Linear(long p)
        {
            var p0 = new Point(Sfnt.FWord(c, p + 4), Sfnt.FWord(c, p + 6));
            var p1 = new Point(Sfnt.FWord(c, p + 8), Sfnt.FWord(c, p + 10));
            var p2 = new Point(Sfnt.FWord(c, p + 12), Sfnt.FWord(c, p + 14));
            // a direção é p0->p1 projetada na perpendicular de p0->p2
            Vector n = new Vector(-(p2.Y - p0.Y), p2.X - p0.X), d = p1 - p0;
            double nn = n.X * n.X + n.Y * n.Y;
            Point end = nn > 0 ? p0 + n * ((d.X * n.X + d.Y * n.Y) / nn) : p1;
            GradientSpreadMethod spread;
            var stops = Stops(p + Sfnt.U24(c, p + 1), 0, 1, out spread);
            return new LinearGradientBrush(stops) { MappingMode = BrushMappingMode.Absolute, StartPoint = p0, EndPoint = end, SpreadMethod = spread };
        }

        Brush Radial(long p)
        {
            var c0 = new Point(Sfnt.FWord(c, p + 4), Sfnt.FWord(c, p + 6));
            double r0 = Sfnt.U16(c, p + 8);
            var c1 = new Point(Sfnt.FWord(c, p + 10), Sfnt.FWord(c, p + 12));
            double r1 = Sfnt.U16(c, p + 14);
            if (r1 <= 0) return null;
            GradientSpreadMethod spread;
            var stops = Stops(p + Sfnt.U24(c, p + 1), r0 / r1, 1 - r0 / r1, out spread);   // o círculo inicial vira deslocamento das paradas
            return new RadialGradientBrush(stops)
            {
                MappingMode = BrushMappingMode.Absolute, GradientOrigin = c0, Center = c1,
                RadiusX = r1, RadiusY = r1, SpreadMethod = spread,
            };
        }

        GradientStopCollection Stops(long line, double offset, double scale, out GradientSpreadMethod spread)
        {
            int extend = c[line];
            spread = extend == 1 ? GradientSpreadMethod.Repeat : extend == 2 ? GradientSpreadMethod.Reflect : GradientSpreadMethod.Pad;
            var stops = new GradientStopCollection();
            for (int i = 0, n = Sfnt.U16(c, line + 1); i < n; i++)
            {
                long s = line + 3 + 6 * i;
                stops.Add(new GradientStop(Pal(Sfnt.U16(c, s + 2), Sfnt.F2Dot14(c, s + 4)), offset + Sfnt.F2Dot14(c, s) * scale));
            }
            return stops;
        }

        Color Pal(int index, double alpha)
        {
            Color col = index < palette.Length ? palette[index] : Colors.White;   // 0xFFFF = cor do texto
            col.A = (byte)Math.Round(col.A * Math.Max(0, Math.Min(1, alpha)));
            return col;
        }

        Geometry Outline(int gid)
        {
            Geometry g;
            if (outlines.TryGetValue(gid, out g)) return g;
            g = face.GetGlyphOutline((ushort)gid, upem, upem).Clone();
            var tg = new TransformGroup();
            if (g.Transform != null && !g.Transform.Value.IsIdentity) tg.Children.Add(g.Transform);
            tg.Children.Add(new ScaleTransform(1, -1));   // contorno vem com y pra baixo; aqui tudo é y pra cima
            g.Transform = tg;
            g.Freeze();
            outlines[gid] = g;
            return g;
        }
    }
}
