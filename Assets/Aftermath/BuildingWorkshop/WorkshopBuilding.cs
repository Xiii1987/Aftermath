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
        public Transform entrance;
        public Attachment[] attachments;
    }
}
