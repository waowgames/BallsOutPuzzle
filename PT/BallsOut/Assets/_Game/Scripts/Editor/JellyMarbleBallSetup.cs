using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;

namespace BallsOut.Editor
{
    /// <summary>
    /// Gives every ball colour a Marble Drop "Jelly Marble" material. Swatches are derived from the
    /// colour's current ball tint with Marble Drop's base / rim / glow / back relationships, so balls
    /// still match their boxes. The previous material is remembered in <see cref="BackupPath"/>
    /// so the switch can be reverted.
    /// </summary>
    public static class JellyMarbleBallSetup
    {
        private const string ShaderName = "Balls Out/Jelly Marble";
        private const string Folder = "Assets/_ART/GridAndBox/Materials/JellyMarble";
        private const string BackupPath = Folder + "/_previous_ball_materials.txt";
        // Board well colour the twin layers melt toward at their edges (Marble Drop's "tank haze").
        public static Color Haze = new Color32(0x4B, 0x4F, 0x9E, 0xFF);
        // 0 = Marble Drop's flat gel look, 1 = full sphere shading with an occluded shadow-side rim.
        public static float Depth3D = 1f;
        private const string ShadowMaterialPath = "Assets/_Game/Resources/" + BallContactShadowRenderer.MaterialResource + ".mat";

        [MenuItem("Tools/Balls Out/Balls/Apply Jelly Marble Materials")]
        public static void Apply()
        {
            Shader shader = Shader.Find(ShaderName);
            if (shader == null) { Debug.LogError("[Balls Out] Shader not found: " + ShaderName); return; }
            Directory.CreateDirectory(Folder);
            var backup = new List<string>();
            if (File.Exists(BackupPath)) backup.AddRange(File.ReadAllLines(BackupPath));

            foreach (string guid in AssetDatabase.FindAssets("t:BallColorDefinition", new[] { "Assets/_Game/Content" }))
            {
                string path = AssetDatabase.GUIDToAssetPath(guid);
                var color = AssetDatabase.LoadAssetAtPath<BallColorDefinition>(path);
                if (color == null) continue;
                Material old = color.ballMaterial;
                if (old != null && old.shader == shader) old = null; // already converted
                Color tint = old != null && old.HasProperty("_BaseColor") ? old.GetColor("_BaseColor") : color.displayColor;
                if (old != null) backup.Add(path + "|" + AssetDatabase.GetAssetPath(old));

                string matPath = $"{Folder}/Jelly_{(string.IsNullOrEmpty(color.id) ? color.name : color.id)}.mat";
                var mat = AssetDatabase.LoadAssetAtPath<Material>(matPath);
                if (mat == null)
                {
                    mat = new Material(shader);
                    AssetDatabase.CreateAsset(mat, matPath);
                }
                if (old == null && color.ballMaterial == mat) tint = mat.GetColor("_BaseColor");
                mat.shader = shader;
                Configure(mat, tint);
                EditorUtility.SetDirty(mat);

                Undo.RecordObject(color, "Apply Jelly Marble");
                color.ballMaterial = mat;
                EditorUtility.SetDirty(color);
            }
            File.WriteAllLines(BackupPath, new HashSet<string>(backup));
            EnsureContactShadowMaterial();
            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
            Debug.Log("[Balls Out] Jelly Marble ball materials applied.");
        }

        [MenuItem("Tools/Balls Out/Balls/Revert To Previous Ball Materials")]
        public static void Revert()
        {
            if (!File.Exists(BackupPath)) { Debug.LogWarning("[Balls Out] No backup found."); return; }
            foreach (string line in File.ReadAllLines(BackupPath))
            {
                string[] parts = line.Split('|');
                if (parts.Length != 2) continue;
                var color = AssetDatabase.LoadAssetAtPath<BallColorDefinition>(parts[0]);
                var mat = AssetDatabase.LoadAssetAtPath<Material>(parts[1]);
                if (color == null || mat == null) continue;
                Undo.RecordObject(color, "Revert Ball Material");
                color.ballMaterial = mat;
                EditorUtility.SetDirty(color);
            }
            AssetDatabase.SaveAssets();
        }

        public static Material EnsureContactShadowMaterial()
        {
            var mat = AssetDatabase.LoadAssetAtPath<Material>(ShadowMaterialPath);
            if (mat != null) return mat;
            Shader shader = Shader.Find("Balls Out/Ball Contact Shadow");
            if (shader == null) { Debug.LogError("[Balls Out] Ball Contact Shadow shader not found."); return null; }
            mat = new Material(shader) { enableInstancing = true };
            mat.SetColor("_BaseColor", new Color(0.05f, 0.02f, 0.16f, 0.45f));
            mat.SetFloat("_Softness", 0.6f);
            AssetDatabase.CreateAsset(mat, ShadowMaterialPath);
            return mat;
        }

        public static void Configure(Material mat, Color baseColor)
        {
            Color.RGBToHSV(baseColor, out float h, out float s, out float v);
            // Ratios measured from Marble Drop's swatches (e.g. #00C4FD / #0592DA / #52FCFF / #0683D4).
            Color rim = Color.HSVToRGB(h, Mathf.Clamp01(s * 1.05f + 0.04f), v * 0.76f);
            Color glow = Color.HSVToRGB(h, s * 0.62f, Mathf.Min(1f, v * 0.25f + 0.80f));
            Color back = Color.HSVToRGB(h, Mathf.Clamp01(s * 1.02f), v * 0.68f);
            if (s < 0.2f) // whites / greys / blacks keep a cool, faintly tinted gel
            {
                rim = Color.Lerp(baseColor, new Color(0.45f, 0.42f, 0.62f), 0.45f) * (v > 0.5f ? 1f : 0.7f);
                glow = Color.Lerp(baseColor, Color.white, 0.6f);
                back = rim * 0.85f;
                rim.a = glow.a = back.a = 1f;
            }

            mat.SetColor("_BaseColor", baseColor);
            mat.SetColor("_RimColor", rim);
            mat.SetColor("_GlowColor", glow);
            mat.SetColor("_BackColor", back);
            mat.SetColor("_HazeColor", Haze);
            // Softer than Marble Drop's wet candy: satin highlight, calmer glow, a touch darker body.
            mat.SetFloat("_SpecStrength", 0.55f);
            mat.SetFloat("_GlowStrength", 0.5f);
            mat.SetFloat("_Brightness", 0.92f);
            mat.SetFloat("_SpecSoftness", 0.5f);
            // Balls low in the heap sink into their own deep tone (needs BallContactShadowRenderer).
            mat.SetFloat("_PileAO", 0.7f);
            mat.SetFloat("_Depth3D", Depth3D);
            mat.SetFloat("_DepthShade", 1f);
            mat.SetColor("_ArtTint", new Color(1f, 1f, 1f, 0f));
            // Front layer: writes depth and stencil bit 0 so the fake twins never draw over it.
            mat.SetFloat("_ZWrite", 1f);
            mat.SetFloat("_CullMode", (float)UnityEngine.Rendering.CullMode.Back);
            mat.SetFloat("_StencilRef", 1f);
            mat.SetFloat("_StencilReadMask", 255f);
            mat.SetFloat("_StencilWriteMask", 1f);
            mat.SetFloat("_StencilComp", (float)UnityEngine.Rendering.CompareFunction.Always);
            mat.SetFloat("_StencilPass", (float)UnityEngine.Rendering.StencilOp.Replace);
            mat.enableInstancing = true;
            mat.renderQueue = 2001;
        }
    }
}
