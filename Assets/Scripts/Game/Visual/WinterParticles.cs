using UnityEngine;
using UnityEngine.Rendering;

namespace Breakpoint.Game.Visual
{
    static class WinterParticles
    {
        static Material particles;
        static Texture2D flake;
        static int users;

        public static Material Acquire()
        {
            if (particles != null)
            {
                users++;
                return particles;
            }
            Shader shader = Shader.Find("Universal Render Pipeline/Particles/Unlit");
            if (shader == null) shader = Shader.Find("Sprites/Default");
            if (shader == null) return null;

            const int size = 32;
            flake = new Texture2D(size, size, TextureFormat.RGBA32, false, true)
            {
                name = "Winter particle",
                wrapMode = TextureWrapMode.Clamp,
            };
            var pixels = new Color32[size * size];
            for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
            {
                Vector2 p = new Vector2(x + 0.5f, y + 0.5f) * (2f / size) - Vector2.one;
                float opacity = Mathf.SmoothStep(0f, 1f, 1f - p.magnitude);
                pixels[y * size + x] = new Color32(255, 255, 255, (byte)(opacity * 255f));
            }
            flake.SetPixels32(pixels);
            flake.Apply(false, true);
            particles = new Material(shader) { name = "Winter particles", mainTexture = flake };
            if (particles.HasProperty("_Surface"))
            {
                SetTransparent(particles, BlendMode.OneMinusSrcAlpha);
                particles.SetFloat("_Cull", (float)CullMode.Off);
            }
            users = 1;
            return particles;
        }

        public static void Release()
        {
            if (--users != 0) return;
            Object.Destroy(particles);
            Object.Destroy(flake);
            particles = null;
            flake = null;
        }

        public static void SetTransparent(Material material, BlendMode destination)
        {
            material.SetOverrideTag("RenderType", "Transparent");
            material.SetFloat("_Surface", 1f);
            material.SetFloat("_SrcBlend", (float)BlendMode.SrcAlpha);
            material.SetFloat("_DstBlend", (float)destination);
            material.SetFloat("_SrcBlendAlpha", (float)BlendMode.One);
            material.SetFloat("_DstBlendAlpha", (float)destination);
            material.SetFloat("_ZWrite", 0f);
            material.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
            material.renderQueue = (int)RenderQueue.Transparent;
        }

        public static ParticleSystem Create(string name, Transform parent, Material material)
        {
            var node = new GameObject(name);
            node.transform.SetParent(parent, false);
            var system = node.AddComponent<ParticleSystem>();
            system.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            var main = system.main;
            main.playOnAwake = false;
            var renderer = node.GetComponent<ParticleSystemRenderer>();
            renderer.sharedMaterial = material;
            renderer.shadowCastingMode = ShadowCastingMode.Off;
            renderer.receiveShadows = false;
            return system;
        }
    }
}
