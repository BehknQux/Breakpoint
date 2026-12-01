using UnityEngine;

namespace Breakpoint.Game
{
    [CreateAssetMenu(menuName = "Breakpoint/Cheat")]
    public sealed class Cheat : ScriptableObject
    {
        public float reactionScale = 1f;
        public float turnScale = 1f;
        public float errorScale = 1f;
        public float speedScale = 1f;
        [Range(0f, 1f)] public float duty = 1f;

        public bool IsOn(float time) => (time % 10f) / 10f < duty;
    }
}
