using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace Breakpoint.Game.Visual
{
    /// <summary>Kırağı sürüsü: sarmal ikiz buz kıymıkları, şeritsiz ayrık buz pulu izi ve çarpma anında kristal çiçeklenme.</summary>
    public sealed class ShotAgyB : ShotVariant
    {
        static readonly int LegacyColor = Shader.PropertyToID("_Color");

        const float ProjectileSpeed = 175f;
        const float MinTravelTime = 0.065f;
        const float MaxTravelTime = 0.17f;
        const float MuzzleDuration = 0.13f;
        const float FlakeLifetime = 0.13f;
        const float ImpactDuration = 0.30f;
        const int WakeFlakeCount = 7;
        const int BloomSpikeCount = 5;
        const int ChipCount = 6;
        const int MistCount = 4;

        struct WakeFlake
        {
            public MeshRenderer Renderer;
            public Transform Transform;
            public float Distance;
            public float SpawnAge;
            public Vector3 LateralOffset;
            public Vector3 Drift;
            public float Roll;
            public float BaseScale;
        }

        struct BloomSpike
        {
            public MeshRenderer Renderer;
            public Transform Transform;
            public Quaternion Rotation;
            public float Length;
            public float Radius;
            public float Delay;
        }

        struct IceChip
        {
            public MeshRenderer Renderer;
            public Transform Transform;
            public Vector3 Velocity;
            public Vector3 Axis;
            public float Spin;
            public float Scale;
            public float Lifetime;
        }

        struct MistPuff
        {
            public MeshRenderer Renderer;
            public Transform Transform;
            public Vector3 Offset;
            public Vector3 Drift;
            public float StartScale;
            public float EndScale;
            public float Lifetime;
            public Quaternion Rotation;
        }

        readonly List<Object> ownedAssets = new();
        MaterialPropertyBlock block;

        GameObject root;
        Transform muzzleFlareTf;
        MeshRenderer muzzleFlareRd;
        Transform leadShardTf, satShardTf;
        MeshRenderer leadShardRd, satShardRd;

        WakeFlake[] wakeFlakes;
        BloomSpike[] bloomSpikes;
        IceChip[] iceChips;
        MistPuff[] mistPuffs;

        Vector3 origin, target, direction, right, up;
        Quaternion shotRotation;
        Color frostBright, frostMid, frostDark, mistTint;
        float distance, travelTime, helixPhase;
        float duration = 0.48f;
        bool hasHit;
        bool initialized;

        public override float Duration => duration;

        public override void Init(Vector3 from, Vector3 to, Color team, bool hit)
        {
            Cleanup();
            block ??= new MaterialPropertyBlock();

            origin = from;
            target = to;
            hasHit = hit;

            // Karda seçilebilirlik için canlı takım rengi, buz beyazı ve koyu lacivert-arduvaz gölge.
            frostBright = Color.Lerp(team, Color.white, 0.74f);
            frostMid = Color.Lerp(team, new Color(0.45f, 0.80f, 1f), 0.18f);
            frostDark = Color.Lerp(team, new Color(0.06f, 0.11f, 0.22f), 0.60f);
            mistTint = Color.Lerp(team, new Color(0.80f, 0.92f, 1f), 0.54f);

            Vector3 delta = to - from;
            distance = delta.magnitude;
            direction = distance > 0.001f ? delta / distance : Vector3.forward;
            Vector3 refUp = Mathf.Abs(Vector3.Dot(direction, Vector3.up)) > 0.98f ? Vector3.right : Vector3.up;
            right = Vector3.Cross(refUp, direction).normalized;
            up = Vector3.Cross(direction, right).normalized;
            shotRotation = Quaternion.LookRotation(direction, up);

            travelTime = distance > 0.001f
                ? Mathf.Clamp(distance / ProjectileSpeed, MinTravelTime, MaxTravelTime)
                : MinTravelTime;
            duration = hit
                ? Mathf.Min(0.54f, travelTime + ImpactDuration)
                : Mathf.Min(0.36f, travelTime + FlakeLifetime);

            var rng = new System.Random(ComputeSeed(from, to));
            helixPhase = (float)(rng.NextDouble() * Mathf.PI * 2.0);

            root = new GameObject("ShotAgyB_Root");
            root.transform.SetParent(transform, false);

            Material crystalMat = CreateMaterial("AgyB_Crystal", null, CullMode.Back);
            Material flatMat = CreateMaterial("AgyB_Flat", null, CullMode.Off);
            Texture2D mistTex = CreateMistTexture();
            Material mistMat = CreateMaterial("AgyB_Mist", mistTex, CullMode.Off);

            Mesh leadMesh = BuildTwistedShardMesh(frostBright, frostMid, frostDark, 0.82f, 0.12f);
            Mesh satMesh = BuildTriShardMesh(frostBright, frostMid, frostDark, 0.52f, 0.075f);
            Mesh flareMesh = BuildMuzzleFlareMesh(frostBright, frostMid, frostDark);
            Mesh chevronMesh = BuildChevronFlakeMesh(frostBright, frostMid, frostDark);
            Mesh spikeMesh = BuildBloomSpikeMesh(frostBright, frostMid, frostDark);
            Mesh chipMesh = BuildChipMesh(frostBright, frostMid, frostDark);
            Mesh mistMesh = BuildCrossedMistMesh();

            (muzzleFlareTf, muzzleFlareRd) = CreatePart("MuzzleFlare", flareMesh, flatMat);
            (leadShardTf, leadShardRd) = CreatePart("LeadShard", leadMesh, crystalMat);
            (satShardTf, satShardRd) = CreatePart("SatelliteShard", satMesh, crystalMat);

            // Ayrık buz pulları: şerit çizmeden yalnızca merminin arkasındaki kısa pencerede görünür.
            wakeFlakes = new WakeFlake[WakeFlakeCount];
            for (int i = 0; i < WakeFlakeCount; i++)
            {
                var (tf, rd) = CreatePart("WakeFlake", chevronMesh, flatMat);
                float frac = (i + 0.3f + (float)rng.NextDouble() * 0.4f) / WakeFlakeCount;
                frac = Mathf.Clamp(frac, 0.06f, 0.93f);
                float angle = helixPhase + frac * 11f + (float)rng.NextDouble() * 0.8f;
                Vector3 radial = right * Mathf.Cos(angle) + up * Mathf.Sin(angle);
                wakeFlakes[i] = new WakeFlake
                {
                    Transform = tf,
                    Renderer = rd,
                    Distance = frac * distance,
                    SpawnAge = frac * travelTime,
                    LateralOffset = radial * (0.07f + (float)rng.NextDouble() * 0.08f),
                    Drift = radial * (0.45f + (float)rng.NextDouble() * 0.45f) - direction * 0.5f,
                    Roll = (float)(rng.NextDouble() * 360.0),
                    BaseScale = 0.72f + (float)rng.NextDouble() * 0.45f,
                };
            }

            if (hasHit)
            {
                bloomSpikes = new BloomSpike[BloomSpikeCount];
                for (int i = 0; i < BloomSpikeCount; i++)
                {
                    var (tf, rd) = CreatePart("BloomSpike", spikeMesh, crystalMat);
                    float angle = (i + (float)rng.NextDouble() * 0.35f) * (Mathf.PI * 2f / BloomSpikeCount);
                    Vector3 radial = right * Mathf.Cos(angle) + up * Mathf.Sin(angle);
                    Vector3 spikeDir = (radial * 0.95f - direction * 0.55f + Vector3.up * 0.38f).normalized;
                    bloomSpikes[i] = new BloomSpike
                    {
                        Transform = tf,
                        Renderer = rd,
                        Rotation = Quaternion.LookRotation(spikeDir, Vector3.up),
                        Length = 0.36f + (float)rng.NextDouble() * 0.24f,
                        Radius = 0.065f + (float)rng.NextDouble() * 0.03f,
                        Delay = (float)rng.NextDouble() * 0.02f,
                    };
                }

                iceChips = new IceChip[ChipCount];
                for (int i = 0; i < ChipCount; i++)
                {
                    var (tf, rd) = CreatePart("IceChip", chipMesh, crystalMat);
                    float angle = i * 2.399963f + (float)rng.NextDouble() * 0.5f;
                    Vector3 radial = right * Mathf.Cos(angle) + up * Mathf.Sin(angle);
                    float speed = 2.0f + (float)rng.NextDouble() * 2.4f;
                    iceChips[i] = new IceChip
                    {
                        Transform = tf,
                        Renderer = rd,
                        Velocity = (radial * 1.1f - direction * 0.6f + Vector3.up * 0.75f).normalized * speed,
                        Axis = RandomUnit(rng),
                        Spin = 360f + (float)rng.NextDouble() * 420f,
                        Scale = 0.07f + (float)rng.NextDouble() * 0.055f,
                        Lifetime = 0.20f + (float)rng.NextDouble() * 0.09f,
                    };
                }

                mistPuffs = new MistPuff[MistCount];
                for (int i = 0; i < MistCount; i++)
                {
                    var (tf, rd) = CreatePart("MistPuff", mistMesh, mistMat);
                    float angle = i * (Mathf.PI * 2f / MistCount) + (float)rng.NextDouble() * 0.6f;
                    Vector3 radial = right * Mathf.Cos(angle) + up * Mathf.Sin(angle);
                    mistPuffs[i] = new MistPuff
                    {
                        Transform = tf,
                        Renderer = rd,
                        Offset = radial * 0.08f - direction * 0.06f,
                        Drift = radial * 0.55f + Vector3.up * (0.45f + (float)rng.NextDouble() * 0.35f),
                        StartScale = 0.16f + (float)rng.NextDouble() * 0.08f,
                        EndScale = 0.48f + (float)rng.NextDouble() * 0.20f,
                        Lifetime = 0.22f + (float)rng.NextDouble() * 0.07f,
                        Rotation = Quaternion.Euler(
                            (float)rng.NextDouble() * 180f,
                            (float)rng.NextDouble() * 180f,
                            (float)rng.NextDouble() * 180f),
                    };
                }
            }

            initialized = true;
            Render(-1f);
        }

        public override void Render(float age)
        {
            if (!initialized || root == null) return;
            if (age < 0f || age >= duration)
            {
                root.SetActive(false);
                return;
            }
            root.SetActive(true);

            RenderMuzzle(age);
            RenderProjectiles(age);
            RenderWakeFlakes(age);
            RenderImpact(age);
        }

        void RenderMuzzle(float age)
        {
            if (age < MuzzleDuration)
            {
                float t = age / MuzzleDuration;
                float ease = 1f - (1f - t) * (1f - t);
                muzzleFlareRd.enabled = true;
                muzzleFlareTf.position = origin + direction * (0.04f + ease * 0.12f);
                muzzleFlareTf.rotation = shotRotation * Quaternion.Euler(0f, 0f, -t * 110f);
                float radialScale = Mathf.Lerp(0.45f, 1.25f, ease);
                float forwardScale = Mathf.Lerp(0.55f, 1.05f, ease) * (1f - 0.35f * t);
                muzzleFlareTf.localScale = new Vector3(radialScale, radialScale, forwardScale);
                SetTint(muzzleFlareRd, Color.white, (1f - t) * (1f - t) * 0.92f);
            }
            else
            {
                muzzleFlareRd.enabled = false;
            }
        }

        void RenderProjectiles(float age)
        {
            if (age <= travelTime && distance > 0.001f)
            {
                float progress = age / travelTime;
                float traveled = progress * distance;
                float pop = Mathf.Clamp01(age / 0.02f);

                // Ana kıymık hafif sarmal salınımla uçar.
                float angle = helixPhase + age * 26f;
                Vector3 leadOrbit = (right * Mathf.Cos(angle) + up * Mathf.Sin(angle)) * (0.045f * pop);
                leadShardRd.enabled = true;
                leadShardTf.position = origin + direction * traveled + leadOrbit;
                leadShardTf.rotation = shotRotation * Quaternion.Euler(0f, 0f, angle * Mathf.Rad2Deg);
                leadShardTf.localScale = Vector3.one * pop;
                SetTint(leadShardRd, Color.white, 0.98f);

                // İkincil uydu kıymık zıt fazda sarmal yörüngede geriden takip eder.
                float satDist = traveled - 0.34f;
                if (satDist > 0f)
                {
                    float satAngle = angle + Mathf.PI;
                    Vector3 satOrbit = (right * Mathf.Cos(satAngle) + up * Mathf.Sin(satAngle)) * 0.16f;
                    satShardRd.enabled = true;
                    satShardTf.position = origin + direction * satDist + satOrbit;
                    satShardTf.rotation = shotRotation * Quaternion.Euler(0f, 0f, -satAngle * Mathf.Rad2Deg);
                    satShardTf.localScale = Vector3.one * Mathf.Clamp01(satDist / 0.35f);
                    SetTint(satShardRd, Color.white, 0.94f);
                }
                else
                {
                    satShardRd.enabled = false;
                }
            }
            else
            {
                leadShardRd.enabled = false;
                satShardRd.enabled = false;
            }
        }

        void RenderWakeFlakes(float age)
        {
            for (int i = 0; i < wakeFlakes.Length; i++)
            {
                ref var flake = ref wakeFlakes[i];
                float localAge = age - flake.SpawnAge;
                if (localAge >= 0f && localAge < FlakeLifetime)
                {
                    float t = localAge / FlakeLifetime;
                    float pop = Mathf.Clamp01(t / 0.22f);
                    float scale = flake.BaseScale * pop * (1f - t * t * 0.65f);
                    flake.Renderer.enabled = true;
                    flake.Transform.position = origin + direction * flake.Distance + flake.LateralOffset + flake.Drift * localAge;
                    flake.Transform.rotation = shotRotation * Quaternion.Euler(0f, 0f, flake.Roll + localAge * 140f);
                    flake.Transform.localScale = Vector3.one * scale;
                    SetTint(flake.Renderer, Color.white, (1f - t) * 0.88f);
                }
                else
                {
                    flake.Renderer.enabled = false;
                }
            }
        }

        void RenderImpact(float age)
        {
            if (!hasHit) return;

            float impAge = age - travelTime;
            if (impAge < 0f)
            {
                for (int i = 0; i < bloomSpikes.Length; i++) bloomSpikes[i].Renderer.enabled = false;
                for (int i = 0; i < iceChips.Length; i++) iceChips[i].Renderer.enabled = false;
                for (int i = 0; i < mistPuffs.Length; i++) mistPuffs[i].Renderer.enabled = false;
                return;
            }

            Vector3 contact = target - direction * 0.05f;

            // Ani donma kristali çiçeklenmesi: hızlı fırlar, kısa bekler, sonra incelip söner.
            const float bloomLife = 0.26f;
            for (int i = 0; i < bloomSpikes.Length; i++)
            {
                ref var spike = ref bloomSpikes[i];
                float sAge = impAge - spike.Delay;
                if (sAge >= 0f && sAge < bloomLife)
                {
                    float t = sAge / bloomLife;
                    float grow = Mathf.Clamp01(sAge / 0.045f);
                    float easeGrow = 1f - (1f - grow) * (1f - grow);
                    float shrink = t > 0.35f ? 1f - (t - 0.35f) / 0.65f : 1f;
                    spike.Renderer.enabled = true;
                    spike.Transform.position = contact;
                    spike.Transform.rotation = spike.Rotation;
                    spike.Transform.localScale = new Vector3(
                        spike.Radius * (0.4f + 0.6f * shrink),
                        spike.Radius * (0.4f + 0.6f * shrink),
                        spike.Length * easeGrow * (0.25f + 0.75f * shrink));
                    SetTint(spike.Renderer, Color.white, shrink * 0.96f);
                }
                else
                {
                    spike.Renderer.enabled = false;
                }
            }

            // Küçük buz kırıntıları.
            const float gravity = 7.2f;
            for (int i = 0; i < iceChips.Length; i++)
            {
                ref var chip = ref iceChips[i];
                if (impAge < chip.Lifetime)
                {
                    float t = impAge / chip.Lifetime;
                    chip.Renderer.enabled = true;
                    chip.Transform.position = contact + chip.Velocity * impAge + Vector3.down * (0.5f * gravity * impAge * impAge);
                    chip.Transform.rotation = Quaternion.AngleAxis(chip.Spin * impAge, chip.Axis);
                    chip.Transform.localScale = Vector3.one * (chip.Scale * (1f - t * t * 0.8f));
                    SetTint(chip.Renderer, Color.white, 1f - t * t);
                }
                else
                {
                    chip.Renderer.enabled = false;
                }
            }

            // Soğuk kırağı sisi.
            for (int i = 0; i < mistPuffs.Length; i++)
            {
                ref var mist = ref mistPuffs[i];
                if (impAge < mist.Lifetime)
                {
                    float t = impAge / mist.Lifetime;
                    float ease = 1f - (1f - t) * (1f - t);
                    mist.Renderer.enabled = true;
                    mist.Transform.position = contact + mist.Offset + mist.Drift * (ease * 0.32f);
                    mist.Transform.rotation = mist.Rotation;
                    mist.Transform.localScale = Vector3.one * Mathf.Lerp(mist.StartScale, mist.EndScale, ease);
                    float alpha = Mathf.Clamp01(t / 0.18f) * (1f - t) * 0.70f;
                    SetTint(mist.Renderer, mistTint, alpha);
                }
                else
                {
                    mist.Renderer.enabled = false;
                }
            }
        }

        void SetTint(MeshRenderer renderer, Color color, float alpha)
        {
            color.a = alpha;
            block.SetColor(WinterModel.BaseColor, color);
            block.SetColor(LegacyColor, color);
            renderer.SetPropertyBlock(block);
        }

        (Transform, MeshRenderer) CreatePart(string partName, Mesh mesh, Material material)
        {
            var go = new GameObject(partName);
            go.transform.SetParent(root.transform, false);
            var mf = go.AddComponent<MeshFilter>();
            mf.sharedMesh = mesh;
            var mr = go.AddComponent<MeshRenderer>();
            mr.sharedMaterial = material;
            mr.shadowCastingMode = ShadowCastingMode.Off;
            mr.receiveShadows = false;
            mr.enabled = false;
            return (go.transform, mr);
        }

        Material CreateMaterial(string matName, Texture2D mainTex, CullMode cull)
        {
            Shader shader = Shader.Find("Universal Render Pipeline/Particles/Unlit");
            if (shader == null) shader = Shader.Find("Universal Render Pipeline/Unlit");
            if (shader == null) shader = Shader.Find("Sprites/Default");
            var mat = new Material(shader) { name = matName };
            if (mainTex != null) mat.mainTexture = mainTex;
            if (mat.HasProperty("_Surface"))
            {
                WinterParticles.SetTransparent(mat, BlendMode.OneMinusSrcAlpha);
                mat.SetFloat("_Cull", (float)cull);
            }
            if (mat.HasProperty(WinterModel.BaseColor)) mat.SetColor(WinterModel.BaseColor, Color.white);
            if (mat.HasProperty(LegacyColor)) mat.SetColor(LegacyColor, Color.white);
            ownedAssets.Add(mat);
            return mat;
        }

        Mesh BuildTwistedShardMesh(Color bright, Color mid, Color dark, float length, float radius)
        {
            const int sides = 5;
            Vector3 nose = new Vector3(0f, 0f, length * 0.62f);
            Vector3 tail = new Vector3(0f, 0f, -length * 0.38f);
            var ring = new Vector3[sides];
            for (int i = 0; i < sides; i++)
            {
                float a = i * Mathf.PI * 2f / sides;
                float r = radius * (i % 2 == 0 ? 1.15f : 0.78f);
                ring[i] = new Vector3(Mathf.Cos(a) * r, Mathf.Sin(a) * r, (i % 2 == 0 ? 0.05f : -0.04f));
            }
            var verts = new List<Vector3>(sides * 6);
            var cols = new List<Color>(sides * 6);
            var tris = new List<int>(sides * 6);
            for (int i = 0; i < sides; i++)
            {
                int next = (i + 1) % sides;
                AddFacet(verts, cols, tris, nose, ring[next], ring[i], bright, mid, dark);
                AddFacet(verts, cols, tris, tail, ring[i], ring[next], bright, mid, dark);
            }
            return FinalizeMesh("AgyB_LeadShard", verts, cols, tris);
        }

        Mesh BuildTriShardMesh(Color bright, Color mid, Color dark, float length, float radius)
        {
            const int sides = 3;
            Vector3 nose = new Vector3(0f, 0f, length * 0.65f);
            Vector3 tail = new Vector3(0f, 0f, -length * 0.35f);
            var ring = new Vector3[sides];
            for (int i = 0; i < sides; i++)
            {
                float a = i * Mathf.PI * 2f / sides;
                ring[i] = new Vector3(Mathf.Cos(a) * radius, Mathf.Sin(a) * radius, 0.03f);
            }
            var verts = new List<Vector3>(sides * 6);
            var cols = new List<Color>(sides * 6);
            var tris = new List<int>(sides * 6);
            for (int i = 0; i < sides; i++)
            {
                int next = (i + 1) % sides;
                AddFacet(verts, cols, tris, nose, ring[next], ring[i], bright, mid, dark);
                AddFacet(verts, cols, tris, tail, ring[i], ring[next], bright, mid, dark);
            }
            return FinalizeMesh("AgyB_SatShard", verts, cols, tris);
        }

        // Asa ucundan öne açılan üç bükümlü buz yaprağı.
        Mesh BuildMuzzleFlareMesh(Color bright, Color mid, Color dark)
        {
            var verts = new List<Vector3>(18);
            var cols = new List<Color>(18);
            var tris = new List<int>(18);
            for (int i = 0; i < 3; i++)
            {
                float a0 = i * (Mathf.PI * 2f / 3f);
                float a1 = a0 + 0.58f;
                Vector3 rootPt = new Vector3(Mathf.Cos(a0) * 0.03f, Mathf.Sin(a0) * 0.03f, 0f);
                Vector3 tip = new Vector3(Mathf.Cos(a0 + 0.28f) * 0.28f, Mathf.Sin(a0 + 0.28f) * 0.28f, 0.36f);
                Vector3 edge = new Vector3(Mathf.Cos(a1) * 0.16f, Mathf.Sin(a1) * 0.16f, 0.14f);
                int idx = verts.Count;
                verts.Add(rootPt); verts.Add(tip); verts.Add(edge);
                cols.Add(bright); cols.Add(mid); cols.Add(dark);
                tris.Add(idx); tris.Add(idx + 1); tris.Add(idx + 2);
            }
            return FinalizeMesh("AgyB_MuzzleFlare", verts, cols, tris);
        }

        // Yatay ve dikey çapraz V-şekilli buz pulu; üst kameradan net seçilir.
        Mesh BuildChevronFlakeMesh(Color bright, Color mid, Color dark)
        {
            var verts = new List<Vector3>(24);
            var cols = new List<Color>(24);
            var tris = new List<int>(24);

            Vector3 nose = new Vector3(0f, 0f, 0.13f);
            Vector3 inner = new Vector3(0f, 0f, -0.02f);
            Vector3 leftW = new Vector3(-0.15f, 0f, -0.14f);
            Vector3 rightW = new Vector3(0.15f, 0f, -0.14f);
            Vector3 topW = new Vector3(0f, 0.11f, -0.11f);
            Vector3 botW = new Vector3(0f, -0.11f, -0.11f);

            AddColoredTri(verts, cols, tris, nose, leftW, inner, bright, mid, dark);
            AddColoredTri(verts, cols, tris, nose, inner, rightW, bright, dark, mid);
            AddColoredTri(verts, cols, tris, nose, topW, inner, bright, mid, dark);
            AddColoredTri(verts, cols, tris, nose, inner, botW, bright, dark, mid);

            return FinalizeMesh("AgyB_Chevron", verts, cols, tris);
        }

        // Tabanı orijinde, ucu +Z yönünde 1 birim uzunluğunda kristal diken.
        Mesh BuildBloomSpikeMesh(Color bright, Color mid, Color dark)
        {
            const int sides = 4;
            Vector3 tip = new Vector3(0f, 0f, 1f);
            Vector3 baseCenter = Vector3.zero;
            var ring = new Vector3[sides];
            for (int i = 0; i < sides; i++)
            {
                float a = i * Mathf.PI * 2f / sides + Mathf.PI * 0.25f;
                ring[i] = new Vector3(Mathf.Cos(a), Mathf.Sin(a), 0.12f);
            }
            var verts = new List<Vector3>(sides * 6);
            var cols = new List<Color>(sides * 6);
            var tris = new List<int>(sides * 6);
            for (int i = 0; i < sides; i++)
            {
                int next = (i + 1) % sides;
                AddFacet(verts, cols, tris, tip, ring[next], ring[i], bright, mid, dark);
                AddFacet(verts, cols, tris, baseCenter, ring[i], ring[next], bright, mid, dark);
            }
            return FinalizeMesh("AgyB_BloomSpike", verts, cols, tris);
        }

        Mesh BuildChipMesh(Color bright, Color mid, Color dark)
        {
            Vector3 a = new Vector3(0f, 0.7f, 0f);
            Vector3 b = new Vector3(-0.6f, -0.4f, 0.45f);
            Vector3 c = new Vector3(0.65f, -0.35f, 0.35f);
            Vector3 d = new Vector3(0.05f, -0.3f, -0.75f);
            var verts = new List<Vector3>(12);
            var cols = new List<Color>(12);
            var tris = new List<int>(12);
            AddFacet(verts, cols, tris, a, b, c, bright, mid, dark);
            AddFacet(verts, cols, tris, a, c, d, bright, mid, dark);
            AddFacet(verts, cols, tris, a, d, b, bright, mid, dark);
            AddFacet(verts, cols, tris, b, d, c, bright, mid, dark);
            return FinalizeMesh("AgyB_Chip", verts, cols, tris);
        }

        Mesh BuildCrossedMistMesh()
        {
            var verts = new List<Vector3>(12);
            var uvs = new List<Vector2>(12);
            var cols = new List<Color>(12);
            var tris = new List<int>(18);

            AddQuad(verts, uvs, cols, tris, Vector3.right, Vector3.up);
            AddQuad(verts, uvs, cols, tris, Vector3.right, Vector3.forward);
            AddQuad(verts, uvs, cols, tris, Vector3.forward, Vector3.up);

            var mesh = new Mesh { name = "AgyB_Mist" };
            mesh.SetVertices(verts);
            mesh.SetUVs(0, uvs);
            mesh.SetColors(cols);
            mesh.SetTriangles(tris, 0);
            mesh.RecalculateBounds();
            ownedAssets.Add(mesh);
            return mesh;
        }

        static void AddQuad(List<Vector3> verts, List<Vector2> uvs, List<Color> cols, List<int> tris, Vector3 u, Vector3 v)
        {
            int idx = verts.Count;
            verts.Add((-u - v) * 0.5f);
            verts.Add((u - v) * 0.5f);
            verts.Add((u + v) * 0.5f);
            verts.Add((-u + v) * 0.5f);
            uvs.Add(new Vector2(0f, 0f));
            uvs.Add(new Vector2(1f, 0f));
            uvs.Add(new Vector2(1f, 1f));
            uvs.Add(new Vector2(0f, 1f));
            for (int i = 0; i < 4; i++) cols.Add(Color.white);
            tris.Add(idx); tris.Add(idx + 1); tris.Add(idx + 2);
            tris.Add(idx); tris.Add(idx + 2); tris.Add(idx + 3);
        }

        static void AddColoredTri(
            List<Vector3> verts, List<Color> cols, List<int> tris,
            Vector3 a, Vector3 b, Vector3 c, Color ca, Color cb, Color cc)
        {
            int idx = verts.Count;
            verts.Add(a); verts.Add(b); verts.Add(c);
            cols.Add(ca); cols.Add(cb); cols.Add(cc);
            tris.Add(idx); tris.Add(idx + 1); tris.Add(idx + 2);
        }

        static void AddFacet(
            List<Vector3> verts, List<Color> cols, List<int> tris,
            Vector3 a, Vector3 b, Vector3 c, Color bright, Color mid, Color dark)
        {
            Vector3 normal = Vector3.Cross(b - a, c - a).normalized;
            Vector3 fakeLight = new Vector3(0.35f, 0.85f, 0.40f).normalized;
            float ndl = Vector3.Dot(normal, fakeLight) * 0.5f + 0.5f;
            Color shade = ndl > 0.5f
                ? Color.Lerp(mid, bright, (ndl - 0.5f) * 2f)
                : Color.Lerp(dark, mid, ndl * 2f);

            int idx = verts.Count;
            verts.Add(a); verts.Add(b); verts.Add(c);
            cols.Add(shade); cols.Add(shade); cols.Add(shade);
            tris.Add(idx); tris.Add(idx + 1); tris.Add(idx + 2);
        }

        Mesh FinalizeMesh(string meshName, List<Vector3> verts, List<Color> cols, List<int> tris)
        {
            var mesh = new Mesh { name = meshName };
            mesh.SetVertices(verts);
            mesh.SetColors(cols);
            mesh.SetTriangles(tris, 0);
            mesh.RecalculateBounds();
            ownedAssets.Add(mesh);
            return mesh;
        }

        Texture2D CreateMistTexture()
        {
            const int size = 32;
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, false, true)
            {
                name = "AgyB_MistTex",
                wrapMode = TextureWrapMode.Clamp,
            };
            var pixels = new Color32[size * size];
            for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
            {
                Vector2 p = new Vector2(x + 0.5f, y + 0.5f) * (2f / size) - Vector2.one;
                float angle = Mathf.Atan2(p.y, p.x);
                float lobe = 0.84f + 0.16f * Mathf.Sin(angle * 4f + 0.6f);
                float dist = p.magnitude / lobe;
                float alpha = Mathf.SmoothStep(0f, 1f, 1f - dist);
                pixels[y * size + x] = new Color32(255, 255, 255, (byte)(alpha * 235f));
            }
            tex.SetPixels32(pixels);
            tex.Apply(false, true);
            ownedAssets.Add(tex);
            return tex;
        }

        static int ComputeSeed(Vector3 from, Vector3 to)
        {
            unchecked
            {
                int h = 23;
                h = h * 31 + Mathf.RoundToInt(from.x * 100f);
                h = h * 31 + Mathf.RoundToInt(from.z * 100f);
                h = h * 31 + Mathf.RoundToInt(to.x * 100f);
                h = h * 31 + Mathf.RoundToInt(to.z * 100f);
                return h;
            }
        }

        static Vector3 RandomUnit(System.Random rng)
        {
            float x = (float)rng.NextDouble() * 2f - 1f;
            float y = (float)rng.NextDouble() * 2f - 1f;
            float z = (float)rng.NextDouble() * 2f - 1f;
            Vector3 v = new Vector3(x, y, z);
            return v.sqrMagnitude > 0.0001f ? v.normalized : Vector3.up;
        }

        void Cleanup()
        {
            if (root != null)
            {
                Destroy(root);
                root = null;
            }
            for (int i = 0; i < ownedAssets.Count; i++)
            {
                if (ownedAssets[i] != null) Destroy(ownedAssets[i]);
            }
            ownedAssets.Clear();
            initialized = false;
        }

        void OnDestroy() => Cleanup();
    }
}
