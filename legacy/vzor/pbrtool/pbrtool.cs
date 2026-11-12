// pbrtool – rychle zpracovani obrazku pro tools/surf.py (System.Drawing, vestavene ve Windows .NET Framework).
// Preklad: tools\pbrtool\build.cmd  (csc.exe z .NET Framework 4, nic se nestahuje)
// Prikazy (vsechny PNG; vstupy mohou byt 8 i 16 bit, sedy/RGB/RGBA; vystup 8 bit):
//   to8      <in> <out>                                  prevod na 8bit RGB
//   normgloss <normal> <rough|-> <out> <low> <high>     normal RGB + alfa = lesk z drsnosti (bez drsnosti 128)
//   bake     <color> <normal> <ao|-> <out> <shade>       relief zapeceny do barvy (svetlo shora zleva) * AO
//   mask     <rough> <out> <low> <high>                  maska lesku (sedy RGB) z drsnosti
//   self     <color> <outnormal> <outrough>              normal mapa z jasu (high-pass + Sobel) a drsnost z jasu
using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;

// Zapis VTF 7.2: mipmapy (prumer 2x2, u normal map renormalizace), komprese DXT1/DXT5 (range fit),
// nizke rozliseni 16x16 DXT1 (nahled), flagy: DXT5 -> EIGHTBITALPHA, normal -> NORMAL.
static class Vtf
{
    static void Down(byte[] s, int w, int h, out byte[] d, out int nw, out int nh, bool normal)
    {
        nw = Math.Max(1, w / 2); nh = Math.Max(1, h / 2);
        d = new byte[nw * nh * 4];
        for (int y = 0; y < nh; y++)
            for (int x = 0; x < nw; x++)
            {
                int[] acc = new int[4];
                for (int dy = 0; dy < 2; dy++)
                    for (int dx = 0; dx < 2; dx++)
                    {
                        int sx = Math.Min(w - 1, x * 2 + dx), sy = Math.Min(h - 1, y * 2 + dy);
                        for (int c = 0; c < 4; c++) acc[c] += s[(sy * w + sx) * 4 + c];
                    }
                int i = (y * nw + x) * 4;
                for (int c = 0; c < 4; c++) d[i + c] = (byte)(acc[c] / 4);
                if (normal)
                {
                    double nx = d[i + 2] / 127.5 - 1, ny = d[i + 1] / 127.5 - 1, nz = d[i] / 127.5 - 1;
                    double l = Math.Sqrt(nx * nx + ny * ny + nz * nz);
                    if (l > 1e-6)
                    {
                        d[i + 2] = (byte)Math.Round((nx / l * 0.5 + 0.5) * 255);
                        d[i + 1] = (byte)Math.Round((ny / l * 0.5 + 0.5) * 255);
                        d[i] = (byte)Math.Round((nz / l * 0.5 + 0.5) * 255);
                    }
                }
            }
    }

    public static byte[] Shrink(byte[] px, ref int w, ref int h, int maxw, bool normal)
    {
        while (w > maxw)
        {
            byte[] d; int nw, nh;
            Down(px, w, h, out d, out nw, out nh, normal);
            px = d; w = nw; h = nh;
        }
        return px;
    }

    static int To565(int r, int g, int b) { return ((r >> 3) << 11) | ((g >> 2) << 5) | (b >> 3); }

    static void From565(int c, int[] o)
    {
        int r = (c >> 11) & 31, g = (c >> 5) & 63, b = c & 31;
        o[0] = (r << 3) | (r >> 2); o[1] = (g << 2) | (g >> 4); o[2] = (b << 3) | (b >> 2);
    }

    static void ColorBlock(byte[] px, int w, int h, int bx, int by, System.IO.BinaryWriter o)
    {
        int[] r = new int[16], g = new int[16], b = new int[16];
        int minR = 255, minG = 255, minB = 255, maxR = 0, maxG = 0, maxB = 0;
        for (int k = 0; k < 16; k++)
        {
            int x = Math.Min(w - 1, bx + (k & 3)), y = Math.Min(h - 1, by + (k >> 2));
            int i = (y * w + x) * 4;
            b[k] = px[i]; g[k] = px[i + 1]; r[k] = px[i + 2];
            minR = Math.Min(minR, r[k]); minG = Math.Min(minG, g[k]); minB = Math.Min(minB, b[k]);
            maxR = Math.Max(maxR, r[k]); maxG = Math.Max(maxG, g[k]); maxB = Math.Max(maxB, b[k]);
        }
        // inset bbox (zlepsuje kvalitu range fit)
        int iR = (maxR - minR) >> 4, iG = (maxG - minG) >> 4, iB = (maxB - minB) >> 4;
        minR = Math.Min(255, minR + iR); minG = Math.Min(255, minG + iG); minB = Math.Min(255, minB + iB);
        maxR = Math.Max(0, maxR - iR); maxG = Math.Max(0, maxG - iG); maxB = Math.Max(0, maxB - iB);
        int c0 = To565(maxR, maxG, maxB), c1 = To565(minR, minG, minB);
        uint idx; long err = Fit(r, g, b, ref c0, ref c1, out idx);
        // dopresneni koncovych barev nejmensimi ctverci (2 iterace), ponechat lepsi vysledek
        for (int it = 0; it < 2 && c0 != c1; it++)
        {
            double a2 = 0, b2 = 0, ab = 0; double[] ax = new double[3], bx2 = new double[3];
            double[] wts = { 1.0, 0.0, 2.0 / 3, 1.0 / 3 };
            for (int k = 0; k < 16; k++)
            {
                int p = (int)((idx >> (2 * k)) & 3);
                double al = wts[p], be = 1 - al;
                a2 += al * al; b2 += be * be; ab += al * be;
                ax[0] += al * r[k]; ax[1] += al * g[k]; ax[2] += al * b[k];
                bx2[0] += be * r[k]; bx2[1] += be * g[k]; bx2[2] += be * b[k];
            }
            double det = a2 * b2 - ab * ab;
            if (Math.Abs(det) < 1e-9) break;
            int[] n0 = new int[3], n1 = new int[3];
            for (int c = 0; c < 3; c++)
            {
                n0[c] = Math.Max(0, Math.Min(255, (int)Math.Round((ax[c] * b2 - bx2[c] * ab) / det)));
                n1[c] = Math.Max(0, Math.Min(255, (int)Math.Round((bx2[c] * a2 - ax[c] * ab) / det)));
            }
            int t0 = To565(n0[0], n0[1], n0[2]), t1 = To565(n1[0], n1[1], n1[2]);
            uint ti; long te = Fit(r, g, b, ref t0, ref t1, out ti);
            if (te < err) { err = te; c0 = t0; c1 = t1; idx = ti; } else break;
        }
        o.Write((ushort)c0); o.Write((ushort)c1); o.Write(idx);
    }

    // indexy pro dane koncove barvy (4barevny rezim c0 > c1); vraci soucet ctvercu chyby
    static long Fit(int[] r, int[] g, int[] b, ref int c0, ref int c1, out uint idx)
    {
        if (c0 < c1) { int t = c0; c0 = c1; c1 = t; }
        idx = 0;
        int[] e0 = new int[3], e1 = new int[3];
        From565(c0, e0); From565(c1, e1);
        if (c0 == c1)
        {
            long s = 0;
            for (int k = 0; k < 16; k++) { int dr = r[k] - e0[0], dg = g[k] - e0[1], db = b[k] - e0[2]; s += dr * dr + dg * dg + db * db; }
            return s;
        }
        int[][] pal = new int[4][];
        pal[0] = e0; pal[1] = e1;
        pal[2] = new int[] { (2 * e0[0] + e1[0]) / 3, (2 * e0[1] + e1[1]) / 3, (2 * e0[2] + e1[2]) / 3 };
        pal[3] = new int[] { (e0[0] + 2 * e1[0]) / 3, (e0[1] + 2 * e1[1]) / 3, (e0[2] + 2 * e1[2]) / 3 };
        long tot = 0;
        for (int k = 0; k < 16; k++)
        {
            int best = 0, bd = int.MaxValue;
            for (int p = 0; p < 4; p++)
            {
                int dr = r[k] - pal[p][0], dg = g[k] - pal[p][1], db = b[k] - pal[p][2];
                int dd = dr * dr + dg * dg + db * db;
                if (dd < bd) { bd = dd; best = p; }
            }
            idx |= (uint)best << (2 * k);
            tot += bd;
        }
        return tot;
    }

    static void AlphaBlock(byte[] px, int w, int h, int bx, int by, System.IO.BinaryWriter o)
    {
        int[] al = new int[16];
        int mn = 255, mx = 0;
        for (int k = 0; k < 16; k++)
        {
            int x = Math.Min(w - 1, bx + (k & 3)), y = Math.Min(h - 1, by + (k >> 2));
            al[k] = px[(y * w + x) * 4 + 3];
            mn = Math.Min(mn, al[k]); mx = Math.Max(mx, al[k]);
        }
        o.Write((byte)mx); o.Write((byte)mn);
        int[] pal = new int[8];
        pal[0] = mx; pal[1] = mn;
        for (int i = 1; i < 7; i++) pal[i + 1] = ((7 - i) * mx + i * mn) / 7;
        ulong bits = 0;
        for (int k = 0; k < 16; k++)
        {
            int best = 0, bd = int.MaxValue;
            for (int p = 0; p < 8; p++) { int dd = Math.Abs(al[k] - pal[p]); if (dd < bd) { bd = dd; best = p; } }
            bits |= (ulong)best << (3 * k);
        }
        for (int i = 0; i < 6; i++) o.Write((byte)((bits >> (8 * i)) & 0xFF));
    }

    static void Compress(byte[] px, int w, int h, bool dxt5, System.IO.BinaryWriter o)
    {
        for (int by = 0; by < Math.Max(1, (h + 3) / 4); by++)
            for (int bx = 0; bx < Math.Max(1, (w + 3) / 4); bx++)
            {
                if (dxt5) AlphaBlock(px, w, h, bx * 4, by * 4, o);
                ColorBlock(px, w, h, bx * 4, by * 4, o);
            }
    }

    public static void Write(string path, byte[] px, int w, int h, bool dxt5, bool normal)
    {
        var mips = new System.Collections.Generic.List<Tuple<byte[], int, int>>();
        byte[] cur = px; int cw = w, ch = h;
        mips.Add(Tuple.Create(cur, cw, ch));
        while (cw > 1 || ch > 1)
        {
            byte[] d; int nw, nh;
            Down(cur, cw, ch, out d, out nw, out nh, normal);
            cur = d; cw = nw; ch = nh;
            mips.Add(Tuple.Create(cur, cw, ch));
        }
        // nahled 16x16 (nebo mensi) = mip s sirkou <= 16
        var low = mips.Find(m => m.Item2 <= 16 && m.Item3 <= 16) ?? mips[mips.Count - 1];
        double sr = 0, sg = 0, sb = 0;
        var last = mips[mips.Count - 1].Item1;
        sb = last[0] / 255.0; sg = last[1] / 255.0; sr = last[2] / 255.0;
        uint flags = (dxt5 ? 0x2000u : 0u) | (normal ? 0x80u : 0u);
        using (var f = new System.IO.FileStream(path, System.IO.FileMode.Create))
        using (var o = new System.IO.BinaryWriter(f))
        {
            o.Write(new byte[] { (byte)'V', (byte)'T', (byte)'F', 0 });
            o.Write(7u); o.Write(2u); o.Write(80u);
            o.Write((ushort)w); o.Write((ushort)h); o.Write(flags);
            o.Write((ushort)1); o.Write((ushort)0); o.Write(0u);
            o.Write((float)sr); o.Write((float)sg); o.Write((float)sb); o.Write(0u);
            o.Write(1.0f); o.Write(dxt5 ? 15 : 13); o.Write((byte)mips.Count);
            o.Write(13); o.Write((byte)low.Item2); o.Write((byte)low.Item3); o.Write((ushort)1);
            while (f.Position < 80) o.Write((byte)0);
            Compress(low.Item1, low.Item2, low.Item3, false, o);
            for (int m = mips.Count - 1; m >= 0; m--) Compress(mips[m].Item1, mips[m].Item2, mips[m].Item3, dxt5, o);
        }
    }
}

static class P
{
    // vlastni dekoder PNG (8 bit sedy/RGB/RGBA/seda+alfa, filtry 0-4) – GDI+ pri nacteni obrazku s alfou
    // premultiplikuje -> kde alfa 0, barva se ztrati (cerna okna fasad, 19. 10.)
    static byte[] LoadPng(string path, out int w, out int h)
    {
        var raw = System.IO.File.ReadAllBytes(path);
        Func<int, int> be = o => (raw[o] << 24) | (raw[o + 1] << 16) | (raw[o + 2] << 8) | raw[o + 3];
        w = be(16); h = be(20);
        int depth = raw[24], ctype = raw[25], inter = raw[28];
        if (depth != 8 || inter != 0) throw new Exception("PNG neni 8bit neprokladany");
        int ch = ctype == 0 ? 1 : ctype == 2 ? 3 : ctype == 4 ? 2 : ctype == 6 ? 4 : 0;
        if (ch == 0) throw new Exception("PNG typ " + ctype);
        var idat = new System.IO.MemoryStream();
        int pos = 8;
        while (pos < raw.Length)
        {
            int len = be(pos); string typ = System.Text.Encoding.ASCII.GetString(raw, pos + 4, 4);
            if (typ == "IDAT") idat.Write(raw, pos + 8, len);
            pos += 12 + len;
            if (typ == "IEND") break;
        }
        var zs = new System.IO.MemoryStream(idat.ToArray(), 2, (int)idat.Length - 2);   // zlib hlavicka pryc
        var data = new System.IO.MemoryStream();
        using (var ds = new System.IO.Compression.DeflateStream(zs, System.IO.Compression.CompressionMode.Decompress))
            ds.CopyTo(data);
        var d = data.ToArray();
        int stride = w * ch;
        var cur = new byte[stride]; var prev = new byte[stride];
        var buf = new byte[w * h * 4];
        int p = 0;
        for (int y = 0; y < h; y++)
        {
            int f = d[p++];
            for (int i = 0; i < stride; i++)
            {
                int a = i >= ch ? cur[i - ch] : 0, b = prev[i], c = i >= ch ? prev[i - ch] : 0, x = d[p++];
                switch (f)
                {
                    case 1: x += a; break;
                    case 2: x += b; break;
                    case 3: x += (a + b) / 2; break;
                    case 4:
                        int pp = a + b - c, pa = Math.Abs(pp - a), pb = Math.Abs(pp - b), pc = Math.Abs(pp - c);
                        x += (pa <= pb && pa <= pc) ? a : (pb <= pc ? b : c); break;
                }
                cur[i] = (byte)x;
            }
            for (int xx = 0; xx < w; xx++)
            {
                int o = (y * w + xx) * 4, s = xx * ch;
                byte r, g, bl, al = 255;
                if (ch == 1) { r = g = bl = cur[s]; }
                else if (ch == 2) { r = g = bl = cur[s]; al = cur[s + 1]; }
                else { r = cur[s]; g = cur[s + 1]; bl = cur[s + 2]; if (ch == 4) al = cur[s + 3]; }
                buf[o] = bl; buf[o + 1] = g; buf[o + 2] = r; buf[o + 3] = al;
            }
            var t = prev; prev = cur; cur = t;
        }
        return buf; // BGRA
    }

    static byte[] Load(string path, out int w, out int h)
    {
        if (path.EndsWith(".png", StringComparison.OrdinalIgnoreCase))
        {
            try { return LoadPng(path, out w, out h); }
            catch (Exception) { /* 16 bit apod. -> GDI+ */ }
        }
        using (var src = new Bitmap(path))
        {
            w = src.Width; h = src.Height;
            using (var bmp = new Bitmap(w, h, PixelFormat.Format32bppArgb))
            {
                using (var g = Graphics.FromImage(bmp))
                {
                    g.CompositingMode = System.Drawing.Drawing2D.CompositingMode.SourceCopy;
                    g.DrawImage(src, new Rectangle(0, 0, w, h));
                }
                var d = bmp.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
                var buf = new byte[w * h * 4];
                for (int y = 0; y < h; y++)
                    Marshal.Copy(d.Scan0 + y * d.Stride, buf, y * w * 4, w * 4);
                bmp.UnlockBits(d);
                return buf; // BGRA
            }
        }
    }

    static void Save(string path, byte[] bgra, int w, int h, bool alpha)
    {
        var fmt = alpha ? PixelFormat.Format32bppArgb : PixelFormat.Format24bppRgb;
        using (var bmp = new Bitmap(w, h, fmt))
        {
            var d = bmp.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.WriteOnly, fmt);
            int bpp = alpha ? 4 : 3;
            var row = new byte[w * bpp];
            for (int y = 0; y < h; y++)
            {
                for (int x = 0; x < w; x++)
                    for (int c = 0; c < bpp; c++) row[x * bpp + c] = bgra[(y * w + x) * 4 + c];
                Marshal.Copy(row, 0, d.Scan0 + y * d.Stride, w * bpp);
            }
            bmp.UnlockBits(d);
            bmp.Save(path, ImageFormat.Png);
        }
    }

    // hodnota z obrazku jine velikosti (nejblizsi soused), kanal c (0=B,1=G,2=R,3=A)
    static int At(byte[] b, int bw, int bh, int x, int y, int w, int h, int c)
    {
        return b[((y * bh / h) * bw + (x * bw / w)) * 4 + c];
    }

    static int Gloss(int rough, double lo, double hi)
    {
        double g = 1.0 - rough / 255.0;
        double v = (g - lo) / (hi - lo);
        return (int)(Math.Max(0, Math.Min(1, v)) * 255);
    }

    // ---- vlastni povrchy (own, 4. 11.) ----
    // plosne prevzorkovani (prumer pres pokryte pixely), separabilne
    static byte[] Resize(byte[] s, int w, int h, int nw, int nh)
    {
        var tmp = new double[nw * h * 4];
        double sx = (double)w / nw;
        for (int o = 0; o < nw; o++)
        {
            double a0 = o * sx, b0 = (o + 1) * sx;
            for (int i = (int)a0; i < b0 && i < w; i++)
            {
                double f = (Math.Min(b0, i + 1) - Math.Max(a0, i)) / sx;
                if (f <= 0) continue;
                for (int y = 0; y < h; y++)
                    for (int c = 0; c < 4; c++) tmp[(y * nw + o) * 4 + c] += s[(y * w + i) * 4 + c] * f;
            }
        }
        var d = new byte[nw * nh * 4];
        var acc = new double[nw * 4];
        double sy = (double)h / nh;
        for (int o = 0; o < nh; o++)
        {
            Array.Clear(acc, 0, acc.Length);
            double a0 = o * sy, b0 = (o + 1) * sy;
            for (int i = (int)a0; i < b0 && i < h; i++)
            {
                double f = (Math.Min(b0, i + 1) - Math.Max(a0, i)) / sy;
                if (f <= 0) continue;
                for (int k = 0; k < nw * 4; k++) acc[k] += tmp[i * nw * 4 + k] * f;
            }
            for (int k = 0; k < nw * 4; k++) d[o * nw * 4 + k] = (byte)Math.Max(0, Math.Min(255, (int)(acc[k] + 0.5)));
        }
        return d;
    }

    static double[] Smooth(double[] p, int r, bool wrap)
    {
        int L = p.Length; var o = new double[L];
        for (int i = 0; i < L; i++)
        {
            double s = 0;
            for (int k = -r; k <= r; k++)
            {
                int j = i + k;
                j = wrap ? ((j % L) + L) % L : Math.Max(0, Math.Min(L - 1, j));
                s += p[j];
            }
            o[i] = s / (2 * r + 1);
        }
        return o;
    }

    static int Wrap(int i, int L) { return ((i % L) + L) % L; }

    // n nejtmavsich car s rozestupem ~L/n + konec periody (druha spara u okraje, jinak start+L)
    static int[] Joints(double[] prof, int n)
    {
        int L = prof.Length; var sm = Smooth(prof, 6, true);
        int a = 0; for (int i = 1; i < L; i++) if (sm[i] < sm[a]) a = i;
        var o = new System.Collections.Generic.List<int>();
        o.Add(a);
        for (int j = 1; j < n; j++)
        {
            double c = a + j * (double)L / n; int best = int.MinValue;
            for (int d = -(int)(L * 0.08); d < (int)(L * 0.08); d++)
            {
                int i = (int)c + d;
                if (best == int.MinValue || sm[Wrap(i, L)] < sm[Wrap(best, L)]) best = i;
            }
            o.Add(Wrap(best, L));
        }
        o.Sort();
        var srt = (double[])sm.Clone(); Array.Sort(srt);
        double thr = (srt[L / 2] + sm[o[0]]) / 2.0;
        int lo = o[o.Count - 1] + (int)(L * 0.25), hi = o[0] + L - 6, end = -1;
        for (int i = lo; i < hi; i++) if (end < 0 || sm[i % L] < sm[end % L]) end = i;
        o.Add(end >= 0 && sm[end % L] < thr ? end : o[0] + L);
        return o.ToArray();
    }

    // cilovy pixel -> zdrojova souradnice, po castech linearne (src i dst vc. koncoveho bodu)
    static double[] PieceMap(double[] src, double[] dst, int L, bool wrap)
    {
        var m = new double[L];
        for (int t = 0; t < L; t++)
        {
            double tt = (wrap && t < dst[0]) ? t + L : t;
            for (int i = 0; i < dst.Length - 1; i++)
                if (dst[i] <= tt && tt <= dst[i + 1])
                {
                    double f = (tt - dst[i]) / (dst[i + 1] - dst[i]);
                    double v = src[i] + f * (src[i + 1] - src[i]);
                    m[t] = wrap ? ((v % L) + L) % L : Math.Max(0, Math.Min(L - 1, v));
                    break;
                }
        }
        return m;
    }

    static byte[] Sample(byte[] s, int w, int h, double[] mx, double[] my)
    {
        var d = new byte[w * h * 4];
        for (int y = 0; y < h; y++)
        {
            double yy = my[y]; int y0 = (int)yy; double fy = yy - y0; int y1 = (y0 + 1) % h; y0 %= h;
            for (int x = 0; x < w; x++)
            {
                double xx = mx[x]; int x0 = (int)xx; double fx = xx - x0; int x1 = (x0 + 1) % w; x0 %= w;
                for (int c = 0; c < 4; c++)
                {
                    double v = (s[(y0 * w + x0) * 4 + c] * (1 - fx) + s[(y0 * w + x1) * 4 + c] * fx) * (1 - fy)
                             + (s[(y1 * w + x0) * 4 + c] * (1 - fx) + s[(y1 * w + x1) * 4 + c] * fx) * fy;
                    d[(y * w + x) * 4 + c] = (byte)(v + 0.5);
                }
            }
        }
        return d;
    }

    static double[] Ident(int L) { var m = new double[L]; for (int i = 0; i < L; i++) m[i] = i; return m; }

    static double[] Profile(byte[] s, int w, int h, bool cols)
    {
        int L = cols ? w : h; var p = new double[L];
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                int i = (y * w + x) * 4;
                p[cols ? x : y] += s[i] + s[i + 1] + s[i + 2];
            }
        return p;
    }

    static int[] Ints(string v)
    {
        var p = v.Split(',');
        var o = new int[p.Length];
        for (int i = 0; i < p.Length; i++) o[i] = int.Parse(p[i]);
        return o;
    }

    static double[] Dbl(int[] v) { var o = new double[v.Length]; for (int i = 0; i < v.Length; i++) o[i] = v[i]; return o; }

    static byte[] Own(string[] a, byte[] px, ref int w, ref int h)
    {
        int W = int.Parse(a[3]), H = int.Parse(a[4]);
        var opt = new System.Collections.Generic.Dictionary<string, string>();
        for (int i = 5; i < a.Length; i++) { int e = a[i].IndexOf('='); opt[a[i].Substring(0, e)] = a[i].Substring(e + 1); }
        if (opt.ContainsKey("crop"))
        {
            // crop=x0,y0,x1,y1 v pixelech vstupu (pred vyrezem na pomer cile)
            var c = Ints(opt["crop"]);
            int nw0 = c[2] - c[0], nh0 = c[3] - c[1]; var c1 = new byte[nw0 * nh0 * 4];
            for (int y = 0; y < nh0; y++) Array.Copy(px, ((y + c[1]) * w + c[0]) * 4, c1, y * nw0 * 4, nw0 * 4);
            px = c1; w = nw0; h = nh0;
        }
        double ar = (double)W / H;
        int cw = w, ch = h;
        if (opt.ContainsKey("stretch")) { }   // bez vyrezu na pomer – rozdilne meritko os (pak remapy)
        else if ((double)w / h > ar) cw = (int)Math.Round(h * ar); else ch = (int)Math.Round(w / ar);
        if (cw != w || ch != h)
        {
            int ox = (w - cw) / 2, oy = (h - ch) / 2; var c2 = new byte[cw * ch * 4];
            for (int y = 0; y < ch; y++) Array.Copy(px, ((y + oy) * w + ox) * 4, c2, y * cw * 4, cw * 4);
            px = c2; w = cw; h = ch;
        }
        px = Resize(px, w, h, W, H); w = W; h = H;
        if (opt.ContainsKey("grid"))
        {
            var parts = opt["grid"].Split('/');
            var tx = Ints(parts[0]); var ty = Ints(parts[1]);
            var sx = Joints(Profile(px, w, h, true), tx.Length + 1);
            var sy = Joints(Profile(px, w, h, false), ty.Length + 1);
            Console.WriteLine("spary zdroj x " + string.Join(",", sx) + "  y " + string.Join(",", sy));
            var dx = new double[tx.Length + 2]; var dy = new double[ty.Length + 2];
            for (int i = 0; i < tx.Length; i++) dx[i + 1] = tx[i];
            dx[tx.Length + 1] = w;
            for (int i = 0; i < ty.Length; i++) dy[i + 1] = ty[i];
            dy[ty.Length + 1] = h;
            px = Sample(px, w, h, PieceMap(Dbl(sx), dx, w, true), PieceMap(Dbl(sy), dy, h, true));
        }
        if (opt.ContainsKey("gridx"))
        {
            // gridx=x1,..,xn  jen svisle spary (n stejne sirokych panelu, zadna spara HL2 na okraji), periodicky
            // pres okraj; konec periody = prvni spara + w (spara na okraji obrazku je ta sama jako na druhem)
            var tx = Ints(opt["gridx"]); int n = tx.Length;
            var sm = Smooth(Profile(px, w, h, true), 4, true);
            var hp = new double[w];
            for (int i = 0; i < w; i++)
            {
                double s = 0; for (int k = -24; k <= 24; k++) s += sm[Wrap(i + k, w)];
                hp[i] = sm[i] - s / 49;
            }
            int a0 = 0; for (int i = 1; i < w; i++) if (hp[i] < hp[a0]) a0 = i;
            var src = new double[n + 1]; var dst = new double[n + 1];
            var found = new int[n];
            for (int j = 0; j < n; j++)
            {
                double c = a0 + j * (double)w / n; int best = int.MinValue;
                for (int d = -(int)(w * 0.06); d < (int)(w * 0.06); d++)
                {
                    int i = (int)c + d;
                    if (best == int.MinValue || hp[Wrap(i, w)] < hp[Wrap(best, w)]) best = i;
                }
                found[j] = best;
            }
            // nejlevejsi nalezenou paruj s prvnim cilem
            int first = 0; for (int j = 1; j < n; j++) if (Wrap(found[j], w) < Wrap(found[first], w)) first = j;
            var sv = new string[n];
            for (int j = 0; j < n; j++)
            {
                int f = found[(first + j) % n]; double v = Wrap(f, w);
                if (j > 0 && v < src[j - 1]) v += w;
                src[j] = v; dst[j] = tx[j]; sv[j] = ((int)v).ToString();
            }
            src[n] = src[0] + w; dst[n] = tx[0] + w;
            Console.WriteLine("spary x zdroj " + string.Join(",", sv));
            var mx = new double[w];
            for (int t = 0; t < w; t++)
            {
                double tt = t < dst[0] ? t + w : t;
                for (int i = 0; i < n; i++)
                    if (dst[i] <= tt && tt <= dst[i + 1])
                    {
                        double f = (tt - dst[i]) / (dst[i + 1] - dst[i]);
                        mx[t] = ((src[i] + f * (src[i + 1] - src[i])) % w + w) % w; break;
                    }
            }
            px = Sample(px, w, h, mx, Ident(h));
        }
        if (opt.ContainsKey("liny"))
        {
            // ostra tenka cara = radek tmavsi nez okoli +-24 (high-pass), ne pozvolne ztmavnuti u okraje;
            // okraje 3 % vynechat; posun, ktery by usek natahl/smrstil mimo 0.8-1.25, se zahodi (4. 11.: sokl
            // nalezen na radku 2046 -> 1 radek roztazeny pres 90 px)
            var tg = Ints(opt["liny"]); var sm = Smooth(Profile(px, w, h, false), 2, false);
            var hp = new double[h];
            for (int i = 0; i < h; i++)
            {
                double s = 0; int n = 0;
                for (int k = -24; k <= 24; k++) { int j = i + k; if (j >= 0 && j < h) { s += sm[j]; n++; } }
                hp[i] = sm[i] - s / n;
            }
            var sl = new System.Collections.Generic.List<double>(); var dl = new System.Collections.Generic.List<double>();
            sl.Add(0); dl.Add(0);
            foreach (int t in tg)
            {
                int best = -1;
                int lo = Math.Max((int)(h * 0.03), (int)(t - h * 0.08)), hi = Math.Min((int)(h * 0.97), (int)(t + h * 0.08));
                for (int i = lo; i < hi; i++) if (best < 0 || hp[i] < hp[best]) best = i;
                Console.WriteLine("cara y " + t + ": zdroj " + best);
                if (best > sl[sl.Count - 1]) { sl.Add(best); dl.Add(t); }
            }
            sl.Add(h - 1); dl.Add(h - 1);
            bool ok = true;
            for (int i = 0; i < sl.Count - 1; i++)
            {
                double q = (dl[i + 1] - dl[i]) / Math.Max(1.0, sl[i + 1] - sl[i]);
                Console.WriteLine(string.Format("  usek {0}-{1} -> {2}-{3}: x{4:0.00}", sl[i], sl[i + 1], dl[i], dl[i + 1], q));
                if (q < 0.6 || q > 1.6) ok = false;
            }
            if (ok) px = Sample(px, w, h, Ident(w), PieceMap(sl.ToArray(), dl.ToArray(), h, false));
            else Console.WriteLine("cary y: posun by obraz prilis deformoval -> NEPOSUNUTO");
        }
        if (opt.ContainsKey("blendx"))
        {
            int B = int.Parse(opt["blendx"]), nw = w - B; var b2 = new byte[nw * h * 4];
            for (int y = 0; y < h; y++)
                for (int x = 0; x < nw; x++)
                    for (int c = 0; c < 4; c++)
                    {
                        int v = px[(y * w + x) * 4 + c];
                        if (x < B) { double t = (double)x / B; v = (int)(px[(y * w + x + nw) * 4 + c] * (1 - t) + v * t + 0.5); }
                        b2[(y * nw + x) * 4 + c] = (byte)v;
                    }
            px = Resize(b2, nw, h, w, h);
        }
        if (opt.ContainsKey("remapy"))
        {
            // remapy=s0,s1,..:d0,d1,..  radky vystupu: zdrojove pozice s_i -> cilove d_i (po castech linearne)
            var pr = opt["remapy"].Split(':');
            var s = Dbl(Ints(pr[0])); var d = Dbl(Ints(pr[1]));
            px = Sample(px, w, h, Ident(w), PieceMap(s, d, h, false));
        }
        if (opt.ContainsKey("bandmean"))
        {
            // bandmean=y0-y1:r,g,b;y0-y1:r,g,b  barva kazdeho pasu nasobena na prumer (RGB)
            foreach (var bm in opt["bandmean"].Split(';'))
            {
                var p2 = bm.Split(':'); var yy = p2[0].Split('-'); var m = Ints(p2[1]);
                int y0 = int.Parse(yy[0]), y1 = Math.Min(h, int.Parse(yy[1]));
                var sum = new double[3];
                for (int y = y0; y < y1; y++) for (int x = 0; x < w; x++) for (int c = 0; c < 3; c++) sum[c] += px[(y * w + x) * 4 + c];
                double n = (double)w * (y1 - y0); var k = new double[3];
                for (int c = 0; c < 3; c++) k[c] = m[2 - c] / Math.Max(1.0, sum[c] / n);
                for (int y = y0; y < y1; y++) for (int x = 0; x < w; x++) for (int c = 0; c < 3; c++)
                {
                    int i = (y * w + x) * 4 + c; px[i] = (byte)Math.Min(255, (int)(px[i] * k[c] + 0.5));
                }
                Console.WriteLine(string.Format("pas {0}-{1}: barva x {2:0.00} {3:0.00} {4:0.00}", y0, y1, k[2], k[1], k[0]));
            }
        }
        if (opt.ContainsKey("padbottom"))
        {
            // padbottom=N  pridat N cernych radku dole (nepouzita cast textury HL2)
            int N = int.Parse(opt["padbottom"]); var p3 = new byte[w * (h + N) * 4];
            Array.Copy(px, p3, px.Length); px = p3; h += N;
        }
        if (opt.ContainsKey("padright"))
        {
            // padright=N (6. 11., okenice woodshutters001a)  N cernych sloupcu vpravo (nepouzita cast textury HL2)
            int N = int.Parse(opt["padright"]), nw = w + N; var p4 = new byte[nw * h * 4];
            for (int y = 0; y < h; y++) Array.Copy(px, y * w * 4, p4, y * nw * 4, w * 4);
            px = p4; w = nw;
        }
        if (opt.ContainsKey("mean"))
        {
            var m = Ints(opt["mean"]); var sum = new double[3];
            // meanrect=x0,y0,x1,y1 (5. 11.): prumer jen z teto oblasti vystupu (cista omitka, bez dveri/okna), nasobi se cely obraz
            int rx0 = 0, ry0 = 0, rx1 = w, ry1 = h;
            if (opt.ContainsKey("meanrect")) { var q = Ints(opt["meanrect"]); rx0 = q[0]; ry0 = q[1]; rx1 = Math.Min(w, q[2]); ry1 = Math.Min(h, q[3]); }
            for (int y = ry0; y < ry1; y++) for (int x = rx0; x < rx1; x++) for (int c = 0; c < 3; c++) sum[c] += px[(y * w + x) * 4 + c];
            double nn = (double)(rx1 - rx0) * (ry1 - ry0);
            var k = new double[3];
            for (int c = 0; c < 3; c++) k[c] = m[2 - c] / (sum[c] / nn);   // BGRA vs RGB
            for (int i = 0; i < w * h; i++) for (int c = 0; c < 3; c++) px[i * 4 + c] = (byte)Math.Min(255, (int)(px[i * 4 + c] * k[c] + 0.5));
            Console.WriteLine(string.Format("barva x {0:0.000} {1:0.000} {2:0.000} (RGB)", k[2], k[1], k[0]));
        }
        for (int i = 0; i < w * h; i++) px[i * 4 + 3] = 255;
        return px;
    }

    static int Main(string[] a)
    {
        try
        {
            int w, h;
            switch (a[0])
            {
                case "to8":
                {
                    var b = Load(a[1], out w, out h);
                    Save(a[2], b, w, h, false);
                    break;
                }
                case "normgloss":
                {
                    var n = Load(a[1], out w, out h);
                    double lo = double.Parse(a[4], System.Globalization.CultureInfo.InvariantCulture);
                    double hi = double.Parse(a[5], System.Globalization.CultureInfo.InvariantCulture);
                    if (a[2] != "-")
                    {
                        int rw, rh;
                        var r = Load(a[2], out rw, out rh);
                        for (int y = 0; y < h; y++)
                            for (int x = 0; x < w; x++)
                                n[(y * w + x) * 4 + 3] = (byte)Gloss(At(r, rw, rh, x, y, w, h, 2), lo, hi);
                    }
                    else for (int i = 3; i < n.Length; i += 4) n[i] = 128;
                    Save(a[3], n, w, h, true);
                    break;
                }
                case "mask":
                {
                    var r = Load(a[1], out w, out h);
                    double lo = double.Parse(a[3], System.Globalization.CultureInfo.InvariantCulture);
                    double hi = double.Parse(a[4], System.Globalization.CultureInfo.InvariantCulture);
                    for (int i = 0; i < r.Length; i += 4)
                    {
                        byte g = (byte)Gloss(r[i + 2], lo, hi);
                        r[i] = r[i + 1] = r[i + 2] = g;
                    }
                    Save(a[2], r, w, h, false);
                    break;
                }
                case "bake":
                {
                    var col = Load(a[1], out w, out h);
                    int nw, nh, aw = 0, ah = 0;
                    var nor = Load(a[2], out nw, out nh);
                    byte[] ao = a[3] != "-" ? Load(a[3], out aw, out ah) : null;
                    double shade = double.Parse(a[5], System.Globalization.CultureInfo.InvariantCulture);
                    double lx = -0.4 / 1.03, ly = 0.5 / 1.03, lz = 0.77 / 1.03;
                    for (int y = 0; y < h; y++)
                        for (int x = 0; x < w; x++)
                        {
                            double nx = At(nor, nw, nh, x, y, w, h, 2) / 127.5 - 1;
                            double ny = -(At(nor, nw, nh, x, y, w, h, 1) / 127.5 - 1);
                            double nz = At(nor, nw, nh, x, y, w, h, 0) / 127.5 - 1;
                            double d = Math.Max(0, nx * lx + ny * ly + nz * lz);
                            double f = 1.0 + shade * (d - nz * lz);
                            if (ao != null) f *= 0.4 + 0.6 * At(ao, aw, ah, x, y, w, h, 2) / 255.0;
                            int i = (y * w + x) * 4;
                            for (int c = 0; c < 3; c++) col[i + c] = (byte)Math.Max(0, Math.Min(255, (int)(col[i + c] * f)));
                        }
                    Save(a[4], col, w, h, false);
                    break;
                }
                case "planks":
                {
                    // (5. 11., woodfloor008a) normala prken jako u kvalitnich addonu: plocha skoro rovna (kresba z jasu
                    // zeslabena grain), spary (cele svisle sloupce) a spoje (pricne radky uvnitr prkna) = hluboke drazky
                    // se zaoblenou hranou; alfa = maska lesku (hrany drazek leskle, plocha matna).
                    // planks <color> <out_rgba> [grain=0.35] [depth=220] [bevel=14] [core=4] [alpha=30,100,150] [joint=0.72]  (px pri 2048)
                    var col = Load(a[1], out w, out h);
                    // alpha=lo,hi,hrana (lesk plochy podle jasu lo..hi, hrany drazek); core = min. polosirka spary
                    double grain = 0.35, depth = 220, bevel = 14 * w / 2048.0, jth = 0.72, core = 4 * w / 2048.0; int aLo = 30, aHi = 100, a1 = 150;
                    for (int i = 3; i < a.Length; i++)
                    {
                        var kv = a[i].Split('='); double v0 = double.Parse(kv[1].Split(',')[0], System.Globalization.CultureInfo.InvariantCulture);
                        if (kv[0] == "grain") grain = v0; else if (kv[0] == "depth") depth = v0; else if (kv[0] == "bevel") bevel = v0;
                        else if (kv[0] == "joint") jth = v0; else if (kv[0] == "core") core = v0;
                        else if (kv[0] == "alpha") { var p2 = Ints(kv[1]); aLo = p2[0]; aHi = p2[1]; a1 = p2[2]; }
                    }
                    var lum = new double[w * h];
                    for (int i = 0; i < w * h; i++) lum[i] = (col[i * 4] + col[i * 4 + 1] + col[i * 4 + 2]) / 3.0;
                    // spary: minima profilu sloupcu
                    var P = new double[w]; double pm = 0;
                    for (int x = 0; x < w; x++) { double s = 0; for (int y = 0; y < h; y++) s += lum[y * w + x]; P[x] = s / h; pm += P[x]; }
                    pm /= w;
                    int sup = Math.Max(8, w / 40);
                    var gaps = new System.Collections.Generic.List<int[]>();   // [stred, polosirka]
                    for (int x = 0; x < w; x++)
                    {
                        if (P[x] >= pm * 0.75) continue;
                        bool mn = true;
                        for (int d = -sup; d <= sup && mn; d++) if (d != 0 && P[Wrap(x + d, w)] < P[x]) mn = false;
                        if (!mn) continue;
                        double half = (P[x] + pm) / 2; int l = 0, r = 0;
                        while (l < sup && P[Wrap(x - l - 1, w)] < half) l++;
                        while (r < sup && P[Wrap(x + r + 1, w)] < half) r++;
                        gaps.Add(new[] { x, Math.Max((int)core, (l + r + 1) / 2) });
                    }
                    var gd = new double[w * h];   // hloubka drazky 0..1
                    var gb = new double[w * h];   // 1 = na zaoblene hrane
                    Func<double, double, double> prof = (t, hw) => t < hw ? 1.0 : (t < hw + bevel ? (1 + Math.Cos(Math.PI * (t - hw) / bevel)) / 2 : 0.0);
                    Func<double, double, double> edge = (t, hw) => (t >= hw - 1 && t < hw + bevel) ? Math.Sin(Math.PI * Math.Max(0, t - hw + 1) / (bevel + 1)) : 0.0;
                    Console.Write("spary x:");
                    foreach (var g in gaps)
                    {
                        Console.Write(" " + g[0] + "/" + g[1]);
                        for (int dx = -(g[1] + (int)bevel + 1); dx <= g[1] + (int)bevel + 1; dx++)
                        {
                            int x = Wrap(g[0] + dx, w); double t = Math.Abs(dx), v = prof(t, g[1]), e = edge(t, g[1]);
                            for (int y = 0; y < h; y++) { int i = y * w + x; gd[i] = Math.Max(gd[i], v); gb[i] = Math.Max(gb[i], e); }
                        }
                    }
                    Console.WriteLine();
                    // spoje: v kazdem prkne (mezi sousednimi sparami) minima profilu radku vnitrku prkna
                    var gx = new System.Collections.Generic.List<int>(); foreach (var g in gaps) gx.Add(g[0]); gx.Sort();
                    int nj = 0;
                    for (int k2 = 0; k2 < gx.Count; k2++)
                    {
                        int x0 = gx[k2], x1 = k2 + 1 < gx.Count ? gx[k2 + 1] : gx[0] + w, pw = x1 - x0;
                        int i0 = x0 + pw / 6, i1 = x1 - pw / 6;
                        var R = new double[h]; double rm = 0;
                        for (int y = 0; y < h; y++) { double s = 0; for (int x = i0; x < i1; x++) s += lum[y * w + Wrap(x, w)]; R[y] = s / (i1 - i0); rm += R[y]; }
                        rm /= h;
                        int jsup = Math.Max(16, h / 16);
                        for (int y = 0; y < h; y++)
                        {
                            if (R[y] >= rm * jth) continue;
                            bool mn = true;
                            for (int d = -jsup; d <= jsup && mn; d++) if (d != 0 && R[Wrap(y + d, h)] < R[y]) mn = false;
                            if (!mn) continue;
                            double half = (R[y] + rm) / 2; int l = 0, r = 0;
                            while (l < sup && R[Wrap(y - l - 1, h)] < half) l++;
                            while (r < sup && R[Wrap(y + r + 1, h)] < half) r++;
                            int hw = Math.Max(1, (l + r + 1) / 2);
                            // spoj = uzka cara tmava pres vetsinu sirky prkna (ne skvrna, ne rada hrebiku)
                            if (hw > Math.Max(2, 4 * h / 2048)) continue;
                            int dark = 0;
                            for (int x = i0; x < i1; x++)
                            {
                                double m2 = 1e9;
                                for (int d = -hw - 1; d <= hw + 1; d++) m2 = Math.Min(m2, lum[Wrap(y + d, h) * w + Wrap(x, w)]);
                                if (m2 < rm * 0.8) dark++;
                            }
                            if (dark < 0.7 * (i1 - i0)) continue;
                            nj++; hw = Math.Max(hw, (int)core);
                            Console.WriteLine("spoj prkno x " + Wrap(x0, w) + "-" + Wrap(x1, w) + " y " + y + "/" + hw);
                            for (int dy = -(hw + (int)bevel + 1); dy <= hw + (int)bevel + 1; dy++)
                            {
                                int yy = Wrap(y + dy, h); double t = Math.Abs(dy), v = prof(t, hw), e = edge(t, hw);
                                for (int x = x0; x < x1; x++) { int i = yy * w + Wrap(x, w); gd[i] = Math.Max(gd[i], v); gb[i] = Math.Max(gb[i], e); }
                            }
                        }
                    }
                    // kresba: high-pass jasu (jako self), zeslabena
                    int B = Math.Max(4, w / 64), gw2 = w / B, gh2 = h / B;
                    var gm = new double[gw2 * gh2];
                    for (int yy = 0; yy < gh2; yy++)
                        for (int xx = 0; xx < gw2; xx++)
                        {
                            double s = 0;
                            for (int y = yy * B; y < yy * B + B; y++) for (int x = xx * B; x < xx * B + B; x++) s += lum[y * w + x];
                            gm[yy * gw2 + xx] = s / (B * B);
                        }
                    var hg = new double[w * h];
                    for (int y = 0; y < h; y++)
                        for (int x = 0; x < w; x++)
                        {
                            int i = y * w + x;
                            hg[i] = grain * (lum[i] - gm[((y / B) % gh2) * gw2 + (x / B) % gw2]) * (1 - gd[i]) - depth * gd[i];
                        }
                    double kk = 2.5 / 255.0 * (w / 1024.0);
                    var srt = (double[])lum.Clone(); Array.Sort(srt);
                    double lp5 = srt[srt.Length / 20], lp95 = srt[srt.Length * 19 / 20];
                    var outp = new byte[w * h * 4];
                    for (int y = 0; y < h; y++)
                        for (int x = 0; x < w; x++)
                        {
                            double dx = (hg[y * w + (x + 1) % w] - hg[y * w + (x + w - 1) % w]) * kk;
                            double dy = (hg[((y + 1) % h) * w + x] - hg[((y + h - 1) % h) * w + x]) * kk;
                            double n = Math.Sqrt(dx * dx + dy * dy + 1.0);
                            int i = (y * w + x) * 4;
                            outp[i + 2] = (byte)((-dx / n * 0.5 + 0.5) * 255);
                            outp[i + 1] = (byte)((dy / n * 0.5 + 0.5) * 255);
                            outp[i] = (byte)((1.0 / n * 0.5 + 0.5) * 255);
                            // (5. 11.) lesk plochy podle jasu (vybelene drevo lesklejsi, skvrny/suky/spary matne) jako
                            // u PBR woodfloor005a (alfa p10 31 / p90 114) – jednolita alfa = mdly rovnomerny odraz
                            int j = y * w + x;
                            double ln = Math.Max(0, Math.Min(1, (lum[j] - lp5) / (lp95 - lp5 + 1e-6)));
                            double flat = (aLo + (aHi - aLo) * ln) * (1 - gd[j]) + aLo * 0.5 * gd[j];
                            double al = flat + (a1 - flat) * gb[j];
                            outp[i + 3] = (byte)Math.Max(0, Math.Min(255, Math.Round(al)));
                        }
                    Save(a[2], outp, w, h, true);
                    Console.WriteLine("spar " + gaps.Count + ", spoju " + nj);
                    return 0;
                }
                case "self":
                {
                    var col = Load(a[1], out w, out h);
                    var lum = new double[w * h];
                    double mn = 1e9, mx = -1e9;
                    for (int i = 0; i < w * h; i++)
                    {
                        lum[i] = (col[i * 4] + col[i * 4 + 1] + col[i * 4 + 2]) / 3.0;
                        mn = Math.Min(mn, lum[i]); mx = Math.Max(mx, lum[i]);
                    }
                    int B = Math.Max(4, w / 64), gw = w / B, gh = h / B;
                    var g = new double[gw * gh];
                    for (int gy = 0; gy < gh; gy++)
                        for (int gx = 0; gx < gw; gx++)
                        {
                            double s = 0;
                            for (int y = gy * B; y < gy * B + B; y++)
                                for (int x = gx * B; x < gx * B + B; x++) s += lum[y * w + x];
                            g[gy * gw + gx] = s / (B * B);
                        }
                    var hgt = new double[w * h];
                    for (int y = 0; y < h; y++)
                        for (int x = 0; x < w; x++)
                            hgt[y * w + x] = lum[y * w + x] - g[((y / B) % gh) * gw + (x / B) % gw];
                    double k = 2.5 / 255.0 * (w / 1024.0);
                    // (6. 11., strk gravelfloor004a) volitelne blur=R (px pri 2048; 3 pruchody box = ~gauss) a sila=S:
                    // normala z jasu zrniteho povrchu = sum -> v DXT1 bloky 4x4 + barevne kosticky pod bump lightmapou
                    var sopt = new System.Collections.Generic.Dictionary<string, string>();
                    for (int ai = 4; ai < a.Length; ai++) { var kv = a[ai].Split('='); if (kv.Length == 2) sopt[kv[0]] = kv[1]; }
                    if (sopt.ContainsKey("sila")) k *= double.Parse(sopt["sila"], System.Globalization.CultureInfo.InvariantCulture);
                    if (sopt.ContainsKey("blur"))
                    {
                        int R = Math.Max(1, (int)(int.Parse(sopt["blur"]) * w / 2048.0));
                        var tmp = new double[w * h];
                        for (int pass = 0; pass < 3; pass++)
                        {
                            for (int y = 0; y < h; y++)
                            {
                                double s = 0;
                                for (int d = -R; d <= R; d++) s += hgt[y * w + ((d % w) + w) % w];
                                for (int x = 0; x < w; x++)
                                {
                                    tmp[y * w + x] = s / (2 * R + 1);
                                    s += hgt[y * w + (x + R + 1) % w] - hgt[y * w + ((x - R) % w + w) % w];
                                }
                            }
                            for (int x = 0; x < w; x++)
                            {
                                double s = 0;
                                for (int d = -R; d <= R; d++) s += tmp[(((d % h) + h) % h) * w + x];
                                for (int y = 0; y < h; y++)
                                {
                                    hgt[y * w + x] = s / (2 * R + 1);
                                    s += tmp[((y + R + 1) % h) * w + x] - tmp[(((y - R) % h + h) % h) * w + x];
                                }
                            }
                        }
                        Console.WriteLine("self: vyska rozmazana R=" + R + ", sila x" + (sopt.ContainsKey("sila") ? sopt["sila"] : "1"));
                    }
                    var nor = new byte[w * h * 4];
                    var rough = new byte[w * h * 4];
                    for (int y = 0; y < h; y++)
                        for (int x = 0; x < w; x++)
                        {
                            double dx = (hgt[y * w + (x + 1) % w] - hgt[y * w + (x + w - 1) % w]) * k;
                            double dy = (hgt[((y + 1) % h) * w + x] - hgt[((y + h - 1) % h) * w + x]) * k;
                            double n = Math.Sqrt(dx * dx + dy * dy + 1.0);
                            int i = (y * w + x) * 4;
                            nor[i + 2] = (byte)((-dx / n * 0.5 + 0.5) * 255);   // R
                            nor[i + 1] = (byte)((dy / n * 0.5 + 0.5) * 255);    // G
                            nor[i] = (byte)((1.0 / n * 0.5 + 0.5) * 255);       // B
                            nor[i + 3] = 255;
                            byte r = (byte)(255 - (int)((lum[y * w + x] - mn) / (mx - mn + 1e-6) * 255));
                            rough[i] = rough[i + 1] = rough[i + 2] = r; rough[i + 3] = 255;
                        }
                    Save(a[2], nor, w, h, false);
                    Save(a[3], rough, w, h, false);
                    break;
                }
                case "fillblack":
                {
                    // fillblack <in> <out> [prah=14]: souvisle ciste cerne oblasti -> okna = tmave tonovane sklo
                    // (svisly prechod, jemny odlesk, sum); oblast dotykajici se spodniho okraje = tmavy plech
                    var px = Load(a[1], out w, out h);
                    int thr = a.Length > 3 ? int.Parse(a[3]) : 14;
                    var lab = new int[w * h];
                    var rnd = new Random(7);
                    int next = 0;
                    var stack = new System.Collections.Generic.Stack<int>();
                    Func<int, bool> dark = i => px[i * 4] + px[i * 4 + 1] + px[i * 4 + 2] < thr * 3;
                    for (int s = 0; s < w * h; s++)
                    {
                        if (lab[s] != 0 || !dark(s)) continue;
                        next++;
                        var pts = new System.Collections.Generic.List<int>();
                        int minx = w, maxx = 0, miny = h, maxy = 0;
                        stack.Push(s); lab[s] = next;
                        while (stack.Count > 0)
                        {
                            int i = stack.Pop(); pts.Add(i);
                            int x = i % w, y = i / w;
                            minx = Math.Min(minx, x); maxx = Math.Max(maxx, x); miny = Math.Min(miny, y); maxy = Math.Max(maxy, y);
                            int[] nb = { x > 0 ? i - 1 : -1, x < w - 1 ? i + 1 : -1, y > 0 ? i - w : -1, y < h - 1 ? i + w : -1 };
                            foreach (int j in nb) if (j >= 0 && lab[j] == 0 && dark(j)) { lab[j] = next; stack.Push(j); }
                        }
                        if (pts.Count < 64) continue;  // drobne cerne detaily (nyty, stiny) nechat
                        bool bottom = maxy >= h - 2;
                        double bh = Math.Max(1, maxy - miny), bw = Math.Max(1, maxx - minx);
                        foreach (int i in pts)
                        {
                            int x = i % w, y = i / w;
                            double fy = (y - miny) / bh, fx = (x - minx) / bw, n = rnd.NextDouble() * 6 - 3;
                            double r, g, bl;
                            if (bottom)
                            {   // tmavy zasinely plech podvozku
                                double v = 34 + 6 * Math.Sin(x * 0.05) + n;
                                r = v + 2; g = v; bl = v - 3;
                            }
                            else
                            {   // tmave sklo: nahore svetlejsi (obloha), dole tmave; diagonalni odlesk
                                double baseV = 52 - 26 * fy;
                                double refl = Math.Max(0, 1 - Math.Abs((fx + fy * 0.6) - 0.55) * 6) * 22;
                                r = baseV * 0.85 + refl + n; g = baseV * 0.95 + refl + n; bl = baseV * 1.1 + refl + n;
                            }
                            px[i * 4 + 2] = (byte)Math.Max(0, Math.Min(255, r));
                            px[i * 4 + 1] = (byte)Math.Max(0, Math.Min(255, g));
                            px[i * 4] = (byte)Math.Max(0, Math.Min(255, bl));
                        }
                    }
                    Save(a[2], px, w, h, false);
                    break;
                }
                case "stats":
                {
                    // stats <png> <real_m> [win=2] [N=96] -> "r g b coarse fine" (jako modern_batch.tex_stats)
                    var px = Load(a[1], out w, out h);
                    var ci = System.Globalization.CultureInfo.InvariantCulture;
                    double real = double.Parse(a[2], ci);
                    double win = a.Length > 3 ? double.Parse(a[3], ci) : 2.0;
                    int N = a.Length > 4 ? int.Parse(a[4]) : 96;
                    double rep = win / real;
                    var lum = new double[N * N];
                    double[] m = new double[3];
                    for (int y = 0; y < N; y++)
                        for (int x = 0; x < N; x++)
                        {
                            int sy = ((int)(y * rep * h / N)) % h, sx = ((int)(x * rep * w / N)) % w;
                            int i = (sy * w + sx) * 4;
                            double r = px[i + 2], g = px[i + 1], b = px[i];
                            m[0] += r; m[1] += g; m[2] += b;
                            lum[y * N + x] = (r + g + b) / 3.0;
                        }
                    for (int c = 0; c < 3; c++) m[c] /= N * N;
                    int B = 8;
                    var blocks = new System.Collections.Generic.List<double>();
                    double fineSum = 0;
                    for (int by = 0; by < N; by += B)
                        for (int bx = 0; bx < N; bx += B)
                        {
                            double s = 0;
                            for (int y = by; y < by + B; y++) for (int x = bx; x < bx + B; x++) s += lum[y * N + x];
                            double mb = s / (B * B), v = 0;
                            for (int y = by; y < by + B; y++) for (int x = bx; x < bx + B; x++) v += Math.Pow(lum[y * N + x] - mb, 2);
                            blocks.Add(mb);
                            fineSum += Math.Sqrt(v / (B * B));
                        }
                    double mbl = 0; foreach (var b in blocks) mbl += b; mbl /= blocks.Count;
                    double co = 0; foreach (var b in blocks) co += Math.Pow(b - mbl, 2);
                    co = Math.Sqrt(co / blocks.Count);
                    Console.WriteLine(string.Format(ci, "{0} {1} {2} {3} {4}", m[0], m[1], m[2], co, fineSum / blocks.Count));
                    break;
                }
                case "text":
                {
                    // text <in.png> <out.png> <labels.txt>; radek labels: x|y|velikost|barva(hex RRGGBB)|text
                    using (var src = new Bitmap(a[1]))
                    using (var bmp = new Bitmap(src.Width, src.Height, PixelFormat.Format24bppRgb))
                    {
                        using (var g = Graphics.FromImage(bmp))
                        {
                            g.DrawImage(src, 0, 0, src.Width, src.Height);
                            g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
                            foreach (var line in System.IO.File.ReadAllLines(a[3], System.Text.Encoding.UTF8))
                            {
                                var p = line.Split(new[] { '|' }, 5);
                                if (p.Length < 5) continue;
                                float x = float.Parse(p[0]), y = float.Parse(p[1]), sz = float.Parse(p[2]);
                                var col = ColorTranslator.FromHtml("#" + p[3]);
                                using (var f = new Font("Segoe UI", sz, FontStyle.Bold, GraphicsUnit.Pixel))
                                using (var sh = new SolidBrush(Color.FromArgb(200, 0, 0, 0)))
                                using (var br = new SolidBrush(col))
                                {
                                    g.DrawString(p[4], f, sh, x + 2, y + 2);
                                    g.DrawString(p[4], f, br, x, y);
                                }
                            }
                        }
                        bmp.Save(a[2], ImageFormat.Png);
                    }
                    break;
                }
                case "own":
                {
                    // own <in> <out> <w> <h> [grid=x1,x2/y1,y2] [liny=a,b] [blendx=N] [mean=r,g,b]
                    var px = Load(a[1], out w, out h);
                    px = Own(a, px, ref w, ref h);
                    Save(a[2], px, w, h, false);
                    break;
                }
                case "setalpha":
                {
                    // setalpha <in> <out> <0-255>  konstantni alfa (maska lesku v normale = prumer HL2)
                    var px = Load(a[1], out w, out h);
                    byte v = (byte)int.Parse(a[3]);
                    for (int i = 0; i < w * h; i++) px[i * 4 + 3] = v;
                    Save(a[2], px, w, h, true);
                    break;
                }
                case "vtf":
                {
                    // vtf <in.png> <out.vtf> <dxt1|dxt5> [normal|color] [maxw]
                    var px = Load(a[1], out w, out h);
                    bool dxt5 = a[3] == "dxt5", normal = a.Length > 4 && a[4] == "normal";
                    int maxw = a.Length > 5 ? int.Parse(a[5]) : 0;
                    if (maxw > 0) px = Vtf.Shrink(px, ref w, ref h, maxw, normal);
                    Vtf.Write(a[2], px, w, h, dxt5, normal);
                    break;
                }
                default:
                    Console.Error.WriteLine("neznamy prikaz " + a[0]);
                    return 2;
            }
            return 0;
        }
        catch (Exception e)
        {
            Console.Error.WriteLine(e.ToString());
            return 1;
        }
    }
}
