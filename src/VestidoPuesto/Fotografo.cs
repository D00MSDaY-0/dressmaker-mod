using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using Framework;
using UnityEngine;
using UnityEngine.Rendering.Universal;

namespace VestidoPuesto
{
    /// Arma un vestido guardado sobre un maniqui propio, lejos de la escena, y le saca una foto
    /// de frente sin perspectiva y con fondo transparente.
    static class Fotografo
    {
        public const int Lado = 2048;
        public const float Metros = 1.5f;      // alto y ancho que cubre la foto
        public const float CentroY = 1.05f;    // altura del centro, medida desde el piso del maniqui
        static readonly Vector3 Lejos = new Vector3(0f, -300f, 0f);

        public enum Cuerpo { Oculto, Normal, Piel }
        public enum Parte { Todo, SinMangas, SoloMangas }

        public class Sesion
        {
            public Mannequin Maniqui; public Dress Vestido; public Camera Camara; public Light Luz; public MeshRenderer CuerpoR;
            public void Cerrar()
            {
                if (Vestido != null)
                {
                    foreach (var p in Vestido.PanelPieces) if (p) Object.Destroy(p.gameObject);
                    foreach (var a in Vestido.AccessoryItems) if (a) Object.Destroy(a.gameObject);
                    Object.Destroy(Vestido.gameObject);
                }
                if (Maniqui) Object.Destroy(Maniqui.gameObject);
                if (Camara) Object.Destroy(Camara.gameObject);
                if (Luz) Object.Destroy(Luz.gameObject);
            }
        }

        static T Campo<T>(object o, string n) =>
            (T)o.GetType().GetField(n, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic).GetValue(o);

        static readonly MethodInfo Memberwise = typeof(object).GetMethod("MemberwiseClone", BindingFlags.Instance | BindingFlags.NonPublic);

        /// Copia para que armar la foto nunca toque los datos de la partida.
        public static DressState Copiar(DressState d)
        {
            var c = (DressState)Memberwise.Invoke(d, null);
            c.panelStates = new List<PanelState>();
            foreach (var p in d.panelStates) c.panelStates.Add((PanelState)Memberwise.Invoke(p, null));
            c.joinStates = new List<PanelJoinState>();
            foreach (var j in d.joinStates) c.joinStates.Add((PanelJoinState)Memberwise.Invoke(j, null));
            if (d.accessoryStates != null)
            {
                c.accessoryStates = new List<AccessoryItemState>();
                foreach (var a in d.accessoryStates) c.accessoryStates.Add((AccessoryItemState)Memberwise.Invoke(a, null));
            }
            return c;
        }

        public static IEnumerator Preparar(DressState estado, Sesion s)
        {
            var foto = Object.FindFirstObjectByType<PhotoScene>(FindObjectsInactive.Include);
            var gm = SingletonBehaviour<GameManager>.Instance;
            if (foto == null || gm == null) { Plugin.Log.LogWarning("No encontre PhotoScene o GameManager"); yield break; }

            s.Maniqui = Object.Instantiate(foto.mannequin);
            s.Maniqui.name = "VestidoPuesto.Maniqui";
            foreach (var a in s.Maniqui.GetComponentsInChildren<AccessoryItem>(true)) Object.DestroyImmediate(a.gameObject);
            for (int i = s.Maniqui.transform.childCount - 1; i >= 0; i--)
            {
                var h = s.Maniqui.transform.GetChild(i);
                if (h.name.EndsWith("mannequin piece")) Object.DestroyImmediate(h.gameObject);
            }
            s.Maniqui.transform.SetParent(null);
            s.Maniqui.transform.SetPositionAndRotation(Lejos, Quaternion.Euler(0f, 180f, 0f));
            s.Maniqui.transform.localScale = foto.mannequin.transform.lossyScale;
            s.Maniqui.gameObject.SetActive(true);
            s.CuerpoR = Campo<MeshRenderer>(s.Maniqui, "bodyRenderer");

            s.Vestido = Object.Instantiate(gm.dressPrefab);
            s.Vestido.Initialize(Copiar(estado), false, s.Maniqui, true);
            yield return s.Vestido.StartCoroutine(s.Vestido.LoadDresStateAsync());
            for (int i = 0; i < 4; i++) yield return null;
            s.Vestido.AccessoryBatcher.SetRenderersEnabled(true);

            var origen = foto.GetComponent<ScreenshotCapture>().captureCamera;
            s.Camara = new GameObject("VestidoPuesto.Camara").AddComponent<Camera>();
            s.Camara.CopyFrom(origen);
            s.Camara.enabled = false;
            s.Camara.orthographic = true;
            s.Camara.orthographicSize = Metros / 2f;
            s.Camara.aspect = 1f;
            s.Camara.nearClipPlane = 0.1f; s.Camara.farClipPlane = 12f;
            s.Camara.cullingMask = origen.cullingMask | (1 << s.CuerpoR.gameObject.layer);
            s.Camara.clearFlags = CameraClearFlags.SolidColor;
            s.Camara.transform.SetPositionAndRotation(Lejos + new Vector3(0f, CentroY, -5f), Quaternion.identity);
            var d0 = origen.GetUniversalAdditionalCameraData();
            var d1 = s.Camara.GetUniversalAdditionalCameraData();
            d1.renderPostProcessing = false; d1.antialiasing = AntialiasingMode.None;
            d1.renderShadows = d0.renderShadows; d1.volumeLayerMask = 0;
            d1.requiresColorOption = d0.requiresColorOption; d1.requiresDepthOption = d0.requiresDepthOption;

            s.Luz = Object.Instantiate(foto.dirLight);
            s.Luz.name = "VestidoPuesto.Luz";
            s.Luz.gameObject.SetActive(true);
            s.Luz.transform.rotation = foto.dirLight.transform.rotation;
            s.Luz.enabled = false;
        }

        /// Dos tomas (fondo negro y fondo blanco) para deducir despues la transparencia real, incluso en telas transparentes.
        public static (Color32[] negro, Color32[] blanco) Foto(Sesion s, Cuerpo cuerpo, Material piel = null, Parte parte = Parte.Todo)
        {
            var ocultos = new List<Renderer>();
            if (parte != Parte.Todo)
            {
                bool quieroMangas = parte == Parte.SoloMangas;
                foreach (var p in s.Vestido.PanelPieces)
                    if (p && (p.garmentComponent.type == GarmentComponent.Type.Sleeve) != quieroMangas) Ocultar(p.MannequinObj, ocultos);
                foreach (var a in s.Vestido.AccessoryItems)
                    if (a && EnManga(s.Maniqui.transform.InverseTransformPoint(Centro(a))) != quieroMangas) Ocultar(a.gameObject, ocultos);
            }
            var mats = s.CuerpoR.sharedMaterials;
            s.CuerpoR.enabled = cuerpo != Cuerpo.Oculto;
            if (cuerpo == Cuerpo.Piel) { var m = new Material[mats.Length]; for (int i = 0; i < m.Length; i++) m[i] = piel; s.CuerpoR.sharedMaterials = m; }
            var otras = new List<Renderer>();
            foreach (var r in s.Maniqui.GetComponentsInChildren<MeshRenderer>())
                if (r != s.CuerpoR && r.enabled && !EsDelVestido(s, r)) { r.enabled = false; otras.Add(r); }
            var luces = new List<Light>();
            foreach (var l in Object.FindObjectsByType<Light>(FindObjectsSortMode.None)) if (l.enabled && l != s.Luz) { l.enabled = false; luces.Add(l); }
            s.Luz.enabled = true;

            var negro = Toma(s.Camara, Color.black); var blanco = Toma(s.Camara, Color.white);

            s.Luz.enabled = false;
            foreach (var l in luces) l.enabled = true;
            foreach (var r in otras) r.enabled = true;
            foreach (var r in ocultos) r.enabled = true;
            s.CuerpoR.sharedMaterials = mats; s.CuerpoR.enabled = true;

            return (negro, blanco);
        }

        static void Ocultar(GameObject go, List<Renderer> lista)
        {
            foreach (var r in go.GetComponentsInChildren<Renderer>()) if (r.enabled) { r.enabled = false; lista.Add(r); }
        }

        /// Cintas y encajes tienen su origen en otro lado: cuenta donde se ven, no donde esta su origen.
        static Vector3 Centro(AccessoryItem a)
        {
            var rs = a.GetComponentsInChildren<Renderer>(); if (rs.Length == 0) return a.transform.position;
            var b = rs[0].bounds; foreach (var r in rs) b.Encapsulate(r.bounds);
            return b.center;
        }

        /// Un adorno va con la manga si esta en la zona del brazo: hacia afuera del hombro y no mas abajo del largo del brazo.
        public static readonly Vector3 Sitio = Lejos;
        public static bool DeManga(Sesion s, AccessoryItem a) => EnManga(s.Maniqui.transform.InverseTransformPoint(Centro(a)));
        /// Foto de una sola capa de la pose, con todo lo demas escondido.
        public static (Color32[] negro, Color32[] blanco) FotoCapa(Sesion s, Pose p, string capa, Quaternion luz)
        {
            var ocultos = new List<Renderer>(); foreach (var r in s.Maniqui.GetComponentsInChildren<Renderer>()) if (r.enabled) { r.enabled = false; ocultos.Add(r); }
            var on = new List<Renderer>(); foreach (var c in p.Clones) if (c.Capa == capa) { var r = c.Go.GetComponent<Renderer>(); r.enabled = true; on.Add(r); }
            var luces = new List<Light>(); foreach (var l in Object.FindObjectsByType<Light>(FindObjectsSortMode.None)) if (l.enabled && l != s.Luz) { l.enabled = false; luces.Add(l); }
            s.Camara.transform.SetPositionAndRotation(Lejos + new Vector3(0f, CentroY, -5f), Quaternion.identity); s.Luz.transform.rotation = luz; s.Luz.enabled = true; var q = (Toma(s.Camara, Color.black), Toma(s.Camara, Color.white)); s.Luz.enabled = false;
            foreach (var l in luces) l.enabled = true; foreach (var r in on) r.enabled = false; foreach (var r in ocultos) r.enabled = true; return q;
        }
        static bool EnManga(Vector3 p)
        {
            float dx = Mathf.Abs(p.x) - 0.19f, dy = 1.5f - p.y;
            return dx > 0f && dy < 0.55f && dy < dx * 2.6f;
        }

        static bool EsDelVestido(Sesion s, Renderer r)
        {
            if (r.GetComponentInParent<AccessoryItem>(true)) return true;
            return s.Vestido.MannequinPieces.Contains(r.gameObject);
        }

        static Color32[] Toma(Camera c, Color fondo)
        {
            var rt = new RenderTexture(Lado, Lado, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB) { antiAliasing = 4 };
            c.backgroundColor = fondo; c.targetTexture = rt; c.Render(); c.targetTexture = null;
            var act = RenderTexture.active; RenderTexture.active = rt;
            var t = new Texture2D(Lado, Lado, TextureFormat.RGBA32, false);
            t.ReadPixels(new Rect(0, 0, Lado, Lado), 0, 0);
            RenderTexture.active = act; rt.Release(); Object.Destroy(rt);
            var px = t.GetPixels32(); Object.Destroy(t);
            return px;
        }
    }
}
