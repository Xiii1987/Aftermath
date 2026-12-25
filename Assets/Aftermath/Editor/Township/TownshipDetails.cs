using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using Object=UnityEngine.Object;
using Placement=Aftermath.Prototype.UrbanGroundDecorations.Placement;
using Row=Aftermath.Prototype.Editor.TownshipBake.Row;

namespace Aftermath.Prototype.Editor
{
    // Preserve the existing scatter for open land. Gardens are sampled before
    // rotation, while the dirt field is sampled in continuous chunk coordinates.
    internal sealed class TownshipDetails
    {
        const int N=UrbanChunk.Size, Sub=4, Stride=N*Sub+1;
        readonly UrbanChunk chunk;
        readonly TownshipRoadGeometry roads;
        readonly UrbanSurfaceLibrary lib;
        readonly UrbanDecorationLibrary cfg;
        readonly Vector2 origin;
        readonly float[] distance;
        readonly List<Placement> garden=new List<Placement>();

        public TownshipDetails(UrbanChunk c,TownshipRoadGeometry geometry,UrbanSurfaceLibrary library,bool enabled)
        {
            chunk=c; roads=geometry; lib=library;
            origin=(Vector2)c.coordinate*N;
            if (!enabled || !lib.decorations || !lib.decorations.enableDecorations) return;
            cfg=lib.decorations;
            if (!cfg.enableTransitions || cfg.edgeOpacity<=0) return;
            distance=new float[Stride*Stride];
            for(int i=0;i<distance.Length;i++) distance[i]=100;
        }

        public void Hard(Row row,float x,float y,float height=1)
        {
            if (distance==null) return;
            Vector2 centre=row.origin-origin+row.right*(x+.5f)+row.Away*(y+height*.5f);
            float reach=Mathf.Clamp(cfg.edgeWidth,.1f,1.5f)*1.65f+.75f+height*.5f;
            int minX=Mathf.Max(0,Mathf.FloorToInt((centre.x-reach)*Sub));
            int maxX=Mathf.Min(Stride-1,Mathf.CeilToInt((centre.x+reach)*Sub));
            int minY=Mathf.Max(0,Mathf.FloorToInt((centre.y-reach)*Sub));
            int maxY=Mathf.Min(Stride-1,Mathf.CeilToInt((centre.y+reach)*Sub));
            for(int j=minY;j<=maxY;j++)
            for(int i=minX;i<=maxX;i++)
            {
                var delta=new Vector2(i/(float)Sub,j/(float)Sub)-centre;
                float a=Mathf.Abs(Vector2.Dot(delta,row.right))-.5f;
                float b=Mathf.Abs(Vector2.Dot(delta,row.Away))-height*.5f;
                float d=a>0 && b>0 ? Mathf.Sqrt(a*a+b*b) : Mathf.Max(a,b);
                int k=j*Stride+i;
                distance[k]=Mathf.Min(distance[k],d);
            }
        }

        public void Garden(Row row,UrbanPlot plot,bool[] allowed,int salt)
        {
            if (!cfg) return;
            var rng=new System.Random(unchecked(chunk.seed*486187739+salt));
            float Next()=>(float)rng.NextDouble();
            var categories=new[]{cfg.smallBushes,cfg.longGrass,cfg.shortGrass,cfg.weeds};
            var plants=new PlantIndex();
            for(int category=0;category<categories.Length;category++)
            {
                var cat=categories[category];
                if (cat==null || !cat.enabled || cat.density<=0 || cat.textures==null) continue;
                var textures=new List<Texture2D>();
                foreach(var t in cat.textures) if (t && !textures.Contains(t)) textures.Add(t);
                if (textures.Count==0) continue;
                float total=0;
                var weights=new float[textures.Count];
                var scales=new float[textures.Count];
                for(int i=0;i<textures.Count;i++)
                {
                    var variant=cat.variants==null?null:Array.Find(cat.variants,v=>v!=null && v.texture==textures[i]);
                    total+=variant==null?1:Mathf.Max(0,variant.weight);
                    weights[i]=total; scales[i]=variant==null?1:Mathf.Max(.05f,variant.sizeMultiplier);
                }
                if (total<=0) continue;
                bool dense=category>0 && cfg.denseGrass;
                int attempts=dense?Mathf.Clamp(cfg.grassAttempts,1,12):1;
                for(int cell=0;cell<allowed.Length;cell++)
                {
                    if (!allowed[cell]) continue;
                    for(int n=0;n<attempts;n++)
                    {
                        float chance=dense && category==2 ? Mathf.Max(cat.density,cfg.grassCoverageFloor) : cat.density;
                        if (Next()>=chance) continue;
                        float pick=Next()*total;
                        int i=0;
                        while(i<weights.Length-1 && weights[i]<=pick) i++;
                        var texture=textures[i];
                        float width=cat.width*scales[i]*Mathf.Lerp(cat.minScale,cat.maxScale,Next());
                        var size=new Vector2(width,width*texture.height/(float)texture.width);
                        float angle=cat.randomRotation?Next()*360:0;
                        float spread=category==0?1:cfg.grassScatterSpread;
                        var p=new Vector2(cell%plot.width+.5f+(Next()-.5f)*spread,
                            cell/plot.width+.5f+(Next()-.5f)*spread);
                        // Billboards need base clearance; their height extends upward.
                        var ext=category==0 || category==3 ? Vector2.one*width*.5f : Extents(size,angle);
                        if (!Fits(allowed,plot.width,p,ext)) continue;
                        if ((!dense || Next()>=cfg.grassOverlap) && plants.Overlap(p,ext,cfg.plantClearance)) continue;
                        var item=new Placement{category=category+2,center=p,size=size,texture=texture,angle=angle,tint=cat.tint,garden=true};
                        if (!dense || cfg.grassOverlap<1) plants.Add(item);
                        item.center=row.origin+row.right*(plot.front.x+p.x)+row.Away*p.y-origin;
                        item.angle+=Mathf.Atan2(row.right.y,row.right.x)*Mathf.Rad2Deg;
                        if (item.center.x>=0 && item.center.y>=0 && item.center.x<N && item.center.y<N) garden.Add(item);
                    }
                }
            }
        }

        internal static bool Fits(bool[] mask,int width,Vector2 point,Vector2 half)
        {
            var lo=Vector2Int.FloorToInt(point-half);
            var hi=Vector2Int.FloorToInt(point+half);
            if (lo.x<0 || lo.y<0 || hi.x>=width || hi.y>=mask.Length/width) return false;
            for(int y=lo.y;y<=hi.y;y++)
            for(int x=lo.x;x<=hi.x;x++) if (!mask[y*width+x]) return false;
            return true;
        }

        // Same mesh conventions as UrbanGroundDecorations, isolated from the fallback.
        static int DrawOrder(Placement p)=>p.dirt?(p.garden?-13:-18):p.category==1?1:-11;
        static uint Hash(int seed,int x,int y,int salt){unchecked{uint h=(uint)seed;h=(h^(uint)x)*16777619u;h=(h^(uint)y)*16777619u;h=(h^(uint)salt)*16777619u;h^=h>>16;h*=0x7feb352du;h^=h>>15;h*=0x846ca68bu;return h^(h>>16);}}
        static float Rand(int seed,int x,int y,int salt)=>(Hash(seed,x,y,salt)&0xffffffu)/16777216f;
        static float Noise(UrbanChunk c,Vector2 p,float size,int salt){float ox=Rand(c.seed,0,0,salt)*512,oy=Rand(c.seed,0,0,salt+1)*512;return Mathf.Clamp01(Mathf.PerlinNoise((p.x+c.coordinate.x*N)/size+ox,(p.y+c.coordinate.y*N)/size+oy));}
        static Vector2 Extents(Vector2 size,float angle){float a=angle*Mathf.Deg2Rad,s=Mathf.Abs(Mathf.Sin(a)),c=Mathf.Abs(Mathf.Cos(a));return new Vector2(c*size.x+s*size.y,s*size.x+c*size.y)*.5f;}
        sealed class PlantIndex {
            const float Bucket=2f;
            readonly Dictionary<Vector2Int,List<Placement>> buckets=new Dictionary<Vector2Int,List<Placement>>();
            static int Cell(float v)=>Mathf.FloorToInt(v/Bucket);
            public void Add(Placement p){if(p.dirt)return;var e=Extents(p.size,p.angle);for(int y=Cell(p.center.y-e.y);y<=Cell(p.center.y+e.y);y++)for(int x=Cell(p.center.x-e.x);x<=Cell(p.center.x+e.x);x++){var key=new Vector2Int(x,y);if(!buckets.TryGetValue(key,out var list)){list=new List<Placement>();buckets.Add(key,list);}list.Add(p);}}
            public bool Overlap(Vector2 center,Vector2 ext,float clearance){var q=ext+Vector2.one*clearance;for(int y=Cell(center.y-q.y);y<=Cell(center.y+q.y);y++)for(int x=Cell(center.x-q.x);x<=Cell(center.x+q.x);x++)if(buckets.TryGetValue(new Vector2Int(x,y),out var list))foreach(var p in list){var e=Extents(p.size,p.angle)+q;var d=p.center-center;if(Mathf.Abs(d.x)<e.x&&Mathf.Abs(d.y)<e.y)return true;}return false;}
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
                    if (!p.garden) { Limit(-half);Limit(half);Limit(half+rise);Limit(-half+rise); }
                    half*=Mathf.Clamp01(scale);rise*=Mathf.Clamp01(scale);
                    Quad(basePoint-half,basePoint+half,basePoint+half+rise,basePoint-half+rise,Vector2.zero,Vector2.right,Vector2.one,Vector2.up,p.tint,p.tint,p.tint,p.tint);return;
                }
                var q=Quaternion.Euler(0,0,p.angle);var h=p.size*.5f;Vector2 a=p.center+(Vector2)(q*new Vector3(-h.x,-h.y)),b=p.center+(Vector2)(q*new Vector3(h.x,-h.y)),c=p.center+(Vector2)(q*new Vector3(h.x,h.y)),d=p.center+(Vector2)(q*new Vector3(-h.x,h.y));Quad(a,b,c,d,Vector2.zero,Vector2.right,Vector2.one,Vector2.up,p.tint,p.tint,p.tint,p.tint);}
            public bool Render(string name,Transform parent,int order,Material source,Texture2D tex,List<Object> owned){if(vertices.Count==0)return false;var mesh=new Mesh{name=name+" Mesh",indexFormat=vertices.Count>65535?IndexFormat.UInt32:IndexFormat.UInt16};mesh.SetVertices(vertices);mesh.SetUVs(0,uv);mesh.SetColors(colors);mesh.SetTriangles(triangles,0);mesh.RecalculateBounds();owned.Add(mesh);var mat=new Material(source){name=name+" Material"};owned.Add(mat);mat.SetTexture("_MainTex",tex!=null?tex:Texture2D.whiteTexture);mat.SetColor("_Color",Color.white);var go=new GameObject(name);go.transform.SetParent(parent,false);// Ground and garden overlays use the same millimetre-scale depth convention.
                go.transform.localPosition=new Vector3(0,0,WorldPlane.GroundOverlayLocalZ(order));go.AddComponent<MeshFilter>().sharedMesh=mesh;var r=go.AddComponent<MeshRenderer>();r.sharedMaterial=mat;r.sortingOrder=order;r.shadowCastingMode=ShadowCastingMode.Off;r.receiveShadows=false;return true;}
        }

        void Dirt(Transform grid,Material material,List<Object> owned)
        {
            if (distance==null) return;
            var soil=lib.soil;
            var texture=soil?soil.texture:null;
            Color tint=(soil ? (texture ? soil.tint : soil.placeholder) : new Color(.48f,.34f,.23f))*cfg.edgeTint;
            float repeat=Mathf.Max(.05f,cfg.dirtRepeat);
            float width=Mathf.Clamp(cfg.edgeWidth,.1f,1.5f);
            float reach=width*1.65f;
            var batch=new Batch();
            // Sample exact spline and rotated surface distances in the same field.
            // No metre-cell reservation participates in the visible transition.
            for(int y=0;y<Stride;y++)
            for(int x=0;x<Stride;x++)
            {
                int i=y*Stride+x;
                float d=distance[i];
                if (roads.routes.Count>0 && roads.CellPavementDistance(Mathf.Min(x/Sub,N-1),Mathf.Min(y/Sub,N-1))<reach+1)
                    d=Mathf.Min(d,roads.QuarterPavementDistance(x,y));
                distance[i]=0;
                if (d<-.05f || d>=reach) continue;
                float noise=Noise(chunk,new Vector2(x,y)/Sub,.72f,84);
                float w=width*Mathf.Lerp(1,Mathf.Lerp(.32f,1.65f,noise),Mathf.Clamp01(cfg.edgeRoughness));
                distance[i]=Mathf.Clamp01(cfg.edgeOpacity)*(1-Mathf.SmoothStep(0,1,Mathf.Clamp01(d/w)));
            }
            Color Shade(int index) { Color colour=tint; colour.a*=distance[index]; return colour; }
            for(int y=0;y<Stride-1;y++)
            for(int x=0;x<Stride-1;x++)
            {
                int i=y*Stride+x;
                if (distance[i]+distance[i+1]+distance[i+Stride]+distance[i+Stride+1]<=.002f) continue;
                Vector2 a=new Vector2(x,y)/Sub,b=a+Vector2.right/Sub,c=a+Vector2.one/Sub,d=a+Vector2.up/Sub;
                batch.Quad(a,b,c,d,(a+origin)/repeat,(b+origin)/repeat,(c+origin)/repeat,(d+origin)/repeat,
                    Shade(i),Shade(i+1),Shade(i+Stride+1),Shade(i+Stride));
            }
            batch.Render("Township dirt edges",grid,-19,material,texture,owned);
        }

        public void Render(Transform grid,Material material,List<Object> owned)
        {
            if (!cfg) return;
            Dirt(grid,material,owned);
            var batches=new Dictionary<(Texture2D,int),Batch>();
            var camera=Quaternion.Inverse(WorldPlane.GridRotation)*Quaternion.Euler(AftermathCamera.DefaultPitch,AftermathCamera.DefaultYaw,0);
            var right=camera*Vector3.right;
            var up=camera*Vector3.up;
            void Add(Placement item)
            {
                var key=(item.texture,DrawOrder(item));
                if (!batches.TryGetValue(key,out var batch)) batches.Add(key,batch=new Batch());
                batch.Add(item,right,up);
            }
            foreach(var item in UrbanGroundDecorations.Plan(chunk,lib)) Add(item);
            foreach(var item in garden) Add(item);
            foreach(var pair in batches)
                pair.Value.Render("Township vegetation / "+pair.Key.Item1.name,grid,pair.Key.Item2,material,pair.Key.Item1,owned);
        }
    }
}
