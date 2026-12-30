using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using Aftermath.Buildings;
using Aftermath.Prototype;
using Object=UnityEngine.Object;

namespace Aftermath.BuildingWorkshop.Editor
{
    internal static class WorkshopPipelineTests
    {
        static void Check(bool ok,string message){if(!ok)throw new InvalidOperationException(message);}
        static Vector2Int Normalize(BuildingTemplate t,Vector2Int p){
            switch(t.frontage){
                case Frontage.East:return new Vector2Int(p.y,t.width-1-p.x);
                case Frontage.North:return new Vector2Int(t.width-1-p.x,t.height-1-p.y);
                case Frontage.West:return new Vector2Int(t.height-1-p.y,p.x);
                default:return p;
            }
        }
        static void PoseTests()
        {
            var t=ScriptableObject.CreateInstance<BuildingTemplate>();t.width=7;t.height=11;
            try{
                foreach(Frontage frontage in Enum.GetValues(typeof(Frontage))){
                    t.frontage=frontage;
                    foreach(var away in new[]{Vector2Int.up,Vector2Int.right,Vector2Int.down,Vector2Int.left}){
                        var p=new UrbanPlot{front=new Vector2Int(60,80),away=away,right=new Vector2Int(away.y,-away.x)};
                        UrbanBuildingVisuals.Pose(p,t,out var pos,out var rot);
                        for(int y=0;y<t.height;y++)for(int x=0;x<t.width;x++){
                            var norm=Normalize(t,new Vector2Int(x,y));var expected=Town.Center(p.At(norm.x,norm.y));
                            var actual=pos+rot*new Vector3(x+.5f,y+.5f,0);
                            Check(Vector2.Distance(expected,(Vector2)actual)<.001f,"Prefab centre shifted: "+frontage+" / "+away);
                        }
                        foreach(var outside in new[]{new Vector2Int(-2,-1),new Vector2Int(t.width+1,t.height),new Vector2Int(0,-2)}){
                            var actual=pos+rot*new Vector3(outside.x+.5f,outside.y+.5f,0);
                            Check(Vector2.Distance(Town.Center(UrbanSurfaceConnections.WorldCell(p,t,outside.x,outside.y)),(Vector2)actual)<.001f,"External mask rotation shifted");
                        }
                        Check(Vector3.Distance(WorldPlane.GridRotation*(rot*Vector3.back),Vector3.up)<.001f,"Height axis is wrong");
                    }
                }
            }finally{Object.DestroyImmediate(t);}
        }

        static void ExportTests()
        {
            var d=ScriptableObject.CreateInstance<WorkshopDesign>();BuildingTemplate t=null;
            try{
                d.buildingName="Pipeline test";d.width=6;d.depth=8;d.roadFrontage=Frontage.South;d.roadAccessCell=new Vector2Int(2,0);
                for(int y=1;y<6;y++)for(int x=1;x<5;x++)d.floors.Add(new WorkshopFloor{x=x,y=y});
                for(int x=1;x<5;x++){
                    d.walls.Add(new WorkshopWall{x=x,y=1,kind=x==2?WallKind.Door:WallKind.Solid});
                    d.walls.Add(new WorkshopWall{x=x,y=6});
                }
                for(int y=1;y<6;y++){d.walls.Add(new WorkshopWall{x=1,y=y,vertical=true});d.walls.Add(new WorkshopWall{x=5,y=y,vertical=true});}
                d.hasEntrance=true;d.entranceX=2;d.entranceY=1;d.entranceOutside=WallFace.B;
                d.surfaceMask.Add(new BuildingSurfaceMaskCell{x=2,y=-1});d.uniquePerChunk=true;d.colonyEligible=false;
                t=WorkshopWorldLibrary.CreateDraft(d);
                Check(t.width==d.width&&t.height==d.depth&&t.surfaceMask.Count==1&&t.surfaceMask[0].y==-1,"Mask changed plot dimensions or was lost during publishing");
                Check(t.uniquePerChunk&&!t.colonyEligible,"World property flags lost during publishing");
                Check(DesignerPlotPacker.IsSpawnable(t),"Generated Workshop logical layout is not spawnable");
                Check(t.entranceCell==new Vector2Int(2,1)&&t.accessCell==new Vector2Int(2,0),"Entrance / access export shifted");
                Check(t.IsWalkable(2,1)&&!t.IsWalkable(1,1)&&t.IsWalkable(2,2),"Door, wall or interior exported incorrectly");
                Check(t.placements.Exists(p=>p.piece.layer==BuildingLayer.Roof),"Roof coverage missing");
                Object.DestroyImmediate(t);t=null;
                d.entranceOutside=WallFace.A;bool refused=false;
                try{t=WorkshopWorldLibrary.CreateDraft(d);}catch(InvalidOperationException){refused=true;}
                Check(refused,"Invalid entrance facing inside was accepted");
            }finally{if(t!=null)Object.DestroyImmediate(t);Object.DestroyImmediate(d);}
        }

        [MenuItem("Aftermath/Checks/Workshop republish materials")]
        static void RunRepublishTests(){
            RepublishTests();
            Debug.Log("Workshop republish material and identity checks passed.");
        }

        static void RepublishTests(){
            string folder=WorkshopAssets.Root+"/PublishCheck_"+Guid.NewGuid().ToString("N");
            WorkshopAssets.Folder(folder);
            var d=ScriptableObject.CreateInstance<WorkshopDesign>();
            var t=ScriptableObject.CreateInstance<BuildingTemplate>();
            try{
                d.buildingName="Republish test";d.width=6;d.depth=8;d.roadFrontage=Frontage.South;d.roadAccessCell=new Vector2Int(2,0);
                d.placementWeight=19;WorkshopAssets.Defaults(d);
                for(int y=1;y<6;y++)for(int x=1;x<5;x++)d.floors.Add(new WorkshopFloor{x=x,y=y});
                for(int x=1;x<5;x++){
                    d.walls.Add(new WorkshopWall{x=x,y=1,kind=x==2?WallKind.Door:WallKind.Solid});
                    d.walls.Add(new WorkshopWall{x=x,y=6});
                }
                for(int y=1;y<6;y++){d.walls.Add(new WorkshopWall{x=1,y=y,vertical=true});d.walls.Add(new WorkshopWall{x=5,y=y,vertical=true});}
                d.hasEntrance=true;d.entranceX=2;d.entranceY=1;d.entranceOutside=WallFace.B;
                AssetDatabase.CreateAsset(t,folder+"/Template.asset");d.worldTemplate=t;
                AssetDatabase.CreateAsset(d,folder+"/Design.asset");
                var first=WorkshopAssets.Bake(d,false,folder,p=>WorkshopWorldLibrary.Publish(d,p));
                string path=AssetDatabase.GetAssetPath(first),guid=AssetDatabase.AssetPathToGUID(path);
                Mesh Shell(GameObject prefab)=>prefab.transform.Find("Static shell").GetComponent<MeshFilter>().sharedMesh;
                Check(AssetDatabase.TryGetGUIDAndLocalFileIdentifier(Shell(first),out string meshGuid,out long meshId),"First shell not persistent");
                var duplicateDesign=Object.Instantiate(d);duplicateDesign.worldTemplate=null;duplicateDesign.lastBakedPrefab=null;
                GameObject duplicate;
                try{duplicate=WorkshopAssets.Bake(duplicateDesign,false,folder);}finally{Object.DestroyImmediate(duplicateDesign);}
                string duplicatePath=AssetDatabase.GetAssetPath(duplicate);
                Check(duplicatePath!=path,"Independent design overwrote published prefab");
                // Recreate the legacy state: a newer bake exists but the world template points to the original.
                d.lastBakedPrefab=duplicate;d.exteriorThickness=.3f;
                // Introduce a real texture asset and reorder material buckets
                // during an overwrite, as a Workshop paint edit would.
                var texture=new Texture2D(2,2){name="Republish texture"};
                texture.SetPixels(new[]{Color.red,Color.green,Color.blue,Color.white});texture.Apply();
                AssetDatabase.CreateAsset(texture,folder+"/Texture.asset");
                var painted=new Material(d.brick){name="Republish painted material"};
                string textureProperty=painted.HasProperty("_BaseMap")?"_BaseMap":"_MainTex";
                Check(painted.HasProperty(textureProperty),"Test shader has no texture property");
                painted.SetTexture(textureProperty,texture);
                AssetDatabase.CreateAsset(painted,folder+"/Paint.mat");
                d.walls[0].faceA=painted;d.walls[1].faceA=d.frame;
                d.walls[0].faceB=d.glass;
                EditorUtility.SetDirty(d);AssetDatabase.SaveAssets();
                var updated=WorkshopAssets.Bake(d,false,folder,p=>WorkshopWorldLibrary.Publish(d,p));
                Check(AssetDatabase.AssetPathToGUID(AssetDatabase.GetAssetPath(updated))!=guid,"Republish reused the old prefab GUID");
                Check(AssetDatabase.TryGetGUIDAndLocalFileIdentifier(Shell(updated),out string nextMeshGuid,out long nextMeshId)&&nextMeshGuid!=meshGuid,"Republish reused the old mesh container");
                Check(d.worldTemplate==t&&t.visualPrefab==updated&&d.lastBakedPrefab==updated&&t.placementWeight==19,"Publication links or weight changed");
                Check(AssetDatabase.LoadAssetAtPath<GameObject>(duplicatePath)==null&&AssetDatabase.LoadAssetAtPath<GameObject>(path)==null,"Unreferenced old prefab was not retired");
                void VerifyShell(GameObject prefab){
                    using(var expected=WorkshopGeometry.Build(d,d.plaster)){
                        var renderer=prefab.transform.Find("Static shell").GetComponent<MeshRenderer>();
                        Check(WorkshopBakeFiles.SameMesh(expected.shell.mesh,Shell(prefab)),"Republished mesh partitions or UVs differ");
                        Check(System.Linq.Enumerable.SequenceEqual(expected.shell.materials,renderer.sharedMaterials),
                            "Republished materials are missing or in the wrong order");
                        Check(Array.Exists(renderer.sharedMaterials,m=>m==painted&&m.GetTexture(textureProperty)==texture),
                            "Published painted material lost its texture");
                    }
                }
                VerifyShell(updated);
                // Force a second republish with unchanged geometry and different paint.
                d.walls[0].faceA=d.frame;d.walls[1].faceA=painted;
                EditorUtility.SetDirty(d);AssetDatabase.SaveAssets();
                var previousGuid=AssetDatabase.AssetPathToGUID(AssetDatabase.GetAssetPath(updated));
                updated=WorkshopAssets.Bake(d,false,folder,p=>WorkshopWorldLibrary.Publish(d,p));
                VerifyShell(updated);
                Check(AssetDatabase.AssetPathToGUID(AssetDatabase.GetAssetPath(updated))!=previousGuid&&t.visualPrefab==updated,
                    "Repeated publication changed the asset the Township uses");
                path=AssetDatabase.GetAssetPath(updated);
                var bytes=System.IO.File.ReadAllBytes(path);
                var meshPath=AssetDatabase.GetAssetPath(Shell(updated));var meshBytes=System.IO.File.ReadAllBytes(meshPath);
                d.exteriorThickness=.21f;EditorUtility.SetDirty(d);AssetDatabase.SaveAssets();
                bool failed=false;
                try{WorkshopAssets.Bake(d,false,folder,p=>{throw new InvalidOperationException("Simulated publication failure");});}
                catch(InvalidOperationException ex){failed=ex.Message=="Simulated publication failure";}
                Check(failed,"Publication failure test did not run");
                Check(System.Linq.Enumerable.SequenceEqual(bytes,System.IO.File.ReadAllBytes(path))&&System.Linq.Enumerable.SequenceEqual(meshBytes,System.IO.File.ReadAllBytes(meshPath)),"Failed bake did not restore published files");
                var bayWindow=d.FindWall(3,1,false);
                bayWindow.kind=WallKind.Window;
                bayWindow.architecturalDetail=new WorkshopOpeningDetail{extension=new OpeningExtension{bay=true,twoStoreys=true,glass=painted}};
                var upper=d.AddStorey();
                foreach(var edge in d.walls)upper.walls.Add(new WorkshopWall{x=edge.x,y=edge.y,vertical=edge.vertical,partyWall=edge.vertical&&edge.x==5});
                upper.roofType=WorkshopRoofType.SingleHip;upper.roofDirection=WorkshopRoofDirection.North;
                upper.roofPitch=45;upper.roofDetail.ridge=true;upper.roofDetail.ridgeProfile=RidgeTileProfile.HalfRound;upper.roofDetail.ridgeTiles=true;
                bayWindow.architecturalDetail.extension.integratedRoof=true;bayWindow.architecturalDetail.extension.pitch=12;
                bayWindow.architecturalDetail.extension.tileCourses=true;bayWindow.architecturalDetail.windowFrame.profile=WindowFrameProfile.SteppedUPVC;
                bayWindow.architecturalDetail.windowFrame.verticalBars=1;bayWindow.architecturalDetail.windowFrame.horizontalBars=2;
                upper.roofDetail.stacks.Add(new RoofStack{center=new Vector2(3,3.5f),clay=painted});
                updated=WorkshopAssets.Bake(d,false,folder,p=>WorkshopWorldLibrary.Publish(d,p));
                VerifyShell(updated);
                Check(!t.IsWalkable(3,0)&&t.IsWalkable(3,1),"Bay blocking cells do not follow glazing");
                var publishedUpper=updated.transform.Find("Upper storeys and roofs/Storey 1");
                using(var expectedRoof=WorkshopRoof.Build(d,1)){
                    var publishedRoof=publishedUpper.Find(expectedRoof.name).GetComponent<MeshFilter>().sharedMesh;
                    Check(WorkshopBakeFiles.SameMesh(expectedRoof.mesh,publishedRoof),"Published single hip or chimney differs from preview");
                    var mirror=new UrbanPlot{front=new Vector2Int(20,30),away=Vector2Int.up,right=Vector2Int.right,mirrored=true};
                    UrbanBuildingVisuals.Pose(mirror,t,out var origin,out var turn,out var scale);
                    Check(scale.x<0&&Vector3.Distance(origin+turn*Vector3.Scale(Vector3.right,scale),origin)>.999f,"Mirror changed roof scale");
                }
                d.upperStoreys.Clear();bayWindow.architecturalDetail=null;bayWindow.kind=WallKind.Solid;
                // Move the facade to the frontage itself and verify the actual
                // published mesh, not just an editor-only geometry helper.
                foreach(var wall in d.walls)if(!wall.vertical&&wall.y==1)wall.y=0;
                d.walls.Add(new WorkshopWall{x=1,y=0,vertical=true});
                d.walls.Add(new WorkshopWall{x=5,y=0,vertical=true});
                for(int x=1;x<5;x++)d.floors.Add(new WorkshopFloor{x=x,y=0});
                d.entranceY=0;
                var window=d.FindWall(3,0,false);window.kind=WallKind.Window;
                var trim=new Material(d.brick){name="Projection check trim"};
                AssetDatabase.CreateAsset(trim,folder+"/Trim.mat");
                window.architecturalDetail=new WorkshopOpeningDetail{
                    sill=new WorkshopOpeningTrim{profile=WorkshopOpeningTrimProfile.Square,projection=.15f,verticalOffset=.08f,material=trim},
                    lintel=new WorkshopOpeningTrim{profile=WorkshopOpeningTrimProfile.Square,projection=.15f,material=trim}
                };
                d.WallDetail=new WorkshopWallDetail{topBand=new WorkshopWallBand{enabled=true,projection=.15f,material=trim}};
                updated=WorkshopAssets.Bake(d,false,folder,p=>WorkshopWorldLibrary.Publish(d,p));
                VerifyShell(updated);
                Check(t.width==d.width&&t.height==d.depth&&t.visualPrefab==updated,"Projected trim changed the published plot");
                var shell=Shell(updated);
                int trimSlot=Array.IndexOf(updated.transform.Find("Static shell").GetComponent<MeshRenderer>().sharedMaterials,trim);
                Check(trimSlot>=0,"Published projection material missing");
                var vertex=shell.vertices;
                foreach(bool mirrored in new[]{false,true}){
                    var plot=new UrbanPlot{front=new Vector2Int(40,40),away=Vector2Int.up,right=Vector2Int.right,mirrored=mirrored};
                    UrbanBuildingVisuals.Pose(plot,t,out var position,out var rotation,out var scale);
                    Vector3 World(Vector3 p)=>position+rotation*Vector3.Scale(p,scale);
                    var outward=rotation*Vector3.Scale(Vector3.down,scale);
                    var face=World(new Vector3(3,WorkshopGeometry.BoundaryClearance,0));
                    float furthest=float.NegativeInfinity;
                    foreach(int i in shell.GetTriangles(trimSlot))
                        furthest=Mathf.Max(furthest,Vector3.Dot(World(vertex[i])-face,outward));
                    Check(Mathf.Abs(furthest-.15f)<.002f,"Published projection changed after mirror/pose");
                }

            }finally{AssetDatabase.DeleteAsset(folder);if(d&&!AssetDatabase.Contains(d))Object.DestroyImmediate(d);if(t&&!AssetDatabase.Contains(t))Object.DestroyImmediate(t);}
        }

        static int LibraryTests(UrbanWorldProfile profile,SandboxSettings preset)
        {
            Check(profile!=null&&preset!=null&&profile.templates!=null,"Refresh the 3D library first.");
            var town=Town.Generate(preset,preset.seed,profile);var hash=town.LayoutHash;int count=town.Geometry.plots.Count;
            foreach(var p in town.Geometry.plots)Check(UrbanBuildingVisuals.ValidPrefab(p.template),"Missing 3D prefab for plot "+p.id);
            var again=Town.Generate(preset,preset.seed,profile);
            Check(again.LayoutHash==hash&&again.Geometry.plots.Count==count,"Seeded layout changed on repeat");
            // Spawn only representative plots, not an entire second visual town.
            var sample=new UrbanChunk(preset.seed,Vector2Int.zero);
            var chosen=new HashSet<BuildingTemplate>();
            foreach(var p in town.Geometry.plots){
                if(!chosen.Add(p.template))continue;
                sample.plots.Add(new UrbanPlot{id=sample.plots.Count,template=p.template,front=p.front,away=p.away,right=p.right,definitionName=p.definitionName});
            }
            int sampleHash=sample.LayoutHash();
            var owned=new List<Object>();var root=new GameObject("Workshop pipeline test");root.transform.rotation=WorldPlane.GridRotation;
            try{
                var visuals=new UrbanBuildingVisuals(sample,root.transform,owned);
                Check(visuals.Count==sample.plots.Count,"Missing model instances");
                foreach(var c in root.GetComponentsInChildren<Collider>(true))Check(!c.enabled,"A visual collider is enabled");
                foreach(var c in root.GetComponentsInChildren<Collider2D>(true))Check(!c.enabled,"A visual 2D collider is enabled");
                visuals.SetRoofs(true);visuals.SetRoofs(false);visuals.SetVisible(false);visuals.SetVisible(true);
                Check(sample.LayoutHash()==sampleHash&&town.LayoutHash==hash,"Visual generation changed logical layout");
            }finally{Object.DestroyImmediate(root);for(int i=owned.Count-1;i>=0;i--)if(owned[i]!=null)Object.DestroyImmediate(owned[i]);}
            return count;
        }
        internal static void Run(UrbanWorldProfile profile,SandboxSettings preset)
        {
            try{
                PoseTests();ExportTests();RepublishTests();WorkshopBoundaryTests.Run(profile,preset);int n=LibraryTests(profile,preset);
                string message="All 16 orientation combinations, logical export / invalid entrance, deterministic seed "+preset.seed+", "+n+" valid 3D plots, representative prefab spawning, roof toggles and disabled visual colliders passed.";
                Debug.Log(message);EditorUtility.DisplayDialog("Building pipeline checks",message,"OK");
            }catch(Exception ex){Debug.LogException(ex);EditorUtility.DisplayDialog("Building pipeline checks",ex.Message,"OK");}
        }
    }
}
