using System.Collections.Generic;
using System.Linq;
using Game.Shared;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

namespace Game.Editor
{
    /// <summary>
    /// The match map as an open meadow (Sahan's mockup, 2026-11-12): flat grass with worn dirt
    /// tracks, and small islands of cover scattered over it: boulders, crate stacks with barrels,
    /// bits of ruined wall, fallen logs. No buildings, no water, no second level.
    ///
    /// The ground is one flat Unity Terrain at y = 0, larger than the play square, painted from
    /// code (two grasses and a dirt layer). Everything on it is a prefab from the Synty packs,
    /// placed from a fixed seed, so a rebuild gives the same map. Cover is at least about 1.9 m
    /// tall where it is meant to stop shots (shots fly at 1.2 m); barrels and logs are low.
    /// The cover is obstacle sections (SectionSetup): designed set pieces of many items, saved
    /// as prefabs, scattered whole and turned at random. A quarter are beach sections in wide
    /// stretches of sand; the rest are town sections standing in the grass, a few on a pad of sand. The belt outside the
    /// fence is palms, so the match shares the menu's seaside-town look. No flowers.
    /// Grass that stands up is the project's own model (blades coloured from the ground's own
    /// greens, so the two match); the packs' grey-green tufts are not used. The square's edge is
    /// a wooden post-and-rail fence, also built here, with trees behind it and an invisible wall.
    /// The grade is the MeadowVolume profile.
    /// </summary>
    public static class MeadowMapSetup
    {
        private const string Generic = "Assets/Synty/PolygonGeneric/Prefabs/";
        private const string Royale = "Assets/PolygonBattleRoyale/Prefabs/";
        private const string Palm = "Assets/Synty/PolygonPalmCity/Prefabs/";
        private const string TerrainFolder = "Assets/_Game/Art/Terrain";
        public const string TerrainPath = "Assets/_Game/Scenes/Main_Terrain.asset";
        private const string SkyboxPath = "Assets/Fantasy Skybox FREE/Cubemaps/Classic/FS000_Day_05.mat";

        private const float Half = PlayArea.ArenaHalfExtent;

        /// <summary>Grass beyond the square on every side: the tree belt and the pen stand on it.</summary>
        private const float Margin = 44f;

        /// <summary>Least distance between the centres of two cover islands.</summary>
        private const float CoverSpacing = 16.5f; // sections are 8 to 11 m across

        private const int AlphaResolution = 2048; // 10 cm a texel: the tracks are half a metre wide

        private static System.Random _rng;
        private static Transform _cover, _decor, _grass;
        private static readonly List<Vector2> Islands = new();
        private static readonly List<(Vector2 A, Vector2 B)> Tracks = new();
        /// <summary>Sand sections: every fourth island stands in one, and gets beach things instead of crates.</summary>
        private static readonly List<(Vector2 Centre, float Radius)> Sands = new();
        /// <summary>The pad of sand under some of the sections that are not on a beach.</summary>
        private static readonly List<(Vector2 Centre, float Radius)> Pads = new();
        private static Vector2 _seed;

        /// <summary>Builds the map under <paramref name="parent"/> in the open scene. <paramref name="keepClear"/>: x/z rectangles outside the square that the tree belt stays out of (the pen).</summary>
        public static Transform Build(Transform parent, params Rect[] keepClear)
        {
            _rng = new System.Random(2026);
            _stone = null;
            Islands.Clear();
            Tracks.Clear();
            Sands.Clear();
            Pads.Clear();
            _seed = new Vector2(Range(0f, 100f), Range(0f, 100f));

            var map = new GameObject("Map").transform;
            map.SetParent(parent, false);
            _cover = Group(map, "Cover");
            _decor = Group(map, "Decoration");
            _grass = Group(map, "Grass");
            // Nobody stands on a rock or a crate: cover is cut out of the NavMesh, tops included.
            var modifier = _cover.gameObject.AddComponent<Unity.AI.Navigation.NavMeshModifier>();
            modifier.overrideArea = true;
            modifier.area = 1; // Not Walkable

            PlaceIslands();
            PlanTracks();
            BuildTerrain(map);
            Dress();
            BuildEdge(map, keepClear);

            Debug.Log($"[Setup] Meadow map: {Islands.Count} cover islands, {map.GetComponentsInChildren<Renderer>().Length} renderers, {map.GetComponentsInChildren<Collider>().Length} colliders.");
            return map;
        }

        /// <summary>A high, soft sun from the camera's left: even light, short pale shadows falling to the right.</summary>
        public static void ApplyLighting()
        {
            var sky = AssetDatabase.LoadAssetAtPath<Material>(SkyboxPath);
            if (sky != null) RenderSettings.skybox = sky;
            RenderSettings.ambientMode = AmbientMode.Trilight;
            RenderSettings.ambientSkyColor = new Color(0.66f, 0.76f, 0.88f);
            RenderSettings.ambientEquatorColor = new Color(0.62f, 0.68f, 0.56f);
            RenderSettings.ambientGroundColor = new Color(0.38f, 0.44f, 0.30f);
            RenderSettings.fog = false;
            RenderSettings.defaultReflectionMode = DefaultReflectionMode.Skybox;
            RenderSettings.reflectionIntensity = 0.6f;

            // The Demo map switched the scene's own light off in favour of its sun; that sun is gone now.
            var light = Object.FindObjectsByType<Light>(FindObjectsInactive.Include, FindObjectsSortMode.None)
                .FirstOrDefault(l => l.type == LightType.Directional);
            if (light == null)
            {
                light = new GameObject("Directional Light").AddComponent<Light>();
                light.type = LightType.Directional;
            }
            light.gameObject.SetActive(true);
            light.enabled = true;
            light.transform.rotation = Quaternion.Euler(50f, 82f, 0f);
            light.color = new Color(1f, 0.96f, 0.86f);
            light.intensity = 1.6f;
            light.shadows = LightShadows.Soft;
            light.shadowStrength = 0.78f;
            RenderSettings.sun = light;
        }

        public const string VolumePath = "Assets/_Game/Art/Rendering/MeadowVolume.asset";

        /// <summary>
        /// The meadow's grade, kept light after Sahan's second mockup: a touch of exposure,
        /// contrast and colour, faint bloom and vignette. Written once; after that the asset is
        /// Sahan's to tune in the Inspector.
        /// </summary>
        public static VolumeProfile EnsureVolumeProfile()
        {
            var profile = AssetDatabase.LoadAssetAtPath<VolumeProfile>(VolumePath);
            if (profile != null) return profile;
            MainSceneSetup.EnsureFolder("Assets/_Game/Art/Rendering");
            profile = ScriptableObject.CreateInstance<VolumeProfile>();
            AssetDatabase.CreateAsset(profile, VolumePath);
            T Add<T>() where T : VolumeComponent
            {
                var created = profile.Add<T>(true);
                created.hideFlags = HideFlags.HideInInspector | HideFlags.HideInHierarchy;
                AssetDatabase.AddObjectToAsset(created, profile);
                return created;
            }
            Add<UnityEngine.Rendering.Universal.Tonemapping>().mode.Override(UnityEngine.Rendering.Universal.TonemappingMode.Neutral);
            var colour = Add<UnityEngine.Rendering.Universal.ColorAdjustments>();
            colour.postExposure.Override(0.1f); colour.contrast.Override(5f); colour.saturation.Override(6f);
            var balance = Add<UnityEngine.Rendering.Universal.WhiteBalance>();
            balance.temperature.Override(3f); balance.tint.Override(0f);
            var tones = Add<UnityEngine.Rendering.Universal.ShadowsMidtonesHighlights>();
            // xyz = tint, w = brightness offset: shadows a touch blue, highlights a touch gold.
            tones.shadows.Override(new Vector4(0.98f, 1f, 1.03f, 0f));
            tones.highlights.Override(new Vector4(1.02f, 1f, 0.97f, 0f));
            var bloom = Add<UnityEngine.Rendering.Universal.Bloom>();
            bloom.threshold.Override(1f); bloom.intensity.Override(0.2f); bloom.scatter.Override(0.65f);
            bloom.tint.Override(new Color(1f, 0.93f, 0.8f));
            var vignette = Add<UnityEngine.Rendering.Universal.Vignette>();
            vignette.intensity.Override(0.12f); vignette.smoothness.Override(0.4f);
            foreach (var c in profile.components) EditorUtility.SetDirty(c);
            EditorUtility.SetDirty(profile);
            AssetDatabase.SaveAssets();
            return profile;
        }

        // ---- Cover ---------------------------------------------------------------------------

        private static void PlaceIslands()
        {
            // Dart throwing: even spread, no grid. The middle stays open (PlayArea.SpawnAnchor).
            var inner = Half - 5f;
            for (var attempt = 0; attempt < 6000; attempt++)
            {
                var p = new Vector2(Range(-inner, inner), Range(-inner, inner));
                if (p.magnitude < 6f) continue;
                if (Islands.Any(o => (o - p).sqrMagnitude < CoverSpacing * CoverSpacing)) continue;
                Islands.Add(p);
            }

            // Every island is one obstacle section (SectionSetup): a designed set piece, placed
            // whole and turned to a random heading. Each kind comes round before any repeats;
            // landmarks come round half as often. Every fourth island is a beach section in a
            // wide stretch of sand. The others stand in the grass; about one in three of them
            // gets a pad of sand its own size (Sahan: sand under a section is fine, not a must).
            SectionSetup.Build();
            var town = new List<SectionSetup.Section>();
            var beach = new List<SectionSetup.Section>();
            for (var i = 0; i < Islands.Count; i++)
            {
                var onBeach = i % 4 == 0;
                var bag = onBeach ? beach : town;
                if (bag.Count == 0)
                {
                    foreach (var s in SectionSetup.All.Where(s => s.Beach == onBeach))
                    {
                        bag.Add(s);
                        if (!s.Landmark) bag.Add(s);
                    }
                }
                var pick = _rng.Next(bag.Count);
                var section = bag[pick];
                bag.RemoveAt(pick);

                var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(section.Path);
                if (prefab == null) { Debug.LogError($"[Setup] Meadow map: missing section {section.Path}."); continue; }
                var go = (GameObject)PrefabUtility.InstantiatePrefab(prefab, _cover);
                go.transform.SetPositionAndRotation(new Vector3(Islands[i].x, 0f, Islands[i].y), Quaternion.Euler(0f, Range(0f, 360f), 0f));
                if (onBeach) Sands.Add((Islands[i], Mathf.Max(section.Radius + 2.5f, Range(7f, 11f))));
                else if (_rng.NextDouble() < 0.3) Pads.Add((Islands[i], section.Radius + 0.6f));
            }
        }

        private static Material _stone;

        /// <summary>The pack's rocks are a dark grey; the mockup's are light. They are flat-coloured anyway, so they get a plain material of ours.</summary>
        internal static void Stone(GameObject rock)
        {
            if (_stone == null)
            {
                const string path = "Assets/_Game/Art/Materials/Map/MeadowRock.mat";
                MainSceneSetup.EnsureFolder("Assets/_Game/Art/Materials/Map");
                _stone = AssetDatabase.LoadAssetAtPath<Material>(path);
                if (_stone == null)
                {
                    // Written once: the colour is Sahan's to tune after that.
                    _stone = new Material(Shader.Find("Universal Render Pipeline/Lit"));
                    _stone.SetColor("_BaseColor", new Color(0.46f, 0.45f, 0.43f));
                    _stone.SetFloat("_Smoothness", 0.05f);
                    AssetDatabase.CreateAsset(_stone, path);
                }
            }
            foreach (var r in rock.GetComponentsInChildren<Renderer>(true)) r.sharedMaterial = _stone;
        }

        // ---- Ground --------------------------------------------------------------------------

        /// <summary>Sand tracks: each island is joined to its nearest neighbours, so the tracks wander from cover to cover.</summary>
        private static void PlanTracks()
        {
            for (var i = 0; i < Islands.Count; i++)
            {
                if (_rng.NextDouble() < 0.35) continue;
                var nearest = Enumerable.Range(0, Islands.Count).Where(j => j != i)
                    .OrderBy(j => (Islands[j] - Islands[i]).sqrMagnitude).Take(2).ToArray();
                var j0 = nearest[_rng.Next(nearest.Length)];
                if (Tracks.Any(t => (t.A == Islands[j0] && t.B == Islands[i]))) continue;
                Tracks.Add((Islands[i], Islands[j0]));
            }
        }

        private static void BuildTerrain(Transform map)
        {
            MainSceneSetup.EnsureFolder(TerrainFolder);
            var layers = new[]
            {
                Layer("MeadowGrass", 9f, new Color(0.236f, 0.334f, 0.130f), new Color(0.263f, 0.367f, 0.149f), new Color(0.289f, 0.395f, 0.163f), true),
                Layer("MeadowGrassLight", 11f, new Color(0.273f, 0.371f, 0.144f), new Color(0.299f, 0.400f, 0.158f), new Color(0.326f, 0.428f, 0.177f), true),
                Layer("MeadowSand", 7f, new Color(0.64f, 0.54f, 0.38f), new Color(0.70f, 0.60f, 0.43f), new Color(0.75f, 0.66f, 0.49f), false),
            };

            var size = (Half + Margin) * 2f;
            if (AssetDatabase.LoadAssetAtPath<TerrainData>(TerrainPath) != null) AssetDatabase.DeleteAsset(TerrainPath);
            var data = new TerrainData { heightmapResolution = 33, alphamapResolution = AlphaResolution, baseMapResolution = 1024 };
            data.size = new Vector3(size, 10f, size); // flat: every height stays 0
            AssetDatabase.CreateAsset(data, TerrainPath);
            data.terrainLayers = layers;

            var weights = new float[AlphaResolution, AlphaResolution, 3];
            var seed = _seed;
            for (var iz = 0; iz < AlphaResolution; iz++)
                for (var ix = 0; ix < AlphaResolution; ix++)
                {
                    var p = new Vector2((ix + 0.5f) / AlphaResolution * size - size / 2f, (iz + 0.5f) / AlphaResolution * size - size / 2f);
                    // Broad patches of the lighter grass.
                    var light = Ramp(0.35f, 0.75f, Mathf.PerlinNoise(seed.x + p.x * 0.028f, seed.y + p.y * 0.028f)) * 0.5f;
                    var dirt = Mathf.Min(1f, SandAt(p));
                    weights[iz, ix, 2] = dirt;
                    weights[iz, ix, 1] = (1f - dirt) * light;
                    weights[iz, ix, 0] = (1f - dirt) * (1f - light);
                }
            data.SetAlphamaps(0, 0, weights);
            EditorUtility.SetDirty(data);

            var go = Terrain.CreateTerrainGameObject(data);
            go.name = "Ground";
            go.transform.SetParent(map, false);
            go.transform.position = new Vector3(-size / 2f, 0f, -size / 2f);
            go.isStatic = true;
            var terrain = go.GetComponent<Terrain>();
            if (GraphicsSettings.defaultRenderPipeline is UnityEngine.Rendering.Universal.UniversalRenderPipelineAsset urp)
                terrain.materialTemplate = urp.defaultTerrainMaterial;
            terrain.basemapDistance = 2000f; // never the blurred far texture
            terrain.heightmapPixelError = 1f;
            terrain.shadowCastingMode = ShadowCastingMode.Off;
            terrain.drawInstanced = true;
        }

        /// <summary>How much sand is here, 0..1: the sand sections, and the tracks that run between islands.</summary>
        private static float SandAt(Vector2 p)
        {
            var seed = _seed;
            // Ragged edges: the distance is pushed about by noise before the falloff.
            var ragged = (Mathf.PerlinNoise(seed.y + p.x * 0.9f, seed.x + p.y * 0.9f) - 0.5f) * 0.45f;
            var sand = 0f;
            foreach (var (a, b) in Tracks)
            {
                // The track bows sideways between its ends, so it does not read as a ruled line.
                var ab = b - a;
                if ((p - (a + b) * 0.5f).sqrMagnitude > (ab.magnitude * 0.5f + 6f) * (ab.magnitude * 0.5f + 6f)) continue;
                var t = Mathf.Clamp01(Vector2.Dot(p - a, ab) / ab.sqrMagnitude);
                var normal = new Vector2(-ab.y, ab.x).normalized;
                var bow = Mathf.Sin(t * Mathf.PI) * (Mathf.PerlinNoise(a.x * 0.37f, b.y * 0.37f) - 0.5f) * 7f
                          + Mathf.Sin(t * Mathf.PI * 3f) * 0.8f;
                var d = (p - (a + ab * t + normal * bow)).magnitude + ragged;
                sand = Mathf.Max(sand, 0.8f * (1f - Ramp(0.12f, 0.75f, d)));
            }
            // A section's outline wanders in and out by a couple of metres, so no two are the same shape.
            var wander = (Mathf.PerlinNoise(seed.x + p.x * 0.16f, seed.y + p.y * 0.16f) - 0.5f) * 6f + ragged * 1.5f;
            foreach (var (centre, radius) in Sands)
            {
                if (Mathf.Abs(p.x - centre.x) > radius + 5f || Mathf.Abs(p.y - centre.y) > radius + 5f) continue;
                var d = (p - centre).magnitude + wander;
                sand = Mathf.Max(sand, 1f - Ramp(radius - 1.1f, radius, d));
            }
            // A pad keeps close to a circle: it is the section's own floor.
            foreach (var (centre, radius) in Pads)
            {
                if (Mathf.Abs(p.x - centre.x) > radius + 2f || Mathf.Abs(p.y - centre.y) > radius + 2f) continue;
                var d = (p - centre).magnitude + ragged * 2.5f + wander * 0.12f;
                sand = Mathf.Max(sand, 1f - Ramp(radius - 0.9f, radius, d));
            }
            return sand;
        }

        private static TerrainLayer Layer(string name, float tile, Color dark, Color mid, Color bright, bool blades)
        {
            // The texture is drawn again on every build; the layer asset (tile size) is written once
            // and is Sahan's to tune after that.
            var texturePath = $"{TerrainFolder}/{name}.png";
            System.IO.File.WriteAllBytes(texturePath, Paint(dark, mid, bright, blades, name.GetHashCode()));
            AssetDatabase.ImportAsset(texturePath, ImportAssetOptions.ForceUpdate);
            var importer = (TextureImporter)AssetImporter.GetAtPath(texturePath);
            if (importer.wrapMode != TextureWrapMode.Repeat || importer.anisoLevel != 8 || importer.maxTextureSize != TextureSize)
            {
                importer.wrapMode = TextureWrapMode.Repeat;
                importer.anisoLevel = 8;
                importer.maxTextureSize = TextureSize;
                importer.SaveAndReimport();
            }

            var path = $"{TerrainFolder}/{name}.terrainlayer";
            var layer = AssetDatabase.LoadAssetAtPath<TerrainLayer>(path);
            if (layer == null)
            {
                layer = new TerrainLayer { tileSize = new Vector2(tile, tile), smoothness = 0f, metallic = 0f };
                AssetDatabase.CreateAsset(layer, path);
            }
            layer.diffuseTexture = AssetDatabase.LoadAssetAtPath<Texture2D>(texturePath);
            EditorUtility.SetDirty(layer);
            return layer;
        }

        private const int TextureSize = 1024;

        /// <summary>
        /// A ground texture that tiles: soft blotches between three colours, and for grass a coat
        /// of short strokes, so it reads as mown grass from the camera's height and not as paint.
        /// </summary>
        private static byte[] Paint(Color dark, Color mid, Color bright, bool blades, int seed)
        {
            const int n = TextureSize;
            var rng = new System.Random(seed);
            var pixels = new Color[n * n];
            // Value noise on lattices that wrap at the texture's edge.
            float[] Lattice(int cells) { var l = new float[cells * cells]; for (var i = 0; i < l.Length; i++) l[i] = (float)rng.NextDouble(); return l; }
            float Sample(float[] l, int cells, float u, float v)
            {
                var x = u * cells; var y = v * cells;
                var x0 = Mathf.FloorToInt(x); var y0 = Mathf.FloorToInt(y);
                var fx = Mathf.SmoothStep(0f, 1f, x - x0); var fy = Mathf.SmoothStep(0f, 1f, y - y0);
                float At(int ix, int iy) => l[(iy % cells + cells) % cells * cells + (ix % cells + cells) % cells];
                return Mathf.Lerp(Mathf.Lerp(At(x0, y0), At(x0 + 1, y0), fx), Mathf.Lerp(At(x0, y0 + 1), At(x0 + 1, y0 + 1), fx), fy);
            }
            var octaves = new[] { 5, 11, 23, 47, 97 };
            var lattices = octaves.Select(Lattice).ToArray();
            for (var y = 0; y < n; y++)
                for (var x = 0; x < n; x++)
                {
                    float u = (x + 0.5f) / n, v = (y + 0.5f) / n, value = 0f, weight = 0.5f, total = 0f;
                    for (var o = 0; o < octaves.Length; o++) { value += Sample(lattices[o], octaves[o], u, v) * weight; total += weight; weight *= 0.6f; }
                    value = Ramp(0.15f, 0.85f, value / total);
                    pixels[y * n + x] = value < 0.5f ? Color.Lerp(dark, mid, value * 2f) : Color.Lerp(mid, bright, value * 2f - 1f);
                }

            var strokes = blades ? 9000 : 5000;
            for (var i = 0; i < strokes; i++)
            {
                float x = rng.Next(n), y = rng.Next(n);
                var length = blades ? rng.Next(14, 34) : rng.Next(2, 6);
                var width = blades ? rng.Next(2, 4) : 2;
                var angle = blades ? (float)(rng.NextDouble() - 0.5) * 1.5f : (float)rng.NextDouble() * 6.28f; // blades lean, mostly upright
                var lighter = rng.NextDouble() < 0.55;
                var tint = lighter ? Color.Lerp(mid, bright, 1.25f) : Color.Lerp(mid, dark, 1.2f);
                var strength = 0.15f + (float)rng.NextDouble() * 0.25f;
                for (var k = 0; k < length; k++)
                {
                    var py = (Mathf.RoundToInt(y + Mathf.Cos(angle) * k) % n + n) % n;
                    for (var w = 0; w < width; w++)
                    {
                        var px = (Mathf.RoundToInt(x + Mathf.Sin(angle) * k) + w) % n;
                        px = (px + n) % n;
                        // A blade fades towards its tip.
                        pixels[py * n + px] = Color.Lerp(pixels[py * n + px], tint, strength * (1f - k / (float)length * 0.6f));
                    }
                }
            }

            var texture = new Texture2D(n, n, TextureFormat.RGB24, false);
            texture.SetPixels(pixels);
            var png = texture.EncodeToPNG();
            Object.DestroyImmediate(texture);
            return png;
        }

        // ---- Dressing: grass tufts, flowers, pebbles (nothing here has a collider) ---------------

        /// <summary>The ground each piece of cover stands on, as an ellipse: centre and half-widths.</summary>
        private static readonly List<(Vector2 Centre, float X, float Z)> Footprints = new();

        private static bool UnderCover(Vector2 p) =>
            Footprints.Any(f => { var dx = (p.x - f.Centre.x) / f.X; var dz = (p.y - f.Centre.y) / f.Z; return dx * dx + dz * dz < 0.72f; });

        private static void Dress()
        {
            EnsureGrass();
            Footprints.Clear();
            foreach (Transform section in _cover)
                foreach (Transform piece in section)
                {
                    if (piece.GetComponentInChildren<Renderer>() == null) continue;
                    var b = Bounds(piece.gameObject);
                    Footprints.Add((new Vector2(b.center.x, b.center.z), Mathf.Max(b.extents.x, 0.3f), Mathf.Max(b.extents.z, 0.3f)));
                }

            // The rest of the green is grass too (Sahan, 2026-11-12): a 2.5 m tile on every square
            // of a grid that is clear of sand and cover, out to a little beyond the fence. A square
            // the sand or a prop cuts into gets single patches instead, each placed only on green.
            // No pebbles, no flowers.
            var reach = Half + 5f;
            var cells = Mathf.CeilToInt(reach * 2f / GrassTile);
            for (var cz = 0; cz < cells; cz++)
                for (var cx = 0; cx < cells; cx++)
                {
                    var corner = new Vector2(-reach + cx * GrassTile, -reach + cz * GrassTile);
                    var clear = true;
                    for (var sz = 0; sz < 6 && clear; sz++)
                        for (var sx = 0; sx < 6 && clear; sx++)
                        {
                            var probe = corner + new Vector2(sx, sz) * (GrassTile / 5f);
                            clear = SandAt(probe) < 0.2f && !NearCover(probe, 0.5f);
                        }
                    if (clear) { Grass(corner + Vector2.one * (GrassTile / 2f), 1f, TileMeshes, _rng.Next(4) * 90f); continue; }
                    for (var n = 0; n < 9; n++)
                        Grass(corner + new Vector2(n % 3 + Range(0.2f, 0.8f), n / 3 + Range(0.2f, 0.8f)) * (GrassTile / 3f), Range(0.85f, 1f));
                }
        }

        /// <summary>Within <paramref name="margin"/> metres of a cover piece's footprint (the footprints are ellipses).</summary>
        private static bool NearCover(Vector2 p, float margin) =>
            Footprints.Any(f => { var dx = (p.x - f.Centre.x) / (f.X + margin); var dz = (p.y - f.Centre.y) / (f.Z + margin); return dx * dx + dz * dz < 1f; });

        // ---- The grass model -----------------------------------------------------------------

        private const string ModelFolder = "Assets/_Game/Art/Models/Meadow";
        private const string MapMaterialFolder = "Assets/_Game/Art/Materials/Map";
        private const int GrassVariants = 4;
        private static readonly Mesh[] GrassMeshes = new Mesh[GrassVariants];
        private static readonly Mesh[] TileMeshes = new Mesh[GrassVariants];
        private const float GrassTile = 2.5f;
        private static Material _grassMaterial;

        // Sampled from Sahan's mockup: a tuft averages a little darker and less blue than the floor,
        // with dark roots and yellow-green tips.
        private static readonly Color GrassRoot = new(0.20f, 0.27f, 0.08f);
        private static readonly Color GrassTip = new(0.34f, 0.445f, 0.14f);
        private static readonly Color GrassTipWarm = new(0.385f, 0.47f, 0.15f);

        /// <summary>
        /// The meadow's own grass: a patch about 1.5 m across of low tufts, each a rosette of
        /// curved leaves that fan out and droop (the first model's upright blades read as spikes). Every
        /// normal points straight up, so a blade takes the light exactly as the ground under it
        /// does, and its colour runs from the ground's green at the root to a brighter tip.
        /// </summary>
        private static void EnsureGrass()
        {
            MainSceneSetup.EnsureFolder(ModelFolder);
            MainSceneSetup.EnsureFolder(MapMaterialFolder);
            MainSceneSetup.EnsureFolder(TerrainFolder);

            // Colour by UV: v = height along the blade, u = which shade of tip.
            const string texturePath = TerrainFolder + "/MeadowBlade.png";
            var ramp = new Texture2D(8, 32, TextureFormat.RGB24, false);
            for (var y = 0; y < 32; y++)
                for (var x = 0; x < 8; x++)
                    ramp.SetPixel(x, y, Color.Lerp(GrassRoot, Color.Lerp(GrassTip, GrassTipWarm, x / 7f), Mathf.Pow(y / 31f, 0.8f)));
            System.IO.File.WriteAllBytes(texturePath, ramp.EncodeToPNG());
            Object.DestroyImmediate(ramp);
            AssetDatabase.ImportAsset(texturePath, ImportAssetOptions.ForceUpdate);
            var importer = (TextureImporter)AssetImporter.GetAtPath(texturePath);
            if (importer.wrapMode != TextureWrapMode.Clamp || importer.mipmapEnabled)
            {
                importer.wrapMode = TextureWrapMode.Clamp;
                importer.mipmapEnabled = false;
                importer.SaveAndReimport();
            }

            const string materialPath = MapMaterialFolder + "/MeadowGrassBlade.mat";
            _grassMaterial = AssetDatabase.LoadAssetAtPath<Material>(materialPath);
            if (_grassMaterial == null)
            {
                _grassMaterial = new Material(Shader.Find("Universal Render Pipeline/Lit"));
                _grassMaterial.SetFloat("_Smoothness", 0f);
                _grassMaterial.SetFloat("_SpecularHighlights", 0f);
                _grassMaterial.EnableKeyword("_SPECULARHIGHLIGHTS_OFF");
                _grassMaterial.SetFloat("_Cull", (float)CullMode.Off);
                _grassMaterial.doubleSidedGI = true;
                _grassMaterial.enableInstancing = true;
                AssetDatabase.CreateAsset(_grassMaterial, materialPath);
            }
            _grassMaterial.SetTexture("_BaseMap", AssetDatabase.LoadAssetAtPath<Texture2D>(texturePath));
            _grassMaterial.SetColor("_BaseColor", Color.white);
            EditorUtility.SetDirty(_grassMaterial);

            for (var i = 0; i < GrassVariants; i++)
            {
                var path = $"{ModelFolder}/MeadowGrassPatch_{i + 1}.asset";
                var mesh = AssetDatabase.LoadAssetAtPath<Mesh>(path);
                var fresh = mesh == null;
                if (fresh) mesh = new Mesh();
                FillGrassPatch(mesh, new System.Random(400 + i), false);
                mesh.name = $"MeadowGrassPatch_{i + 1}";
                if (fresh) AssetDatabase.CreateAsset(mesh, path); else EditorUtility.SetDirty(mesh);
                GrassMeshes[i] = mesh;

                // The field tile: the same tufts, one to each square of a 4 x 4 grid, so tiles laid
                // edge to edge cover the ground evenly with no seam and no bald spot.
                path = $"{ModelFolder}/MeadowGrassTile_{i + 1}.asset";
                mesh = AssetDatabase.LoadAssetAtPath<Mesh>(path);
                fresh = mesh == null;
                if (fresh) mesh = new Mesh();
                FillGrassPatch(mesh, new System.Random(500 + i), true);
                mesh.name = $"MeadowGrassTile_{i + 1}";
                if (fresh) AssetDatabase.CreateAsset(mesh, path); else EditorUtility.SetDirty(mesh);
                TileMeshes[i] = mesh;
            }

        }

        private static void FillGrassPatch(Mesh mesh, System.Random rng, bool tile)
        {
            float R(float a, float b) => a + (float)rng.NextDouble() * (b - a);
            var vertices = new List<Vector3>(); var uvs = new List<Vector2>(); var triangles = new List<int>();
            var tufts = tile ? 16 : 14;
            for (var t = 0; t < tufts; t++)
            {
                var a0 = R(0f, Mathf.PI * 2f); var d0 = 0.62f * Mathf.Sqrt(R(0f, 1f));
                var root = new Vector3(Mathf.Cos(a0) * d0, 0f, Mathf.Sin(a0) * d0);
                if (tile)
                {
                    const float cell = GrassTile / 4f;
                    root = new Vector3((t % 4 + R(0.15f, 0.85f)) * cell - GrassTile / 2f, 0f, (t / 4 + R(0.15f, 0.85f)) * cell - GrassTile / 2f);
                }
                var leaves = rng.Next(7, 11);
                var turn = R(0f, Mathf.PI * 2f);
                for (var b = 0; b < leaves; b++)
                {
                    // A leaf leaves the root, rises, arcs outward and droops at the tip. Seen from
                    // above the tuft is a rosette of leaf shapes, not a bunch of spikes.
                    var a = turn + b * Mathf.PI * 2f / leaves + R(-0.3f, 0.3f);
                    var outward = new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a));
                    var side = new Vector3(-outward.z, 0f, outward.x);
                    var reach = R(0.24f, 0.42f);
                    var rise = R(0.10f, 0.22f);
                    var width = R(0.045f, 0.07f);
                    var u = R(0.05f, 0.95f);
                    var i0 = vertices.Count;
                    // Along the leaf: how far out, how high, how wide.
                    var along = new[] { (0f, 0f, 0.55f), (0.3f, 0.8f, 1f), (0.62f, 1f, 0.9f), (0.86f, 0.78f, 0.55f) };
                    foreach (var (o, h, w) in along)
                    {
                        var c = root + outward * reach * o + Vector3.up * rise * h;
                        vertices.Add(c - side * width * w); uvs.Add(new Vector2(u, o));
                        vertices.Add(c + side * width * w); uvs.Add(new Vector2(u, o));
                    }
                    vertices.Add(root + outward * reach + Vector3.up * rise * 0.45f); uvs.Add(new Vector2(u, 1f));
                    // One face; the material draws both sides, with the one upward normal.
                    for (var k = 0; k < 3; k++)
                        foreach (var tri in new[] { 0, 2, 1, 1, 2, 3 }) triangles.Add(i0 + k * 2 + tri);
                    triangles.Add(i0 + 6); triangles.Add(i0 + 8); triangles.Add(i0 + 7);
                }
            }
            mesh.Clear();
            mesh.SetVertices(vertices);
            mesh.SetUVs(0, uvs);
            mesh.SetNormals(Enumerable.Repeat(Vector3.up, vertices.Count).ToList());
            mesh.SetTriangles(triangles, 0);
            mesh.RecalculateBounds();
        }

        private static void Grass(Vector2 at, float scale, Mesh[] meshes = null, float yaw = -1f)
        {
            if (meshes == null && (UnderCover(at) || SandAt(at) > 0.25f)) return;
            var go = new GameObject("Grass");
            go.transform.SetParent(_grass, false);
            go.transform.SetPositionAndRotation(new Vector3(at.x, 0f, at.y), Quaternion.Euler(0f, yaw < 0f ? Range(0f, 360f) : yaw, 0f));
            go.transform.localScale = new Vector3(scale, scale * Range(0.9f, 1.2f), scale);
            // Not static: static batching would bake thousands of copies of these few meshes into the build.
            go.AddComponent<MeshFilter>().sharedMesh = (meshes ?? GrassMeshes)[_rng.Next(GrassVariants)];
            var renderer = go.AddComponent<MeshRenderer>();
            renderer.sharedMaterial = _grassMaterial;
            renderer.shadowCastingMode = ShadowCastingMode.Off;
        }

        // ---- The fence -----------------------------------------------------------------------

        private const float FenceBay = 3f;
        private const int FenceVariants = 3;

        /// <summary>
        /// A weathered post-and-rail fence, one bay per mesh: a post at the origin and two rails
        /// running 3 m along +X to where the next bay's post stands. The variants differ in how
        /// crooked they are.
        /// </summary>
        private static (Mesh[] Meshes, Material Material) EnsureFence()
        {
            MainSceneSetup.EnsureFolder(ModelFolder);
            MainSceneSetup.EnsureFolder(MapMaterialFolder);
            const string materialPath = MapMaterialFolder + "/MeadowFenceWood.mat";
            var material = AssetDatabase.LoadAssetAtPath<Material>(materialPath);
            if (material == null)
            {
                // Written once: the colour is Sahan's to tune after that.
                material = new Material(Shader.Find("Universal Render Pipeline/Lit"));
                material.SetColor("_BaseColor", new Color(0.535f, 0.37f, 0.285f));
                material.SetFloat("_Smoothness", 0.05f);
                AssetDatabase.CreateAsset(material, materialPath);
            }

            var meshes = new Mesh[FenceVariants];
            for (var i = 0; i < FenceVariants; i++)
            {
                var rng = new System.Random(900 + i);
                float R(float a, float b) => a + (float)rng.NextDouble() * (b - a);
                var parts = new List<CombineInstance>();
                void Beam(Vector3 centre, Vector3 size, Quaternion rotation)
                {
                    var cube = GameObject.CreatePrimitive(PrimitiveType.Cube);
                    parts.Add(new CombineInstance { mesh = cube.GetComponent<MeshFilter>().sharedMesh, transform = Matrix4x4.TRS(centre, rotation, size) });
                    Object.DestroyImmediate(cube);
                }
                var postHeight = R(1.45f, 1.6f);
                Beam(new Vector3(0f, postHeight / 2f - 0.05f, 0f), new Vector3(0.24f, postHeight, 0.24f), Quaternion.Euler(R(-3f, 3f), R(-12f, 12f), R(-3f, 3f)));
                // Rails overlap the posts at both ends and never sit quite level.
                Beam(new Vector3(FenceBay / 2f, 1.02f + R(-0.03f, 0.03f), 0.05f), new Vector3(FenceBay + 0.3f, 0.16f, 0.07f), Quaternion.Euler(R(-4f, 4f), 0f, R(-1.6f, 1.6f)));
                Beam(new Vector3(FenceBay / 2f, 0.56f + R(-0.03f, 0.03f), 0.05f), new Vector3(FenceBay + 0.3f, 0.16f, 0.07f), Quaternion.Euler(R(-4f, 4f), 0f, R(-1.6f, 1.6f)));

                var path = $"{ModelFolder}/MeadowFence_{i + 1}.asset";
                var mesh = AssetDatabase.LoadAssetAtPath<Mesh>(path);
                var fresh = mesh == null;
                if (fresh) mesh = new Mesh();
                mesh.Clear();
                mesh.CombineMeshes(parts.ToArray(), true, true);
                mesh.name = $"MeadowFence_{i + 1}";
                mesh.RecalculateBounds();
                if (fresh) AssetDatabase.CreateAsset(mesh, path); else EditorUtility.SetDirty(mesh);
                meshes[i] = mesh;
            }
            return (meshes, material);
        }

        // ---- Edge ----------------------------------------------------------------------------

        private static readonly string[] BeltPalms = { "Tree_Palm_01", "Tree_Palm_02", "Tree_Palm_03", "Tree_Palm_04", "Tree_Palm_Small_02", "Tree_Palm_Small_04", "Tree_Palm_Small_01" };
        private static readonly string[] BeltBushes = { "Bush_01", "Bush_02", "Bush_02", "Bush_03" };

        private static void BuildEdge(Transform map, Rect[] keepClear)
        {
            var edge = Group(map, "Edge");

            // The fence stands just outside the invisible walls, bay after bay round the square.
            var (fenceMeshes, wood) = EnsureFence();
            var fence = Group(edge, "Fence");
            var bays = Mathf.RoundToInt(Half * 2f / FenceBay);
            const float line = Half + 0.35f;
            // start corner, direction, yaw that turns the bay's +X along that direction
            var sides = new (Vector2 Start, Vector2 Step, float Yaw)[]
            {
                (new Vector2(-line, -line), new Vector2(1f, 0f), 0f),
                (new Vector2(line, -line), new Vector2(0f, 1f), -90f),
                (new Vector2(line, line), new Vector2(-1f, 0f), 180f),
                (new Vector2(-line, line), new Vector2(0f, -1f), 90f),
            };
            var bay = line * 2f / bays;
            foreach (var (start, stepDir, yaw) in sides)
                for (var i = 0; i < bays; i++)
                {
                    var at = start + stepDir * (bay * i);
                    var go = new GameObject("Bay");
                    go.transform.SetParent(fence, false);
                    go.transform.SetPositionAndRotation(new Vector3(at.x, 0f, at.y), Quaternion.Euler(0f, yaw, 0f));
                    go.transform.localScale = new Vector3(bay / FenceBay, 1f, 1f);
                    go.isStatic = true;
                    go.AddComponent<MeshFilter>().sharedMesh = fenceMeshes[_rng.Next(FenceVariants)];
                    go.AddComponent<MeshRenderer>().sharedMaterial = wood;
                }

            // The tree belt behind it, thinning with distance.
            var belt = Group(edge, "Trees");
            var placed = new List<Vector2>();
            var outer = Half + Margin - 3f;
            for (var attempt = 0; attempt < 5000; attempt++)
            {
                var p = new Vector2(Range(-outer, outer), Range(-outer, outer));
                var beyond = Mathf.Max(Mathf.Abs(p.x), Mathf.Abs(p.y)) - Half;
                if (beyond < 4.5f) continue;
                if (_rng.NextDouble() < (beyond - 14f) / 40f) continue;
                if (keepClear.Any(r => r.Contains(p))) continue;
                if (placed.Any(o => (o - p).sqrMagnitude < 5.5f * 5.5f)) continue;
                placed.Add(p);
                // Palms, as on the menu's street, with flowering bushes under them.
                var tree = Place(Palm + "Environment/SM_Env_" + Pick(BeltPalms), belt, p, Range(0f, 360f), Range(0.85f, 1.15f), 0f);
                if (_rng.NextDouble() < 0.7) StripColliders(Place(Palm + "Environment/SM_Env_" + Pick(BeltBushes), belt, p + Polar(Range(0f, 360f), Range(1.5f, 3f)), Range(0f, 360f), Range(0.9f, 1.4f), 0f));
                StripColliders(tree); // nobody gets out here
            }

            Wall(edge, "Wall S", new Vector3(0f, 14f, -Half - 0.5f), new Vector3(Half * 2f + 2f, 60f, 1f));
            Wall(edge, "Wall N", new Vector3(0f, 14f, Half + 0.5f), new Vector3(Half * 2f + 2f, 60f, 1f));
            Wall(edge, "Wall W", new Vector3(-Half - 0.5f, 14f, 0f), new Vector3(1f, 60f, Half * 2f + 2f));
            Wall(edge, "Wall E", new Vector3(Half + 0.5f, 14f, 0f), new Vector3(1f, 60f, Half * 2f + 2f));
        }

        private static void Wall(Transform parent, string name, Vector3 centre, Vector3 size)
        {
            var wall = GameObject.CreatePrimitive(PrimitiveType.Cube);
            wall.name = name;
            wall.transform.SetParent(parent, false);
            wall.transform.position = centre;
            wall.transform.localScale = size;
            wall.isStatic = true;
            Object.DestroyImmediate(wall.GetComponent<MeshRenderer>());
            Object.DestroyImmediate(wall.GetComponent<MeshFilter>());
            var modifier = wall.AddComponent<Unity.AI.Navigation.NavMeshModifier>();
            modifier.overrideArea = true;
            modifier.area = 1; // Not Walkable
        }

        // ---- Helpers -------------------------------------------------------------------------

        private static Transform Group(Transform parent, string name)
        {
            var t = new GameObject(name).transform;
            t.SetParent(parent, false);
            return t;
        }

        private static GameObject Place(string path, Transform parent, Vector2 at, float yaw, float scale, float sink)
        {
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(path + ".prefab");
            if (prefab == null) { Debug.LogError($"[Setup] Meadow map: missing prefab {path}."); return new GameObject("Missing"); }
            var go = (GameObject)PrefabUtility.InstantiatePrefab(prefab, parent);
            go.transform.SetPositionAndRotation(new Vector3(at.x, -sink, at.y), Quaternion.Euler(0f, yaw, 0f));
            go.transform.localScale = prefab.transform.localScale * scale;
            foreach (var t in go.GetComponentsInChildren<Transform>(true)) t.gameObject.isStatic = true;
            return go;
        }

        private static void StripColliders(GameObject go)
        {
            foreach (var c in go.GetComponentsInChildren<Collider>(true)) Object.DestroyImmediate(c);
        }

        private static Bounds Bounds(GameObject go)
        {
            var renderers = go.GetComponentsInChildren<Renderer>();
            var b = renderers[0].bounds;
            foreach (var r in renderers) b.Encapsulate(r.bounds);
            return b;
        }

        /// <summary>0 below <paramref name="from"/>, 1 above <paramref name="to"/>, eased between (Mathf.SmoothStep is a different thing: an eased Lerp).</summary>
        private static float Ramp(float from, float to, float x) => Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(from, to, x));

        private static float Range(float min, float max) => min + (float)_rng.NextDouble() * (max - min);
        private static string Pick(string[] from) => from[_rng.Next(from.Length)];

        /// <summary>A ground offset: <paramref name="yaw"/> 0 is +Z (as a transform's forward), 90 is +X.</summary>
        private static Vector2 Polar(float yaw, float distance)
        {
            var a = yaw * Mathf.Deg2Rad;
            return new Vector2(Mathf.Sin(a), Mathf.Cos(a)) * distance;
        }
    }
}
