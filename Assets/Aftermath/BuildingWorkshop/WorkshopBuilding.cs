using System;
using UnityEngine;
namespace Aftermath.BuildingWorkshop
{
    // Standalone metadata only. No simulation, navigation or runtime mesh generation.
    public sealed class WorkshopBuilding : MonoBehaviour
    {
        [Serializable] public struct Attachment
        {
            public string label,type;
            public Transform point;
        }
        public Vector2Int plotSize;
        public int geometryVersion;
        // Optional separately authored roof. Old baked assets have no roof; the world view supplies a shared fallback.
        public GameObject roof;
        public Vector2Int[] visualPropCells;
        public Transform entrance;
        public Attachment[] attachments;
    }
}
