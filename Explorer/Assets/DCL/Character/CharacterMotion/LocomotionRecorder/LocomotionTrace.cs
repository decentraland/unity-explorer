using DCL.CharacterMotion.Components;
using Newtonsoft.Json;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using UnityEngine;

namespace DCL.CharacterMotion.LocomotionRecorder
{
    /// <summary>One rendered frame, captured after the character moved and rotated and the camera updated.</summary>
    public struct LocomotionFrameSample
    {
        public float T;
        public float Dt;

        /// <summary>The <see cref="MovementInputComponent" /> this frame's input systems produced: Axes.y (W/S) and Axes.x (D/A).</summary>
        public float Fwd;
        public float Right;
        public MovementKind Kind;

        /// <summary>The jump key as <c>JumpInputComponent.IsPressed</c> holds it this frame.</summary>
        public bool Jump;

        /// <summary>Scene coordinates.</summary>
        public Vector3 Pos;

        /// <summary>The character's movement velocity (<c>CharacterRigidTransform.MoveVelocity.Velocity</c>).</summary>
        public Vector3 Vel;

        public Vector3 ExternalVel;
        public float GravityVelY;
        public bool Grounded;
        public float YawAvatar;
        public float YawCamera;

        /// <summary>The camera after this frame's brain update (<c>extra.cam</c>) and the mouse motion its axes received (<c>in.look</c>).</summary>
        public LocomotionCameraFrame Cam;

        public int PhysicsTick;

        /// <summary>A jump (ground or air) started on a fixed tick since the previous frame.</summary>
        public bool JumpTriggered;

        /// <summary><c>JumpState.JumpCount</c>: jumps since the character last stood on the ground.</summary>
        public int JumpCount;

        public GlideStateValue Glide;

        /// <summary>The own avatar's Animator after this frame's animation update; read only on runs with animations on.</summary>
        public LocomotionAnimationSample Anim;

        /// <summary>The scenario's input at <see cref="T" />, kept to count frames whose consumed input disagrees with it.</summary>
        public LocomotionInputStep Expected;

        public bool MatchesExpectedInput =>
            Sign(Fwd) == Expected.Fwd && Sign(Right) == Expected.Right
                                      && Kind == (!Expected.IsMoving ? MovementKind.Idle
                                             : Expected.Sprint ? MovementKind.Run
                                             : Expected.Walk ? MovementKind.Walk
                                             : MovementKind.Jog)
                                      && Jump == Expected.Jump;

        private static int Sign(float axis) =>
            axis > 0.5f ? 1 : axis < -0.5f ? -1 : 0;
    }

    /// <summary>What the trace header states about a run beyond the scenario itself.</summary>
    public readonly struct LocomotionRunInfo
    {
        public readonly int Repeat;
        public readonly bool AnimationsEnabled;
        public readonly string Position;
        public readonly string StartedUtc;
        public readonly LocomotionInputSeam InputSeam;
        public readonly bool FixedDeltaTime;
        public readonly float PhysicsDeltaTime;
        public readonly string CameraMode;
        public readonly Vector2Int SceneBaseParcel;
        public readonly Vector3 Spawn;
        public readonly float SpawnYaw;

        /// <summary>The double jump and gliding features (<c>FeatureId.DoubleJump</c>, <c>FeatureId.Gliding</c>): what a jump press does in the air.</summary>
        public readonly bool DoubleJump;
        public readonly bool Gliding;

        /// <summary>The mouse sensitivity the camera ran with (<c>extra.cam_sensitivity</c>).</summary>
        public readonly LocomotionCameraSensitivity CameraSensitivity;

        public LocomotionRunInfo(int repeat, bool animationsEnabled, string position, string startedUtc, LocomotionInputSeam inputSeam, bool fixedDeltaTime,
            float physicsDeltaTime, string cameraMode, Vector2Int sceneBaseParcel, Vector3 spawn, float spawnYaw, bool doubleJump, bool gliding,
            LocomotionCameraSensitivity cameraSensitivity = default)
        {
            Repeat = repeat;
            AnimationsEnabled = animationsEnabled;
            Position = position;
            StartedUtc = startedUtc;
            InputSeam = inputSeam;
            FixedDeltaTime = fixedDeltaTime;
            PhysicsDeltaTime = physicsDeltaTime;
            CameraMode = cameraMode;
            SceneBaseParcel = sceneBaseParcel;
            Spawn = spawn;
            SpawnYaw = spawnYaw;
            DoubleJump = doubleJump;
            Gliding = gliding;
            CameraSensitivity = cameraSensitivity;
        }
    }

    /// <summary>One Cinemachine input axis after the brain update: <c>AxisState.Value</c> and its current speed.</summary>
    public struct LocomotionAxisSample
    {
        public float Value;

        /// <summary>
        ///     <c>AxisState</c>'s private <c>m_CurrentSpeed</c> (read by reflection; null when it cannot be read). The
        ///     player camera's axes run in input-value-gain mode, where it is the value's change per frame.
        /// </summary>
        public float? Speed;

        /// <summary><c>m_InputAxisValue</c>: the mouse delta the axis received this frame.</summary>
        public float Input;
    }

    /// <summary>The player camera in one frame, read after the brain update (<c>extra.cam</c>).</summary>
    public struct LocomotionCameraFrame
    {
        /// <summary>The rendered camera's yaw (trace convention) and pitch, degrees above the horizon (looking up positive).</summary>
        public float Yaw;
        public float Pitch;

        /// <summary>Vertical field of view, degrees: the lens the brain applied this frame.</summary>
        public float Fov;

        /// <summary>The rendered camera's position, scene coordinates.</summary>
        public Vector3 Pos;

        /// <summary>
        ///     Orbit levels: the rig spline's distance from the follow target at the Y axis position (no collision, no
        ///     shoulder offset) and the rendered camera's distance from it; first person: 0 and the rendered camera's
        ///     distance from the follow target. Null for a camera that does not follow the player.
        /// </summary>
        public float? DistDesired;
        public float? DistActual;

        /// <summary><c>"first"</c>, <c>"third"</c> or <c>"drone"</c>: the player's level, also under a scene camera; null for the free and in-world cameras.</summary>
        public string? Level;

        /// <summary>The brain's active blend weight (0 = the outgoing camera, 1 = the incoming one); null when not blending.</summary>
        public float? Blending;

        /// <summary>The scene's virtual camera in control (the Cinemachine camera's name); null when the player's camera is.</summary>
        public string? Override;

        /// <summary>The axes that take the mouse at this level: the POV's horizontal and vertical axes, or the orbit's X and Y.</summary>
        public bool HasAxes;
        public LocomotionAxisSample AxisX;
        public LocomotionAxisSample AxisY;
    }

    /// <summary>
    ///     The mouse sensitivity the camera ran with: the debug panel's Camera sensitivity slider (0..100, stored in the
    ///     player prefs), the settings' horizontal and vertical mouse sensitivity sliders (null when never stored) and
    ///     the max speed <c>ApplyCinemachineSettingsSystem</c> derived from them for each level's axes.
    /// </summary>
    public struct LocomotionCameraSensitivity
    {
        public bool Present;
        public float Slider;
        public float? Horizontal;
        public float? Vertical;
        public Vector2 FirstMaxSpeed;
        public Vector2 ThirdMaxSpeed;
        public Vector2 DroneMaxSpeed;
    }

    /// <summary>Writes a run as trace format v1 JSON Lines: header, one line per frame, footer.</summary>
    public static class LocomotionTraceWriter
    {
        public const string CLIENT = "unity";

        /// <summary>A frame counts as dropped when it took longer than this many target frame intervals.</summary>
        private const float DROPPED_FRAME_FACTOR = 1.5f;

        public static string FileName(LocomotionScenario scenario, int repeat) =>
            $"{scenario.Id}__fps{scenario.Fps}__r{repeat}.jsonl";

        /// <returns>The written file: its path and the footer's counts.</returns>
        public static LocomotionTraceSummary Write(string outputDirectory, LocomotionScenario scenario, in LocomotionRunInfo run, IReadOnlyList<LocomotionFrameSample> frames)
        {
            string directory = Path.Combine(outputDirectory, CLIENT);
            Directory.CreateDirectory(directory);
            string path = Path.Combine(directory, FileName(scenario, run.Repeat));

            var sb = new StringBuilder(256 * (frames.Count + 2));
            AppendHeader(sb, scenario, in run);

            var inputMismatchFrames = 0;
            var dropped = 0;
            float droppedThreshold = DROPPED_FRAME_FACTOR / scenario.Fps;

            for (var i = 0; i < frames.Count; i++)
            {
                LocomotionFrameSample frame = frames[i];

                if (!frame.MatchesExpectedInput)
                    inputMismatchFrames++;

                if (i > 0 && frame.Dt > droppedThreshold)
                    dropped++;

                AppendFrame(sb, i, in frame, run.AnimationsEnabled);
            }

            sb.Append("{\"type\":\"footer\",\"frames\":").Append(frames.Count)
              .Append(",\"dropped\":").Append(dropped)
              .Append(",\"extra\":{\"input_mismatch_frames\":").Append(inputMismatchFrames)
              .Append("}}\n");

            File.WriteAllText(path, sb.ToString(), new UTF8Encoding(false));
            return new LocomotionTraceSummary(path, scenario.Id, run.Repeat, frames.Count, dropped, inputMismatchFrames);
        }

        private static void AppendHeader(StringBuilder sb, LocomotionScenario scenario, in LocomotionRunInfo run)
        {
            sb.Append("{\"type\":\"header\",\"format\":").Append(LocomotionScenario.FORMAT)
              .Append(",\"client\":\"").Append(CLIENT).Append('"')
              .Append(",\"client_version\":").Append(JsonConvert.ToString($"{Application.version} ({(Application.isEditor ? "editor" : "player")}, Unity {Application.unityVersion})"))
              .Append(",\"scenario\":").Append(JsonConvert.ToString(scenario.Id))
              .Append(",\"seed\":").Append(scenario.Seed)
              .Append(",\"fps_target\":").Append(scenario.Fps)
              .Append(",\"animations\":").Append(run.AnimationsEnabled ? "true" : "false")
              .Append(",\"position\":").Append(JsonConvert.ToString(run.Position))
              .Append(",\"started_utc\":").Append(JsonConvert.ToString(run.StartedUtc))
              .Append(",\"extra\":{\"repeat\":").Append(run.Repeat)
              .Append(",\"camera_yaw\":").AppendFloat(scenario.CameraYaw)
              .Append(",\"settle\":").AppendFloat(scenario.Settle)
              .Append(",\"duration\":").AppendFloat(scenario.Duration)
              .Append(",\"input_seam\":\"").Append(run.InputSeam == LocomotionInputSeam.Keyboard ? "keyboard" : "component").Append('"')
              .Append(",\"dt_mode\":\"").Append(run.FixedDeltaTime ? "fixed" : "real").Append('"')
              .Append(",\"physics_dt\":").AppendFloat(run.PhysicsDeltaTime)
              .Append(",\"camera_mode\":\"").Append(run.CameraMode).Append('"')
              .Append(",\"scene_base_parcel\":[").Append(run.SceneBaseParcel.x).Append(',').Append(run.SceneBaseParcel.y).Append(']')
              .Append(",\"spawn\":").AppendVector(run.Spawn)
              .Append(",\"spawn_yaw\":").AppendFloat(run.SpawnYaw)
              .Append(",\"double_jump\":").Append(run.DoubleJump ? "true" : "false")
              .Append(",\"gliding\":").Append(run.Gliding ? "true" : "false");

            // as the Bevy recorder: only a run whose camera turns states how; a look track turns it with the mouse
            if (scenario.HasLookTrack)
                sb.Append(",\"camera_control\":\"look\"");
            else if (scenario.HasCameraTrack)
                sb.Append(",\"camera_control\":\"track\"");

            AppendSensitivity(sb, in run.CameraSensitivity);
            sb.Append(",\"cam_smoothing\":null");

            // tells a recorded animation from the offline replay of the controller, which writes the same frame keys
            // anim_weights: the clip weights are the Animator's own, already scaled by the transition share
            if (run.AnimationsEnabled)
                sb.Append(",\"anim_source\":\"capture: Animator base layer after the frame's animation update\",\"anim_weights\":\"animator\"");

            sb.Append("}}\n");
        }

        /// <param name="animations">The run has animations on: the frame adds the Animator's state (<see cref="AppendAnimation" />).</param>
        private static void AppendFrame(StringBuilder sb, int index, in LocomotionFrameSample frame, bool animations)
        {
            sb.Append("{\"type\":\"frame\",\"i\":").Append(index)
              .Append(",\"t\":").AppendFloat(frame.T)
              .Append(",\"dt\":").AppendFloat(frame.Dt)
              .Append(",\"in\":{\"fwd\":").AppendFloat(frame.Fwd)
              .Append(",\"right\":").AppendFloat(frame.Right)
              .Append(",\"walk\":").Append(frame.Kind == MovementKind.Walk ? "true" : "false")
              .Append(",\"sprint\":").Append(frame.Kind == MovementKind.Run ? "true" : "false")
              .Append(",\"jump\":").Append(frame.Jump ? "true" : "false")
              .Append(",\"look\":");

            if (frame.Cam.HasAxes)
                sb.Append('[').AppendFloat(frame.Cam.AxisX.Input).Append(',').AppendFloat(frame.Cam.AxisY.Input).Append(']');
            else
                sb.Append("null");

            sb.Append("},\"pos\":").AppendVector(frame.Pos)
              .Append(",\"vel\":").AppendVector(frame.Vel)
              .Append(",\"grounded\":").Append(frame.Grounded ? "true" : "false")
              .Append(",\"yaw_avatar\":").AppendFloat(frame.YawAvatar)
              .Append(",\"yaw_camera\":").AppendFloat(frame.YawCamera)
              .Append(",\"extra\":{\"kind\":\"").Append(KindName(frame.Kind)).Append('"')
              .Append(",\"physics_tick\":").Append(frame.PhysicsTick)
              .Append(",\"vel_external\":").AppendVector(frame.ExternalVel)
              .Append(",\"vel_gravity_y\":").AppendFloat(frame.GravityVelY)
              .Append(",\"jump_triggered\":").Append(frame.JumpTriggered ? "true" : "false")
              .Append(",\"jump_count\":").Append(frame.JumpCount)
              .Append(",\"glide\":\"").Append(GlideName(frame.Glide)).Append('"');

            AppendCamera(sb, in frame.Cam);

            if (animations)
                AppendAnimation(sb, in frame.Anim);

            sb.Append("}}\n");
        }

        /// <summary>
        ///     <c>cam</c> {yaw, pitch, fov, pos, dist {desired, actual}, level, blending, override, axis {x, y}}: angles in
        ///     degrees, <c>axis</c> {value, speed} per axis (null when the level has no mouse axes).
        /// </summary>
        private static void AppendCamera(StringBuilder sb, in LocomotionCameraFrame cam)
        {
            sb.Append(",\"cam\":{\"yaw\":").AppendFloat(cam.Yaw)
              .Append(",\"pitch\":").AppendFloat(cam.Pitch)
              .Append(",\"fov\":").AppendFloat(cam.Fov)
              .Append(",\"pos\":").AppendVector(cam.Pos)
              .Append(",\"dist\":{\"desired\":").AppendNullable(cam.DistDesired)
              .Append(",\"actual\":").AppendNullable(cam.DistActual)
              .Append("},\"level\":").Append(cam.Level != null ? JsonConvert.ToString(cam.Level) : "null")
              .Append(",\"blending\":").AppendNullable(cam.Blending)
              .Append(",\"override\":").Append(cam.Override != null ? JsonConvert.ToString(cam.Override) : "null")
              .Append(",\"axis\":");

            if (cam.HasAxes)
            {
                sb.Append("{\"x\":{\"value\":").AppendFloat(cam.AxisX.Value).Append(",\"speed\":").AppendNullable(cam.AxisX.Speed)
                  .Append("},\"y\":{\"value\":").AppendFloat(cam.AxisY.Value).Append(",\"speed\":").AppendNullable(cam.AxisY.Speed)
                  .Append("}}");
            }
            else
                sb.Append("null");

            sb.Append('}');
        }

        /// <summary><c>cam_sensitivity</c> {slider, horizontal, vertical, max_speed {first, third, drone: [x, y]}}; null when it was not read.</summary>
        private static void AppendSensitivity(StringBuilder sb, in LocomotionCameraSensitivity sensitivity)
        {
            sb.Append(",\"cam_sensitivity\":");

            if (!sensitivity.Present)
            {
                sb.Append("null");
                return;
            }

            sb.Append("{\"slider\":").AppendFloat(sensitivity.Slider)
              .Append(",\"horizontal\":").AppendNullable(sensitivity.Horizontal)
              .Append(",\"vertical\":").AppendNullable(sensitivity.Vertical)
              .Append(",\"max_speed\":{\"first\":").AppendVector2(sensitivity.FirstMaxSpeed)
              .Append(",\"third\":").AppendVector2(sensitivity.ThirdMaxSpeed)
              .Append(",\"drone\":").AppendVector2(sensitivity.DroneMaxSpeed)
              .Append("}}");
        }

        /// <summary>
        ///     <c>anim</c> [{clip, w, t, speed}] (w and t to 4 decimals, speed to 3), <c>anim_params</c>, <c>anim_state</c>
        ///     {state, next, progress, nt, next_nt, cur_w, next_w, and cur_empty: true when the current state reported no clip
        ///     weight} and <c>anim_layers</c> {point, rotation}; <c>"anim":null</c>
        ///     alone when the Animator did not run this frame.
        /// </summary>
        private static void AppendAnimation(StringBuilder sb, in LocomotionAnimationSample anim)
        {
            if (!anim.Present)
            {
                sb.Append(",\"anim\":null");
                return;
            }

            sb.Append(",\"anim\":[");

            for (var i = 0; i < anim.Clips.Length; i++)
            {
                LocomotionAnimClip clip = anim.Clips[i];

                if (i > 0)
                    sb.Append(',');

                sb.Append("{\"clip\":").Append(JsonConvert.ToString(clip.Clip))
                  .Append(",\"w\":").AppendRounded(clip.W, "0.0###")
                  .Append(",\"t\":").AppendRounded(clip.T, "0.0###")
                  .Append(",\"speed\":").AppendRounded(clip.Speed, "0.0##")
                  .Append('}');
            }

            sb.Append("],\"anim_params\":{\"MovementBlend\":").AppendRounded(anim.MovementBlend, "0.0###")
              .Append(",\"SlideBlend\":").AppendRounded(anim.SlideBlend, "0.0###")
              .Append(",\"JumpCount\":").Append(anim.JumpCount)
              .Append(",\"IsGrounded\":").Append(anim.IsGrounded ? "true" : "false")
              .Append(",\"IsFalling\":").Append(anim.IsFalling ? "true" : "false")
              .Append(",\"IsLongFall\":").Append(anim.IsLongFall ? "true" : "false")
              .Append(",\"IsStunned\":").Append(anim.IsStunned ? "true" : "false")
              .Append(",\"GlideBlend\":").AppendRounded(anim.GlideBlend, "0.0###")
              .Append("},\"anim_state\":{\"state\":").Append(JsonConvert.ToString(LocomotionAnimationSample.StateName(anim.State)))
              .Append(",\"next\":").Append(anim.Next != 0 ? JsonConvert.ToString(LocomotionAnimationSample.StateName(anim.Next)) : "null")
              .Append(",\"progress\":").AppendFloat(anim.Progress)
              .Append(",\"nt\":").AppendFloat(anim.StateTime)
              .Append(",\"next_nt\":").AppendFloat(anim.NextTime)
              .Append(",\"cur_w\":").AppendFloat(anim.CurrentClipWeight)
              .Append(",\"next_w\":").AppendFloat(anim.NextClipWeight);

            if (anim.CurrentClipsMissing)
                sb.Append(",\"cur_empty\":true");

            sb.Append("},\"anim_layers\":{\"point\":").AppendFloat(anim.PointLayerWeight)
              .Append(",\"rotation\":").AppendFloat(anim.RotationLayerWeight)
              .Append('}');
        }

        private static string KindName(MovementKind kind) =>
            kind switch
            {
                MovementKind.Walk => "walk",
                MovementKind.Jog => "jog",
                MovementKind.Run => "run",
                _ => "idle",
            };

        private static string GlideName(GlideStateValue glide) =>
            glide switch
            {
                GlideStateValue.OpeningProp => "opening",
                GlideStateValue.Gliding => "gliding",
                GlideStateValue.ClosingProp => "closing",
                _ => "closed",
            };

        private static StringBuilder AppendVector(this StringBuilder sb, Vector3 v) =>
            sb.Append('[').AppendFloat(v.x).Append(',').AppendFloat(v.y).Append(',').AppendFloat(v.z).Append(']');

        private static StringBuilder AppendVector2(this StringBuilder sb, Vector2 v) =>
            sb.Append('[').AppendFloat(v.x).Append(',').AppendFloat(v.y).Append(']');

        private static StringBuilder AppendNullable(this StringBuilder sb, float? value) =>
            value is { } v ? sb.AppendFloat(v) : sb.Append("null");

        private static StringBuilder AppendFloat(this StringBuilder sb, float value) =>
            float.IsNaN(value) || float.IsInfinity(value)
                ? sb.Append("null")
                : sb.Append(value.ToString("0.0######", CultureInfo.InvariantCulture));

        private static StringBuilder AppendRounded(this StringBuilder sb, float value, string format) =>
            float.IsNaN(value) || float.IsInfinity(value)
                ? sb.Append("null")
                : sb.Append(value.ToString(format, CultureInfo.InvariantCulture));
    }
}
