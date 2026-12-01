using UnityEngine;

namespace Breakpoint.Game
{
    public static class Inputs
    {
        public static float Read(InputType input, BotContext c)
        {
            switch (input)
            {
                case InputType.Health:
                    return c.MaxHealth > 0f ? Mathf.Clamp01(c.Health / c.MaxHealth) : 0f;
                case InputType.TargetDistance:
                    return c.Range > 0f ? Mathf.Clamp01(c.TargetDistance / c.Range) : 0f;
                case InputType.TimeSinceSeen:
                    return c.Settings.memoryDuration > 0f ? Mathf.Clamp01(c.TimeSinceSeen / c.Settings.memoryDuration) : 1f;
                default:
                    return 0f;
            }
        }
    }
}
