using System.Collections.Generic;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Breakpoint.Game.Visual
{
    [DefaultExecutionOrder(250)]
    sealed class VisualDirector : MonoBehaviour
    {
        static readonly int TrailStrength = Shader.PropertyToID("_TrailStrength");
        readonly List<Material> materials = new();
        readonly List<CoverVisuals> covers = new();
        MatchManager match;
        WinterModel tower, core, staff, shard;
        Shader toon;
        Material particles;
        ParticleSystem snowfall;
        SnowTrails trails;
        string matchId;
        Camera[] cameras = new Camera[4];

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void Install()
        {
            if (Application.isBatchMode) return;
            SceneManager.sceneLoaded -= OnSceneLoaded;
            SceneManager.sceneLoaded += OnSceneLoaded;
            for (int i = 0; i < SceneManager.sceneCount; i++) Attach(SceneManager.GetSceneAt(i));
        }

        static void OnSceneLoaded(Scene scene, LoadSceneMode mode) => Attach(scene);

        static void Attach(Scene scene)
        {
            foreach (var root in scene.GetRootGameObjects())
            {
                var manager = root.GetComponentInChildren<MatchManager>();
                if (manager == null) continue;
                if (!manager.TryGetComponent<VisualDirector>(out _)) manager.gameObject.AddComponent<VisualDirector>();
                return;
            }
        }

        void Awake()
        {
            match = GetComponent<MatchManager>();
            Shader surface = Shader.Find("Breakpoint/StylizedSurface");
            if (surface == null || surface.FindPropertyIndex("_EmissionColor") < 0)
                surface = Shader.Find("Universal Render Pipeline/Lit");
            toon = Shader.Find("Breakpoint/BotToon");
            tower = WinterModel.Load("tower", surface, materials);
            core = WinterModel.Load("core", surface, materials);
            staff = WinterModel.Load("staff", surface, materials);
            shard = WinterModel.Load("shard", surface, materials);
            var cover = WinterModel.Load("cover", surface, materials);
            particles = WinterParticles.Acquire();
            if (particles != null) CreateSnowfall();

            foreach (var root in gameObject.scene.GetRootGameObjects())
            {
                Transform floor = root.transform.Find("Floor");
                if (floor == null || !floor.TryGetComponent(out MeshRenderer floorRenderer)) continue;
                trails = new SnowTrails(floorRenderer.bounds);
                if (floorRenderer.sharedMaterial != null && floorRenderer.sharedMaterial.HasProperty(TrailStrength))
                {
                    var block = new MaterialPropertyBlock();
                    floorRenderer.GetPropertyBlock(block);
                    block.SetFloat(TrailStrength, 1f);
                    floorRenderer.SetPropertyBlock(block);
                }
                if (cover != null && SystemInfo.supportsInstancing)
                {
                    Transform blocks = root.transform.Find("Blocks");
                    Transform center = root.transform.Find("Objective");
                    if (blocks != null) covers.Add(new CoverVisuals(blocks, cover));
                    if (center != null) covers.Add(new CoverVisuals(center, cover));
                }
                break;
            }
        }

        void CreateSnowfall()
        {
            snowfall = WinterParticles.Create("Snowfall", transform, particles);
            var main = snowfall.main;
            main.startLifetime = new ParticleSystem.MinMaxCurve(6f, 10f);
            main.startSpeed = 0f;
            main.startSize = new ParticleSystem.MinMaxCurve(0.045f, 0.13f);
            main.startColor = new Color(0.89f, 0.96f, 1f, 0.52f);
            main.maxParticles = 4000;
            // Kar dünyada yağar: kamera hareket edince taneler yerinde kalır.
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            main.duration = 10f;
            main.prewarm = true;

            var emission = snowfall.emission;
            emission.rateOverTime = 350f;
            var shape = snowfall.shape;
            shape.shapeType = ParticleSystemShapeType.Box;
            shape.scale = new Vector3(match.Grid.Size, 18f, match.Grid.Size);
            snowfall.transform.position = new Vector3(match.Grid.Size * 0.5f, 9f, match.Grid.Size * 0.5f);

            var fade = snowfall.colorOverLifetime;
            fade.enabled = true;
            var alpha = new Gradient();
            alpha.SetKeys(new[] { new GradientColorKey(Color.white, 0f) },
                new[] { new GradientAlphaKey(0f, 0f), new GradientAlphaKey(1f, 0.1f), new GradientAlphaKey(1f, 0.9f), new GradientAlphaKey(0f, 1f) });
            fade.color = alpha;
            var drift = snowfall.velocityOverLifetime;
            drift.enabled = true;
            drift.x = new ParticleSystem.MinMaxCurve(0.15f, 0.65f);
            drift.y = new ParticleSystem.MinMaxCurve(-1.75f, -0.8f);
            drift.z = new ParticleSystem.MinMaxCurve(-0.35f, 0.25f);
        }

        void LateUpdate()
        {
            foreach (var cover in covers) cover.Draw();
            if (snowfall != null && !snowfall.isPlaying) snowfall.Play();

            if (matchId != match.MatchId)
            {
                matchId = match.MatchId;
                trails?.Reset();
            }
            float now = Time.time;
            bool stamp = trails != null && trails.BeginFrame(now);
            foreach (var bot in match.Characters)
            {
                if (bot == null) continue;
                if (!bot.TryGetComponent(out BotWinterVisual visual))
                {
                    visual = bot.gameObject.AddComponent<BotWinterVisual>();
                    visual.Init(bot, match.Settings.maxHealth, toon, staff, shard);
                }
                if (stamp) trails.Follow(bot, visual.Life, now);
            }
            if (stamp) trails.Fade(now);

            var objective = match.Objective;
            if (objective == null) return;
            if (tower != null)
                foreach (var item in objective.Towers)
                    if (item != null) GetVisual(item, tower, false).DrawTower(item, match.Settings.cashoutTime);
            if (core != null)
                foreach (var item in objective.Cores)
                    if (item != null) GetVisual(item, core, true).DrawCore(item);
        }

        ObjectiveWinterVisual GetVisual(Component target, WinterModel prefab, bool isCore)
        {
            if (!target.TryGetComponent(out ObjectiveWinterVisual visual))
            {
                visual = target.gameObject.AddComponent<ObjectiveWinterVisual>();
                visual.Init(prefab, particles, isCore);
            }
            return visual;
        }

        void OnDestroy()
        {
            foreach (var cover in covers) cover.Restore();
            foreach (var material in materials) Destroy(material);
            trails?.Dispose();
            if (particles != null) WinterParticles.Release();
        }
    }
}
