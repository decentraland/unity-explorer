using System;
using Unity.Cinemachine;
using UnityEngine;
using Utils;

namespace Preview
{
    public class PreviewCameraController : MonoBehaviour
    {
        // Floor for the fit's view-axis depth, so a subject sitting on the lens cannot divide by zero.
        private const float MIN_FRUSTUM_DEPTH = 0.01f;

        // The zoomed lens stays inside these whatever the fit and the zoom factor ask for.
        [SerializeField] private float minFieldOfView = 2f;
        [SerializeField] private float maxFieldOfView = 60f;

        // Zoom factor per unit of wheel delta; UI Toolkit reports about three units per notch.
        [SerializeField] private float wheelZoomStep = 1.03f;

        // The renderer's own wheel range around the fitted view, used when the page passes no zoom
        // option: in up to twice the fit, out to two thirds of it.
        [SerializeField] private float defaultZoomIn = 2f;
        [SerializeField] private float defaultZoomOut = 1.5f;

        // Converts a drag into world units so the subject tracks the cursor exactly.
        [SerializeField] private float panSubjectDistance = 7f;
        [SerializeField] private float maxPanOffset = 2f;

        [SerializeField] private float lerpSpeed = 1f;

        // Multiplies the fitted FOV: 1 puts the subject's edges on the frame edges, above 1 pulls back.
        [SerializeField, Range(0.5f, 1.5f)] private float avatarFitMargin = 1.05f;
        [SerializeField, Range(0.5f, 1.5f)] private float wearableFitMargin = 1.05f;

        [SerializeField] private CinemachineCamera authProfileCamera;
        [SerializeField] private CinemachineCamera marketplaceWearableCamera;
        [SerializeField] private CinemachineCamera marketplaceAvatarCamera;
        [SerializeField] private CinemachineCamera builderCamera;
        [SerializeField] private CinemachineCamera jesusCamera;

        private float _initialFOV;
        private float _initialOrthoSize;

        // One per zoomable camera - the avatar and item views frame different subjects.
        private CameraFraming _avatarFraming;
        private CameraFraming _wearableFraming;
        private CameraFraming _builderFraming;

        private CameraFraming _active;

        private float _lastAspect;
        private PreviewMode? _lastMode;

        private ZoomRange _zoomRange;
        private Vector2 _startOffset;
        private float _offsetDepth;
        private bool _zoomLocked;
        private bool _autoCenter = true;

        // The shown scene boundaries' cylinder, which the avatar views frame along with the avatar.
        private Bounds? _boundaries;

        // Its tilt orbits the avatar views' cameras, so the avatar stays upright on its floor.
        private DragRotator _avatarTilt;

        // Wheel delta multiplier from the page's wheel precision; 1 at Babylon's default.
        private float _wheelSensitivity = 1f;

        // How much closer the page's camera position is than Babylon's default, per view. Taken on
        // reload, as the turn from the same options is.
        private float _avatarCameraScale = 1f;
        private float _itemCameraScale = 1f;

#if UNITY_EDITOR
        private float _lastAvatarFitMargin;
        private float _lastWearableFitMargin;
#endif

        // The canvas is the whole screen in a WebGL build, so this is the rendering camera's aspect.
        private static float Aspect => (float)Screen.width / Mathf.Max(1, Screen.height);

        private void Awake()
        {
            _initialFOV = marketplaceAvatarCamera.Lens.FieldOfView;
            _initialOrthoSize = marketplaceAvatarCamera.Lens.OrthographicSize;
            _zoomRange = ZoomRange.FromOptions(null, null, 50f, defaultZoomIn, defaultZoomOut);

            // The three cameras the zoom drives.
            _avatarFraming = new CameraFraming(marketplaceAvatarCamera, _initialFOV, _initialOrthoSize);
            _wearableFraming = new CameraFraming(marketplaceWearableCamera, _initialFOV, _initialOrthoSize);
            // The Builder camera is never fitted, so it keeps the lens the scene gives it.
            _builderFraming = new CameraFraming(builderCamera, builderCamera.Lens.FieldOfView,
                builderCamera.Lens.OrthographicSize);
            _active = _avatarFraming;

            _lastAspect = Aspect;

#if UNITY_EDITOR
            _lastAvatarFitMargin = avatarFitMargin;
            _lastWearableFitMargin = wearableFitMargin;
#endif

            // We prioritize this one because we want to have a cut to any other camera after this for the first time
            authProfileCamera.Prioritize();
        }

        /// <summary>
        /// Takes the camera options: the zoom range, its lock and the starting offset. The current
        /// zoom and pan are only clamped, never replaced, so a reload within a mode keeps the current
        /// framing; <see cref="RestartZoom"/> is the explicit way back to the start.
        /// </summary>
        public void Configure(PreviewConfiguration config)
        {
            _zoomRange = ZoomRange.FromOptions(config.ZoomLevel, config.WheelZoom, config.WheelStart,
                defaultZoomIn, defaultZoomOut);
            _startOffset = config.Offset;
            _offsetDepth = config.OffsetDepth;
            _zoomLocked = config.LockRadius;
            _wheelSensitivity = PreviewConfiguration.DEFAULT_WHEEL_PRECISION / config.WheelPrecision;

            // The zoom scale is live; the camera position's share is taken on reload.
            _avatarFraming.Scale = config.ZoomScale * _avatarCameraScale;
            _builderFraming.Scale = config.ZoomScale * _avatarCameraScale;
            _wearableFraming.Scale = config.ZoomScale * _itemCameraScale;

            _avatarFraming.Zoom = _zoomRange.Clamp(_avatarFraming.Zoom);
            _wearableFraming.Zoom = _zoomRange.Clamp(_wearableFraming.Zoom);
            _builderFraming.Zoom = _zoomRange.Clamp(_builderFraming.Zoom);
        }

        /// <summary>
        /// Orbits the avatar and Builder views up and down by <paramref name="rotator"/>'s tilt, around
        /// the fitted subject's centre. The item view is tilted by its own rotator instead.
        /// </summary>
        public void FollowAvatarTilt(DragRotator rotator) => _avatarTilt = rotator;

        /// <summary>
        /// Takes the page's auto-centre option on reload, before the fit it changes.
        /// </summary>
        public void SetAutoCenter(bool autoCenter) => _autoCenter = autoCenter;

        /// <summary>
        /// Takes the page's camera position on reload: the avatar views start from Babylon's avatar
        /// camera, the item view from its item camera.
        /// </summary>
        public void SetCameraStart(PreviewConfiguration config)
        {
            _avatarCameraScale = BabylonCamera.Closer(BabylonCamera.Resolve(config, BabylonCamera.AVATAR), BabylonCamera.AVATAR);
            _itemCameraScale = BabylonCamera.Closer(BabylonCamera.Resolve(config, BabylonCamera.ITEM), BabylonCamera.ITEM);

            Configure(config);
        }

        /// <summary>
        /// Puts every view back at the start of the zoom range, after the zoom options changed.
        /// </summary>
        public void RestartZoom()
        {
            _avatarFraming.Zoom = _zoomRange.Start;
            _wearableFraming.Zoom = _zoomRange.Start;
            _builderFraming.Zoom = _zoomRange.Start;
        }

        public void SetMode(PreviewMode mode)
        {
            // Only a change of mode starts over from the fit; a reload within the same mode keeps the
            // current zoom and pan.
            if (_lastMode != mode)
            {
                _lastMode = mode;

                ResetFraming(_avatarFraming);
                ResetFraming(_wearableFraming);
                ResetFraming(_builderFraming);
                ResetZoomAndPan(_avatarFraming);
                ResetZoomAndPan(_wearableFraming);
                ResetZoomAndPan(_builderFraming);

                _active = mode == PreviewMode.Builder ? _builderFraming : _avatarFraming;
            }

            switch (mode)
            {
                // Marketplace goes to authProfile too since we want the first blend to be a cut
                case PreviewMode.Marketplace:
                case PreviewMode.Authentication:
                case PreviewMode.Profile:
                    authProfileCamera.Prioritize();
                    break;
                case PreviewMode.Jesus:
                    jesusCamera.Prioritize();
                    break;
                case PreviewMode.Builder:
                    builderCamera.Prioritize();
                    break;
                default:
                    throw new ArgumentOutOfRangeException(nameof(mode), mode, null);
            }
        }

        /// <summary>
        /// Frames the avatar view on everything the avatar is currently wearing.
        /// </summary>
        public void FitAvatarView(Transform subject) => Fit(_avatarFraming, subject);

        /// <summary>
        /// Frames the Builder's view on the avatar and everything it wears, so a tall item stays in view.
        /// </summary>
        public void FitBuilderView(Transform subject) => Fit(_builderFraming, subject);

        /// <summary>
        /// Frames the item-alone view on the single item it shows.
        /// </summary>
        public void FitWearableView(Transform subject) => Fit(_wearableFraming, subject);

        public void ShowMarketplaceWearable(bool showWearable)
        {
            var next = showWearable ? _wearableFraming : _avatarFraming;

            // A different subject starts from the fit's framing, not the other view's zoom and pan.
            // The same view again, as on a reload, keeps them.
            var switched = next != _active;

            if (switched)
            {
                _active = next;
                ResetZoomAndPan(_active);
            }

            Refit(_active);
            if (switched) SnapLens(_active);
            _active.Camera.Prioritize();
        }

        public void ZoomByWheelDelta(float delta)
        {
            if (_zoomLocked) return;

            _active.Zoom = _zoomRange.Clamp(_active.Zoom * Mathf.Pow(wheelZoomStep, -delta * _wheelSensitivity));
        }

        /// <summary>
        /// A zoom button press from the page, in Babylon's unit: positive pulls closer.
        /// </summary>
        public void ZoomByDelta(float delta)
        {
            if (_zoomLocked) return;

            _active.Zoom = _zoomRange.StepByZoomDelta(_active.Zoom, delta);
        }

        /// <summary>
        /// Moves the orbit by <paramref name="radiusDelta"/> metres, Babylon's radius: positive pulls back.
        /// </summary>
        public void OrbitBy(float radiusDelta)
        {
            if (_zoomLocked) return;

            _active.Zoom = _zoomRange.StepByRadius(_active.Zoom, radiusDelta);
        }

        /// <summary>
        /// Puts the view at an absolute offset, across and up the screen in metres, replacing any
        /// right-drag pan; the other views start from it too. Unclamped: the page asked for exactly
        /// this. The depth pulls every view back by that many metres.
        /// </summary>
        public void SetOffset(Vector2 offset, float depth)
        {
            _startOffset = offset;
            _offsetDepth = depth;
            _active.UserPan = offset;

            ApplyCameraPose(_avatarFraming);
            ApplyCameraPose(_wearableFraming);
            ApplyCameraPose(_builderFraming);
        }

        /// <summary>
        /// Pans the camera by a drag, as a fraction of the panel height (see
        /// <see cref="UI.Manipulators.DragManipulator"/>). Unsmoothed, so the subject stays glued to the cursor.
        /// <paramref name="deltaTime"/> is unused: the offset tracks distance dragged, not time.
        /// </summary>
        public void Pan(Vector2 normalizedDelta, float deltaTime)
        {
            // World height at the subject makes the drag 1:1, and inverts because moving the camera left
            // slides the subject right. The LIVE lens, not the target - mid-zoom they differ, and 1:1 has
            // to match what is on screen.
            var lens = _active.Camera.Lens;
            var worldHeightAtSubject = lens.Orthographic
                ? 2f * lens.OrthographicSize
                : 2f * panSubjectDistance * Mathf.Tan(lens.FieldOfView * 0.5f * Mathf.Deg2Rad);

            // Only the drag is bounded, around the page's offset: that one is unclamped on purpose.
            var dragged = _active.UserPan - _startOffset + new Vector2(-normalizedDelta.x, normalizedDelta.y) * worldHeightAtSubject;
            _active.UserPan = _startOffset + Vector2.ClampMagnitude(dragged, maxPanOffset);

            ApplyCameraPose(_active);
        }

        private void Update()
        {
            RefitIfFramingInputsChanged();
            OrbitAvatarViews();

            LerpLens(_avatarFraming);
            LerpLens(_wearableFraming);
            LerpLens(_builderFraming);
        }

        private void OrbitAvatarViews()
        {
            if (_avatarTilt == null) return;

            // The rotator's positive tilt shows more of the subject's underside, so it lowers the camera.
            var pitch = -_avatarTilt.Pitch;
            if (Mathf.Approximately(pitch, _avatarFraming.OrbitPitch)) return;

            _avatarFraming.OrbitPitch = pitch;
            _builderFraming.OrbitPitch = pitch;
            ApplyCameraPose(_avatarFraming);
            ApplyCameraPose(_builderFraming);
        }

        // Writes only the fit - the user's zoom and pan sit on top of it, so they survive a refit.
        private void Fit(CameraFraming framing, Transform subject)
        {
            framing.HasSubject = GameObjectUtils.TryMeasureYawInvariant(subject, out var center,
                out var radius, out var height);

            framing.MeasuredCenter = center;
            framing.MeasuredRadius = radius;
            framing.MeasuredHeight = height;
            framing.SubjectPivot = subject.position;

            FrameMeasured(framing);

            // A fresh fit is where the view starts, not somewhere to glide to: a capture taken as the
            // load ends would otherwise show the lens still far out at its scene default.
            SnapLens(framing);
        }

        // The subject the fit frames: the measured one, grown in the avatar views to take in the shown
        // scene boundaries, so the cylinder they have to fit in is in view as well.
        private void FrameMeasured(CameraFraming framing)
        {
            framing.SubjectCenter = framing.MeasuredCenter;
            framing.SubjectRadius = framing.MeasuredRadius;
            framing.SubjectHeight = framing.MeasuredHeight;

            if (framing != _wearableFraming && _boundaries.HasValue)
            {
                var boundaries = _boundaries.Value;
                var bottom = Mathf.Min(framing.MeasuredCenter.y - framing.MeasuredHeight * 0.5f, boundaries.min.y);
                var top = Mathf.Max(framing.MeasuredCenter.y + framing.MeasuredHeight * 0.5f, boundaries.max.y);
                var offAxis = Vector2.Distance(new Vector2(framing.MeasuredCenter.x, framing.MeasuredCenter.z),
                    new Vector2(boundaries.center.x, boundaries.center.z));

                framing.SubjectCenter.y = (bottom + top) * 0.5f;
                framing.SubjectHeight = top - bottom;
                framing.SubjectRadius = Mathf.Max(framing.MeasuredRadius, boundaries.extents.x + offAxis);
            }

            Refit(framing);
        }

        /// <summary>
        /// The scene boundaries the avatar views have to show, or null when they are hidden. A change
        /// reframes the fitted avatar views at once.
        /// </summary>
        public void SetBoundaries(Bounds? boundaries)
        {
            if (Nullable.Equals(_boundaries, boundaries)) return;

            _boundaries = boundaries;

            foreach (var framing in new[] { _avatarFraming, _builderFraming })
            {
                if (!framing.HasSubject) continue;

                FrameMeasured(framing);
                SnapLens(framing);
            }
        }

        private void Refit(CameraFraming framing)
        {
            if (!framing.HasSubject)
            {
                ResetFraming(framing);
                return;
            }

            var camTransform = framing.Camera.transform;
            var parent = camTransform.parent;

            // From the unpanned position, so a refit never compounds on the last one's offset.
            var unpannedPosition = parent != null
                ? parent.TransformPoint(framing.InitialLocalPosition)
                : framing.InitialLocalPosition;

            // The unorbited pose: the orbit turns the camera rigidly around the subject's centre, which
            // leaves its depth and on-screen offset as they are unorbited.
            var rotation = parent != null
                ? parent.rotation * framing.InitialLocalRotation
                : framing.InitialLocalRotation;

            var toSubject = framing.SubjectCenter - unpannedPosition;

            // Depth along the view axis, not straight-line distance: the cameras look slightly down and
            // the frustum grows with depth in front of the lens.
            var distance = Mathf.Max(Vector3.Dot(toSubject, rotation * Vector3.forward), MIN_FRUSTUM_DEPTH);

            // The larger of "contains the height" and "contains the width" is the only one containing both.
            var forHeight = 2f * Mathf.Atan(framing.SubjectHeight * 0.5f / distance) * Mathf.Rad2Deg;
            var forWidth = 2f * Mathf.Atan(framing.SubjectRadius / distance / Aspect) * Mathf.Rad2Deg;
            var margin = MarginFor(framing);

            framing.FittedFOV = Mathf.Max(forHeight, forWidth) * margin;

            framing.FittedOrthoSize =
                OrthoSizeFor(framing.SubjectRadius, framing.SubjectHeight * 0.5f, Aspect, margin);

            // Zooming tightens around the view axis, so the subject has to be brought onto it too.
            // Without auto-centre the subject's own origin goes there instead, as Babylon aims at it.
            var aimed = _autoCenter ? toSubject : framing.SubjectPivot - unpannedPosition;
            var inCameraSpace = Quaternion.Inverse(rotation) * aimed;

            framing.FitOffset = Vector2.ClampMagnitude(
                new Vector2(inCameraSpace.x, inCameraSpace.y), maxPanOffset);

            ApplyCameraPose(framing);
        }

        private void ResetFraming(CameraFraming framing)
        {
            framing.HasSubject = false;
            framing.FittedFOV = framing.InitialFOV;
            framing.FittedOrthoSize = framing.InitialOrthoSize;
            framing.FitOffset = Vector2.zero;

            framing.Camera.Lens.FieldOfView = TargetFieldOfView(framing);
            framing.Camera.Lens.OrthographicSize = TargetOrthoSize(framing);

            ApplyCameraPose(framing);
        }

        private void ResetZoomAndPan(CameraFraming framing)
        {
            framing.Zoom = _zoomRange.Start;
            framing.UserPan = _startOffset;

            ApplyCameraPose(framing);
        }

        private float MarginFor(CameraFraming framing) =>
            framing == _wearableFraming ? wearableFitMargin : avatarFitMargin;

        // Re-runs the fit when the viewport aspect moves underneath it, which the Shop does on resize.
        // Margins are watched in the Editor only - Inspector dials cannot move in a player build.
        private void RefitIfFramingInputsChanged()
        {
            var aspect = Aspect;
            var changed = !Mathf.Approximately(aspect, _lastAspect);
            _lastAspect = aspect;

#if UNITY_EDITOR
            if (!Mathf.Approximately(avatarFitMargin, _lastAvatarFitMargin)
                || !Mathf.Approximately(wearableFitMargin, _lastWearableFitMargin))
            {
                _lastAvatarFitMargin = avatarFitMargin;
                _lastWearableFitMargin = wearableFitMargin;
                changed = true;
            }
#endif

            if (!changed) return;

            // Fitted views only - resetting the others would throw away a hand-set zoom.
            if (_avatarFraming.HasSubject) Refit(_avatarFraming);
            if (_wearableFraming.HasSubject) Refit(_wearableFraming);
            if (_builderFraming.HasSubject) Refit(_builderFraming);
        }

        private void SnapLens(CameraFraming framing)
        {
            framing.Camera.Lens.FieldOfView = TargetFieldOfView(framing);
            framing.Camera.Lens.OrthographicSize = TargetOrthoSize(framing);
        }

        private void LerpLens(CameraFraming framing)
        {
            var t = Time.deltaTime * lerpSpeed;
            var lens = framing.Camera.Lens;

            framing.Camera.Lens.FieldOfView = Mathf.Lerp(lens.FieldOfView, TargetFieldOfView(framing), t);
            framing.Camera.Lens.OrthographicSize = Mathf.Lerp(lens.OrthographicSize, TargetOrthoSize(framing), t);
        }

        /// <summary>
        /// Half the height of an orthographic frame holding the subject's bounding sphere, widened
        /// when the frame is too narrow for the subject's radius at <paramref name="aspect"/>.
        /// </summary>
        internal static float OrthoSizeFor(float radius, float halfHeight, float aspect, float margin)
        {
            var boundingRadius = Mathf.Sqrt(radius * radius + halfHeight * halfHeight);
            return Mathf.Max(boundingRadius, radius / aspect) * margin;
        }

        private float TargetFieldOfView(CameraFraming framing) =>
            Mathf.Clamp(framing.FittedFOV / (framing.Zoom * framing.Scale), minFieldOfView, maxFieldOfView);

        private static float TargetOrthoSize(CameraFraming framing) =>
            framing.FittedOrthoSize / (framing.Zoom * framing.Scale);

        internal static Vector3 OrbitAround(Vector3 pivot, Vector3 position, Quaternion orbit) =>
            pivot + orbit * (position - pivot);

        private void ApplyCameraPose(CameraFraming framing)
        {
            var camTransform = framing.Camera.transform;
            var offset = framing.FitOffset + framing.UserPan;

            // The orbit raises or lowers the unpanned camera around the subject's centre, about the
            // camera's own horizontal axis; positive looks down on it from higher up.
            var orbit = Quaternion.identity;
            var orbitedPosition = framing.InitialLocalPosition;

            if (framing.HasSubject && !Mathf.Approximately(framing.OrbitPitch, 0f))
            {
                var parent = camTransform.parent;
                var pivot = parent != null ? parent.InverseTransformPoint(framing.SubjectCenter) : framing.SubjectCenter;

                orbit = Quaternion.AngleAxis(framing.OrbitPitch, framing.InitialLocalRotation * Vector3.right);
                orbitedPosition = OrbitAround(pivot, framing.InitialLocalPosition, orbit);
            }

            var rotation = orbit * framing.InitialLocalRotation;
            camTransform.localRotation = rotation;

            // The rotation keeps the offset screen-aligned however the camera is oriented. The depth
            // moves the lens back along its axis, which only a perspective view shows, as in Babylon.
            camTransform.localPosition = orbitedPosition + rotation * new Vector3(offset.x, offset.y, -_offsetDepth);
        }

        // The fitted subject is kept so the fit can re-run on an aspect change without the caller
        // handing the bounds back in. The fit and the user's framing are separate, so one survives
        // a change of the other.
        private class CameraFraming
        {
            public readonly CinemachineCamera Camera;
            public readonly Vector3 InitialLocalPosition;
            public readonly Quaternion InitialLocalRotation;
            public readonly float InitialFOV;
            public readonly float InitialOrthoSize;

            public float FittedFOV;
            public float FittedOrthoSize;
            public Vector2 FitOffset;

            public float Zoom = 1f;

            // Distance options over the fit: the zoom scale and how far the page's camera position is
            // from Babylon's default. Not the user's, so a reload recomputes it.
            public float Scale = 1f;
            public Vector2 UserPan;

            // Degrees the camera is raised around the subject's centre; positive looks down on it.
            public float OrbitPitch;

            public bool HasSubject;
            public Vector3 SubjectCenter;
            public Vector3 SubjectPivot;
            public float SubjectRadius;
            public float SubjectHeight;

            // The subject as measured, before the boundaries widen it.
            public Vector3 MeasuredCenter;
            public float MeasuredRadius;
            public float MeasuredHeight;

            public CameraFraming(CinemachineCamera camera, float initialFOV, float initialOrthoSize)
            {
                Camera = camera;
                InitialLocalPosition = camera.transform.localPosition;
                InitialLocalRotation = camera.transform.localRotation;
                InitialFOV = initialFOV;
                InitialOrthoSize = initialOrthoSize;
                FittedFOV = initialFOV;
                FittedOrthoSize = initialOrthoSize;
            }
        }
    }
}
