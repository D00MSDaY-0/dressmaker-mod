using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Reflection;
using System.Text;
using System.Threading.Tasks;
using UnityEngine;

namespace VestidoPuesto
{
    /// Silueta recortada a su rectangulo. Coordenadas con y hacia abajo, en una ilustracion de 2048x2048.
    class Mascara
    {
        public int X, Y, W, H; public byte[] D;
        public int En(int x, int y) { x -= X; y -= Y; return x < 0 || y < 0 || x >= W || y >= H ? 0 : D[y * W + x]; }
    }

    class Capa { public string Destino, Fuente; public Mascara M; }
    class Cara { public string Alias; public float SombraY; public List<Capa> Capas = new List<Capa>(); }

    /// Medidas y siluetas de una clienta. Son datos propios del mod: el dibujo se lee del juego instalado.
    class Clienta
    {
        public float K, Cx, Cy; public Vector3 Piel, Sombra, Tinta;
        public Mascara[] Brazo = new Mascara[2], Borde = new Mascara[2], Sombreado = new Mascara[2]; public Mascara Dedos;
        public Dictionary<string, Cara> Caras = new Dictionary<string, Cara>();

        public static bool Existe(string n) => Assembly.GetExecutingAssembly().GetManifestResourceInfo("clientas/" + n) != null;

        public static Clienta Leer(string nombre)
        {
            using var s = Assembly.GetExecutingAssembly().GetManifestResourceStream("clientas/" + nombre);
            using var ms = new MemoryStream();
            using (var z = new GZipStream(s, CompressionMode.Decompress)) z.CopyTo(ms);
            ms.Position = 0;
            var r = new BinaryReader(ms);
            string T() => Encoding.UTF8.GetString(r.ReadBytes(r.ReadInt32()));
            Vector3 V() => new Vector3(r.ReadSingle(), r.ReadSingle(), r.ReadSingle());
            Mascara M() { var m = new Mascara { X = r.ReadInt32(), Y = r.ReadInt32(), W = r.ReadInt32(), H = r.ReadInt32() }; m.D = r.ReadBytes(m.W * m.H); return m; }
            var c = new Clienta { K = r.ReadSingle(), Cx = r.ReadSingle(), Cy = r.ReadSingle(), Piel = V(), Sombra = V(), Tinta = V() };
            for (int i = 0; i < 2; i++) { c.Brazo[i] = M(); c.Borde[i] = M(); c.Sombreado[i] = M(); }
            c.Dedos = M();
            while (ms.Position < ms.Length)
            {
                var n = T(); var f = new Cara { Alias = T() }; c.Caras[n] = f;
                if (f.Alias != "") continue;
                f.SombraY = r.ReadSingle();
                for (int i = r.ReadInt32(); i > 0; i--) f.Capas.Add(new Capa { Destino = T(), Fuente = T(), M = M() });
            }
            return c;
        }
        public string Resolver(string cara) => Caras[cara].Alias == "" ? cara : Caras[cara].Alias;
    }

    /// Foto del vestido: color ya multiplicado por su alfa, filas de abajo hacia arriba (como las entrega Unity).
    class FotoVestido { public Color32[] Px; public bool Vacia; public float[] Luz; }

    /// Arma la ilustracion final. No toca nada de Unity, asi que corre fuera del hilo principal.
    static class Compositor
    {
        public const int N = 2048;
        const float CosturaX = 0.2f, CosturaY = 1.495f, Giro = 22f * Mathf.Deg2Rad, AnguloBrazo = 46f * Mathf.Deg2Rad, Luz = 1.18f;

        /// Deduce la transparencia a partir de la toma con fondo negro y la de fondo blanco.
        public static FotoVestido Unir(Color32[] n, Color32[] b)
        {
            int hay = 0;
            Parallel.For(0, N, y =>
            {
                bool algo = false;
                for (int i = y * N, f = i + N; i < f; i++)
                {
                    int a = 255 - (b[i].r - n[i].r + b[i].g - n[i].g + b[i].b - n[i].b) / 3;
                    if (a < 3) { n[i] = default; continue; }
                    n[i].a = (byte)Math.Min(a, 255); algo = true;
                }
                if (algo) System.Threading.Interlocked.Exchange(ref hay, 1);
            });
            return new FotoVestido { Px = n, Vacia = hay == 0 };
        }

        static byte B(float v) => v <= 0f ? (byte)0 : v >= 255f ? (byte)255 : (byte)(v + 0.5f);

        /// Color 0..1 sin multiplicar, alfa 0..1
        static void Sobre(ref Color32 d, float r, float g, float b, float a)
        {
            if (a <= 0f) return;
            float k = 1f - a, q = a * 255f;
            d.r = B(r * q + d.r * k); d.g = B(g * q + d.g * k); d.b = B(b * q + d.b * k); d.a = B(q + d.a * k);
        }
        static void Sobre(ref Color32 d, Vector3 c, float a) => Sobre(ref d, c.x, c.y, c.z, a);

        static Vector3 Hex(string s) => new Vector3(Convert.ToInt32(s.Substring(1, 2), 16), Convert.ToInt32(s.Substring(3, 2), 16), Convert.ToInt32(s.Substring(5, 2), 16)) / 255f;

        static void Pintar(Color32[] o, Cara cara, string destino, Func<string, Color32[]> arte)
        {
            foreach (var c in cara.Capas)
            {
                if (c.Destino != destino) continue;
                var m = c.M; bool plano = c.Fuente[0] == '#';
                var col = plano ? Hex(c.Fuente) : default; var src = plano ? null : arte(c.Fuente);
                Parallel.For(0, m.H, j =>
                {
                    int y = m.Y + j, i = y * N + m.X, s = (N - 1 - y) * N + m.X, k = j * m.W;
                    for (int x = 0; x < m.W; x++, i++, s++, k++)
                    {
                        if (m.D[k] == 0) continue;
                        float a = m.D[k] / 255f;
                        if (plano) { Sobre(ref o[i], col, a); continue; }
                        var p = src[s]; float pa = (p.a / 255f - 0.12f) / 0.88f;
                        if (pa > 0f) Sobre(ref o[i], p.r / 255f, p.g / 255f, p.b / 255f, a * pa);
                    }
                });
            }
        }

        /// Lleva la foto al tamano y lugar de la ilustracion. lado 0: cuerpo; 1/-1: una manga, con el brazo bajado.
        static Color32[] Traer(FotoVestido foto, Clienta c, int lado)
        {
            if (foto.Vacia) return null;
            var o = new Color32[N * N]; float f = N / Fotografo.Metros, cos = Mathf.Cos(Giro), sin = Mathf.Sin(Giro); var P = foto.Px;
            Parallel.For(0, N, y =>
            {
                for (int x = 0; x < N; x++)
                {
                    float mx = (x - c.Cx) / c.K, my = CosturaY - (y - c.Cy) / c.K;
                    if (lado != 0)
                    {
                        float ex = mx * lado - CosturaX, ey = my - CosturaY;
                        mx = (CosturaX + ex * cos - ey * sin) * lado; my = CosturaY + ex * sin + ey * cos;
                        if (mx * lado < 0f) continue;
                    }
                    float u = N / 2f + mx * f, v = N - 1 - (N / 2f - (my - Fotografo.CentroY) * f);
                    int u0 = (int)u, v0 = (int)v;
                    if (u < 0f || v < 0f || u0 >= N - 1 || v0 >= N - 1) continue;
                    int i = v0 * N + u0; var a = P[i]; var b = P[i + 1]; var d = P[i + N]; var e = P[i + N + 1];
                    if ((a.a | b.a | d.a | e.a) == 0) continue;
                    float fu = u - u0, fv = v - v0, w0 = (1 - fu) * (1 - fv), w1 = fu * (1 - fv), w2 = (1 - fu) * fv, w3 = fu * fv;
                    o[y * N + x] = new Color32(B(a.r * w0 + b.r * w1 + d.r * w2 + e.r * w3), B(a.g * w0 + b.g * w1 + d.g * w2 + e.g * w3),
                                               B(a.b * w0 + b.b * w1 + d.b * w2 + e.b * w3), B(a.a * w0 + b.a * w1 + d.a * w2 + e.a * w3));
                }
            });
            return o;
        }

        static readonly (int x, int y)[] Anillo = { (4,0),(4,2),(3,3),(2,4),(0,4),(-2,4),(-3,3),(-4,2),(-4,0),(-4,-2),(-3,-3),(-2,-4),(0,-4),(2,-4),(3,-3),(4,-2),(2,0),(-2,0),(0,2),(0,-2) };

        static void Contorno(Color32[] o, Color32[] t, Vector3 tinta)
        {
            Parallel.For(4, N - 4, y =>
            {
                for (int x = 4, i = y * N + 4; x < N - 4; x++, i++)
                {
                    int a = t[i].a; if (a >= 250) continue;
                    int m = a; foreach (var (dx, dy) in Anillo) { int v = t[i + dy * N + dx].a; if (v > m) m = v; }
                    if (m > a) Sobre(ref o[i], tinta, (m - a) / 255f);
                }
            });
        }

        static void PegarTela(Color32[] o, Color32[] t, Func<int, int, Vector3> piel)
        {
            Parallel.For(0, N, y =>
            {
                for (int x = 0, i = y * N; x < N; x++, i++)
                {
                    var p = t[i]; if (p.a == 0) continue;
                    float r = p.r, g = p.g, b = p.b, a = p.a, mag = 0f;
                    if (piel != null) { mag = Math.Max(0f, Math.Min(r, b) - g); r -= mag; b -= mag; }
                    r = Math.Min(r * Luz, a); g = Math.Min(g * Luz, a); b = Math.Min(b * Luz, a);
                    if (mag > 0f) { var s = piel(x, y); r += mag * s.x; g += mag * s.y; b += mag * s.z; }
                    float k = 1f - a / 255f; ref var d = ref o[i];
                    d.r = B(r + d.r * k); d.g = B(g + d.g * k); d.b = B(b + d.b * k); d.a = B(a + d.a * k);
                }
            });
        }

        /// Dentro del largo de la manga el brazo solo se ve a traves de ella: asi no asoma por fuera.
        static Mascara BajoManga(Mascara a, Color32[] g, int lado, Clienta c)
        {
            if (g == null) return a;
            Vector2 P(float x, float y)
            {
                float dx = x - CosturaX, dy = y - CosturaY, cos = Mathf.Cos(Giro), sin = Mathf.Sin(Giro);
                return new Vector2(c.Cx + (CosturaX + dx * cos + dy * sin) * lado * c.K, c.Cy + (dx * sin - dy * cos) * c.K);
            }
            const float ax = 0.195f, ay = 1.432f; var p0 = P(ax, ay);
            var u = (P(ax + Mathf.Cos(AnguloBrazo), ay - Mathf.Sin(AnguloBrazo)) - p0) / c.K;
            const int L = 80; var fin = new float[2 * L + 1]; for (int i = 0; i < fin.Length; i++) fin[i] = -1e9f;
            int V(int x, int y) => Mathf.Clamp(Mathf.RoundToInt((-(x - p0.x) * u.y + (y - p0.y) * u.x) / 4f) + L, 0, 2 * L);
            float Tt(int x, int y) => (x - p0.x) * u.x + (y - p0.y) * u.y;
            for (int y = 0; y < N; y++) for (int x = 0, i = y * N; x < N; x++, i++)
                if (g[i].a > 25) { int v = V(x, y); float t = Tt(x, y); if (t > fin[v]) fin[v] = t; }
            int h = (int)(0.03f * c.K / 4f); float cen = -1e9f;
            for (int i = L - h; i <= L + h; i++) cen = Math.Max(cen, fin[i]);
            if (cen < -1e8f) foreach (var f in fin) cen = Math.Max(cen, f);
            if (cen < -1e8f) return a;
            for (int i = 0; i < fin.Length; i++) if (cen - fin[i] > 0.07f * c.K) fin[i] = cen - 0.005f * c.K;
            var o = new Mascara { X = a.X, Y = a.Y, W = a.W, H = a.H, D = (byte[])a.D.Clone() };
            for (int j = 0; j < a.H; j++) for (int i = 0; i < a.W; i++)
            {
                int x = a.X + i, y = a.Y + j, q = y * N + x;
                if (Tt(x, y) >= fin[V(x, y)] - 3f || x < 1 || y < 1 || x >= N - 1 || y >= N - 1) continue;
                if (g[q].a < 21 || g[q - 1].a < 21 || g[q + 1].a < 21 || g[q - N].a < 21 || g[q + N].a < 21) o.D[j * a.W + i] = 0;
            }
            return o;
        }

        static void PintarBrazo(Color32[] o, Clienta c, int n, Mascara a, float corteY)
        {
            float Corte(int y) => corteY < 0f ? 1f : Mathf.Clamp01((y - corteY) / 6f);
            var b = c.Borde[n];
            Parallel.For(0, b.H, j =>
            {
                int y = b.Y + j; float k = Corte(y); if (k <= 0f) return;
                for (int i = 0; i < b.W; i++)
                {
                    int v = b.D[j * b.W + i]; if (v == 0) continue;
                    int x = b.X + i; bool cerca = a.En(x, y) > 0;
                    for (int q = 0; q < Anillo.Length && !cerca; q++) cerca = a.En(x + Anillo[q].x, y + Anillo[q].y) > 0;
                    if (cerca) Sobre(ref o[y * N + x], c.Tinta, v / 255f * k);
                }
            });
            Parallel.For(0, a.H, j =>
            {
                int y = a.Y + j; float k = Corte(y); if (k <= 0f) return;
                for (int i = 0; i < a.W; i++)
                {
                    int v = a.D[j * a.W + i]; if (v == 0) continue;
                    int x = a.X + i; ref var d = ref o[y * N + x];
                    Sobre(ref d, Vector3.Lerp(c.Piel, c.Sombra, c.Sombreado[n].En(x, y) / 255f), v / 255f * k);
                    if (v > 127) { int z = c.Dedos.En(x, y); if (z > 0) Sobre(ref d, c.Tinta, z / 255f * k); }
                }
            });
        }

        /// Devuelve los pixeles finales (alfa normal, filas de abajo hacia arriba, listos para Texture2D).
        public static Color32[] Componer(Clienta c, Cara cara, Func<string, Color32[]> arte, FotoVestido torso, FotoVestido mangas)
        {
            var o = new Color32[N * N];
            Pintar(o, cara, "d", arte);
            var t = Traer(torso, c, 0); var g = new[] { Traer(mangas, c, 1), Traer(mangas, c, -1) };
            var br = new[] { BajoManga(c.Brazo[0], g[0], 1, c), BajoManga(c.Brazo[1], g[1], -1, c) };
            for (int i = 0; i < 2; i++) PintarBrazo(o, c, i, br[i], -1f);
            if (t != null)
            {
                Contorno(o, t, c.Tinta);
                PegarTela(o, t, (x, y) =>
                {
                    float lim = cara.SombraY + 38f - 0.00165f * (x - c.Cx) * (x - c.Cx);
                    return Vector3.Lerp(c.Sombra, c.Piel, Mathf.SmoothStep(0f, 1f, (y - lim + 5f) / 10f));
                });
            }
            Pintar(o, cara, "m", arte);
            float cintura = c.Cy + (CosturaY - 1.17f) * c.K;       // de la cintura hacia abajo, las manos van delante de la falda
            for (int i = 0; i < 2; i++) PintarBrazo(o, c, i, br[i], cintura);
            foreach (var m in g) if (m != null) { Contorno(o, m, c.Tinta); PegarTela(o, m, null); }
            return Cabeza(o, cara, arte);
        }

        /// Pone la cabeza encima y entrega los pixeles finales.
        public static Color32[] Cabeza(Color32[] o, Cara cara, Func<string, Color32[]> arte)
        {
            Pintar(o, cara, "c", arte);
            var r = new Color32[N * N];
            Parallel.For(0, N, y =>
            {
                int i = y * N, j = (N - 1 - y) * N;
                for (int x = 0; x < N; x++, i++, j++)
                {
                    var p = o[i]; if (p.a == 0) continue;
                    if (p.a < 255) { float k = 255f / p.a; p.r = B(p.r * k); p.g = B(p.g * k); p.b = B(p.b * k); }
                    r[j] = p;
                }
            });
            return r;
        }
    }
}
