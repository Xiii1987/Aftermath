using UnityEngine;

namespace Aftermath.Buildings
{
    // Imported models are in metres: local X along the fence, Y up, Z depth.
    // Panel/post/bollard pivots are bottom centre. Gate leaf pivot is bottom left hinge.
    [CreateAssetMenu(menuName="Aftermath/Boundary Style",fileName="Boundary Style")]
    public sealed class BoundaryStyle : ScriptableObject
    {
        public GameObject panel, twoMetrePanel, post, gateLeaf, bollard;
        [Tooltip("Local model correction after grid alignment. Use 0 for Unity Y-up models.")]
        [Range(-180,180)] public float modelRotationX=-90f;
        public bool usePosts=true; // Disable for continuous masonry walls.
        [Range(0,.25f)] public float hingeInset=.05f;
    }
}
