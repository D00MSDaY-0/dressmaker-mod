using System.Collections;
using System.IO;
using System.Linq;
using Framework;
using HarmonyLib;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

namespace VestidoPuesto
{
    /// Prueba de desarrollo: hace entrar a cada clienta al mostrador por el camino real del juego y saca capturas.
    class VolcadoDev : MonoBehaviour
    {
        IEnumerator Start()
        {
            var dir = Path.Combine(BepInEx.Paths.GameRootPath, "BepInEx", "volcado"); Directory.CreateDirectory(dir);
            while (SceneManager.GetActiveScene().name != "TitleScreen") yield return null;
            yield return new WaitForSeconds(2f);
            PlayerProgress.CurrentSlot = 0;
            SceneManager.LoadScene("PatternCutting");
            while (!SingletonBehaviour<GameManager>.HasInstance || !PlayerProgress.HasSaveLoaded) yield return null;
            yield return new WaitForSeconds(5f);
            var dp = FindFirstObjectByType<DialoguePresenter>(FindObjectsInactive.Include);
            Plugin.Log.LogInfo($"mostrador={FindFirstObjectByType<FrontDesk>(FindObjectsInactive.Include) != null} dialogo={dp != null} pantalla={Screen.width}x{Screen.height}");
            if (dp == null) { Plugin.Log.LogInfo("VOLCADO LISTO"); Application.Quit(); yield break; }
            var img = Traverse.Create(dp).Field("characterSprite").GetValue<Image>();
            foreach (var raiz in new[] { dp.transform, img.transform })
                for (var x = raiz; x != null; x = x.parent) { x.gameObject.SetActive(true); var cv = x.GetComponent<Canvas>(); if (cv) cv.enabled = true; }
            yield return new WaitForSeconds(1f);
            yield return Entrega(dir, img);
            foreach (var c in CharacterDefinition.AllCharacterDefinitions.Where(c => Clienta.Existe(c.name)))
            {
                dp.SetCharacter(c); dp.ShowCharacterEntrance();
                float t0 = Time.time, peor = 0f; while (Time.time - t0 < 4f) { yield return null; peor = Mathf.Max(peor, Time.unscaledDeltaTime); }
                Plugin.Log.LogInfo($"{c.name}: ilustracion={img.sprite.name} visible={img.enabled} activa={img.isActiveAndEnabled} cuadro mas lento={peor * 1000f:0} ms");
                yield return Captura(dir, c.name + "_normal");
                dp.SetPortraitHappy(); yield return Captura(dir, c.name + "_feliz");
                dp.SetPortraitSad(); yield return Captura(dir, c.name + "_triste");
                for (int i = 0; i < c.specialPortraits.Length; i++) { dp.SetPortraitSpecial(i); yield return null; Plugin.Log.LogInfo($"especial {i}: {img.sprite.name}"); yield return new WaitForSeconds(1f); yield return Captura(dir, c.name + "_x" + i); }
                Plugin.Log.LogInfo($"memoria={UnityEngine.Profiling.Profiler.GetTotalAllocatedMemoryLong() / 1048576} MB, C#={System.GC.GetTotalMemory(false) / 1048576} MB");
            }
            Plugin.Log.LogInfo("VOLCADO LISTO");
            Application.Quit();
        }

        /// Entrega simulada: pone en el maniqui un vestido que NO es el ultimo de esa clienta y abre el dialogo de entrega del juego.
        /// No termina el encargo, y guardar esta bloqueado.
        IEnumerator Entrega(string dir, Image img)
        {
            var pp = PlayerProgress.Current; var gm = SingletonBehaviour<GameManager>.Instance;
            var fd = Traverse.Create(FindFirstObjectByType<FrontDesk>(FindObjectsInactive.Include));
            foreach (var nombre in new[] { "AliceStudy", "RoseOvertime" })
            {
                var q = pp.completedQuests.FirstOrDefault(x => x.questDefinition.name == nombre); if (q == null) continue;
                var qs = new QuestState { id = "prueba" + nombre, questDefinition = q.questDefinition, dressRecipient = q.dressRecipient, dress = Fotografo.Copiar(pp.GetSealedDress(q).dress) };
                pp.activeCommissions.Add(qs); Traverse.Create(pp).Property("activeCommissionIndex").SetValue(pp.activeCommissions.Count - 1);
                if (pp.currentQuestState != qs) { Plugin.Log.LogError("no pude simular el encargo"); yield break; }
                var d = Instantiate(gm.dressPrefab); gm.activeDress = d; d.Initialize(qs.dress, false); d.LoadDressState();
                yield return new WaitForSeconds(1f);
                foreach (var r in new QuestDefinition.QuestOutcome?[] { QuestDefinition.QuestOutcome.Succeeded, null })
                {
                    fd.Method("StartYarnQuestDialogue", new[] { typeof(QuestDefinition), typeof(QuestDefinition.QuestOutcome?), typeof(System.Action) }).GetValue(q.questDefinition, r, (System.Action)(() => { }));
                    for (int i = 0; i < 4; i++) { yield return new WaitForSeconds(0.6f); Plugin.Log.LogInfo($"{nombre} {(r.HasValue ? "entrega" : "visita")} t={0.6f * (i + 1):0.0}: {img.sprite.name} visible={img.enabled} alfa={img.color.a:0.00}"); }
                    yield return new WaitForSeconds(2.5f);
                    yield return Captura(dir, "_" + nombre + (r.HasValue ? "_entrega" : "_visita"));
                    var dr = fd.Field("dialogueRunner").GetValue(); Traverse.Create(dr).Method("Stop").GetValue(); yield return new WaitForSeconds(0.5f);
                }
            }
        }

        static IEnumerator Captura(string dir, string n)
        {
            yield return null; yield return new WaitForEndOfFrame();
            var t = ScreenCapture.CaptureScreenshotAsTexture(); File.WriteAllBytes(Path.Combine(dir, n + ".png"), t.EncodeToPNG()); Destroy(t);
            yield return null;
        }
    }
}
