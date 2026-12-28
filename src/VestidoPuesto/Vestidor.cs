using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Framework;
using HarmonyLib;
using UnityEngine;
using UnityEngine.UI;

namespace VestidoPuesto
{
    /// Decide que vestido lleva cada clienta y cambia su ilustracion durante el dialogo.
    class Vestidor : MonoBehaviour
    {
        internal static Vestidor Yo;
        const float EsperaMaxima = 8f;

        class Trabajo
        {
            public CharacterDefinition Quien; public DressState Vestido; public string Id; public Image Imagen;
            public string Cara; public bool Terminado, Oculta; public float Desde; public Sprite Ultima;
            public readonly Dictionary<string, Sprite> Listas = new Dictionary<string, Sprite>();
        }
        Trabajo _t; Material _magenta;
        internal static (DressState vestido, string id)? Forzado;      // solo lo usa el probador
        internal static bool Lista => Yo && Yo._t != null && Yo._t.Listas.ContainsKey(Yo._t.Cara);

        void Awake() => Yo = this;

        /// El vestido que le estas entregando ahora, o el ultimo que le entregaste y le gusto.
        static (DressState, string) Elegir(CharacterDefinition c, QuestDefinition.QuestOutcome? resultado)
        {
            if (Forzado.HasValue) return Forzado.Value;
            var pp = PlayerProgress.Current; if (pp == null) return (null, null);
            if (resultado.HasValue)
            {
                var qs = pp.currentQuestState; var d = SingletonBehaviour<GameManager>.Instance.activeDress;
                if (Para(qs) == c && d != null && d.state != null && d.state.bodiceDefinition != null) return (d.state, qs.id);
            }
            for (int i = pp.completedQuests.Count - 1; i >= 0; i--)
            {
                var q = pp.completedQuests[i]; if (q == null || !q.success || Para(q) != c) continue;
                var s = pp.GetSealedDress(q); if (s?.dress != null && s.dress.bodiceDefinition != null) return (s.dress, q.id);
            }
            return (null, null);
        }
        internal static CharacterDefinition Para(QuestRecord q) => q == null ? null : q.dressRecipient != null ? q.dressRecipient : q.questDefinition != null ? q.questDefinition.questGiverCharacter : null;

        public void Llega(CharacterDefinition c, QuestDefinition.QuestOutcome? resultado, Image img)
        {
            if (c == null || img == null) return;
            DressState d = null; string id = null;
            if (Plugin.Activo.Value && Clienta.Existe(c.name)) (d, id) = Elegir(c, resultado);
            Soltar();
            if (d == null) return;
            var cara = resultado == QuestDefinition.QuestOutcome.Failed ? "triste"
                : resultado == QuestDefinition.QuestOutcome.Succeeded || resultado == QuestDefinition.QuestOutcome.Excelled ? "feliz" : "normal";
            _t = new Trabajo { Quien = c, Vestido = d, Id = id, Imagen = img, Cara = cara, Desde = Time.unscaledTime, Oculta = true };
            img.enabled = false;            // mientras se prepara; el juego tarda un segundo en mostrarla
            StartCoroutine(Cuidar(_t, Preparar(_t)));
        }

        public void Poner(string cara) { if (_t != null) { _t.Cara = cara; Aplicar(_t); } }

        static void Mostrar(Trabajo t) { if (t.Oculta) { t.Oculta = false; if (t.Imagen) t.Imagen.enabled = true; } }

        static void Aplicar(Trabajo t)
        {
            if (t.Imagen == null) return;
            if (t.Listas.TryGetValue(t.Cara, out var s)) { t.Ultima = s; t.Imagen.sprite = s; Mostrar(t); }
            else if (t.Ultima != null && !t.Terminado) t.Imagen.sprite = t.Ultima;   // un instante, hasta que este lista la nueva
            else if (t.Terminado) Mostrar(t);
        }

        void Update()
        {
            if (_t != null && _t.Oculta && Time.unscaledTime - _t.Desde > EsperaMaxima)
            { Plugin.Log.LogWarning("La preparacion tardo demasiado: se muestra la ilustracion original por ahora"); Mostrar(_t); }
        }

        void Soltar()
        {
            if (_t == null) return;
            var v = _t; _t = null; Mostrar(v);
            foreach (var s in new HashSet<Sprite>(v.Listas.Values))
            { if (v.Imagen && v.Imagen.sprite == s) v.Imagen.sprite = v.Quien.sprite; Destroy(s.texture); Destroy(s); }
            v.Listas.Clear();
        }

        /// Si algo falla, la clienta aparece con su ropa de siempre: el dialogo nunca queda sin ilustracion.
        IEnumerator Cuidar(Trabajo t, IEnumerator trabajo)
        {
            var pila = new Stack<IEnumerator>(); pila.Push(trabajo);
            while (pila.Count > 0)
            {
                bool sigue;
                try { sigue = pila.Peek().MoveNext(); }
                catch (Exception e)
                {
                    Plugin.Log.LogError("No se pudo vestir a " + t.Quien.name + ": " + e);
                    while (pila.Count > 0) (pila.Pop() as IDisposable)?.Dispose();
                    break;
                }
                if (!sigue) { pila.Pop(); continue; }
                if (pila.Peek().Current is IEnumerator dentro) { pila.Push(dentro); continue; }
                yield return pila.Peek().Current;
            }
            t.Terminado = true; if (_t == t) Aplicar(t);
        }

        IEnumerator Preparar(Trabajo t)
        {
            var reloj = System.Diagnostics.Stopwatch.StartNew();
            var quien = t.Quien.name; var leer = Task.Run(() => Clienta.Leer(quien));
            // cada cara se viste en su propia pose dibujada; la que no tiene, en la normal. Primero la que pide el dialogo.
            string PoseDe(string cara) => DatosPose.Existe(quien + "_" + cara) ? quien + "_" + cara : DatosPose.Existe(quien + "_normal") ? quien + "_normal" : null;
            var enPose = PoseDe("normal") != null; var orden = new List<string> { Array.IndexOf(Habituales, t.Cara) >= 0 ? t.Cara : "normal" }; orden.AddRange(Habituales);
            var poses = enPose ? orden.Select(PoseDe).Distinct().ToList() : new List<string>(); var cuerpos = new Dictionary<string, Task<Color32[]>>();
            FotoVestido torso = null, mangas = null; string tiempos = "";
            var s = new Fotografo.Sesion(); bool aparte = false, restoListo = poses.Count <= 1;
            // una pose: calce en 3D, fotos por capas y, aparte del hilo principal, el montaje con el cuerpo dibujado
            IEnumerator Fotografiar(int k)
            {
                var pn = poses[k]; var R = Reglas.Para(pn); var leerPose = Task.Run(() => DatosPose.Leer(pn)); var capas = new Dictionary<string, FotoVestido>(); long t0 = reloj.ElapsedMilliseconds;
                if (k >= 2) while (!cuerpos[poses[k - 2]].IsCompleted) yield return null;      // a lo mas dos poses en memoria a la vez
                while (!leerPose.IsCompleted) yield return null;
                var pose = new Pose(leerPose.Result.Tablas, 20f, R);
                try
                {
                    yield return pose.Armar(s, Fotografo.Sitio, a => Fotografo.DeManga(s, a)); long t1 = reloj.ElapsedMilliseconds; yield return null;
                    var uniendo = new List<(string capa, Task<FotoVestido> u)>();
                    foreach (var capa in Pose.Nombres)
                    {
                        if (!pose.Clones.Exists(x => x.Capa == capa)) continue;
                        var (n, b) = Fotografo.FotoCapa(s, pose, capa, LuzPose); uniendo.Add((capa, Task.Run(() => Compositor.Unir(n, b)))); yield return null;
                    }
                    foreach (var (capa, u) in uniendo) { while (!u.IsCompleted) yield return null; capas[capa] = u.Result; }
                    long t2 = reloj.ElapsedMilliseconds; while (!pose.Luces.IsCompleted) yield return null; foreach (var q in pose.Luces.Result) if (capas.TryGetValue(q.Key, out var fo)) fo.Luz = q.Value; tiempos += $"{(k == 0 ? $"modelo {t0}, " : "; ")}{pn.Substring(quien.Length + 1)}: calce {t1 - t0}, fotos {t2 - t1}";
                }
                finally { pose.Cerrar(); }
                // las manos y lo que sostiene salen de la ilustracion de esa misma pose
                var px = LeerArte(Dibujo(t.Quien, pn.Substring(quien.Length + 1), -1)); if (px == null) throw new InvalidOperationException("la ilustracion " + pn + " cambio de formato"); var datos = leerPose.Result;
                cuerpos[pn] = Task.Run(() => { var r = Montaje.Cuerpo(datos, R, capas, px); capas.Clear(); return r; });
            }
            // las demas poses se fotografian mientras ya se ve la primera
            IEnumerator Resto()
            {
                var pila = new Stack<IEnumerator>();
                try
                {
                    for (int k = 1; k < poses.Count && _t == t; k++)
                    {
                        pila.Push(Fotografiar(k)); bool mal = false;
                        while (pila.Count > 0)
                        {
                            if (_t != t) { mal = true; break; }      // ya se fue: no se sigue
                            bool sigue;
                            try { sigue = pila.Peek().MoveNext(); }
                            catch (Exception e) { Plugin.Log.LogWarning($"No se pudo preparar la pose {poses[k]} de {quien}: se usa la primera. {e}"); mal = true; break; }
                            if (!sigue) { pila.Pop(); continue; }
                            if (pila.Peek().Current is IEnumerator dentro) { pila.Push(dentro); continue; }
                            yield return pila.Peek().Current;
                        }
                        while (pila.Count > 0) (pila.Pop() as IDisposable)?.Dispose();
                        if (mal) break;
                    }
                }
                finally { while (pila.Count > 0) (pila.Pop() as IDisposable)?.Dispose(); s.Cerrar(); restoListo = true; }
            }
            try
            {
                yield return Fotografo.Preparar(t.Vestido, s);
                if (s.Camara == null) yield break;
                if (enPose) { yield return Fotografiar(0); if (poses.Count > 1 && _t == t) { aparte = true; StartCoroutine(Resto()); } }
                if (!enPose)
                {
                if (_magenta == null)
                {
                    _magenta = new Material(Shader.Find("Universal Render Pipeline/Unlit") ?? Shader.Find("UI/Default")) { color = Color.magenta };
                    if (_magenta.HasProperty("_BaseColor")) _magenta.SetColor("_BaseColor", Color.magenta);
                }
                for (int i = 0; i < 2; i++)
                {
                    var (n, b) = Fotografo.Foto(s, i == 0 ? Fotografo.Cuerpo.Piel : Fotografo.Cuerpo.Oculto, _magenta, i == 0 ? Fotografo.Parte.SinMangas : Fotografo.Parte.SoloMangas);
                    var u = Task.Run(() => Compositor.Unir(n, b));
                    do yield return null; while (!u.IsCompleted);
                    if (i == 0) torso = u.Result; else mangas = u.Result;
                }
                }
            }
            finally { if (!aparte) { s.Cerrar(); restoListo = true; } }
            while (!leer.IsCompleted) yield return null;
            var c = leer.Result; var arte = new Dictionary<string, Color32[]>(); var hechas = new Dictionary<string, Sprite>(); bool primera = true;
            while (_t == t)
            {
                // Primero la cara que pide el dialogo; despues se adelantan las habituales.
                var nombre = t.Cara; if (t.Listas.ContainsKey(nombre)) nombre = null;
                foreach (var x in Habituales) if (nombre == null && !t.Listas.ContainsKey(x)) nombre = x;
                if (nombre == null) { yield return null; continue; }

                int grupo = nombre.StartsWith("especial") ? int.Parse(nombre.Substring(8)) / 3 : -1;
                var real = c.Resolver(grupo < 0 ? nombre : Habituales[int.Parse(nombre.Substring(8)) % 3]); var cara = c.Caras[real]; var clave = real + grupo;
                if (!hechas.TryGetValue(clave, out var sp))
                {
                    foreach (var capa in cara.Capas)
                        if (capa.Fuente[0] != '#' && !arte.ContainsKey(capa.Fuente + grupo))
                        {
                            var px = LeerArte(Dibujo(t.Quien, capa.Fuente, grupo));
                            if (px == null) { Plugin.Log.LogWarning($"La ilustracion {t.Quien.name}/{capa.Fuente} cambio de formato: se deja la original"); yield break; }
                            arte[capa.Fuente + grupo] = px; yield return null;
                        }
                    Color32[] cuerpo = null;
                    if (enPose)
                    {
                        var pn = PoseDe(real); while (!cuerpos.ContainsKey(pn) && !restoListo) yield return null;
                        if (!cuerpos.ContainsKey(pn)) pn = poses[0];      // esa pose fallo: queda la primera
                        var kc = cuerpos[pn]; while (!kc.IsCompleted) yield return null;
                        cuerpo = kc.Result; if (primera) tiempos += $", montaje hasta {reloj.ElapsedMilliseconds}";
                    }
                    var k = Task.Run(() => enPose ? Compositor.Cabeza((Color32[])cuerpo.Clone(), cara, f => arte[f + grupo]) : Compositor.Componer(c, cara, f => arte[f + grupo], torso, mangas));
                    while (!k.IsCompleted) yield return null;
                    var final = k.Result; if (_t != t) yield break;
                    var tex = new Texture2D(Compositor.N, Compositor.N, TextureFormat.RGBA32, true) { name = "VestidoPuesto." + t.Quien.name + "." + nombre, wrapMode = TextureWrapMode.Clamp };
                    tex.SetPixels32(final); tex.Apply(true, true);
                    var o = t.Quien.sprite;
                    sp = Sprite.Create(tex, new Rect(0, 0, Compositor.N, Compositor.N), new Vector2(o.pivot.x / o.rect.width, o.pivot.y / o.rect.height), o.pixelsPerUnit, 0, SpriteMeshType.FullRect);
                    sp.name = tex.name; hechas[clave] = sp;
                }
                t.Listas[nombre] = sp;
                if (nombre == t.Cara) Aplicar(t);
                if (primera) { primera = false; Plugin.Log.LogInfo($"{t.Quien.name} lleva puesto el vestido {t.Id.Substring(0, Math.Min(6, t.Id.Length))} ({reloj.ElapsedMilliseconds} ms{(tiempos == "" ? "" : ": " + tiempos)})"); }
                yield return null;
            }
        }

        static readonly Quaternion LuzPose = Quaternion.identity;
        static readonly string[] Habituales = { "normal", "feliz", "triste" };

        /// Las ilustraciones especiales (Alice con un espiritu, Fiona con harina) vienen de a tres, en la misma postura que las habituales.
        static Sprite Dibujo(CharacterDefinition c, string cara, int grupo)
        {
            int i = grupo * 3 + Array.IndexOf(Habituales, cara);
            if (grupo >= 0 && c.specialPortraits != null && i < c.specialPortraits.Length && c.specialPortraits[i] != null) return c.specialPortraits[i];
            return cara == "feliz" ? c.happySprite : cara == "triste" ? c.sadSprite : c.sprite;
        }

        static Color32[] LeerArte(Sprite s)
        {
            const int N = Compositor.N;
            if (s == null || s.texture.width != s.texture.height || s.rect.width != s.texture.width || s.rect.height != s.texture.height) return null;
            var rt = RenderTexture.GetTemporary(N, N, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
            var act = RenderTexture.active; Graphics.Blit(s.texture, rt); RenderTexture.active = rt;
            var t = new Texture2D(N, N, TextureFormat.RGBA32, false); t.ReadPixels(new Rect(0, 0, N, N), 0, 0);
            RenderTexture.active = act; RenderTexture.ReleaseTemporary(rt);
            var px = t.GetPixels32(); Destroy(t); return px;
        }
    }

    [HarmonyPatch(typeof(DialoguePresenter))]
    static class Enganches
    {
        static void Seguro(Action a) { try { if (Vestidor.Yo) a(); } catch (Exception e) { Plugin.Log.LogError(e); } }

        // El propio SetCharacter llama a SetPortraitHappy/Sad, asi que se prepara al terminar.
        [HarmonyPostfix, HarmonyPatch(nameof(DialoguePresenter.SetCharacter))]
        static void Llega(CharacterDefinition character, QuestDefinition.QuestOutcome? outcome, Image ___characterSprite) => Seguro(() => Vestidor.Yo.Llega(character, outcome, ___characterSprite));
        [HarmonyPostfix, HarmonyPatch(nameof(DialoguePresenter.SetPortraitHappy))]
        static void Feliz() => Seguro(() => Vestidor.Yo.Poner("feliz"));
        [HarmonyPostfix, HarmonyPatch(nameof(DialoguePresenter.SetPortraitSad))]
        static void Triste() => Seguro(() => Vestidor.Yo.Poner("triste"));
        [HarmonyPostfix, HarmonyPatch(nameof(DialoguePresenter.SetPortraitNeutral))]
        static void Neutra() => Seguro(() => Vestidor.Yo.Poner("normal"));
        [HarmonyPostfix, HarmonyPatch(nameof(DialoguePresenter.SetPortraitSpecial))]
        static void Especial(int index, CharacterDefinition ___currentCharacter) => Seguro(() => { if (index >= 0 && index < ___currentCharacter.specialPortraits.Length) Vestidor.Yo.Poner("especial" + index); });
    }
}
