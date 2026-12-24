using UnityEngine;

namespace Breakpoint.Game.Visual
{
    [DefaultExecutionOrder(300)]
    sealed class BotWinterVisual : MonoBehaviour
    {
        static readonly int Freeze = Shader.PropertyToID("_Freeze");
        static readonly int FootY = Shader.PropertyToID("_FootY");
        static readonly int BodyHeight = Shader.PropertyToID("_BodyHeight");
        static readonly int Flash = Shader.PropertyToID("_Flash");

        MaterialPropertyBlock properties; // alan başlatıcısında kurulamaz
        Character character;
        Renderer[] geometry, skinRenderers, staffRenderers;
        Renderer cameraLayerSource;
        Transform stick, staff;
        Transform[] shards;
        Renderer[][] shardRenderers;
        WinterModel shardModel;
        Material skin;
        Color teamColor;
        float maxHealth, flashUntil, diedAt;
        bool shattered;
        public int Life { get; private set; }

        public void Init(Character bot, float health, Shader toon, WinterModel staffModel, WinterModel shard)
        {
            properties = new MaterialPropertyBlock();
            character = bot;
            maxHealth = Mathf.Max(health, 1f);
            shardModel = shard;
            stick = transform.Find("RifleStick");
            geometry = System.Array.FindAll(GetComponentsInChildren<Renderer>(true),
                renderer => renderer is MeshRenderer || renderer is SkinnedMeshRenderer);
            var skins = GetComponentsInChildren<SkinnedMeshRenderer>(true);
            skinRenderers = skins.Length > 0 ? skins : System.Array.FindAll(geometry, r => stick == null || !r.transform.IsChildOf(stick));
            var source = System.Array.Find(skins, r => r.name.Contains("Alpha_Surface"));
            cameraLayerSource = source != null ? source : (skinRenderers.Length > 0 ? skinRenderers[0] : null);
            teamColor = WinterModel.ReadColor(cameraLayerSource != null ? cameraLayerSource.sharedMaterial : null);
            if (toon != null)
            {
                skin = new Material(toon);
                skin.SetColor(WinterModel.BaseColor, teamColor);
                foreach (var renderer in skinRenderers)
                {
                    var slots = renderer.sharedMaterials;
                    for (int i = 0; i < slots.Length; i++) slots[i] = skin;
                    renderer.sharedMaterials = slots;
                }
            }
            if (stick != null && staffModel != null)
            {
                // Çubuk çok ince ölçekli; asa konumunu ve dönüşünü dünya uzayında izler.
                var instance = staffModel.Create(transform);
                staff = instance.Root;
                staff.localScale = Vector3.Scale(staff.localScale, new Vector3(0.5f, 0.5f, 0.85f)); // yüzü kapatmasın
                staffRenderers = staff.GetComponentsInChildren<Renderer>();
                instance.SetTeam(teamColor, 1.4f);
                foreach (var old in stick.GetComponentsInChildren<Renderer>()) old.forceRenderingOff = true; // çubuk ağı alt nesnede
            }
            character.Damaged += OnDamaged;
            character.Died += OnDied;
            character.Respawned += OnRespawned;
            if (!bot.Alive) OnDied(bot, null);
        }

        void LateUpdate()
        {
            float now = Time.time;
            bool alive = character.Alive;
            if (staff != null)
            {
                staff.SetPositionAndRotation(stick.position - stick.up * 0.04f, stick.rotation);
                if (cameraLayerSource != null) CopyLayer(staffRenderers, cameraLayerSource.gameObject.layer);
            }
            if (skin != null)
            {
                properties.SetFloat(Freeze, alive ? Mathf.Min(0.75f, Mathf.Clamp01(1f - character.Health / maxHealth)) : 1f);
                properties.SetFloat(FootY, transform.position.y);
                properties.SetFloat(BodyHeight, alive ? 1.15f : 2.1f);
                properties.SetFloat(Flash, Mathf.Clamp01((flashUntil - now) / 0.12f));
                foreach (var renderer in skinRenderers) renderer.SetPropertyBlock(properties);
            }
            if (alive) return;

            float age = now - diedAt - 1f;
            if (age < 0f) return;
            if (!shattered)
            {
                shattered = true;
                foreach (var renderer in geometry) renderer.forceRenderingOff = true;
                if (staff != null) staff.gameObject.SetActive(false);
                if (shardModel != null && shards == null)
                {
                    shards = new Transform[12];
                    shardRenderers = new Renderer[shards.Length][];
                    for (int i = 0; i < shards.Length; i++)
                    {
                        var shard = shardModel.Create(transform);
                        shard.SetTeam(teamColor, 0.65f);
                        shards[i] = shard.Root;
                        shardRenderers[i] = shard.Root.GetComponentsInChildren<Renderer>();
                    }
                }
            }
            AnimateShards(age);
        }

        void AnimateShards(float age)
        {
            if (shards == null) return;
            for (int i = 0; i < shards.Length; i++)
            {
                var shard = shards[i];
                shard.gameObject.SetActive(age < 0.65f);
                if (age >= 0.65f) continue;
                if (cameraLayerSource != null) CopyLayer(shardRenderers[i], cameraLayerSource.gameObject.layer);
                float angle = i * 2.399963f;
                Vector3 outward = new(Mathf.Cos(angle), 0f, Mathf.Sin(angle));
                float startY = 0.35f + (i % 5) * 0.23f;
                float y = Mathf.Max(0.06f, startY + (1.3f + i % 3) * age - 5f * age * age);
                shard.localPosition = outward * (0.12f + (1.8f + i % 4 * 0.4f) * age) + Vector3.up * y;
                shard.localRotation = Quaternion.Euler(i * 21f + age * 480f, angle * Mathf.Rad2Deg, age * 250f);
                shard.localScale = Vector3.one * (0.85f + (i % 3) * 0.25f) * Mathf.Clamp01((0.65f - age) * 7f);
            }
        }

        // Birinci şahıs kamerasının gövde için seçtiği katmanı yeni ağlara da uygula.
        static void CopyLayer(Renderer[] renderers, int layer)
        {
            foreach (var renderer in renderers)
                if (renderer.gameObject.layer != layer) renderer.gameObject.layer = layer;
        }

        void OnDamaged(Character bot, Character attacker, float damage) => flashUntil = Time.time + 0.12f;

        void OnDied(Character bot, Character killer)
        {
            diedAt = Time.time;
            // Kapsül görünümü, Character tarafından gizlense de buz heykeli bir saniye kalır.
            foreach (var renderer in geometry) renderer.enabled = true;
        }

        void OnRespawned(Character bot)
        {
            Life++;
            flashUntil = 0f;
            shattered = false;
            foreach (var renderer in geometry) renderer.forceRenderingOff = staff != null && renderer.transform.IsChildOf(stick);
            if (staff != null) staff.gameObject.SetActive(true);
            AnimateShards(0.65f);
        }

        void OnDestroy()
        {
            if (character != null)
            {
                character.Damaged -= OnDamaged;
                character.Died -= OnDied;
                character.Respawned -= OnRespawned;
            }
            if (skin != null) Destroy(skin);
        }
    }
}
