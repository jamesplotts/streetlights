using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using UI.Builder;
using UI.CompanyWindow;
using UnityEngine;

namespace Streetlights
{
    // The Streetlights page in Company > Settings (under "Mods"). Saves to Streetlights.json
    // and applies changes immediately.
    [HarmonyPatch(typeof(SettingsPanelBuilder), nameof(SettingsPanelBuilder.Build))]
    public static class SettingsPage
    {
        internal const string ItemId = "streetlights";
        private static object _page;
        private static MethodInfo _next;

        private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
        {
            bool done = false;
            foreach (CodeInstruction ins in instructions)
            {
                if (!done && (ins.opcode == OpCodes.Call || ins.opcode == OpCodes.Callvirt) && ins.operand is MethodInfo m
                    && m.IsGenericMethod && m.Name.StartsWith(nameof(UIPanelBuilder.AddListDetail), StringComparison.Ordinal)
                    && (m.DeclaringType == typeof(UIPanelBuilder) || m.IsStatic))
                {
                    Type pageType = m.GetGenericArguments()[0];
                    _next = m.GetGenericMethodDefinition();
                    ins.opcode = OpCodes.Call;
                    ins.operand = AccessTools.Method(typeof(SettingsPage), nameof(AddListDetailHook)).MakeGenericMethod(pageType);
                    done = true;
                }
                yield return ins;
            }
            if (!done)
                ModEntry.Log?.Warning("Streetlights: couldn't find the settings page list; no Streetlights page in Company > Settings.");
        }

        public static RectTransform AddListDetailHook<T>(ref UIPanelBuilder builder, IEnumerable<UIPanelBuilder.ListItem<T>> data,
            UIState<string> selectedItem, Action<UIPanelBuilder, T> builderClosure, float? listWidth, Action<UIPanelBuilder> listFooter)
            where T : class
        {
            List<UIPanelBuilder.ListItem<T>> items = data.ToList();
            T ours = null;
            try
            {
                if (_page == null || _page.GetType() != typeof(T))
                {
                    Type idType = typeof(T).GetConstructors(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance)[0]
                        .GetParameters()[0].ParameterType;
                    _page = Activator.CreateInstance(typeof(T), BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance,
                        null, new[] { Enum.ToObject(idType, 906) }, null);
                }
                ours = (T)_page;
                items.Add(new UIPanelBuilder.ListItem<T>(ItemId, ours, "Mods", "Streetlights"));
            }
            catch (Exception e)
            {
                ModEntry.Log?.Warning("Streetlights: couldn't add the settings page: " + e.Message);
            }

            Action<UIPanelBuilder, T> closure = (b, page) =>
            {
                if (ours != null && ReferenceEquals(page, ours))
                {
                    b.VScrollView(inner =>
                    {
                        inner.ConfigureLayout(null, new RectOffset(0, 4, 0, 0));
                        SafeBuild(inner);
                    });
                }
                else
                    builderClosure(b, page);
            };

            if (_next == null || (_next.DeclaringType == typeof(UIPanelBuilder) && !_next.IsStatic))
                return builder.AddListDetail(items, selectedItem, closure, listWidth, listFooter);
            object[] args = { builder, items, selectedItem, closure, listWidth, listFooter };
            var result = (RectTransform)_next.MakeGenericMethod(typeof(T)).Invoke(null, args);
            builder = (UIPanelBuilder)args[0];
            return result;
        }

        private static Settings S => Settings.Current;

        private static void SafeBuild(UIPanelBuilder b)
        {
            try
            {
                Build(b);
            }
            catch (Exception e)
            {
                ModEntry.Log?.Error("Streetlights: settings page: " + e);
                b.AddLabel("Couldn't build the Streetlights settings; edit Streetlights.json in the mod folder instead.");
            }
        }

        private static void Build(UIPanelBuilder b)
        {
            b.AddSection("Streetlights", s =>
            {
                s.AddField("Enable streetlights", s.AddToggle(() => S.Enabled, v => SetLayout(() => S.Enabled = v)))
                    .Tooltip("Streetlights", "Show streetlight poles and night lighting across the map. Ctrl+Shift+L also toggles them.");
                s.AddField("Street corners", s.AddToggle(() => S.StreetCorners, v => SetLayout(() => S.StreetCorners = v)))
                    .Tooltip("Street corners", "Place a streetlight on every street corner and road intersection.");
                s.AddField("Railroad crossings", s.AddToggle(() => S.RailroadCrossings, v => SetLayout(() => S.RailroadCrossings = v)))
                    .Tooltip("Railroad crossings", "Place a streetlight reaching over every railroad grade crossing.");
            });

            b.AddSection("Lighting", s =>
            {
                s.AddField("Brightness", s.AddSlider(() => S.Brightness, () => $"{Mathf.RoundToInt(S.Brightness * 100f)}%",
                    v => { S.Brightness = v; Settings.VisualVersion++; }, 0.25f, 2.5f, false, _ => Settings.Save()))
                    .Tooltip("Brightness", "How bright the light pool on the road and the glowing glass globe are at night.");
                s.AddField("Pool reach", s.AddSlider(() => S.LightRange, () => $"{S.LightRange:0} m",
                    v => { S.LightRange = Mathf.Round(v); Settings.VisualVersion++; }, 16f, 45f, true, _ => Settings.Save()))
                    .Tooltip("Pool reach", "How far each streetlight's beam reaches across the intersection or crossing.");
                s.AddField("Active light pools", s.AddSlider(() => S.MaxActiveLights, () => $"{S.MaxActiveLights} nearest",
                    v => { S.MaxActiveLights = Mathf.RoundToInt(v); Settings.VisualVersion++; }, 8f, 64f, true, _ => Settings.Save()))
                    .Tooltip("Active light pools", "How many of the nearest streetlights cast real light pools at once. Glowing globes remain visible at any distance.");
                s.AddField("Pool distance", s.AddSlider(() => S.LightDistance, () => $"{S.LightDistance:0} m",
                    v => { S.LightDistance = Mathf.Round(v / 10f) * 10f; Settings.VisualVersion++; }, 100f, 400f, false, _ => Settings.Save()))
                    .Tooltip("Pool distance", "How far from the camera ground light pools are rendered.");
                s.AddField("Always on (day & night)", s.AddToggle(() => S.AlwaysOn, v => SetVisual(() => S.AlwaysOn = v)))
                    .Tooltip("Always on", "Keep streetlights lit even in daylight (handy for checking placement).");
            });

            b.AddLabel("<size=90%>Find other great mods at RailroaderMods.com</size>");
        }

        private static void SetLayout(Action change)
        {
            change();
            Settings.Version++;
            Settings.Save();
        }

        private static void SetVisual(Action change)
        {
            change();
            Settings.VisualVersion++;
            Settings.Save();
        }
    }
}
