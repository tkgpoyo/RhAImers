using System.Threading;
using Cysharp.Threading.Tasks;
using UnityEngine;

namespace RhAImers.Core
{
    public static class BattlePauseClock
    {
        private static float _pausedAt;
        private static float _pausedDuration;
        private static float _resumeTimeScale = 1f;

        public static bool IsPaused { get; private set; }
        public static float DeltaTime => IsPaused ? 0f : UnityEngine.Time.unscaledDeltaTime;
        public static float Time => UnityEngine.Time.unscaledTime - _pausedDuration
            - (IsPaused ? UnityEngine.Time.unscaledTime - _pausedAt : 0f);
        public static float RequestedTimeScale => IsPaused ? _resumeTimeScale : UnityEngine.Time.timeScale;

        public static void Pause()
        {
            if (IsPaused) return;
            _resumeTimeScale = UnityEngine.Time.timeScale;
            _pausedAt = UnityEngine.Time.unscaledTime;
            IsPaused = true;
            UnityEngine.Time.timeScale = 0f;
        }

        public static void Resume()
        {
            if (!IsPaused) return;
            _pausedDuration += UnityEngine.Time.unscaledTime - _pausedAt;
            IsPaused = false;
            UnityEngine.Time.timeScale = _resumeTimeScale;
        }

        // Verse presentation also owns timeScale; retain its requested value during a menu pause.
        public static void SetTimeScale(float value)
        {
            if (IsPaused) _resumeTimeScale = value;
            else UnityEngine.Time.timeScale = value;
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        public static void Reset()
        {
            Resume();
            _pausedAt = 0f;
            _pausedDuration = 0f;
        }

        public static async UniTask WaitAsync(CancellationToken ct = default)
        {
            ct.ThrowIfCancellationRequested();
            while (IsPaused) await UniTask.Yield(PlayerLoopTiming.Update, ct);
            ct.ThrowIfCancellationRequested();
        }

        public static async UniTask DelayAsync(float seconds, CancellationToken ct = default)
        {
            await WaitAsync(ct);
            float elapsed = 0f;
            while (elapsed < seconds)
            {
                await UniTask.Yield(PlayerLoopTiming.Update, ct);
                await WaitAsync(ct);
                elapsed += DeltaTime;
            }
        }
    }
}
