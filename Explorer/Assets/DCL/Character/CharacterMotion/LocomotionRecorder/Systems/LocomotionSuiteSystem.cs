using Arch.Core;
using Arch.SystemGroups;
using Arch.SystemGroups.DefaultSystemGroups;
using Cinemachine;
using DCL.AvatarRendering.AvatarShape.UnityInterface;
using DCL.Character.CharacterCamera.Components;
using DCL.Character.CharacterMotion.Components;
using DCL.Character.Components;
using DCL.CharacterCamera;
using DCL.CharacterCamera.Components;
using DCL.CharacterMotion.Components;
using DCL.CharacterMotion.Systems;
using DCL.Diagnostics;
using DCL.FeatureFlags;
using DCL.Input.Component;
using DCL.Prefs;
using DCL.RealmNavigation;
using DCL.Utility;
using ECS;
using ECS.Abstract;
using ECS.SceneLifeCycle;
using SceneRunner.Scene;
using System;
using System.Collections.Generic;
using System.Reflection;
using System.Threading;
using UnityEngine;
using Utility;
using Utility.Arch;

namespace DCL.CharacterMotion.LocomotionRecorder
{
    /// <summary>
    ///     Plays the locomotion suite: spawns the player, settles, runs each scenario and records every rendered frame.
    ///     <para>
    ///         Runs after the character moved (<see cref="ChangeCharacterPositionGroup" />), the camera updated
    ///         (<see cref="CameraGroup" />) and the character rotated (<see cref="RotateCharacterSystem" />), so a sample holds
    ///         this frame's final pose. Velocity comes from the fixed ticks that ran this frame, which consumed the
    ///         previous frame's input; the recorded input is the one this frame's input systems produced.
    ///     </para>
    ///     <para>
    ///         The group runs at the end of PreLateUpdate, after the Animator's update (DirectorUpdateAnimationBegin/End),
    ///         so with animations on a sample holds the Animator state this frame shows; its parameters were last set on
    ///         this frame's fixed ticks (<c>CharacterAnimationSystem</c>, PostPhysics).
    ///     </para>
    ///     <para>
    ///         The camera is read after the brain's manual update (<c>UpdateCinemachineBrainSystem</c>, in the camera
    ///         group): the rendered pose, the applied lens and the axes as this frame left them.
    ///     </para>
    /// </summary>
    [UpdateInGroup(typeof(PresentationSystemGroup))]
    [UpdateAfter(typeof(RotateCharacterSystem))]
    [LogCategory(ReportCategory.MCP)]
    public partial class LocomotionSuiteSystem : BaseUnityLoopSystem
    {
        private readonly LocomotionSuiteSession session;
        private readonly Entity playerEntity;
        private readonly ILoadingStatus loadingStatus;
        private readonly IScenesCache scenesCache;
        private readonly IRealmData realmData;

        private SingleInstanceEntity camera;
        private SingleInstanceEntity physicsTick;

        /// <summary><c>JumpTrigger.TickWhenJumpWasConsumed</c> at the previous recorded frame: it changes on every tick that starts a jump.</summary>
        private int jumpConsumedTick;

        private readonly List<AnimatorClipInfo> clipInfos = new (8);
        private readonly List<LocomotionAnimClip> animClips = new (8);

        /// <summary><c>AxisState.m_CurrentSpeed</c> is private in Cinemachine 2; null if a Cinemachine version renames it.</summary>
        private static readonly FieldInfo? AXIS_CURRENT_SPEED = typeof(AxisState).GetField("m_CurrentSpeed", BindingFlags.Instance | BindingFlags.NonPublic);

        internal LocomotionSuiteSystem(World world, LocomotionSuiteSession session, Entity playerEntity, ILoadingStatus loadingStatus, IScenesCache scenesCache,
            IRealmData realmData) : base(world)
        {
            this.session = session;
            this.playerEntity = playerEntity;
            this.loadingStatus = loadingStatus;
            this.scenesCache = scenesCache;
            this.realmData = realmData;
        }

        public override void Initialize()
        {
            camera = World.CacheCamera();
            physicsTick = World.CachePhysicsTick();
        }

        protected override void Update(float t)
        {
            switch (session.Phase)
            {
                case LocomotionSuitePhase.WaitingForWorld:
                    WaitForWorld();
                    break;
                case LocomotionSuitePhase.Spawning:
                    session.LockFrameRate(session.Scenario.Fps);
                    FinishSpawn();
                    break;
                case LocomotionSuitePhase.Settling:
                    session.LockFrameRate(session.Scenario.Fps);
                    Settle();
                    break;
                case LocomotionSuitePhase.Armed:
                case LocomotionSuitePhase.Running:
                    session.LockFrameRate(session.Scenario.Fps);

                    // The input seam starts the run in the frame's input phase; this covers a frame in which it did not run.
                    session.TryStartRun();

                    if (session.Phase == LocomotionSuitePhase.Running)
                        Record();

                    break;
            }
        }

        private void WaitForWorld()
        {
            if (loadingStatus.CurrentStage.Value != LoadingStatus.LoadingStage.Completed
                || World.Has<PlayerTeleportIntent>(playerEntity)
                || World.Has<PlayerTeleportIntent.JustTeleported>(playerEntity)
                || !World.Get<CharacterRigidTransform>(playerEntity).IsGrounded)
            {
                session.PhaseStartTime = -1;
                return;
            }

            if (session.PhaseStartTime < 0)
                session.PhaseStartTime = UnityEngine.Time.timeAsDouble;

            if (UnityEngine.Time.timeAsDouble - session.PhaseStartTime < LocomotionSuiteSession.WORLD_READY_DELAY)
                return;

            CaptureOrigin();
            BeginRun();
        }

        /// <summary>Fixes the scene coordinates and the spawn point for the whole suite.</summary>
        private void CaptureOrigin()
        {
            Vector3 playerPosition = World.Get<CharacterTransform>(playerEntity).Position;
            ISceneFacade? scene = scenesCache.CurrentScene.Value;

            session.SceneOrigin = scene?.SceneData.Geometry.BaseParcelPosition ?? Vector3.zero;
            session.SceneBaseParcel = scene?.SceneData.SceneShortInfo.BaseParcel ?? Vector2Int.zero;
            session.Spawn = session.Options.Spawn ?? playerPosition - session.SceneOrigin;
            session.SpawnYaw = session.Options.SpawnYaw;

            Vector2Int parcel = playerPosition.ToParcel();

            session.PositionDescription = scene != null
                ? $"{realmData.RealmName}: scene '{scene.SceneData.SceneShortInfo.Name}' base {session.SceneBaseParcel.x},{session.SceneBaseParcel.y}, parcel {parcel.x},{parcel.y}"
                : $"{realmData.RealmName}: no scene, parcel {parcel.x},{parcel.y}";
        }

        private void BeginRun()
        {
            LocomotionScenario scenario = session.Scenario;
            session.LockFrameRate(scenario.Fps);

            Vector3 spawn = session.SceneOrigin + session.Spawn;

            // The instant teleport scenes use (movePlayerTo): it resolves collisions and platform state like any teleport.
            World.AddOrSet(playerEntity, new PlayerTeleportIntent(null, spawn.ToParcel(), spawn, CancellationToken.None, isPositionSet: true));

            session.Phase = LocomotionSuitePhase.Spawning;
            session.SetStatus($"{scenario.Id} r{session.Repeat}: spawning");
        }

        private void FinishSpawn()
        {
            if (World.Has<PlayerTeleportIntent>(playerEntity) || World.Has<PlayerTeleportIntent.JustTeleported>(playerEntity))
                return;

            LocomotionScenario scenario = session.Scenario;
            float yaw = session.SpawnYaw ?? scenario.CameraYawAt(0f);
            Vector3 facing = Quaternion.Euler(0f, yaw, 0f) * Vector3.forward;

            // Every run starts from the same state: no residual velocity from the previous run (smooth damping never reaches exact zero).
            CharacterRigidTransform rigidTransform = World.Get<CharacterRigidTransform>(playerEntity);
            rigidTransform.MoveVelocity = default(CharacterRigidTransform.MovementVelocity);
            rigidTransform.ExternalVelocity = Vector3.zero;
            rigidTransform.ExternalImpulse = Vector3.zero;
            rigidTransform.LookDirection = facing;
            World.Get<CharacterTransform>(playerEntity).Transform.rotation = Quaternion.LookRotation(facing);

            session.PhaseStartTime = UnityEngine.Time.timeAsDouble;
            session.Phase = LocomotionSuitePhase.Settling;
            session.SetStatus($"{scenario.Id} r{session.Repeat}: settling");
        }

        private void Settle()
        {
            LocomotionScenario scenario = session.Scenario;
            double settled = UnityEngine.Time.timeAsDouble - session.PhaseStartTime;

            if (settled < scenario.Settle)
                return;

            if (!World.Get<CharacterRigidTransform>(playerEntity).IsGrounded && settled < scenario.Settle + LocomotionSuiteSession.MAX_EXTRA_SETTLE)
                return;

            if ((session.Options.InputSeam == LocomotionInputSeam.Keyboard || scenario.HasLookTrack) && LocomotionKeyboardInput.EditorWithholdsKeyboard())
            {
                if (!session.WaitingForFocus)
                {
                    ReportHub.LogWarning(GetReportData(), "Locomotion suite paused: the Game view is not focused, so the Editor withholds keyboard and mouse input from the game. Click into the Game view (or, without a look track, run with input component)");
                    session.WaitingForFocus = true;
                    session.SetStatus($"{scenario.Id} r{session.Repeat}: paused, focus the Game view");
                }

                return;
            }

            // A live mouse turns the camera only while the cursor is locked (UpdateCameraInputSystem); ask for the lock
            // as a scene's pointer lock does, and wait for it a little.
            if (scenario.HasLookTrack && !CursorLocked())
            {
                if (settled < scenario.Settle + LocomotionSuiteSession.MAX_EXTRA_SETTLE)
                {
                    World.AddOrSet(camera, new PointerLockIntention(true));
                    return;
                }

                ReportHub.LogWarning(GetReportData(), $"Locomotion run {scenario.Id} r{session.Repeat}: the cursor did not lock, so the look track will not turn the camera");
            }

            session.WaitingForFocus = false;
            session.ArmedFrame = UnityEngine.Time.frameCount;
            session.Phase = LocomotionSuitePhase.Armed;
            session.SetStatus($"{scenario.Id} r{session.Repeat}: recording");
        }

        private void Record()
        {
            LocomotionScenario scenario = session.Scenario;
            float runTime = session.RunTime();

            CharacterRigidTransform rigidTransform = World.Get<CharacterRigidTransform>(playerEntity);
            ref readonly MovementInputComponent input = ref World.Get<MovementInputComponent>(playerEntity);
            ref readonly JumpInputComponent jumpInput = ref World.Get<JumpInputComponent>(playerEntity);
            Transform characterTransform = World.Get<CharacterTransform>(playerEntity).Transform;

            // The avatar model is parented to the character; read it when present so the yaw is the one on screen.
            World.TryGet(playerEntity, out AvatarBase? avatarBase);
            Transform avatarTransform = avatarBase != null ? avatarBase.transform : characterTransform;

            // Frame 0's fixed ticks ran before its input, on the settle's idle input, so no jump can start there.
            int consumedTick = jumpInput.Trigger.TickWhenJumpWasConsumed;
            bool jumpTriggered = session.Frames.Count > 0 && consumedTick != jumpConsumedTick;
            jumpConsumedTick = consumedTick;

            session.Frames.Add(new LocomotionFrameSample
            {
                T = runTime,
                Dt = UnityEngine.Time.deltaTime,
                Fwd = input.Axes.y,
                Right = input.Axes.x,
                Kind = input.Kind,
                Jump = jumpInput.IsPressed,
                Pos = characterTransform.position - session.SceneOrigin,
                Vel = rigidTransform.MoveVelocity.Velocity,
                ExternalVel = rigidTransform.ExternalVelocity,
                GravityVelY = rigidTransform.GravityVelocity.y,
                Grounded = rigidTransform.IsGrounded,
                YawAvatar = Yaw(avatarTransform.forward),
                YawCamera = Yaw(camera.GetCameraComponent(World).Camera.transform.forward),
                Cam = ReadCamera(),
                PhysicsTick = physicsTick.GetPhysicsTickComponent(World).Tick,
                JumpTriggered = jumpTriggered,
                JumpCount = World.Get<JumpState>(playerEntity).JumpCount,
                Glide = World.Get<GlideState>(playerEntity).Value,
                Anim = session.AnimationsEnabled ? LocomotionAnimationSample.Read(avatarBase != null ? avatarBase.AvatarAnimator : null, clipInfos, animClips) : default(LocomotionAnimationSample),
                Expected = scenario.SampleAt(runTime),
            });

            if (runTime >= scenario.Duration - LocomotionScenario.TIME_TOLERANCE)
                FinishRun();
        }

        private void FinishRun()
        {
            LocomotionScenario scenario = session.Scenario;

            var run = new LocomotionRunInfo(
                session.Repeat,
                session.AnimationsEnabled,
                session.PositionDescription,
                session.RunStartedUtc,
                session.Options.InputSeam,
                session.Options.FixedDeltaTime,
                UnityEngine.Time.fixedDeltaTime,
                camera.GetCameraComponent(World).Mode.ToString(),
                session.SceneBaseParcel,
                session.Spawn,
                session.SpawnYaw ?? scenario.CameraYawAt(0f),
                FeaturesRegistry.Instance.IsEnabled(FeatureId.DoubleJump),
                FeaturesRegistry.Instance.IsEnabled(FeatureId.Gliding),
                ReadSensitivity());

            int lookNotReceived = CountLookNotReceived(scenario, session.Frames);

            if (lookNotReceived > 0)
                ReportHub.LogWarning(GetReportData(), $"Locomotion run {scenario.Id} r{session.Repeat}: on {lookNotReceived} frames the look track moved the mouse and the camera's axes received nothing (cursor unlocked, UI focus or a camera block)");

            try
            {
                LocomotionTraceSummary file = LocomotionTraceWriter.Write(session.Options.OutputDirectory, scenario, in run, session.Frames);
                session.AddWrittenFile(in file);

                if (file.InputMismatchFrames > 0)
                    ReportHub.LogWarning(GetReportData(), $"Locomotion trace {file.Path}: {file.InputMismatchFrames} of {file.Frames} frames consumed input other than the scenario's");
                else
                    ReportHub.Log(LogType.Log, GetReportData(), $"Locomotion trace written: {file.Path} ({file.Frames} frames)");
            }
            catch (Exception e)
            {
                session.AddError($"the trace was not written: {e.Message}");
                ReportHub.LogException(e, GetReportData());
            }

            session.Frames.Clear();

            if (session.AdvanceRun())
                BeginRun();
            else
                FinishSuite();
        }

        private void FinishSuite()
        {
            session.Complete();
            session.SetStatus($"done: {session.ScenarioCount} scenarios x {session.Options.Repeats} in {session.Options.OutputDirectory}");
            ReportHub.Log(LogType.Log, GetReportData(), $"Locomotion suite complete: {session.ScenarioCount} scenarios x {session.Options.Repeats} runs in {session.Options.OutputDirectory}");

            if (session.Options.QuitWhenDone)
                ExitUtils.Exit();
        }

        private bool CursorLocked() =>
            World.TryGet(camera, out CursorComponent cursor) && cursor.CursorState is CursorState.Locked or CursorState.Panning;

        /// <summary>The player camera after this frame's brain update; see <see cref="LocomotionCameraFrame" />.</summary>
        private LocomotionCameraFrame ReadCamera()
        {
            ref readonly CameraComponent cameraComponent = ref camera.GetCameraComponent(World);
            Transform cameraTransform = cameraComponent.Camera.transform;
            Vector3 forward = cameraTransform.forward;
            CameraMode mode = cameraComponent.Mode;

            var cam = new LocomotionCameraFrame
            {
                Yaw = Yaw(forward),
                Pitch = Mathf.Asin(Mathf.Clamp(forward.y, -1f, 1f)) * Mathf.Rad2Deg,
                Fov = cameraComponent.Camera.fieldOfView,
                Pos = cameraTransform.position - session.SceneOrigin,

                // under a scene camera the player's level is the one it left, which returns when the scene lets go
                Level = LevelName(mode == CameraMode.SdkCamera ? cameraComponent.PreviousMode : mode),
            };

            if (!World.TryGet(camera, out ICinemachinePreset? preset) || preset == null)
                return cam;

            CinemachineBrain brain = preset.Brain;
            cam.Fov = brain.CurrentCameraState.Lens.FieldOfView;
            cam.Blending = brain.ActiveBlend?.BlendWeight;
            cam.Override = mode == CameraMode.SdkCamera ? brain.ActiveVirtualCamera?.Name : null;

            switch (mode)
            {
                case CameraMode.FirstPerson:
                    ReadPov(ref cam, preset.FirstPersonCameraData.POV);
                    cam.DistDesired = 0f;
                    cam.DistActual = DistanceToFollow(preset.FirstPersonCameraData.Camera.Follow, cameraTransform);
                    break;
                case CameraMode.ThirdPerson:
                    ReadOrbit(ref cam, preset.ThirdPersonCameraData.Camera, cameraTransform);
                    break;
                case CameraMode.DroneView:
                    ReadOrbit(ref cam, preset.DroneViewCameraData.Camera, cameraTransform);
                    break;

                // the scene camera turns the player's orbit with the mouse (ApplyCinemachineCameraInputSystem)
                case CameraMode.SdkCamera:
                    CinemachineFreeLook thirdPerson = preset.ThirdPersonCameraData.Camera;
                    ReadAxes(ref cam, in thirdPerson.m_XAxis, in thirdPerson.m_YAxis);
                    break;
                case CameraMode.Free:
                    ReadPov(ref cam, preset.FreeCameraData.POV);
                    break;
            }

            return cam;
        }

        private static void ReadOrbit(ref LocomotionCameraFrame cam, CinemachineFreeLook orbit, Transform cameraTransform)
        {
            ReadAxes(ref cam, in orbit.m_XAxis, in orbit.m_YAxis);
            cam.DistDesired = orbit.GetLocalPositionForCameraFromInput(orbit.m_YAxis.Value).magnitude;
            cam.DistActual = DistanceToFollow(orbit.Follow, cameraTransform);
        }

        private static void ReadPov(ref LocomotionCameraFrame cam, CinemachinePOV? pov)
        {
            if (pov != null)
                ReadAxes(ref cam, in pov.m_HorizontalAxis, in pov.m_VerticalAxis);
        }

        private static void ReadAxes(ref LocomotionCameraFrame cam, in AxisState x, in AxisState y)
        {
            cam.HasAxes = true;
            cam.AxisX = Axis(in x);
            cam.AxisY = Axis(in y);
        }

        private static LocomotionAxisSample Axis(in AxisState axis) =>
            new ()
            {
                Value = axis.Value,
                Speed = AXIS_CURRENT_SPEED?.GetValue(axis) as float?,
                Input = axis.m_InputAxisValue,
            };

        private static float? DistanceToFollow(Transform? follow, Transform cameraTransform) =>
            follow != null ? Vector3.Distance(follow.position, cameraTransform.position) : null;

        private static string? LevelName(CameraMode mode) =>
            mode switch
            {
                CameraMode.FirstPerson => "first",
                CameraMode.ThirdPerson => "third",
                CameraMode.DroneView => "drone",
                _ => null,
            };

        /// <summary>The sensitivity sliders and the axis max speeds <c>ApplyCinemachineSettingsSystem</c> set from them this frame.</summary>
        private LocomotionCameraSensitivity ReadSensitivity()
        {
            if (!World.TryGet(camera, out ICinemachinePreset? preset) || preset == null)
                return default(LocomotionCameraSensitivity);

            CinemachinePOV? firstPerson = preset.FirstPersonCameraData.POV;
            CinemachineFreeLook thirdPerson = preset.ThirdPersonCameraData.Camera;
            CinemachineFreeLook drone = preset.DroneViewCameraData.Camera;

            return new LocomotionCameraSensitivity
            {
                Present = true,

                // the debug panel slider, with ApplyCinemachineSettingsSystem's default
                Slider = DCLPlayerPrefs.GetFloat(DCLPrefKeys.CAMERA_SENSITIVITY, 10),
                Horizontal = StoredFloat(DCLPrefKeys.SETTINGS_HORIZONTAL_MOUSE_SENSITIVITY),
                Vertical = StoredFloat(DCLPrefKeys.SETTINGS_VERTICAL_MOUSE_SENSITIVITY),
                FirstMaxSpeed = firstPerson != null ? new Vector2(firstPerson.m_HorizontalAxis.m_MaxSpeed, firstPerson.m_VerticalAxis.m_MaxSpeed) : Vector2.zero,
                ThirdMaxSpeed = new Vector2(thirdPerson.m_XAxis.m_MaxSpeed, thirdPerson.m_YAxis.m_MaxSpeed),
                DroneMaxSpeed = new Vector2(drone.m_XAxis.m_MaxSpeed, drone.m_YAxis.m_MaxSpeed),
            };
        }

        private static float? StoredFloat(string key) =>
            DCLPlayerPrefs.HasKey(key) ? DCLPlayerPrefs.GetFloat(key) : null;

        /// <summary>
        ///     Frames on which the look track moved the mouse (its motion since the previous frame is not zero) and the
        ///     camera's axes received no motion.
        /// </summary>
        internal static int CountLookNotReceived(LocomotionScenario scenario, IReadOnlyList<LocomotionFrameSample> frames)
        {
            if (!scenario.HasLookTrack)
                return 0;

            var count = 0;

            for (var i = 0; i < frames.Count; i++)
            {
                LocomotionFrameSample frame = frames[i];
                float previousT = i > 0 ? frames[i - 1].T : frame.T;

                if (scenario.LookDeltaBetween(previousT, frame.T) != Vector2.zero
                    && (!frame.Cam.HasAxes || (frame.Cam.AxisX.Input == 0f && frame.Cam.AxisY.Input == 0f)))
                    count++;
            }

            return count;
        }

        /// <summary>Trace-format yaw: degrees, 0 = facing +z (north), positive clockwise seen from above (towards +x), in (-180, 180].</summary>
        internal static float Yaw(Vector3 forward)
        {
            float yaw = Mathf.Atan2(forward.x, forward.z) * Mathf.Rad2Deg;
            return yaw <= -180f ? yaw + 360f : yaw;
        }
    }
}
