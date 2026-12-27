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
        static void CheckVariation(){
            var groups=ScriptableObject.CreateInstance<WorkshopGroups>();
            var root=new GameObject("Workshop variation test"){hideFlags=HideFlags.HideAndDontSave};
            var shader=Shader.Find("Hidden/InternalErrorShader");
            var light=new Material(shader);
            var dark=new Material(shader);
            try{
                var terrace=new WorkshopGroups.Group{weight=1};
                var semis=new WorkshopGroups.Group{weight=3};
                groups.groups.Add(terrace);groups.groups.Add(semis);
                int preferred=0;
                for(int seed=0;seed<1000;seed++){
                    var choice=groups.Choose(seed,_=>true);
                    Require(choice==groups.Choose(seed,_=>true),"Group changed between street sides");
                    Require(groups.Choose(seed,g=>g==terrace)==terrace,"Ineligible group chosen");
                    if(choice==semis)preferred++;
                }
                Require(preferred>700&&preferred<800,"Relative group weights lost");
                var front=new ShopFront{ink=Color.black};
                var alternate=new ShopPalette{title="Dark fascia",ink=Color.white};
                alternate.parts[(int)FrontPart.Fascia]=dark;
                alternate.parts[(int)FrontPart.Pilaster]=light;
                front.palettes.Add(alternate);
                var building=root.AddComponent<WorkshopBuilding>();
                var renderer=root.AddComponent<MeshRenderer>();
                renderer.sharedMaterials=new[]{light,dark,light};
                building.Bind(renderer,0,light,front,p=>p.Resolve((int)FrontPart.Fascia,-1,light));
                building.Bind(renderer,1,dark,front,p=>p.Resolve((int)FrontPart.Pilaster,-1,dark));
                var sign=root.AddComponent<ShopSign>();sign.settings=front.Copy();
                for(int i=0;i<4;i++){
                    building.Dress(i);sign.paletteRoll=i;
                    var slots=renderer.sharedMaterials;
                    Require(slots[0]==(i%2==0?light:dark)&&slots[1]==(i%2==0?dark:light)&&slots[2]==light,
                        "Mixed roles or pooled palette leak");
                    Require(sign.LetterColour(0)==(i%2==0?Color.black:Color.white),"Ink and fascia separated");
                }
                sign.settings.palettes[0].parts[0]=light;
                Require(alternate.parts[0]==dark,"Shared source palette mutated");
                var pose=Matrix4x4.TRS(new Vector3(2,3,0),Quaternion.Euler(0,0,90),Vector3.one);
                var box=new Bounds(Vector3.zero,new Vector3(3,.5f,1));
                var target=new Vector3(2,4,0);
                foreach(var direction in new[]{Vector3.forward,new Vector3(-.4f,.6f,.5f).normalized}){
                    var ray=new Ray(target-direction*10,direction);
                    Require(WorkshopWindow.BoxDistance(ray,pose,box)<10,"Rotated prop footprint missed");
                    ray.origin+=Vector3.right*3;
                    Require(float.IsPositiveInfinity(WorkshopWindow.BoxDistance(ray,pose,box)),"False prop selection");
                }
            }finally{
                UnityEngine.Object.DestroyImmediate(root);UnityEngine.Object.DestroyImmediate(groups);
                UnityEngine.Object.DestroyImmediate(light);UnityEngine.Object.DestroyImmediate(dark);
            }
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
                CheckVariation();
                Debug.Log("Aftermath prop, group and shop sign checks passed.");
            }finally{
                UnityEngine.Object.DestroyImmediate(root);UnityEngine.Object.DestroyImmediate(model);
                UnityEngine.Object.DestroyImmediate(a);UnityEngine.Object.DestroyImmediate(b);
            }
        }
    }
}
