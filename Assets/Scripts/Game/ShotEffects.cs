using Breakpoint.Game.Visual;
using UnityEngine;

namespace Breakpoint.Game
{
    /// <summary>Ateşte asadan vuruş noktasına uçan buz kıymığı (yalnız görüntü; vuruş anında işlenmiştir).</summary>
    public sealed class ShotEffects : MonoBehaviour
    {
        // Saniyede 10 atış x 0,55 sn ömür = aynı anda en çok 6.
        const int PoolSize = 6;

        readonly ShotClaudeA[] shots = new ShotClaudeA[PoolSize];
        readonly float[] firedAt = new float[PoolSize];
        readonly bool[] active = new bool[PoolSize];
        Character character;
        BotAnimator botAnimator;
        MatchManager match;
        Color teamColor;
        int next;

        /// <summary>Efektleri kurar ve karakterin ateş olayını dinler.</summary>
        public void Init(Character character, BotAnimator botAnimator, Color teamColor)
        {
            if (Application.isBatchMode) return;
            this.character = character;
            this.botAnimator = botAnimator;
            this.teamColor = teamColor;
            match = character.GetComponentInParent<MatchManager>();
            if (match == null) match = FindAnyObjectByType<MatchManager>();
            character.Fired += OnFired;
            character.Respawned += OnRespawned;
        }

        void OnFired(Vector3 origin, Vector3 end, Character hit)
        {
            int i = next;
            next = (next + 1) % PoolSize;
            // Köşeler dünya uzayında: botun altına bağlanmaz, yoksa botla birlikte kayar.
            if (shots[i] == null) shots[i] = new GameObject("Shot").AddComponent<ShotClaudeA>();
            Vector3 start = botAnimator != null ? botAnimator.MuzzlePosition : origin;
            // Açık havaya giden ışın menzil sonunda biter; orada çarpma çizilmez.
            bool contact = hit != null || match == null || Vector3.Distance(origin, end) < match.Settings.range - 0.02f;
            shots[i].Init(start, end, teamColor, contact);
            shots[i].Render(0f);
            firedAt[i] = Time.time;
            active[i] = true;
        }

        void Update()
        {
            for (int i = 0; i < PoolSize; i++)
            {
                if (!active[i]) continue;
                float age = Time.time - firedAt[i];
                shots[i].Render(age);
                active[i] = age < shots[i].Duration;
            }
        }

        void OnRespawned(Character bot)
        {
            for (int i = 0; i < PoolSize; i++)
            {
                if (shots[i] != null) shots[i].Render(-1f);
                active[i] = false;
            }
        }

        void OnDestroy()
        {
            if (character != null)
            {
                character.Fired -= OnFired;
                character.Respawned -= OnRespawned;
            }
            foreach (var shot in shots)
                if (shot != null) Destroy(shot.gameObject);
        }
    }
}
