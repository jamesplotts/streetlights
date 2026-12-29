using System.Collections.Generic;
using System.IO;
using UnityEngine;

namespace Streetlights
{
    // Loads the streetlight pole OBJ mesh and creates shared URP-compatible materials
    // cloned from an existing lit prop material in the scene (same pattern as Cruisin').
    // Per-pole dusk/dawn switching uses MaterialPropertyBlock on the globe and inner-shade
    // submeshes so every pole can switch independently while sharing the same Material instances.
    internal static class LampModels
    {
        private static readonly int EmissionColorId = Shader.PropertyToID("_EmissionColor");

        internal static ObjMesh PoleMesh;
        internal static Material Template;
        internal static Material GlobeMat;
        internal static Material ShadeInnerMat;
        internal static Material[] SharedMaterials;
        internal static int GlobeSubmesh = -1;
        internal static int ShadeInnerSubmesh = -1;
        internal static int Layer;

        private static readonly Dictionary<string, Material> Mats = new Dictionary<string, Material>();

        internal static bool Ready => PoleMesh != null && SharedMaterials != null;

        internal static bool TryLoad()
        {
            if (Ready)
                return true;
            if (!FindTemplate())
                return false;

            string path = Path.Combine(ModEntry.Dir ?? "", "Models", "streetlight-pole.obj");
            if (!File.Exists(path))
            {
                ModEntry.Log?.Error("Streetlights: missing model " + path);
                return false;
            }

            PoleMesh = ObjMesh.Read(path, "Streetlights_Pole");
            if (PoleMesh == null || PoleMesh.Mesh == null)
                return false;

            GlobeMat = CreateEmissive("lamp_globe", new Color(0.95f, 0.92f, 0.84f), 0.75f);
            ShadeInnerMat = CreateEmissive("shade_inner", new Color(0.86f, 0.85f, 0.80f), 0.35f);

            GlobeSubmesh = -1;
            ShadeInnerSubmesh = -1;
            SharedMaterials = new Material[PoleMesh.Materials.Count];
            for (int i = 0; i < PoleMesh.Materials.Count; i++)
            {
                string n = PoleMesh.Materials[i];
                if (n == "lamp_globe")
                {
                    SharedMaterials[i] = GlobeMat;
                    GlobeSubmesh = i;
                }
                else if (n == "shade_inner")
                {
                    SharedMaterials[i] = ShadeInnerMat;
                    ShadeInnerSubmesh = i;
                }
                else
                {
                    SharedMaterials[i] = GetMat(n);
                }
            }

            ModEntry.Log?.Info($"Streetlights: loaded pole model ({PoleMesh.Mesh.vertexCount} verts); material from {Template.shader.name}.");
            return true;
        }

        // Updates a single pole's emissive globe & inner shade via MaterialPropertyBlock.
        internal static void ApplyPoleEmission(MeshRenderer mr, MaterialPropertyBlock block, float level, float brightness)
        {
            if (mr == null)
                return;
            float eff = Mathf.Clamp01(level) * Mathf.Clamp(brightness, 0.1f, 3.0f);
            bool lit = eff > 0.005f;

            if (GlobeSubmesh >= 0)
            {
                block.Clear();
                block.SetColor(EmissionColorId, lit ? new Color(22f, 16.5f, 8.0f) * eff : Color.black);
                mr.SetPropertyBlock(block, GlobeSubmesh);
            }
            if (ShadeInnerSubmesh >= 0)
            {
                block.Clear();
                block.SetColor(EmissionColorId, lit ? new Color(3.2f, 2.5f, 1.3f) * eff : Color.black);
                mr.SetPropertyBlock(block, ShadeInnerSubmesh);
            }
        }

        private static bool FindTemplate()
        {
            if (Template != null)
                return true;
            Material fallback = null;
            int fallbackLayer = 0;
            foreach (Helpers.PropInstance prop in Object.FindObjectsByType<Helpers.PropInstance>(FindObjectsSortMode.None))
            {
                if (prop == null)
                    continue;
                foreach (MeshRenderer r in prop.GetComponentsInChildren<MeshRenderer>(true))
                {
                    Material m = r != null ? r.sharedMaterial : null;
                    if (m == null || m.shader == null || !(m.HasProperty("_BaseColor") || m.HasProperty("_Color")))
                        continue;
                    string s = m.shader.name;
                    if (s.Contains("Unlit") || s.Contains("Terrain") || s.Contains("Water") || s.Contains("Tree") || s.Contains("Foliage"))
                        continue;
                    if (m.HasProperty("_EmissionColor"))
                    {
                        Template = m;
                        Layer = r.gameObject.layer;
                        return true;
                    }
                    if (fallback == null)
                    {
                        fallback = m;
                        fallbackLayer = r.gameObject.layer;
                    }
                }
            }
            if (fallback != null)
            {
                Template = fallback;
                Layer = fallbackLayer;
                return true;
            }
            return false;
        }

        private static Material GetMat(string name)
        {
            if (Mats.TryGetValue(name, out Material m) && m != null)
                return m;
            m = new Material(Template) { name = "Streetlights_" + name };
            m.DisableKeyword("_PAINTMAP_ENABLE");
            m.DisableKeyword("_METALLICSPECGLOSSMAP");
            m.DisableKeyword("_SPECGLOSSMAP");
            m.DisableKeyword("_NORMALMAP");
            m.DisableKeyword("_EMISSION");
            foreach (int id in m.GetTexturePropertyNameIDs())
                m.SetTexture(id, null);

            (Color c, float smooth, float metal) = name switch
            {
                "timber" => (new Color(0.24f, 0.19f, 0.14f), 0.08f, 0.0f),       // weathered creosote timber pole
                "iron" => (new Color(0.11f, 0.12f, 0.12f), 0.25f, 0.45f),        // dark painted galvanized iron arm/hardware
                "shade_outer" => (new Color(0.11f, 0.24f, 0.15f), 0.45f, 0.18f), // classic dark-green porcelain enamel hood
                _ => (Color.gray, 0.2f, 0.0f),
            };
            SetProps(m, c, smooth, metal);
            Mats[name] = m;
            return m;
        }

        private static Material CreateEmissive(string name, Color baseColor, float smoothness)
        {
            Material m = new Material(GetMat("iron")) { name = "Streetlights_" + name };
            if (!m.HasProperty("_EmissionColor"))
            {
                Shader lit = Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard");
                if (lit != null)
                    m = new Material(lit) { name = "Streetlights_" + name };
            }
            SetProps(m, baseColor, smoothness, 0f);
            m.EnableKeyword("_EMISSION");
            m.globalIlluminationFlags = MaterialGlobalIlluminationFlags.RealtimeEmissive;
            if (m.HasProperty("_EmissionColor"))
                m.SetColor("_EmissionColor", Color.black);
            return m;
        }

        private static void SetProps(Material m, Color c, float smooth, float metal)
        {
            if (m.HasProperty("_BaseColor")) m.SetColor("_BaseColor", c);
            if (m.HasProperty("_Color")) m.SetColor("_Color", c);
            if (m.HasProperty("_Smoothness")) m.SetFloat("_Smoothness", smooth);
            if (m.HasProperty("_Glossiness")) m.SetFloat("_Glossiness", smooth);
            if (m.HasProperty("_Metallic")) m.SetFloat("_Metallic", metal);
        }

        internal static void Unload()
        {
            foreach (Material m in Mats.Values)
                if (m != null) Object.Destroy(m);
            Mats.Clear();
            if (GlobeMat != null) Object.Destroy(GlobeMat);
            if (ShadeInnerMat != null) Object.Destroy(ShadeInnerMat);
            if (PoleMesh?.Mesh != null) Object.Destroy(PoleMesh.Mesh);
            GlobeMat = ShadeInnerMat = Template = null;
            SharedMaterials = null;
            GlobeSubmesh = ShadeInnerSubmesh = -1;
            PoleMesh = null;
        }
    }
}
