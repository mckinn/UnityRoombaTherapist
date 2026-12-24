using UnityEngine;

/// <summary>
/// The Glade's "exit to nowhere" beyond the forest (decided 2026-12-18): a trigger
/// volume that only logs when the Roomba reaches it. No game event yet - this exists
/// so layout testing can tell whether a route through the forest was found.
/// Placed by GladeLayoutBuilder (Tools > Glade > Build Glade).
/// </summary>
[RequireComponent(typeof(Collider))]
public class GladeExitTrigger : MonoBehaviour
{
    private void Reset()
    {
        GetComponent<Collider>().isTrigger = true;
    }

    private void OnTriggerEnter(Collider other)
    {
        // The Roomba is the object carrying CollisionController.
        if (other.GetComponentInParent<CollisionController>() != null)
        {
            Debug.Log($"GladeExitTrigger: forest exited by '{other.attachedRigidbody?.name ?? other.name}' " +
                      $"at {Time.time:F1} s");
        }
    }
}
