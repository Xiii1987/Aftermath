using UnityEngine;

namespace Aftermath.BuildingWorkshop.Editor
{
    // Editor-only catalogue. Buildings retain normal, independent WorkshopWall data.
    public sealed class OpeningStyleAsset : ScriptableObject
    {
        public int schema=1;
        public string stableId,displayName;
        public bool door;
        public int span;
        public float width,height,sill;
        public WorkshopOpeningStyle profile;
        public Material frame,insert;
        public WorkshopOpeningDetail detail=new WorkshopOpeningDetail();

        internal WorkshopOpenings.Preset Preset()=>new WorkshopOpenings.Preset(displayName,width,height,sill,span,profile);
        internal void CopyTo(WorkshopWall wall){
            wall.openingFrameMaterial=frame;
            wall.openingInsertMaterial=insert;
            wall.architecturalDetail=detail?.Copy()??new WorkshopOpeningDetail();
        }
    }
}
