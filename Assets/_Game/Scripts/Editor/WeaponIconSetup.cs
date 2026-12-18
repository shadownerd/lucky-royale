using Game.Shared;
using UnityEditor;
using UnityEngine;

namespace Game.Editor
{
    /// <summary>
    /// Makes the HUD's weapon icons: each weapon model is rendered side-on, barrel to the left,
    /// and turned into a white silhouette sprite (tinted by the HUD) in UI/Sprites/Weapons, then
    /// assigned to <see cref="WeaponDefinition.Icon"/>. Weapons without a model get no icon.
    ///
    ///   unity command script eval 'Game.Editor.WeaponIconSetup.RenderAll();'
    /// </summary>
    public static class WeaponIconSetup
    {
        public const string IconFolder = HudSetup.SpriteFolder + "/Weapons";
        private const int Width = 384, Height = 144, Supersample = 2;
        private static readonly Color Key = new(1f, 0f, 1f, 1f);

        [MenuItem("Lucky Number/Setup/Render Weapon Icons")]
        public static void RenderAll()
        {
            var catalog = AssetDatabase.LoadAssetAtPath<WeaponCatalog>(MainSceneSetup.CatalogPath);
            if (catalog == null)
            {
                Debug.LogError("[Setup] Weapon catalog missing.");
                return;
            }
            if (!AssetDatabase.IsValidFolder(IconFolder)) AssetDatabase.CreateFolder(HudSetup.SpriteFolder, "Weapons");

            var made = 0;
            foreach (var weapon in catalog.Weapons)
            {
                if (weapon == null || weapon.Model == null) continue;
                var path = $"{IconFolder}/Icon_{weapon.name.Replace("Weapon_", "")}.png";
                System.IO.File.WriteAllBytes(path, RenderSilhouette(weapon.Model));
                AssetDatabase.ImportAsset(path);

                var importer = (TextureImporter)AssetImporter.GetAtPath(path);
                importer.textureType = TextureImporterType.Sprite;
                importer.spriteImportMode = SpriteImportMode.Single;
                importer.alphaIsTransparency = true;
                importer.mipmapEnabled = false;
                importer.SaveAndReimport();

                weapon.Icon = AssetDatabase.LoadAssetAtPath<Sprite>(path);
                EditorUtility.SetDirty(weapon);
                made++;
            }
            AssetDatabase.SaveAssets();
            Debug.Log($"[Setup] Weapon icons: {made} rendered into {IconFolder}.");
        }

        private static byte[] RenderSilhouette(GameObject model)
        {
            var instance = Object.Instantiate(model, new Vector3(0f, 900f, 0f), Quaternion.identity);
            instance.hideFlags = HideFlags.HideAndDontSave;
            var camGo = new GameObject("IconCamera") { hideFlags = HideFlags.HideAndDontSave };
            var w = Width * Supersample;
            var h = Height * Supersample;
            var rt = new RenderTexture(w, h, 24);
            try
            {
                var bounds = BoundsOf(instance);
                // Melee props stand upright (handle down); lay them along the barrel axis for the icon.
                if (bounds.size.y > bounds.size.z * 1.2f)
                {
                    instance.transform.rotation = Quaternion.Euler(90f, 0f, 0f);
                    bounds = BoundsOf(instance);
                }

                var cam = camGo.AddComponent<Camera>();
                // A preview camera: no renderer features or post-processing touch the key colour.
                cam.cameraType = CameraType.Preview;
                cam.orthographic = true;
                cam.clearFlags = CameraClearFlags.SolidColor;
                cam.backgroundColor = Key;
                cam.allowHDR = false;
                cam.allowMSAA = false;
                // From the model's left, looking along +X: the barrel (+Z) points to the left of the image.
                camGo.transform.SetPositionAndRotation(bounds.center + Vector3.left * 10f, Quaternion.LookRotation(Vector3.right, Vector3.up));
                cam.nearClipPlane = 0.1f;
                cam.farClipPlane = 30f;
                cam.orthographicSize = Mathf.Max(bounds.size.y, bounds.size.z * h / w) * 0.5f * 1.08f;
                cam.targetTexture = rt;
                cam.Render();

                RenderTexture.active = rt;
                var big = new Texture2D(w, h, TextureFormat.RGB24, false);
                big.ReadPixels(new Rect(0, 0, w, h), 0, 0);
                big.Apply();
                var source = big.GetPixels();
                Object.DestroyImmediate(big);

                // Anything that is not the key colour is weapon; average blocks of pixels for soft edges.
                var icon = new Texture2D(Width, Height, TextureFormat.RGBA32, false);
                var pixels = new Color[Width * Height];
                for (var y = 0; y < Height; y++)
                for (var x = 0; x < Width; x++)
                {
                    var covered = 0;
                    for (var sy = 0; sy < Supersample; sy++)
                    for (var sx = 0; sx < Supersample; sx++)
                    {
                        var c = source[(y * Supersample + sy) * w + x * Supersample + sx];
                        var isKey = c.r > 0.8f && c.b > 0.8f && c.g < 0.3f;
                        if (!isKey) covered++;
                    }
                    pixels[y * Width + x] = new Color(1f, 1f, 1f, covered / (float)(Supersample * Supersample));
                }
                Object.DestroyImmediate(icon);

                // Crop to the weapon with a small margin, so every icon fills its box on the HUD.
                int minX = Width, maxX = -1, minY = Height, maxY = -1;
                for (var y = 0; y < Height; y++)
                for (var x = 0; x < Width; x++)
                {
                    if (pixels[y * Width + x].a <= 0.02f) continue;
                    if (x < minX) minX = x;
                    if (x > maxX) maxX = x;
                    if (y < minY) minY = y;
                    if (y > maxY) maxY = y;
                }
                if (maxX < 0) { minX = 0; maxX = Width - 1; minY = 0; maxY = Height - 1; }
                const int margin = 3;
                minX = Mathf.Max(0, minX - margin); maxX = Mathf.Min(Width - 1, maxX + margin);
                minY = Mathf.Max(0, minY - margin); maxY = Mathf.Min(Height - 1, maxY + margin);
                var cw = maxX - minX + 1;
                var ch = maxY - minY + 1;
                var cropped = new Texture2D(cw, ch, TextureFormat.RGBA32, false);
                var cropPixels = new Color[cw * ch];
                for (var y = 0; y < ch; y++)
                for (var x = 0; x < cw; x++)
                    cropPixels[y * cw + x] = pixels[(y + minY) * Width + x + minX];
                cropped.SetPixels(cropPixels);
                cropped.Apply();
                var png = cropped.EncodeToPNG();
                Object.DestroyImmediate(cropped);
                return png;
            }
            finally
            {
                RenderTexture.active = null;
                Object.DestroyImmediate(camGo);
                Object.DestroyImmediate(rt);
                Object.DestroyImmediate(instance);
            }
        }

        private static Bounds BoundsOf(GameObject go)
        {
            var renderers = go.GetComponentsInChildren<Renderer>(true);
            var bounds = renderers[0].bounds;
            foreach (var r in renderers) bounds.Encapsulate(r.bounds);
            return bounds;
        }
    }
}
