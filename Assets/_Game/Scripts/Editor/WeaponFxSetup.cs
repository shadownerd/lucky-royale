using System.IO;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

namespace Game.Editor
{
    /// <summary>
    /// The particle effects of the heavy weapons: the RPG's rocket with its flame and smoke trail,
    /// and the explosion every splash weapon ends in. Each prefab is made once; after that it is
    /// Sahan's to tune in the Inspector and these leave it alone (delete a prefab to get the
    /// coded one back). Game.Client's ProjectileEffects flies and plays them.
    ///
    /// <see cref="RenderPreview"/> draws both to PNGs without Play mode.
    /// </summary>
    public static class WeaponFxSetup
    {
        public const string RocketPath = MainSceneSetup.FxFolder + "/RpgRocket.prefab";
        public const string ExplosionPath = MainSceneSetup.FxFolder + "/BlastExplosion.prefab";
        public const string MeleeHitPath = MainSceneSetup.FxFolder + "/MeleeHit.prefab";
        public const string RockHitPath = MainSceneSetup.FxFolder + "/RockHit.prefab";
        public const string SparkHitPath = MainSceneSetup.FxFolder + "/SparkHit.prefab";
        public const string PelletHitPath = MainSceneSetup.FxFolder + "/PelletHit.prefab";
        public const string HeavyHitPath = MainSceneSetup.FxFolder + "/HeavyHit.prefab";
        public const string FlarePath = MainSceneSetup.FxFolder + "/Flare.prefab";
        public const string FlareBurstPath = MainSceneSetup.FxFolder + "/FlareBurst.prefab";
        public const string GrenadePath = MainSceneSetup.FxFolder + "/LauncherGrenade.prefab";
        private const string GrenadeModelPath = "Assets/PolygonBattleRoyale/Prefabs/Weapons/SM_Wep_Grenade_Ammo_01.prefab";
        private const string TextureFolder = "Assets/_Game/Art/FX";
        private const string SoftTexturePath = TextureFolder + "/FxSoft.png";
        private const string MaterialFolder = "Assets/_Game/Art/Materials";
        private const string RocketModelPath = "Assets/PolygonBattleRoyale/Prefabs/Weapons/SM_Wep_RPG_Rocket_Active_01.prefab";

        // ---- Shared pieces ------------------------------------------------------------------------

        /// <summary>A white disc with a solid middle and a soft rim: one smoke puff, one lick of fire.</summary>
        private static Texture2D EnsureSoftTexture()
        {
            var existing = AssetDatabase.LoadAssetAtPath<Texture2D>(SoftTexturePath);
            if (existing != null) return existing;

            MainSceneSetup.EnsureFolder(TextureFolder);
            const int size = 64;
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, false);
            for (var y = 0; y < size; y++)
            for (var x = 0; x < size; x++)
            {
                var r = Vector2.Distance(new Vector2(x + 0.5f, y + 0.5f), Vector2.one * (size * 0.5f)) / (size * 0.5f);
                tex.SetPixel(x, y, new Color(1f, 1f, 1f, Mathf.SmoothStep(1f, 0f, Mathf.InverseLerp(0.3f, 1f, r))));
            }
            File.WriteAllBytes(SoftTexturePath, tex.EncodeToPNG());
            Object.DestroyImmediate(tex);
            AssetDatabase.ImportAsset(SoftTexturePath);
            var importer = (TextureImporter)AssetImporter.GetAtPath(SoftTexturePath);
            importer.alphaIsTransparency = true;
            importer.wrapMode = TextureWrapMode.Clamp;
            importer.SaveAndReimport();
            return AssetDatabase.LoadAssetAtPath<Texture2D>(SoftTexturePath);
        }

        /// <summary>
        /// A particle material on one of the plain built-in particle shaders (they draw under URP as
        /// unlit passes and take the particles' own colours). Referenced by the prefabs, so the
        /// shader ships in the builds.
        /// </summary>
        private static Material EnsureParticleMaterial(string name, bool additive)
        {
            var path = $"{MaterialFolder}/{name}.mat";
            var mat = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (mat != null) return mat;
            var shader = Shader.Find(additive ? "Legacy Shaders/Particles/Additive" : "Legacy Shaders/Particles/Alpha Blended");
            mat = new Material(shader != null ? shader : Shader.Find("Sprites/Default"));
            mat.mainTexture = EnsureSoftTexture();
            AssetDatabase.CreateAsset(mat, path);
            return mat;
        }

        private static ParticleSystem.MinMaxCurve Range(float min, float max) => new(min, max);

        private static ParticleSystem.MinMaxGradient Fade(params (float Time, Color Color)[] keys)
        {
            var colors = new GradientColorKey[keys.Length];
            var alphas = new GradientAlphaKey[keys.Length];
            for (var i = 0; i < keys.Length; i++)
            {
                colors[i] = new GradientColorKey(keys[i].Color, keys[i].Time);
                alphas[i] = new GradientAlphaKey(keys[i].Color.a, keys[i].Time);
            }
            var gradient = new Gradient();
            gradient.SetKeys(colors, alphas);
            return new ParticleSystem.MinMaxGradient(gradient);
        }

        private static ParticleSystem.MinMaxCurve Curve(params (float Time, float Value)[] keys)
        {
            var curve = new AnimationCurve();
            foreach (var key in keys) curve.AddKey(key.Time, key.Value);
            for (var i = 0; i < curve.length; i++) curve.SmoothTangents(i, 0f);
            return new ParticleSystem.MinMaxCurve(1f, curve);
        }

        /// <summary>A stopped particle system on a new child, with the settings every one here shares.</summary>
        private static ParticleSystem Emitter(Transform parent, string name, Material material, int sortingOrder, out ParticleSystemRenderer renderer)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            return Emitter(go, material, sortingOrder, out renderer);
        }

        private static ParticleSystem Emitter(GameObject go, Material material, int sortingOrder, out ParticleSystemRenderer renderer)
        {
            var ps = go.AddComponent<ParticleSystem>();
            ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            var main = ps.main;
            main.playOnAwake = true;
            main.startRotation = Range(0f, Mathf.PI * 2f);
            renderer = go.GetComponent<ParticleSystemRenderer>();
            renderer.sharedMaterial = material;
            renderer.sortingOrder = sortingOrder;
            renderer.shadowCastingMode = ShadowCastingMode.Off;
            renderer.receiveShadows = false;
            return ps;
        }

        /// <summary>A part of a one-shot effect: plays once, in the prefab's own space, and scales with it.</summary>
        private static void Common(ParticleSystem ps, float delay = 0f)
        {
            var main = ps.main;
            main.loop = false;
            main.duration = 1f;
            main.startDelay = delay;
            main.simulationSpace = ParticleSystemSimulationSpace.Local;
            main.scalingMode = ParticleSystemScalingMode.Hierarchy;
            main.maxParticles = 40;
        }

        private static void Burst(ParticleSystem ps, int count)
        {
            var emission = ps.emission;
            emission.rateOverTime = 0f;
            emission.SetBursts(new[] { new ParticleSystem.Burst(0f, count) });
        }

        // ---- The rocket -----------------------------------------------------------------------------

        /// <summary>
        /// The RPG's projectile: the pack's rocket, nose along +Z, a short flame at its tail and
        /// grey smoke left behind it in the world (a puff every 12 cm, so the trail is as dense at
        /// any speed). The smoke outlives the rocket; ProjectileEffects lets it fade.
        /// </summary>
        public static GameObject EnsureRocket()
        {
            var existing = AssetDatabase.LoadAssetAtPath<GameObject>(RocketPath);
            if (existing != null) return existing;

            var smokeMat = EnsureParticleMaterial("FxSmoke", false);
            var fireMat = EnsureParticleMaterial("FxFire", true);

            var root = new GameObject("RpgRocket");
            const float tail = -0.42f;

            var source = AssetDatabase.LoadAssetAtPath<GameObject>(RocketModelPath);
            var sourceFilter = source != null ? source.GetComponentInChildren<MeshFilter>() : null;
            if (sourceFilter != null)
            {
                var model = new GameObject("Model");
                model.transform.SetParent(root.transform, false);
                model.transform.localScale = Vector3.one * 0.8f;
                model.AddComponent<MeshFilter>().sharedMesh = sourceFilter.sharedMesh;
                var renderer = model.AddComponent<MeshRenderer>();
                renderer.sharedMaterials = sourceFilter.GetComponent<MeshRenderer>().sharedMaterials;
                renderer.shadowCastingMode = ShadowCastingMode.Off;
            }
            else
            {
                Debug.LogWarning($"[Setup] Rocket model not found at {RocketModelPath}; the rocket is smoke and flame only.");
            }

            // Flame: stays with the rocket, blown out of the tail.
            var flame = Emitter(root.transform, "Flame", fireMat, 2, out _);
            flame.transform.localPosition = new Vector3(0f, 0f, tail);
            flame.transform.localRotation = Quaternion.Euler(0f, 180f, 0f);
            {
                var main = flame.main;
                main.loop = true;
                main.duration = 1f;
                main.startLifetime = Range(0.08f, 0.15f);
                main.startSpeed = Range(2f, 4.5f);
                main.startSize = Range(0.22f, 0.36f);
                main.simulationSpace = ParticleSystemSimulationSpace.Local;
                main.maxParticles = 40;
                var emission = flame.emission;
                emission.rateOverTime = 70f;
                var shape = flame.shape;
                shape.shapeType = ParticleSystemShapeType.Cone;
                shape.angle = 6f;
                shape.radius = 0.03f;
                var color = flame.colorOverLifetime;
                color.enabled = true;
                color.color = Fade((0f, new Color(1f, 0.95f, 0.7f, 1f)), (0.4f, new Color(1f, 0.6f, 0.15f, 0.9f)), (1f, new Color(0.9f, 0.25f, 0.05f, 0f)));
                var size = flame.sizeOverLifetime;
                size.enabled = true;
                size.size = Curve((0f, 1f), (1f, 0.25f));
            }

            // Smoke: left in the world where the rocket has been.
            var smoke = Emitter(root.transform, "Smoke", smokeMat, 0, out _);
            smoke.transform.localPosition = new Vector3(0f, 0f, tail);
            {
                var main = smoke.main;
                main.loop = true;
                main.duration = 1f;
                main.startLifetime = Range(0.8f, 1.3f);
                main.startSpeed = Range(0f, 0.3f);
                main.startSize = Range(0.45f, 0.7f);
                main.simulationSpace = ParticleSystemSimulationSpace.World;
                main.maxParticles = 400;
                var emission = smoke.emission;
                emission.rateOverTime = 0f;
                emission.rateOverDistance = 8f;
                var shape = smoke.shape;
                shape.shapeType = ParticleSystemShapeType.Sphere;
                shape.radius = 0.05f;
                var color = smoke.colorOverLifetime;
                color.enabled = true;
                color.color = Fade(
                    (0f, new Color(1f, 0.72f, 0.38f, 0.9f)), (0.07f, new Color(0.86f, 0.86f, 0.86f, 0.75f)),
                    (0.5f, new Color(0.66f, 0.66f, 0.66f, 0.5f)), (1f, new Color(0.55f, 0.55f, 0.55f, 0f)));
                var size = smoke.sizeOverLifetime;
                size.enabled = true;
                size.size = Curve((0f, 0.6f), (0.3f, 1.3f), (1f, 2f));
                var spin = smoke.rotationOverLifetime;
                spin.enabled = true;
                spin.z = Range(-0.8f, 0.8f);
                var drift = smoke.velocityOverLifetime;
                drift.enabled = true;
                drift.space = ParticleSystemSimulationSpace.World;
                drift.x = Range(-0.15f, 0.15f);
                drift.y = Range(0.25f, 0.6f);
                drift.z = Range(-0.15f, 0.15f);
            }

            var prefab = PrefabUtility.SaveAsPrefabAsset(root, RocketPath);
            Object.DestroyImmediate(root);
            return prefab;
        }

        // ---- The explosion --------------------------------------------------------------------------

        /// <summary>
        /// What a rocket, a grenade or a flare ends in: a flash, a ball of fire, sparks and bits
        /// thrown out, and dark smoke that rises and thins. Built one metre in radius;
        /// ProjectileEffects scales the whole thing to the weapon's splash radius, which is why
        /// every part simulates in local space and scales with the hierarchy.
        /// </summary>
        public static GameObject EnsureExplosion()
        {
            var existing = AssetDatabase.LoadAssetAtPath<GameObject>(ExplosionPath);
            if (existing != null) return existing;

            var smokeMat = EnsureParticleMaterial("FxSmoke", false);
            var fireMat = EnsureParticleMaterial("FxFire", true);
            var debrisMat = MainSceneSetup.EnsureLitMaterial("FxDebris", new Color(0.2f, 0.18f, 0.16f));

            var root = new GameObject("BlastExplosion");

            // Fire: the ball itself.
            var fire = Emitter(root, fireMat, 2, out _);
            Common(fire);
            Burst(fire, 16);
            {
                var main = fire.main;
                main.startLifetime = Range(0.3f, 0.55f);
                main.startSpeed = Range(0.9f, 2.2f);
                main.startSize = Range(0.55f, 0.95f);
                var shape = fire.shape;
                shape.shapeType = ParticleSystemShapeType.Sphere;
                shape.radius = 0.15f;
                var drag = fire.limitVelocityOverLifetime;
                drag.enabled = true;
                drag.drag = 3f;
                var color = fire.colorOverLifetime;
                color.enabled = true;
                color.color = Fade(
                    (0f, new Color(1f, 0.97f, 0.78f, 1f)), (0.25f, new Color(1f, 0.68f, 0.2f, 1f)),
                    (0.6f, new Color(0.85f, 0.3f, 0.08f, 0.8f)), (1f, new Color(0.25f, 0.1f, 0.05f, 0f)));
                var size = fire.sizeOverLifetime;
                size.enabled = true;
                size.size = Curve((0f, 0.45f), (0.2f, 1.1f), (1f, 0.75f));
            }

            // Flash: one bright disc for a tenth of a second.
            var flash = Emitter(root.transform, "Flash", fireMat, 3, out _);
            Common(flash);
            Burst(flash, 1);
            {
                var main = flash.main;
                main.startLifetime = 0.12f;
                main.startSpeed = 0f;
                main.startSize = 2.6f;
                var shape = flash.shape;
                shape.enabled = false;
                var color = flash.colorOverLifetime;
                color.enabled = true;
                color.color = Fade((0f, new Color(1f, 0.95f, 0.8f, 1f)), (1f, new Color(1f, 0.7f, 0.3f, 0f)));
            }

            // Smoke: comes out from behind the fire, rises and thins.
            var smoke = Emitter(root.transform, "Smoke", smokeMat, 1, out _);
            Common(smoke, 0.06f);
            Burst(smoke, 12);
            {
                var main = smoke.main;
                main.startLifetime = Range(1f, 1.6f);
                main.startSpeed = Range(0.3f, 0.9f);
                main.startSize = Range(0.55f, 0.95f);
                var shape = smoke.shape;
                shape.shapeType = ParticleSystemShapeType.Sphere;
                shape.radius = 0.3f;
                var drag = smoke.limitVelocityOverLifetime;
                drag.enabled = true;
                drag.drag = 2f;
                var rise = smoke.velocityOverLifetime;
                rise.enabled = true;
                rise.space = ParticleSystemSimulationSpace.Local;
                rise.x = Range(0f, 0f);
                rise.y = Range(0.3f, 0.6f);
                rise.z = Range(0f, 0f);
                var color = smoke.colorOverLifetime;
                color.enabled = true;
                color.color = Fade(
                    (0f, new Color(0.2f, 0.17f, 0.15f, 0.85f)), (0.4f, new Color(0.34f, 0.33f, 0.32f, 0.6f)),
                    (1f, new Color(0.45f, 0.45f, 0.45f, 0f)));
                var size = smoke.sizeOverLifetime;
                size.enabled = true;
                size.size = Curve((0f, 0.6f), (0.3f, 1.15f), (1f, 1.6f));
                var spin = smoke.rotationOverLifetime;
                spin.enabled = true;
                spin.z = Range(-0.6f, 0.6f);
            }

            // Sparks: bright streaks thrown outward.
            var sparks = Emitter(root.transform, "Sparks", fireMat, 3, out var sparkRenderer);
            Common(sparks);
            Burst(sparks, 18);
            {
                var main = sparks.main;
                main.startLifetime = Range(0.25f, 0.5f);
                main.startSpeed = Range(2f, 4.2f);
                main.startSize = Range(0.05f, 0.09f);
                main.gravityModifier = 0.5f;
                var shape = sparks.shape;
                shape.shapeType = ParticleSystemShapeType.Sphere;
                shape.radius = 0.1f;
                var color = sparks.colorOverLifetime;
                color.enabled = true;
                color.color = Fade((0f, new Color(1f, 0.95f, 0.7f, 1f)), (0.6f, new Color(1f, 0.6f, 0.15f, 1f)), (1f, new Color(1f, 0.4f, 0.1f, 0f)));
                sparkRenderer.renderMode = ParticleSystemRenderMode.Stretch;
                sparkRenderer.lengthScale = 2f;
                sparkRenderer.velocityScale = 0.06f;
            }

            // Bits: small dark cubes thrown up and out, falling back.
            var debris = Emitter(root.transform, "Debris", debrisMat, 0, out var debrisRenderer);
            debris.transform.localRotation = Quaternion.Euler(-90f, 0f, 0f);
            Common(debris);
            Burst(debris, 16);
            {
                var main = debris.main;
                main.startLifetime = Range(0.5f, 0.9f);
                main.startSpeed = Range(1.4f, 3f);
                main.startSize = Range(0.025f, 0.055f);
                main.startRotation3D = true;
                main.startRotationX = Range(0f, Mathf.PI * 2f);
                main.startRotationY = Range(0f, Mathf.PI * 2f);
                main.startRotationZ = Range(0f, Mathf.PI * 2f);
                main.gravityModifier = 1.2f;
                var shape = debris.shape;
                shape.shapeType = ParticleSystemShapeType.Cone;
                shape.angle = 60f;
                shape.radius = 0.1f;
                var size = debris.sizeOverLifetime;
                size.enabled = true;
                size.size = Curve((0f, 1f), (0.7f, 1f), (1f, 0f));
                debrisRenderer.renderMode = ParticleSystemRenderMode.Mesh;
                debrisRenderer.mesh = Resources.GetBuiltinResource<Mesh>("Cube.fbx");
            }

            var prefab = PrefabUtility.SaveAsPrefabAsset(root, ExplosionPath);
            Object.DestroyImmediate(root);
            return prefab;
        }

        // ---- Melee and rock hits -------------------------------------------------------------------

        /// <summary>
        /// A fist, bat, machete or pan landing: a quick white flash, short bright streaks flung
        /// back from the blow and a little pale dust. Its +Z is turned back toward the attacker
        /// by ProjectileEffects, like the bullet hit.
        /// </summary>
        public static GameObject EnsureMeleeHit()
        {
            var existing = AssetDatabase.LoadAssetAtPath<GameObject>(MeleeHitPath);
            if (existing != null) return existing;

            var dustMat = EnsureParticleMaterial("FxSmoke", false);
            var glowMat = EnsureParticleMaterial("FxFire", true);
            var root = new GameObject("MeleeHit");

            // Streaks: the "thwack" lines.
            var streaks = Emitter(root, glowMat, 2, out var streakRenderer);
            Common(streaks);
            Burst(streaks, 9);
            {
                var main = streaks.main;
                main.startLifetime = Range(0.12f, 0.22f);
                main.startSpeed = Range(3.5f, 7f);
                main.startSize = Range(0.07f, 0.12f);
                var shape = streaks.shape;
                shape.shapeType = ParticleSystemShapeType.Cone;
                shape.angle = 55f;
                shape.radius = 0.05f;
                var color = streaks.colorOverLifetime;
                color.enabled = true;
                color.color = Fade((0f, new Color(1f, 1f, 0.95f, 1f)), (0.6f, new Color(1f, 0.95f, 0.75f, 0.9f)), (1f, new Color(1f, 0.9f, 0.6f, 0f)));
                streakRenderer.renderMode = ParticleSystemRenderMode.Stretch;
                streakRenderer.lengthScale = 2f;
                streakRenderer.velocityScale = 0.07f;
            }

            // Flash: one soft white disc for a moment.
            var flash = Emitter(root.transform, "Flash", glowMat, 3, out _);
            Common(flash);
            Burst(flash, 1);
            {
                var main = flash.main;
                main.startLifetime = 0.09f;
                main.startSpeed = 0f;
                main.startSize = 0.9f;
                var shape = flash.shape;
                shape.enabled = false;
                var color = flash.colorOverLifetime;
                color.enabled = true;
                color.color = Fade((0f, new Color(1f, 1f, 0.95f, 0.9f)), (1f, new Color(1f, 0.95f, 0.8f, 0f)));
                var size = flash.sizeOverLifetime;
                size.enabled = true;
                size.size = Curve((0f, 0.5f), (1f, 1.2f));
            }

            // Dust: a few pale puffs that hang for a moment.
            var dust = Emitter(root.transform, "Dust", dustMat, 1, out _);
            Common(dust);
            Burst(dust, 5);
            {
                var main = dust.main;
                main.startLifetime = Range(0.3f, 0.5f);
                main.startSpeed = Range(0.6f, 1.6f);
                main.startSize = Range(0.22f, 0.36f);
                var shape = dust.shape;
                shape.shapeType = ParticleSystemShapeType.Cone;
                shape.angle = 60f;
                shape.radius = 0.08f;
                var drag = dust.limitVelocityOverLifetime;
                drag.enabled = true;
                drag.drag = 3f;
                var color = dust.colorOverLifetime;
                color.enabled = true;
                color.color = Fade((0f, new Color(0.95f, 0.93f, 0.88f, 0.6f)), (1f, new Color(0.9f, 0.9f, 0.88f, 0f)));
                var size = dust.sizeOverLifetime;
                size.enabled = true;
                size.size = Curve((0f, 0.6f), (1f, 1.5f));
            }

            var prefab = PrefabUtility.SaveAsPrefabAsset(root, MeleeHitPath);
            Object.DestroyImmediate(root);
            return prefab;
        }

        /// <summary>
        /// A thrown rock landing: it breaks into grey chips that fly back and fall, in a puff of
        /// stone dust. Turned back toward the thrower by ProjectileEffects.
        /// </summary>
        public static GameObject EnsureRockHit()
        {
            var existing = AssetDatabase.LoadAssetAtPath<GameObject>(RockHitPath);
            if (existing != null) return existing;

            var dustMat = EnsureParticleMaterial("FxSmoke", false);
            var chipMat = MainSceneSetup.EnsureLitMaterial("FxRock", new Color(0.45f, 0.42f, 0.4f));
            var root = new GameObject("RockHit");

            // Chips: bits of the rock.
            var chips = Emitter(root, chipMat, 0, out var chipRenderer);
            Common(chips);
            Burst(chips, 10);
            {
                var main = chips.main;
                main.startLifetime = Range(0.35f, 0.65f);
                main.startSpeed = Range(2f, 5f);
                main.startSize = Range(0.06f, 0.14f);
                main.startRotation3D = true;
                main.startRotationX = Range(0f, Mathf.PI * 2f);
                main.startRotationY = Range(0f, Mathf.PI * 2f);
                main.startRotationZ = Range(0f, Mathf.PI * 2f);
                main.gravityModifier = 1.6f;
                var shape = chips.shape;
                shape.shapeType = ParticleSystemShapeType.Cone;
                shape.angle = 50f;
                shape.radius = 0.06f;
                var size = chips.sizeOverLifetime;
                size.enabled = true;
                size.size = Curve((0f, 1f), (0.6f, 1f), (1f, 0f));
                var spin = chips.rotationOverLifetime;
                spin.enabled = true;
                spin.separateAxes = true;
                spin.x = Range(-7f, 7f);
                spin.y = Range(-7f, 7f);
                spin.z = Range(-7f, 7f);
                chipRenderer.renderMode = ParticleSystemRenderMode.Mesh;
                chipRenderer.mesh = Resources.GetBuiltinResource<Mesh>("Cube.fbx");
            }

            // Dust: stone-grey puffs.
            var dust = Emitter(root.transform, "Dust", dustMat, 1, out _);
            Common(dust);
            Burst(dust, 7);
            {
                var main = dust.main;
                main.startLifetime = Range(0.4f, 0.7f);
                main.startSpeed = Range(0.5f, 1.8f);
                main.startSize = Range(0.28f, 0.45f);
                var shape = dust.shape;
                shape.shapeType = ParticleSystemShapeType.Sphere;
                shape.radius = 0.1f;
                var drag = dust.limitVelocityOverLifetime;
                drag.enabled = true;
                drag.drag = 3f;
                var color = dust.colorOverLifetime;
                color.enabled = true;
                color.color = Fade((0f, new Color(0.72f, 0.69f, 0.64f, 0.7f)), (1f, new Color(0.75f, 0.73f, 0.7f, 0f)));
                var size = dust.sizeOverLifetime;
                size.enabled = true;
                size.size = Curve((0f, 0.6f), (1f, 1.6f));
            }

            var prefab = PrefabUtility.SaveAsPrefabAsset(root, RockHitPath);
            Object.DestroyImmediate(root);
            return prefab;
        }

        // ---- Building blocks for the one-shot hits ---------------------------------------------------

        private static readonly Color HotWhite = new(1f, 0.97f, 0.8f, 1f);
        private static readonly Color HotOrange = new(1f, 0.6f, 0.15f, 1f);

        private static Color Clear(Color c) => new(c.r, c.g, c.b, 0f);

        /// <summary>Bright streaks flung out in a cone along +Z (0 degrees = in every direction), fading from one colour to the next.</summary>
        private static ParticleSystem Streaks(GameObject go, Material mat, int count, float cone, Vector2 speed, Vector2 life, Vector2 size, float gravity, Color from, Color to)
        {
            var ps = Emitter(go, mat, 2, out var renderer);
            Common(ps);
            Burst(ps, count);
            var main = ps.main;
            main.startLifetime = Range(life.x, life.y);
            main.startSpeed = Range(speed.x, speed.y);
            main.startSize = Range(size.x, size.y);
            main.gravityModifier = gravity;
            var shape = ps.shape;
            shape.shapeType = cone > 0f ? ParticleSystemShapeType.Cone : ParticleSystemShapeType.Sphere;
            shape.angle = cone;
            shape.radius = 0.05f;
            var color = ps.colorOverLifetime;
            color.enabled = true;
            color.color = Fade((0f, from), (0.6f, to), (1f, Clear(to)));
            renderer.renderMode = ParticleSystemRenderMode.Stretch;
            renderer.lengthScale = 2f;
            renderer.velocityScale = 0.06f;
            return ps;
        }

        /// <summary>One soft disc that swells and is gone.</summary>
        private static ParticleSystem FlashDisc(GameObject go, Material mat, float size, float life, Color from, Color to)
        {
            var ps = Emitter(go, mat, 3, out _);
            Common(ps);
            Burst(ps, 1);
            var main = ps.main;
            main.startLifetime = life;
            main.startSpeed = 0f;
            main.startSize = size;
            var shape = ps.shape;
            shape.enabled = false;
            var color = ps.colorOverLifetime;
            color.enabled = true;
            color.color = Fade((0f, from), (1f, Clear(to)));
            var grow = ps.sizeOverLifetime;
            grow.enabled = true;
            grow.size = Curve((0f, 0.5f), (1f, 1.2f));
            return ps;
        }

        /// <summary>Soft puffs (dust, smoke, a ball of fire) that push out, slow down, swell and fade.</summary>
        private static ParticleSystem Puffs(GameObject go, Material mat, int order, int count, float cone, Vector2 speed, Vector2 life, Vector2 size, float rise, float delay, params (float Time, Color Color)[] colors)
        {
            var ps = Emitter(go, mat, order, out _);
            Common(ps, delay);
            Burst(ps, count);
            var main = ps.main;
            main.startLifetime = Range(life.x, life.y);
            main.startSpeed = Range(speed.x, speed.y);
            main.startSize = Range(size.x, size.y);
            var shape = ps.shape;
            shape.shapeType = cone > 0f ? ParticleSystemShapeType.Cone : ParticleSystemShapeType.Sphere;
            shape.angle = cone;
            shape.radius = 0.1f;
            var drag = ps.limitVelocityOverLifetime;
            drag.enabled = true;
            drag.drag = 3f;
            if (rise != 0f)
            {
                var up = ps.velocityOverLifetime;
                up.enabled = true;
                up.space = ParticleSystemSimulationSpace.World;
                up.x = Range(0f, 0f);
                up.y = Range(rise * 0.6f, rise);
                up.z = Range(0f, 0f);
            }
            var color = ps.colorOverLifetime;
            color.enabled = true;
            color.color = Fade(colors);
            var grow = ps.sizeOverLifetime;
            grow.enabled = true;
            grow.size = Curve((0f, 0.6f), (0.3f, 1.15f), (1f, 1.6f));
            return ps;
        }

        /// <summary>Small tumbling cubes thrown out in a cone along +Z, falling and shrinking away.</summary>
        private static ParticleSystem Chips(GameObject go, Material mat, int count, float cone, Vector2 speed, Vector2 life, Vector2 size)
        {
            var ps = Emitter(go, mat, 0, out var renderer);
            Common(ps);
            Burst(ps, count);
            var main = ps.main;
            main.startLifetime = Range(life.x, life.y);
            main.startSpeed = Range(speed.x, speed.y);
            main.startSize = Range(size.x, size.y);
            main.startRotation3D = true;
            main.startRotationX = Range(0f, Mathf.PI * 2f);
            main.startRotationY = Range(0f, Mathf.PI * 2f);
            main.startRotationZ = Range(0f, Mathf.PI * 2f);
            main.gravityModifier = 1.6f;
            var shape = ps.shape;
            shape.shapeType = ParticleSystemShapeType.Cone;
            shape.angle = cone;
            shape.radius = 0.04f;
            var shrink = ps.sizeOverLifetime;
            shrink.enabled = true;
            shrink.size = Curve((0f, 1f), (0.6f, 1f), (1f, 0f));
            var spin = ps.rotationOverLifetime;
            spin.enabled = true;
            spin.separateAxes = true;
            spin.x = Range(-8f, 8f);
            spin.y = Range(-8f, 8f);
            spin.z = Range(-8f, 8f);
            renderer.renderMode = ParticleSystemRenderMode.Mesh;
            renderer.mesh = Resources.GetBuiltinResource<Mesh>("Cube.fbx");
            return ps;
        }

        private static GameObject Child(GameObject parent, string name)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent.transform, false);
            return go;
        }

        private static GameObject Save(GameObject root, string path)
        {
            var prefab = PrefabUtility.SaveAsPrefabAsset(root, path);
            Object.DestroyImmediate(root);
            return prefab;
        }

        // ---- The other guns' hits (the pistol keeps WeaponSetup's BulletHit) ---------------------------

        /// <summary>The fast guns (SMG, assault rifle, machine gun): a spray of hot sparks and a small flash, light enough to be played many times a second.</summary>
        public static GameObject EnsureSparkHit()
        {
            var existing = AssetDatabase.LoadAssetAtPath<GameObject>(SparkHitPath);
            if (existing != null) return existing;
            var glow = EnsureParticleMaterial("FxFire", true);

            var root = new GameObject("SparkHit");
            Streaks(root, glow, 8, 42f, new Vector2(5f, 11f), new Vector2(0.1f, 0.24f), new Vector2(0.05f, 0.09f), 1f, HotWhite, HotOrange);
            FlashDisc(Child(root, "Flash"), glow, 0.45f, 0.06f, HotWhite, HotOrange);
            return Save(root, SparkHitPath);
        }

        /// <summary>A shotgun pellet: a small puff of dust and a couple of chips. One per pellet, so it is kept tiny.</summary>
        public static GameObject EnsurePelletHit()
        {
            var existing = AssetDatabase.LoadAssetAtPath<GameObject>(PelletHitPath);
            if (existing != null) return existing;
            var dust = EnsureParticleMaterial("FxSmoke", false);
            var chip = MainSceneSetup.EnsureUnlitMaterial("FxHit", new Color(2.4f, 1.8f, 0.7f));

            var root = new GameObject("PelletHit");
            Puffs(root, dust, 1, 3, 50f, new Vector2(0.6f, 1.6f), new Vector2(0.25f, 0.4f), new Vector2(0.16f, 0.26f), 0f, 0f,
                (0f, new Color(0.9f, 0.87f, 0.8f, 0.65f)), (1f, new Color(0.85f, 0.84f, 0.8f, 0f)));
            Chips(Child(root, "Chips"), chip, 4, 45f, new Vector2(3f, 6f), new Vector2(0.15f, 0.3f), new Vector2(0.05f, 0.1f));
            return Save(root, PelletHitPath);
        }

        /// <summary>The hard hitters (sniper, revolver): a flash, long sparks, a shower of chips and a kick of dust.</summary>
        public static GameObject EnsureHeavyHit()
        {
            var existing = AssetDatabase.LoadAssetAtPath<GameObject>(HeavyHitPath);
            if (existing != null) return existing;
            var dust = EnsureParticleMaterial("FxSmoke", false);
            var glow = EnsureParticleMaterial("FxFire", true);
            var chip = MainSceneSetup.EnsureUnlitMaterial("FxHit", new Color(2.4f, 1.8f, 0.7f));

            var root = new GameObject("HeavyHit");
            Chips(root, chip, 10, 48f, new Vector2(4f, 10f), new Vector2(0.25f, 0.5f), new Vector2(0.06f, 0.12f));
            FlashDisc(Child(root, "Flash"), glow, 1.2f, 0.09f, HotWhite, HotOrange);
            Streaks(Child(root, "Sparks"), glow, 10, 50f, new Vector2(7f, 14f), new Vector2(0.14f, 0.3f), new Vector2(0.06f, 0.1f), 0.8f, HotWhite, HotOrange);
            Puffs(Child(root, "Dust"), dust, 1, 6, 55f, new Vector2(0.8f, 2.2f), new Vector2(0.4f, 0.7f), new Vector2(0.28f, 0.45f), 0.3f, 0f,
                (0f, new Color(0.9f, 0.87f, 0.8f, 0.7f)), (1f, new Color(0.85f, 0.84f, 0.8f, 0f)));
            return Save(root, HeavyHitPath);
        }

        // ---- The flare ----------------------------------------------------------------------------------

        private static readonly Color FlareWhite = new(1f, 0.85f, 0.8f, 1f);
        private static readonly Color FlareRed = new(1f, 0.22f, 0.16f, 1f);

        /// <summary>
        /// The flare gun's shot: no body, only light. A glaring red-white ball, sparks dropping off
        /// it and thin reddish smoke left along its arc.
        /// </summary>
        public static GameObject EnsureFlare()
        {
            var existing = AssetDatabase.LoadAssetAtPath<GameObject>(FlarePath);
            if (existing != null) return existing;
            var smokeMat = EnsureParticleMaterial("FxSmoke", false);
            var glow = EnsureParticleMaterial("FxFire", true);

            var root = new GameObject("Flare");

            // Core: redrawn many times a second so it flickers.
            var core = Emitter(root.transform, "Core", glow, 3, out _);
            {
                var main = core.main;
                main.loop = true;
                main.duration = 1f;
                main.startLifetime = Range(0.06f, 0.12f);
                main.startSpeed = 0f;
                main.startSize = Range(0.55f, 0.85f);
                main.simulationSpace = ParticleSystemSimulationSpace.Local;
                main.maxParticles = 20;
                var emission = core.emission;
                emission.rateOverTime = 50f;
                var shape = core.shape;
                shape.shapeType = ParticleSystemShapeType.Sphere;
                shape.radius = 0.03f;
                var color = core.colorOverLifetime;
                color.enabled = true;
                color.color = Fade((0f, FlareWhite), (0.5f, FlareRed), (1f, Clear(FlareRed)));
            }

            // Sparks: shed along the way, falling.
            var sparks = Emitter(root.transform, "Sparks", glow, 2, out var sparkRenderer);
            {
                var main = sparks.main;
                main.loop = true;
                main.duration = 1f;
                main.startLifetime = Range(0.3f, 0.55f);
                main.startSpeed = Range(0.5f, 2.2f);
                main.startSize = Range(0.06f, 0.11f);
                main.gravityModifier = 0.7f;
                main.simulationSpace = ParticleSystemSimulationSpace.World;
                main.maxParticles = 200;
                var emission = sparks.emission;
                emission.rateOverTime = 0f;
                emission.rateOverDistance = 6f;
                var shape = sparks.shape;
                shape.shapeType = ParticleSystemShapeType.Sphere;
                shape.radius = 0.06f;
                var color = sparks.colorOverLifetime;
                color.enabled = true;
                color.color = Fade((0f, FlareWhite), (0.5f, FlareRed), (1f, Clear(FlareRed)));
                sparkRenderer.renderMode = ParticleSystemRenderMode.Stretch;
                sparkRenderer.lengthScale = 1.5f;
                sparkRenderer.velocityScale = 0.05f;
            }

            // Smoke: thin and tinted by the flare.
            var smoke = Emitter(root.transform, "Smoke", smokeMat, 0, out _);
            {
                var main = smoke.main;
                main.loop = true;
                main.duration = 1f;
                main.startLifetime = Range(0.7f, 1.1f);
                main.startSpeed = Range(0f, 0.2f);
                main.startSize = Range(0.26f, 0.4f);
                main.simulationSpace = ParticleSystemSimulationSpace.World;
                main.maxParticles = 250;
                var emission = smoke.emission;
                emission.rateOverTime = 0f;
                emission.rateOverDistance = 6f;
                var shape = smoke.shape;
                shape.shapeType = ParticleSystemShapeType.Sphere;
                shape.radius = 0.04f;
                var color = smoke.colorOverLifetime;
                color.enabled = true;
                color.color = Fade(
                    (0f, new Color(1f, 0.55f, 0.45f, 0.75f)), (0.2f, new Color(0.9f, 0.72f, 0.7f, 0.55f)),
                    (1f, new Color(0.75f, 0.7f, 0.7f, 0f)));
                var size = smoke.sizeOverLifetime;
                size.enabled = true;
                size.size = Curve((0f, 0.6f), (0.3f, 1.2f), (1f, 1.8f));
                var drift = smoke.velocityOverLifetime;
                drift.enabled = true;
                drift.space = ParticleSystemSimulationSpace.World;
                drift.x = Range(-0.1f, 0.1f);
                drift.y = Range(0.2f, 0.5f);
                drift.z = Range(-0.1f, 0.1f);
            }

            return Save(root, FlarePath);
        }

        /// <summary>
        /// Where a flare lands: it bursts in red light, throws burning sparks that fall and leaves
        /// red smoke. One metre in radius, scaled to the splash like the explosion.
        /// </summary>
        public static GameObject EnsureFlareBurst()
        {
            var existing = AssetDatabase.LoadAssetAtPath<GameObject>(FlareBurstPath);
            if (existing != null) return existing;
            var smokeMat = EnsureParticleMaterial("FxSmoke", false);
            var glow = EnsureParticleMaterial("FxFire", true);

            var root = new GameObject("FlareBurst");
            Puffs(root, glow, 2, 12, 0f, new Vector2(0.8f, 2f), new Vector2(0.3f, 0.5f), new Vector2(0.5f, 0.85f), 0f, 0f,
                (0f, FlareWhite), (0.3f, FlareRed), (1f, new Color(0.5f, 0.05f, 0.05f, 0f)));
            FlashDisc(Child(root, "Flash"), glow, 2.6f, 0.14f, FlareWhite, FlareRed);
            var sparks = Streaks(Child(root, "Sparks"), glow, 22, 0f, new Vector2(2f, 4.5f), new Vector2(0.45f, 0.9f), new Vector2(0.06f, 0.1f), 0.9f, FlareWhite, FlareRed);
            var sparksMain = sparks.main;
            sparksMain.maxParticles = 40;
            Puffs(Child(root, "Smoke"), smokeMat, 1, 8, 0f, new Vector2(0.3f, 0.9f), new Vector2(0.9f, 1.4f), new Vector2(0.5f, 0.85f), 0.5f, 0.05f,
                (0f, new Color(0.85f, 0.3f, 0.25f, 0.75f)), (0.5f, new Color(0.7f, 0.45f, 0.42f, 0.5f)), (1f, new Color(0.6f, 0.55f, 0.55f, 0f)));
            return Save(root, FlareBurstPath);
        }

        // ---- The launcher's grenade -----------------------------------------------------------------------

        /// <summary>
        /// The grenade launcher's round: the pack's launcher grenade, enlarged so it reads from
        /// above, nose along +Z, with a thin wisp of smoke behind it.
        /// </summary>
        public static GameObject EnsureGrenade()
        {
            var existing = AssetDatabase.LoadAssetAtPath<GameObject>(GrenadePath);
            if (existing != null) return existing;
            var smokeMat = EnsureParticleMaterial("FxSmoke", false);

            var root = new GameObject("LauncherGrenade");
            var source = AssetDatabase.LoadAssetAtPath<GameObject>(GrenadeModelPath);
            var sourceFilter = source != null ? source.GetComponentInChildren<MeshFilter>() : null;
            if (sourceFilter != null)
            {
                var model = Child(root, "Model");
                model.transform.localScale = Vector3.one * 3.5f;
                model.AddComponent<MeshFilter>().sharedMesh = sourceFilter.sharedMesh;
                var renderer = model.AddComponent<MeshRenderer>();
                renderer.sharedMaterials = sourceFilter.GetComponent<MeshRenderer>().sharedMaterials;
                renderer.shadowCastingMode = ShadowCastingMode.On;
            }
            else
            {
                Debug.LogWarning($"[Setup] Grenade model not found at {GrenadeModelPath}; the grenade is smoke only.");
            }

            var smoke = Emitter(root.transform, "Smoke", smokeMat, 0, out _);
            smoke.transform.localPosition = new Vector3(0f, 0f, -0.18f);
            {
                var main = smoke.main;
                main.loop = true;
                main.duration = 1f;
                main.startLifetime = Range(0.4f, 0.65f);
                main.startSpeed = Range(0f, 0.2f);
                main.startSize = Range(0.16f, 0.26f);
                main.simulationSpace = ParticleSystemSimulationSpace.World;
                main.maxParticles = 150;
                var emission = smoke.emission;
                emission.rateOverTime = 0f;
                emission.rateOverDistance = 10f;
                var shape = smoke.shape;
                shape.shapeType = ParticleSystemShapeType.Sphere;
                shape.radius = 0.03f;
                var color = smoke.colorOverLifetime;
                color.enabled = true;
                color.color = Fade((0f, new Color(0.9f, 0.9f, 0.9f, 0.5f)), (1f, new Color(0.8f, 0.8f, 0.8f, 0f)));
                var size = smoke.sizeOverLifetime;
                size.enabled = true;
                size.size = Curve((0f, 0.6f), (1f, 1.7f));
            }

            return Save(root, GrenadePath);
        }

        // ---- Seeing them without Play mode ----------------------------------------------------------

        /// <summary>
        /// Renders the rocket in flight (side on, flying left to right at <paramref name="speed"/>)
        /// and the explosion at five moments, at <paramref name="radius"/> metres, into
        /// <paramref name="folder"/> as rocket.png and explosion.png. Agents cannot enter Play mode;
        /// this steps the particle systems by hand in the open scene, far above it.
        /// </summary>
        public static string RenderPreview(string folder, float speed = 28f, float radius = 3.5f)
        {
            Directory.CreateDirectory(folder);

            var rocketFile = RenderFlight(Path.Combine(folder, "rocket.png"), EnsureRocket(), speed, 16f);
            var flareFile = RenderFlight(Path.Combine(folder, "flare.png"), EnsureFlare(), 20f, 12f);
            var grenadeFile = RenderFlight(Path.Combine(folder, "grenade.png"), EnsureGrenade(), 19f, 8f);

            var explosionFile = RenderBurst(Path.Combine(folder, "explosion.png"), EnsureExplosion(), radius, radius * 3f, new[] { 0.04f, 0.15f, 0.35f, 0.7f, 1.2f });
            // The small hits, thrown toward the camera's left as if struck from there.
            var meleeFile = RenderBurst(Path.Combine(folder, "melee_hit.png"), EnsureMeleeHit(), 1f, 2.2f, new[] { 0.02f, 0.07f, 0.14f, 0.25f, 0.4f });
            var rockFile = RenderBurst(Path.Combine(folder, "rock_hit.png"), EnsureRockHit(), 1f, 2.2f, new[] { 0.03f, 0.1f, 0.2f, 0.35f, 0.55f });

            var small = new[] { 0.02f, 0.07f, 0.14f, 0.25f, 0.4f };
            var sparkFile = RenderBurst(Path.Combine(folder, "spark_hit.png"), EnsureSparkHit(), 1f, 2.2f, small);
            var pelletFile = RenderBurst(Path.Combine(folder, "pellet_hit.png"), EnsurePelletHit(), 1f, 2.2f, small);
            var heavyFile = RenderBurst(Path.Combine(folder, "heavy_hit.png"), EnsureHeavyHit(), 1f, 2.2f, small);
            var burstFile = RenderBurst(Path.Combine(folder, "flare_burst.png"), EnsureFlareBurst(), 1.5f, 5f, new[] { 0.04f, 0.15f, 0.35f, 0.7f, 1.1f });

            return string.Join("\n", rocketFile, flareFile, grenadeFile, explosionFile, meleeFile, rockFile, sparkFile, pelletFile, heavyFile, burstFile);
        }

        /// <summary>
        /// A projectile 0.6 s into its flight, side on, flying left to right: moved in small steps
        /// so whatever it leaves behind is laid along the path. <paramref name="width"/> metres across.
        /// </summary>
        private static string RenderFlight(string file, GameObject prefab, float speed, float width)
        {
            var flyer = (GameObject)PrefabUtility.InstantiatePrefab(prefab);
            flyer.hideFlags = HideFlags.HideAndDontSave;
            flyer.transform.SetPositionAndRotation(new Vector3(0f, 400f, 0f), Quaternion.LookRotation(Vector3.right));
            var systems = flyer.GetComponentsInChildren<ParticleSystem>();
            foreach (var ps in systems) ps.Simulate(0f, false, true);
            const float dt = 1f / 120f;
            for (var t = 0f; t < 0.6f; t += dt)
            {
                flyer.transform.position += Vector3.right * (speed * dt);
                foreach (var ps in systems) ps.Simulate(dt, false, false);
            }
            var result = Shoot(file, flyer.transform.position + new Vector3(-width * 0.375f, 0f, 0f), new Vector3(0f, 9f, -9f), width, 1280, 480);
            Object.DestroyImmediate(flyer);
            return result;
        }

        /// <summary>Copies of a one-shot effect side by side, each stopped at a later moment, in one picture.</summary>
        private static string RenderBurst(string file, GameObject prefab, float scale, float spacing, float[] times)
        {
            var origin = new Vector3(0f, 400f, 0f);
            var copies = new GameObject[times.Length];
            for (var i = 0; i < times.Length; i++)
            {
                var copy = (GameObject)PrefabUtility.InstantiatePrefab(prefab);
                copy.hideFlags = HideFlags.HideAndDontSave;
                copy.transform.position = origin + Vector3.right * (spacing * (i - (times.Length - 1) * 0.5f));
                // As ProjectileEffects turns a hit: back along the shot (here from the left) and a little up.
                copy.transform.rotation = Quaternion.LookRotation(Vector3.left + Vector3.up * 0.35f);
                copy.transform.localScale = Vector3.one * scale;
                copy.GetComponent<ParticleSystem>().Simulate(times[i], true, true);
                copies[i] = copy;
            }
            var result = Shoot(file, origin, new Vector3(0f, 14f, -9f), spacing * times.Length, 1600, 400);
            foreach (var copy in copies) Object.DestroyImmediate(copy);
            return result;
        }

        /// <summary>One orthographic render at the match camera's pitch, on the range floor's colour.</summary>
        private static string Shoot(string file, Vector3 focus, Vector3 offset, float width, int pixelsWide, int pixelsHigh)
        {
            var go = new GameObject("FxPreviewCamera") { hideFlags = HideFlags.HideAndDontSave };
            var cam = go.AddComponent<Camera>();
            cam.orthographic = true;
            cam.orthographicSize = width * pixelsHigh / pixelsWide * 0.5f;
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = new Color(0.40f, 0.44f, 0.38f);
            cam.transform.position = focus + offset;
            cam.transform.LookAt(focus);
            cam.nearClipPlane = 0.1f;
            cam.farClipPlane = 100f;

            var target = new RenderTexture(pixelsWide, pixelsHigh, 24, RenderTextureFormat.ARGB32);
            cam.targetTexture = target;
            cam.Render();
            RenderTexture.active = target;
            var image = new Texture2D(pixelsWide, pixelsHigh, TextureFormat.RGB24, false);
            image.ReadPixels(new Rect(0, 0, pixelsWide, pixelsHigh), 0, 0);
            RenderTexture.active = null;
            cam.targetTexture = null;
            File.WriteAllBytes(file, image.EncodeToPNG());
            Object.DestroyImmediate(image);
            target.Release();
            Object.DestroyImmediate(target);
            Object.DestroyImmediate(go);
            return file;
        }
    }
}
