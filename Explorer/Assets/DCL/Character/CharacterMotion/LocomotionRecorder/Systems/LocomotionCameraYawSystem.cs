using Arch.Core;
using Arch.SystemGroups;
using Cinemachine;
using DCL.Character.CharacterCamera.Systems;
using DCL.CharacterCamera;
using DCL.CharacterCamera.Components;
using DCL.CharacterCamera.Systems;
using DCL.Diagnostics;
using ECS.Abstract;
using UnityEngine;

namespace DCL.CharacterMotion.LocomotionRecorder
{
    /// <summary>
    ///     Holds the player camera at the scenario's yaw (and the track's pitch, when it has one), or along its camera
    ///     track by run time, while a run is set up and played: the axes are re-asserted after the production camera
    ///     input and before the brain update, so mouse look cannot turn them. A run with a look track is held only while
    ///     it is set up; during the run the mouse turns the camera and this system leaves the axes alone.
    ///     <list type="bullet">
    ///         <item>
    ///             First person: the POV's horizontal axis is the world yaw and its vertical axis the Unity pitch
    ///             (positive looks down), as <c>CinemachineExtensions.ForceFirstPersonCameraLookAt</c> sets them.
    ///         </item>
    ///         <item>
    ///             Third person and drone: the orbit binds in world space, so its X axis value is the world yaw. Its Y
    ///             axis is a 0..1 position along the rigs, not an angle: the held pitch is the position whose camera,
    ///             on the rig spline, looks at the target at that pitch (<see cref="OrbitPositionForPitch" />).
    ///         </item>
    ///     </list>
    ///     A scene camera, the free camera and the in-world camera are not held.
    /// </summary>
    [UpdateInGroup(typeof(CameraGroup))]
    [UpdateAfter(typeof(ApplyCinemachineCameraInputSystem))]
    [UpdateBefore(typeof(UpdateCinemachineBrainSystem))]
    [LogCategory(ReportCategory.MCP)]
    public partial class LocomotionCameraYawSystem : BaseUnityLoopSystem
    {
        private const int PITCH_SEARCH_STEPS = 20;

        private readonly LocomotionSuiteSession session;

        private SingleInstanceEntity camera;

        internal LocomotionCameraYawSystem(World world, LocomotionSuiteSession session) : base(world)
        {
            this.session = session;
        }

        public override void Initialize()
        {
            camera = World.CacheCamera();
        }

        protected override void Update(float t)
        {
            if (!session.TryGetHeldCamera(out float yaw, out float? pitch)
                || !World.TryGet(camera, out ICinemachinePreset? cinemachinePreset)
                || cinemachinePreset == null)
                return;

            switch (camera.GetCameraComponent(World).Mode)
            {
                case CameraMode.FirstPerson:
                    HoldPov(cinemachinePreset.FirstPersonCameraData.POV, yaw, pitch);
                    break;
                case CameraMode.ThirdPerson:
                    HoldOrbit(cinemachinePreset.ThirdPersonCameraData.Camera, yaw, pitch);
                    break;
                case CameraMode.DroneView:
                    HoldOrbit(cinemachinePreset.DroneViewCameraData.Camera, yaw, pitch);
                    break;
            }
        }

        private static void HoldPov(CinemachinePOV? pov, float yaw, float? pitch)
        {
            if (pov == null)
                return;

            pov.m_HorizontalAxis.Value = yaw;
            pov.m_HorizontalAxis.m_InputAxisValue = 0f;
            pov.m_VerticalAxis.m_InputAxisValue = 0f;

            if (pitch is { } up)
                pov.m_VerticalAxis.Value = Mathf.Clamp(-up, pov.m_VerticalAxis.m_MinValue, pov.m_VerticalAxis.m_MaxValue);
        }

        private static void HoldOrbit(CinemachineFreeLook orbit, float yaw, float? pitch)
        {
            orbit.m_XAxis.Value = yaw;
            orbit.m_XAxis.m_InputAxisValue = 0f;
            orbit.m_YAxis.m_InputAxisValue = 0f;

            if (pitch is { } up)
                orbit.m_YAxis.Value = OrbitPositionForPitch(orbit, up);
        }

        /// <summary>
        ///     The Y axis position (0 = bottom rig, 1 = top rig) at which the orbit's camera looks at its target at
        ///     <paramref name="pitch" /> degrees above the horizon, searched by bisection along the rig spline: the camera
        ///     rises from the bottom rig to the top one, so it looks further down as the position grows. The end nearer to
        ///     the pitch when the rigs do not reach it. The aim is from the spline point to the look-at target; the
        ///     composer's screen offset and the shoulder offset are not modelled, so the rendered pitch
        ///     (<c>extra.cam.pitch</c>) may differ by a little.
        /// </summary>
        internal static float OrbitPositionForPitch(CinemachineFreeLook orbit, float pitch)
        {
            Transform? follow = orbit.Follow;
            Transform? lookAt = orbit.LookAt;
            float lookAtHeight = follow != null && lookAt != null ? lookAt.position.y - follow.position.y : 0f;

            float lo = 0f, hi = 1f;

            for (var i = 0; i < PITCH_SEARCH_STEPS; i++)
            {
                float mid = (lo + hi) * 0.5f;

                if (OrbitPitch(orbit.GetLocalPositionForCameraFromInput(mid), lookAtHeight) > pitch)
                    lo = mid;
                else
                    hi = mid;
            }

            return (lo + hi) * 0.5f;
        }

        /// <summary>Degrees above the horizon of the aim from a camera at <paramref name="offset" /> from the follow target to a look-at target <paramref name="lookAtHeight" /> above it.</summary>
        internal static float OrbitPitch(Vector3 offset, float lookAtHeight) =>
            Mathf.Atan2(lookAtHeight - offset.y, new Vector2(offset.x, offset.z).magnitude) * Mathf.Rad2Deg;
    }
}
