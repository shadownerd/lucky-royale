using Game.Shared;
using TMPro;
using UnityEditor;
using UnityEngine;
using UnityEngine.UI;

namespace Game.Editor
{
    /// <summary>
    /// Builds the uGUI HUD and nameplate prefabs (TECHNICAL_DESIGN.md §9.3) in the style of the
    /// mockup of 2026-11-12: no panels, white text with a drop shadow straight over the game,
    /// yellow accents, and a die in the corner that shows the roll inside a countdown ring.
    ///
    /// The prefabs hold only uGUI/TMP components and no game scripts, so they load in the server
    /// build without missing-script warnings; Game.Client (HudController, Nameplate) finds
    /// children by the names used below. <see cref="CreateIfMissing"/> never overwrites;
    /// <see cref="Rebuild"/> regenerates both prefabs from this code (hand edits are lost).
    ///
    ///   unity command script eval 'Game.Editor.HudSetup.Rebuild();'
    /// </summary>
    public static class HudSetup
    {
        public const string Folder = "Assets/_Game/UI/Resources";
        public const string SpriteFolder = "Assets/_Game/UI/Sprites";
        public const string HudPath = Folder + "/UI_HUD.prefab";
        public const string NameplatePath = Folder + "/UI_Nameplate.prefab";

        // ---- Palette (shared with Game.Client.HudController, which repeats the tier colours) ----
        public static readonly Color PanelColor = new Color32(0x18, 0x21, 0x2E, 0xF0);
        public static readonly Color CellColor = new Color32(0x2B, 0x36, 0x48, 0xFF);
        public static readonly Color Cream = new Color32(0xF4, 0xE9, 0xC8, 0xFF);
        public static readonly Color Yellow = new Color32(0xF5, 0xC6, 0x3D, 0xFF);
        public static readonly Color Green = new Color32(0x3D, 0xA8, 0x38, 0xFF);
        public static readonly Color Red = new Color32(0xD9, 0x58, 0x4E, 0xFF);
        public static readonly Color Label = new Color32(0xE6, 0xEB, 0xF2, 0xFF);
        public static readonly Color Dark = new Color32(0x14, 0x1B, 0x26, 0xFF);
        public static readonly Color Line = new Color32(0xFF, 0xFF, 0xFF, 0x38);

        public static readonly Color HealthGreen = new Color32(0x4C, 0xD1, 0x37, 0xFF);
        public const string TextMaterialPath = "Assets/_Game/UI/HudText.mat";

        private static Sprite s_Rounded, s_Circle, s_Ring, s_RoundedOutline, s_Fade, s_Target;
        private static Material s_TextMaterial;
        internal static Sprite Rounded => s_Rounded;
        internal static Sprite RoundedOutline => s_RoundedOutline;
        internal static Sprite Circle => s_Circle;

        [MenuItem("Lucky Number/Setup/Create HUD Prefabs (if missing)")]
        public static void CreateIfMissing()
        {
            EnsureFolder(Folder);
            EnsureSprites();
            var made = 0;
            if (AssetDatabase.LoadAssetAtPath<GameObject>(HudPath) == null) { BuildHud(); made++; }
            if (AssetDatabase.LoadAssetAtPath<GameObject>(NameplatePath) == null) { BuildNameplate(); made++; }
            AssetDatabase.SaveAssets();
            Debug.Log($"[Setup] HUD prefabs: {made} created, {2 - made} already existed (left untouched).");
        }

        /// <summary>Regenerates both prefabs from code. Anything edited by hand in them is lost.</summary>
        [MenuItem("Lucky Number/Setup/Rebuild HUD Prefabs (overwrites)")]
        public static void Rebuild()
        {
            EnsureFolder(Folder);
            EnsureSprites();
            BuildHud();
            BuildNameplate();
            AssetDatabase.SaveAssets();
            Debug.Log("[Setup] HUD prefabs rebuilt.");
        }

        // ---- Sprites: generated, so the look needs no imported art ----------------------------------

        internal static void EnsureSprites()
        {
            EnsureFolder(SpriteFolder);
            s_Rounded = EnsureSprite("Rounded", 64, 20, (x, y) => RoundedAlpha(x, y, 64, 20f));
            s_Circle = EnsureSprite("Circle", 128, 0, (x, y) => DiscAlpha(x, y, 128, 0f));
            s_Ring = EnsureSprite("Ring", 256, 0, (x, y) => DiscAlpha(x, y, 256, 0f) * (1f - DiscAlpha(x, y, 256, 9f)));
            s_RoundedOutline = EnsureSprite("RoundedOutline", 64, 20, (x, y) => RoundedAlpha(x, y, 64, 20f) - RoundedAlpha(x, y, 64, 20f, 3f));
            // Opaque at the bottom row, clear at the top.
            s_Fade = EnsureSprite("Fade", 64, 0, (x, y) => Mathf.Pow(1f - y / 63f, 1.6f));
            // The zone marker: four corner brackets round a dot.
            s_Target = EnsureSprite("Target", 64, 0, TargetAlpha);
            s_TextMaterial = EnsureTextMaterial();
        }

        private static float TargetAlpha(int x, int y)
        {
            var px = Mathf.Abs(x + 0.5f - 32f);
            var py = Mathf.Abs(y + 0.5f - 32f);
            if (px < 7f && py < 7f) return Mathf.Clamp01(7.5f - new Vector2(px, py).magnitude);
            var onFrame = (px > 22f && px < 29f && py < 29f) || (py > 22f && py < 29f && px < 29f);
            return onFrame && px > 12f && py > 12f ? 1f : 0f;
        }

        /// <summary>
        /// The HUD has no panels behind its text, so every label carries a soft drop shadow: a
        /// copy of the default font material with TMP's underlay switched on.
        /// </summary>
        private static Material EnsureTextMaterial()
        {
            var source = TMP_Settings.defaultFontAsset.material;
            var material = AssetDatabase.LoadAssetAtPath<Material>(TextMaterialPath);
            if (material == null)
            {
                material = new Material(source) { name = "HudText" };
                AssetDatabase.CreateAsset(material, TextMaterialPath);
            }
            else
            {
                material.shader = source.shader;
                material.CopyPropertiesFromMaterial(source);
            }
            material.EnableKeyword("UNDERLAY_ON");
            material.SetColor("_UnderlayColor", new Color(0f, 0f, 0f, 0.9f));
            material.SetFloat("_UnderlayOffsetX", 0.35f);
            material.SetFloat("_UnderlayOffsetY", -0.45f);
            material.SetFloat("_UnderlayDilate", 0.5f);
            material.SetFloat("_UnderlaySoftness", 0.3f);
            EditorUtility.SetDirty(material);
            return material;
        }

        internal static float RoundedAlpha(int x, int y, int size, float radius, float inset = 0f)
        {
            // Distance to the rounded rectangle's edge, one pixel of anti-aliasing.
            var px = Mathf.Abs(x + 0.5f - size * 0.5f) - (size * 0.5f - radius);
            var py = Mathf.Abs(y + 0.5f - size * 0.5f) - (size * 0.5f - radius);
            var d = new Vector2(Mathf.Max(px, 0f), Mathf.Max(py, 0f)).magnitude - radius;
            return Mathf.Clamp01(0.5f - d - inset);
        }

        /// <summary>A disc filling the texture, shrunk by <paramref name="inset"/> pixels.</summary>
        private static float DiscAlpha(int x, int y, int size, float inset)
        {
            var d = new Vector2(x + 0.5f - size * 0.5f, y + 0.5f - size * 0.5f).magnitude - (size * 0.5f - 1f - inset);
            return Mathf.Clamp01(0.5f - d);
        }

        internal static Sprite EnsureSprite(string name, int size, int border, System.Func<int, int, float> alpha)
        {
            var path = $"{SpriteFolder}/{name}.png";
            if (AssetDatabase.LoadAssetAtPath<Sprite>(path) == null)
            {
                var tex = new Texture2D(size, size, TextureFormat.RGBA32, false);
                for (var y = 0; y < size; y++)
                for (var x = 0; x < size; x++)
                    tex.SetPixel(x, y, new Color(1f, 1f, 1f, alpha(x, y)));
                tex.Apply();
                System.IO.File.WriteAllBytes(path, tex.EncodeToPNG());
                Object.DestroyImmediate(tex);
                AssetDatabase.ImportAsset(path);

                var importer = (TextureImporter)AssetImporter.GetAtPath(path);
                importer.textureType = TextureImporterType.Sprite;
                importer.spriteImportMode = SpriteImportMode.Single;
                importer.alphaIsTransparency = true;
                importer.mipmapEnabled = false;
                importer.spriteBorder = new Vector4(border, border, border, border);
                importer.textureCompression = TextureImporterCompression.Uncompressed;
                importer.SaveAndReimport();
            }
            return AssetDatabase.LoadAssetAtPath<Sprite>(path);
        }

        // ---- Screen HUD --------------------------------------------------------------------------
        //
        // Reference resolution 1920 × 1080. Element names are the contract with HudController.
        // Layout after Sahan's mockup of 2026-11-12: no panels, text straight over the game with a
        // drop shadow; stats top-left (the corner minimap went on 2026-11-12: the map is on Tab), kill feed top-right, player bottom-left,
        // spectating line bottom-centre, weapon and the roll die bottom-right.

        private static void BuildHud()
        {
            var root = new GameObject("UI_HUD", typeof(RectTransform), typeof(Canvas), typeof(CanvasScaler));
            var canvas = root.GetComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 10;
            var scaler = root.GetComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920f, 1080f);
            scaler.matchWidthOrHeight = 0.5f;
            var r = root.transform;

            // Soft dark bands behind the top and bottom rows, so white text reads over any street.
            var bottom = Image("BottomShade", r, new Color(0f, 0f, 0f, 0.62f), s_Fade);
            bottom.rectTransform.anchorMin = Vector2.zero; bottom.rectTransform.anchorMax = new Vector2(1f, 0f);
            bottom.rectTransform.pivot = new Vector2(0.5f, 0f);
            bottom.rectTransform.anchoredPosition = Vector2.zero; bottom.rectTransform.sizeDelta = new Vector2(0f, 250f);
            var top = Image("TopShade", r, new Color(0f, 0f, 0f, 0.5f), s_Fade);
            top.rectTransform.anchorMin = new Vector2(0f, 1f); top.rectTransform.anchorMax = Vector2.one;
            top.rectTransform.pivot = new Vector2(0.5f, 1f);
            top.rectTransform.anchoredPosition = Vector2.zero; top.rectTransform.sizeDelta = new Vector2(0f, 200f);
            top.rectTransform.localScale = new Vector3(1f, -1f, 1f);
            top.rectTransform.pivot = new Vector2(0.5f, 0f);

            BuildStats(r);
            BuildKillFeed(r);
            BuildPlayer(r);
            BuildSpectate(r);
            BuildWeapon(r);
            BuildRoll(r);

            // Centre: big messages (winner, eliminated, countdown). Lower: the circle warning.
            Text("CenterText", r, "", 60, FontStyles.Bold, TextAlignmentOptions.Center, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0f, 120f), new Vector2(1500f, 300f));
            Text("WarningText", r, "", 44, FontStyles.Bold, TextAlignmentOptions.Center, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0f, -230f), new Vector2(1200f, 64f));

            // Every label gets the drop shadow, except the numerals printed on the die.
            foreach (var text in root.GetComponentsInChildren<TextMeshProUGUI>(true))
                if (text.transform.parent.name != "Die") text.fontSharedMaterial = s_TextMaterial;

            PrefabUtility.SaveAsPrefabAsset(root, HudPath);
            Object.DestroyImmediate(root);
        }

        /// <summary>Where the stats sit now that the corner minimap is gone (the map is Game.Client.MapOverlay, on Tab).</summary>
        public static readonly Vector2 StatsPosition = new(30f, -34f);

        /// <summary>
        /// Takes the corner minimap out of the saved HUD prefab and moves the stats into its
        /// place, touching nothing else in it: for a prefab that has been tuned by hand and
        /// should not be rebuilt from scratch.
        /// </summary>
        public static string RemoveMinimapFromPrefab()
        {
            var root = PrefabUtility.LoadPrefabContents(HudPath);
            try
            {
                var minimap = root.transform.Find("Minimap");
                var stats = root.transform.Find("Stats") as RectTransform;
                var had = minimap != null;
                if (had) Object.DestroyImmediate(minimap.gameObject);
                if (stats != null) stats.anchoredPosition = StatsPosition;
                PrefabUtility.SaveAsPrefabAsset(root, HudPath);
                return $"minimap {(had ? "removed" : "already gone")}, stats {(stats != null ? "moved" : "not found")}";
            }
            finally
            {
                PrefabUtility.UnloadPrefabContents(root);
            }
        }

        /// <summary>Top-left: alive count, round clock, zone status.</summary>        /// <summary>Top-left, beside the minimap: alive count, round clock, zone status.</summary>
        private static void BuildStats(Transform root)
        {
            var p = Rect("Stats", root, TopLeft, TopLeft, TopLeft, StatsPosition, new Vector2(460f, 100f));
            var alive = Text("AliveText", p, "<b>6</b> <color=#E3E8EF>/ 12</color>  <cspace=0.08em>ALIVE</cspace>", 27, FontStyles.Normal, TextAlignmentOptions.Left, TopLeft, TopLeft, new Vector2(95f, -20f), new Vector2(190f, 40f));
            alive.richText = true;
            Bar("Divider", p, TopLeft, new Vector2(196f, -20f), new Vector2(2f, 26f), Line, false);
            Text("TimeValue", p, "03:35", 34, FontStyles.Bold, TextAlignmentOptions.Left, TopLeft, TopLeft, new Vector2(296f, -20f), new Vector2(160f, 44f));

            var icon = Image("ZoneIcon", p, Yellow, s_Target);
            Place(icon.rectTransform, TopLeft, new Vector2(11f, -68f), new Vector2(24f, 24f));
            var zone = Text("ZoneText", p, "Zone closes <color=#F5C63D><b>25s</b></color>", 23, FontStyles.Normal, TextAlignmentOptions.Left, TopLeft, TopLeft, new Vector2(212f, -68f), new Vector2(360f, 32f));
            zone.richText = true;
        }

        /// <summary>Top-right: killer, the weapon's icon, victim. No backing.</summary>
        private static void BuildKillFeed(Transform root)
        {
            var feed = Rect("KillFeed", root, Vector2.one, Vector2.one, Vector2.one, new Vector2(-34f, -28f), new Vector2(380f, 210f));
            string[] killers = { "Sprout", "Sprout", "Blitz" }, victims = { "Kiwi", "Blitz", "Whiskey" }, icons = { "AssaultRifle", "AssaultRifle", "Pistol" };
            for (var i = 0; i < 5; i++)
            {
                var row = Rect($"Row{i}", feed, Vector2.one, Vector2.one, Vector2.one, new Vector2(0f, -i * 41f), new Vector2(380f, 36f));
                var sample = Mathf.Min(i, 2);
                var killer = Text("Killer", row, killers[sample], 23, FontStyles.Normal, TextAlignmentOptions.Right, new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), new Vector2(82f, 0f), new Vector2(164f, 32f));
                killer.overflowMode = TextOverflowModes.Ellipsis;
                var icon = Image("Icon", row, Color.white, AssetDatabase.LoadAssetAtPath<Sprite>($"{WeaponIconSetup.IconFolder}/Icon_{icons[sample]}.png"));
                Place(icon.rectTransform, new Vector2(0f, 0.5f), new Vector2(214f, 0f), new Vector2(76f, 26f));
                icon.preserveAspect = true;
                // The icons are drawn barrel to the left; in the feed the barrel points at the victim.
                icon.rectTransform.localScale = new Vector3(-1f, 1f, 1f);
                var victim = Text("Victim", row, victims[sample], 23, FontStyles.Normal, TextAlignmentOptions.Left, new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), new Vector2(322f, 0f), new Vector2(116f, 32f));
                victim.overflowMode = TextOverflowModes.Ellipsis;
                if (i > 2) row.gameObject.SetActive(false);
            }
        }

        /// <summary>Bottom-left: lucky number in an outlined box, name, health.</summary>
        private static void BuildPlayer(Transform root)
        {
            var p = Rect("Player", root, Vector2.zero, Vector2.zero, Vector2.zero, new Vector2(46f, 34f), new Vector2(520f, 68f));
            var badge = Image("Badge", p, new Color(0.05f, 0.07f, 0.10f, 0.55f), s_Rounded);
            Place(badge.rectTransform, new Vector2(0f, 0.5f), new Vector2(34f, 0f), new Vector2(66f, 66f));
            badge.pixelsPerUnitMultiplier = 1.5f;
            var outline = Image("Outline", badge.transform, Color.white, s_RoundedOutline);
            Stretch(outline.rectTransform);
            outline.pixelsPerUnitMultiplier = 1.5f;
            Text("Number", badge.transform, "6", 36, FontStyles.Bold, TextAlignmentOptions.Center, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0f, 7f), new Vector2(60f, 40f));
            Text("Label", badge.transform, "LUCKY", 10.5f, FontStyles.Bold, TextAlignmentOptions.Center, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0f, -19f), new Vector2(60f, 14f)).characterSpacing = 4f;

            var name = Text("NameText", p, "SPROUT", 27, FontStyles.Bold, TextAlignmentOptions.Left, new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), new Vector2(244f, 15f), new Vector2(300f, 36f));
            name.characterSpacing = 3f;
            name.overflowMode = TextOverflowModes.Ellipsis;
            var back = Image("HealthBack", p, new Color(0f, 0f, 0f, 0.45f), s_Rounded);
            Place(back.rectTransform, new Vector2(0f, 0.5f), new Vector2(209f, -17f), new Vector2(230f, 11f));
            back.pixelsPerUnitMultiplier = 5f;
            var fill = Image("HealthFill", back.transform, HealthGreen, s_Rounded);
            fill.pixelsPerUnitMultiplier = 5f;
            var fr = fill.rectTransform;
            fr.anchorMin = Vector2.zero; fr.anchorMax = Vector2.one; fr.offsetMin = Vector2.zero; fr.offsetMax = Vector2.zero;
            var hp = Text("HealthText", p, "100 <color=#C9D1DC>/ 100</color>", 21, FontStyles.Normal, TextAlignmentOptions.Left, new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), new Vector2(400f, -17f), new Vector2(120f, 28f));
            hp.richText = true;
        }

        /// <summary>Bottom-centre: who you are watching after you are out.</summary>
        private static void BuildSpectate(Transform root)
        {
            var p = Rect("Spectate", root, new Vector2(0.5f, 0f), new Vector2(0.5f, 0f), new Vector2(0.5f, 0f), new Vector2(0f, 36f), new Vector2(800f, 66f));
            Text("Title", p, "SPECTATING  SPROUT", 21, FontStyles.Bold, TextAlignmentOptions.Center, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0f, 14f), new Vector2(800f, 30f)).characterSpacing = 9f;
            var sub = Text("Sub", p, "Eliminated by Kiwi   •   Click to switch", 18, FontStyles.Normal, TextAlignmentOptions.Center, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0f, -15f), new Vector2(800f, 26f));
            sub.color = Label;
        }

        /// <summary>Bottom-right, left of the die: weapon icon, name over an ammo bar, ammo count.</summary>
        private static void BuildWeapon(Transform root)
        {
            var p = Rect("Weapon", root, new Vector2(1f, 0f), new Vector2(1f, 0f), new Vector2(1f, 0.5f), new Vector2(-236f, 68f), new Vector2(430f, 70f));
            var icon = Image("Icon", p, Color.white, null);
            Place(icon.rectTransform, new Vector2(0f, 0.5f), new Vector2(52f, 0f), new Vector2(104f, 46f));
            icon.preserveAspect = true;
            // Sample content for the prefab preview; HudController swaps it for the held weapon's icon.
            icon.sprite = AssetDatabase.LoadAssetAtPath<Sprite>(WeaponIconSetup.IconFolder + "/Icon_Revolver.png");
            Bar("Divider", p, new Vector2(0f, 0.5f), new Vector2(126f, 0f), new Vector2(2f, 44f), Line, false);

            var name = Text("WeaponName", p, "REVOLVER", 22, FontStyles.Normal, TextAlignmentOptions.Left, new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), new Vector2(240f, 13f), new Vector2(184f, 30f));
            name.characterSpacing = 3f;
            name.enableAutoSizing = true;
            name.fontSizeMin = 13f;
            name.fontSizeMax = 22f;
            var back = Image("AmmoBack", p, new Color(1f, 1f, 1f, 0.16f), s_Rounded);
            Place(back.rectTransform, new Vector2(0f, 0.5f), new Vector2(198f, -13f), new Vector2(100f, 5f));
            back.pixelsPerUnitMultiplier = 10f;
            var fill = Image("AmmoFill", back.transform, Yellow, s_Rounded);
            fill.pixelsPerUnitMultiplier = 10f;
            var fr = fill.rectTransform;
            fr.anchorMin = Vector2.zero; fr.anchorMax = new Vector2(0.92f, 1f); fr.offsetMin = Vector2.zero; fr.offsetMax = Vector2.zero;

            Text("AmmoValue", p, "11", 38, FontStyles.Bold, TextAlignmentOptions.Right, new Vector2(1f, 0.5f), new Vector2(1f, 0.5f), new Vector2(-98f, 0f), new Vector2(84f, 50f));
            Text("AmmoMax", p, "/ 12", 20, FontStyles.Normal, TextAlignmentOptions.Left, new Vector2(1f, 0.5f), new Vector2(1f, 0.5f), new Vector2(-20f, -5f), new Vector2(60f, 30f)).color = new Color32(0xC9, 0xD1, 0xDC, 0xFF);
        }

        /// <summary>
        /// Bottom-right corner: the roll. The die shows the number last rolled, flat toward the
        /// player (a 3D die drawn straight into the canvas by Game.Client.DieGraphic), the ring
        /// around it empties as the next roll comes closer, the seconds stand underneath.
        /// </summary>
        private const float DieSize = 98f;

        private static void BuildRoll(Transform root)
        {
            var p = Rect("Roll", root, new Vector2(1f, 0f), new Vector2(1f, 0f), new Vector2(0.5f, 0.5f), new Vector2(-116f, 150f), new Vector2(160f, 160f));
            var back = Image("Back", p, new Color(0.05f, 0.07f, 0.10f, 0.62f), s_Circle);
            Stretch(back.rectTransform);
            back.rectTransform.offsetMin = new Vector2(5f, 5f);
            back.rectTransform.offsetMax = new Vector2(-5f, -5f);
            var track = Image("Track", p, new Color(1f, 1f, 1f, 0.14f), s_Ring);
            Stretch(track.rectTransform);
            var ring = Image("Ring", p, Yellow, s_Ring);
            Stretch(ring.rectTransform);
            ring.type = UnityEngine.UI.Image.Type.Filled;
            ring.fillMethod = UnityEngine.UI.Image.FillMethod.Radial360;
            ring.fillOrigin = (int)UnityEngine.UI.Image.Origin360.Top;
            ring.fillClockwise = false;
            ring.fillAmount = 0.72f;

            // The die itself is drawn by Game.Client.DieGraphic, which HudController adds to this
            // object; the rect is the die's face at rest. N1..N6 are the numerals it turns with the die.
            var die = Rect("Die", p, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(DieSize, DieSize));
            die.gameObject.AddComponent<CanvasRenderer>();
            for (var n = 1; n <= TierRule.Faces; n++)
            {
                var numeral = Text($"N{n}", die, n.ToString(), DieSize * 0.66f, FontStyles.Bold, TextAlignmentOptions.Center, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(DieSize, DieSize));
                numeral.color = Dark;
                numeral.enabled = n == 1;
            }
            Text("RollValue", p, "18s", 24, FontStyles.Bold, TextAlignmentOptions.Center, new Vector2(0.5f, 0f), new Vector2(0.5f, 0f), new Vector2(0f, -24f), new Vector2(120f, 32f));
        }

        // ---- World-space nameplate ---------------------------------------------------------------

        private static void BuildNameplate()
        {
            var root = new GameObject("UI_Nameplate", typeof(RectTransform), typeof(Canvas));
            var canvas = root.GetComponent<Canvas>();
            canvas.renderMode = RenderMode.WorldSpace;
            var rt = (RectTransform)root.transform;
            rt.sizeDelta = new Vector2(220f, 56f);
            rt.localScale = Vector3.one * 0.01f; // 2.2 m wide in the world

            // Yellow number badge on the left, name on a dark pill with the health bar along its foot.
            var badge = Image("Badge", rt, Yellow, s_Rounded);
            Place(badge.rectTransform, new Vector2(0f, 0.5f), new Vector2(24f, 0f), new Vector2(40f, 40f));
            badge.pixelsPerUnitMultiplier = 2.2f;
            var outline = badge.gameObject.AddComponent<Outline>();
            outline.effectColor = Dark;
            outline.effectDistance = new Vector2(1.5f, -1.5f);
            Text("Number", badge.transform, "6", 30, FontStyles.Bold, TextAlignmentOptions.Center, Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero).color = Dark;

            var nameBack = Image("NameBack", rt, PanelColor, s_Rounded);
            Place(nameBack.rectTransform, new Vector2(0f, 0.5f), new Vector2(136f, 0f), new Vector2(160f, 48f));
            nameBack.pixelsPerUnitMultiplier = 2f;
            var name = Text("Name", nameBack.transform, "Sprout", 26, FontStyles.Bold, TextAlignmentOptions.Center, Vector2.zero, Vector2.one, new Vector2(0f, 5f), new Vector2(-12f, 0f));
            name.overflowMode = TextOverflowModes.Ellipsis;

            var back = Image("BarBack", nameBack.transform, new Color(0f, 0f, 0f, 0.5f), s_Rounded);
            Place(back.rectTransform, new Vector2(0.5f, 0f), new Vector2(0f, 9f), new Vector2(136f, 7f));
            back.pixelsPerUnitMultiplier = 8f;
            var fill = Image("BarFill", back.transform, HealthGreen, s_Rounded);
            fill.pixelsPerUnitMultiplier = 8f;
            Stretch(fill.rectTransform);

            PrefabUtility.SaveAsPrefabAsset(root, NameplatePath);
            Object.DestroyImmediate(root);
        }

        /// <summary>
        /// Renders the HUD prefab as saved (its sample content) over the open scene to a PNG, to
        /// compare the layout with the mockup without entering Play mode.
        /// </summary>
        public static string RenderPreview(string file, int width = 1920, int height = 1080, int dieFace = 5, bool dieTilt = false)
        {
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(HudPath);
            var hud = Object.Instantiate(prefab);
            hud.hideFlags = HideFlags.HideAndDontSave;
            var camGo = new GameObject("HudPreviewCamera") { hideFlags = HideFlags.HideAndDontSave };
            var cam = camGo.AddComponent<Camera>();
            var rotation = Quaternion.Euler(58f, 0f, 0f);
            camGo.transform.SetPositionAndRotation(new Vector3(6f, 0f, 4f) - rotation * Vector3.forward * 22f, rotation);
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = new Color(0.30f, 0.36f, 0.30f);
            var rt = new RenderTexture(width, height, 24);
            cam.targetTexture = rt;

            // The die is drawn by a Game.Client component this assembly cannot name; add it the
            // way HudController does, showing a five.
            var dieType = System.Type.GetType("Game.Client.DieGraphic, Game.Client");
            var dieGo = hud.transform.Find("Roll/Die");
            if (dieType != null && dieGo != null)
            {
                var graphic = dieGo.gameObject.AddComponent(dieType);
                var rest = dieType.GetMethod("Rest").Invoke(null, new object[] { dieFace });
                if (dieTilt) rest = (Quaternion)rest * Quaternion.Euler(24f, 32f, 8f);
                dieType.GetProperty("Rotation").SetValue(graphic, rest);
            }

            var canvas = hud.GetComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceCamera;
            canvas.worldCamera = cam;
            canvas.planeDistance = 1f;
            try
            {
                Canvas.ForceUpdateCanvases();
                cam.Render();
                RenderTexture.active = rt;
                var tex = new Texture2D(width, height, TextureFormat.RGB24, false);
                tex.ReadPixels(new Rect(0, 0, width, height), 0, 0);
                tex.Apply();
                System.IO.File.WriteAllBytes(file, tex.EncodeToPNG());
                Object.DestroyImmediate(tex);
            }
            finally
            {
                RenderTexture.active = null;
                cam.targetTexture = null;
                Object.DestroyImmediate(rt);
                Object.DestroyImmediate(hud);
                Object.DestroyImmediate(camGo);
            }
            return file;
        }

        // ---- Helpers -----------------------------------------------------------------------------

        internal static readonly Vector2 TopLeft = new(0f, 1f);

        internal static RectTransform Rect(string name, Transform parent, Vector2 anchorMin, Vector2 anchorMax, Vector2 pivot, Vector2 position, Vector2 size)
        {
            var go = new GameObject(name, typeof(RectTransform));
            var rt = (RectTransform)go.transform;
            rt.SetParent(parent, false);
            rt.anchorMin = anchorMin;
            rt.anchorMax = anchorMax;
            rt.pivot = pivot;
            rt.anchoredPosition = position;
            rt.sizeDelta = size;
            return rt;
        }

        /// <summary>A dark rounded panel anchored and pivoted at <paramref name="corner"/>.</summary>
        internal static RectTransform Panel(string name, Transform parent, Vector2 corner, Vector2 position, Vector2 size)
        {
            var rt = Rect(name, parent, corner, corner, corner, position, size);
            var image = rt.gameObject.AddComponent<Image>();
            image.sprite = s_Rounded;
            image.type = UnityEngine.UI.Image.Type.Sliced;
            image.pixelsPerUnitMultiplier = 1.3f;
            image.color = PanelColor;
            image.raycastTarget = false;
            return rt;
        }

        internal static Image Image(string name, Transform parent, Color color, Sprite sprite)
        {
            var go = new GameObject(name, typeof(RectTransform));
            go.transform.SetParent(parent, false);
            var image = go.AddComponent<Image>();
            image.sprite = sprite;
            if (sprite != null && sprite.border.sqrMagnitude > 0f) image.type = UnityEngine.UI.Image.Type.Sliced;
            image.color = color;
            image.raycastTarget = false;
            return image;
        }

        /// <summary>A thin line or block centred on a point given from <paramref name="anchor"/>.</summary>
        internal static Image Bar(string name, Transform parent, Vector2 anchor, Vector2 position, Vector2 size, Color color, bool rounded)
        {
            var image = Image(name, parent, color, rounded ? s_Rounded : null);
            Place(image.rectTransform, anchor, position, size);
            return image;
        }

        /// <summary>Centre-pivoted, anchored to a point of the parent.</summary>
        internal static void Place(RectTransform rt, Vector2 anchor, Vector2 position, Vector2 size)
        {
            rt.anchorMin = anchor;
            rt.anchorMax = anchor;
            rt.pivot = new Vector2(0.5f, 0.5f);
            rt.anchoredPosition = position;
            rt.sizeDelta = size;
        }

        internal static void Stretch(RectTransform rt)
        {
            rt.anchorMin = Vector2.zero;
            rt.anchorMax = Vector2.one;
            rt.offsetMin = Vector2.zero;
            rt.offsetMax = Vector2.zero;
        }

        /// <summary>Text centred on a point (when both anchors are the same) or stretched (anchors 0–1).</summary>
        internal static TextMeshProUGUI Text(string name, Transform parent, string text, float size, FontStyles style, TextAlignmentOptions align,
            Vector2 anchorMin, Vector2 anchorMax, Vector2 position, Vector2 sizeDelta)
        {
            var go = new GameObject(name, typeof(RectTransform));
            var rt = (RectTransform)go.transform;
            rt.SetParent(parent, false);
            rt.anchorMin = anchorMin;
            rt.anchorMax = anchorMax;
            rt.anchoredPosition = position;
            rt.sizeDelta = sizeDelta;

            var tmp = go.AddComponent<TextMeshProUGUI>();
            if (TMP_Settings.defaultFontAsset != null) tmp.font = TMP_Settings.defaultFontAsset;
            tmp.text = text;
            tmp.fontSize = size;
            tmp.fontStyle = style;
            tmp.alignment = align;
            tmp.color = Color.white;
            tmp.raycastTarget = false;
            tmp.textWrappingMode = TextWrappingModes.NoWrap;
            return tmp;
        }

        internal static void EnsureFolder(string path)
        {
            if (AssetDatabase.IsValidFolder(path)) return;
            var parent = System.IO.Path.GetDirectoryName(path)?.Replace('\\', '/');
            if (!string.IsNullOrEmpty(parent)) EnsureFolder(parent);
            AssetDatabase.CreateFolder(parent, System.IO.Path.GetFileName(path));
        }
    }
}
