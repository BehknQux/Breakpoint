using UnityEngine;

namespace Breakpoint.Game
{
    /// <summary>Test senaryosunu başlatır, yeniden kurar ve normal maça döner.</summary>
    public sealed class TestScenarioRunner : MonoBehaviour
    {
        public TestScenario ActiveScenario { get; private set; }
        /// <summary>Senaryonun izlenecek botu; geçerli indeks yoksa null.</summary>
        public Character FocusBot { get; private set; }
        public MatchManager Match { get; private set; }
        public bool IsScenarioActive => ActiveScenario != null;

        GameSettings objectiveSettings;
        bool previousEnableObjective;
        string objectiveMatchId;

        /// <summary>Senaryoyu kurar ve izlenecek botu döndürür.</summary>
        public Character RunScenario(TestScenario scenario)
        {
            if (Match == null) Match = FindAnyObjectByType<MatchManager>();
            if (Match == null || scenario == null) return null;
            RestoreObjectiveSetting();
            if (RequiresObjective(scenario) && Match.Settings != null)
            {
                objectiveSettings = Match.Settings;
                previousEnableObjective = objectiveSettings.enableObjective;
                objectiveSettings.enableObjective = true;
            }

            try
            {
                Match.StartScenario(scenario);
                objectiveMatchId = Match.MatchId;
            }
            catch
            {
                RestoreObjectiveSetting();
                throw;
            }
            ActiveScenario = scenario;
            int i = scenario.WatchBotIndex;
            FocusBot = i >= 0 && i < Match.Characters.Count ? Match.Characters[i] : null;
            return FocusBot;
        }

        /// <summary>Etkin senaryoyu baştan kurar; senaryo yoksa null döner.</summary>
        public Character RestartActive() => ActiveScenario != null ? RunScenario(ActiveScenario) : null;

        /// <summary>Senaryoyu bırakıp normal maçı baştan başlatır.</summary>
        public void ReturnToNormalMatch()
        {
            RestoreObjectiveSetting();
            ActiveScenario = null;
            FocusBot = null;
            if (Match == null) Match = FindAnyObjectByType<MatchManager>();
            if (Match != null) Match.StartNormalMatch();
        }

        void LateUpdate()
        {
            if (objectiveSettings != null && (Match == null || !Match.Running || Match.MatchId != objectiveMatchId))
                RestoreObjectiveSetting();
        }

        void OnDisable() => RestoreObjectiveSetting();

        void RestoreObjectiveSetting()
        {
            if (objectiveSettings != null) objectiveSettings.enableObjective = previousEnableObjective;
            objectiveSettings = null;
            objectiveMatchId = null;
        }

        static bool RequiresObjective(TestScenario scenario) =>
            scenario.Category == "Görev" || scenario.Towers?.Length > 0 || scenario.Cores?.Length > 0
            || (scenario.ExpectedPackages != null && System.Array.Exists(scenario.ExpectedPackages,
                package => package is "pickcore" or "carry" or "deposit" or "koru" or "steal" or "defendtower" or "guardfromafar"));
    }

    /// <summary>Beyni olmayan mankeni belirli aralıkla ateş ettirir.</summary>
    public sealed class DummyBotDriver : MonoBehaviour
    {
        Character self;
        MatchManager match;
        float interval, nextFireAt;
        int targetIndex;

        public void Init(Character self, MatchManager match, float interval, int targetIndex)
        {
            this.self = self;
            this.match = match;
            this.interval = Mathf.Max(0.1f, interval);
            this.targetIndex = targetIndex;
            nextFireAt = Time.time + this.interval;
        }

        void Update()
        {
            if (match == null || !match.Running || !self.Alive || Time.time < nextFireAt) return;
            nextFireAt = Time.time + interval;

            Character target = targetIndex >= 0 && targetIndex < match.Characters.Count ? match.Characters[targetIndex] : null;
            if (target != null && target != self && target.Alive)
            {
                Vector3 d = target.transform.position - self.transform.position;
                self.TurnTowards(Mathf.Atan2(d.x, d.z) * Mathf.Rad2Deg, 360f, 1f); // anında döner
            }
            else target = null;
            self.Fire(self.Yaw, target);
        }
    }
}
