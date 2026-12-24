using UnityEngine;

namespace Breakpoint.Game.Visual
{
    /// <summary>Thin steam over a water surface whose mesh is in this object's space.</summary>
    [DisallowMultipleComponent]
    public sealed class StreamSteam : MonoBehaviour
    {
        [SerializeField] Mesh surface;
        [SerializeField] float particlesPerSecond;

        Material material;

        public void Configure(Mesh water, float rate)
        {
            surface = water;
            particlesPerSecond = rate;
        }

        void Start()
        {
            if (Application.isBatchMode || surface == null) return;
            material = WinterParticles.Acquire();
            if (material == null) return;

            var steam = WinterParticles.Create("Steam", transform, material);
            var main = steam.main;
            main.startLifetime = new ParticleSystem.MinMaxCurve(5f, 8f);
            main.startSpeed = 0f;
            main.startSize = new ParticleSystem.MinMaxCurve(0.9f, 1.9f);
            main.startRotation = new ParticleSystem.MinMaxCurve(0f, Mathf.PI * 2f);
            main.startColor = new Color(0.93f, 0.97f, 1f, 0.13f);
            main.maxParticles = 600;
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            main.duration = 8f;
            main.prewarm = true;

            var emission = steam.emission;
            emission.rateOverTime = particlesPerSecond;
            var shape = steam.shape;
            shape.shapeType = ParticleSystemShapeType.Mesh;
            shape.meshShapeType = ParticleSystemMeshShapeType.Triangle;
            shape.mesh = surface;
            // Those vertex colours are bank distance for the water shader, not paint.
            shape.useMeshColors = false;

            var drift = steam.velocityOverLifetime;
            drift.enabled = true;
            drift.space = ParticleSystemSimulationSpace.World;
            drift.x = new ParticleSystem.MinMaxCurve(0.02f, 0.16f);
            drift.y = new ParticleSystem.MinMaxCurve(0.10f, 0.22f);
            drift.z = new ParticleSystem.MinMaxCurve(-0.08f, 0.06f);
            var grow = steam.sizeOverLifetime;
            grow.enabled = true;
            grow.size = new ParticleSystem.MinMaxCurve(1f, AnimationCurve.Linear(0f, 0.55f, 1f, 1.3f));
            var fade = steam.colorOverLifetime;
            fade.enabled = true;
            var alpha = new Gradient();
            alpha.SetKeys(new[] { new GradientColorKey(Color.white, 0f) },
                new[] { new GradientAlphaKey(0f, 0f), new GradientAlphaKey(1f, 0.3f), new GradientAlphaKey(0f, 1f) });
            fade.color = alpha;
            steam.Play();
        }

        void OnDestroy()
        {
            if (material != null) WinterParticles.Release();
        }
    }
}
