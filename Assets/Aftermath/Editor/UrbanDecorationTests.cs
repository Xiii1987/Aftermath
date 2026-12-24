using System;
using System.Collections.Generic;
using UnityEngine;
using Object=UnityEngine.Object;

namespace Aftermath.Prototype.Editor
{
    internal static class UrbanDecorationTests
    {
        static void Check(bool ok,string msg){if(!ok)throw new InvalidOperationException(msg);}
        static UrbanChunk Fixture(){var c=new UrbanChunk(2026,Vector2Int.zero);for(int y=0;y<100;y++)for(int x=0;x<100;x++){int i=y*UrbanChunk.Size+x;if(x>=47&&x<=52)c.navigation[i]=Tile.Road;else if(x==46||x==53){c.surface[i]=UrbanSurface.Pavement;c.navigation[i]=Tile.Pavement;}else if(x>=54&&x<=76&&y>=20&&y<=70){c.plotIds[i]=0;c.surface[i]=UrbanSurface.Garden;c.navigation[i]=Tile.Garden;if(x>=58&&x<=65&&y>=28&&y<=40){c.floor[i]=true;c.navigation[i]=Tile.Floor;}else if(y==25){c.surface[i]=UrbanSurface.Path;}}}return c;}
        static void Compare(List<UrbanGroundDecorations.Placement> a,List<UrbanGroundDecorations.Placement> b){Check(a.Count==b.Count,"Placement count changed for same seed");for(int i=0;i<a.Count;i++)Check(a[i].center==b[i].center&&a[i].size==b[i].size&&a[i].angle==b[i].angle&&a[i].texture==b[i].texture&&a[i].garden==b[i].garden&&a[i].dirt==b[i].dirt,"Placement changed for same seed");}
        // Read the actual transition mesh vertex alpha (not a second implementation
        // of the transition formula). Samples are on the renderer's quarter-tile grid.
        static Dictionary<Vector2Int,byte> TransitionSamples(UrbanChunk c,UrbanSurfaceLibrary lib,List<Object> owned,bool garden=false){
            var root=new GameObject("Transition regression fixture");
            try{
                UrbanGroundDecorations.Build(c,lib,root.transform,owned);
                var samples=new Dictionary<Vector2Int,byte>();
                string name=garden?"Garden dirt transitions":"Ground dirt transitions";
                foreach(var mf in root.GetComponentsInChildren<MeshFilter>()){
                    if(mf.name!=name)continue;var mesh=mf.sharedMesh;var vertices=mesh.vertices;var colors=mesh.colors32;
                    Check(mf.GetComponent<MeshRenderer>().sortingOrder<-6,"Dirt must be beneath public pavement");
                    for(int i=0;i<vertices.Length;i++){
                        var v=vertices[i];var k=new Vector2Int(Mathf.RoundToInt(v.x*4),Mathf.RoundToInt(v.y*4));
                        if(samples.TryGetValue(k,out byte a))Check(a==colors[i].a,"Mismatched alpha on adjacent transition cells");
                        else samples.Add(k,colors[i].a);
                    }
                }
                return samples;
            }finally{Object.DestroyImmediate(root);}
        }
        static byte At(Dictionary<Vector2Int,byte> samples,float x,float y)=>samples.TryGetValue(new Vector2Int(Mathf.RoundToInt(x*4),Mathf.RoundToInt(y*4)),out byte a)?a:(byte)0;
        static void ContinuousTransitionRegression(UrbanSurfaceLibrary lib,List<Object> owned){
            var cfg=lib.decorations;bool enabled=cfg.enableDecorations,blend=cfg.blendGardenEdges;float width=cfg.edgeWidth,roughness=cfg.edgeRoughness;
            try{
                cfg.enableDecorations=false;cfg.blendGardenEdges=true;cfg.edgeWidth=.75f;cfg.edgeRoughness=0;
                var c=new UrbanChunk(42,Vector2Int.zero);
                c.roads.Add(new UrbanRoad(new[]{new Vector2Int(0,20),new Vector2Int(25,20),new Vector2Int(40,22),new Vector2Int(60,22),new Vector2Int(UrbanChunk.Size-1,20)},1));
                c.roads.Add(new UrbanRoad(new[]{new Vector2Int(50,0),new Vector2Int(50,UrbanChunk.Size-1)},2));
                var geo=UrbanRoadGeometry.For(c);geo.Rasterize(c);
                // Explicit hard ground tiles are not mere road reservations.
                for(int y=23;y<25;y++)for(int x=10;x<16;x++){int i=y*UrbanChunk.Size+x;c.surface[i]=UrbanSurface.FrontagePaving;c.navigation[i]=Tile.Pavement;}
                int shopCell=25*UrbanChunk.Size+12;c.surface[shopCell]=UrbanSurface.Yard;c.plotIds[shopCell]=0;c.navigation[shopCell]=Tile.Garden;
                int gardenCell=25*UrbanChunk.Size+13;c.plotIds[gardenCell]=0;c.surface[gardenCell]=UrbanSurface.Garden;c.navigation[gardenCell]=Tile.Garden;
                int h=c.LayoutHash();var before=TransitionSamples(c,lib,owned);Check(c.LayoutHash()==h,"Transition rendering modified layout");
                Check(At(before,11.25f,25.25f)>0,"Missing dirt at outer connection edge");
                Check(At(before,12.25f,24.75f)==0&&At(before,12.25f,25.25f)==0,"Dirt rendered between hard surfaces");
                Check(At(before,16.25f,24.5f)>0,"Missing dirt on connection side");
                Check(At(TransitionSamples(c,lib,owned,true),13.25f,25.25f)>0,"Missing garden dirt at connection");
                cfg.blendGardenEdges=false;Check(At(TransitionSamples(c,lib,owned,true),13.25f,25.25f)==0,"Garden edge toggle ignored");cfg.blendGardenEdges=true;
                // All four rounded corners: every quarter-grid sample just outside
                // the final pavement contour should carry a nonzero blend.
                var corners=new int[4];
                for(int yy=16*4;yy<=29*4;yy++)for(int xx=43*4;xx<=58*4;xx++){
                    float x=xx*.25f,y=yy*.25f;float d=geo.PavementDistance(new Vector2(x,y));
                    if(d<.05f||d>.35f)continue;
                    Check(At(before,x,y)>0,"Missing junction-edge blend at "+x+","+y);
                    corners[(x<50.5f?0:1)+(y<22.5f?0:2)]++;
                }
                foreach(int n in corners)Check(n>0,"Regression fixture did not sample all four corners");
                // Deliberately over-reserve whole navigation squares, including a
                // large rectangle crossing the curves and an isolated distant square.
                // Visible geometry is unchanged, so the transition mesh must match.
                for(int y=16;y<=29;y++)for(int x=43;x<=58;x++){
                    int i=y*UrbanChunk.Size+x;c.navigation[i]=Tile.Pavement;c.surface[i]=UrbanSurface.Pavement;c.roadOverlap[i]=true;
                }
                for(int x=10;x<=16;x++)for(int y=22;y<=26;y++){
                    int i=y*UrbanChunk.Size+x;if(i==gardenCell||i==shopCell||c.surface[i]==UrbanSurface.FrontagePaving)continue;c.navigation[i]=Tile.Pavement;c.surface[i]=UrbanSurface.Pavement;c.roadOverlap[i]=true;
                }
                c.navigation[75*UrbanChunk.Size+75]=Tile.Pavement;c.roadOverlap[75*UrbanChunk.Size+75]=true;
                var after=TransitionSamples(c,lib,owned);Check(before.Count==after.Count,"Reservation flags changed dirt mesh size");
                foreach(var kv in before)Check(after.TryGetValue(kv.Key,out byte a)&&a==kv.Value,"Reservation flags clipped or altered dirt blend");
                Check(At(after,75.25f,75.25f)==0,"Phantom dirt along a navigation-only reservation");
            }finally{cfg.enableDecorations=enabled;cfg.blendGardenEdges=blend;cfg.edgeWidth=width;cfg.edgeRoughness=roughness;}
        }
        internal static void Run(){var lib=ScriptableObject.CreateInstance<UrbanSurfaceLibrary>();var cfg=ScriptableObject.CreateInstance<UrbanDecorationLibrary>();lib.decorations=cfg;var tex=new Texture2D(32,24);var owned=new List<Object>();GameObject root=null;try{
            foreach(var cat in new[]{cfg.dirtPatches,cfg.largeBushes,cfg.smallBushes,cfg.longGrass,cfg.shortGrass,cfg.weeds})cat.textures=new[]{tex};
            var c=Fixture();int hash=c.LayoutHash();var a=UrbanGroundDecorations.Plan(c,lib);Check(a.Count>0,"No decoration placements");Compare(a,UrbanGroundDecorations.Plan(c,lib));for(int i=0;i<a.Count;i+=Mathf.Max(1,a.Count/128)){var p=a[i];Check(!p.garden,"Wild decoration inside plot");Check(UrbanGroundDecorations.IsAllowed(c,lib,p),"Decoration footprint crossed excluded land");Check(Mathf.Abs(p.size.y/p.size.x-.75f)<.001f,"Texture aspect changed");}
            cfg.decorateGardenGrass=true;var b=UrbanGroundDecorations.Plan(c,lib);Check(b.Exists(p=>p.garden),"Garden option produced no placements");for(int i=0;i<b.Count;i+=Mathf.Max(1,b.Count/128))Check(UrbanGroundDecorations.IsAllowed(c,lib,b[i]),"Garden decoration crossed excluded land");
            cfg.enableDecorations=false;Check(UrbanGroundDecorations.Plan(c,lib).Count==0,"Decoration toggle failed");cfg.enableDecorations=true;cfg.decorateGardenGrass=false;
            root=new GameObject("Ground detail tests");var stats=UrbanGroundDecorations.Build(c,lib,root.transform,owned);Check(stats.plants+stats.dirtPatches==a.Count,"Render count mismatch");Check(stats.transitionCells>0&&stats.meshBatches>=3,"Missing transition or decoration batches");
            bool baseBlend=false,gardenBlend=false,billboards=false,flatDetails=false;foreach(var mf in root.GetComponentsInChildren<MeshFilter>()){var m=mf.sharedMesh;Check(m!=null&&m.vertexCount>0&&m.uv.Length==m.vertexCount&&m.colors32.Length==m.vertexCount,"Invalid mesh attributes");foreach(var v in m.vertices){Check(v.x>=-.001f&&v.y>=-.001f&&v.x<=UrbanChunk.Size+.001f&&v.y<=UrbanChunk.Size+.001f,"Mesh outside chunk");if(mf.name.StartsWith("Ground detail")){if(v.z<-.01f)billboards=true;if(Mathf.Abs(v.z)<.001f)flatDetails=true;}}if(mf.name.Contains("transitions")){bool partial=false;foreach(var col in m.colors32)if(col.a>0&&col.a<200)partial=true;Check(partial,"Transition has no partial alpha");if(mf.name.StartsWith("Garden"))gardenBlend=true;else baseBlend=true;}}
            foreach(var mf in root.GetComponentsInChildren<MeshFilter>()){
                if(!mf.name.StartsWith("Ground detail"))continue;
                var vertices=mf.sharedMesh.vertices;
                for(int i=0;i+3<vertices.Length;i+=4)
                    if(vertices[i].z<-.01f&&vertices[i+2].z<vertices[i].z)
                        Check(mf.GetComponent<MeshRenderer>().sortingOrder==1||mf.GetComponent<MeshRenderer>().sortingOrder==-11,"Unexpected shrub sorting order");
            }
            Check(baseBlend&&gardenBlend,"Expected both base and garden transitions");Check(billboards&&flatDetails,"Expected angled bushes/weeds and flat ground details in the existing batches");Check(c.LayoutHash()==hash,"Visual generation mutated the world layout");
            ContinuousTransitionRegression(lib,owned);
            cfg.enableTransitions=false;cfg.enableDecorations=false;var off=UrbanGroundDecorations.Build(c,lib,root.transform,owned);Check(off.meshBatches==0&&off.transitionCells==0&&off.plants==0,"Visual toggles failed");
            string message=$"Determinism, footprint clearance, aspect ratio, garden opt-in, alpha mesh bounds, toggles, unchanged layout, all four rounded corners, tile surface connections and reservation-independent dirt passed. Fixture: {stats.plants} plants, {stats.dirtPatches} dirt patches, {stats.transitionCells} transition cells, {stats.meshBatches} mesh batches.";Debug.Log(message);UnityEditor.EditorUtility.DisplayDialog("Ground decoration tests",message,"OK");
        }catch(Exception ex){Debug.LogException(ex);UnityEditor.EditorUtility.DisplayDialog("Ground decoration tests",ex.Message,"OK");}finally{if(root!=null)Object.DestroyImmediate(root);for(int i=owned.Count-1;i>=0;i--)if(owned[i]!=null)Object.DestroyImmediate(owned[i]);Object.DestroyImmediate(tex);Object.DestroyImmediate(cfg);Object.DestroyImmediate(lib);}}
    }
}
