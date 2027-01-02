using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using Object=UnityEngine.Object;
using Placement=Aftermath.Prototype.UrbanGroundDecorations.Placement;
using Row=Aftermath.Prototype.Editor.TownshipBake.Row;

namespace Aftermath.Prototype.Editor
{
    // Share a continuous distance field between garden scatter and dirt transitions.
    internal sealed class TownshipDetails
    {
        const int N=TownshipChunk.Size, Sub=4, Stride=N*Sub+1;
        readonly TownshipChunk chunk;
        readonly TownshipRoadGeometry roads;
        readonly UrbanSurfaceLibrary lib;
        readonly UrbanDecorationLibrary cfg;
        readonly Vector2 origin;
        readonly float[] distance;
        readonly HashSet<int> foliage=new HashSet<int>();
        bool[] industrialBuffer;
        internal void ExcludeIndustry(Row row){
            if(!cfg||!TownshipConstruction.HasIndustry(row))return;
            industrialBuffer??=new bool[N*N];
            TownshipConstruction.IndustrialVegetationBuffer(industrialBuffer,N,origin,row);
        }
        internal void Foliage(int cell)=>foliage.Add(cell);


        public TownshipDetails(TownshipChunk c,TownshipRoadGeometry geometry,UrbanSurfaceLibrary library,bool enabled)
        {
            chunk=c; roads=geometry; lib=library;
            origin=(Vector2)c.coordinate*N;
            if (!enabled || !lib.decorations || !lib.decorations.enableDecorations) return;
            cfg=lib.decorations;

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

        // A single world-space pass covers open grass, gardens and slivers between plots.
        // Parcel reservations restrict trees, dirt patches and large bushes only.
        void Scatter(Action<Placement> emit,int first=0,int last=5,TownshipRiver river=null)
        {
            var c=chunk;
            var plants=new PlantIndex();
            var categories=new[]{cfg.dirtPatches,cfg.largeBushes,cfg.smallBushes,cfg.longGrass,cfg.shortGrass,cfg.weeds,cfg.riverbank,cfg.water};
            for(int k=first;k<=last;k++){
                var cat=categories[k];if(cat==null||!cat.enabled||cat.density<=0||cat.textures==null)continue;
                var textures=new List<Texture2D>();foreach(var t in cat.textures)if(t!=null&&!textures.Contains(t))textures.Add(t);if(textures.Count==0)continue;
                var weights=new float[textures.Count];var sizes=new float[textures.Count];float totalWeight=0;bool uniform=true;
                for(int i=0;i<textures.Count;i++){var variant=cat.variants==null?null:Array.Find(cat.variants,v=>v!=null&&v.texture==textures[i]);weights[i]=variant==null?1:Mathf.Max(0,variant.weight);sizes[i]=variant==null?1:Mathf.Max(.05f,variant.sizeMultiplier);totalWeight+=weights[i];if(weights[i]!=1)uniform=false;}if(totalWeight<=0)continue;
                bool shore=k==6, aquatic=k==7, riverside=shore||aquatic;
                bool grass=k>=3 && !riverside; bool dense=grass&&cfg.denseGrass; int attempts=shore?3:dense?Mathf.Clamp(cfg.grassAttempts,1,12):1;
                for(int y=0;y<N;y++)
                {
                    int start=0,stop=N;
                    if(riverside)
                    {
                        var banks=river.Banks(origin.y+y+.5f);
                        float pad=shore?cfg.riverbankWidth+1:1;
                        start=Mathf.Max(0,Mathf.FloorToInt(banks.x-origin.x-pad));
                        stop=Mathf.Min(N,Mathf.CeilToInt(banks.y-origin.x+pad));
                    }
                    for(int x=start;x<stop;x++){
                    int index=y*N+x;
                    bool bankGrass=grass&&river?.Active==true&&c.riverMargin?[index]==true;
                    if((k>=1&&!aquatic&&industrialBuffer!=null&&industrialBuffer[index])||c.hard[index] || (!grass&&foliage.Contains(index)) || (!bankGrass && !riverside && c.riverMargin?[index]==true) ||
                       (!bankGrass && !aquatic && c.navigation[index]==Tile.Divider) || ((k<2 || riverside) && c.reserved[index]))continue;

                    int wx=unchecked(x+c.coordinate.x*N),wy=unchecked(y+c.coordinate.y*N);
                    for(int attempt=0;attempt<attempts;attempt++){
                    int salt=1000+k*31+attempt*1009;
                    float spread=grass?Mathf.Clamp(cfg.grassScatterSpread,0f,1.8f):1f;
                    var p=new Vector2(x+.5f+(Rand(c.seed,wx,wy,salt+1)-.5f)*spread,y+.5f+(Rand(c.seed,wx,wy,salt+2)-.5f)*spread);
                    float noise=Noise(c,p,Mathf.Max(.05f,cfg.clusterSize),44);float cluster=Mathf.Lerp(1,Mathf.SmoothStep(.08f,1.8f,Mathf.InverseLerp(.22f,.78f,noise)),Mathf.Clamp01(cfg.clustering));
                    if(dense)cluster=Mathf.Lerp(1,Mathf.SmoothStep(.45f,2.4f,Mathf.InverseLerp(.2f,.8f,noise)),cfg.grassClusterStrength);

                    if (p.x<0 || p.y<0 || p.x>=N || p.y>=N || c.hard[(int)p.y*N+(int)p.x]) continue;
                    if(k>=1&&!aquatic&&industrialBuffer!=null&&industrialBuffer[(int)p.y*N+(int)p.x])continue;
                    if(!grass&&foliage.Contains((int)p.y*N+(int)p.x))continue;
                    if(grass&&river?.Active==true&&river.Clearance(origin+p)<0)continue;
                    if(riverside)
                    {
                        float bank=river.Clearance(origin+p);
                        if(shore ? bank<0 || bank>cfg.riverbankWidth : bank>=0 || bank< -5)continue;
                        float patch=Noise(c,p,Mathf.Max(1,cfg.clusterSize),k+218);
                        if(shore){
                            // Blend long runs with smaller clumps in seeded world coordinates.
                            float runs=Noise(c,p,Mathf.Max(9,cfg.clusterSize*2),823);
                            float cover=.6f*runs+.4f*patch;
                            if(cover<=.43f)continue;
                            cluster=Mathf.SmoothStep(0,3.2f,Mathf.InverseLerp(.43f,.64f,cover));
                        }else cluster=Mathf.SmoothStep(0,1.65f,Mathf.InverseLerp(.37f,.7f,patch));
                        float fraction=shore?bank/cfg.riverbankWidth:-bank/5;
                        cluster*=Mathf.Lerp(1,1-fraction,cat.edgeBias);
                    }
                    int px=Mathf.RoundToInt(p.x*Sub), py=Mathf.RoundToInt(p.y*Sub);
                    float clearance=Mathf.Min(distance[py*Stride+px],roads.QuarterPavementDistance(px,py));
                    if (clearance<=0) continue;
                    float edge=1-Mathf.Clamp01(clearance/3);float chance=Mathf.Clamp01(cat.density*cluster*(riverside?1:Mathf.Lerp(1, .65f+edge*2.2f,Mathf.Clamp01(cat.edgeBias))));
                    if(dense&&k==4)chance=Mathf.Max(chance,cfg.grassCoverageFloor);
                    if(Rand(c.seed,wx,wy,salt)>=chance)continue;
                    int chosen=(int)(Hash(c.seed,wx,wy,salt+3)%(uint)textures.Count);if(!uniform){float pick=Rand(c.seed,wx,wy,salt+3)*totalWeight;chosen=0;for(int i=0;i<weights.Length;i++){if(weights[i]<=0)continue;chosen=i;pick-=weights[i];if(pick<0)break;}}var tex=textures[chosen];float lo=Mathf.Max(.1f,Mathf.Min(cat.minScale,cat.maxScale)),hi=Mathf.Max(lo,Mathf.Max(cat.minScale,cat.maxScale));float width=Mathf.Max(.05f,cat.width)*Mathf.Lerp(lo,hi,Rand(c.seed,wx,wy,salt+4))*sizes[chosen];var size=new Vector2(width,width*tex.height/(float)tex.width);float angle=cat.randomRotation?Rand(c.seed,wx,wy,salt+5)*360:0;var ext=Extents(size,angle);

                    bool billboard=k==1 || k==2 || k==5 || shore;
                    float radius=billboard ? width*.5f : ext.magnitude;
                    if (clearance<radius+.17f) continue;
                    // Maximum bank slope is below .8. Keep the complete rotated
                    // floating card inside the bank, even at a section join.
                    if(aquatic && -river.Clearance(origin+p)<size.magnitude*.65f)continue;
                    if(riverside && clearance<radius+.6f)continue;
                    if (k<2 && c.reserved[(int)p.y*N+(int)p.x]) continue;
                    if(k!=0 && (!dense || Rand(c.seed,wx,wy,salt+6)>=cfg.grassOverlap) &&
                        plants.Overlap(p,ext,Mathf.Clamp(cfg.plantClearance,0,.5f),shore)) continue;
                    var item=new Placement{texture=tex,center=p,size=size,angle=angle,tint=cat.tint,
                        garden=c.reserved[index],dirt=k==0,category=k};
                    emit(item);
                    if(!dense || cfg.grassOverlap<1) plants.Add(item);
                    }
                    }
                }
            }
        }

        // Same mesh conventions as UrbanGroundDecorations, isolated from the fallback.
        static int DrawOrder(Placement p)=>p.dirt?(p.garden?-13:-18):p.category==1?1:-11;
        static uint Hash(int seed,int x,int y,int salt){unchecked{uint h=(uint)seed;h=(h^(uint)x)*16777619u;h=(h^(uint)y)*16777619u;h=(h^(uint)salt)*16777619u;h^=h>>16;h*=0x7feb352du;h^=h>>15;h*=0x846ca68bu;return h^(h>>16);}}
        static float Rand(int seed,int x,int y,int salt)=>(Hash(seed,x,y,salt)&0xffffffu)/16777216f;
        static float Noise(TownshipChunk c,Vector2 p,float size,int salt){float ox=Rand(c.seed,0,0,salt)*512,oy=Rand(c.seed,0,0,salt+1)*512;return Mathf.Clamp01(Mathf.PerlinNoise((p.x+c.coordinate.x*N)/size+ox,(p.y+c.coordinate.y*N)/size+oy));}
        static Vector2 Extents(Vector2 size,float angle){float a=angle*Mathf.Deg2Rad,s=Mathf.Abs(Mathf.Sin(a)),c=Mathf.Abs(Mathf.Cos(a));return new Vector2(c*size.x+s*size.y,s*size.x+c*size.y)*.5f;}
        sealed class PlantIndex {
            const float Bucket=2f;
            readonly Dictionary<Vector2Int,List<Placement>> buckets=new Dictionary<Vector2Int,List<Placement>>();
            static int Cell(float v)=>Mathf.FloorToInt(v/Bucket);
            public void Add(Placement p){if(p.dirt)return;var e=Extents(p.size,p.angle);for(int y=Cell(p.center.y-e.y);y<=Cell(p.center.y+e.y);y++)for(int x=Cell(p.center.x-e.x);x<=Cell(p.center.x+e.x);x++){var key=new Vector2Int(x,y);if(!buckets.TryGetValue(key,out var list)){list=new List<Placement>();buckets.Add(key,list);}list.Add(p);}}
            public bool Overlap(Vector2 center,Vector2 ext,float clearance,bool shore){var q=ext+Vector2.one*clearance;for(int y=Cell(center.y-q.y);y<=Cell(center.y+q.y);y++)for(int x=Cell(center.x-q.x);x<=Cell(center.x+q.x);x++)if(buckets.TryGetValue(new Vector2Int(x,y),out var list))foreach(var p in list){
                    // Reeds can grow through grass and weeds, but leave other plants intact.
                    if(shore&&p.category>=3&&p.category<=5)continue;
                    var e=Extents(p.size,p.angle)+q;
                    if(shore&&p.category==6)e*=.58f;
                    var d=p.center-center;if(Mathf.Abs(d.x)<e.x&&Mathf.Abs(d.y)<e.y)return true;}return false;}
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
                if (d<=0 || d>=reach) continue;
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

        public int Plants(TownshipPayload output,TownshipBake.Options opt,TownshipRiver river)
        {
            if(!cfg || !opt.vegetation) return 0;
            var shader=Shader.Find("Aftermath/Township Plants");
            if(!shader) throw new InvalidOperationException("Missing Township plant shader");
            var groups=new Dictionary<(Texture2D,int,bool),List<TownshipPlants.Plant>>();
            int count=0;
            Scatter(p=>{
                var key=(p.texture,p.category,p.category>=6 && Rand(chunk.seed,(int)(p.center.x*100),(int)(p.center.y*100),923)<.4f);
                if(!groups.TryGetValue(key,out var list)) groups[key]=list=new List<TownshipPlants.Plant>();
                list.Add(new TownshipPlants.Plant{point=p.center,size=p.size,angle=p.angle,
                    rank=Rand(chunk.seed,(int)(p.center.x*1000),(int)(p.center.y*1000),p.category+713)});
                count++;
            },1,river?.Active==true?7:5,river);
            var cats=new[]{cfg.dirtPatches,cfg.largeBushes,cfg.smallBushes,cfg.longGrass,cfg.shortGrass,cfg.weeds,cfg.riverbank,cfg.water};
            foreach(var group in groups)
            {
                var (tex,k,shade)=group.Key;
                int lod=k==6?2:k==7?3:k;
                output.plants.Add(new TownshipPayload.Plants{
                    texture=tex,tint=shade?cats[k].tint*new Color(.78f,.86f,.73f):cats[k].tint,range=opt.ranges[lod],zoom=opt.zoomLimits[lod],
                    floating=k==7,upright=k<=2 || k==5 || k==6,z=k>=5?-.01f:k<=2?-.015f:WorldPlane.GroundOverlayLocalZ(-11),
                    records=group.Value.ToArray()});
            }
            output.wind=opt.wind;
            output.plantShader=shader;
            return count;
        }

        public void Render(Transform grid,Material material,List<Object> owned,bool dirtOnly=false,TownshipPayload output=null)
        {
            if (!cfg) return;

            var batches=new Dictionary<(Texture2D,int),Batch>();
            var camera=Quaternion.Inverse(WorldPlane.GridRotation)*Quaternion.Euler(AftermathCamera.DefaultPitch,AftermathCamera.DefaultYaw,0);
            var right=camera*Vector3.right;
            var up=camera*Vector3.up;
            void Add(Placement item)
            {
                if(output)
                {
                    Vector2 forward=Quaternion.Euler(0,0,item.angle)*Vector3.up;
                    output.AddMark(item.texture,DrawOrder(item),item.center,forward,item.size,1,item.tint);
                    return;
                }
                var key=(item.texture,DrawOrder(item));
                if (!batches.TryGetValue(key,out var batch)) batches.Add(key,batch=new Batch());
                batch.Add(item,right,up);
            }
            Scatter(Add,0,dirtOnly?0:5);
            if (cfg.enableTransitions && cfg.edgeOpacity>0) Dirt(grid,material,owned);
            foreach(var pair in batches)
                pair.Value.Render("Township vegetation / "+pair.Key.Item1.name,grid,pair.Key.Item2,material,pair.Key.Item1,owned);
        }
    }
}
