using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using Object=UnityEngine.Object;
namespace Aftermath.Prototype.Editor
{
    internal static class UrbanSurfaceTests
    {
        static void Check(bool value,string message){if(!value)throw new InvalidOperationException(message);}
        static UrbanChunk Cross(bool tee=false,int horizontalRadius=1){var c=new UrbanChunk(42,Vector2Int.zero);c.roads.Add(new UrbanRoad(new[]{new Vector2Int(0,50),new Vector2Int(tee?50:UrbanChunk.Size-1,50)},horizontalRadius));c.roads.Add(new UrbanRoad(new[]{new Vector2Int(50,0),new Vector2Int(50,UrbanChunk.Size-1)},2));for(int y=0;y<UrbanChunk.Size;y++)for(int x=0;x<UrbanChunk.Size;x++){bool road=Mathf.Abs(x-50)<=2||Mathf.Abs(y-50)<=horizontalRadius&&(!tee||x<=50+horizontalRadius);if(road)c.navigation[y*UrbanChunk.Size+x]=Tile.Road;else if(Mathf.Abs(x-50)==3||Mathf.Abs(y-50)==horizontalRadius+1&&(!tee||x<=51+horizontalRadius))c.surface[y*UrbanChunk.Size+x]=UrbanSurface.Pavement;}return c;}
        internal static void Run(){var lib=ScriptableObject.CreateInstance<UrbanSurfaceLibrary>();var owned=new List<Object>();GameObject root=null;Material material=null;UrbanSurfaceDefinition style=null;Texture2D tex=null;UrbanWorldProfile profile=null;SandboxSettings preset=null;try{
                var sample=new Vector2(12.25f,34.5f);Check(WorldPlane.ToLogical(WorldPlane.ToWorld(sample))==sample,"XZ coordinate round-trip failed");Check(Vector3.Distance(WorldPlane.GridRotation*new Vector3(sample.x,sample.y,0),WorldPlane.ToWorld(sample))<.001f,"Visual grid rotation does not match logical coordinates");Check(Vector3.Dot(WorldPlane.GridRotation*Vector3.back,Vector3.up)>.999f,"Visual grid front does not face up");var c=Cross();var cross=UrbanRoadVisuals.InspectMarkings(c,lib);Check(cross.junctions==1&&cross.approaches==2&&cross.giveWayDashes>0&&cross.singleDashes>0&&cross.solidApproaches==2&&cross.triangles==2,"Priority crossroads: expected two double-dashed approaches and two triangles.");
                var t=UrbanRoadVisuals.InspectMarkings(Cross(true),lib);Check(t.junctions==1&&t.approaches==1&&t.triangles==1,"T-junction: expected one marked approach.");
                lib.verticalWinsTies=false;Check(UrbanRoadVisuals.InspectMarkings(Cross(false,2),lib).approaches==0,"Equal priority should be unmarked when tie-break is disabled.");lib.verticalWinsTies=true;Check(UrbanRoadVisuals.InspectMarkings(Cross(false,2),lib).approaches==2,"Vertical tie-break should mark horizontal approaches.");
                lib.showGiveWay=false;lib.showCentreLines=false;var disabled=UrbanRoadVisuals.InspectMarkings(c,lib);Check(disabled.giveWayDashes==0&&disabled.singleDashes==0&&disabled.solidApproaches==0&&disabled.triangles==0&&disabled.centreDashes==0,"Marking toggles not respected.");lib.showGiveWay=true;lib.showCentreLines=true;
                root=new GameObject("Surface tests (temporary)");var shader=Shader.Find("Aftermath/Urban Surface Unlit");Check(shader!=null,"Road shader not found.");material=new Material(shader);lib.roadMaterial=material;int hash=c.LayoutHash();UrbanRoadVisuals.Build(c,lib,root.transform,material,owned);Check(c.LayoutHash()==hash,"Visual generation modified navigation or plots.");var meshes=root.GetComponentsInChildren<MeshFilter>();Check(meshes.Length==8,"Expected eight independent road meshes.");foreach(var mf in meshes){var mesh=mf.sharedMesh;Check(mesh!=null&&mesh.vertexCount>0&&mesh.uv.Length==mesh.vertexCount,"Invalid mesh / UV count: "+mf.name);foreach(var v in mesh.vertices)Check(v.x>=-.001f&&v.x<=UrbanChunk.Size+.001f&&v.y>=-.001f&&v.y<=UrbanChunk.Size+.001f,"Road geometry outside chunk: "+mf.name);}
                var geo=UrbanRoadGeometry.For(c);
                Check(Mathf.Abs(geo.routes[0].Half-1.5f)<.001f&&Mathf.Abs(geo.routes[1].Half-2.5f)<.001f,"Physical widths must be 3 and 5 tiles");Check(Mathf.Abs(geo.pavementWidth-1)<.001f,"Pavement width changed");
                var tee=new UrbanChunk(1,Vector2Int.zero);tee.roads.Add(new UrbanRoad(new[]{new Vector2Int(0,50),new Vector2Int(UrbanChunk.Size-1,50)},1));tee.roads.Add(new UrbanRoad(new[]{new Vector2Int(50,0),new Vector2Int(50,50)},2));var teeGeo=UrbanRoadGeometry.For(tee);Check(UrbanRoadVisuals.InspectMarkings(tee,lib).approaches==1,"A terminating street must give way to the through road even when wider");for(int x=42;x<=58;x++)Check(Mathf.Abs(teeGeo.Distance(new Vector2(x+.5f,52f)))<.002f,"T-junction bulges into far kerb");
                // Only connected painted exterior cells become complete paving tiles.
                var maskTemplate=ScriptableObject.CreateInstance<Aftermath.Buildings.BuildingTemplate>();owned.Add(maskTemplate);
                maskTemplate.width=4;maskTemplate.height=5;
                var maskStyle=ScriptableObject.CreateInstance<UrbanSurfaceDefinition>();owned.Add(maskStyle);
                var frontage=new UrbanChunk(8,Vector2Int.zero);
                frontage.roads.Add(new UrbanRoad(new[]{new Vector2Int(0,20),new Vector2Int(UrbanChunk.Size-1,20)},1));
                var fg=UrbanRoadGeometry.For(frontage);fg.Rasterize(frontage);
                var fp=new UrbanPlot{id=0,front=new Vector2Int(10,24),away=Vector2Int.up,right=Vector2Int.right,width=4,depth=5,template=maskTemplate};frontage.plots.Add(fp);
                for(int yy=0;yy<fp.depth;yy++)for(int xx=0;xx<fp.width;xx++){int i=UrbanChunk.I(fp.At(xx,yy));frontage.plotIds[i]=0;frontage.surface[i]=UrbanSurface.Yard;frontage.navigation[i]=Tile.Garden;}
                Check(UrbanSurfaceConnections.Apply(frontage,lib)==0,"Unpainted plot generated automatic paving");
                foreach(var q in new[]{new Vector2Int(0,-1),new Vector2Int(0,-2),new Vector2Int(-1,-1),new Vector2Int(2,-2),new Vector2Int(3,-2),new Vector2Int(1,0),new Vector2Int(0,-3),new Vector2Int(-1,2)})
                    maskTemplate.surfaceMask.Add(new Aftermath.Buildings.BuildingSurfaceMaskCell{x=q.x,y=q.y,surface=maskStyle});
                maskTemplate.surfaceMask.Add(new Aftermath.Buildings.BuildingSurfaceMaskCell{x=1,y=-2,surface=null});
                int blocked=UrbanChunk.I(fp.At(2,-2));frontage.plotIds[blocked]=1;
                int roadCell=UrbanChunk.I(fp.At(3,-2));frontage.navigation[roadCell]=Tile.Road;
                var beforeSurface=(UrbanSurface[])frontage.surface.Clone();var beforeNav=(Tile[])frontage.navigation.Clone();
                int painted=UrbanChunk.I(fp.At(0,-2));
                Check(beforeSurface[painted]==UrbanSurface.Pavement&&beforeNav[painted]==Tile.Pavement,"Test fixture must overlap pavement");
                var expected=new HashSet<int>{painted,UrbanChunk.I(fp.At(0,-1)),UrbanChunk.I(fp.At(-1,-1))};
                Check(UrbanSurfaceConnections.Apply(frontage,lib)==expected.Count,"Connected painted tiles were not fully paved");
                for(int i=0;i<beforeSurface.Length;i++){
                    bool connected=expected.Contains(i);
                    Check(frontage.surface[i]==(connected?UrbanSurface.FrontagePaving:beforeSurface[i])&&
                          frontage.navigation[i]==(connected?Tile.Pavement:beforeNav[i]),"Mask changed disconnected, unpainted or occupied ground");
                    Check(frontage.surfaceOverrides[i]==(connected?maskStyle:null),"Unexpected surface override");
                }
                Check(UrbanSurfaceConnections.Apply(frontage,lib)==0,"Mask application not idempotent");
                var maskRoot=new GameObject("Mask mesh test");maskRoot.transform.SetParent(root.transform,false);
                UrbanRoadVisuals.Build(frontage,lib,maskRoot.transform,material,owned);
                var overrideMesh=Array.Find(maskRoot.GetComponentsInChildren<MeshFilter>(),m=>m.name.Contains("Pavement override"));
                Check(overrideMesh!=null&&overrideMesh.sharedMesh.vertexCount>0,"Missing painted pavement geometry");
                foreach(var v in overrideMesh.sharedMesh.vertices){
                    bool inside=false;
                    foreach(int i in expected){int x=i%UrbanChunk.Size,y=i/UrbanChunk.Size;
                        if(v.x>=x-.001f&&v.x<=x+1.001f&&v.y>=y-.001f&&v.y<=y+1.001f){inside=true;break;}}
                    Check(inside,"Mask mesh escaped painted tiles");
                }
                foreach(Aftermath.Buildings.Frontage facing in Enum.GetValues(typeof(Aftermath.Buildings.Frontage))){
                    maskTemplate.frontage=facing;
                    foreach(var away in new[]{Vector2Int.up,Vector2Int.right,Vector2Int.down,Vector2Int.left}){
                        fp.away=away;fp.right=new Vector2Int(away.y,-away.x);
                        foreach(bool mirror in new[]{false,true}){
                            fp.mirrored=mirror;
                            UrbanBuildingVisuals.Pose(fp,maskTemplate,out var pos,out var rot,out var scale);
                            for(int y=-1;y<=maskTemplate.height;y++)for(int x=-1;x<=maskTemplate.width;x++){
                                var q=UrbanSurfaceConnections.WorldCell(fp,maskTemplate,x,y);
                                var point=pos+rot*Vector3.Scale(new Vector3(x+.5f,y+.5f,0),scale);
                                Check(Vector2.Distance(new Vector2(point.x,point.y),(Vector2)q+Vector2.one*.5f)<.001f,"Mirrored mesh and mask cell disagree");
                            }
                        }
                    }
                }
                Check(WorldPlane.TerrainLocalZ>0&&WorldPlane.TerrainLocalZ<=.01f,"Terrain is not within 10 mm of building datum");
                Check(WorldPlane.GroundOverlayLocalZ(-20)>WorldPlane.GroundOverlayLocalZ(-19)&&WorldPlane.GroundOverlayLocalZ(-19)>WorldPlane.GroundOverlayLocalZ(-18),"Ground detail elevation order changed");
                Check(WorldPlane.GroundOverlayLocalZ(-5)>WorldPlane.GroundOverlayLocalZ(-4)&&WorldPlane.GroundOverlayLocalZ(-4)>WorldPlane.GroundOverlayLocalZ(-3)&&WorldPlane.GroundOverlayLocalZ(-3)>WorldPlane.GroundOverlayLocalZ(-2),"Overlapping road mesh depth order changed");
                foreach(var mf in meshes){float z=mf.transform.localPosition.z;Check(z>=0&&z<=WorldPlane.TerrainLocalZ,"Road mesh outside millimetre depth envelope");}
                var kerbRenderer=Array.Find(meshes,m=>m.name.Contains("Kerb tops")).GetComponent<MeshRenderer>();foreach(var mf in meshes){if(!mf.name.Contains("lines")&&!mf.name.Contains("approaches")&&!mf.name.Contains("triangles"))continue;Check(mf.GetComponent<MeshRenderer>().sortingOrder<kerbRenderer.sortingOrder,"Road paint draws above the kerb");foreach(var vertex in mf.sharedMesh.vertices)Check(geo.Distance(vertex)<.07f,"Marking escapes asphalt contour");}
                Check(Mathf.Abs(geo.Distance(new Vector2(20,52f))-0)<.01f,"Straight minor-road width changed");
                var faceMesh=Array.Find(meshes,m=>m.name.Contains("kerb faces"));Check(faceMesh!=null,"Missing directional face mesh");bool faceNorth=false,faceSouth=false;foreach(var v in faceMesh.sharedMesh.vertices){if(v.x>10&&v.x<30&&Mathf.Abs(v.y-52f)<.2f)faceNorth=true;if(v.x>10&&v.x<30&&Mathf.Abs(v.y-49f)<.2f)faceSouth=true;}Check(faceNorth&&!faceSouth,"Kerb face must be visible only on the north side of a straight horizontal road");bool faceEast=false,faceWest=false;foreach(var v in faceMesh.sharedMesh.vertices){if(v.y>10&&v.y<30&&Mathf.Abs(v.x-53f)<.31f)faceEast=true;if(v.y>10&&v.y<30&&Mathf.Abs(v.x-48f)<.31f)faceWest=true;}Check(faceEast&&!faceWest,"30-degree yaw must reveal the east-side kerb, not the west-side kerb");
                style=ScriptableObject.CreateInstance<UrbanSurfaceDefinition>();tex=new Texture2D(32,32);lib.asphaltCracks.textures=new[]{tex};lib.asphaltCracks.density=1;var decals=UrbanRoadDecals.Plan(c,geo,lib);var again=UrbanRoadDecals.Plan(c,geo,lib);Check(decals.Count>0&&decals.Count==again.Count,"Decal placement missing or nondeterministic");for(int i=0;i<decals.Count;i++)Check(decals[i].center==again[i].center&&geo.Distance(decals[i].center)<0,"Decal center moved or left asphalt");lib.enableRoadDecals=false;Check(UrbanRoadDecals.Plan(c,geo,lib).Count==0,"Decal toggle failed");style.texture=tex;var tiles=new UrbanSurfaceTiles(null,owned);var tile=tiles.TileAt(style,1,2,3) as UnityEngine.Tilemaps.Tile;Check(tile!=null&&Mathf.Abs(tile.sprite.bounds.size.x-1)<.001f,"Terrain texture not one world tile.");Check(tiles.TileAt(style,1,2,3)==tile,"Tile cache not reused.");
                profile=ScriptableObject.CreateInstance<UrbanWorldProfile>();preset=ScriptableObject.CreateInstance<SandboxSettings>();for(int seed=0;seed<8;seed++){var town=Town.Generate(preset,seed,profile);int h=town.LayoutHash;var first=UrbanRoadVisuals.InspectMarkings(town.Geometry,lib);var repeat=UrbanRoadVisuals.InspectMarkings(town.Geometry,lib);Check(first.junctions>=6&&first.approaches>0&&first.giveWayDashes>0&&first.singleDashes>0&&first.solidApproaches==first.approaches,"Missing generated junction markings: "+seed);Check(first.approaches==repeat.approaches&&first.giveWayDashes==repeat.giveWayDashes&&first.triangles==repeat.triangles&&town.LayoutHash==h,"Nondeterministic or mutating marking generator.");}
                const string message="Crossroads, T junctions, equal-priority rules, marking toggles, mesh bounds, directional kerb faces, deterministic decals, tile scale, authored surface masks, eight generated maps and unchanged visual-pass layout hashes passed.";Debug.Log(message);EditorUtility.DisplayDialog("Surface / Marking Tests",message,"OK");
            }catch(Exception ex){Debug.LogException(ex);EditorUtility.DisplayDialog("Surface / Marking Tests",ex.Message,"OK");}finally{if(root!=null)Object.DestroyImmediate(root);for(int i=owned.Count-1;i>=0;i--)if(owned[i]!=null)Object.DestroyImmediate(owned[i]);foreach(var item in new Object[]{lib,material,style,tex,profile,preset})if(item!=null)Object.DestroyImmediate(item);}}
    }
}
