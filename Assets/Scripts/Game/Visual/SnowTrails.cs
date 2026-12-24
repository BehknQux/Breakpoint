using System.Collections.Generic;
using UnityEngine;

namespace Breakpoint.Game.Visual
{
    sealed class SnowTrails
    {
        static readonly int TextureId = Shader.PropertyToID("_SnowTrailTex");
        static readonly int AreaId = Shader.PropertyToID("_SnowTrailArea");
        const int Size = 512;
        const float Interval = 0.09f;
        const float Lifetime = 15f;

        sealed class Steps
        {
            public Vector3 Position;
            public int Life;
            public float Distance;
            public bool Left;
        }

        readonly Dictionary<Character, Steps> steps = new();
        readonly List<int> marked = new();
        readonly float[] stampedAt = new float[Size * Size];
        readonly byte[] pixels = new byte[Size * Size];
        readonly Texture2D texture;
        readonly Vector4 area;
        float nextUpdate;

        public SnowTrails(Bounds floor)
        {
            area = new Vector4(floor.min.x, floor.min.z, Mathf.Max(floor.size.x, floor.size.z), 0f);
            texture = new Texture2D(Size, Size, TextureFormat.R8, false, true)
            {
                name = "Snow footprints",
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Bilinear,
            };
            Upload();
            Shader.SetGlobalTexture(TextureId, texture);
            Shader.SetGlobalVector(AreaId, area);
        }

        public bool BeginFrame(float now)
        {
            if (now < nextUpdate) return false;
            nextUpdate = now + Interval;
            return true;
        }

        public void Follow(Character bot, int life, float now)
        {
            Vector3 position = bot.transform.position;
            if (!steps.TryGetValue(bot, out var step))
                steps.Add(bot, step = new Steps { Position = position, Life = life });
            Vector3 movement = position - step.Position;
            step.Position = position;
            movement.y = 0f;
            float distance = movement.magnitude;
            if (!bot.Alive || step.Life != life || distance > 3f)
            {
                step.Life = life;
                step.Distance = 0f;
                return;
            }
            if (distance < 0.001f) return;

            const float stride = 0.43f;
            Vector3 forward = movement / distance;
            Vector3 side = Vector3.Cross(Vector3.up, forward);
            for (float along = stride - step.Distance; along <= distance; along += stride)
            {
                Vector3 foot = position - forward * (distance - along) + side * (step.Left ? -0.17f : 0.17f);
                Stamp(foot, forward, side, now);
                step.Left = !step.Left;
            }
            step.Distance = Mathf.Repeat(step.Distance + distance, stride);
        }

        void Stamp(Vector3 foot, Vector3 forward, Vector3 side, float now)
        {
            float scale = Size / area.z;
            Vector2 center = new((foot.x - area.x) * scale, (foot.z - area.y) * scale);
            int radius = Mathf.CeilToInt(0.29f * scale);
            for (int y = Mathf.Max(0, (int)center.y - radius); y <= Mathf.Min(Size - 1, (int)center.y + radius); y++)
            for (int x = Mathf.Max(0, (int)center.x - radius); x <= Mathf.Min(Size - 1, (int)center.x + radius); x++)
            {
                Vector3 offset = new Vector3(x + 0.5f - center.x, 0f, y + 0.5f - center.y) / scale;
                float length = Vector3.Dot(offset, forward) / 0.29f;
                float width = Vector3.Dot(offset, side) / 0.16f;
                if (length * length + width * width > 1f) continue;
                int index = y * Size + x;
                if (pixels[index] == 0) marked.Add(index);
                pixels[index] = 255;
                stampedAt[index] = now;
            }
        }

        public void Fade(float now)
        {
            if (marked.Count == 0) return;
            for (int i = marked.Count - 1; i >= 0; i--)
            {
                int index = marked[i];
                pixels[index] = (byte)Mathf.RoundToInt(255f * Mathf.Clamp01(1f - (now - stampedAt[index]) / Lifetime));
                if (pixels[index] != 0) continue;
                marked[i] = marked[marked.Count - 1];
                marked.RemoveAt(marked.Count - 1);
            }
            Upload();
        }

        public void Reset()
        {
            steps.Clear();
            if (marked.Count == 0) return;
            foreach (int index in marked) pixels[index] = 0;
            marked.Clear();
            Upload();
        }

        void Upload()
        {
            texture.SetPixelData(pixels, 0);
            texture.Apply(false, false);
        }

        public void Dispose()
        {
            if (Shader.GetGlobalTexture(TextureId) == texture)
            {
                Shader.SetGlobalVector(AreaId, Vector4.zero);
                Shader.SetGlobalTexture(TextureId, null);
            }
            Object.Destroy(texture);
        }
    }
}
