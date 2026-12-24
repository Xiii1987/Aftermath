using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using Object=UnityEngine.Object;

namespace Aftermath.Prototype
{
    // Visual-only pass. All placement is deterministic and does not consume the simulation RNG.
    public static class UrbanGroundDecorations
    {
        const int N=UrbanChunk.Size;
        const int Sub=4;
        // Transparent pavement, asphalt and kerbs occupy orders -5 through 0.
        // Only large bushes should draw over them.
        static int DrawOrder(Placement p)=>p.dirt?(p.garden?-13:-18):p.category==1?1:-11;
        public struct Stats { public int plants,dirtPatches,transitionCells,meshBatches; }
        public struct Placement { public Texture2D texture; public Vector2 center,size; public float angle; public Color tint; public bool garden,dirt; public int category; }
        // 0 = excluded, 1 = unclaimed grass, 2 = authored grass, 3 = hard surface.
        static byte[] Mask(UrbanChunk c,UrbanSurfaceLibrary lib,bool plotGrass=false)
        {
            var mask=new byte[UrbanChunk.Count];
            for(int i=0;i<mask.Length;i++){
                if(c.floor[i]||c.roof[i]||c.wall[i]!=UrbanWall.None||c.wallPieces[i]!=null||c.navigation[i]==Tile.Wall||c.navigation[i]==Tile.Door||c.navigation[i]==Tile.Divider||c.navigation[i]==Tile.Floor){mask[i]=3;continue;}
                if(c.surface[i]==UrbanSurface.FrontagePaving){mask[i]=3;continue;}
                if(c.roadOverlap[i]||c.navigation[i]==Tile.Road||c.surface[i]==UrbanSurface.Pavement||c.navigation[i]==Tile.Pavement){mask[i]=3;continue;}
                if(c.authoredGround[i]&&!plotGrass){mask[i]=3;continue;}
                if(plotGrass&&c.surfaceOverrides[i]!=null){mask[i]=(byte)(lib.AllowsVegetation(c.surfaceOverrides[i])&&c.propPieces[i]==null?2:3);continue;}
                var piece=c.groundPieces[i];
                if(piece!=null){var mapped=lib.ForPiece(piece);if(mapped!=null&&lib.AllowsVegetation(mapped))mask[i]=(byte)(c.propPieces[i]==null?2:0);else if(mapped!=null)mask[i]=3;continue;}
                if(c.surface[i]==UrbanSurface.Yard||c.surface[i]==UrbanSurface.Path){var style=c.surface[i]==UrbanSurface.Yard?lib.concrete:lib.pavement;mask[i]=(byte)(lib.AllowsVegetation(style)&&c.propPieces[i]==null?2:3);continue;}
                if(c.propPieces[i]!=null)continue;
                if(c.plotIds[i]>=0){if(c.surface[i]==UrbanSurface.Garden)mask[i]=(byte)(lib.grass==null||lib.AllowsVegetation(lib.grass)?2:3);continue;}
                if(c.surface[i]==UrbanSurface.None&&c.navigation[i]==Tile.Grass)mask[i]=(byte)(lib.grass==null||lib.AllowsVegetation(lib.grass)?1:3);
            }
            return mask;
        }
        static uint Hash(int seed,int x,int y,int salt){unchecked{uint h=(uint)seed;h=(h^(uint)x)*16777619u;h=(h^(uint)y)*16777619u;h=(h^(uint)salt)*16777619u;h^=h>>16;h*=0x7feb352du;h^=h>>15;h*=0x846ca68bu;return h^(h>>16);}}
        static float Rand(int seed,int x,int y,int salt)=>(Hash(seed,x,y,salt)&0xffffffu)/16777216f;
        static float Noise(UrbanChunk c,Vector2 p,float size,int salt){float ox=Rand(c.seed,0,0,salt)*512,oy=Rand(c.seed,0,0,salt+1)*512;return Mathf.Clamp01(Mathf.PerlinNoise((p.x+c.coordinate.x*N)/size+ox,(p.y+c.coordinate.y*N)/size+oy));}
        static bool In(int x,int y)=>x>=0&&y>=0&&x<N&&y<N;
        static float HardDistance(byte[] mask,Vector2 p,float limit){float best=limit*limit;int x0=Mathf.Max(0,Mathf.FloorToInt(p.x-limit)),x1=Mathf.Min(N-1,Mathf.FloorToInt(p.x+limit));int y0=Mathf.Max(0,Mathf.FloorToInt(p.y-limit)),y1=Mathf.Min(N-1,Mathf.FloorToInt(p.y+limit));for(int y=y0;y<=y1;y++)for(int x=x0;x<=x1;x++){if(mask[y*N+x]!=3)continue;float dx=Mathf.Max(0,Mathf.Max(x-p.x,p.x-x-1)),dy=Mathf.Max(0,Mathf.Max(y-p.y,p.y-y-1));best=Mathf.Min(best,dx*dx+dy*dy);}return Mathf.Sqrt(best);}
        static Vector2 Extents(Vector2 size,float angle){float a=angle*Mathf.Deg2Rad,s=Mathf.Abs(Mathf.Sin(a)),c=Mathf.Abs(Mathf.Cos(a));return new Vector2(c*size.x+s*size.y,s*size.x+c*size.y)*.5f;}
        // Conservative footprint test; extra quarter tile keeps sprites off bevelled road corners.
        static bool Fits(byte[] mask,Vector2 p,Vector2 ext,byte type,bool joinGrass=false){ext+=Vector2.one*.26f;int x0=Mathf.FloorToInt(p.x-ext.x),x1=Mathf.FloorToInt(p.x+ext.x),y0=Mathf.FloorToInt(p.y-ext.y),y1=Mathf.FloorToInt(p.y+ext.y);if(!In(x0,y0)||!In(x1,y1))return false;for(int y=y0;y<=y1;y++)for(int x=x0;x<=x1;x++)if(mask[y*N+x]!=type&&!(joinGrass&&(mask[y*N+x]==1||mask[y*N+x]==2)))return false;return true;}
        public static bool IsAllowed(UrbanChunk c,UrbanSurfaceLibrary lib,Placement p)=>Fits(Mask(c,lib,p.category>=3&&p.category<=5),p.center,Extents(p.size,p.angle),(byte)(p.garden?2:1),p.category>=3&&p.category<=5);
        // Broad phase: store each plant in every occupied 2-metre bucket. Same exact
        // rectangle test as before, but no scan of every plant in a 250m chunk.
        sealed class PlantIndex {
            const float Bucket=2f;
            readonly Dictionary<Vector2Int,List<Placement>> buckets=new Dictionary<Vector2Int,List<Placement>>();
            static int Cell(float v)=>Mathf.FloorToInt(v/Bucket);
            public void Add(Placement p){if(p.dirt)return;var e=Extents(p.size,p.angle);for(int y=Cell(p.center.y-e.y);y<=Cell(p.center.y+e.y);y++)for(int x=Cell(p.center.x-e.x);x<=Cell(p.center.x+e.x);x++){var key=new Vector2Int(x,y);if(!buckets.TryGetValue(key,out var list)){list=new List<Placement>();buckets.Add(key,list);}list.Add(p);}}
            public bool Overlap(Vector2 center,Vector2 ext,float clearance){var q=ext+Vector2.one*clearance;for(int y=Cell(center.y-q.y);y<=Cell(center.y+q.y);y++)for(int x=Cell(center.x-q.x);x<=Cell(center.x+q.x);x++)if(buckets.TryGetValue(new Vector2Int(x,y),out var list))foreach(var p in list){var e=Extents(p.size,p.angle)+q;var d=p.center-center;if(Mathf.Abs(d.x)<e.x&&Mathf.Abs(d.y)<e.y)return true;}return false;}
        }
        public static List<Placement> Plan(UrbanChunk c,UrbanSurfaceLibrary lib)
        {
            var result=new List<Placement>();var cfg=lib==null?null:lib.decorations;if(cfg==null||!cfg.enableDecorations)return result;var mask=Mask(c,lib);var plotMask=Mask(c,lib,true);var plants=new PlantIndex();
            // Separate passes and overlap indices preserve the original world scatter.
            for(int pass=0;pass<2;pass++){
            if(pass==1){mask=plotMask;plants=new PlantIndex();}
            var categories=new[]{cfg.dirtPatches,cfg.largeBushes,cfg.smallBushes,cfg.longGrass,cfg.shortGrass,cfg.weeds};
            for(int k=0;k<categories.Length;k++){
                if(pass==1&&(k<3||k>5))continue;
                var cat=categories[k];if(cat==null||!cat.enabled||cat.density<=0||cat.textures==null)continue;
                var textures=new List<Texture2D>();foreach(var t in cat.textures)if(t!=null&&!textures.Contains(t))textures.Add(t);if(textures.Count==0)continue;
                var weights=new float[textures.Count];var sizes=new float[textures.Count];float totalWeight=0;bool uniform=true;
                for(int i=0;i<textures.Count;i++){var variant=cat.variants==null?null:Array.Find(cat.variants,v=>v!=null&&v.texture==textures[i]);weights[i]=variant==null?1:Mathf.Max(0,variant.weight);sizes[i]=variant==null?1:Mathf.Max(.05f,variant.sizeMultiplier);totalWeight+=weights[i];if(weights[i]!=1)uniform=false;}if(totalWeight<=0)continue;
                bool grass=k>=3; bool dense=grass&&cfg.denseGrass; int attempts=dense?Mathf.Clamp(cfg.grassAttempts,1,12):1;
                for(int y=0;y<N;y++)for(int x=0;x<N;x++){
                    byte type=mask[y*N+x];if(pass==0){if(type!=1&&(type!=2||!cfg.decorateGardenGrass||k==1||k==2||k==3||k==4||k==5))continue;}else if(type!=2)continue;
                    int wx=unchecked(x+c.coordinate.x*N),wy=unchecked(y+c.coordinate.y*N);
                    for(int attempt=0;attempt<attempts;attempt++){
                    int salt=1000+k*31+attempt*1009;
                    float spread=grass?Mathf.Clamp(cfg.grassScatterSpread,0f,1.8f):1f;
                    var p=new Vector2(x+.5f+(Rand(c.seed,wx,wy,salt+1)-.5f)*spread,y+.5f+(Rand(c.seed,wx,wy,salt+2)-.5f)*spread);
                    float noise=Noise(c,p,Mathf.Max(.05f,cfg.clusterSize),44);float cluster=Mathf.Lerp(1,Mathf.SmoothStep(.08f,1.8f,Mathf.InverseLerp(.22f,.78f,noise)),Mathf.Clamp01(cfg.clustering));
                    if(dense)cluster=Mathf.Lerp(1,Mathf.SmoothStep(.45f,2.4f,Mathf.InverseLerp(.2f,.8f,noise)),cfg.grassClusterStrength);
                    bool joinGrass=k>=3&&k<=5;
                    float edge=1-Mathf.Clamp01(HardDistance(mask,p,3)/3);float chance=Mathf.Clamp01(cat.density*cluster*Mathf.Lerp(1, .65f+edge*2.2f,Mathf.Clamp01(cat.edgeBias)));
                    if(dense&&k==4)chance=Mathf.Max(chance,cfg.grassCoverageFloor);
                    if(Rand(c.seed,wx,wy,salt)>=chance)continue;
                    int chosen=(int)(Hash(c.seed,wx,wy,salt+3)%(uint)textures.Count);if(!uniform){float pick=Rand(c.seed,wx,wy,salt+3)*totalWeight;chosen=0;for(int i=0;i<weights.Length;i++){if(weights[i]<=0)continue;chosen=i;pick-=weights[i];if(pick<0)break;}}var tex=textures[chosen];float lo=Mathf.Max(.1f,Mathf.Min(cat.minScale,cat.maxScale)),hi=Mathf.Max(lo,Mathf.Max(cat.minScale,cat.maxScale));float width=Mathf.Max(.05f,cat.width)*Mathf.Lerp(lo,hi,Rand(c.seed,wx,wy,salt+4))*sizes[chosen];var size=new Vector2(width,width*tex.height/(float)tex.width);float angle=cat.randomRotation?Rand(c.seed,wx,wy,salt+5)*360:0;var ext=Extents(size,angle);
                    // Grass may overlap the property boundary, but never hard surfaces.
                    if(!Fits(joinGrass?plotMask:mask,p,ext,type,joinGrass))continue;
                    if(k!=0&&(!dense||Rand(c.seed,wx,wy,salt+6)>=cfg.grassOverlap)&&plants.Overlap(p,ext,Mathf.Clamp(cfg.plantClearance,0,.5f)))continue;
                    var placed=new Placement{texture=tex,center=p,size=size,angle=angle,tint=cat.tint,garden=type==2,dirt=k==0,category=k};result.Add(placed);if(!dense||cfg.grassOverlap<1f)plants.Add(placed);
                    }
                }
            }
            }
            return result;
        }
        sealed class Batch
        {
            public readonly List<Vector3> vertices=new List<Vector3>();readonly List<Vector2> uv=new List<Vector2>();readonly List<Color32> colors=new List<Color32>();readonly List<int> triangles=new List<int>();
            public void Quad(Vector3 a,Vector3 b,Vector3 c,Vector3 d,Vector2 ua,Vector2 ub,Vector2 uc,Vector2 ud,Color ca,Color cb,Color cc,Color cd){int i=vertices.Count;vertices.Add(a);vertices.Add(b);vertices.Add(c);vertices.Add(d);uv.Add(ua);uv.Add(ub);uv.Add(uc);uv.Add(ud);colors.Add(ca);colors.Add(cb);colors.Add(cc);colors.Add(cd);triangles.Add(i);triangles.Add(i+2);triangles.Add(i+1);triangles.Add(i);triangles.Add(i+3);triangles.Add(i+2);}
            public void Add(Placement p,Vector3 billboardRight,Vector3 billboardUp){
                if(p.category==1||p.category==2||p.category==5){
                    // Retain the seeded centre as the plant's base. Transform the camera
                    // basis into the existing XY mesh space (local -Z is world height).
                    Vector3 basePoint=new Vector3(p.center.x,p.center.y,p.category==5?.01f-WorldPlane.GroundOverlayLocalZ(DrawOrder(p)):-.015f);
                    Vector3 half=billboardRight*(p.size.x*.5f),rise=billboardUp*p.size.y;
                    // Keep generated vertices inside the chunk without moving the plant.
                    float scale=1;
                    void Limit(Vector3 delta){
                        if(delta.x>0)scale=Mathf.Min(scale,(N-basePoint.x)/delta.x);else if(delta.x<0)scale=Mathf.Min(scale,-basePoint.x/delta.x);
                        if(delta.y>0)scale=Mathf.Min(scale,(N-basePoint.y)/delta.y);else if(delta.y<0)scale=Mathf.Min(scale,-basePoint.y/delta.y);
                    }
                    Limit(-half);Limit(half);Limit(half+rise);Limit(-half+rise);
                    half*=Mathf.Clamp01(scale);rise*=Mathf.Clamp01(scale);
                    Quad(basePoint-half,basePoint+half,basePoint+half+rise,basePoint-half+rise,Vector2.zero,Vector2.right,Vector2.one,Vector2.up,p.tint,p.tint,p.tint,p.tint);return;
                }
                var q=Quaternion.Euler(0,0,p.angle);var h=p.size*.5f;Vector2 a=p.center+(Vector2)(q*new Vector3(-h.x,-h.y)),b=p.center+(Vector2)(q*new Vector3(h.x,-h.y)),c=p.center+(Vector2)(q*new Vector3(h.x,h.y)),d=p.center+(Vector2)(q*new Vector3(-h.x,h.y));Quad(a,b,c,d,Vector2.zero,Vector2.right,Vector2.one,Vector2.up,p.tint,p.tint,p.tint,p.tint);}
            public bool Render(string name,Transform parent,int order,Material source,Texture2D tex,List<Object> owned){if(vertices.Count==0)return false;var mesh=new Mesh{name=name+" Mesh",indexFormat=vertices.Count>65535?IndexFormat.UInt32:IndexFormat.UInt16};mesh.SetVertices(vertices);mesh.SetUVs(0,uv);mesh.SetColors(colors);mesh.SetTriangles(triangles,0);mesh.RecalculateBounds();owned.Add(mesh);var mat=new Material(source){name=name+" Material"};owned.Add(mat);mat.SetTexture("_MainTex",tex!=null?tex:Texture2D.whiteTexture);mat.SetColor("_Color",Color.white);var go=new GameObject(name);go.transform.SetParent(parent,false);// Ground and garden overlays use the same millimetre-scale depth convention.
                go.transform.localPosition=new Vector3(0,0,WorldPlane.GroundOverlayLocalZ(order));go.AddComponent<MeshFilter>().sharedMesh=mesh;var r=go.AddComponent<MeshRenderer>();r.sharedMaterial=mat;r.sortingOrder=order;r.shadowCastingMode=ShadowCastingMode.Off;r.receiveShadows=false;return true;}
        }
        // Unlike the placement mask, this describes the visible ground underneath the
        // continuous road meshes. A reserved/navigation pavement cell is NOT necessarily
        // paved over its entire square. Road and kerb meshes occlude our small underlap.
        static byte[] TransitionMask(UrbanChunk c,UrbanSurfaceLibrary lib,bool meshRoads)
        {
            if(!meshRoads)return Mask(c,lib); // legacy grid-only fixtures
            var mask=new byte[UrbanChunk.Count];
            for(int i=0;i<mask.Length;i++){
                if(c.floor[i]||c.roof[i]||c.wall[i]!=UrbanWall.None||c.wallPieces[i]!=null||c.navigation[i]==Tile.Wall||c.navigation[i]==Tile.Door||c.navigation[i]==Tile.Divider||c.navigation[i]==Tile.Floor){mask[i]=3;continue;}
                if(c.propPieces[i]!=null)continue;
                if(c.surface[i]==UrbanSurface.FrontagePaving){mask[i]=3;continue;}
                // UrbanTileView draws no plot surface tile for None/Pavement. The grass
                // base remains visible wherever the continuous pavement doesn't cover it.
                if(c.surface[i]==UrbanSurface.None||c.surface[i]==UrbanSurface.Pavement){mask[i]=1;continue;}
                if(c.authoredGround[i]){mask[i]=3;continue;}
                var piece=c.groundPieces[i];
                if(piece!=null){var mapped=lib.ForPiece(piece);if(mapped!=null)mask[i]=(byte)(mapped==lib.grass?2:3);continue;}
                if(c.surface[i]==UrbanSurface.Yard||c.surface[i]==UrbanSurface.Path){mask[i]=3;continue;}
                if(c.surface[i]==UrbanSurface.Garden)mask[i]=2;
            }
            return mask;
        }
        static float Alpha(UrbanChunk c,byte[] mask,UrbanDecorationLibrary cfg,Vector2 p,UrbanRoadGeometry road,int gx,int gy)
        {
            float width=Mathf.Clamp(cfg.edgeWidth,.1f,1.5f);float n=Noise(c,p,.72f,84);
            float w=width*Mathf.Lerp(1,Mathf.Lerp(.32f,1.65f,n),Mathf.Clamp01(cfg.edgeRoughness));
            float dist=HardDistance(mask,p,w);
            // Rounded spline pavement plus hard ground tiles from the final surface mask.
            // Ignore the raster reservation completely; it is for navigation/plot safety.
            // Keep full alpha immediately under the pavement lip: the higher opaque
            // pavement mesh clips the transition exactly to its actual rendered boundary.
            if(road!=null)dist=Mathf.Min(dist,Mathf.Max(0,Sub==4?road.QuarterPavementDistance(gx,gy):road.PavementDistance(p)));
            return Mathf.Clamp01(cfg.edgeOpacity)*(1-Mathf.SmoothStep(0,1,dist/Mathf.Max(.01f,w)));
        }
        static int Transitions(UrbanChunk c,UrbanSurfaceLibrary lib,Transform parent,Material mat,List<Object> owned,ref Stats stats)
        {
            var cfg=lib.decorations;if(!cfg.enableTransitions||cfg.edgeOpacity<=0)return 0;
            var road=c.roads.Count>0?UrbanRoadGeometry.For(c):null;
            var mask=TransitionMask(c,lib,road!=null);
            var baseBatch=new Batch();var gardenBatch=new Batch();var soil=lib.soil;var tex=soil==null?null:soil.texture;
            Color tint=(soil==null?new Color(.48f,.34f,.23f):tex==null?soil.placeholder:soil.tint)*cfg.edgeTint;
            float repeat=Mathf.Max(.05f,cfg.dirtRepeat);Vector2 offset=new Vector2(c.coordinate.x*N,c.coordinate.y*N);int count=0;
            // Candidate cells use a conservative distance margin, not neighbour classes.
            // The maximum noise-modulated width is 1.65 * the selected width.
            float limit=Mathf.Clamp(cfg.edgeWidth,.1f,1.5f)*1.65f+.72f;
            // Adjacent cells share samples so their alpha is identical at the seam.
            int stride=N*Sub+1;var samples=new float[stride*stride];for(int i=0;i<samples.Length;i++)samples[i]=-1;
            var a=new float[(Sub+1)*(Sub+1)];
            using(UrbanGenerationProfile.Measure("Dirt boundary distance and alpha sampling"))for(int y=0;y<N;y++)for(int x=0;x<N;x++){
                byte type=mask[y*N+x];if(type!=1&&!(type==2&&cfg.blendGardenEdges))continue;
                var center=new Vector2(x+.5f,y+.5f);
                float pavement=road==null?float.PositiveInfinity:road.CellPavementDistance(x,y);
                // Entirely buried in pavement/asphalt: no visible transition here.
                // Leave more than a cell diagonal of underlap to allow mesh sampling error.
                if(pavement< -1.1f)continue;
                if(pavement>limit&&HardDistance(mask,center,limit+1)>limit)continue;
                var batch=type==2?gardenBatch:baseBatch;bool any=false;
                for(int sy=0;sy<=Sub;sy++)for(int sx=0;sx<=Sub;sx++){
                    int gx=x*Sub+sx,gy=y*Sub+sy,k=gy*stride+gx;
                    if(samples[k]<0)samples[k]=Alpha(c,mask,cfg,new Vector2(gx/(float)Sub,gy/(float)Sub),road,gx,gy);
                    a[sy*(Sub+1)+sx]=samples[k];
                }
                for(int sy=0;sy<Sub;sy++)for(int sx=0;sx<Sub;sx++){
                    int j=sy*(Sub+1)+sx;float aa=a[j],ab=a[j+1],ac=a[j+Sub+2],ad=a[j+Sub+1];
                    if(Mathf.Max(Mathf.Max(aa,ab),Mathf.Max(ac,ad))<=.002f)continue;
                    var p=new Vector2(x+sx/(float)Sub,y+sy/(float)Sub);var b=p+Vector2.right/Sub;var d=p+Vector2.up/Sub;var q=b+Vector2.up/Sub;
                    Color ca=tint,cb=tint,cc=tint,cd=tint;ca.a*=aa;cb.a*=ab;cc.a*=ac;cd.a*=ad;
                    batch.Quad(p,b,q,d,(p+offset)/repeat,(b+offset)/repeat,(q+offset)/repeat,(d+offset)/repeat,ca,cb,cc,cd);any=true;
                }
                if(any)count++;
            }
            // Existing sorting orders: base grass -20, plot grass -15, pavement -5/-6.
            using(UrbanGenerationProfile.Measure("Upload dirt transition meshes")){if(baseBatch.Render("Ground dirt transitions",parent,-19,mat,tex,owned))stats.meshBatches++;
            if(gardenBatch.Render("Garden dirt transitions",parent,-14,mat,tex,owned))stats.meshBatches++;}
            return count;
        }
        public static Stats Build(UrbanChunk c,UrbanSurfaceLibrary lib,Transform parent,List<Object> owned,float viewYaw=AftermathCamera.DefaultYaw,float viewPitch=AftermathCamera.DefaultPitch)
        {
            var stats=new Stats();if(lib==null||lib.decorations==null)return stats;var shader=Shader.Find("Aftermath/Urban Surface Unlit");if(shader==null||!shader.isSupported){Debug.LogWarning("Aftermath: ground decoration shader unavailable; skipping decoration visuals.");return stats;}var mat=new Material(shader){name="Ground decoration base"};owned.Add(mat);
            using(UrbanGenerationProfile.Measure("Dirt transition sampling and meshes"))stats.transitionCells=Transitions(c,lib,parent,mat,owned,ref stats);var batches=new Dictionary<(Texture2D,int),Batch>();var cameraRotation=Quaternion.Euler(viewPitch,viewYaw,0);var inverse=Quaternion.Inverse(WorldPlane.GridRotation);var billboardRight=inverse*(cameraRotation*Vector3.right);var billboardUp=inverse*(cameraRotation*Vector3.up);using(UrbanGenerationProfile.Measure("Vegetation scatter and batch assembly"))foreach(var p in Plan(c,lib)){int order=DrawOrder(p);var key=(p.texture,order);if(!batches.TryGetValue(key,out var batch)){batch=new Batch();batches.Add(key,batch);}batch.Add(p,billboardRight,billboardUp);if(p.dirt)stats.dirtPatches++;else stats.plants++;}
            using(UrbanGenerationProfile.Measure("Upload vegetation meshes"))foreach(var kv in batches)if(kv.Value.Render("Ground detail / "+kv.Key.Item1.name+" / "+kv.Key.Item2,parent,kv.Key.Item2,mat,kv.Key.Item1,owned))stats.meshBatches++;return stats;
        }
    }
}
