using UnityEngine;

namespace Breakpoint.Game
{
    // Shared ScriptableObject asset; must hold no per-bot state.
    public abstract class BotAction : ScriptableObject
    {
        [SerializeField] float weight = 1f;
        [SerializeField] Consideration[] considerations;

        public float Weight => weight;
        public Consideration[] Considerations => considerations;

        public float Product(BotContext c)
        {
            float prod = 1f;
            if (considerations == null || considerations.Length == 0) return prod;
            int n = considerations.Length;
            for (int i = 0; i < n; i++)
            {
                float s = considerations[i].Score(c);
                prod *= Compensate(s, n);
                if (prod <= 0f) return 0f;
            }
            return prod;
        }

        // Prevents actions with more considerations from being systematically scored lower.
        public static float Compensate(float s, int n) => s + (1f - s) * (1f - 1f / n) * s;

        public static float FinalScore(float product, float weight, bool isCurrent, float currentBonus, float noise)
            => product <= 0f ? 0f : product * weight + (isCurrent ? currentBonus : 0f) + noise;

        public abstract bool CanRun(BotContext c);
        public virtual void Enter(BotContext c) { }
        public abstract void Tick(BotContext c, float dt);
        public virtual void Exit(BotContext c) => c.Mover.Stop();
    }
}
