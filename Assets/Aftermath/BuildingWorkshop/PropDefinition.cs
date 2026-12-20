using System;
using System.Collections.Generic;
using UnityEngine;
using Aftermath.Buildings;

namespace Aftermath.BuildingWorkshop
{
    [CreateAssetMenu(menuName="Aftermath/Prop definition")]
    public sealed class PropDefinition : ScriptableObject
    {
        public enum Placement { Furniture, Wall, Surface, Ceiling }
        public Placement placement;
        public string category="Furniture";
        public GameObject model;
        [Tooltip("Optional models with the same origin, footprint and attachment layout. Includes the main model in the draw.")]
        public List<GameObject> familyModels=new List<GameObject>();
        public Vector3 offset, rotation, scale=Vector3.one;
        [Tooltip("The logical piece supplies blocking behaviour for every occupied floor cell.")]
        public BuildingPiece logicalPiece;
        [Tooltip("Additional occupied tiles relative to the placement cell. +Y is forward.")]
        public List<Vector2Int> extraCells=new List<Vector2Int>();
        public List<MaterialOption> finishes=new List<MaterialOption>();
        public List<Socket> sockets=new List<Socket>();
        public List<Anchor> interactions=new List<Anchor>();
        public List<string> functionalTags=new List<string>();
        [Tooltip("Potential items only. No inventory or loot rolls are created.")]
        public List<string> potentialLoot=new List<string>();
        [HideInInspector] public GameObject published;
        [Serializable] public class Anchor
        {
            public string label="Point";
            public Vector3 position,rotation;
        }
        [Serializable] public sealed class Socket : Anchor
        {
            [Range(0,1)] public float probability=1;
            [Range(0,180)] public float yawJitter;
            public List<Option> choices=new List<Option>();
        }
        [Serializable] public sealed class Option
        {
            public PropDefinition prop;
            [Min(0)] public int weight=1;
        }
        [Serializable] public sealed class MaterialOption
        {
            public Material original;
            public List<Material> variants=new List<Material>();
        }
        public static Vector2Int Turn(Vector2Int cell,int turns){
            for(int i=0;i<(turns&3);i++)cell=new Vector2Int(cell.y,-cell.x);
            return cell;
        }
        public string ValidateGraph(){
            return Check(new HashSet<PropDefinition>(),0);
        }
        string Check(HashSet<PropDefinition> path,int depth){
            if(!path.Add(this))return "Circular attachment at "+name;
            if(depth>6)return "More than six attachment levels at "+name;
            if(!model||model.GetComponentInChildren<PropInstance>(true))return name+" needs an original model asset, not a published wrapper.";
            foreach(var variant in familyModels)
                if(variant&&variant.GetComponentInChildren<PropInstance>(true))return "Family models must be original assets.";
            if(scale.x<=0||scale.y<=0||scale.z<=0)return name+" needs positive scale.";
            if(placement==Placement.Furniture&&(!logicalPiece||logicalPiece.layer!=BuildingLayer.Props))
                return name+" needs a logical Props piece.";
            var cells=new HashSet<Vector2Int>{Vector2Int.zero};
            foreach(var cell in extraCells)if(!cells.Add(cell))return name+" has a repeated footprint cell.";
            foreach(var socket in sockets){
                if(socket==null)return "Missing socket in "+name;
                foreach(var option in socket.choices){
                    if(option==null||!option.prop||option.weight<=0)continue;
                    var error=option.prop.Check(path,depth+1);
                    if(error!=null)return error;
                }
            }
            path.Remove(this);
            return null;
        }
    }
}
