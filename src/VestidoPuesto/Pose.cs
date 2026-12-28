using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace VestidoPuesto
{
    /// Lee el vestido del juego, lo pasa por Ajuste y deja copias listas para fotografiar por capas.
    class Pose
    {
        readonly Ajuste aj; public Pose(byte[] tablas, float grados, Reglas r) => aj = new Ajuste(tablas, grados, r);
        public class Clon { public GameObject Go; public string Capa; public bool Ajena; }
        public List<Clon> Clones = new List<Clon>();
        public static readonly string[] Nombres = { "torso_f", "torso_b", "izq_f", "izq_b", "der_f", "der_b", "torso_s", "izq_a", "der_a" };
        /// Copias del material sin el oscurecido de la tela vista de canto (es lo que dejaba manchas dentadas).
        static readonly Dictionary<Material, Material> _planos = new Dictionary<Material, Material>();
        static Material[] Planos(Material[] ms) => ms.Select(m => { if (!m || !m.HasProperty("_BackFaceBrightness")) return m; if (!_planos.TryGetValue(m, out var c) || !c) { c = new Material(m); c.SetFloat("_BackFaceBrightness", 1f); _planos[m] = c; } return c; }).ToArray();
        const float Plano = .08f;   /* la profundidad se aplasta: el material oscurece los triangulos vistos de canto */
        static Malla Leer(MeshFilter f, Vector3 lejos)
        {
            var me = f.sharedMesh; var o = new Malla(); var M = f.transform.localToWorldMatrix; me.GetVertices(o.v); me.GetNormals(o.n); me.GetTangents(o.tan); for (int k = 0; k < 4; k++) me.GetUVs(k, o.uv[k]); me.GetColors(o.col);
            if (o.n.Count != o.v.Count) { o.n.Clear(); foreach (var _ in o.v) o.n.Add(Vector3.back); }
            for (int i = 0; i < o.v.Count; i++) { o.v[i] = M.MultiplyPoint3x4(o.v[i]) - lejos; o.n[i] = M.MultiplyVector(o.n[i]).normalized; if (o.tan.Count > i) { var w = M.MultiplyVector(o.tan[i]).normalized; o.tan[i] = new Vector4(w.x, w.y, w.z, o.tan[i].w); } }
            o.tri = new List<int>[me.subMeshCount]; for (int s = 0; s < me.subMeshCount; s++) { o.tri[s] = new List<int>(); if (me.GetTopology(s) == MeshTopology.Triangles) me.GetTriangles(o.tri[s], s); }
            return o;
        }
        void Crear(Renderer r, Malla m, Vector3 lejos)
        {
            int N = m.v.Count; var v = new Vector3[N]; for (int i = 0; i < N; i++) { v[i] = Ajuste.Mundo(m.Q[i]); v[i].z *= Plano; }
            for (int vez = 0; vez < 18; vez++)
            {
                int capa = vez % 9; bool pliegue = vez > 8, atras = capa < 6 && capa % 2 == 1; if (pliegue && (!m.Manga || !m.Tela || atras || capa == 6)) continue;
                var sub = new List<int>[m.tri.Length]; int hay = 0; if (capa == 6 && !m.Vuelo) continue;
                for (int s = 0; s < sub.Length; s++) { sub[s] = new List<int>(); var t = m.tri[s]; for (int i = 0; i < t.Count; i += 3) { if (capa == 6 ? !aj.Sobre(m, t[i], t[i + 1], t[i + 2]) : aj.Capa(m, t[i], t[i + 1], t[i + 2]) != capa) continue; if (capa != 6 && aj.Plegada(m, t[i], t[i + 1], t[i + 2], atras) != pliegue) continue; bool g = aj.Voltear(m, t[i], t[i + 1], t[i + 2], atras); sub[s].Add(t[i]); sub[s].Add(t[g ? i + 2 : i + 1]); sub[s].Add(t[g ? i + 1 : i + 2]); hay++; } }
                if (hay == 0) continue;
                var nn = new Vector3[N]; for (int i = 0; i < N; i++) nn[i] = Vector3.back;      // de frente: la foto da solo el color, la sombra la pone Pincel
                var me = new Mesh { indexFormat = UnityEngine.Rendering.IndexFormat.UInt32 }; me.SetVertices(v); me.SetNormals(nn); if (m.TT.Length == N) me.SetTangents(m.TT); for (int k = 0; k < 4; k++) if (m.uv[k].Count == N) me.SetUVs(k, m.uv[k]); if (m.col.Count == N) me.SetColors(m.col);
                me.subMeshCount = sub.Length; for (int s = 0; s < sub.Length; s++) me.SetTriangles(sub[s], s); me.RecalculateBounds();
                var go = new GameObject("VestidoPuesto.Pose") { layer = r.gameObject.layer }; go.transform.position = lejos + (pliegue ? new Vector3(0f, 0f, .06f) : Vector3.zero); go.AddComponent<MeshFilter>().sharedMesh = me; var mr = go.AddComponent<MeshRenderer>(); mr.sharedMaterials = Planos(r.sharedMaterials); mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off; mr.receiveShadows = false; var pb = new MaterialPropertyBlock(); if (r.HasPropertyBlock()) { r.GetPropertyBlock(pb); mr.SetPropertyBlock(pb); } mr.enabled = false;
                Clones.Add(new Clon { Go = go, Capa = Nombres[capa] });
            }
        }
        /// Botones y piezas duras: se mueven y giran enteros, sin deformarse.
        void Duro(MeshRenderer r, MeshFilter f, bool mg, Vector3 lejos)
        {
            var c = r.bounds.center - lejos; mg = aj.DeManga(new[] { c }, mg); aj.Jac(c, mg, out var a, out var b, out var d); var fw = -d.normalized; var up = (b - Vector3.Dot(b, fw) * fw).normalized; var R = Quaternion.LookRotation(-fw, up); float e = Mathf.Pow(Mathf.Abs(Vector3.Dot(a, Vector3.Cross(b, d))), 1f / 3f);
            bool atras = mg ? aj.AtrasManga(c) : aj.AtrasTorso(c, false, 0f); int grupo = Ajuste.Grupo(mg, c.x);
            var go = new GameObject("VestidoPuesto.Duro") { layer = r.gameObject.layer }; go.transform.rotation = R * f.transform.rotation; go.transform.localScale = f.transform.lossyScale * e; go.AddComponent<MeshFilter>().sharedMesh = f.sharedMesh; var mr = go.AddComponent<MeshRenderer>(); mr.sharedMaterials = Planos(r.sharedMaterials); mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off; var fc = Ajuste.Mundo(aj.Llevar(c, mg)); fc.z *= Plano; go.transform.position = lejos + fc + R * ((f.transform.position - lejos - c) * e) + Vector3.back * .004f; mr.enabled = false;
            Clones.Add(new Clon { Go = go, Capa = Nombres[grupo * 2 + (atras ? 1 : 0)], Ajena = true });
        }
        /// El calculo va en segundo plano (Ajuste no toca el juego) y solo leer y crear los modelos usa el hilo del juego: asi no se congela la pantalla.
        public System.Collections.IEnumerator Armar(Fotografo.Sesion s, Vector3 lejos, Func<AccessoryItem, bool> enManga)
        {
            var telas = new List<(Renderer r, Malla m)>(); var todas = new List<Malla>();
            bool hay = s.Vestido.PanelPieces.Any(p => p && p.MannequinObj && p.garmentComponent.type == GarmentComponent.Type.Sleeve);
            foreach (var p in s.Vestido.PanelPieces)
            {
                if (!p || !p.MannequinObj) continue; var r = p.MannequinObj.GetComponent<Renderer>(); if (!r || !r.enabled || !p.MannequinObj.activeInHierarchy) continue;
                var m = Leer(p.MannequinMeshFilter, lejos); m.Tela = true; m.Manga = p.garmentComponent.type == GarmentComponent.Type.Sleeve; foreach (var q in Ajuste.Partir(m, hay)) telas.Add((r, q));
            }
            var adornos = new List<(Renderer r, Malla m, bool mg)>(); var duros = new List<(MeshRenderer, MeshFilter, bool)>();
            foreach (var a in s.Vestido.AccessoryItems)
            {
                if (!a) continue; bool mg = enManga(a);
                foreach (var r in a.GetComponentsInChildren<MeshRenderer>(true))
                {
                    var f = r.GetComponent<MeshFilter>(); if (!f || !f.sharedMesh || !r.gameObject.activeInHierarchy) continue;
                    if (f.sharedMesh.isReadable) { adornos.Add((r, Leer(f, lejos), mg)); } else duros.Add((r, f, mg));
                }
            }
            yield return null;
            var calculo = System.Threading.Tasks.Task.Run(() => { aj.Vestir(telas.ConvertAll(x => x.m)); foreach (var (_, m, mg) in adornos) { m.Manga = aj.DeManga(m.v, mg); aj.Posar(m); } });
            while (!calculo.IsCompleted) yield return null; if (calculo.IsFaulted) throw calculo.Exception;
            foreach (var x in telas) todas.Add(x.m); foreach (var x in adornos) todas.Add(x.m); Luces = System.Threading.Tasks.Task.Run(() => Pincel.Luces(aj, todas));
            int hechas = 0; foreach (var (r, m) in telas) { if (r) Crear(r, m, lejos); if (++hechas % 4 == 0) yield return null; }
            foreach (var (r, m, _) in adornos) { if (r) Crear(r, m, lejos); if (++hechas % 4 == 0) yield return null; }
            foreach (var (r, f, mg) in duros) if (r) Duro(r, f, mg, lejos);
        }
        public System.Threading.Tasks.Task<Dictionary<string, float[]>> Luces;
        public void Cerrar() { foreach (var c in Clones) if (c.Go) { if (!c.Ajena) UnityEngine.Object.Destroy(c.Go.GetComponent<MeshFilter>().sharedMesh); UnityEngine.Object.Destroy(c.Go); } Clones.Clear(); }
    }
}
