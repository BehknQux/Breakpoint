using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace Breakpoint.Game.Visual
{
    /// <summary>Buzul kargısı: altıgen namlu yıldızı, tek yontulu buz mızrağı, kısa tırtıklı iz ve çarpma kırıkları.</summary>
    public sealed class ShotAgyA : ShotVariant
    {
        static readonly int LegacyColor = Shader.PropertyToID("_Color");

        const float ProjectileSpeed = 230f;
        const float MinTravelTime = 0.05f;
        const float MaxTravelTime = 0.14f;
        const float MuzzleDuration = 0.11f;
        const float WakeFadeDuration = 0.12f;
        const float MoteLifetime = 0.13f;
        const float ImpactDuration = 0.28f;
        const int WakeMoteCount = 6;
        const int ShatterCount = 7;
        const int PuffCount = 5;

        struct WakeMote
        {
            public MeshRenderer Renderer;
            public Transform Transform;
            public float Distance;
            public float SpawnAge;
            public Vector3 Drift;
            public Vector3 Axis;
            public float Spin;
            public float BaseScale;
        }

        struct ShatterPiece
        {
            public MeshRenderer Renderer;
            public Transform Transform;
            public Vector3 Velocity;
            public Vector3 Axis;
            public float Spin;
            public Vector3 Scale;
            public float Lifetime;
        }

        struct FrostPuff
        {
            public MeshRenderer Renderer;
            public Transform Transform;
            public Vector3 Offset;
            public Vector3 Drift;
            public float StartScale;
            public float EndScale;
            public float Lifetime;
            public float Delay;
            public Quaternion Rotation;
        }

        readonly List<Object> ownedAssets = new();
        MaterialPropertyBlock block;

        GameObject root;
        Transform muzzleStarTf, muzzleRingTf;
        MeshRenderer muzzleStarRd, muzzleRingRd;
        Transform lanceTf;
        MeshRenderer lanceRd;
        Transform wakeRibbonTf;
        MeshRenderer wakeRibbonRd;
        Transform impactFlashTf;
        MeshRenderer impactFlashRd;

        WakeMote[] wakeMotes;
        ShatterPiece[] shatterPieces;
        FrostPuff[] frostPuffs;

        Vector3 origin, target, direction, right, up;
        Quaternion shotRotation;
        Color frostBright, frostMid, frostDark, puffTint;
        float distance, travelTime, maxWakeLength;
        float duration = 0.44f;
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

            // Karda kontrast için parlak kırağı, doygun takım rengi ve koyu arduvaz gölge tonları.
            frostBright = Color.Lerp(team, Color.white, 0.72f);
            frostMid = Color.Lerp(team, new Color(0.55f, 0.85f, 1f), 0.22f);
            frostDark = Color.Lerp(team, new Color(0.08f, 0.14f, 0.24f), 0.56f);
            puffTint = Color.Lerp(team, new Color(0.84f, 0.94f, 1f), 0.62f);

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
            maxWakeLength = Mathf.Min(3.6f, distance * 0.62f);
            duration = hit
                ? Mathf.Min(0.50f, travelTime + ImpactDuration)
                : Mathf.Min(0.32f, travelTime + WakeFadeDuration);

            var rng = new System.Random(ComputeSeed(from, to));

            root = new GameObject("ShotAgyA_Root");
            root.transform.SetParent(transform, false);

            Material crystalMat = CreateMaterial("AgyA_Crystal", null, CullMode.Back);
            Material flatMat = CreateMaterial("AgyA_Flat", null, CullMode.Off);
            Texture2D puffTex = CreateFrostPuffTexture();
            Material puffMat = CreateMaterial("AgyA_Puff", puffTex, CullMode.Off);

            Mesh lanceMesh = BuildLanceMesh(frostBright, frostMid, frostDark);
            Mesh starMesh = BuildHexStarMesh(frostBright, frostMid, 0.36f, 0.10f);
            Mesh ringMesh = BuildRingMesh(frostDark, frostMid, 0.21f, 0.28f);
            Mesh ribbonMesh = BuildJaggedRibbonMesh(frostBright, frostMid);
            Mesh shardMesh = BuildSplinterMesh(frostBright, frostMid, frostDark);
            Mesh puffMesh = BuildCrossedPuffMesh();

            (muzzleStarTf, muzzleStarRd) = CreatePart("MuzzleStar", starMesh, flatMat);
            (muzzleRingTf, muzzleRingRd) = CreatePart("MuzzleRing", ringMesh, flatMat);
            (lanceTf, lanceRd) = CreatePart("IceLance", lanceMesh, crystalMat);
            (wakeRibbonTf, wakeRibbonRd) = CreatePart("WakeRibbon", ribbonMesh, flatMat);

            wakeMotes = new WakeMote[WakeMoteCount];
            for (int i = 0; i < WakeMoteCount; i++)
            {
                var (tf, rd) = CreatePart("WakeMote", shardMesh, crystalMat);
                float frac = (i + 0.35f + (float)rng.NextDouble() * 0.45f) / WakeMoteCount;
                frac = Mathf.Clamp(frac, 0.08f, 0.94f);
                float angle = (float)(rng.NextDouble() * Mathf.PI * 2.0);
                Vector3 radial = right * Mathf.Cos(angle) + up * Mathf.Sin(angle);
                wakeMotes[i] = new WakeMote
                {
                    Transform = tf,
                    Renderer = rd,
                    Distance = frac * distance,
                    SpawnAge = frac * travelTime,
                    Drift = radial * (0.45f + (float)rng.NextDouble() * 0.65f) + Vector3.up * 0.25f,
                    Axis = RandomUnit(rng),
                    Spin = 240f + (float)rng.NextDouble() * 320f,
                    BaseScale = 0.055f + (float)rng.NextDouble() * 0.045f,
                };
            }

            if (hasHit)
            {
                (impactFlashTf, impactFlashRd) = CreatePart("ImpactFlash", starMesh, flatMat);

                shatterPieces = new ShatterPiece[ShatterCount];
                for (int i = 0; i < ShatterCount; i++)
                {
                    var (tf, rd) = CreatePart("Shatter", shardMesh, crystalMat);
                    float angle = (i + (float)rng.NextDouble() * 0.6f) * (Mathf.PI * 2f / ShatterCount);
                    Vector3 radial = right * Mathf.Cos(angle) + up * Mathf.Sin(angle);
                    float speed = 2.4f + (float)rng.NextDouble() * 2.8f;
                    Vector3 vel = (-direction * (0.65f + (float)rng.NextDouble() * 0.7f) + radial * 1.15f + Vector3.up * 0.45f).normalized * speed;
                    float len = 0.14f + (float)rng.NextDouble() * 0.14f;
                    float thick = 0.045f + (float)rng.NextDouble() * 0.03f;
                    shatterPieces[i] = new ShatterPiece
                    {
                        Transform = tf,
                        Renderer = rd,
                        Velocity = vel,
                        Axis = RandomUnit(rng),
                        Spin = 300f + (float)rng.NextDouble() * 480f,
                        Scale = new Vector3(thick, thick, len),
                        Lifetime = 0.18f + (float)rng.NextDouble() * 0.10f,
                    };
                }

                frostPuffs = new FrostPuff[PuffCount];
                for (int i = 0; i < PuffCount; i++)
                {
                    var (tf, rd) = CreatePart("FrostPuff", puffMesh, puffMat);
                    float angle = i * 2.399963f + (float)rng.NextDouble() * 0.4f;
                    Vector3 radial = right * Mathf.Cos(angle) + up * Mathf.Sin(angle);
                    frostPuffs[i] = new FrostPuff
                    {
                        Transform = tf,
                        Renderer = rd,
                        Offset = radial * (0.06f + (float)rng.NextDouble() * 0.10f) - direction * 0.08f,
                        Drift = radial * (0.55f + (float)rng.NextDouble() * 0.55f) - direction * 0.4f + Vector3.up * (0.5f + (float)rng.NextDouble() * 0.4f),
                        StartScale = 0.18f + (float)rng.NextDouble() * 0.10f,
                        EndScale = 0.52f + (float)rng.NextDouble() * 0.22f,
                        Lifetime = 0.20f + (float)rng.NextDouble() * 0.08f,
                        Delay = (float)rng.NextDouble() * 0.025f,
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
            RenderLance(age);
            RenderWake(age);
            RenderImpact(age);
        }

        void RenderMuzzle(float age)
        {
            if (age < MuzzleDuration)
            {
                float t = age / MuzzleDuration;
                float easeOut = 1f - (1f - t) * (1f - t);
                float alpha = (1f - t) * (1f - t);

                muzzleStarRd.enabled = true;
                muzzleStarTf.position = origin + direction * (0.05f + easeOut * 0.16f);
                muzzleStarTf.rotation = shotRotation * Quaternion.Euler(0f, 0f, t * 55f);
                float starScale = Mathf.Lerp(0.35f, 1.05f, easeOut) * (1f - 0.35f * t);
                muzzleStarTf.localScale = Vector3.one * starScale;
                SetTint(muzzleStarRd, Color.white, alpha * 0.95f);

                muzzleRingRd.enabled = true;
                muzzleRingTf.position = origin + direction * (0.03f + easeOut * 0.08f);
                muzzleRingTf.rotation = shotRotation * Quaternion.Euler(0f, 0f, -t * 35f);
                muzzleRingTf.localScale = Vector3.one * Mathf.Lerp(0.45f, 1.35f, easeOut);
                SetTint(muzzleRingRd, Color.white, alpha * 0.80f);
            }
            else
            {
                muzzleStarRd.enabled = false;
                muzzleRingRd.enabled = false;
            }
        }

        void RenderLance(float age)
        {
            if (age <= travelTime && distance > 0.001f)
            {
                float progress = age / travelTime;
                float traveled = progress * distance;
                float lengthFit = Mathf.Clamp01(distance / 1.15f);
                float popIn = Mathf.Clamp01(age / 0.018f);

                lanceRd.enabled = true;
                lanceTf.position = origin + direction * traveled;
                lanceTf.rotation = shotRotation * Quaternion.Euler(0f, 0f, age * 420f);
                lanceTf.localScale = new Vector3(popIn, popIn, Mathf.Lerp(0.5f, 1f, popIn) * Mathf.Max(0.4f, lengthFit));
                SetTint(lanceRd, Color.white, 0.98f);
            }
            else
            {
                lanceRd.enabled = false;
            }
        }

        void RenderWake(float age)
        {
            // Kısa ve tırtıklı kırağı kuyruğu: mızrağın arkasından gelir, asla tüm hattı kaplamaz.
            float wakeEndAge = travelTime + WakeFadeDuration;
            if (age <= wakeEndAge && maxWakeLength > 0.05f)
            {
                float headDist = Mathf.Min(distance, (age / travelTime) * distance) - 0.16f;
                float tailDist;
                float alpha;
                if (age <= travelTime)
                {
                    tailDist = Mathf.Max(0f, headDist - maxWakeLength);
                    alpha = 0.82f;
                }
                else
                {
                    float fadeT = (age - travelTime) / WakeFadeDuration;
                    float baseTail = Mathf.Max(0f, headDist - maxWakeLength);
                    tailDist = Mathf.Lerp(baseTail, headDist, fadeT * fadeT);
                    alpha = (1f - fadeT) * 0.82f;
                }

                float segLen = headDist - tailDist;
                if (segLen > 0.04f && alpha > 0.01f)
                {
                    wakeRibbonRd.enabled = true;
                    wakeRibbonTf.position = origin + direction * headDist;
                    wakeRibbonTf.rotation = shotRotation;
                    float widthScale = Mathf.Lerp(1f, 0.35f, Mathf.Clamp01((age - travelTime) / WakeFadeDuration));
                    wakeRibbonTf.localScale = new Vector3(widthScale, widthScale, segLen);
                    SetTint(wakeRibbonRd, Color.white, alpha);
                }
                else
                {
                    wakeRibbonRd.enabled = false;
                }
            }
            else
            {
                wakeRibbonRd.enabled = false;
            }

            for (int i = 0; i < wakeMotes.Length; i++)
            {
                ref var mote = ref wakeMotes[i];
                float localAge = age - mote.SpawnAge;
                if (localAge >= 0f && localAge < MoteLifetime)
                {
                    float t = localAge / MoteLifetime;
                    mote.Renderer.enabled = true;
                    mote.Transform.position = origin + direction * mote.Distance + mote.Drift * localAge;
                    mote.Transform.rotation = Quaternion.AngleAxis(mote.Spin * localAge, mote.Axis);
                    float s = mote.BaseScale * (1f - t * t);
                    mote.Transform.localScale = new Vector3(s, s, s * 1.9f);
                    SetTint(mote.Renderer, Color.white, (1f - t) * 0.9f);
                }
                else
                {
                    mote.Renderer.enabled = false;
                }
            }
        }

        void RenderImpact(float age)
        {
            if (!hasHit) return;

            float impAge = age - travelTime;
            if (impAge < 0f)
            {
                impactFlashRd.enabled = false;
                for (int i = 0; i < shatterPieces.Length; i++) shatterPieces[i].Renderer.enabled = false;
                for (int i = 0; i < frostPuffs.Length; i++) frostPuffs[i].Renderer.enabled = false;
                return;
            }

            Vector3 contact = target - direction * 0.06f;

            // Kısa çarpma kıvılcım yıldızı.
            const float flashLife = 0.085f;
            if (impAge < flashLife)
            {
                float t = impAge / flashLife;
                float ease = 1f - (1f - t) * (1f - t);
                impactFlashRd.enabled = true;
                impactFlashTf.position = contact;
                impactFlashTf.rotation = shotRotation * Quaternion.Euler(0f, 0f, 25f + t * 40f);
                impactFlashTf.localScale = Vector3.one * Mathf.Lerp(0.4f, 1.15f, ease);
                SetTint(impactFlashRd, Color.white, (1f - t) * 0.95f);
            }
            else
            {
                impactFlashRd.enabled = false;
            }

            // Balistik buz kırıkları.
            const float gravity = 7.5f;
            for (int i = 0; i < shatterPieces.Length; i++)
            {
                ref var piece = ref shatterPieces[i];
                if (impAge < piece.Lifetime)
                {
                    float t = impAge / piece.Lifetime;
                    piece.Renderer.enabled = true;
                    Vector3 pos = contact + piece.Velocity * impAge + Vector3.down * (0.5f * gravity * impAge * impAge);
                    piece.Transform.position = pos;
                    piece.Transform.rotation = Quaternion.AngleAxis(piece.Spin * impAge, piece.Axis);
                    piece.Transform.localScale = piece.Scale * (1f - t * t * 0.85f);
                    SetTint(piece.Renderer, Color.white, 1f - t * t);
                }
                else
                {
                    piece.Renderer.enabled = false;
                }
            }

            // Çarpma noktasında yumuşak kırağı dumanı.
            for (int i = 0; i < frostPuffs.Length; i++)
            {
                ref var puff = ref frostPuffs[i];
                float pAge = impAge - puff.Delay;
                if (pAge >= 0f && pAge < puff.Lifetime)
                {
                    float t = pAge / puff.Lifetime;
                    float ease = 1f - (1f - t) * (1f - t);
                    puff.Renderer.enabled = true;
                    puff.Transform.position = contact + puff.Offset + puff.Drift * (ease * 0.35f);
                    puff.Transform.rotation = puff.Rotation;
                    puff.Transform.localScale = Vector3.one * Mathf.Lerp(puff.StartScale, puff.EndScale, ease);
                    float alpha = Mathf.Sin(Mathf.Clamp01(t / 0.2f) * Mathf.PI * 0.5f) * (1f - t) * 0.72f;
                    SetTint(puff.Renderer, puffTint, alpha);
                }
                else
                {
                    puff.Renderer.enabled = false;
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

        // Altıgen yontulu buz mızrağı: yüzey başına düz gölgeli vertex rengi.
        Mesh BuildLanceMesh(Color bright, Color mid, Color dark)
        {
            const int sides = 6;
            const float radius = 0.115f;
            const float noseZ = 0.72f;
            const float tailZ = -0.43f;
            const float ringZ = 0.10f;

            var ring = new Vector3[sides];
            for (int i = 0; i < sides; i++)
            {
                float a = i * Mathf.PI * 2f / sides;
                ring[i] = new Vector3(Mathf.Cos(a) * radius, Mathf.Sin(a) * radius, ringZ);
            }
            Vector3 nose = new Vector3(0f, 0f, noseZ);
            Vector3 tail = new Vector3(0f, 0f, tailZ);

            var verts = new List<Vector3>(sides * 6);
            var cols = new List<Color>(sides * 6);
            var tris = new List<int>(sides * 6);

            for (int i = 0; i < sides; i++)
            {
                int next = (i + 1) % sides;
                AddFacet(verts, cols, tris, nose, ring[next], ring[i], bright, mid, dark);
                AddFacet(verts, cols, tris, tail, ring[i], ring[next], bright, mid, dark);
            }
            return FinalizeMesh("AgyA_Lance", verts, cols, tris);
        }

        Mesh BuildSplinterMesh(Color bright, Color mid, Color dark)
        {
            Vector3 tip = new Vector3(0f, 0f, 0.65f);
            Vector3 back = new Vector3(0f, 0f, -0.35f);
            Vector3[] ring =
            {
                new Vector3(0f, 0.24f, 0.05f),
                new Vector3(0.20f, -0.06f, 0f),
                new Vector3(-0.04f, -0.22f, -0.05f),
                new Vector3(-0.21f, 0.04f, 0.02f),
            };
            var verts = new List<Vector3>(24);
            var cols = new List<Color>(24);
            var tris = new List<int>(24);
            for (int i = 0; i < 4; i++)
            {
                int next = (i + 1) % 4;
                AddFacet(verts, cols, tris, tip, ring[next], ring[i], bright, mid, dark);
                AddFacet(verts, cols, tris, back, ring[i], ring[next], bright, mid, dark);
            }
            return FinalizeMesh("AgyA_Splinter", verts, cols, tris);
        }

        Mesh BuildHexStarMesh(Color bright, Color mid, float outerR, float innerR)
        {
            const int points = 6;
            const int total = points * 2;
            var verts = new List<Vector3>(total * 3);
            var cols = new List<Color>(total * 3);
            var tris = new List<int>(total * 3);
            Vector3 center = new Vector3(0f, 0f, 0.02f);

            for (int i = 0; i < total; i++)
            {
                float a0 = i * Mathf.PI * 2f / total;
                float a1 = (i + 1) * Mathf.PI * 2f / total;
                float r0 = (i % 2 == 0) ? outerR : innerR;
                float r1 = ((i + 1) % 2 == 0) ? outerR : innerR;
                Vector3 p0 = new Vector3(Mathf.Cos(a0) * r0, Mathf.Sin(a0) * r0, 0f);
                Vector3 p1 = new Vector3(Mathf.Cos(a1) * r1, Mathf.Sin(a1) * r1, 0f);
                Color edgeCol = (i % 2 == 0) ? bright : mid;

                int idx = verts.Count;
                verts.Add(center);
                verts.Add(p0);
                verts.Add(p1);
                cols.Add(Color.white);
                cols.Add(edgeCol);
                cols.Add(mid);
                tris.Add(idx);
                tris.Add(idx + 1);
                tris.Add(idx + 2);
            }
            return FinalizeMesh("AgyA_HexStar", verts, cols, tris);
        }

        Mesh BuildRingMesh(Color outerCol, Color innerCol, float innerR, float outerR)
        {
            const int segs = 12;
            var verts = new List<Vector3>(segs * 2);
            var cols = new List<Color>(segs * 2);
            var tris = new List<int>(segs * 6);
            for (int i = 0; i < segs; i++)
            {
                float a = i * Mathf.PI * 2f / segs;
                float c = Mathf.Cos(a), s = Mathf.Sin(a);
                verts.Add(new Vector3(c * innerR, s * innerR, 0f));
                verts.Add(new Vector3(c * outerR, s * outerR, 0f));
                cols.Add(innerCol);
                cols.Add(outerCol);
                int i0 = i * 2;
                int i1 = ((i + 1) % segs) * 2;
                tris.Add(i0); tris.Add(i0 + 1); tris.Add(i1 + 1);
                tris.Add(i0); tris.Add(i1 + 1); tris.Add(i1);
            }
            return FinalizeMesh("AgyA_Ring", verts, cols, tris);
        }

        // Çift düzlemli (yatay + dikey) testere dişli kısa kırağı şeridi; -Z yönünde 0..1 uzunluğunda.
        Mesh BuildJaggedRibbonMesh(Color headCol, Color tailCol)
        {
            const int steps = 7;
            var verts = new List<Vector3>();
            var cols = new List<Color>();
            var tris = new List<int>();

            float[] widths = { 0.095f, 0.155f, 0.065f, 0.130f, 0.055f, 0.085f, 0.025f, 0.002f };
            for (int plane = 0; plane < 2; plane++)
            {
                int baseIdx = verts.Count;
                for (int i = 0; i <= steps; i++)
                {
                    float t = i / (float)steps;
                    float z = -t;
                    float w = widths[i];
                    float skew = (i % 2 == 0 ? 1f : -1f) * 0.015f * (1f - t);
                    Color c = Color.Lerp(headCol, tailCol, t);
                    c.a = Mathf.Pow(1f - t, 1.35f);

                    Vector3 a = plane == 0 ? new Vector3(-w + skew, 0f, z) : new Vector3(0f, -w + skew, z);
                    Vector3 b = plane == 0 ? new Vector3(w + skew, 0f, z) : new Vector3(0f, w + skew, z);
                    verts.Add(a);
                    verts.Add(b);
                    cols.Add(c);
                    cols.Add(c);

                    if (i < steps)
                    {
                        int r0 = baseIdx + i * 2;
                        int r1 = r0 + 2;
                        tris.Add(r0); tris.Add(r1); tris.Add(r0 + 1);
                        tris.Add(r0 + 1); tris.Add(r1); tris.Add(r1 + 1);
                    }
                }
            }
            return FinalizeMesh("AgyA_WakeRibbon", verts, cols, tris);
        }

        Mesh BuildCrossedPuffMesh()
        {
            var verts = new List<Vector3>(12);
            var uvs = new List<Vector2>(12);
            var cols = new List<Color>(12);
            var tris = new List<int>(18);

            AddQuad(verts, uvs, cols, tris, Vector3.right, Vector3.up);
            AddQuad(verts, uvs, cols, tris, Vector3.right, Vector3.forward);
            AddQuad(verts, uvs, cols, tris, Vector3.forward, Vector3.up);

            var mesh = new Mesh { name = "AgyA_Puff" };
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
            verts.Add(a);
            verts.Add(b);
            verts.Add(c);
            cols.Add(shade);
            cols.Add(shade);
            cols.Add(shade);
            tris.Add(idx);
            tris.Add(idx + 1);
            tris.Add(idx + 2);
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

        Texture2D CreateFrostPuffTexture()
        {
            const int size = 32;
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, false, true)
            {
                name = "AgyA_FrostPuffTex",
                wrapMode = TextureWrapMode.Clamp,
            };
            var pixels = new Color32[size * size];
            for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
            {
                Vector2 p = new Vector2(x + 0.5f, y + 0.5f) * (2f / size) - Vector2.one;
                float angle = Mathf.Atan2(p.y, p.x);
                float lobe = 0.86f + 0.14f * Mathf.Cos(angle * 6f);
                float dist = p.magnitude / lobe;
                float alpha = Mathf.SmoothStep(0f, 1f, 1f - dist);
                pixels[y * size + x] = new Color32(255, 255, 255, (byte)(alpha * alpha * 255f));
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
                int h = 17;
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
