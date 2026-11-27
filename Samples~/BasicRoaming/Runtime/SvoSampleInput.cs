#if SPLAT_COLLISION_INPUT_SYSTEM && ENABLE_INPUT_SYSTEM
using UnityEngine;

namespace SplatCollision.Samples
{
    public static class SvoSampleInput
    {
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void Attach()
        {
            foreach (var sample in Object.FindObjectsByType<SvoBasicRoaming>(FindObjectsSortMode.None))
            {
                if (sample.Character == null)
                    continue;
                sample.Character.gameObject.AddComponent<SvoPlayerInput>().Configure(sample.Character, sample.ClickToMove, sample.ViewCamera);
            }
        }
    }
}
#endif
