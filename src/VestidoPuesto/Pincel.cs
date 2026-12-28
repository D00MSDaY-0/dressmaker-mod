using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using UnityEngine;

namespace VestidoPuesto
{
    /// Sombras pintadas. La foto del juego da solo el color de la tela; el volumen se calcula aca con la forma ya puesta en la pose,
    /// suavizada, para que la sombra sea limpia y venga siempre del mismo lado que en la ilustracion (luz de arriba a la izquierda).
    static class Pincel
    {
        public const int M = 1024; static readonly Vector3 L = new Vector3(-.46f, .56f, .69f);
        public static float Sombra = .66f, Brillo = 1.07f;

        public static Dictionary<string, float[]> Luces(Ajuste aj, List<Malla> ms)
        {
            var tri = new List<(Malla m, int a, int b, int c, float d)>[9]; for (int k = 0; k < 9; k++) tri[k] = new List<(Malla, int, int, int, float)>();
            foreach (var m in ms) foreach (var t in m.tri) for (int i = 0; i + 2 < t.Count; i += 3) { if (aj.Sobre(m, t[i], t[i + 1], t[i + 2])) tri[6].Add((m, t[i], t[i + 1], t[i + 2], 0f)); bool at = aj.Atras(m, t[i], t[i + 1], t[i + 2]); tri[aj.Capa(m, t[i], t[i + 1], t[i + 2])].Add((m, t[i], t[i + 1], t[i + 2], aj.Plegada(m, t[i], t[i + 1], t[i + 2], at) ? 2000f : 0f)); }
            var o = new float[9][]; Parallel.For(0, 9, k => { if (tri[k].Count > 0) o[k] = Capa(tri[k]); });
            var d = new Dictionary<string, float[]>(); for (int k = 0; k < 9; k++) if (o[k] != null) d[Pose.Nombres[k]] = o[k]; return d;
        }

        static float[] Capa(List<(Malla m, int a, int b, int c, float d)> ts)
        {
            int n = M * M; var nx = new float[n]; var ny = new float[n]; var nz = new float[n]; var w = new float[n]; var z = new float[n]; var orden = new float[n]; for (int i = 0; i < n; i++) orden[i] = -1e9f;
            foreach (var (m, a, b, c, d) in ts)
            {
                Vector3 p = m.Q[a] * .5f, q = m.Q[b] * .5f, s = m.Q[c] * .5f; float ar = (q.x - p.x) * (s.y - p.y) - (q.y - p.y) * (s.x - p.x); if (Math.Abs(ar) < 1e-5f) continue;
                int y0 = Math.Max(0, (int)Math.Ceiling(Math.Min(p.y, Math.Min(q.y, s.y)))), y1 = Math.Min(M - 1, (int)Math.Max(p.y, Math.Max(q.y, s.y))), x0 = Math.Max(0, (int)Math.Ceiling(Math.Min(p.x, Math.Min(q.x, s.x)))), x1 = Math.Min(M - 1, (int)Math.Max(p.x, Math.Max(q.x, s.x)));
                Vector3 A = m.NN[a], B = m.NN[b], C = m.NN[c]; if (A.z > 0f) A.z = -A.z; if (B.z > 0f) B.z = -B.z; if (C.z > 0f) C.z = -C.z;
                for (int y = y0; y <= y1; y++) for (int x = x0; x <= x1; x++)
                {
                    float v = ((x - p.x) * (s.y - p.y) - (y - p.y) * (s.x - p.x)) / ar, u = ((q.x - p.x) * (y - p.y) - (q.y - p.y) * (x - p.x)) / ar, t = 1f - v - u; if (t < -1e-3f || v < -1e-3f || u < -1e-3f) continue;
                    float h = p.z * t + q.z * v + s.z * u; int i = y * M + x; if (h - d <= orden[i]) continue; orden[i] = h - d; float pe = d > 0f ? .02f : 1f; z[i] = h * pe; w[i] = pe; nx[i] = (A.x * t + B.x * v + C.x * u) * pe; ny[i] = (A.y * t + B.y * v + C.y * u) * pe; nz[i] = -(A.z * t + B.z * v + C.z * u) * pe;      // la tela plegada toma la sombra de la de al lado
                }
            }
            // forma general + un poco de detalle: asi no se ven las facetas del modelo
            float[] w1 = Borrar(w, 11f), x1b = Borrar(nx, 11f), y1b = Borrar(ny, 11f), z1b = Borrar(nz, 11f), w2 = Borrar(w, 3f), x2 = Borrar(nx, 3f), y2 = Borrar(ny, 3f), z2 = Borrar(nz, 3f), hz = Borrar(z, 13f), wz = Borrar(w, 13f), hf = Borrar(z, 3f); var o = new float[n]; var l = L.normalized;
            Parallel.For(0, M, y =>
            {
                for (int i = y * M, f = i + M; i < f; i++)
                {
                    if (w2[i] < 1e-3f) { o[i] = 1f; continue; } float g1 = .7f / Math.Max(w1[i], 1e-3f), g2 = .3f / w2[i];
                    var v = new Vector3(x1b[i] * g1 + x2[i] * g2, y1b[i] * g1 + y2[i] * g2, z1b[i] * g1 + z2[i] * g2).normalized; float d = v.x * l.x + v.y * l.y + v.z * l.z;
                    float s = Mathf.Clamp01((d - .12f) / .72f); s = s * s * (3f - 2f * s); float r = Sombra + (Brillo - Sombra) * s;
                    float hueco = hz[i] / Math.Max(wz[i], 1e-3f) - hf[i] / w2[i]; r *= 1f - .16f * Mathf.Clamp01((hueco - 4f) / 40f); o[i] = r;      // lo hundido recibe menos luz
                }
            });
            return Borrar(o, 2f);
        }

        /// Desenfoque gaussiano rapido (tres pasadas de promedio).
        static float[] Borrar(float[] s, float sig)
        {
            int r = Math.Max(1, (int)Math.Round((Math.Sqrt(4f * sig * sig + 1f) - 1f) / 2f)); float k = 1f / (2 * r + 1); var a = (float[])s.Clone(); var b = new float[s.Length];
            for (int p = 0; p < 3; p++)
            {
                for (int y = 0; y < M; y++) { int q = y * M; float t = a[q] * r; for (int x = 0; x < r; x++) t += a[q + x]; for (int x = 0; x < M; x++) { t += a[q + Math.Min(M - 1, x + r)]; b[q + x] = t * k; t -= a[q + Math.Max(0, x - r)]; } }
                var c = new float[M]; for (int x = 0; x < M; x++) c[x] = b[x] * r; for (int y = 0; y < r; y++) for (int x = 0; x < M; x++) c[x] += b[y * M + x];
                for (int y = 0; y < M; y++) { int q = y * M, u = Math.Min(M - 1, y + r) * M, d = Math.Max(0, y - r) * M; for (int x = 0; x < M; x++) { c[x] += b[u + x]; a[q + x] = c[x] * k; c[x] -= b[d + x]; } }
            }
            return a;
        }
    }
}
