using UnityEngine;

namespace Breakpoint.Game
{
    public sealed class UtilityBrain : MonoBehaviour
    {
        [Header("Runtime (read only)")]
        [SerializeField] string currentAction;

        public BotContext Context { get; private set; }
        public BotAction Current { get; private set; }

        BotAction[] actions;
        BotProfile profile;
        System.Random rng;
        BotMover mover;
        BotAim aim;
        BotSenses senses;

        float nextDecide;
        bool hadTarget;

        public void Init(
            Character character,
            MatchManager match,
            ArenaGrid grid,
            GameSettings settings,
            BotAction[] actions,
            BotProfile profile,
            Cheat cheat,
            float skill,
            int seed)
        {
            this.actions = actions;
            this.profile = profile;
            rng = new System.Random(seed);
            mover = new BotMover(character, grid, cheat);
            aim = new BotAim(character, settings, cheat, skill, rng);
            Context = new BotContext(character, match, settings, grid, mover, aim, rng);
            senses = new BotSenses(Context);
        }

        void Update()
        {
            if (Context == null) return;
            if (!Context.Self.Alive || !Context.Match.Running)
            {
                if (Current != null)
                {
                    Current.Exit(Context);
                    Current = null;
                    currentAction = "";
                }
                Context.ClearMemory();
                mover.Stop();
                hadTarget = false;
                return;
            }

            float now = Time.time, dt = Time.deltaTime;
            senses.Sense(now);

            // Re-evaluate immediately on target state change so reaction time is not masked by decideInterval.
            bool hasTarget = Context.HasTarget;
            if (now >= nextDecide || Current == null || !Current.CanRun(Context) || hasTarget != hadTarget)
                Decide(now);
            hadTarget = hasTarget;

            Current?.Tick(Context, dt);
            mover.Tick(dt);
        }

        void Decide(float now)
        {
            nextDecide = now + Context.Settings.decideInterval;
            BotAction best = null;
            float bestScore = float.NegativeInfinity;
            float bonus = Context.Settings.currentBonus;
            float noiseScale = profile.noise;

            for (int i = 0; i < actions.Length; i++)
            {
                BotAction a = actions[i];
                if (a == null || !a.CanRun(Context)) continue;
                float product = a.Product(Context);
                if (product <= 0f) continue;
                float noise = (float)(rng.NextDouble() * 2.0 - 1.0) * noiseScale;
                float score = BotAction.FinalScore(product, a.Weight * profile.WeightOf(a), a == Current, bonus, noise);
                if (score > bestScore)
                {
                    bestScore = score;
                    best = a;
                }
            }

            if (best != Current)
            {
                Current?.Exit(Context);
                Current = best;
                currentAction = Current != null ? Current.name : "";
                Current?.Enter(Context);
            }
        }
    }
}
