using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using UnityEngine;

namespace VestidoPuesto
{
    class Estampa { public int X, Y, W, H; public byte[] D; }     // color recto y alfa, recortado

    /// Todo lo de una pose dibujada que no depende del vestido. Datos propios; la cabeza, las manos y los objetos se leen del juego.
    class DatosPose
    {
        public class Brazo { public int Lado; public Vector2[] Eje; public float Lw, Le; public Estampa Piel; public Mascara Mano, Antebrazo; public Vector2 ManoDesde, ManoHacia; public float ManoEscala = 1f; }      // Antebrazo: el que la usuaria dibujo aparte (o null)
        public class Objeto { public Vector3 Color; public Mascara Dibujo, Fondo; }
        public byte[] Tablas; public Vector3 Tinta, Piel; public Mascara Relleno; public Estampa Cuerpo, Parche; public Brazo[] Brazos = new Brazo[2]; public Objeto[] Objetos; public float Baja;

        static Stream Abrir(string n) => Assembly.GetExecutingAssembly().GetManifestResourceStream("poses/" + n);
        public static bool Existe(string n) => Assembly.GetExecutingAssembly().GetManifestResourceInfo("poses/" + n) != null;
        public static DatosPose Leer(string nombre)
        {
            using var s = Abrir(nombre); using var ms = new MemoryStream(); using (var z = new GZipStream(s, CompressionMode.Decompress)) z.CopyTo(ms); ms.Position = 0;
            var r = new BinaryReader(ms); var d = new DatosPose();
            Vector3 V() => new Vector3(r.ReadSingle(), r.ReadSingle(), r.ReadSingle());
            Mascara M() { var m = new Mascara { X = r.ReadInt32(), Y = r.ReadInt32(), W = r.ReadInt32(), H = r.ReadInt32() }; m.D = r.ReadBytes(m.W * m.H); return m; }
            Estampa E() { var m = new Estampa { X = r.ReadInt32(), Y = r.ReadInt32(), W = r.ReadInt32(), H = r.ReadInt32() }; m.D = r.ReadBytes(m.W * m.H * 4); return m; }
            d.Tablas = r.ReadBytes(r.ReadInt32()); d.Tinta = V(); d.Piel = V(); d.Relleno = M(); d.Cuerpo = E(); d.Parche = E();
            for (int k = 0; k < 2; k++)
            {
                var b = new Brazo { Lado = r.ReadInt32(), Eje = new Vector2[r.ReadInt32()] };
                for (int i = 0; i < b.Eje.Length; i++) b.Eje[i] = new Vector2(r.ReadSingle(), r.ReadSingle());
                b.Lw = r.ReadSingle(); b.Le = r.ReadSingle(); b.Piel = E(); b.Mano = M(); d.Brazos[k] = b;
            }
            d.Objetos = new Objeto[r.ReadInt32()]; for (int i = 0; i < d.Objetos.Length; i++) d.Objetos[i] = new Objeto { Color = V(), Dibujo = M(), Fondo = M() }; if (ms.Position < ms.Length) d.Baja = r.ReadSingle(); for (int k = 0; k < 2 && ms.Position < ms.Length; k++) { var m = M(); if (m.W > 0) d.Brazos[k].Antebrazo = m; }
            for (int k = 0; k < 2 && ms.Position < ms.Length; k++) { var b = d.Brazos[k]; b.ManoDesde = new Vector2(r.ReadSingle(), r.ReadSingle()); b.ManoHacia = new Vector2(r.ReadSingle(), r.ReadSingle()); b.ManoEscala = r.ReadSingle(); }      // mano agrandada desde la muneca (igual que agranda en con_dibujo.py)      // cuanto mas abajo esta la axila que en la primera pose (Rose): de ahi salen las alturas de Montaje
            return d;
        }
    }

    /// Apila cuerpo dibujado, brazos y vestido ya puesto en la pose. No toca nada de Unity: corre fuera del hilo principal.
    class Montaje
    {
        const int N = Compositor.N; const float Luz = 1.12f;
        int X0, Y0, W, H, Ba;                // ventana de trabajo dentro de la ilustracion
        class Img { public float[] R, G, B, A; public Img(int n) { R = new float[n]; G = new float[n]; B = new float[n]; A = new float[n]; } }

        static float C01(float v) => v < 0f ? 0f : v > 1f ? 1f : v;
        void Filas(Action<int> f) => Parallel.For(0, H, f);

        static void Sobre(Img d, int i, float r, float g, float b, float a)
        {
            if (a <= 0f) return; float ab = d.A[i] * (1f - a), ao = a + ab; if (ao < 1e-4f) return; float k = 1f / ao, q = a * k, p = ab * k;
            d.R[i] = r * q + d.R[i] * p; d.G[i] = g * q + d.G[i] * p; d.B[i] = b * q + d.B[i] * p; d.A[i] = ao;
        }
        void Sobre(Img d, Img s, float[] a) => Filas(y => { for (int i = y * W, f = i + W; i < f; i++) if (a[i] > 0f) Sobre(d, i, s.R[i], s.G[i], s.B[i], a[i]); });
        void Sobre(Img d, Vector3 c, float[] a) => Filas(y => { for (int i = y * W, f = i + W; i < f; i++) if (a[i] > 0f) Sobre(d, i, c.x, c.y, c.z, a[i]); });

        // ---------- filtros
        float[] Gauss(float[] s, float sig)
        {
            if (sig >= 5f) return Rapido(s, sig);
            int r = Mathf.CeilToInt(3f * sig); var k = new float[r + 1]; float t = 0f; for (int i = 0; i <= r; i++) { k[i] = Mathf.Exp(-.5f * i * i / (sig * sig)); t += i == 0 ? k[i] : 2f * k[i]; } for (int i = 0; i <= r; i++) k[i] /= t;
            var m = new float[s.Length]; var o = new float[s.Length]; int w = W, h = H;
            Parallel.For(0, h, y =>
            {
                int b = y * w, a0 = -1, a1 = -1; for (int x = 0; x < w; x++) if (s[b + x] != 0f) { if (a0 < 0) a0 = x; a1 = x; }
                if (a0 < 0) return; a0 = Math.Max(0, a0 - r); a1 = Math.Min(w - 1, a1 + r);
                for (int x = a0; x <= a1; x++) { float v = s[b + x] * k[0]; for (int i = 1; i <= r; i++) { if (x >= i) v += s[b + x - i] * k[i]; if (x + i < w) v += s[b + x + i] * k[i]; } m[b + x] = v; }
            });
            Parallel.For(0, h, y =>
            {
                int b = y * w; for (int i = -r; i <= r; i++) { int q = y + i; if (q < 0) q = 0; else if (q >= h) q = h - 1; float f = k[Math.Abs(i)]; int c = q * w; for (int x = 0; x < w; x++) o[b + x] += m[c + x] * f; }
            });
            return o;
        }
        /// Lo mismo para desenfoques grandes: cuatro promedios seguidos dan casi la misma campana y tardan igual con cualquier radio.
        float[] Rapido(float[] s, float sig)
        {
            int w = W, h = H; const int P = 4; float ideal = Mathf.Sqrt(12f * sig * sig / P + 1f); int r0 = Math.Max(0, (int)((ideal - 1f) / 2f)), l0 = 2 * r0 + 1; int menos = Mathf.Clamp((int)Math.Round((12f * sig * sig - P * l0 * l0 - 4f * P * l0 - 3f * P) / (-4f * l0 - 4f)), 0, P);
            var a = new float[s.Length]; var rs = new int[P]; for (int p = 0; p < P; p++) rs[p] = p < menos ? r0 : r0 + 1;
            Parallel.For(0, h, y =>
            {
                int b = y * w, a0 = -1, a1 = -1; for (int x = 0; x < w; x++) if (s[b + x] != 0f) { if (a0 < 0) a0 = x; a1 = x; } if (a0 < 0) return;
                var u = new float[w]; var v = new float[w]; Array.Copy(s, b, u, 0, w);
                for (int p = 0; p < P; p++) { int r = rs[p]; float k = 1f / (2 * r + 1); double t = 0; for (int x = 0; x < r && x < w; x++) t += u[x]; for (int x = 0; x < w; x++) { if (x + r < w) t += u[x + r]; if (x - r - 1 >= 0) t -= u[x - r - 1]; v[x] = t < 1e-6 ? 0f : (float)t * k; } var z = u; u = v; v = z; }
                Array.Copy(u, 0, a, b, w);
            });
            var o = new float[s.Length]; const int F = 64;
            Parallel.For(0, (w + F - 1) / F, q =>      // por franjas verticales, para aprovechar la memoria cercana
            {
                int x0 = q * F, n = Math.Min(F, w - x0); var u = new float[n * h]; var v = new float[n * h]; for (int y = 0; y < h; y++) Array.Copy(a, y * w + x0, u, y * n, n); var t = new double[n];
                for (int p = 0; p < P; p++)
                {
                    int r = rs[p]; float k = 1f / (2 * r + 1); for (int x = 0; x < n; x++) t[x] = u[x] * (r + 1.0); for (int y = 0; y < r; y++) { int b = Math.Min(h - 1, y) * n; for (int x = 0; x < n; x++) t[x] += u[b + x]; }
                    for (int y = 0; y < h; y++) { int e = Math.Min(h - 1, y + r) * n, g = Math.Max(0, y - r - 1) * n, c = y * n; for (int x = 0; x < n; x++) { double d = t[x] + u[e + x] - u[g + x]; t[x] = d; v[c + x] = d < 1e-6 ? 0f : (float)d * k; } }
                    var z = u; u = v; v = z;
                }
                for (int y = 0; y < h; y++) Array.Copy(u, y * n, o, y * w + x0, n);
            });
            return o;
        }
        /// Distancia (en pixeles) de cada punto marcado al borde de la marca; o a la marca, si fuera=true.
        float[] Distancia(Func<int, bool> dentro)
        {
            var d = new float[W * H]; const float a = .955f, b = 1.3693f;
            for (int i = 0; i < d.Length; i++) d[i] = dentro(i) ? 1e6f : 0f;
            for (int y = 0; y < H; y++) for (int x = 0, i = y * W; x < W; x++, i++) { float v = d[i]; if (v == 0f) continue; if (x > 0) v = Math.Min(v, d[i - 1] + a); if (y > 0) { v = Math.Min(v, d[i - W] + a); if (x > 0) v = Math.Min(v, d[i - W - 1] + b); if (x < W - 1) v = Math.Min(v, d[i - W + 1] + b); } d[i] = v; }
            for (int y = H - 1; y >= 0; y--) for (int x = W - 1, i = y * W + x; x >= 0; x--, i--) { float v = d[i]; if (v == 0f) continue; if (x < W - 1) v = Math.Min(v, d[i + 1] + a); if (y < H - 1) { v = Math.Min(v, d[i + W] + a); if (x < W - 1) v = Math.Min(v, d[i + W + 1] + b); if (x > 0) v = Math.Min(v, d[i + W - 1] + b); } d[i] = v; }
            return d;
        }
        /// Linea de tinta de tres pixeles hacia afuera.
        float[] Borde(float[] a)
        {
            var h2 = new float[a.Length]; var h3 = new float[a.Length]; var o = new float[a.Length];
            Filas(y => { int b = y * W; for (int x = 0; x < W; x++) { float v = a[b + x]; for (int i = 1; i <= 2; i++) { if (x >= i) v = Math.Max(v, a[b + x - i]); if (x + i < W) v = Math.Max(v, a[b + x + i]); } h2[b + x] = v; if (x >= 3) v = Math.Max(v, a[b + x - 3]); if (x + 3 < W) v = Math.Max(v, a[b + x + 3]); h3[b + x] = v; } });
            Filas(y => { for (int x = 0, i = y * W; x < W; x++, i++) { float v = h3[i]; if (y > 0) v = Math.Max(v, h3[i - W]); if (y < H - 1) v = Math.Max(v, h3[i + W]); if (y > 1) v = Math.Max(v, h2[i - 2 * W]); if (y < H - 2) v = Math.Max(v, h2[i + 2 * W]); if (y > 2) v = Math.Max(v, a[i - 3 * W]); if (y < H - 3) v = Math.Max(v, a[i + 3 * W]); o[i] = v; } });
            o = Gauss(o, .8f); Filas(y => { for (int i = y * W, f = i + W; i < f; i++) o[i] = C01(o[i] - a[i]); }); return o;
        }
        /// Quita los quiebres rectos del modelo 3D en el contorno.
        Img Limpia(Img g, float s)
        {
            int n = W * H; var hay = new float[n]; var pr = new float[n]; var pg = new float[n]; var pb = new float[n]; var a = g.A;
            Filas(y => { for (int i = y * W, f = i + W; i < f; i++) { hay[i] = C01((a[i] - .06f) * 12f); pr[i] = g.R[i] * a[i]; pg[i] = g.G[i] * a[i]; pb[i] = g.B[i] * a[i]; } });
            float[] b = Gauss(hay, s), ga = Gauss(a, s); pr = Gauss(pr, s); pg = Gauss(pg, s); pb = Gauss(pb, s); var o = new Img(n);
            Filas(y =>
            {
                for (int i = y * W, f = i + W; i < f; i++)
                {
                    if (b[i] <= 0f) continue; float op = C01(ga[i] / Math.Max(b[i], 1e-3f)), na = C01((b[i] - .5f) * s * 1.3f + .5f), q = 1f / Math.Max(ga[i], 1e-4f), k = a[i], z = 1f - k;
                    o.R[i] = g.R[i] * k + pr[i] * q * z; o.G[i] = g.G[i] * k + pg[i] * q * z; o.B[i] = g.B[i] * k + pb[i] * q * z; o.A[i] = b[i] > .93f ? k : na * (op > .9f ? 1f : op);
                }
            });
            return o;
        }
        /// Empareja el borde de una capa solo donde manda el peso: los quiebres chicos desaparecen y queda una linea continua.
        void Alisa(Img g, float s, Func<int, float> peso, bool llena = false)
        {
            int n = W * H; var pr = new float[n]; var pg = new float[n]; var pb = new float[n]; var a = g.A;
            Filas(y => { for (int i = y * W, f = i + W; i < f; i++) { pr[i] = g.R[i] * a[i]; pg[i] = g.G[i] * a[i]; pb[i] = g.B[i] * a[i]; } });
            var ga = Gauss(a, s); pr = Gauss(pr, s); pg = Gauss(pg, s); pb = Gauss(pb, s);
            Filas(y =>
            {
                for (int i = y * W, f = i + W; i < f; i++)
                {
                    if (ga[i] <= .01f || ga[i] > .995f) continue; float w = peso(i); if (w <= 0f) continue; float na = a[i] + (C01((ga[i] - .5f) * s * 1.6f + .5f) - a[i]) * w; if (llena && na < a[i]) continue;
                    if (na > a[i]) { float k = a[i] / na, q = (1f - k) / ga[i]; g.R[i] = g.R[i] * k + pr[i] * q; g.G[i] = g.G[i] * k + pg[i] * q; g.B[i] = g.B[i] * k + pb[i] * q; } a[i] = na;
                }
            });
        }
        /// La linea del contorno toma el color oscuro de la propia tela.
        Img TintaTela(Img g, float[] a)
        {
            int n = W * H; var o = new Img(n); float[] P(float[] c) { var p = new float[n]; Filas(y => { for (int i = y * W, f = i + W; i < f; i++) p[i] = c[i] * a[i]; }); return Gauss(p, 7f); }
            var r = P(g.R); var v = P(g.G); var b = P(g.B); var q = Gauss(a, 7f);
            Filas(y => { for (int i = y * W, f = i + W; i < f; i++) { float k = .42f / Math.Max(q[i], 1e-3f); o.R[i] = C01(r[i] * k); o.G[i] = C01(v[i] * k); o.B[i] = C01(b[i] * k); } }); return o;
        }
        /// Sombreado pintado: borde mas oscuro y menos brillo de 3D.
        Img PintaTela(Img g, float[] a, float fuerza, float r)
        {
            var d = Distancia(i => a[i] > .5f); var o = new Img(W * H); var lut = new float[768]; for (int i = 0; i < 768; i++) lut[i] = Mathf.Exp(-.5f * i * i / (28f * 28f));
            var of = new List<(int x, int y, float w)>(); for (int y = -4; y <= 4; y += 2) for (int x = -4; x <= 4; x += 2) if (x * x + y * y <= 20 && (x != 0 || y != 0)) of.Add((x, y, Mathf.Exp(-.5f * (x * x + y * y) / 49f))); var ofs = of.ToArray();
            Filas(y =>
            {
                for (int x = 0, i = y * W; x < W; x++, i++)
                {
                    if (a[i] <= 0f) continue; float cr = g.R[i], cg = g.G[i], cb = g.B[i], sr = cr, sg = cg, sb = cb, t = 1f;
                    if (x >= 4 && y >= 4 && x < W - 4 && y < H - 4) foreach (var (dx, dy, w) in ofs) { int j = i + dy * W + dx; float e = Math.Abs(g.R[j] - cr) + Math.Abs(g.G[j] - cg) + Math.Abs(g.B[j] - cb); float q = w * lut[Math.Min(767, (int)(e * 255f))]; sr += g.R[j] * q; sg += g.G[j] * q; sb += g.B[j] * q; t += q; }
                    float s = d[i] > 4f * r ? 1f : 1f - fuerza * Mathf.Exp(-(d[i] / r) * (d[i] / r)), z = s / t, u = (1f - s) * 3f; o.R[i] = C01(sr * z); o.G[i] = C01(sg * z * (1f - u * .04f)); o.B[i] = C01(sb * z * (1f - u * .05f));
                }
            });
            return o;
        }
        void Sombra(Img o, Func<int, float> q, int dx, int dy, float s, float f, Func<int, int, int, float> en)
        {
            var p = new float[W * H]; Filas(y => { int v = y - dy; if (v < 0) return; for (int x = dx; x < W; x++) p[y * W + x] = q(v * W + x - dx); }); p = Gauss(p, s);
            Filas(y => { for (int x = 0, i = y * W; x < W; x++, i++) { if (p[i] <= 0f || o.A[i] <= 0f) continue; float w = p[i] * f * (en == null ? 1f : en(i, x + X0, y + Y0)); o.R[i] *= 1f - w * .85f; o.G[i] *= 1f - w; o.B[i] *= 1f - w * .95f; } });
        }
        float[] Plano(Mascara m) { var o = new float[W * H]; for (int j = 0; j < m.H; j++) for (int i = 0; i < m.W; i++) { int x = m.X + i - X0, y = m.Y + j - Y0; if (x >= 0 && y >= 0 && x < W && y < H) o[y * W + x] = m.D[j * m.W + i] / 255f; } return o; }
        Img Traer(Estampa m) { var o = new Img(W * H); for (int j = 0; j < m.H; j++) for (int i = 0; i < m.W; i++) { int x = m.X + i - X0, y = m.Y + j - Y0, q = (j * m.W + i) * 4; if (x < 0 || y < 0 || x >= W || y >= H || m.D[q + 3] == 0) continue; int k = y * W + x; o.R[k] = m.D[q] / 255f; o.G[k] = m.D[q + 1] / 255f; o.B[k] = m.D[q + 2] / 255f; o.A[k] = m.D[q + 3] / 255f; } return o; }

        Img DeFoto(FotoVestido f, bool frente)
        {
            var g = new Img(W * H); if (f == null || f.Vacia) return null; var P = f.Px;
            Filas(y => { int s = (N - 1 - y - Y0) * N + X0; for (int x = 0, i = y * W; x < W; x++, i++, s++) { var p = P[s]; if (p.a == 0) continue; float k = 1f / p.a; g.R[i] = Math.Min(1f, p.r * k); g.G[i] = Math.Min(1f, p.g * k); g.B[i] = Math.Min(1f, p.b * k); g.A[i] = p.a / 255f; } });
            g = Limpia(g, frente ? 3f : 2f); float l = frente ? Luz : .8f; var q = f.Luz; const int M = Pincel.M;
            Filas(y =>
            {
                for (int x = 0, i = y * W; x < W; x++, i++)
                {
                    if (g.A[i] <= 0f) continue; float s = 1f;
                    if (q != null) { float u = (x + X0) * .5f, v = (y + Y0) * .5f; int a = Math.Min((int)u, M - 2), b = Math.Min((int)v, M - 2); u -= a; v -= b; int j = b * M + a; s = (q[j] * (1f - u) + q[j + 1] * u) * (1f - v) + (q[j + M] * (1f - u) + q[j + M + 1] * u) * v; }
                    float o = s < 1f ? 1f - s : 0f; g.R[i] = C01(g.R[i] * l * (s + o * .16f)); g.G[i] = C01(g.G[i] * l * s); g.B[i] = C01(g.B[i] * l * (s + o * .07f));      // sombra tibia, no gris
                }
            });
            return g;
        }

        /// Distancia a lo largo (T) y a lo ancho (V, hacia afuera +) de cada pixel respecto del eje del brazo.
        /// Lugar de cada pixel a lo largo del brazo (T) y de lado (V). Si el codo se cierra mucho, el antebrazo pasa por delante del brazo:
        /// T,V dan prioridad al antebrazo; Tu,Vu miden solo contra el brazo, que es lo que tapa la manga.
        void Eje(DatosPose.Brazo b, out float[] T, out float[] V, out float[] Tu, out float[] Vu, out float[] Fr)
        {
            var t = new float[W * H]; var v = new float[W * H]; float an = R.Antebrazo, sc = b.Le + 15f + 200f; bool doble = an > 0f; var tu = doble ? new float[W * H] : t; var vu = doble ? new float[W * H] : v; var fr = doble ? new float[W * H] : null; var ma = doble && b.Antebrazo != null ? Plano(b.Antebrazo) : null; var pa = ma != null ? Plano(Alfa(b.Piel)) : null; var e = b.Eje; int n = e.Length - 1; var d = new Vector2[n]; var l = new float[n]; var ac = new float[n]; float s = 0f;
            for (int i = 0; i < n; i++) { d[i] = e[i + 1] - e[i]; l[i] = d[i].magnitude; d[i] /= l[i]; ac[i] = s; s += l[i]; }
            Filas(y => { for (int x = 0, k = y * W; x < W; x++, k++) { float best = 1e12f, bt = 0f, bv = 0f, bu = 1e12f, ut = 0f, uv = 0f, bf = 1e12f, ft = 0f, fv = 0f; for (int i = 0; i < n; i++) { float px = x + X0 - e[i].x, py = y + Y0 - e[i].y, q = px * d[i].x + py * d[i].y, c = q < 0f ? 0f : q > l[i] ? l[i] : q, ex = px - c * d[i].x, ey = py - c * d[i].y, D = ex * ex + ey * ey; if (D < best) { best = D; bt = ac[i] + c; bv = px * d[i].y - py * d[i].x; }
                        if (doble) { if (ac[i] < sc && D < bu) { bu = D; ut = ac[i] + c; uv = px * d[i].y - py * d[i].x; } if (ac[i] + l[i] > sc && D < bf) { bf = D; ft = ac[i] + c; fv = px * d[i].y - py * d[i].x; } } }
                    if (!doble) { t[k] = bt - 200f; v[k] = (float)Math.Sqrt(best) * Math.Sign(bv) * b.Lado; continue; }
                    tu[k] = ut - 200f; vu[k] = (float)Math.Sqrt(bu) * Math.Sign(uv) * b.Lado; bool fo = pa != null && pa[k] > .3f ? ma[k] > .5f : bf <= an * an || bf <= bu; if (fo) fr[k] = 1f; t[k] = fo ? ft - 200f : tu[k]; v[k] = fo ? (float)Math.Sqrt(bf) * Math.Sign(fv) * b.Lado : vu[k]; } });
            T = t; V = v; Tu = tu; Vu = vu; Fr = fr;
        }
        /// El dibujo original con la mano crecida desde la muneca, solo donde va la mano.
        Img Agranda(DatosPose.Brazo b, float[] mano, Img Y)
        {
            var o = new Img(W * H); float s = b.ManoEscala; var P = b.ManoDesde; var d = b.ManoHacia;
            Filas(y => { for (int x = 0, i = y * W; x < W; x++, i++) { if (mano[i] <= 0f) continue; float X = x + X0 - P.x, Yy = y + Y0 - P.y, t = X * d.x + Yy * d.y, w = Mathf.Clamp01((t + 20f) / 50f) * Mathf.Clamp01((260f - Mathf.Sqrt(X * X + Yy * Yy)) / 80f); w = w * w * (3f - 2f * w); float k = 1f + (s - 1f) * w, sx = P.x + X / k - X0, sy = P.y + Yy / k - Y0;
                int x0 = Mathf.Clamp((int)Math.Floor(sx), 0, W - 2), y0 = Mathf.Clamp((int)Math.Floor(sy), 0, H - 2); float fx = Mathf.Clamp01(sx - x0), fy = Mathf.Clamp01(sy - y0); int j = y0 * W + x0;
                float L(float[] c) => (c[j] * (1f - fx) + c[j + 1] * fx) * (1f - fy) + (c[j + W] * (1f - fx) + c[j + W + 1] * fx) * fy;
                o.R[i] = L(Y.R); o.G[i] = L(Y.G); o.B[i] = L(Y.B); o.A[i] = L(Y.A); } });
            return o;
        }
        /// Hasta donde baja la manga en cada franja del brazo.
        float[] Basta(float[] T, float[] V, float[] G)
        {
            var h = new float[81]; for (int i = 0; i < 81; i++) h[i] = -99f; for (int i = 0; i < G.Length; i++) if (G[i] > .3f) { int k = Mathf.Clamp((int)Math.Round(V[i] / 3f) + 40, 0, 80); if (T[i] > h[k]) h[k] = T[i]; }
            var u = new float[81]; bool hay = false; for (int i = 0; i < 81; i++) { float m = -99f; for (int d = 0; d < 81; d++) { if (i - d >= 0 && h[i - d] > -60f) { m = h[i - d]; hay = true; break; } if (i + d < 81 && h[i + d] > -60f) { m = h[i + d]; hay = true; break; } } u[i] = m; }
            if (!hay) return null; var o = new float[81]; for (int i = 0; i < 81; i++) { float s = 0f, t = 0f; for (int d = -4; d <= 4; d++) { float w = Mathf.Exp(-.5f * d * d / 1.44f); s += u[Mathf.Clamp(i + d, 0, 80)] * w; t += w; } o[i] = s / t; } return o;
        }
        /// Donde empieza la manga. Si es de hombros caidos, el brazo se ve por encima de ella.
        static float Arriba(float[] T, float[] G)
        {
            var h = new int[60]; int t = 0; for (int i = 0; i < G.Length; i++) if (G[i] > .5f) { h[Mathf.Clamp((int)((T[i] + 200f) / 10f), 0, 59)]++; t++; }
            int s = 0, k = 0; while (k < 59 && (s += h[k]) < t * .01f) k++; float a = k * 10f - 200f; return a < 15f ? -999f : a + 8f;
        }
        /// Pliegue que queda dentro de la axila: se rellena con la misma tela.
        void Remienda(Img g, float[] tapa, float[] torso, float[] T, float[] V)
        {
            int x0 = W, x1 = 0, y0 = H, y1 = 0; var G = g.A;
            for (int y = 0; y < H; y++) for (int x = 0, i = y * W; x < W; x++, i++) if (G[i] > .5f && T[i] < 235f) { x0 = Math.Min(x0, x); x1 = Math.Max(x1, x); y0 = Math.Min(y0, y); y1 = Math.Max(y1, y); }
            if (x1 <= x0) return; x0 = Math.Max(0, x0 - 70); y0 = Math.Max(0, y0 - 70); x1 = Math.Min(W - 1, x1 + 70); y1 = Math.Min(H - 1, y1 + 70);
            var c = new Montaje { W = x1 - x0 + 1, H = y1 - y0 + 1 }; int w = c.W, n = c.W * c.H; int J(int i) => (i / w + y0) * W + i % w + x0;
            var fu = c.Distancia(i => G[J(i)] <= .5f); var ce = c.Distancia(i => fu[i] <= 30f);          // cerrar = engordar y adelgazar 30 px
            var ag = new bool[n]; for (int i = 0; i < n; i++) { int j = J(i); ag[i] = ce[i] > 30f && G[j] < .95f && T[j] < 215f && V[j] < 18f && V[j] > -95f && Math.Max(Math.Max(tapa == null ? 0f : tapa[j], torso == null ? 0f : torso[j]), G[j]) > .5f; }
            var er = new bool[n]; for (int i = w + 1; i < n - w - 1; i++) er[i] = ag[i] && ag[i - 1] && ag[i + 1] && ag[i - w] && ag[i + w];
            var op = new bool[n]; for (int i = w + 1; i < n - w - 1; i++) op[i] = er[i] || er[i - 1] || er[i + 1] || er[i - w] || er[i + w];
            var vis = new bool[n]; var fin = new bool[n]; bool hay = false; var pila = new Stack<int>(); var lista = new List<int>();
            for (int i0 = 0; i0 < n; i0++)
            {
                if (!op[i0] || vis[i0]) continue; lista.Clear(); pila.Push(i0); vis[i0] = true;
                while (pila.Count > 0) { int i = pila.Pop(); lista.Add(i); for (int dy = -1; dy <= 1; dy++) for (int dx = -1; dx <= 1; dx++) { int k = i + dy * w + dx; if (k >= 0 && k < n && op[k] && !vis[k]) { vis[k] = true; pila.Push(k); } } }
                if (lista.Count > 12 && lista.Count < 6000) { hay = true; foreach (var i in lista) fin[i] = true; }
            }
            if (!hay) return;
            var da = c.Distancia(i => !fin[i]); var an = new float[n]; for (int i = 0; i < n; i++) an[i] = da[i] <= 6f ? 1f : 0f;
            // relleno: se propaga el color de la tela vecina
            var s = new Img(n); for (int i = 0; i < n; i++) if (an[i] == 0f && G[J(i)] >= .5f) { int j = J(i); s.A[i] = 1f; s.R[i] = g.R[j]; s.G[i] = g.G[j]; s.B[i] = g.B[j]; }
            var rr = new float[n]; var rg = new float[n]; var rb = new float[n]; var ra = new float[n];
            foreach (float sig in new[] { 2.5f, 7f, 16f }) { var a = c.Gauss(s.A, sig); var r = c.Gauss(s.R, sig); var v = c.Gauss(s.G, sig); var b = c.Gauss(s.B, sig); for (int i = 0; i < n; i++) if (an[i] > 0f || da[i] < 14f) { float k = (1f - ra[i]) * C01(a[i] * 6f); if (k <= 0f || a[i] < 1e-4f) continue; rr[i] += r[i] / a[i] * k; rg[i] += v[i] / a[i] * k; rb[i] += b[i] / a[i] * k; ra[i] += k; } }
            var bl = c.Gauss(an, 2f); var ju = c.Distancia(i => !(fin[i] || G[J(i)] > .5f)); var jc = c.Distancia(i => ju[i] <= 2f); var so = new float[n]; for (int i = 0; i < n; i++) so[i] = jc[i] > 2f ? 1f : 0f; so = c.Gauss(so, .8f);
            for (int i = 0; i < n; i++) { int j = J(i); if (bl[i] > 0f && ra[i] > .01f) { float k = bl[i], q = 1f / ra[i]; g.R[j] = g.R[j] * (1f - k) + rr[i] * q * k; g.G[j] = g.G[j] * (1f - k) + rg[i] * q * k; g.B[j] = g.B[j] * (1f - k) + rb[i] * q * k; } if (da[i] <= 2.5f) G[j] = Math.Max(G[j], so[i]); }
        }

        /// Puntitas del reves del vestido que asoman pegadas a los hombros: en el dibujo quedarian flotando.
        void Esquinas(float[] b, float[] f, DatosPose P)
        {
            var cu = Plano(Alfa(P.Cuerpo)); var br = P.Brazos.Select(x => Plano(Alfa(x.Piel))).ToArray(); int n = W * H, yf = Math.Min(H, 1200 + Ba - Y0); if (yf <= 0) return; bool Solido(int i) => f[i] > .5f || cu[i] > .5f || br[0][i] > .5f || br[1][i] > .5f;
            int c0 = W, c1 = 0, t = Math.Max(0, P.Cuerpo.Y + 10 - Y0); for (int x = 0; x < W; x++) if (cu[t * W + x] > .5f) { c0 = Math.Min(c0, x); c1 = Math.Max(c1, x); }
            var d = Distancia(i => !Solido(i)); var gordo = Distancia(i => b[i] <= .02f || d[i] < 10f); for (int i = 0; i < yf * W; i++) if (d[i] > 0f && gordo[i] > 12f) b[i] = 0f;      // hilos finos
            var vis = new bool[n]; var pila = new Stack<int>(); var l = new List<int>();
            for (int s = 0; s < yf * W; s++)
            {
                if (vis[s] || b[s] <= .02f || d[s] <= 0f) continue; l.Clear(); pila.Push(s); vis[s] = true; float mx = 0f; int xa = W, xb = 0;
                while (pila.Count > 0) { int i = pila.Pop(), x = i % W, y = i / W; l.Add(i); mx = Math.Max(mx, d[i]); xa = Math.Min(xa, x); xb = Math.Max(xb, x); for (int q = 0; q < 4; q++) { int k = q == 0 ? i - 1 : q == 1 ? i + 1 : q == 2 ? i - W : i + W; if (q == 0 && x == 0 || q == 1 && x == W - 1 || k < 0 || k >= n || vis[k] || b[k] <= .02f || d[k] <= 0f) continue; vis[k] = true; pila.Push(k); } }
                if (mx < 45f && (xb < c0 - 25 || xa > c1 + 25)) foreach (var i in l) b[i] = 0f;
            }
        }
        /// La manga de atras no se ve por dentro del escote: queda solo el pedazo que esta del lado de afuera del vestido.
        void Escote(float[] df, float[] av, float[] wa)
        {
            int n = W * H; var vis = new bool[n]; var pila = new Stack<int>(); var l = new List<(List<int> p, int x)>(); bool Q(int i) => df[i] > .05f && av[i] < .5f;
            for (int s = 0; s < n; s++)
            {
                if (vis[s] || !Q(s)) continue; var p = new List<int>(); pila.Push(s); vis[s] = true; int mx = 0;
                while (pila.Count > 0) { int i = pila.Pop(), x = i % W; p.Add(i); mx = Math.Max(mx, x); for (int q = 0; q < 4; q++) { int k = q == 0 ? i - 1 : q == 1 ? i + 1 : q == 2 ? i - W : i + W; if (q == 0 && x == 0 || q == 1 && x == W - 1 || k < 0 || k >= n || vis[k] || !Q(k)) continue; vis[k] = true; pila.Push(k); } }
                l.Add((p, mx));
            }
            if (l.Count < 2) return; var may = l.OrderByDescending(q => q.p.Count).First(); foreach (var (p, x) in l) if (p != may.p && p.Count < may.p.Count * .6f && p.Average(i => i % W) < may.p.Average(i => i % W)) foreach (var i in p) { df[i] = 0f; if (i / W + Y0 < 1215 + Ba) wa[i] = 0f; }
        }
        /// Restos minimos de piel o de linea del cuerpo entre el vestido y la manga de atras.
        void Astillas(Img o, Img cu, float[] av, float[] df, Img wd)
        {
            int n = W * H, yf = Math.Min(H, 1215 + Ba - Y0); var vis = new bool[n]; var pila = new Stack<int>(); var l = new List<int>(); bool Q(int i) => cu.A[i] > .3f && av[i] < .6f && df[i] < .6f;
            for (int s = 0; s < yf * W; s++)
            {
                if (vis[s] || !Q(s)) continue; l.Clear(); pila.Push(s); vis[s] = true; bool manga = false;
                while (pila.Count > 0) { int i = pila.Pop(); l.Add(i); for (int q = 0; q < 4; q++) { int k = q == 0 ? i - 1 : q == 1 ? i + 1 : q == 2 ? i - W : i + W; if (k < 0 || k >= n) continue; if (df[k] >= .3f) manga = true; if (vis[k] || !Q(k)) continue; vis[k] = true; pila.Push(k); } }
                if (manga && l.Count < 900) foreach (var i in l) { o.R[i] = wd.R[i]; o.G[i] = wd.G[i]; o.B[i] = wd.B[i]; o.A[i] = wd.A[i]; }
            }
        }
        /// Linea interior, del color que le dio el dibujo.
        bool Marron(Img c, int i) => R.LineasMarrones && c.R[i] < .74f && c.G[i] < .5f;
        static Mascara Alfa(Estampa e) { var m = new Mascara { X = e.X, Y = e.Y, W = e.W, H = e.H, D = new byte[e.W * e.H] }; for (int i = 0; i < m.D.Length; i++) m.D[i] = e.D[i * 4 + 3]; return m; }

        /// El cuerpo vestido, sin la cabeza: no depende de la cara. 'arte' es la ilustracion original de la pose (filas de abajo hacia arriba).
        public static Color32[] Cuerpo(DatosPose P, Reglas R, Dictionary<string, FotoVestido> fotos, Color32[] arte) => new Montaje { R = R }.Hacer(P, fotos, arte);
        Reglas R;

        Color32[] Hacer(DatosPose P, Dictionary<string, FotoVestido> fotos, Color32[] arte)
        {
            Ba = R.Baja;
            // ventana: lo que ocupan el cuerpo y el vestido
            int x0 = P.Cuerpo.X, x1 = x0 + P.Cuerpo.W, y0 = P.Cuerpo.Y; foreach (var b in P.Brazos) { x0 = Math.Min(x0, b.Piel.X); x1 = Math.Max(x1, b.Piel.X + b.Piel.W); y0 = Math.Min(y0, b.Piel.Y); }
            foreach (var o in P.Objetos) { x0 = Math.Min(x0, o.Dibujo.X); x1 = Math.Max(x1, o.Dibujo.X + o.Dibujo.W); }
            var cerrojo = new object();
            foreach (var f in fotos.Values) if (f != null && !f.Vacia) Parallel.For(0, N, y => { int a = -1, b = -1, s = (N - 1 - y) * N; for (int x = 0; x < N; x++) if (f.Px[s + x].a > 8) { if (a < 0) a = x; b = x; } if (a >= 0) lock (cerrojo) { x0 = Math.Min(x0, a); x1 = Math.Max(x1, b); y0 = Math.Min(y0, y); } });
            X0 = Math.Max(0, x0 - 40); int xf = Math.Min(N, x1 + 40); Y0 = Math.Max(0, y0 - 40); W = xf - X0; H = N - Y0; int n = W * H;
            var F = new Dictionary<string, Img>(); var fs = new Img[Pose.Nombres.Length]; Parallel.For(0, fs.Length, k => { fotos.TryGetValue(Pose.Nombres[k], out var f); fs[k] = DeFoto(f, !Pose.Nombres[k].EndsWith("_b")); }); for (int k = 0; k < fs.Length; k++) F[Pose.Nombres[k]] = fs[k];
            Img yo = new Img(n); Filas(y => { int s = (N - 1 - y - Y0) * N + X0; for (int x = 0, i = y * W; x < W; x++, i++, s++) { var p = arte[s]; yo.R[i] = p.r / 255f; yo.G[i] = p.g / 255f; yo.B[i] = p.b / 255f; yo.A[i] = C01((p.a / 255f - .12f) / .88f); } });
            var cero = new float[n]; var som = new Vector3(0xc0, 0x86, 0x77) / 255f; var lienzo = new Img(n); var tf = F["torso_f"]; var av = tf?.A ?? cero;

            (Img w, float[] T, float[] V, float[] e) HacerBrazo(DatosPose.Brazo b)
            {
                var k = b.Lado < 0 ? "izq" : "der"; Img gf = F[k + "_f"], gb = F[k + "_b"], ga = F[k + "_a"]; Eje(b, out var T, out var V, out var Tu, out var Vu, out var Fr); var piel = Traer(b.Piel); var mano = Plano(b.Mano); var u = piel.A; var w = new Img(n); var e = u; float[] hb = null;
                if (gf != null && gb != null && Arriba(Tu, gf.A) < 0f)      // lejos de la boca, un hueco entre pliegues se cierra con la tela de atras
                { var ho = Basta(Tu, Vu, gf.A); if (ho != null) Filas(y => { for (int i = y * W, f = i + W; i < f; i++) { float q = gb.A[i] * (1f - gf.A[i]) * Math.Max(C01((85f - Tu[i]) / 25f), C01((ho[Mathf.Clamp((int)Math.Round(Vu[i] / 3f) + 40, 0, 80)] - 22f - Tu[i]) / 8f)); if (q <= 0f) continue; float t = gf.A[i] + q, z = gf.A[i] / t, o = 1f - z; gf.R[i] = gf.R[i] * z + C01(gb.R[i] * 1.4f) * o; gf.G[i] = gf.G[i] * z + C01(gb.G[i] * 1.4f) * o; gf.B[i] = gf.B[i] * z + C01(gb.B[i] * 1.4f) * o; gf.A[i] = t; } }); }
                if (gf != null) { Remienda(gf, gb?.A, tf?.A, Tu, Vu); hb = Basta(Tu, Vu, gf.A); if (hb != null && Arriba(Tu, gf.A) < 0f)
                {
                    var G = gf.A; var d1 = Distancia(i => G[i] > .5f); var d2 = Distancia(i => d1[i] <= 8f); Filas(y => { for (int i = y * W, f = i + W; i < f; i++) if (d2[i] > 9f && Vu[i] < 0f && Tu[i] < 250f) G[i] = 0f; }); hb = Basta(Tu, Vu, G) ?? hb;      // colgajos finos bajo la axila
                    Alisa(gf, 26f, i => C01((-Vu[i] - 20f) / 30f) * C01((Tu[i] - 40f) / 40f) * C01((260f - Tu[i]) / 60f) * C01((hb[Mathf.Clamp((int)Math.Round(Vu[i] / 3f) + 40, 0, 80)] - 30f - Tu[i]) / 25f), true);
                } if (hb != null && Arriba(Tu, gf.A) < 0f) Alisa(gf, 11f, i => C01((hb[Mathf.Clamp((int)Math.Round(Vu[i] / 3f) + 40, 0, 80)] - 30f - Tu[i]) / 25f) * C01((20f - Vu[i]) / 20f) * C01((Tu[i] - 25f) / 40f)); }
                if (hb != null)
                {
                    var tap = new float[n]; float alto = Arriba(Tu, gf.A); Filas(y => { for (int i = y * W, f = i + W; i < f; i++) tap[i] = Math.Max(gf.A[i], gb == null ? 0f : gb.A[i]); }); e = new float[n];
                    Filas(y =>
                    {
                        for (int x = 0, i = y * W; x < W; x++, i++)
                        {
                            if (u[i] <= 0f) continue; float q = C01((hb[Mathf.Clamp((int)Math.Round(V[i] / 3f) + 40, 0, 80)] - 4f - T[i]) / 4f); q *= C01((T[i] - alto) / 10f);
                            if (q > 0f) { bool dentro = x >= 2 && y >= 2 && x < W - 2 && y < H - 2; for (int dy = -2; dy <= 2 && dentro; dy++) for (int dx = -2; dx <= 2; dx++) if (tap[i + dy * W + dx] <= .08f) { dentro = false; break; } if (dentro) q = 0f; }
                            e[i] = u[i] * (1f - q);
                        }
                    });
                    if (gb != null) { Sobre(w, TintaTela(gb, gb.A), Borde(gb.A)); Sobre(w, gb, gb.A); }
                }
                var ym = b.ManoEscala != 1f ? Agranda(b, mano, yo) : yo;      // la mano del dibujo original, agrandada como la del dibujo de la usuaria
                void Piel(float[] a) => Filas(y => { for (int i = y * W, f = i + W; i < f; i++) if (a[i] > 0f) { float h = mano[i], z = 1f - h; Sobre(w, i, piel.R[i] * z + ym.R[i] * h, piel.G[i] * z + ym.G[i] * h, piel.B[i] * z + ym.B[i] * h, a[i]); } });
                // codo muy cerrado: primero el brazo, encima su manga y encima el antebrazo con la tela que lo cubre
                float[] ef = null;
                if (Fr != null)
                {
                    var eu = new float[n]; ef = new float[n]; var ha = ga == null ? null : Basta(T, V, ga.A); var ee = e; bool larga = ha != null && ha.Where(z => z > -60f).OrderBy(z => z).ElementAt(ha.Count(z => z > -60f) / 2) > b.Le + 100f;      // manga larga: tapa el antebrazo bien pasado el codo
                    Filas(y =>
                    {
                        for (int x = 0, i = y * W; x < W; x++, i++)
                        {
                            if (ee[i] <= 0f) continue; if (Fr[i] <= 0f) { eu[i] = ha != null && Tu[i] > b.Le - 40f ? 0f : ee[i]; continue; }      // con manga larga, la punta del codo no se asoma entre las dos telas
                            if (larga && T[i] < b.Le + 60f) continue;      // la punta del codo, que en el dibujo es del antebrazo, va bajo la manga
                            float q = ha == null ? 0f : C01((ha[Mathf.Clamp((int)Math.Round(V[i] / 3f) + 40, 0, 80)] - 4f - T[i]) / 4f);      // la piel no se asoma por el borde de la manga
                            if (q > 0f) { bool dentro = x >= 2 && y >= 2 && x < W - 2 && y < H - 2; for (int dy = -2; dy <= 2 && dentro; dy++) for (int dx = -2; dx <= 2; dx++) if (ga.A[i + dy * W + dx] <= .08f) { dentro = false; break; } if (dentro) q = 0f; }
                            ef[i] = ee[i] * (1f - q);
                        }
                    });
                    e = eu; for (int i = 0; i < n; i++) if (ef[i] > e[i]) e[i] = ef[i];
                    Piel(eu);
                }
                else Piel(e);
                if (hb != null)
                {
                    var G = gf.A; var s = new float[n]; Filas(y => { if (y < 16) return; Array.Copy(G, (y - 16) * W, s, y * W, W); }); s = Gauss(s, 9f); Filas(y => { for (int i = y * W, f = i + W; i < f; i++) s[i] *= (1f - G[i]) * e[i] * .75f; }); Sobre(w, som, s);
                    Sobre(w, TintaTela(gf, G), Borde(G)); Sobre(w, PintaTela(gf, G, .16f, 30f), G);
                }
                if (ef != null) { Piel(ef); if (ga != null) { Sobre(w, TintaTela(ga, ga.A), Borde(ga.A)); Sobre(w, PintaTela(ga, ga.A, .16f, 30f), ga.A); } }
                return (w, T, V, e);
            }

            // --- brazo de atras, cuerpo y vestido
            // el reves y el torso tampoco dependen de los brazos: se adelantan
            var tb = F["torso_b"]; var reves = Task.Run(() => { if (tb == null) return (null, null); Esquinas(tb.A, av, P); var bo = Borde(tb.A); Filas(y => { if (y + Y0 >= 1000 + Ba) Array.Clear(bo, y * W, W); }); return (TintaTela(tb, tb.A), bo); });
            var delante = Task.Run(() => tf == null ? (null, null, null) : (TintaTela(tf, av), Borde(av), PintaTela(tf, av, .16f, 40f)));
            var A = P.Brazos.First(b => b.Lado < 0); var cerca = Task.Run(() => HacerBrazo(A));      // los dos brazos no dependen uno del otro
            var B = P.Brazos.First(b => b.Lado > 0); var (wd, T1, V1, _) = HacerBrazo(B); var df = F["der_f"]?.A ?? cero; bool conManga = F["der_f"] != null; if (conManga && tf != null) Escote(df, av, wd.A);
            if (tb != null) { var (ti, bo) = reves.Result; Sobre(lienzo, ti, bo); Filas(y => { if (y + Y0 < 1300 + Ba) for (int i = y * W, f = i + W; i < f; i++) Sobre(lienzo, i, tb.R[i], tb.G[i], tb.B[i], tb.A[i]); }); }
            if (!conManga) Sobre(lienzo, P.Piel, Plano(P.Relleno));
            Sobre(lienzo, wd, wd.A); var dg = Gauss(df, 6f); var cu = Traer(P.Cuerpo); var pa = Traer(P.Parche);
            Filas(y => { bool alto = y + Y0 < 1215 + Ba; for (int i = y * W, f = i + W; i < f; i++) { Sobre(lienzo, i, cu.R[i], cu.G[i], cu.B[i], cu.A[i] * (alto ? 1f - Math.Max(C01(df[i] * 8f), conManga && (Math.Max(cu.R[i], cu.G[i]) < .45f || Marron(cu, i)) ? C01((dg[i] - .12f) * 8f) : 0f) : 1f)); if (pa.A[i] > 0f && df[i] < .05f) { lienzo.R[i] = pa.R[i]; lienzo.G[i] = pa.G[i]; lienzo.B[i] = pa.B[i]; } } });
            if (conManga) Astillas(lienzo, cu, av, df, wd);
            if (tf != null)
            {
                Sombra(lienzo, i => av[i], 0, 9, 7f, .26f, (i, x, y) => cu.A[i] * (1f - av[i]));
                if (R.Escote > 0f) Sombra(lienzo, i => av[i], 0, 0, 3f, R.Escote, (i, x, y) => cu.A[i] * (1f - av[i]) * (y < 1290 + Ba ? 1f : 0f)); var (ti, bo, pi) = delante.Result; Filas(y => { if (y + Y0 < 1230 + Ba) for (int i = y * W, f = i + W; i < f; i++) bo[i] *= C01(1f - df[i] * 1.5f); });      // (si R.Escote) sombra de contacto: el borde del vestido apoyado en la piel
                Sobre(lienzo, ti, bo); Sobre(lienzo, pi, av);
            }
            
            foreach (var ob in P.Objetos)
            {
                var a = Plano(ob.Dibujo); var f = Plano(ob.Fondo); var q = new float[n]; Filas(y => { for (int i = y * W, z = i + W; i < z; i++) { a[i] *= yo.A[i]; q[i] = Math.Max(a[i], f[i]); } });
                Sombra(lienzo, i => q[i], 8, 16, 12f, .35f, null); Sobre(lienzo, new Vector3(0x1d, 0x22, 0x33) / 255f, Borde(q)); Sobre(lienzo, ob.Color, f); Sobre(lienzo, yo, a);
            }
            
            var c1 = new float[n]; Filas(y => { for (int i = y * W, f = i + W; i < f; i++) c1[i] = wd.A[i] <= 0f ? 0f : wd.A[i] * C01((T1[i] - R.LejanoDelanteDesde(B.Le) - .6f * Math.Max(-V1[i], 0f) - 1.8f * Math.Max(-V1[i] - 48f, 0f)) / 3f); });
            Sombra(lienzo, i => c1[i], 4, 20, 11f, .28f, (i, x, y) => C01((T1[i] - B.Le - 8f) / 30f)); Sobre(lienzo, wd, c1);
            // --- brazo de adelante, entero sobre el torso
            var (wi, T2, V2, e2) = cerca.Result; var gi = F["izq_f"]?.A ?? cero; if (F["izq_f"] != null && tf != null) Astillas(lienzo, cu, av, gi, wd);      // restos de tinta del cuerpo entre el hombro del vestido y la manga
            Sombra(lienzo, i => wi.A[i], 7, 12, 9f, .30f, (i, x, y) => C01((y - 1060 - Ba) / 120f) * (1f - wi.A[i])); var bi = Borde(e2);
            Filas(y => { float k = C01((y + Y0 - 1130 - Ba) / 60f); for (int i = y * W, f = i + W; i < f; i++) bi[i] *= V2[i] < 0f ? k * (1f - C01(gi[i] * 4f)) : 0f; }); if (R.LineaBrazo) Sobre(lienzo, P.Tinta, bi); Sobre(lienzo, wi, wi.A);
            var ts = F["torso_s"]; if (ts != null) { var bs = Borde(ts.A); Filas(y => { for (int i = y * W, f = i + W; i < f; i++) bs[i] *= 1f - av[i]; }); Sobre(lienzo, TintaTela(ts, ts.A), bs); Sobre(lienzo, PintaTela(ts, ts.A, 0f, 24f), ts.A); }

            var r = new Color32[N * N]; byte By(float v) => (byte)(C01(v) * 255f + .5f);
            Filas(y => { int d = (y + Y0) * N + X0; for (int x = 0, i = y * W; x < W; x++, i++, d++) { float a = lienzo.A[i]; if (a > 0f) r[d] = new Color32(By(lienzo.R[i] * a), By(lienzo.G[i] * a), By(lienzo.B[i] * a), By(a)); } }); return r;
        }
    }
}
