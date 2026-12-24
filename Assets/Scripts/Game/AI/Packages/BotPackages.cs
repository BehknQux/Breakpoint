namespace Breakpoint.Game
{
    /// <summary>Bütün paketlerin tek listesi ve amaç / yöntem ağırlıkları (tasarım sitesi "profile" listesi).</summary>
    public static class BotPackages
    {
        /// <summary>Yontem bazli paket agirliklarini acip kapatir.</summary>
        public static bool MethodsEnabled = false;

        /// <summary>İlk sürümün 15 paketi ve koruma; bütün botlar aynı örnekleri paylaşır.</summary>
        public static readonly BotPackage[] All =
        {
            new FleePackage(),
            new RetreatFightingPackage(),
            new FallBackToAlliesPackage(),
            new HideAndHealPackage(),
            new AttackPackage(),
            new GoToEnemyPackage(),
            new HoldCornerPackage(),
            new HelpAllyPackage(),
            new SearchPackage(),
            new PickCorePackage(),
            new CarryPackage(),
            new DepositPackage(),
            new EscortPackage(),
            new StealPackage(),
            new DefendTowerPackage(),
            new GuardFromAfarPackage(),
        };

        /// <summary>Amacın öncelik ağırlığı (ör. Aggressive savaşta 1.4).</summary>
        public static float PriorityWeight(Goal goal, Priority priority) => (goal, priority) switch
        {
            (Goal.Aggressive, Priority.Survive) => 0.7f,
            (Goal.Aggressive, Priority.Fight) => 1.4f,
            (Goal.Aggressive, Priority.Objective) => 0.9f,
            (Goal.Cautious, Priority.Survive) => 1.3f,
            (Goal.Cautious, Priority.Fight) => 0.8f,
            (Goal.Cautious, Priority.Objective) => 1.0f,
            (Goal.Collector, Priority.Survive) => 0.9f,
            (Goal.Collector, Priority.Fight) => 0.8f,
            (Goal.Collector, Priority.Objective) => 1.4f,
            _ => 1f,
        };

        /// <summary>Amacın öncelikteki kalma direnci (yeniden düşünmede şu anki önceliğe eklenen puan).</summary>
        public static float PriorityStay(Goal goal, Priority priority) => goal switch
        {
            Goal.Aggressive => 0.10f,
            Goal.Cautious => 0.20f,
            Goal.Collector => priority == Priority.Objective ? 0.20f : 0.10f,
            _ => 0.15f,
        };

        /// <summary>Amaç ve yöntemin pakete verdiği çarpan (ikisi çarpılır; listede yoksa 1).</summary>
        public static float PackageWeight(Goal goal, Method method, BotPackage package)
        {
            if (package == null) return 1f;
            float goalWeight = PriorityWeight(goal, package.Priority);
            if (!MethodsEnabled) return goalWeight;
            float methodWeight = (method, package.Id) switch
            {
                (Method.Ambusher, "holdcorner") => 1.7f,
                (Method.Ambusher, "guardfromafar") => 1.3f,
                (Method.HitAndRun, "retreatfighting") => 1.65f,
                _ => 1f,
            };
            return goalWeight * methodWeight;
        }
    }
}
