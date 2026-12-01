using System;
using UnityEngine;

namespace Breakpoint.Game
{
    [Serializable]
    public sealed class Consideration
    {
        [SerializeField] InputType input;
        [SerializeField] AnimationCurve curve = AnimationCurve.Linear(0f, 0f, 1f, 1f);

        public InputType Input => input;
        public AnimationCurve Curve => curve;

        public Consideration() { }

        public Consideration(InputType input, AnimationCurve curve)
        {
            this.input = input;
            this.curve = curve;
        }

        public float Score(BotContext c)
        {
            if (curve == null) return 0f;
            return Mathf.Clamp01(curve.Evaluate(Inputs.Read(input, c)));
        }
    }
}
