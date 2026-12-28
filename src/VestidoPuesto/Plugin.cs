using System;
using System.Collections;
using BepInEx;
using BepInEx.Configuration;
using BepInEx.Logging;
using HarmonyLib;
using UnityEngine;

namespace VestidoPuesto
{
    [BepInPlugin("vestidopuesto.dressmaker", "Vestido Puesto", "0.7.3")]
    public class Plugin : BaseUnityPlugin
    {
        internal static ManualLogSource Log;
        internal static Plugin Yo;
        internal static ConfigEntry<bool> Volcado, Activo; internal static ConfigEntry<string> Probador;

        void Awake()
        {
            Yo = this; Log = Logger;
            Activo = Config.Bind("General", "Activo", true, "Las clientas llevan puesto el vestido que les hiciste.");
            Volcado = Config.Bind("Desarrollo", "Volcado", false,
                "Solo para desarrollo: carga la ranura 1, prueba a las clientas en el mostrador, saca capturas y cierra el juego. Nunca guarda la partida.");
            Probador = Config.Bind("Desarrollo", "Probador", "", "Nombre de una clienta (por ejemplo Rose): al abrir el juego la muestra con cada vestido que le hiciste. Esa vez no se guarda la partida, y despues vuelve solo a la normalidad.");
            var quien = Probador.Value; if (quien != "") { Probador.Value = ""; Config.Save(); }
            var h = new Harmony("vestidopuesto.dressmaker");
            h.PatchAll(typeof(Enganches));
            // El objeto del plugin puede ser destruido por el juego: se usa uno propio.
            var go = new GameObject("VestidoPuesto") { hideFlags = HideFlags.HideAndDontSave };
            DontDestroyOnLoad(go);
            go.AddComponent<Vestidor>();
            if (quien != "") { h.PatchAll(typeof(BloquearGuardado)); go.AddComponent<VestidoPuesto.Probador>().Quien = quien; }
            else if (Volcado.Value) { h.PatchAll(typeof(BloquearGuardado)); go.AddComponent<VolcadoDev>(); }
            Log.LogInfo("Vestido Puesto cargado");
        }
    }

    static class BloquearGuardado
    {
        [HarmonyPrefix, HarmonyPatch(typeof(PlayerProgress), nameof(PlayerProgress.Save))]
        static bool Save(ref bool __result) { __result = true; return false; }
        [HarmonyPrefix, HarmonyPatch(typeof(PlayerProgress), nameof(PlayerProgress.AutoSave))]
        static bool AutoSave() => false;
    }
}
