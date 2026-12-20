using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

namespace Aftermath.BuildingWorkshop.Editor
{
    internal static class WorkshopPropChecks
    {
        static void Require(bool ok,string reason){
            if(!ok)throw new InvalidOperationException(reason);
        }
        [MenuItem("Window/Aftermath Utilities/Diagnostics/Check props and shop signs")]
        internal static void Run(){
            var a=ScriptableObject.CreateInstance<PropDefinition>();
            var b=ScriptableObject.CreateInstance<PropDefinition>();
            var model=new GameObject("Test model"){hideFlags=HideFlags.HideAndDontSave};
            var root=new GameObject("Test root"){hideFlags=HideFlags.HideAndDontSave};
            try{
                a.model=b.model=model;
                a.placement=b.placement=PropDefinition.Placement.Surface;
                var point=new PropDefinition.Socket{position=Vector3.up};
                a.sockets.Add(point);
                point.choices.Add(new PropDefinition.Option{prop=b,weight=3});
                point.choices.Add(new PropDefinition.Option{prop=a,weight=0});
                Require(a.ValidateGraph()==null,"Valid socket rejected");
                var rng=new System.Random(7);
                point.probability=0;
                Require(!PropInstance.Pick(point,rng),"Empty socket spawned");
                point.probability=1;
                Require(PropInstance.Pick(point,rng)==b,"Guaranteed choice failed");
                var instance=root.AddComponent<PropInstance>();
                instance.definition=a;instance.visual=PropInstance.Model(a,root.transform);
                instance.Populate(42);
                Require(root.transform.childCount==2&&root.transform.GetChild(1).localPosition==Vector3.up,"Missing attached model");
                point.choices[1].weight=1;
                Require(a.ValidateGraph()!=null,"Cycle accepted");
                Require(PropDefinition.Turn(Vector2Int.up,1)==Vector2Int.right,"Clockwise footprint failed");
                var shop=new ShopFront{lettering=true};
                shop.endings.Add("Butchers");
                var used=new HashSet<string>();
                var first=ShopSign.Choose(shop,new System.Random(42),used);
                Require(first.EndsWith(" Butchers")&&first==ShopSign.Choose(shop,new System.Random(42),new HashSet<string>()),"Sign seed or ending failed");
                Require(first!=ShopSign.Choose(shop,new System.Random(42),used),"Name repeated before exhausting pool");
                var copy=shop.Copy();copy.endings.Clear();
                Require(shop.endings.Count==1&&ShopSign.Choose(copy,rng,used)==null,"Sign list alias or unrelated fallback");
                copy.fixedName="Dave's News";
                Require(ShopSign.Choose(copy,rng,used)==copy.fixedName,"Fixed name changed");
                Debug.Log("Aftermath prop and shop sign checks passed.");
            }finally{
                UnityEngine.Object.DestroyImmediate(root);UnityEngine.Object.DestroyImmediate(model);
                UnityEngine.Object.DestroyImmediate(a);UnityEngine.Object.DestroyImmediate(b);
            }
        }
    }
}
