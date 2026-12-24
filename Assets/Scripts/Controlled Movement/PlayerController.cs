using UnityEngine;
using UnityEngine.InputSystem;

/// <summary>
/// Free planar (X/Z) movement. Move() takes a world-space direction directly -
/// no turn-then-thrust coupling - so player input and the Journey system can
/// drive the same Rigidbody through the same primitive.
///
/// This is a pure motor: it does not read input and does not decide when to
/// move. JourneyCalculator is the single authority that decides, each frame,
/// whether to call Move() with an autonomous Journey direction or a manual
/// fallback direction - never both, and never through two independent magic
/// methods competing for the same frame.
///
/// Orientation is a side effect of movement, not a control input: whenever the
/// Roomba moves, its body rotates to face the direction it's moving in. Since
/// 2026-12-23 that rotation is gradual - at most maxRotationRate degrees per
/// second - rather than an instant snap, while the movement itself still goes
/// in the new direction immediately (paths, arrival and stuck timing unchanged).
/// Face() rotates in place without moving (chase-camera tank driving).
///
/// Jump() is a separate, decoupled vertical impulse. It's callable by player
/// input (spacebar) or by other logic (e.g. a collision-triggered "jump for
/// joy" Behavior) - it has no relationship to planar movement.
///
/// Spacebar jump is suppressed while a UI text field has keyboard focus (see
/// suppressJumpWhileTextFieldFocused) - added 2026-09-17 because Unity's new
/// Input System reads raw keyboard state regardless of UI focus, so typing a
/// space into the therapist chat box was triggering a jump on every word.
/// The focus check itself now lives in the shared InputFocusUtility (moved
/// 2026-09-18, Pause_Redesign_Implementation_Plan.md section 5.6) since
/// JourneyCalculator's arrow-key reading needed the identical check.
/// </summary>
[RequireComponent(typeof(Rigidbody))]
public class PlayerController : MonoBehaviour
{
    [Tooltip("Planar movement speed (units/sec).")]
    public float speed = 5.0f;

    [Tooltip("Upward velocity applied by a jump impulse.")]
    public float jumpForce = 5.0f;

    [Tooltip("When enabled (default), pressing Space will NOT trigger a jump while a UI text field (e.g. the therapist chat input) currently has keyboard focus. Turn off to restore the old behavior of jumping on Space regardless of focus.")]
    [SerializeField] private bool suppressJumpWhileTextFieldFocused = true;

    [Tooltip("Supplies the CoverageGrid this planner operates on.")]
    [SerializeField] private ArenaCoverageController arenaCoverageController;

    [Tooltip("Maximum body rotation speed, degrees per second. Move() and Face() rotate the Roomba toward the wanted direction at no more than this rate instead of snapping; movement itself still goes in the new direction immediately. A quick 180 at 360 deg/s takes half a second; very high values approach the old instant snap.")]
    [SerializeField] private float maxRotationRate = 360f;

    private Rigidbody rb;

    private void Awake()
    {
        rb = GetComponent<Rigidbody>();
        if (rb == null) Debug.LogWarning("PlayerController needs a Rigidbody.");
    }

    private void Update()
    {
        if (Keyboard.current.spaceKey.wasPressedThisFrame)
        {
            if (suppressJumpWhileTextFieldFocused && InputFocusUtility.IsTextFieldFocused())
            {
                return;
            }
            Jump();
        }
    }

    /// <summary>
    /// Moves directly along a world-space direction (X/Z plane only - the Y
    /// component is ignored; use Jump() for vertical motion). Direction does
    /// not need to be pre-normalized. Snaps facing to match.
    ///
    /// Callable by player input or by the Journey/Behavior system - same
    /// primitive either way, no player-vs-NPC branching inside this method.
    /// </summary>
    public void Move(Vector3 direction, float? speedOverride = null)
    {
        direction.y = 0f;
        if (direction.sqrMagnitude < 0.0001f)
        {
            return;
        }
        direction.Normalize();

        float effectiveSpeed = (speedOverride ?? 1f) * speed;
        Vector3 movement = direction * effectiveSpeed * Time.fixedDeltaTime;
        rb.MovePosition(rb.position + movement);

        RotateToward(direction);
        
        // trying to get journeys to mark cells as traversed.
        CoverageGrid grid = arenaCoverageController.Grid;
        Vector2Int currentCell = grid.WorldToCell(transform.position);
        grid.MarkVisited(currentCell);
    }

    /// <summary>
    /// Rotates in place toward a world-space direction (X/Z plane), without
    /// moving - at most maxRotationRate degrees per second, like Move(). Used
    /// by JourneyCalculator for chase-camera tank driving (Left/Right/Down
    /// rotate the Roomba on the spot). Added 2026-12-23.
    /// </summary>
    public void Face(Vector3 direction)
    {
        direction.y = 0f;
        if (direction.sqrMagnitude < 0.0001f)
        {
            return;
        }
        RotateToward(direction.normalized);
    }

    /// <summary>
    /// The single place body rotation happens: steps the Rigidbody's facing
    /// toward the wanted direction by no more than maxRotationRate this tick.
    /// </summary>
    private void RotateToward(Vector3 direction)
    {
        Quaternion wanted = Quaternion.LookRotation(direction, Vector3.up);
        rb.MoveRotation(Quaternion.RotateTowards(rb.rotation, wanted, maxRotationRate * Time.fixedDeltaTime));
    }

    /// <summary>
    /// Applies a vertical impulse. Callable by player input (spacebar) or by
    /// other game logic (e.g. collision/Behavior code triggering a reaction)
    /// with an explicit force; defaults to jumpForce if none is given.
    /// </summary>
    public void Jump(float force = -1f)
    {
        if (force < 0f) force = jumpForce;
        rb.AddForce(Vector3.up * force, ForceMode.VelocityChange);
    }

    /// <summary>
    /// Moves directly to an absolute world position (X/Z only - the Y
    /// component is ignored, current height is preserved; use Jump() for
    /// vertical motion). Unlike Move(), does not change facing - a caller
    /// driving a positional pattern is responsible for orientation if it
    /// wants any.
    ///
    /// Separate primitive from Move() on purpose: Move() is "go this
    /// direction at this speed" (Journey/keyboard); MoveTo() is "be at this
    /// exact place right now". No current caller uses MoveTo() - it was
    /// written for the since-removed BehaviorController pattern renderer
    /// (removed 2026-09-11, Movement_Concurrency_Plan.md section 4 item 4)
    /// - but it's kept as a general-purpose primitive on the single shared
    /// motor rather than deleted, in case a future feature needs the same
    /// "be at this exact place right now" shape.
    /// </summary>
    public void MoveTo(Vector3 worldPosition)
    {
        worldPosition.y = rb.position.y;
        rb.MovePosition(worldPosition);
    }
}
