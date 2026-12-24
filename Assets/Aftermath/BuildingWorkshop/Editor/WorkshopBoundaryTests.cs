using System;
using System.Collections.Generic;
using Aftermath.Buildings;
using Aftermath.Prototype;
using UnityEngine;
using Object=UnityEngine.Object;

namespace Aftermath.BuildingWorkshop.Editor
{
    internal static class WorkshopBoundaryTests
    {
        static void Check(bool value,string message){if(!value)throw new InvalidOperationException("Boundary: "+message);}
        static void NavigationTests(UrbanWorldProfile profile,SandboxSettings preset){
            var chunk=new UrbanChunk(7,Vector2Int.zero);
            var a=new Vector2Int(10,10);var b=a+Vector2Int.right;
            chunk.plots.Add(new UrbanPlot{id=0,kind=BuildingKind.House,front=a,away=Vector2Int.up,right=Vector2Int.right,width=1,depth=1,door=a,interior=a,exit=a,min=a,max=a});
            var town=Town.FromGeometry(preset,chunk);
            int before=chunk.LayoutHash();
            Check(town.CanTraverse(a,b),"Unfenced edge blocked");
            BoundaryTraversal.Block(chunk.boundaryEdges,UrbanChunk.Size,UrbanChunk.Size,a,b);
            Check(town.Walk(a.x,a.y)&&town.Walk(b.x,b.y),"Fence consumed a whole tile");
            Check(!town.CanTraverse(a,b)&&!town.CanTraverse(b,a),"Fence not mirrored");
            Check(!town.CanTraverse(a,b+Vector2Int.up),"Diagonal escaped through a fence");
            Check(chunk.LayoutHash()!=before,"Fence missing from layout hash");
            var path=new List<Vector2>();var nav=new Navigation(town);
            Check(nav.Find(Town.Center(a),b,path)&&path.Count>=3,"A* did not route around fence");
            var previous=a;foreach(var point in path){var cell=Town.Cell(point);Check(town.CanTraverse(previous,cell),"A* crossed a fence");previous=cell;}
            var baked=UrbanBakedChunk.Capture(chunk,profile);
            try{
                var restored=baked.Restore();Check(restored.LayoutHash()==chunk.LayoutHash(),"Baked fence hash changed");
                Check(BoundaryTraversal.Blocked(restored.boundaryEdges,UrbanChunk.Size,UrbanChunk.Size,a,b),"Baked fence lost");
            }finally{Object.DestroyImmediate(baked);}
            BoundaryTraversal.Clear(chunk.boundaryEdges,UrbanChunk.Size,UrbanChunk.Size,a,b);
            Check(!BoundaryTraversal.Blocked(chunk.boundaryEdges,UrbanChunk.Size,UrbanChunk.Size,b,a),"Cleared edge remained blocked in reverse");
            Check(chunk.LayoutHash()==before&&town.CanTraverse(a,b),"Empty masks changed legacy hash");
        }
        static void LayoutTests(){
            var t=ScriptableObject.CreateInstance<BuildingTemplate>();
            var style=ScriptableObject.CreateInstance<BoundaryStyle>();
            var floor=ScriptableObject.CreateInstance<BuildingPiece>();
            var door=ScriptableObject.CreateInstance<BuildingPiece>();
            var model=new GameObject("Boundary test model");
            try{
                floor.layer=BuildingLayer.Floor;door.layer=BuildingLayer.Structure;door.isDoor=true;
                style.panel=style.twoMetrePanel=style.post=style.gateLeaf=style.bollard=model;
                t.width=t.height=4;t.frontage=Frontage.South;t.accessCell=new Vector2Int(1,0);t.entranceCell=new Vector2Int(1,1);t.allowRearExpansion=false;
                for(int y=1;y<4;y++)for(int x=0;x<4;x++)t.placements.Add(new BuildingPlacement{x=x,y=y,piece=floor});
                t.placements.Add(new BuildingPlacement{x=1,y=1,piece=door});
                Check(DesignerPlotPacker.IsSpawnable(t),"Fixture is not spawnable");
                var gate=new BuildingBoundary{x=1,y=0,style=style,kind=BoundaryKind.Gate};
                t.boundaries.Add(gate);
                Check(!DesignerPlotPacker.IsSpawnable(t),"Closed gate sealed road access");
                gate.open=true;Check(DesignerPlotPacker.IsSpawnable(t),"Open gate blocked road access");
                t.boundaries.Add(new BuildingBoundary{x=1,y=0,style=style});
                Check(BuildingBoundary.Validate(t.boundaries,4,4)!=null,"Overlapping module accepted");
                t.boundaries.RemoveAt(1);
                var longPanel=new BuildingBoundary{x=0,y=2,style=style,span=2};
                t.boundaries.Add(longPanel);
                Check(BuildingBoundary.Validate(t.boundaries,4,4)==null,"Native internal 2 m panel rejected");
                longPanel.y=4;Check(BuildingBoundary.Validate(t.boundaries,4,4)==null,"Shared border rejected native 2 m panel");
                t.boundaries.RemoveAt(1);
                // Test the exact authored cell transform on all plot/template orientations.
                foreach(Frontage frontage in Enum.GetValues(typeof(Frontage))){
                    t.frontage=frontage;
                    foreach(var away in new[]{Vector2Int.up,Vector2Int.right,Vector2Int.down,Vector2Int.left}){
                        var plot=new UrbanPlot{front=new Vector2Int(40,50),away=away,right=new Vector2Int(away.y,-away.x)};
                        UrbanBuildingVisuals.Pose(plot,t,out var pos,out var rot);
                        var fence=new BuildingBoundary{x=1,y=2,vertical=true,style=style};
                        fence.Cells(0,out var a,out var b);
                        var wa=UrbanSurfaceConnections.WorldCell(plot,t,a.x,a.y);var wb=UrbanSurfaceConnections.WorldCell(plot,t,b.x,b.y);
                        var centre=pos+rot*new Vector3(fence.x,fence.y+.5f,0);
                        Check(Vector2.Distance((Vector2)centre,(Town.Center(wa)+Town.Center(wb))*.5f)<.001f,"Visual and navigation rotation disagree");
                        var mask=new byte[UrbanChunk.Count];BoundaryTraversal.Block(mask,UrbanChunk.Size,UrbanChunk.Size,wa,wb);
                        Check(BoundaryTraversal.Blocked(mask,UrbanChunk.Size,UrbanChunk.Size,wa,wb),"Rotated edge not blocked");
                    }
                }
                foreach(bool vertical in new[]{false,true})foreach(int offset in new[]{0,1})foreach(bool native in new[]{false,true}){
                    style.panel=native?model:null;
                    var fence=new BuildingBoundary{x=1,y=1,span=2,style=style,vertical=vertical};
                    var point=fence.Start+fence.Direction*offset;
                    var replacement=new BuildingBoundary{x=point.x,y=point.y,vertical=vertical,style=style,kind=BoundaryKind.Gate,open=true};
                    var list=new List<BuildingBoundary>{fence};
                    Check(BuildingBoundary.ReplaceWithGate(list,replacement)==null,"Gate replacement failed");
                    Check(list.Count==2&&list[0].span==1&&list[0].Start==fence.Start+fence.Direction*(1-offset),"Incorrect residual fence edge");
                    Check(list[0].style==fence.style&&list[0].Blocks&&!replacement.Blocks,"Fence/gate traversal changed");
                    Check(list[0].Model==model&&Mathf.Approximately(list[0].ModelScale.x,native?1:.5f),"Incorrect 1 m replacement model scale");
                    Check(BuildingBoundary.Validate(list,4,4)==null,"Gate replacement failed validation");
                    var testDesign=ScriptableObject.CreateInstance<WorkshopDesign>();
                    try{
                        testDesign.boundaries=list;
                        var parts=new List<WorkshopBoundaryModels.Part>(WorkshopBoundaryModels.Parts(testDesign));
                        Check(parts.FindAll(p=>!p.post).Count==2,"Replaced panel still rendered");
                        Check(parts.FindAll(p=>p.post).Count==3,"Gate split did not share middle post");
                        Check(Mathf.Approximately(parts[0].scale.x,native?1:.5f),"Preview/bake scale differs from residual panel");
                    }finally{Object.DestroyImmediate(testDesign);}
                }
                style.panel=model;
                var design=ScriptableObject.CreateInstance<WorkshopDesign>();
                try{
                    design.boundaries.Add(new BuildingBoundary{x=0,y=0,style=style});
                    design.boundaries.Add(new BuildingBoundary{x=1,y=0,style=style});
                    design.boundaries.Add(new BuildingBoundary{x=2,y=0,style=style,vertical=true});
                    var parts=new List<WorkshopBoundaryModels.Part>(WorkshopBoundaryModels.Parts(design));
                    Check(parts.FindAll(p=>p.post).Count==4,"Shared corner/straight post duplicated");
                    Check(parts.FindAll(p=>!p.post).Count==3,"Panel missing");
                    Check(Quaternion.Angle(parts[0].rotation,Quaternion.Euler(-180,0,0))<.1f,"Imported panel correction missing");
                    foreach(int index in new[]{0,2}){
                        var originalPanel=design.boundaries[index];
                        var reversed=originalPanel.Copy();reversed.flipDirection=true;
                        Check(!BuildingBoundary.Same(originalPanel,reversed)&&reversed.Copy().flipDirection,"Flip lost during editing");
                        design.boundaries[index]=reversed;
                        var turned=new List<WorkshopBoundaryModels.Part>(WorkshopBoundaryModels.Parts(design));
                        Check(turned.Count==parts.Count,"Flip changed module count");
                        for(int k=0;k<parts.Count;k++){
                            var beforePart=parts[k];var afterPart=turned[k];
                            Check(beforePart.position==afterPart.position&&beforePart.scale==afterPart.scale&&beforePart.blocks==afterPart.blocks,"Flip changed anchor, scale or blocking");
                            bool changed=!beforePart.post&&beforePart.a==originalPanel.Start;
                            Check(Mathf.Abs(Quaternion.Angle(beforePart.rotation,afterPart.rotation)-(changed?180:0))<.1f,"Flip rotated the wrong part");
                        }
                        design.boundaries[index]=originalPanel;
                    }
                    style.modelRotationX=0;
                    parts=new List<WorkshopBoundaryModels.Part>(WorkshopBoundaryModels.Parts(design));
                    Check(Quaternion.Angle(parts[0].rotation,Quaternion.Euler(-90,0,0))<.1f,"Unity Y-up override ignored");
                }finally{Object.DestroyImmediate(design);}
            }finally{Object.DestroyImmediate(model);Object.DestroyImmediate(style);Object.DestroyImmediate(t);Object.DestroyImmediate(floor);Object.DestroyImmediate(door);}
        }
        static void WallOverlapTests(){
            var fenceTemplate=ScriptableObject.CreateInstance<BuildingTemplate>();
            var wallTemplate=ScriptableObject.CreateInstance<BuildingTemplate>();
            var style=ScriptableObject.CreateInstance<BoundaryStyle>();
            var fenceRoot=new GameObject("Fence fixture");
            var wallRoot=new GameObject("Wall fixture");
            var grid=new GameObject("World fixture");
            var panelModel=new GameObject("Panel fixture");
            var owned=new List<Object>();
            try{
                WorkshopBuilding Setup(BuildingTemplate t,GameObject root){
                    t.width=t.height=4;t.frontage=Frontage.South;t.visualPrefab=root;
                    var m=root.AddComponent<WorkshopBuilding>();
                    m.plotSize=new Vector2Int(4,4);m.entrance=root.transform;
                    m.storeys=new[]{new WorkshopStorey()};
                    return m;
                }
                var fence=Setup(fenceTemplate,fenceRoot);
                var wall=Setup(wallTemplate,wallRoot);
                style.twoMetrePanel=style.post=panelModel;style.panel=null;
                fenceTemplate.boundaries.Add(new BuildingBoundary{x=4,y=0,vertical=true,style=style});
                fenceTemplate.boundaries.Add(new BuildingBoundary{x=4,y=1,vertical=true,style=style,span=2});
                fence.bakedBoundaries=fenceTemplate.boundaries.ToArray();
                var parts=new List<WorkshopBuilding.BoundaryVisual>();
                void Part(string name,int a,int b,bool post){
                    var visual=new GameObject(name);visual.transform.SetParent(fenceRoot.transform,false);
                    visual.transform.localPosition=new Vector3(4,(a+b)*.5f,0);
                    parts.Add(new WorkshopBuilding.BoundaryVisual{a=new Vector2Int(4,a),b=new Vector2Int(4,b),post=post,blocks=!post,visual=visual});
                }
                Part("Covered panel",0,1,false);Part("Half panel",1,3,false);
                Part("Post 0",0,0,true);Part("Post 1",1,1,true);Part("Post 3",3,3,true);
                fence.boundaryVisuals=parts.ToArray();
                wall.storeys[0].walls.Add(new WorkshopWall{x=0,y=0,vertical=true});
                wall.storeys[0].walls.Add(new WorkshopWall{x=0,y=1,vertical=true});
                var chunk=new UrbanChunk(7,Vector2Int.zero);
                chunk.plots.Add(new UrbanPlot{id=0,front=new Vector2Int(10,10),away=Vector2Int.up,right=Vector2Int.right,template=fenceTemplate});
                chunk.plots.Add(new UrbanPlot{id=1,front=new Vector2Int(14,10),away=Vector2Int.up,right=Vector2Int.right,template=wallTemplate});
                new UrbanBuildingVisuals(chunk,grid.transform,owned);
                var baked=grid.transform.Find("3D buildings").GetChild(0);
                Check(!baked.Find("Covered panel").gameObject.activeSelf,"Wall did not replace fence panel");
                Check(!baked.Find("Post 0").gameObject.activeSelf&&!baked.Find("Post 1").gameObject.activeSelf,"Wall left orphaned posts");
                var half=baked.Find("Shared Fence");
                Check(half!=null&&half.gameObject.activeSelf&&Mathf.Approximately(half.localScale.x,.5f)&&Mathf.Approximately(half.localPosition.y,2.5f),"Partial overlap lost the remaining metre");
                int postCount=0;
                foreach(Transform child in baked)if(child.gameObject.activeSelf&&child.name=="Shared fence post")postCount++;
                Check(postCount==2,"Surviving fence lost its end post");
            }finally{
                Object.DestroyImmediate(grid);Object.DestroyImmediate(panelModel);Object.DestroyImmediate(fenceRoot);Object.DestroyImmediate(wallRoot);
                foreach(var item in owned)if(item)Object.DestroyImmediate(item);
                Object.DestroyImmediate(fenceTemplate);Object.DestroyImmediate(wallTemplate);Object.DestroyImmediate(style);
            }
        }
        static void ExpansionTests(){
            var left=ScriptableObject.CreateInstance<BuildingTemplate>();var right=ScriptableObject.CreateInstance<BuildingTemplate>();
            var style=ScriptableObject.CreateInstance<BoundaryStyle>();var model=new GameObject("Expansion fixture");
            try{
                style.panel=style.twoMetrePanel=style.gateLeaf=model;
                left.width=right.width=4;left.height=right.height=4;
                left.frontage=right.frontage=Frontage.South;
                left.boundaries.Add(new BuildingBoundary{x=4,y=2,vertical=true,span=2,style=style});
                left.boundaries.Add(new BuildingBoundary{x=2,y=4,span=2,style=style});
                right.boundaries.Add(new BuildingBoundary{x=0,y=2,vertical=true,span=2,style=style});
                right.boundaries.Add(new BuildingBoundary{x=0,y=4,vertical=true,kind=BoundaryKind.Gate,open=true,style=style});
                // Gate sits on the authored final metre, not beyond the plot.
                right.boundaries[0].span=1;right.boundaries[1].y=3;
                var chunk=new UrbanChunk(9,Vector2Int.zero);
                chunk.plots.Add(new UrbanPlot{id=0,front=new Vector2Int(10,10),away=Vector2Int.up,right=Vector2Int.right,width=6,depth=6,template=left});
                chunk.plots.Add(new UrbanPlot{id=1,front=new Vector2Int(16,10),away=Vector2Int.up,right=Vector2Int.right,width=4,depth=6,template=right});
                var plan=UrbanBuildingVisuals.PlanBoundaries(chunk);
                for(int y=12;y<16;y++){
                    var a=new Vector2Int(16,y);var b=a+Vector2Int.up;
                    Check(plan.ContainsKey((a,b)),"Expanded shared fence has a gap");
                    Check(plan[(a,b)].source.kind==(y==13?BoundaryKind.Gate:BoundaryKind.Fence),"Shared gate ownership changed");
                }
                Check(!plan.ContainsKey((new Vector2Int(14,12),new Vector2Int(14,13))),"Old boundary retained");
                Check(plan.ContainsKey((new Vector2Int(15,16),new Vector2Int(16,16))),"Rear fence failed to extend laterally");
                // A boundary originally left open must not acquire a fence.
                Check(!plan.ContainsKey((new Vector2Int(10,10),new Vector2Int(10,11))),"Open side acquired a fence");
                foreach(Frontage frontage in Enum.GetValues(typeof(Frontage)))
                foreach(bool mirrored in new[]{false,true})
                foreach(var away in new[]{Vector2Int.up,Vector2Int.right,Vector2Int.down,Vector2Int.left}){
                    left.frontage=frontage;
                    var test=new UrbanChunk(11,Vector2Int.zero);
                    var plot=new UrbanPlot{id=0,front=new Vector2Int(40,40),away=away,right=new Vector2Int(away.y,-away.x),width=4,depth=4,template=left,mirrored=mirrored};
                    test.plots.Add(plot);
                    var edges=UrbanBuildingVisuals.PlanBoundaries(test);
                    UrbanBuildingVisuals.Pose(plot,left,out var position,out var rotation,out var scale);
                    foreach(var item in left.boundaries)for(int offset=0;offset<item.span;offset++){
                        var local=item.Start+item.Direction*offset;
                        Vector2Int Vertex(Vector2Int at){
                            var point=position+rotation*Vector3.Scale(new Vector3(at.x,at.y,0),scale);
                            return new Vector2Int(Mathf.RoundToInt(point.x),Mathf.RoundToInt(point.y));
                        }
                        var a=Vertex(local);var b=Vertex(local+item.Direction);
                        Check(edges.ContainsKey((a,b))||edges.ContainsKey((b,a)),"Expanded fence planner disagrees with mirrored pose");
                    }
                }
            }finally{Object.DestroyImmediate(left);Object.DestroyImmediate(right);Object.DestroyImmediate(style);Object.DestroyImmediate(model);}
        }
        internal static void Run(UrbanWorldProfile profile,SandboxSettings preset){
            LayoutTests();ExpansionTests();WallOverlapTests();NavigationTests(profile,preset);
            Debug.Log("Boundary checks passed: shared posts, authored modules, blocked/open frontage, 16 orientations, diagonal movement, A* detour and baked round-trip.");
        }
    }
}
