using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEngine;

namespace VestidoPuesto
{
    class Malla
    {
        public List<Vector3> v = new List<Vector3>(), n = new List<Vector3>(); public List<Vector4> tan = new List<Vector4>(); public List<Vector4>[] uv = { new List<Vector4>(), new List<Vector4>(), new List<Vector4>(), new List<Vector4>() }; public List<Color> col = new List<Color>(); public List<int>[] tri;
        public bool Manga, Tela, Vuelo;
        public List<bool> cos = new List<bool>();                 // puntos cosidos entre manga y torso
        public Vector3[] Q, NN; public Vector4[] TT; public float[] Prof, Lg;   // ya en la pose: pixeles del dibujo, normal, tangente y profundidad respecto del eje del brazo (en radios)
    }

    /// Lleva un vestido cualquiera a la pose dibujada. El torso sigue el contorno del cuerpo; las mangas caen como tela sobre los brazos.
    /// Solo hace cuentas: no toca nada de Unity, asi que se puede probar fuera del juego.
    class Ajuste
    {
        readonly float[] hombro; readonly int cu0, cu1; float[] baja;      // linea de los hombros dibujados, bordes del cuello y cuanto hay que bajar el vestido en cada columna
        int W, H; float x0, x1, y0, y1; Vector2[] g;
        class Brazo { public int Lado; public float[] ts, Ts; public float[][] f; public float Le, Lw, Fin, Tj = 110f, T1 = .1f, Esc; public Tela T; public Vector2[] Cont, Od, Id; public Vector2 Sr, Ar; public float[] Ra, Rb; public float Suelta, Encoge = 1f; public Vector3[] Cen; public string Nota; public Vector2 Sube, Eje, P0; public float Tp, Stx, Globo, Incl; public bool Libre; public float Tip, Axi; }
        class Tela { public Vector3[] r, skin, p; public Dictionary<Vector3Int, List<int>> celdas; }
        readonly List<Brazo> brazos = new List<Brazo>();
        public const float Pie = 2048f / Fotografo.Metros; const float An = 46f * Mathf.Deg2Rad; static readonly float CA = Mathf.Cos(An), SA = Mathf.Sin(An); readonly float cosG, sinG; float Z0;

        readonly Reglas R;
        public Ajuste(byte[] tablas, float grados, Reglas reglas = null)
        {
            R = reglas ?? new Reglas();
            cosG = Mathf.Cos(grados * Mathf.Deg2Rad); sinG = Mathf.Sin(grados * Mathf.Deg2Rad);
            using (var r = new BinaryReader(new MemoryStream(tablas)))
            {
                W = r.ReadInt32(); H = r.ReadInt32(); x0 = r.ReadSingle(); x1 = r.ReadSingle(); y0 = r.ReadSingle(); y1 = r.ReadSingle(); g = new Vector2[W * H]; for (int i = 0; i < g.Length; i++) g[i] = new Vector2(r.ReadSingle(), r.ReadSingle());
                for (int k = 0; k < 2; k++)
                {
                    var b = new Brazo { Lado = r.ReadInt32() }; int n = r.ReadInt32(), m = r.ReadInt32(); b.Le = r.ReadSingle(); b.Lw = r.ReadSingle(); b.ts = new float[n]; b.Ts = new float[n]; for (int i = 0; i < n; i++) { b.ts[i] = r.ReadSingle(); b.Ts[i] = r.ReadSingle(); }
                    b.f = new float[m][]; for (int i = 0; i < m; i++) { b.f[i] = new float[9]; for (int j = 0; j < 9; j++) b.f[i][j] = r.ReadSingle(); }
                    brazos.Add(b);
                }
                hombro = new float[r.ReadInt32()]; cu0 = r.ReadInt32(); cu1 = r.ReadInt32(); for (int i = 0; i < hombro.Length; i++) hombro[i] = r.ReadSingle();
                foreach (var b in brazos) { b.Cont = new Vector2[r.ReadInt32()]; for (int i = 0; i < b.Cont.Length; i++) b.Cont[i] = new Vector2(r.ReadSingle(), r.ReadSingle()); }
            }
        }
        static float Suave(float v) { v = Mathf.Clamp01(v); return v * v * (3f - 2f * v); }
        static float Inter(float[] a, float[] b, float v) { float u = (v - a[0]) / (a[1] - a[0]); int i = Mathf.Clamp((int)Math.Floor(u), 0, a.Length - 2); return b[i] + (b[i + 1] - b[i]) * (u - i); }

        /// De metros a lo largo de la manga a pixeles a lo largo del brazo dibujado. El tramo parejo empieza en Tj, ya por debajo de la axila.
        static float Largo(Brazo b, float t)
        {
            if (b.Esc <= 0f) return Inter(b.ts, b.Ts, t); float c = b.T1 + (b.Le - b.Tj) / b.Esc; return t < c ? b.Tj + (t - b.T1) * b.Esc : b.Le + (t - c) * (b.Lw - b.Le) / (.475f - c);
        }
        /// Punto (metros, frente del maniqui hacia -z) a pixeles del dibujo y profundidad hacia la camara (tambien en pixeles).
        Vector3 Torso(Vector3 p)
        {
            float X = p.x * cosG - p.z * sinG, Z = -(p.x * sinG + p.z * cosG);
            float u = (X - x0) / (x1 - x0) * (W - 1), v = (p.y - y0) / (y1 - y0) * (H - 1); int i = Mathf.Clamp((int)Math.Floor(u), 0, W - 2), j = Mathf.Clamp((int)Math.Floor(v), 0, H - 2); u -= i; v -= j;
            var a = g[j * W + i] * (1 - u) + g[j * W + i + 1] * u; var b = g[(j + 1) * W + i] * (1 - u) + g[(j + 1) * W + i + 1] * u; var q = a * (1 - v) + b * v;
            if (baja != null) { int k = Mathf.Clamp((int)q.x, 0, baja.Length - 1); if (baja[k] != 0f) q.y += baja[k] * (1f - Suave((q.y - hombro[k] + 30f) / 260f)); }
            return new Vector3(q.x, q.y, Z * 1300f);
        }
        /// Coordenadas del brazo del maniqui: a lo largo, hacia afuera y hacia la camara (metros).
        Vector3 DelBrazo(Vector3 p, int lado)
        {
            float dx = p.x * lado - .195f, dy = p.y - 1.432f, t = dx * CA - dy * SA, n = dx * SA + dy * CA, fr = -(p.z - Z0); return new Vector3(t, n * cosG + lado * fr * sinG, fr * cosG - lado * n * sinG);
        }
        /// Coordenadas de la propia manga: lo mismo, pero siguiendo el centro de esta manga y no el del brazo del maniqui. Muchas mangas no van por el eje del brazo
        /// (cuelgan, o bajan mas derechas): asi la pieza se lleva entera, escalada, alrededor del brazo dibujado.
        const float Pc = .01f; const int Nc = 90;
        Vector3 EnManga(Vector3 p, Brazo b) { var q = DelBrazo(p, b.Lado); q.x -= b.Incl * q.y; return Sigue(q, b); }
        static Vector3 Sigue(Vector3 q, Brazo b)
        {
            if (b.Cen == null || q.x <= .04f) return q; float s = q.x; Vector3 c = default; Vector2 t = default;
            for (int k = 0; k < 12; k++) { Centro(b, s, out c, out t); s = Mathf.Max(.02f, s + ((q.x - c.x) * t.x + (q.y - c.y) * t.y) * .8f); }
            Centro(b, s, out c, out t); float n = (q.y - c.y) * t.x - (q.x - c.x) * t.y, z = q.z - c.z; if (b.Encoge >= 1f || s <= .2f) return new Vector3(s, n, z);
            // manga mas larga que el brazo: se achica pareja, a lo largo y a lo ancho
            float R = Grueso(s) * 1.15f, h = Mathf.Sqrt(n * n + z * z), k2 = h > R ? (R + (h - R) * Mathf.Lerp(1f, b.Encoge, Suave((s - .2f) / .12f))) / h : 1f; return new Vector3(.2f + (s - .2f) * b.Encoge, n * k2, z * k2);
        }
        static void Centro(Brazo b, float s, out Vector3 c, out Vector2 t)
        {
            float u = Mathf.Clamp(s / Pc, 0f, Nc - 2.001f); int i = (int)u; float f = u - i; c = Vector3.Lerp(b.Cen[i], b.Cen[i + 1], f); Vector2 A = b.Cen[Math.Max(i - 1, 0)], B = b.Cen[i], C = b.Cen[i + 1], D = b.Cen[Math.Min(i + 2, Nc - 1)]; t = Vector2.Lerp(C - A, D - B, f).normalized; float so = s / Pc - u; c.x += t.x * so * Pc; c.y += t.y * so * Pc;
        }
        /// Manga caida: ni esta cosida al corpino ni llega al hombro.
        static bool Caida(List<Malla> ms) => ms.Sum(m => m.cos.Count(c => c)) <= 5 && ms.Max(m => m.v.Max(q => q.y)) < 1.46f;
        /// La banda corta y suelta que en el maniqui rodea el brazo en diagonal se endereza: aqui el brazo cuelga.
        static void Inclina(Brazo b, List<Malla> ms, List<Vector3> P)
        {
            b.Incl = 0f; if (P.Count < 20 || !Caida(ms) || P.Max(q => q.x) - P.Min(q => q.x) > .24f) return; float mx = P.Average(q => q.x), my = P.Average(q => q.y), c = 0f, v = 0f; foreach (var q in P) { c += (q.x - mx) * (q.y - my); v += (q.y - my) * (q.y - my); }
            b.Incl = Mathf.Clamp(c / Mathf.Max(v, 1e-6f), -.8f, .8f); for (int i = 0; i < P.Count; i++) { var q = P[i]; q.x -= b.Incl * q.y; P[i] = q; }
        }
        void Enderezar(Brazo b, List<Malla> ms)
        {
            b.Cen = null; b.Encoge = 1f; var P = new List<Vector3>(); foreach (var m in ms) foreach (var v in m.v) P.Add(DelBrazo(v, b.Lado)); Inclina(b, ms, P); b.Cen = new Vector3[Nc]; for (int i = 0; i < Nc; i++) b.Cen[i] = new Vector3(i * Pc, 0f, 0f); float fin = 0f;
            for (int it = 0; it < 6; it++)
            {
                var a = new float[Nc]; var e = new float[Nc]; var za = new float[Nc]; var ze = new float[Nc]; for (int i = 0; i < Nc; i++) { a[i] = za[i] = 9f; e[i] = ze[i] = -9f; } fin = 0f;
                foreach (var p in P) { var q = Sigue(p, b); int k = (int)(q.x / Pc); if (k < 0 || k >= Nc) continue; fin = Mathf.Max(fin, q.x); a[k] = Mathf.Min(a[k], q.y); e[k] = Mathf.Max(e[k], q.y); za[k] = Mathf.Min(za[k], q.z); ze[k] = Mathf.Max(ze[k], q.z); }
                var dy = new float[Nc]; var dz = new float[Nc]; // si la boca va en diagonal, el ultimo tramo tiene un solo lado y no dice donde esta el centro
                int uf = Mathf.Max(0, (int)((fin - .015f) / Pc)), u8 = Mathf.Max(0, uf - 7); for (int i = u8; i <= uf; i++) if (e[i] - a[i] < .86f * (e[u8] - a[u8])) { uf = i - 1; break; }
                if (fin < .26f) { float fa = 0f, fe = 0f; foreach (var p in P) { var q = Sigue(p, b); if (q.y > .03f) fe = Mathf.Max(fe, q.x); else if (q.y < -.03f) fa = Mathf.Max(fa, q.x); } uf = Math.Min(uf, Mathf.Max(0, (int)((Mathf.Min(fa, fe) - .01f) / Pc))); }
                float uy = 0f, uz = 0f; for (int i = 0; i < Nc; i++) { float w = Suave((i * Pc - .09f) / .13f) * Suave((fin - .12f) / .14f); if (i <= uf && e[i] > a[i]) { uy = .5f * (a[i] + e[i]); uz = .5f * (za[i] + ze[i]); } dy[i] = uy * w; dz[i] = uz * w; }
                for (int g = 0; g < 2; g++) { dy = Media(dy, 4); dz = Media(dz, 4); }
                var n = new Vector3[Nc]; for (int i = 0; i < Nc; i++) { Centro(b, i * Pc, out var c, out var t); n[i] = new Vector3(c.x - t.y * dy[i] * .8f, c.y + t.x * dy[i] * .8f, c.z + dz[i] * .8f); }
                for (int i = 1; i < Nc; i++) { var d = (Vector2)(n[i] - n[i - 1]); float m = Mathf.Max(d.magnitude, 1e-4f), g = Mathf.Clamp(Mathf.Atan2(d.y, Mathf.Max(d.x, 1e-4f)), -.7f, .35f); n[i] = new Vector3(n[i - 1].x + Mathf.Cos(g) * m, n[i - 1].y + Mathf.Sin(g) * m, n[i].z); }
                // pasos parejos a lo largo de la curva nueva
                var o = new Vector3[Nc]; o[0] = n[0]; int j = 1; Vector3 x = n[0]; for (int i = 1; i < Nc; i++) { float f = Pc; while (j < Nc) { var d = (Vector2)(n[j] - x); if (d.magnitude >= f) { x = Vector3.Lerp(x, n[j], f / d.magnitude); f = 0f; break; } f -= d.magnitude; x = n[j]; j++; } if (f > 0f) { var d = ((Vector2)(n[Nc - 1] - n[Nc - 2])).normalized; x += new Vector3(d.x, d.y, 0f) * f; } o[i] = x; }
                b.Cen = o;
            }
            fin = 0f; foreach (var p in P) fin = Mathf.Max(fin, Sigue(p, b).x); if (fin > .5f) b.Encoge = .3f / (fin - .2f);      // la manga larga llega a la muneca, no mas
        }
        static float[] Media(float[] a, int r) { var o = new float[a.Length]; for (int i = 0; i < a.Length; i++) { float s = 0f; for (int d = -r; d <= r; d++) s += a[Mathf.Clamp(i + d, 0, a.Length - 1)]; o[i] = s / (2 * r + 1); } return o; }
        public string Ver() => string.Join(" ", brazos.Select(b => b.Ra == null ? "-" : $"[{b.Nota} {b.Lado} Le {b.Le:0} Lw {b.Lw:0} fin {b.Fin:0.00} suelta {b.Suelta:0.00} encoge {b.Encoge:0.00} Tj {b.Tj:0} T1 {b.T1:0.000} Esc {b.Esc:0} Cen {string.Join("/", new[] { 5, 8, 11, 14, 17, 20, 25 }.Select(i => $"{b.Cen[i].x * 1000:0},{b.Cen[i].y * 1000:0}"))} " + string.Join(",", new[] { .12f, .2f, .3f, .4f }.Select(t => { float T = Largo(b, t); var c = En(b, T); return $"{(Largo(b, t + .01f) - Largo(b, t - .01f)) / .02f:0}/{c.K:0}/{c.Ro / Tab(b.Ra, t):0}/{c.Ri / Tab(b.Rb, t):0}"; })) + "]"));
        /// Una direccion del maniqui en las coordenadas del brazo.
        Vector3 Giro(Vector3 d, int lado)
        {
            float dx = d.x * lado, n = dx * SA + d.y * CA; return new Vector3(dx * CA - d.y * SA, n * cosG - lado * d.z * sinG, -d.z * cosG - lado * n * sinG);
        }
        struct Corte { public float X, Y, Nx, Ny, K, Z, Ro, Ri; }
        static Corte En(Brazo b, float T)
        {
            float u = (T - b.f[0][0]) / 4f; int i = Mathf.Clamp((int)Math.Floor(u), 0, b.f.Length - 2); u -= i; var A = b.f[i]; var B = b.f[i + 1]; float w = 1f - u;
            return new Corte { X = A[1] * w + B[1] * u, Y = A[2] * w + B[2] * u, Nx = A[3] * w + B[3] * u, Ny = A[4] * w + B[4] * u, K = A[5] * w + B[5] * u, Z = (A[6] * w + B[6] * u) * 1300f, Ro = A[7] * w + B[7] * u, Ri = A[8] * w + B[8] * u };
        }
        // ---------- forma de la manga: cuanto se separa del brazo en el modelo original, llevado al brazo dibujado
        public static float SubeAxila = .7f; const float Escala = 1650f, Cubre = 6f; const int Nf = 33;
        static readonly float[] bt = { -1f, 0f, .08f, .2f, .255f, .36f, .475f, 2f }, br0 = { .054f, .054f, .052f, .047f, .043f, .038f, .030f, .030f };
        static float Grueso(float t) { int i = 0; while (i < bt.Length - 2 && t > bt[i + 1]) i++; return br0[i] + (br0[i + 1] - br0[i]) * Mathf.Clamp01((t - bt[i]) / (bt[i + 1] - bt[i])); }
        static float Tab(float[] r, float t) { float u = Mathf.Clamp(t / .01f, 0f, r.Length - 1.001f); int i = (int)u; u -= i; return r[i] * (1f - u) + r[i + 1] * u; }
        static Vector2 Arco(Vector2[] a, float s) { float u = Mathf.Clamp01(s) * (a.Length - 1); int i = Math.Min((int)u, a.Length - 2); return Vector2.Lerp(a[i], a[i + 1], u - i); }
        static Vector2 Or(Brazo b, float s) { var f = new Vector2(b.T1, Tab(b.Ra, b.T1)); var c = new Vector2(.004f, Mathf.Min(.064f, f.y + .012f)); float z = 1f - s; return b.Sr * (z * z) + c * (2f * z * s) + f * (s * s); }
        static Vector2 Ir(Brazo b, float s) => Vector2.Lerp(b.Ar, new Vector2(b.T1, -Tab(b.Rb, b.T1)), s);
        static float Cruz(Vector2 a, Vector2 b) => a.x * b.y - a.y * b.x;
        /// Por dentro la manga queda apretada contra el torso: lo que sobra se junta.
        static float Junta(Brazo b, float h, float t = 0f) => h * h / (h + .012f) / (1f + h * (b.Lado < 0 ? Mathf.Lerp(Infla, 14f, Mathf.Max(1f - b.Globo, Suave((t - .15f) / .07f))) : 14f)); public static float Infla = 3f, Redondo = .02f;      // la abombada va por delante del torso: conserva su redondez tambien por dentro
        static Vector3 EnBrazo(Vector3 q, Brazo b)
        {
            var c = En(b, Largo(b, q.x)); float z = c.Z + q.z * c.K;
            if (q.x >= b.T1 || b.Libre)      // la manga caida, que no toca el hombro, rodea el brazo derecho
            {
                float n = q.y, d; if (n >= 0f) { float R = Tab(b.Ra, q.x); d = n > R ? c.Ro + Cubre + (n - R) * Escala : n / R * (c.Ro + Cubre); } else { float R = Tab(b.Rb, q.x); d = -n > R ? -(c.Ri + Cubre + Junta(b, -n - R, q.x) * Escala) : n / R * (c.Ri + Cubre); }
                return new Vector3(c.X + c.Nx * d, c.Y + c.Ny * d, z);
            }
            // hombro: abanico de cortes, de la costura hasta donde el brazo ya es parejo
            var p = new Vector2(q.x, q.y); float F(float v) { var i0 = Ir(b, v); return Cruz(Or(b, v) - i0, p - i0); }
            float s0 = 0f, s1 = 1f, s; if (F(0f) >= 0f) s = 0f; else { for (int k = 0; k < 14; k++) { float m = .5f * (s0 + s1); if (F(m) >= 0f) s1 = m; else s0 = m; } s = .5f * (s0 + s1); }
            Vector2 I = Ir(b, s), O = Or(b, s), u = O - I; float L = u.magnitude; u /= L; float a = Vector2.Dot(p - I, u); Vector2 Di = Arco(b.Id, s), Do = Arco(b.Od, s), w = (Do - Di).normalized;
            var o = a > L ? Do + w * (Cubre + (a - L) * Escala) : a < 0f ? Di - w * (Cubre + Junta(b, -a) * Escala) : Vector2.Lerp(Di - w * Cubre, Do + w * Cubre, a / L);
            if (a > L && s > 0f)
            {
                // lo inflado lleva la forma de la manga, no la del hombro dibujado: se apoya en el eje del brazo como pieza entera
                var c1 = En(b, b.Tj); float T = b.Tj + (q.x - b.T1) * (b.Tj - b.Tp) / (b.T1 - b.Stx); var N = new Vector2(c1.Nx, c1.Ny).normalized; var rig = new Vector2(c1.X, c1.Y) + b.Eje * (T - b.Tj) + N * (c1.Ro + Cubre + (q.y - Tab(b.Ra, b.T1)) * Escala); o = Vector2.Lerp(o, rig, Suave((a - L - .004f) / Redondo) * Suave((q.x - b.Stx - .005f) / .035f) * (1f - b.Suelta));
            }
            if (s <= 0f) { float at = Cruz(u, p - I); var m = new Vector2(w.y, -w.x) * b.Lado; o -= m * (at * Escala); }      // lo que queda del lado del torso
            return new Vector3(o.x, o.y, z);
        }
        /// Mide la manga de este vestido y ubica su costura en el dibujo.
        void Medir(Brazo b, List<Malla> ms)
        {
            var eo = new float[90]; var ei = new float[90]; var cos = new List<Vector3>(); float fin = -1f, ro = 0f, hem = 0f, mx = 0f; b.Esc = 0f; b.Libre = Caida(ms); Enderezar(b, ms);
            foreach (var m in ms) for (int i = 0; i < m.v.Count; i++) { if (m.cos[i]) cos.Add(m.v[i]); var q = EnManga(m.v[i], b); fin = Mathf.Max(fin, q.x); int k = (int)(q.x / .01f); if (q.x < 0f || k > 89) continue; eo[k] = Mathf.Max(eo[k], q.y); ei[k] = Mathf.Max(ei[k], -q.y); }
            b.Fin = fin; int uf = Mathf.Clamp((int)(fin / .01f), 0, 89);
            float[] Radio(float[] e) { var o = new float[90]; for (int i = 0; i < 90; i++) { float g = Grueso(i * .01f), m = 1f; for (int d = -2; d <= 2; d++) { int k = Mathf.Clamp(i + d, 0, uf); if (e[k] > .015f) m = Mathf.Min(m, (e[k] - .002f) / Grueso(k * .01f)); } o[i] = g * Mathf.Clamp(m, .5f, 1f); } var s = new float[90]; for (int i = 0; i < 90; i++) { float v = 0f; for (int d = -2; d <= 2; d++) v += o[Mathf.Clamp(i + d, 0, 89)]; s[i] = v / 5f; } return s; }
            b.Ra = Radio(eo); b.Rb = Radio(ei);
            // suelta = la boca es lo mas ancho; si se cierra abajo es abombada y conserva su volumen
            for (int i = Mathf.Min(4, uf); i <= uf; i++) { ro = eo[i] + ei[i]; mx = Mathf.Max(mx, ro); if (i >= uf - 2) hem = Mathf.Max(hem, ro); } b.Suelta = mx > 0f ? Suave((hem / mx - .85f) / .12f) * Suave((hem / (2f * Grueso(fin)) - 1.2f) / .5f) : 0f;
            // cuanto tiene de globo: la ajustada va pegada por dentro
            { float ex = 0f; for (int i = 4; i <= Math.Min(uf, 16); i++) ex = Mathf.Max(ex, eo[i] - b.Ra[i]); b.Globo = Suave((ex - .008f) / .018f) * (1f - b.Suelta); }
            // boca cerrada: su lado de adentro es el que tiene que caer justo en la linea interna del brazo
            if (fin < .3f) { float mi = 1f; for (int i = Mathf.Max(6, uf - 5); i <= uf; i++) if (ei[i] > .015f) mi = Mathf.Min(mi, ei[i] - b.Rb[i]); if (mi < 1f && mi > 0f) for (int i = 0; i < 90; i++) b.Rb[i] += mi * (1f - b.Suelta); }
            Vector3 tip = new Vector3(b.Lado * .170f, 1.495f, Z0), ax = new Vector3(b.Lado * .160f, 1.362f, Z0); if (cos.Count > 5) { var t = cos.OrderByDescending(q => q.y).First(); var x = cos.OrderBy(q => q.y).First(); if (t.y > 1.45f && t.y - x.y > .07f) { tip = t; ax = x; } }      // si solo toca el vestido en un punto, se usa el hombro normal
            var st = DelBrazo(tip, b.Lado); var sa = DelBrazo(ax, b.Lado); b.Sr = new Vector2(Mathf.Min(st.x, .02f), st.y); b.Ar = new Vector2(Mathf.Min(sa.x, .06f), Mathf.Min(sa.y, -.03f));
            Vector2 p0 = Torso(tip), pd = Torso(ax); int k0 = 0; float best = 1e12f; for (int i = 0; i < b.Cont.Length - 8; i++) { float d = (b.Cont[i] - p0).sqrMagnitude; if (d < best) { best = d; k0 = i; } }
            // la corta se lleva como pieza entera, a la escala del dibujo. La axila dibujada queda mas abajo que la del maniqui: en vez de aplastar ahi la manga, su union sube un poco (la tapa la propia manga)
             var c0 = En(b, 130f); var eje = new Vector2(-c0.Ny, c0.Nx) * b.Lado; float Te(Vector2 q) => 130f + Vector2.Dot(q - new Vector2(c0.X, c0.Y), eje); float tp = Te(p0), boca = tp + (fin - st.x) * Mathf.Lerp(Escala, (b.Le - tp) / (.255f - st.x), Suave((fin - .10f) / .08f) * .75f);      // la abombada, redonda como en el modelo; la mas larga, en proporcion al brazo
            b.Tip = tip.y; b.Axi = ax.y; b.Sube = -eje * (Mathf.Clamp((Te(pd) - (tp + (sa.x - st.x) * Escala)) * SubeAxila * (b.Libre ? 0f : .45f + .55f * b.Globo), 0f, Mathf.Max(0f, (fin - sa.x) * 1500f - 12f)) ); pd += b.Sube;
            b.Eje = eje; b.P0 = new Vector2(c0.X, c0.Y) - eje * 130f; b.Tp = tp; b.Stx = st.x;
            // codo muy doblado (sobre unos 50 grados): la manga corta no puede pasar al otro tramo del brazo
            { var ea = En(b, b.Le - 110f); var eb = En(b, b.Le + 110f); float giro = Vector2.Angle(new Vector2(ea.Nx, ea.Ny), new Vector2(eb.Nx, eb.Ny)), q = Suave((giro - R.CodoDoblado) / 60f); if (fin < .3f && q > 0f) boca = Mathf.Min(boca, b.Le - q * .5f * (En(b, b.Le).Ro + En(b, b.Le).Ri)); }
            boca = Mathf.Max(boca, Te(pd) + Mathf.Max(20f, (fin - sa.x) * 1500f));      // la boca termina siempre por debajo de la axila dibujada, derecha de lado a lado
            b.Od = new Vector2[Nf]; b.Id = new Vector2[Nf]; float Tm = 70f; b.Tj = Tm; for (float T = Tm; T < b.Le - 50f; T += 4f) { var e = En(b, T); b.Tj = T; if ((e.X - e.Nx * e.Ri - pd.x) * -e.Ny * b.Lado + (e.Y - e.Ny * e.Ri - pd.y) * e.Nx * b.Lado >= 30f) break; }      // bajo la axila, para que la tela no se pliegue sobre si misma
            var c = En(b, b.Tj); var d1 = new Vector2(c.X - c.Nx * c.Ri, c.Y - c.Ny * c.Ri); var f1 = new Vector2(c.X + c.Nx * c.Ro, c.Y + c.Ny * c.Ro); int kf = k0 + 4; best = 1e12f; for (int i = k0 + 4; i < b.Cont.Length; i++) { float d = (b.Cont[i] - f1).sqrMagnitude; if (d < best) { best = d; kf = i; } } var ul = b.Cont[kf];
            // la tela del hombro y la del brazo quedan con la misma escala: ninguna se estira mas que la otra
            float arco = 0f; for (int i = k0; i < kf; i++) arco += (b.Cont[i + 1] - b.Cont[i]).magnitude; float tot = arco + b.Le - b.Tj; b.Esc = Mathf.Lerp(1650f, tot / .255f, Suave((fin - .15f) / .12f)); b.Nota = $"alto {ms.Max(m => m.v.Max(q => q.y)):0.000} libre {b.Libre} incl {b.Incl:0.00} globo {b.Globo:0.00} tp {tp:0} boca {boca:0} Ar {b.Ar.x:0.000} sube {b.Sube.magnitude:0}"; b.T1 = Mathf.Clamp(arco / b.Esc, .08f, .16f);
            float t1 = b.Ar.x + .02f; b.T1 = t1;      // el codo de la manga cae en el codo dibujado; la corta usa su propia medida
            b.Esc = Mathf.Lerp(Mathf.Clamp((boca - b.Tj) / Mathf.Max(.02f, fin - t1), 900f, Escala), (b.Le - b.Tj) / (.255f - t1), Suave((fin - .17f) / .08f));      // la corta conserva sus proporciones; la larga tiene que llegar a la muneca
            for (int i = 0; i < Nf; i++) { float s = i / (Nf - 1f), u = k0 + s * (kf - k0); int k = Math.Min((int)u, b.Cont.Length - 2); b.Od[i] = Vector2.Lerp(b.Cont[k], b.Cont[k + 1], u - k) + (f1 - ul) * s * s; b.Id[i] = Vector2.Lerp(pd, d1, Suave(s)); }
        }
        Brazo De(Vector3 p) => brazos[(brazos[0].Lado < 0) == (p.x < 0) ? 0 : 1];
        // ---------- que tela hay debajo de cada adorno
        struct Pano { public Vector3 n; public float k, mg; }
        readonly Dictionary<Vector3Int, Pano> panos = new Dictionary<Vector3Int, Pano>(); const float Lp = .02f;
        static Vector3Int CeldaP(Vector3 p) => new Vector3Int((int)Math.Floor(p.x / Lp), (int)Math.Floor(p.y / Lp), (int)Math.Floor(p.z / Lp));
        bool Junto(Vector3 p, out Pano o)
        {
            var c = CeldaP(p); if (panos.TryGetValue(c, out o)) return true; o = default;
            for (int x = -1; x <= 1; x++) for (int y = -1; y <= 1; y++) for (int z = -1; z <= 1; z++) if (panos.TryGetValue(new Vector3Int(c.x + x, c.y + y, c.z + z), out var q)) { o.n += q.n; o.k += q.k; o.mg += q.mg; }
            return o.k > 0f;
        }
        /// Un adorno es de la manga si la mayor parte descansa sobre tela de manga.
        public bool DeManga(IList<Vector3> v, bool siNo)
        {
            float a = 0f, t = 0f; int paso = Math.Max(1, v.Count / 200); for (int i = 0; i < v.Count; i += paso) if (Junto(v[i], out var c)) { a += c.mg / c.k; t++; } return t * 4f < (v.Count + paso - 1) / paso ? siNo : a > .5f * t;
        }
        /// Los hombros dibujados caen mas que los del maniqui: un vuelo que ahi se paraba como oreja se recuesta hacia afuera, sobre el hombro.
        bool vuelos; public static float Recuesta = .24f, Abre = .1f;
        Vector3 Acostar(Vector3 p, Vector3 q)
        {
            float w = vuelos && p.y > 1.4f ? Suave((Mathf.Abs(p.x) - .10f) / .05f) : 0f; if (w <= 0f) return q; int l = p.x < 0 ? -1 : 1; var t = Torso(new Vector3(l * .165f, 1.5f, 0f)); int kt = Mathf.Clamp((int)t.x, 0, hombro.Length - 1); float yt = hombro[kt] < 0f ? t.y : hombro[kt];
            for (int v = 0; v < 4; v++)      // a medida que sale hacia afuera, el hombro de abajo tambien baja
            {
                float u = Mathf.Clamp(q.x, 0f, hombro.Length - 1.001f); int k = (int)u; float A = hombro[k], B = hombro[k + 1], y = A < 0f || B < 0f ? yt + 60f : Mathf.Min(Mathf.Lerp(A, B, u - k), yt + 60f), h = y - q.y - 6f; if (h <= 0f) break; q.y += h * Recuesta * w; q.x += l * h * Abre * w;
            }
            return q;
        }
        /// Primera aproximacion: solo huesos, sin caida.
        Vector3 Huesos(Vector3 p, bool manga)
        {
            if (!manga) return Acostar(p, Torso(p)); var b = De(p); return b.Ra == null ? Torso(p) : EnBrazo(EnManga(p, b), b);
        }
        static Vector3Int Celda(Vector3 p) => new Vector3Int((int)Math.Floor(p.x / .03f), (int)Math.Floor(p.y / .03f), (int)Math.Floor(p.z / .03f));
        /// Lugar final de un punto suelto (adornos): acompana a la tela que tiene debajo.
        public Vector3 Llevar(Vector3 p, bool manga)
        {
            var a = Huesos(p, manga); var t = manga ? De(p).T : null; var k = Celda(p); var s = Vector3.zero; float w = 0f;
            for (int x = -1; x <= 1; x++) for (int y = -1; y <= 1; y++) for (int z = -1; z <= 1; z++) if (retoque.TryGetValue(new Vector3Int(k.x + x, k.y + y, k.z + z), out var l)) foreach (var (r, d, mg) in l) { if (mg != manga) continue; float e = (r - p).sqrMagnitude, q = 1f / (e + 2e-6f); q *= q; s += d * q; w += q; }
            if (w > 0f) a += s / w; if (t == null) return a; s = Vector3.zero; w = 0f;
            for (int x = -1; x <= 1; x++) for (int y = -1; y <= 1; y++) for (int z = -1; z <= 1; z++) if (t.celdas.TryGetValue(new Vector3Int(k.x + x, k.y + y, k.z + z), out var l)) foreach (var i in l) { float d = (t.r[i] - p).sqrMagnitude, q = 1f / (d + 2e-6f); q *= q; s += (t.p[i] - t.skin[i]) * q; w += q; }
            return w > 0f ? a + s / w : a;
        }
        /// Del pixel del dibujo al mundo, frente a la camara.
        public static Vector3 Mundo(Vector3 q) => new Vector3((q.x - 1024f) / Pie, Fotografo.CentroY + (1024f - q.y) / Pie, -q.z / Pie);
        public void Jac(Vector3 p, bool m, out Vector3 a, out Vector3 b, out Vector3 c)
        {
            const float e = .002f; Vector3 F(float x, float y, float z) => Mundo(Huesos(new Vector3(p.x + x, p.y + y, p.z + z), m));
            a = (F(e, 0, 0) - F(-e, 0, 0)) / (2 * e); b = (F(0, e, 0) - F(0, -e, 0)) / (2 * e); c = (F(0, 0, e) - F(0, 0, -e)) / (2 * e);
        }
        static float Hondo(Brazo b, Vector3 q, float T) { var c = En(b, T); return (q.z - c.Z) / Mathf.Max(20f, .5f * (c.Ro + c.Ri)); }

        /// El triangulo queda detras del cuerpo o del brazo?
        public bool Atras(Malla m, int a, int b, int c)
        {
            if (m.Manga) return m.Tela ? Giro(m.n[a] + m.n[b] + m.n[c], m.v[a].x < 0 ? -1 : 1).z < 0f : m.Prof[a] + m.Prof[b] + m.Prof[c] < -.6f;      // la cara se decide con la forma original, antes de doblar
            var p = (m.v[a] + m.v[b] + m.v[c]) / 3f; return AtrasTorso(p, m.Tela, (m.NN[a] + m.NN[b] + m.NN[c]).z);
        }
        public bool AtrasTorso(Vector3 p, bool tela, float nz)
        {
            float z = -(p.x * sinG + p.z * cosG); if (!tela) return Junto(p, out var c) ? c.n.z > .25f * c.k : z < -.015f;
            float ax = Mathf.Abs(p.x); if (ax < .1f && z < -.055f) return true;                 // lazos y cuellos de la nuca
            if (p.y > 1.44f && ax > .075f) return nz > .45f;                                     // lo alto del hombro se ve de frente
            return nz > 0f || p.y > 1.47f && z < 0f && ax < .075f;      // el cuello, por detras
        }
        public bool AtrasManga(Vector3 p) { var b = De(p); return Hondo(b, Llevar(p, true), Largo(b, EnManga(p, b).x)) < -.2f; }
        public bool Adentro(Malla m, int i) { if (!m.Manga) return false; var b = De(m.v[i]); return EnManga(m.v[i], b).x < b.Fin - .012f; }
        /// Pone la cara de afuera de la tela hacia la camara: si no, se veria el forro oscuro en los dobleces. La de atras de la manga tambien, menos en la boca.
        public bool Voltear(Malla m, int a, int b, int c, bool atras)
        {
            if (!m.Tela || atras && !Adentro(m, a)) return false;
            float r = Vector3.Dot(Vector3.Cross(m.v[b] - m.v[a], m.v[c] - m.v[a]), m.n[a] + m.n[b] + m.n[c]); Vector3 A = m.Q[a], B = m.Q[b], C = m.Q[c]; float z = -((B.x - A.x) * (C.y - A.y) - (B.y - A.y) * (C.x - A.x));   // z del producto, ya en el mundo
            return (r >= 0f) != (z < 0f);
        }
        /// Tela de la manga que al doblarla quedo plegada sobre si misma (en la axila): va por detras del resto, si no se ve el filo del pliegue.
        /// Tela de la manga que ya va por el antebrazo, en un codo muy cerrado: se fotografia aparte y va encima del brazo y de la manga de arriba.
        public bool Antebrazo(Malla m, int a, int b, int c) => R.Antebrazo > 0f && m.Manga && m.Lg != null && Mathf.Min(m.Lg[a], Mathf.Min(m.Lg[b], m.Lg[c])) > De(m.v[a]).Le + 15f;
        /// Capa de la foto: 0 torso, 2 brazo izq, 4 der (+1 la cara de atras), 7 y 8 antebrazo izq y der. La 6 (vuelo de encima) se decide aparte.
        public int Capa(Malla m, int a, int b, int c) { int g = Grupo(m.Manga, m.v[a].x + m.v[b].x + m.v[c].x); if (Atras(m, a, b, c)) return g * 2 + 1; return g > 0 && Antebrazo(m, a, b, c) ? 6 + g : g * 2; }
        public bool Plegada(Malla m, int a, int b, int c, bool atras) => m.Manga && m.Tela && !atras && Voltear(m, a, b, c, false);
        /// Vuelos del hombro cercano: van por delante del brazo.
        public bool Sobre(Malla m, int a, int b, int c) => m.Vuelo && m.v[a].x < -.1f && m.v[b].x < -.1f && m.v[c].x < -.1f && m.v[a].y > 1.24f && m.v[b].y > 1.24f && m.v[c].y > 1.24f;
        /// Bustos con la manga incluida (kimono): la tela se corta en la sisa y lo que cae sobre el brazo se trata como manga, cosida al resto.
        public static List<Malla> Partir(Malla m, bool hayMangas)
        {
            var o = new List<Malla> { m }; if (m.Manga || !m.Tela || hayMangas || !m.v.Any(v => Mathf.Abs(v.x) > .24f && v.y > 1.12f && v.y < 1.27f)) return o; const float Sisa = .168f;
            if (m.v.Any(v => v.y < 1f)) return o;      // es una falda
            var partes = new Malla[3]; var mapa = new Dictionary<int, int>[3]; for (int k = 0; k < 3; k++) { partes[k] = new Malla { Tela = true, Manga = k > 0, tri = new List<int>[m.tri.Length] }; for (int s = 0; s < m.tri.Length; s++) partes[k].tri[s] = new List<int>(); mapa[k] = new Dictionary<int, int>(); }
            var med = new Dictionary<(int, int, int), int>(); Malla w = new Malla { v = new List<Vector3>(m.v), n = new List<Vector3>(m.n), tan = new List<Vector4>(m.tan), col = new List<Color>(m.col) }; for (int u = 0; u < 4; u++) w.uv[u] = new List<Vector4>(m.uv[u]);
            int Corta(int a, int b, int l) { var k = (Math.Min(a, b), Math.Max(a, b), l); if (med.TryGetValue(k, out int i)) return i; float f = (l * Sisa - w.v[a].x) / (w.v[b].x - w.v[a].x); i = w.v.Count; med[k] = i; w.v.Add(Vector3.Lerp(w.v[a], w.v[b], f)); w.n.Add(Vector3.Lerp(w.n[a], w.n[b], f).normalized); if (w.tan.Count > 0) { var t = Vector4.Lerp(w.tan[a], w.tan[b], f); t.w = w.tan[a].w; w.tan.Add(t); } if (w.col.Count > 0) w.col.Add(Color.Lerp(w.col[a], w.col[b], f)); for (int u = 0; u < 4; u++) if (w.uv[u].Count > 0) w.uv[u].Add(Vector4.Lerp(w.uv[u][a], w.uv[u][b], f)); return i; }
            int Va(int k, int i) { if (mapa[k].TryGetValue(i, out int j)) return j; var p = partes[k]; j = p.v.Count; mapa[k][i] = j; p.v.Add(w.v[i]); p.n.Add(w.n[i]); if (w.tan.Count > 0) p.tan.Add(w.tan[i]); if (w.col.Count > 0) p.col.Add(w.col[i]); for (int u = 0; u < 4; u++) if (w.uv[u].Count > 0) p.uv[u].Add(w.uv[u][i]); return j; }
            for (int s = 0; s < m.tri.Length; s++)
            {
                var t = new List<int>(m.tri[s]);
                foreach (int l in new[] { -1, 1 })
                {
                    var r = new List<int>(); for (int i = 0; i < t.Count; i += 3)
                    {
                        int solo = -1, fu = 0; for (int e = 0; e < 3; e++) if (w.v[t[i + e]].x * l > Sisa) fu++; if (fu == 0 || fu == 3) { r.Add(t[i]); r.Add(t[i + 1]); r.Add(t[i + 2]); continue; }
                        for (int e = 0; e < 3; e++) if (w.v[t[i + e]].x * l > Sisa == (fu == 1)) solo = e; int a = t[i + solo], b = t[i + (solo + 1) % 3], c = t[i + (solo + 2) % 3], ab = Corta(a, b, l), ac = Corta(a, c, l); r.AddRange(new[] { a, ab, ac, ab, b, c, ab, c, ac });
                    }
                    t = r;
                }
                for (int i = 0; i < t.Count; i += 3) { float x = (w.v[t[i]].x + w.v[t[i + 1]].x + w.v[t[i + 2]].x) / 3f; int k = Mathf.Abs(x) > Sisa ? x < 0f ? 1 : 2 : 0; for (int e = 0; e < 3; e++) partes[k].tri[s].Add(Va(k, t[i + e])); }
            }
            o.Clear(); foreach (var p in partes) if (p.v.Count > 0) o.Add(p); return o;
        }
        public static int Grupo(bool manga, float x) => !manga ? 0 : x < 0 ? 1 : 2;

        public void Posar(Malla m)
        {
            int N = m.v.Count; m.Q = new Vector3[N]; m.NN = new Vector3[N]; m.TT = new Vector4[m.tan.Count]; m.Prof = new float[N]; m.Lg = new float[N];
            System.Threading.Tasks.Parallel.For(0, N, i =>
            {
                bool q = m.Manga && !(m.cos.Count > 0 && m.cos[i]); m.Q[i] = m.Tela ? Huesos(m.v[i], q) : Llevar(m.v[i], q); Jac(m.v[i], q, out var a, out var b, out var c); var n = m.n[i];
                var h = Vector3.Cross(b, c) * n.x + Vector3.Cross(c, a) * n.y + Vector3.Cross(a, b) * n.z; float det = Vector3.Dot(a, Vector3.Cross(b, c)); m.NN[i] = (det < 0 ? -h : h).normalized; if (!m.Tela) m.Q[i].z += 20f;      // el adorno va cosido por encima
                if (m.TT.Length > i) { var t = m.tan[i]; var w = (a * t.x + b * t.y + c * t.z).normalized; m.TT[i] = new Vector4(w.x, w.y, w.z, t.w); }
                if (m.Manga) { var br = De(m.v[i]); m.Lg[i] = Largo(br, EnManga(m.v[i], br).x); m.Prof[i] = Hondo(br, m.Q[i], m.Lg[i]); }
            });
        }

        readonly Dictionary<Vector3Int, List<(Vector3 r, Vector3 d, bool mg)>> retoque = new Dictionary<Vector3Int, List<(Vector3, Vector3, bool)>>();
        public void Vestir(List<Malla> telas)
        {
            foreach (var m in telas) m.Vuelo = !m.Manga && m.v.Any(q => q.y > 1.3f && Mathf.Abs(q.x) > .21f || q.y > 1.525f && Mathf.Abs(q.x) > .155f);   // una chaqueta comun llega a .205 y 1.51
            vuelos = telas.Any(m => m.Vuelo);
            // en las costuras, las normales de los panos vecinos se promedian para que el redondeo no abra rendijas
            var junta = new Dictionary<Vector3Int, Vector3>(); Vector3Int K(Vector3 q) => Vector3Int.RoundToInt(q * 500f);
            foreach (var m in telas) for (int i = 0; i < m.v.Count; i++) { var k = K(m.v[i]); junta.TryGetValue(k, out var n); junta[k] = n + m.n[i]; }
            foreach (var m in telas) for (int i = 0; i < m.v.Count; i++) { var n = junta[K(m.v[i])].normalized; if (Vector3.Dot(n, m.n[i]) > .35f) m.n[i] = n; }
            var zs = telas.Where(x => x.Manga).SelectMany(x => x.v).Where(q => Mathf.Abs(q.x) < .21f).Select(q => q.z).ToList(); Z0 = zs.Count > 0 ? (zs.Min() + zs.Max()) / 2f : 0f;
            var torso = new HashSet<Vector3Int>(telas.Where(x => !x.Manga).SelectMany(x => x.v).Select(K)); var mang = new HashSet<Vector3Int>(telas.Where(x => x.Manga).SelectMany(x => x.v).Select(K));
            foreach (var m in telas) { var otros = m.Manga ? torso : mang; foreach (var q in m.v) m.cos.Add(otros.Contains(K(q))); for (int k = 0; k < 2; k++) Dividir(m, .7f); }
            Hombros(telas); foreach (var b in brazos) { var ms = telas.Where(x => x.Manga && x.v.Count > 0 && (x.v[0].x < 0) == (b.Lado < 0)).ToList(); if (ms.Count > 0) Medir(b, ms); else b.Ra = null; }
            foreach (var m in telas) Posar(m);
            panos.Clear(); foreach (var m in telas) for (int i = 0; i < m.v.Count; i++) { var c = CeldaP(m.v[i]); panos.TryGetValue(c, out var q); q.n += m.NN[i]; q.k++; if (m.Manga) q.mg++; panos[c] = q; }
            System.Threading.Tasks.Parallel.ForEach(brazos, b => { var ms = telas.Where(x => x.Manga && x.v.Count > 0 && (x.v[0].x < 0) == (b.Lado < 0)).ToList(); if (ms.Count > 0) Caer(ms, b); });
            var q0 = telas.ConvertAll(m => (Vector3[])m.Q.Clone()); Emparejar(telas);
            retoque.Clear(); for (int k = 0; k < telas.Count; k++) for (int i = 0; i < telas[k].v.Count; i++) { var c = Celda(telas[k].v[i]); if (!retoque.TryGetValue(c, out var l)) retoque[c] = l = new List<(Vector3, Vector3, bool)>(); l.Add((telas[k].v[i], telas[k].Q[i] - q0[k][i], telas[k].Manga)); }
            // donde dos panos se pisan, el de mas abajo (el puno) va encima
            foreach (var b in brazos) { int orden = 0; foreach (var m in telas.Where(x => x.Manga && x.v.Count > 0 && (x.v[0].x < 0) == (b.Lado < 0)).OrderBy(x => x.v.Average(q => EnManga(q, b).x))) { for (int i = 0; i < m.Q.Length; i++) m.Q[i].z += orden * 6f; orden++; } }
        }

        /// Los hombros del vestido se apoyan en los hombros dibujados, tenga el corte que tenga.
        void Hombros(List<Malla> telas)
        {
            baja = null; int n = hombro.Length; const int P = 8; var alto = new float[n / P + 1]; for (int i = 0; i < alto.Length; i++) alto[i] = 1e9f;
            foreach (var m in telas) if (!m.Manga) foreach (var q in m.v) { var t = Torso(q); int i = (int)t.x / P; if (i >= 0 && i < alto.Length) alto[i] = Mathf.Min(alto[i], t.y); }
            var d = new float[n]; for (int x = 0; x < n; x++) { if (hombro[x] < 0f || hombro[x] > 1150f || x > cu0 - 45 && x < cu1 + 45) continue; float a = alto[x / P]; if (a > 1e8f) continue; float s = hombro[x] - 1f - a; d[x] = s <= -44f ? 0f : s < -22f ? -44f - s : s < 52f ? s : Mathf.Max(0f, 52f - (s - 52f) * 3f);   /* lo que sube mucho mas es un adorno parado (vuelo, cuello), no el hombro */ }
            var o = new float[n]; const int R = 34; for (int x = 0; x < n; x++) { if (hombro[x] < 0f) continue; float s = 0f, c = 0f; for (int k = -R; k <= R; k++) { int j = x + k; if (j < 0 || j >= n || alto[j / P] > 1e8f) continue; float w = 1f - Mathf.Abs(k) / (R + 1f); s += d[j] * w; c += w; } o[x] = c > 0f ? s / c : 0f; }
            baja = o;
        }

        // ---------- lineas continuas
        /// Une los puntos repetidos de todas las piezas, para mover juntos los dos lados de una costura.
        static (int[][] id, int n) Unir(List<Malla> ts)
        {
            var d = new Dictionary<Vector3Int, int>(); var o = new int[ts.Count][]; for (int k = 0; k < ts.Count; k++) { var v = ts[k].v; o[k] = new int[v.Count]; for (int i = 0; i < v.Count; i++) { var c = Vector3Int.RoundToInt(v[i] * 2000f); if (!d.TryGetValue(c, out int j)) d[c] = j = d.Count; o[k][i] = j; } } return (o, d.Count);
        }
        /// Los modelos tienen pocos poligonos: en grande, cada borde y cada costura se ve quebrado. Aca se vuelven curvas continuas, sin tocar las esquinas de verdad.
        void Emparejar(List<Malla> ts)
        {
            var (id, n) = Unir(ts); var p = new Vector3[n]; var c = new float[n]; var r = new Vector3[n]; var vec = new Dictionary<int, HashSet<int>>(); var lados = new List<long>();
            var cus = new Dictionary<long, int>[ts.Count]; System.Threading.Tasks.Parallel.For(0, ts.Count, k => { var cu = new Dictionary<long, int>(); foreach (var t in ts[k].tri) for (int i = 0; i < t.Count; i += 3) for (int e = 0; e < 3; e++) { int a = id[k][t[i + e]], b = id[k][t[i + (e + 1) % 3]]; if (a == b) continue; long l = a < b ? ((long)a << 32) | (uint)b : ((long)b << 32) | (uint)a; cu.TryGetValue(l, out int x); cu[l] = x + 1; } cus[k] = cu; });
            for (int k = 0; k < ts.Count; k++)
            {
                var m = ts[k]; for (int i = 0; i < id[k].Length; i++) { p[id[k][i]] += m.Q[i]; c[id[k][i]]++; r[id[k][i]] = m.v[i]; }
                var cu = cus[k]; lados.AddRange(cu.Keys);
                foreach (var q in cu) if (q.Value == 1) { int a = (int)(q.Key >> 32), b = (int)(q.Key & 0xffffffff); if (!vec.TryGetValue(a, out var h)) vec[a] = h = new HashSet<int>(); h.Add(b); if (!vec.TryGetValue(b, out h)) vec[b] = h = new HashSet<int>(); h.Add(a); }
            }
            for (int i = 0; i < n; i++) p[i] /= c[i]; var p0 = (Vector3[])p.Clone(); var mov = new List<(int i, int a, int b)>(); var quieto = new bool[n];
            int Paso(int de, int en) { if (!vec.TryGetValue(en, out var h) || h.Count != 2) return -1; foreach (var q in h) if (q != de) return q; return -1; }
            foreach (var q in vec)
            {
                quieto[q.Key] = true; if (q.Value.Count != 2) continue; var e = q.Value.ToArray(); int a = e[0], b = e[1], pa = q.Key, pb = q.Key;
                for (int k = 0; k < 3; k++) { int x = Paso(pa, a); if (x < 0) break; pa = a; a = x; } for (int k = 0; k < 3; k++) { int x = Paso(pb, b); if (x < 0) break; pb = b; b = x; }      // el angulo se mide de lejos: una esquina de verdad gira mucho
                if (Vector3.Dot((r[q.Key] - r[a]).normalized, (r[b] - r[q.Key]).normalized) > .45f) mov.Add((q.Key, e[0], e[1]));
            }
            var s = new Vector3[mov.Count]; for (int it = 0; it < 70; it++) { float f = (it & 1) == 0 ? .55f : -.565f; for (int k = 0; k < s.Length; k++) { var (i, a, b) = mov[k]; s[k] = ((p[a] + p[b]) * .5f - p[i]) * f; } for (int k = 0; k < s.Length; k++) p[mov[k].i] += s[k]; }
            // el interior acompana
            var d = new Vector3[n]; for (int i = 0; i < n; i++) if (quieto[i]) d[i] = p[i] - p0[i]; var li = lados.Select(l => ((int)(l >> 32), (int)(l & 0xffffffff))).ToArray(); var u = new Vector3[n]; var w = new float[n];
            for (int it = 0; it < 14; it++) { Array.Clear(u, 0, n); Array.Clear(w, 0, n); foreach (var (a, b) in li) { u[a] += d[b]; u[b] += d[a]; w[a]++; w[b]++; } for (int i = 0; i < n; i++) if (!quieto[i] && w[i] > 0f) d[i] = u[i] / w[i]; }
            for (int k = 0; k < ts.Count; k++) for (int i = 0; i < id[k].Length; i++) ts[k].Q[i] += d[id[k][i]];
        }
        // ---------- caida de la tela (pixeles; y hacia abajo, z hacia la camara)
        public static int Pasos = 160; public static float Peso = .12f, Forma = .03f, Comprime = .12f, Cuerpo = .15f, Aire = 6f;

        /// La manga cae como tela: los hilos no se estiran, pesa un poco y se apoya en el brazo dibujado.
        void Caer(List<Malla> ms, Brazo b)
        {
            var id = new Dictionary<Vector3Int, int>(); var gs = new List<int[]>(); var r = new List<Vector3>();
            foreach (var m in ms) { var q = new int[m.v.Count]; for (int i = 0; i < q.Length; i++) { var k = Vector3Int.RoundToInt(m.v[i] * 2000f); if (!id.TryGetValue(k, out q[i])) { q[i] = r.Count; id[k] = q[i]; r.Add(m.v[i]); } } gs.Add(q); }
            int G = r.Count; var skin = new Vector3[G]; var fijo = new bool[G]; var br = new Vector3[G]; var T = new float[G]; var forma = new float[G];
            for (int k = 0; k < ms.Count; k++) for (int i = 0; i < gs[k].Length; i++) { int j = gs[k][i]; skin[j] = ms[k].Q[i]; fijo[j] |= ms[k].cos[i]; }
            for (int i = 0; i < G; i++) { br[i] = EnManga(r[i], b); skin[i] = EnBrazo(br[i], b); T[i] = Largo(b, br[i].x); }
            const float al = .07f; var raw = (Vector3[])skin.Clone(); var fs = Enumerable.Range(0, G).Where(i => fijo[i]).ToArray(); var fr = fs.Select(i => Torso(r[i]) + (Vector3)b.Sube * Suave((b.Tip - r[i].y) / Mathf.Max(.02f, b.Tip - b.Axi)) - raw[i]).ToArray();
            // la costura manda: lo que difiere de la forma se reparte en los primeros centimetros
            if (fs.Length > 0) for (int i = 0; i < G; i++) { float dm = 1e9f, w = 0f; var v = Vector3.zero; for (int k = 0; k < fs.Length; k++) { float d = (r[fs[k]] - r[i]).sqrMagnitude; dm = Mathf.Min(dm, d); float q = 1f / (d * d + 1e-9f); v += fr[k] * q; w += q; } skin[i] += v / w * (1f - Suave(Mathf.Sqrt(dm) / al)); }
            for (int i = 0; i < G; i++) forma[i] = Mathf.Lerp(.22f, .05f, b.Suelta * Suave((br[i].x - .06f) / .1f));      // la abombada o ajustada conserva su forma; la suelta cae
            float Hebra(int i, int j)
            {
                var d = br[i] - br[j]; float t = .5f * (br[i].x + br[j].x), st = (Largo(b, t + .01f) - Largo(b, t - .01f)) / .02f, k = En(b, .5f * (T[i] + T[j])).K; return Mathf.Sqrt(d.x * d.x * st * st + (d.y * d.y + d.z * d.z) * k * k);
            }
            // hilos: los lados de los triangulos, y los puntos opuestos de cada par de triangulos para que la tela tenga cuerpo
            var lados = new Dictionary<long, int>(); var ha = new List<int>(); var hb = new List<int>(); var hl = new List<float>(); var ca = new List<int>(); var cb = new List<int>(); var cl = new List<float>();
            for (int k = 0; k < ms.Count; k++) foreach (var t in ms[k].tri) for (int i = 0; i < t.Count; i += 3) for (int e = 0; e < 3; e++)
            {
                int a = gs[k][t[i + e]], c = gs[k][t[i + (e + 1) % 3]], o = gs[k][t[i + (e + 2) % 3]]; if (a == c) continue; long l = a < c ? ((long)a << 32) | (uint)c : ((long)c << 32) | (uint)a;
                if (lados.TryGetValue(l, out int x)) { if (x != o) { ca.Add(x); cb.Add(o); cl.Add(Hebra(x, o)); } } else { lados[l] = o; ha.Add(a); hb.Add(c); hl.Add(Hebra(a, c)); }
            }
            var p = (Vector3[])skin.Clone(); int nh = ha.Count, nc = ca.Count;
            void Hilo(int i, int j, float l, float corto, float largo)
            {
                float wi = fijo[i] ? 0f : 1f, wj = fijo[j] ? 0f : 1f, w = wi + wj; if (w == 0f) return; float dx = p[j].x - p[i].x, dy = p[j].y - p[i].y, dz = p[j].z - p[i].z, d = Mathf.Sqrt(dx * dx + dy * dy + dz * dz); if (d < 1e-4f) return;
                float f = (d - l) / d / w * (d < l ? corto : largo); p[i].x += dx * f * wi; p[i].y += dy * f * wi; p[i].z += dz * f * wi; p[j].x -= dx * f * wj; p[j].y -= dy * f * wj; p[j].z -= dz * f * wj;
            }
            for (int it = 0; it < Pasos; it++)
            {
                for (int i = 0; i < G; i++) if (!fijo[i]) { p[i].y += Peso * b.Suelta; p[i] += (skin[i] - p[i]) * forma[i]; }
                if ((it & 1) == 0) for (int i = 0; i < nh; i++) Hilo(ha[i], hb[i], hl[i], Comprime, .9f); else for (int i = nh - 1; i >= 0; i--) Hilo(ha[i], hb[i], hl[i], Comprime, .9f);
                for (int i = 0; i < nc; i++) Hilo(ca[i], cb[i], cl[i], Cuerpo, 0f);
                for (int i = 0; i < G; i++)
                {
                    // donde quedo, a lo largo del brazo
                    var c = En(b, T[i]); for (int k = 0; k < 2; k++) { float ds = (p[i].x - c.X) * -c.Ny * b.Lado + (p[i].y - c.Y) * c.Nx * b.Lado; T[i] = Mathf.Clamp(T[i] + Mathf.Clamp(ds, -12f, 12f), b.f[0][0], b.f[b.f.Length - 1][0]); c = En(b, T[i]); }
                    if (fijo[i] || T[i] < 20f) continue;
                    float n = (p[i].x - c.X) * c.Nx + (p[i].y - c.Y) * c.Ny, z = p[i].z - c.Z, rn = (n > 0 ? c.Ro : c.Ri) + Aire, rz = .5f * (c.Ro + c.Ri) + Aire, q = Mathf.Sqrt(n * n / (rn * rn) + z * z / (rz * rz)); 
                    // por dentro la manga queda apretada entre el brazo y el torso
                    float tope = c.Ri + Aire + 8f + (b.Lado < 0 ? 70f * b.Globo : 0f); if (n < -tope && T[i] < b.Le * 1.05f) { float m = -tope + (n + tope) * Mathf.Lerp(1f, .4f, Suave((T[i] - 40f) / 60f) * (1f - Suave((T[i] - b.Le * .8f) / (b.Le * .25f)))); p[i].x += c.Nx * (m - n); p[i].y += c.Ny * (m - n); n = m; }
                    if (q >= 1f) continue;
                    // se aparta hacia adelante o hacia atras: empujarla de lado cambiaria el contorno de la manga
                    if (Mathf.Abs(n) < rn * .9f) { float zn = rz * Mathf.Sqrt(1f - n * n / (rn * rn)); p[i].z += (Mathf.Sign(Mathf.Abs(z) > 2f ? z : -br[i].z * -1f) * zn - z) * Suave((T[i] - 20f) / 70f); continue; }
                    float s = Suave((T[i] - 20f) / 70f); if (q < .05f) { p[i].z += rz * s * (br[i].z < 0 ? -1f : 1f); continue; } float e = (1f / q - 1f) * s; p[i].x += c.Nx * n * e; p[i].y += c.Ny * n * e; p[i].z += z * e;
                }
            }
            Planchar(p, fijo, ha, hb, hl);
            // normales de la tela ya caida, siempre hacia afuera del brazo
            var nor = new Vector3[G]; var w3 = new Vector3[G]; for (int i = 0; i < G; i++) w3[i] = Mundo(p[i]);
            for (int k = 0; k < ms.Count; k++) foreach (var t in ms[k].tri) for (int i = 0; i < t.Count; i += 3)
            {
                int a = gs[k][t[i]], c = gs[k][t[i + 1]], d = gs[k][t[i + 2]]; var x = Vector3.Cross(w3[c] - w3[a], w3[d] - w3[a]); var m = (p[a] + p[c] + p[d]) / 3f; var co = En(b, (T[a] + T[c] + T[d]) / 3f);
                if (x.x * (m.x - co.X) - x.y * (m.y - co.Y) - x.z * (m.z - co.Z) < 0f) x = -x; nor[a] += x; nor[c] += x; nor[d] += x;
            }
            for (int k = 0; k < ms.Count; k++) { var m = ms[k]; for (int i = 0; i < m.v.Count; i++) { int j = gs[k][i]; m.Q[i] = p[j]; m.Prof[i] = Hondo(b, p[j], T[j]); m.Lg[i] = T[j]; 
                // luz: la redondez original de la manga, con un poco de los pliegues nuevos
                var c = En(b, Mathf.Max(T[j], 60f)); var g = Giro(m.n[i], b.Lado).normalized; float ax = -c.Ny * b.Lado, ay = c.Nx * b.Lado; m.NN[i] = (new Vector3(ax * g.x + c.Nx * g.y, -(ay * g.x + c.Ny * g.y), -g.z) + nor[j].normalized * .3f).normalized; } }
            var te = new Tela { r = r.ToArray(), skin = raw, p = p, celdas = new Dictionary<Vector3Int, List<int>>() }; for (int i = 0; i < G; i++) { var k = Celda(r[i]); if (!te.celdas.TryGetValue(k, out var l)) te.celdas[k] = l = new List<int>(); l.Add(i); } b.T = te;
        }

        /// Donde sobra tela y se arruga en un nudo, se alisa.
        static void Planchar(Vector3[] p, bool[] fijo, List<int> ha, List<int> hb, List<float> hl)
        {
            int G = p.Length, nh = ha.Count; var w = new float[G]; var t = new float[G]; for (int i = 0; i < nh; i++) { float e = 1f - (p[ha[i]] - p[hb[i]]).magnitude / Mathf.Max(hl[i], 1e-3f); e = Mathf.Max(e, 0f) * hl[i]; w[ha[i]] += e; w[hb[i]] += e; t[ha[i]] += hl[i]; t[hb[i]] += hl[i]; }
            for (int i = 0; i < G; i++) w[i] = Suave((w[i] / Mathf.Max(t[i], 1e-3f) - .12f) / .2f);
            var s = new Vector3[G]; var c = new float[G]; var e2 = new float[G];
            for (int it = 0; it < 4; it++) { for (int i = 0; i < G; i++) { e2[i] = w[i]; c[i] = 1f; } for (int i = 0; i < nh; i++) { int a = ha[i], b = hb[i]; e2[a] += w[b]; c[a]++; e2[b] += w[a]; c[b]++; } for (int i = 0; i < G; i++) w[i] = Mathf.Max(w[i], e2[i] / c[i]); }
            for (int it = 0; it < 40; it++)
            {
                Array.Clear(s, 0, G); Array.Clear(c, 0, G); for (int i = 0; i < nh; i++) { int a = ha[i], b = hb[i]; s[a] += p[b]; s[b] += p[a]; c[a]++; c[b]++; }
                for (int i = 0; i < G; i++) if (!fijo[i] && c[i] > 0f) p[i] += (s[i] / c[i] - p[i]) * .6f * w[i];
            }
        }
        /// Divide cada triangulo y redondea: la malla del juego es de pocos poligonos y en un dibujo grande se le notan las esquinas.
        static void Dividir(Malla m, float r)
        {
            var med = new Dictionary<long, int>();
            int Medio(int a, int b)
            {
                long k = a < b ? ((long)a << 32) | (uint)b : ((long)b << 32) | (uint)a; if (med.TryGetValue(k, out var i)) return i;
                Vector3 p = m.v[a], q = m.v[b], c = (p + q) * .5f; var s = (c - Vector3.Dot(c - p, m.n[a]) * m.n[a] + c - Vector3.Dot(c - q, m.n[b]) * m.n[b]) * .5f; bool co = m.cos.Count > 0 && m.cos[a] && m.cos[b]; if (m.cos.Count > 0) m.cos.Add(co); if (!co && Vector3.Dot(m.n[a], m.n[b]) > .3f) c = Vector3.Lerp(c, s, r);
                i = m.v.Count; m.v.Add(c); m.n.Add((m.n[a] + m.n[b]).normalized); if (m.tan.Count > 0) { var w = (m.tan[a] + m.tan[b]) * .5f; w.w = m.tan[a].w; m.tan.Add(w); } foreach (var u in m.uv) if (u.Count > 0) u.Add((u[a] + u[b]) * .5f); if (m.col.Count > 0) m.col.Add((m.col[a] + m.col[b]) * .5f);
                med[k] = i; return i;
            }
            for (int s = 0; s < m.tri.Length; s++) { var t = m.tri[s]; var o = new List<int>(t.Count * 4); for (int i = 0; i < t.Count; i += 3) { int a = t[i], b = t[i + 1], c = t[i + 2], d = Medio(a, b), e = Medio(b, c), f = Medio(c, a); o.AddRange(new[] { a, d, f, d, b, e, f, e, c, d, e, f }); } m.tri[s] = o; }
        }
    }
}
