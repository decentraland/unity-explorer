using UnityEngine;

/// <summary>
/// Handles autorotation and inertia-based user rotation.
/// </summary>
public class DragRotator : MonoBehaviour
{
    [SerializeField] private Camera mainCamera;

    [Header("Drag Settings")] [SerializeField]
    private float dragSpeed = 1f;

    [SerializeField] private float inertiaDamp = 0.95f;

    // Well short of a right angle: the fit measures a YAW-invariant radius, so a spin presents the
    // silhouette it zoomed for but a steep tilt overflows the view.
    [SerializeField] private float maxPitch = 30f;

    [Header("Auto-Rotate Settings")] [SerializeField]
    private float autoRotateSpeed = 20f;

    [SerializeField] private float autoRotateDelay = 2f;
    [SerializeField] private float returnSpeed = 2f;

    private float _horizontalVel;
    private float _verticalVel;
    private float _lastDragTime;
    private Quaternion _initialRotation;

    // Rebuilt from angles each frame rather than accumulated: composing world Y and X turns works roll
    // in, and a tilt held only as a quaternion cannot be clamped.
    private float _yaw;
    private float _pitch;
    private float _minPitch;
    private float _maxPitch;
    private bool _inputEnabled = true;

    // Where a reset returns to: the page's starting camera, as a turn and a tilt.
    private float _startYaw;
    private float _startPitch;

    public bool AllowHorizontal { get; set; } = true;
    public bool AllowVertical { get; set; } = true;
    public bool EnableAutoRotate { get; set; } = true;

    /// <summary>
    /// False keeps the subject upright: the tilt is still tracked, clamped and levelled, and read from
    /// <see cref="Pitch"/>, but only the turn reaches the transform.
    /// </summary>
    public bool TiltsSubject { get; set; } = true;

    /// <summary>
    /// The current tilt in degrees; positive shows more of the subject's underside.
    /// </summary>
    public float Pitch => _pitch;

    /// <summary>
    /// False ignores drags altogether and drops the inertia of one under way, for a static camera.
    /// Auto-rotate is gated separately.
    /// </summary>
    public bool InputEnabled
    {
        get => _inputEnabled;
        set
        {
            _inputEnabled = value;
            if (value) return;

            _horizontalVel = 0f;
            _verticalVel = 0f;
        }
    }

    public float DragSpeed { get => dragSpeed; set => dragSpeed = value; }

    /// <summary>
    /// Idle turntable speed in degrees per second.
    /// </summary>
    public float AutoRotateSpeed { get => autoRotateSpeed; set => autoRotateSpeed = value; }

    private Quaternion? _targetRotation;

    private void Awake()
    {
        _initialRotation = transform.rotation;
        _minPitch = -maxPitch;
        _maxPitch = maxPitch;
    }

    /// <summary>
    /// Replaces the serialized symmetric tilt limit, and brings the current and starting tilts inside it.
    /// </summary>
    public void SetPitchRange(float min, float max)
    {
        _minPitch = min;
        _maxPitch = max;
        _pitch = ClampPitch(_pitch);
        _startPitch = ClampPitch(_startPitch);
    }

    private float ClampPitch(float pitch) => Mathf.Clamp(pitch, _minPitch, _maxPitch);

    public void OnDrag(Vector2 drag, float deltaTime)
    {
        if (!InputEnabled) return;

        if (AllowHorizontal) _horizontalVel += -drag.x * dragSpeed * deltaTime;
        if (AllowVertical) _verticalVel += -drag.y * dragSpeed * deltaTime;
        _lastDragTime = Time.time;
    }

    /// <summary>
    /// Turns the subject by the given angles at once, as an app's camera call does. Counts as a drag,
    /// so auto-rotate waits before taking over again.
    /// </summary>
    public void Rotate(float yawDegrees, float pitchDegrees)
    {
        if (AllowHorizontal) _yaw += yawDegrees;
        if (AllowVertical) _pitch = ClampPitch(_pitch + pitchDegrees);
        _lastDragTime = Time.time;
        _targetRotation = null;

        ApplyRotation();
    }

    private void Update()
    {
        var dt = Time.deltaTime;

        if (_targetRotation.HasValue)
        {
            transform.rotation = Quaternion.Lerp(transform.rotation, _targetRotation.Value, returnSpeed * dt);

            if (Quaternion.Angle(transform.rotation, _targetRotation.Value) < 1f)
            {
                _targetRotation = null;
            }

            return;
        }

        // Framerate-independent dampening
        _horizontalVel *= Mathf.Pow(inertiaDamp, dt);
        _verticalVel *= Mathf.Pow(inertiaDamp, dt);

        // Velocity rotation; a lock set mid-flick drops the inertia, so unlocking later does not resume it
        if (AllowHorizontal) _yaw += _horizontalVel;
        else _horizontalVel = 0f;

        if (AllowVertical)
        {
            var tilted = _pitch + _verticalVel;
            _pitch = ClampPitch(tilted);

            // Drop inertia at the stop, or a flick keeps "arriving" after the subject has visibly stopped.
            if (!Mathf.Approximately(_pitch, tilted)) _verticalVel = 0f;
        }
        else
        {
            _verticalVel = 0f;
        }

        // Auto rotation
        if (Time.time - _lastDragTime > autoRotateDelay && EnableAutoRotate)
        {
            // Levelling rides with auto-rotate only: a self-spinning view is presenting a canonical
            // framing, while one tilted by hand is being inspected and should not spring back. It
            // levels to the page's starting tilt, not past it.
            _pitch = Mathf.Lerp(_pitch, _startPitch, returnSpeed * dt);
            _yaw += autoRotateSpeed * dt;
        }

        // An idle page auto-rotates indefinitely; past a few million degrees the float step exceeds the
        // per-frame increment and the spin jitters, then stalls. A full turn is a no-op for AngleAxis.
        _yaw %= 360f;

        ApplyRotation();
    }

    // Pitch OUTSIDE yaw, or the tilt goes about the subject's own axis and reads as roll once side-on.
    private void ApplyRotation() =>
        transform.rotation = Quaternion.AngleAxis(TiltsSubject ? _pitch : 0f, Vector3.right)
                             * Quaternion.AngleAxis(_yaw, Vector3.up)
                             * _initialRotation;

    public void LookAtCamera(bool smooth)
    {
        var direction = mainCamera.transform.position - transform.position;
        direction.y = 0f; // Ignore vertical difference
        var targetRotation = Quaternion.LookRotation(direction);

        _horizontalVel = 0;
        _verticalVel = 0;
        _lastDragTime = 0;

        // Carry the angles across, or the frame after the smooth lerp finishes snaps back to the yaw
        // they still held. `direction` is flattened, so the target is a pure yaw turn.
        _yaw = (targetRotation * Quaternion.Inverse(_initialRotation)).eulerAngles.y;
        _pitch = 0f;

        if (smooth)
        {
            _targetRotation = targetRotation;
        }
        else
        {
            transform.rotation = targetRotation;
        }
    }

    /// <summary>
    /// Sets the turn and tilt a reset returns to, and goes there now. The axis locks do not apply: they
    /// hold the view where it starts.
    /// </summary>
    public void SetStartRotation(float yawDegrees, float pitchDegrees)
    {
        _startYaw = yawDegrees;
        _startPitch = ClampPitch(pitchDegrees);

        ResetRotation();
    }

    public void ResetRotation()
    {
        _yaw = _startYaw;
        _pitch = _startPitch;
        _horizontalVel = 0;
        _verticalVel = 0;
        _lastDragTime = 0;

        // An in-flight LookAtCamera would otherwise keep lerping straight over the reset.
        _targetRotation = null;

        ApplyRotation();
    }
}