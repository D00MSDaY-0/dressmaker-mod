using System.Collections;
using System.Collections.Generic;
using System.IO;
using Framework;
using HarmonyLib;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

namespace VestidoPuesto
{
    /// Muestra a una clienta en el mostrador con cada vestido que le hiciste ("Rose:todos": con todos los vestidos de la partida, de cualquier clienta, y en sus tres caras). Guardar esta bloqueado mientras dura.
    class Probador : MonoBehaviour
    {
        public string Quien;
        readonly List<(DressState vestido, string id, string nombre)> _v = new List<(DressState, string, string)>();
        DialoguePresenter _dp; Image _img; CharacterDefinition _c; int _i = -1, _cara; bool _listo; GUIStyle _letra;
        static readonly string[] Caras = { "normal", "feliz", "triste" };

        IEnumerator Start()
        {
            bool todos = Quien.EndsWith(":todos"); if (todos) Quien = Quien.Substring(0, Quien.Length - 6);
            while (SceneManager.GetActiveScene().name != "TitleScreen") yield return null;
            yield return new WaitForSeconds(2f);
            PlayerProgress.CurrentSlot = 0; SceneManager.LoadScene("PatternCutting");
            while (!SingletonBehaviour<GameManager>.HasInstance || !PlayerProgress.HasSaveLoaded) yield return null;
            yield return new WaitForSeconds(5f);
            _dp = FindFirstObjectByType<DialoguePresenter>(FindObjectsInactive.Include); foreach (var c in CharacterDefinition.AllCharacterDefinitions) if (c.name == Quien) _c = c;
            if (_dp == null || _c == null) { Plugin.Log.LogError("probador: no encontre el mostrador o a " + Quien); yield break; }
            _img = Traverse.Create(_dp).Field("characterSprite").GetValue<Image>();
            foreach (var raiz in new[] { _dp.transform, _img.transform })
                for (var x = raiz; x != null; x = x.parent) { x.gameObject.SetActive(true); var cv = x.GetComponent<Canvas>(); if (cv) cv.enabled = true; }
            var pp = PlayerProgress.Current;
            var ya = new HashSet<string>(); foreach (var q in pp.completedQuests) { if (q == null || (!todos && Vestidor.Para(q) != _c) || !ya.Add(q.id)) continue; var s = pp.GetSealedDress(q); if (s?.dress != null && s.dress.bodiceDefinition != null) _v.Add((s.dress, q.id, q.questDefinition != null ? q.questDefinition.name : "?")); }
            Plugin.Log.LogInfo($"probador: {_v.Count} vestidos de {Quien}: " + string.Join(", ", _v.ConvertAll(x => x.nombre)));
            if (_v.Count == 0) yield break;
            yield return new WaitForSeconds(1f);
            var dir = Path.Combine(BepInEx.Paths.GameRootPath, "BepInEx", "volcado"); Directory.CreateDirectory(dir);
            if (todos) for (int i = 0; i < _v.Count; i++) for (_cara = 0; _cara < 3; _cara++) { if (_cara == 0) Poner(i); else Cara(); yield return Esperar(); yield return Captura(dir, $"{i + 1:00}_{_v[i].nombre}_{Caras[_cara]}"); }
            else
            {
                for (int i = 0; i < _v.Count; i++) { Poner(i); yield return Esperar(); yield return Captura(dir, $"{i + 1}_{_v[i].nombre}"); }
                for (_cara = 1; _cara < 3; _cara++) { Cara(); yield return Esperar(); yield return Captura(dir, "cara_" + Caras[_cara]); }
            }
            _cara = 0; Poner(0); _listo = true; Plugin.Log.LogInfo("PROBADOR LISTO");
        }
        IEnumerator Esperar()
        {
            float t = Time.unscaledTime; while (!Vestidor.Lista && Time.unscaledTime - t < 20f) yield return null;
            Plugin.Log.LogInfo($"probador: {_v[_i].nombre} ilustracion={_img.sprite.name}"); yield return new WaitForSeconds(2.5f);
        }
        void Poner(int i) { _i = (i + _v.Count) % _v.Count; Vestidor.Forzado = (_v[_i].vestido, _v[_i].id); _dp.SetCharacter(_c); _dp.ShowCharacterEntrance(); Cara(); }
        void Cara() { if (_cara == 1) _dp.SetPortraitHappy(); else if (_cara == 2) _dp.SetPortraitSad(); else _dp.SetPortraitNeutral(); }

        void OnGUI()
        {
            if (!_listo) return;
            float e = Screen.height / 1080f; if (_letra == null) _letra = new GUIStyle(GUI.skin.button); _letra.fontSize = (int)(24 * e); _letra.wordWrap = true;
            var r = new Rect(20 * e, 20 * e, 420 * e, 64 * e); float paso = 72 * e;
            GUI.Box(r, $"PRUEBA (no se guarda)\n{Quien}: vestido {_i + 1} de {_v.Count}", _letra); r.y += paso;
            if (GUI.Button(r, "Siguiente vestido", _letra)) Poner(_i + 1); r.y += paso;
            if (GUI.Button(r, "Vestido anterior", _letra)) Poner(_i - 1); r.y += paso;
            if (GUI.Button(r, "Cambiar cara: " + Caras[_cara], _letra)) { _cara = (_cara + 1) % 3; Cara(); } r.y += paso;
            if (GUI.Button(r, "Cerrar el juego", _letra)) Application.Quit();
        }
        static IEnumerator Captura(string dir, string n)
        {
            yield return null; yield return new WaitForEndOfFrame();
            var t = ScreenCapture.CaptureScreenshotAsTexture(); File.WriteAllBytes(Path.Combine(dir, n + ".png"), t.EncodeToPNG()); Destroy(t); yield return null;
        }
    }
}
