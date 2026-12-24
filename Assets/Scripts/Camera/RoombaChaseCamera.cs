using UnityEngine;
using UnityEngine.InputSystem;

/// <summary>
/// Lets the therapist follow the Roomba with the camera (added 2026-12-23, for the
/// Glade: the Roomba disappears into the forest under a fixed overview camera).
///
/// Put this on Main Camera. A key (C by default) toggles between:
///   Overview - the camera's own pose as set in the scene (restored when toggling back).
///   Chase    - a low camera a little behind and above the Roomba. Low on purpose:
///              it stays under the tree canopies (the lowest start about 1.05 m up,
///              on Tree_C), so the therapist sees between the trunks instead of into
///              the leaves.
///
/// The chase camera sits behind the way the Roomba FACES - the red dot - smoothed
/// and with a capped turn speed, so a quick spin becomes a pan rather than a whip
/// (Steve, 2026-12-23: one rule for every driver - Journeys, Clean/Map, keyboard -
/// since the motor turns the body to face its travel, and so that rotating on the
/// spot with the chase-mode tank controls swings the view too). If a trunk or prop
/// is between the Roomba and the camera, the camera pulls in in front of it.
///
/// IsChasing tells JourneyCalculator to read the arrow keys as tank controls.
///
/// Manual toggle only for now (Steve, 2026-12-23) - to learn from play what the
/// right automatic trigger would be, if any. Ignored while the therapist is typing
/// in the chat box (InputFocusUtility), so typing "c" doesn't switch the view.
/// </summary>
[RequireComponent(typeof(Camera))]
public class RoombaChaseCamera : MonoBehaviour
{
    [Header("Target")]
    [Tooltip("The Roomba. Left empty, it is found at start (the object with CollisionController).")]
    [SerializeField] private Transform target;

    [Header("Toggle")]
    [SerializeField] private Key toggleKey = Key.C;
    [SerializeField] private bool startInChase = false;

    [Header("Chase framing (metres)")]
    [Tooltip("Distance behind the Roomba.")]
    [SerializeField] private float followDistance = 1.5f;
    [Tooltip("Camera height above the Roomba's base. Keep below the canopies (~1.05 m) to see between trunks.")]
    [SerializeField] private float height = 0.8f;
    [Tooltip("The point the camera looks at, this high above the Roomba's base.")]
    [SerializeField] private float lookHeight = 0.15f;
    [SerializeField] private float chaseFieldOfView = 60f;

    [Header("Smoothing")]
    [Tooltip("Seconds for the camera position to catch up. Larger = floatier.")]
    [SerializeField] private float positionSmoothTime = 0.25f;
    [Tooltip("How quickly the camera swings round behind the Roomba's facing (smoothing, per second). Larger = snappier.")]
    [SerializeField] private float headingTurnRate = 4f;
    [Tooltip("Fastest the camera may swing round, degrees per second - turns a quick spin into a pan.")]
    [SerializeField] private float maxHeadingTurnDegreesPerSecond = 180f;

    [Header("Obstruction")]
    [Tooltip("Pull the camera in front of anything solid between it and the Roomba.")]
    [SerializeField] private bool avoidObstructions = true;
    [SerializeField] private float obstructionPadding = 0.1f;

    private Camera cam;
    private bool chasing;
    private Vector3 heading;
    private Vector3 velocity;

    /// <summary>True while the chase view is on (read by JourneyCalculator's keyboard driving).</summary>
    public static bool IsChasing { get; private set; }

    private Vector3 overviewPosition;
    private Quaternion overviewRotation;
    private float overviewFieldOfView;

    private void Start()
    {
        cam = GetComponent<Camera>();
        overviewPosition = transform.position;
        overviewRotation = transform.rotation;
        overviewFieldOfView = cam.fieldOfView;

        if (target == null)
        {
            CollisionController roomba = FindFirstObjectByType<CollisionController>();
            if (roomba != null) target = roomba.transform;
        }
        if (target == null)
        {
            Debug.LogWarning("RoombaChaseCamera: no Roomba found - chase camera disabled.");
            enabled = false;
            return;
        }
        heading = Flat(target.forward);

        if (startInChase) SetChase(true);
    }

    private void Update()
    {
        if (Keyboard.current == null || InputFocusUtility.IsTextFieldFocused()) return;
        if (Keyboard.current[toggleKey].wasPressedThisFrame) SetChase(!chasing);
    }

    private void SetChase(bool on)
    {
        chasing = on;
        IsChasing = on;
        if (on)
        {
            // Start behind the Roomba's current direction, snapped (no swoop in).
            heading = Flat(target.forward);
            transform.position = DesiredPosition();
            transform.LookAt(LookPoint());
            cam.fieldOfView = chaseFieldOfView;
            velocity = Vector3.zero;
        }
        else
        {
            transform.SetPositionAndRotation(overviewPosition, overviewRotation);
            cam.fieldOfView = overviewFieldOfView;
        }
    }

    private void LateUpdate()
    {
        if (!chasing) return;

        // Swing round behind the facing: smoothed, then capped in degrees per second.
        Vector3 facing = Flat(target.forward);
        Vector3 smoothed = Vector3.Slerp(heading, facing, 1f - Mathf.Exp(-headingTurnRate * Time.deltaTime));
        heading = Vector3.RotateTowards(heading, smoothed, maxHeadingTurnDegreesPerSecond * Mathf.Deg2Rad * Time.deltaTime, 0f).normalized;

        Vector3 goal = DesiredPosition();
        transform.position = Vector3.SmoothDamp(transform.position, goal, ref velocity, positionSmoothTime);
        transform.LookAt(LookPoint());
    }

    private Vector3 DesiredPosition()
    {
        Vector3 desired = target.position - heading * followDistance + Vector3.up * height;
        if (!avoidObstructions) return desired;

        // Cast from just above the Roomba toward the camera spot; stop short of anything
        // solid (trunks, props). Starting inside the Roomba's own collider, the cast does
        // not hit the Roomba itself. Triggers (e.g. the exit) are ignored.
        Vector3 from = LookPoint();
        Vector3 toCam = desired - from;
        if (Physics.SphereCast(from, 0.1f, toCam.normalized, out RaycastHit hit, toCam.magnitude,
                               Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore)
            && !hit.transform.IsChildOf(target.root))
        {
            return from + toCam.normalized * Mathf.Max(hit.distance - obstructionPadding, 0.3f);
        }
        return desired;
    }

    private void OnDisable()
    {
        if (chasing) IsChasing = false;
    }

    private Vector3 LookPoint() => target.position + Vector3.up * lookHeight;

    private static Vector3 Flat(Vector3 v)
    {
        v.y = 0f;
        return v.sqrMagnitude > 1e-6f ? v.normalized : Vector3.forward;
    }
}
