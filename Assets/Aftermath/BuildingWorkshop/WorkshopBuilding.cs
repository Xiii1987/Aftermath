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
        [Serializable] public struct BoundaryVisual
        {
            public Vector2Int a,b;
            public bool post,bollard,blocks;
            public GameObject visual;
        }
        public BoundaryVisual[] boundaryVisuals;
        public Aftermath.Buildings.BuildingBoundary[] bakedBoundaries;
        public Vector2Int plotSize;
        public int geometryVersion;
        // Optional separately authored roof. Old baked assets have no roof; the world view supplies a shared fallback.
        public GameObject roof;
        // Authoring snapshot, serialized in the same prefab. Upper storeys are visual only.
        public WorkshopStorey[] storeys;
        public float storeyHeight;
        public Vector2Int[] visualPropCells;
        public Transform entrance;
        public Attachment[] attachments;

        [Serializable] public struct PaletteBinding {
            public Renderer target;
            public int slot;
            public Material[] choices;
            public Color[] tints;
        }
        public System.Collections.Generic.List<PaletteBinding> paletteBindings=new System.Collections.Generic.List<PaletteBinding>();
        public void Bind(Renderer target,int slot,Material original,ShopFront front,Func<ShopPalette,Material> resolve){
            if(!(front?.palettes?.Count>0))return;
            var choices=new Material[front.palettes.Count+1];
            choices[0]=original;
            for(int i=1;i<choices.Length;i++)choices[i]=resolve(front.palettes[i-1]);
            paletteBindings.Add(new PaletteBinding{target=target,slot=slot,choices=choices});
        }
        public static MaterialPropertyBlock Tint(Material material,Color tint,MaterialPropertyBlock block=null){
            block??=new MaterialPropertyBlock();
            tint.a=1; // Colour variation must preserve the leaf opacity.
            if(material&&material.HasProperty("_BaseColor"))block.SetColor("_BaseColor",material.GetColor("_BaseColor")*tint);
            if(material&&material.HasProperty("_Color"))block.SetColor("_Color",material.GetColor("_Color")*tint);
            return block;
        }
        public static int PaletteRoll(int seed)=>new System.Random(unchecked(seed*397^0x571ca)).Next();
        public void Dress(int roll){
            if(paletteBindings==null)return;
            foreach(var binding in paletteBindings){
                if(!binding.target||binding.choices==null||binding.choices.Length==0)continue;
                var slots=binding.target.sharedMaterials;
                if(binding.slot<0||binding.slot>=slots.Length)continue;
                int choice=roll%binding.choices.Length;
                slots[binding.slot]=binding.choices[choice];
                binding.target.sharedMaterials=slots;
                if(binding.tints!=null&&binding.tints.Length==binding.choices.Length){
                    var block=new MaterialPropertyBlock();
                    binding.target.GetPropertyBlock(block,binding.slot);
                    binding.target.SetPropertyBlock(Tint(slots[binding.slot],binding.tints[choice],block),binding.slot);
                }
            }
        }
    }
}
