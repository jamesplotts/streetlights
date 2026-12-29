using HarmonyLib;
using Railroader.Modding;
using UnityEngine;

namespace Streetlights
{
    // Entry point for Railroader's built-in mod loader (0.6+).
    public sealed class ModEntry : IModEntryPoint, IWorldLifecycle
    {
        internal static IModLogger Log;
        internal static string Dir;
        private static GameObject _host;
        private Harmony _harmony;

        public void OnModLoad(IModContext context)
        {
            Log = context.Log;
            Dir = context.ModDirectory;
            Settings.Load(Dir);
            try
            {
                _harmony = new Harmony("jamesplotts.streetlights");
                _harmony.PatchAll(typeof(ModEntry).Assembly);
            }
            catch (System.Exception e)
            {
                Log.Warning("Streetlights: no settings page (edit Streetlights.json instead): " + e.Message);
            }
        }

        public void OnModUnload()
        {
            OnWorldUnload();
            _harmony?.UnpatchAll("jamesplotts.streetlights");
            _harmony = null;
            Log = null;
        }

        public void OnWorldLoad()
        {
            if (_host != null)
                return;
            _host = new GameObject("Streetlights");
            Object.DontDestroyOnLoad(_host);
            _host.AddComponent<StreetlightManager>();
        }

        public void OnWorldUnload()
        {
            if (_host != null)
                Object.Destroy(_host);
            _host = null;
        }
    }
}
