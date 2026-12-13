using UnityEngine;

namespace Aftermath.Buildings
{
    public enum BuildingLayer { Ground, Floor, Structure, Props, Roof }
    // Matches WorldBuilder HousePlot.frontage (world +Y = north).
    public enum Frontage { North = 0, East = 1, South = 2, West = 3 }

    [CreateAssetMenu(menuName = "Aftermath/Building Piece", fileName = "NewBuildingPiece")]
    public sealed class BuildingPiece : ScriptableObject
    {
        public string displayName = "New piece";
        public BuildingLayer layer;
        public Color placeholderColor = Color.white;
        [Tooltip("Optional future artwork. The designer currently uses placeholder colors; regenerated prefabs use the sprite if assigned.")]
        public Sprite sprite;
        [Tooltip("Size in tiles, before rotation. The occupied footprint remains one cell in V1.")]
        public Vector2 visualSize = Vector2.one;
        public bool blocksMovement;
        public bool isDoor;
        [TextArea] public string notes;

        public string Label => string.IsNullOrWhiteSpace(displayName) ? name : displayName;
        public Vector2 SafeVisualSize => new Vector2(Mathf.Clamp(visualSize.x, .1f, 1f), Mathf.Clamp(visualSize.y, .1f, 1f));
    }
}
