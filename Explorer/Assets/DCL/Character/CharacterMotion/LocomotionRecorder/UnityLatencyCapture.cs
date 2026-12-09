using System;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using DCL.Utility;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;

namespace DCL.CharacterMotion.LocomotionRecorder
{
    // Test-build-only observer. All event timing uses the same Windows QPC as the SendInput driver.
    internal static class UnityLatencyCapture
    {
        [DllImport("kernel32.dll")]
        private static extern bool QueryPerformanceCounter(out long ticks);

        [DllImport("kernel32.dll")]
        private static extern bool QueryPerformanceFrequency(out long frequency);

        private const int Capacity = 1 << 17;
        private static string outputPath;
        private static Sample[] samples;
        private static int written;
        private static int dropped;
        private static long frequency;
        private static int fps;
        private static int fixedTick;
        private static Transform player;
        private static bool down;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Start()
        {
            outputPath = Environment.GetEnvironmentVariable("DCL_LATENCY_UNITY_OUT");
            if (string.IsNullOrEmpty(outputPath) || Application.platform != RuntimePlatform.WindowsPlayer) return;
            if (!QueryPerformanceFrequency(out frequency)) throw new InvalidOperationException("QPC unavailable");
            int.TryParse(Environment.GetEnvironmentVariable("DCL_LATENCY_FPS"), out fps);
            samples = new Sample[Capacity];
            InputSystem.onEvent += Observe;
            ExitUtils.RegisterCleanUpCandidate(new OnQuittingCleanUpCandidate(nameof(UnityLatencyCapture), Save));
        }

        internal static void Frame(Transform transform)
        {
            if (samples == null) return;
            player = transform;
            if (fps > 0)
            {
                QualitySettings.vSyncCount = 0;
                Application.targetFrameRate = fps;
            }
            Capture(Stage.Pose, transform.position);
        }

        internal static void Input(Vector2 axes)
        {
            if (samples != null && player != null)
                Capture(Stage.Consumed, new Vector3(axes.x, 0, axes.y));
        }

        internal static void Physics(int tick)
        {
            if (samples == null || player == null) return;
            fixedTick = tick;
            Capture(Stage.Fixed, Vector3.zero);
        }

        internal static void Applied(Transform transform)
        {
            if (samples != null && transform == player)
                Capture(Stage.Applied, transform.position);
        }

        private static void Observe(InputEventPtr input, InputDevice device)
        {
            if (!input.IsA<StateEvent>() && !input.IsA<DeltaStateEvent>()) return;
            if (device is not Keyboard keyboard || !keyboard.wKey.ReadValueFromEvent(input, out float value)) return;
            bool pressed = value > 0.5f;
            if (pressed == down) return;
            down = pressed;
            Capture(pressed ? Stage.Down : Stage.Up, Vector3.zero, input.time);
        }

        private static void Capture(Stage stage, Vector3 value, double inputTime = 0)
        {
            if (written == Capacity)
            {
                dropped++;
                return;
            }
            QueryPerformanceCounter(out long qpc);
            samples[written++] = new Sample(qpc, UnityEngine.Time.frameCount, fixedTick, stage, value, inputTime);
        }

        private static void Save()
        {
            if (samples == null) return;
            InputSystem.onEvent -= Observe;
            string directory = Path.GetDirectoryName(Path.GetFullPath(outputPath));
            Directory.CreateDirectory(directory);
            using var writer = new StreamWriter(outputPath);
            writer.WriteLine(FormattableString.Invariant($"{{\"type\":\"header\",\"clock\":\"win_qpc\",\"hz\":{frequency},\"fps_target\":{fps}}}"));
            for (int i = 0; i < written; i++)
            {
                var s = samples[i];
                writer.WriteLine(FormattableString.Invariant($"{{\"qpc\":{s.Qpc},\"frame\":{s.Frame},\"physics_tick\":{s.Tick},\"stage\":\"{s.Stage}\",\"x\":{s.Value.x:R},\"y\":{s.Value.y:R},\"z\":{s.Value.z:R},\"input_time_s\":{s.InputTime:R}}}"));
            }
            writer.WriteLine(string.Format(CultureInfo.InvariantCulture, "{{\"type\":\"footer\",\"written\":{0},\"dropped\":{1}}}", written, dropped));
            samples = null;
        }

        private enum Stage { Down, Up, Consumed, Fixed, Applied, Pose }

        private readonly struct Sample
        {
            internal readonly long Qpc;
            internal readonly int Frame;
            internal readonly int Tick;
            internal readonly Stage Stage;
            internal readonly Vector3 Value;
            internal readonly double InputTime;

            internal Sample(long qpc, int frame, int tick, Stage stage, Vector3 value, double inputTime)
            {
                Qpc = qpc;
                Frame = frame;
                Tick = tick;
                Stage = stage;
                Value = value;
                InputTime = inputTime;
            }
        }
    }
}
