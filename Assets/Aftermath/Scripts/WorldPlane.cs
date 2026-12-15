using UnityEngine;

namespace Aftermath.Prototype
{
    /// <summary>Simulation coordinates remain XY; Unity ground is XZ.</summary>
    public static class WorldPlane
    {
        public static readonly Quaternion GridRotation = Quaternion.Euler(90f, 0f, 0f);
        public const float MarkerHeight = .02f;
        // The rotated XY tile grid maps positive local Z to negative world Y.
        public const float TerrainLocalZ = .006f; // 6 mm below the building datum
        // Sorting order is independent of physical depth. Keep legacy overlay
        // precedence in a millimetre-scale envelope instead of centimetres.
        public const float OverlayDepthStep = .00025f;
        public static float GroundOverlayLocalZ(int order)
        {
            // Ground and authored ground share exactly the same plane.
            if(order<=-20)return TerrainLocalZ;
            int elevationOrder=order>=-14&&order<=-12?order-5:order;
            return TerrainLocalZ-(elevationOrder+20)*OverlayDepthStep;
        }
        public static Vector3 ToWorld(Vector2 point, float height = 0f) => new Vector3(point.x, height, point.y);
        public static Vector2 ToLogical(Vector3 point) => new Vector2(point.x, point.z);
        public static Vector2 Forward(float yaw)
        {
            float radians = yaw * Mathf.Deg2Rad;
            return new Vector2(Mathf.Sin(radians), Mathf.Cos(radians));
        }
    }
}
