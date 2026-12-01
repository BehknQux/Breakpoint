using System;
using UnityEngine;

namespace Breakpoint.Game
{
    [CreateAssetMenu(menuName = "Breakpoint/Bot Profile")]
    public sealed class BotProfile : ScriptableObject
    {
        [Serializable]
        public struct ActionWeight
        {
            public BotAction action;
            public float weight;
        }

        public ActionWeight[] weights;
        public float noise = 0.05f;

        public float WeightOf(BotAction action)
        {
            if (weights == null) return 1f;
            for (int i = 0; i < weights.Length; i++)
                if (weights[i].action == action) return weights[i].weight;
            return 1f;
        }
    }
}
