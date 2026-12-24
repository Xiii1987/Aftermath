using System.Collections.Generic;
using UnityEngine;
using Aftermath.Buildings;
using Aftermath.BuildingWorkshop;
using Object=UnityEngine.Object;

namespace Aftermath.Prototype
{
    // Visual-only. The plot packer and Town remain authoritative for gameplay.
    public sealed class UrbanBuildingVisuals
    {
        readonly bool[] spawned;
        readonly List<GameObject> roofs=new List<GameObject>();
        readonly Dictionary<BuildingTemplate,Mesh> roofMeshes=new Dictionary<BuildingTemplate,Mesh>();
        readonly Dictionary<BuildingTemplate,Mesh> propMeshes=new Dictionary<BuildingTemplate,Mesh>();
        readonly List<Object> owned;
        readonly GameObject root;
        readonly Dictionary<(Vector2Int,Vector2Int),WorkshopBuilding.BoundaryVisual> sharedBoundary=new Dictionary<(Vector2Int,Vector2Int),WorkshopBuilding.BoundaryVisual>();
        readonly List<(Vector2Int vertex,GameObject visual)> pendingPosts=new List<(Vector2Int,GameObject)>();
        readonly HashSet<Vector2Int> wallTerminations=new HashSet<Vector2Int>();
        readonly HashSet<(Vector2Int,Vector2Int)> sharedWalls=new HashSet<(Vector2Int,Vector2Int)>();
        static (Vector2Int,Vector2Int) EdgeKey(Vector2Int a,Vector2Int b)=>a.x<b.x||a.x==b.x&&a.y<b.y?(a,b):(b,a);
        static Vector2Int Vertex(Vector2Int p,Vector3 position,Quaternion rotation,Vector3 scale){
            var v=position+rotation*Vector3.Scale(new Vector3(p.x,p.y,0),scale);
            return new Vector2Int(Mathf.RoundToInt(v.x),Mathf.RoundToInt(v.y));
        }
        static void VisitWallEdges(UrbanChunk chunk,System.Action<Vector2Int,Vector2Int,WorkshopWall> visit){
            // No extra wall scan for legacy worlds without authored fences.
            if(!chunk.plots.Exists(p=>p.template!=null&&p.template.boundaries!=null&&p.template.boundaries.Count>0))return;
            foreach(var plot in chunk.plots){
                var t=plot.template;if(!ValidPrefab(t))continue;
                var meta=t.visualPrefab.GetComponent<WorkshopBuilding>();
                if(meta.storeys==null||meta.storeys.Length==0||meta.storeys[0]?.walls==null)continue;
                Pose(plot,t,out var pos,out var rot,out var scale);
                foreach(var wall in meta.storeys[0].walls){
                    if(wall==null)continue;
                    var a=new Vector2Int(wall.x,wall.y);var b=a+(wall.vertical?Vector2Int.up:Vector2Int.right);
                    visit(Vertex(a,pos,rot,scale),Vertex(b,pos,rot,scale),wall);
                }
            }
        }
        void CollectWallEdges(UrbanChunk chunk)=>VisitWallEdges(chunk,(a,b,wall)=>sharedWalls.Add(EdgeKey(a,b)));
        // The generated navigation must not retain a hidden fence across a door.
        // Solid walls keep their existing logical barrier even when the visual
        // fence is redundant.
        internal static void ReconcileDoorBoundaries(UrbanChunk chunk){
            VisitWallEdges(chunk,(a,b,wall)=>{
                if(wall.kind!=WallKind.Door&&!wall.hasShop)return;
                var key=EdgeKey(a,b);
                var cell=key.Item1;
                var other=cell-(key.Item2.x==cell.x?Vector2Int.right:Vector2Int.up);
                if((UrbanChunk.In(cell)&&chunk.navigation[UrbanChunk.I(cell)]==Tile.Door)||
                   (UrbanChunk.In(other)&&chunk.navigation[UrbanChunk.I(other)]==Tile.Door))
                    BoundaryTraversal.Clear(chunk.boundaryEdges,UrbanChunk.Size,UrbanChunk.Size,cell,other);
            });
        }
        void ShareBoundaries(WorkshopBuilding meta,Vector3 position,Quaternion rotation,Vector3 scale){
            if(meta.boundaryVisuals==null)return;
            foreach(var part in meta.boundaryVisuals){
                if(part.visual==null||part.bollard)continue;
                var a=Vertex(part.a,position,rotation,scale);var b=Vertex(part.b,position,rotation,scale);
                if(part.post){pendingPosts.Add((a,part.visual));continue;}
                // Resolve native 2 m panels per metre, even against staggered neighbours.
                // A fence always blocks, so an accepted half cannot later lose to a gate.
                if((b-a).sqrMagnitude==4){
                    var mid=(a+b)/2;
                    bool left=Claim(a,mid,part),right=Claim(mid,b,part);
                    if(!left&&!right)part.visual.SetActive(false);
                    else if(left!=right){
                        var tr=part.visual.transform;
                        var offset=(Vector2)(part.b-part.a)*(left?-.25f:.25f);
                        tr.localPosition+=new Vector3(offset.x,offset.y,0);
                        tr.localScale=Vector3.Scale(tr.localScale,new Vector3(.5f,1,1));
                    }
                }else if(!Claim(a,b,part))part.visual.SetActive(false);
            }
        }
        void FinishBoundaryPosts(){
            // A wall can replace an entire run, including the posts. Wait until all
            // plots have claimed their surviving panels/gates, including half panels.
            var needed=new HashSet<Vector2Int>();
            foreach(var edge in sharedBoundary.Keys){
                needed.Add(edge.Item1);needed.Add(edge.Item2);
            }
            // Keep one authored end post where a surviving fence terminates at a wall.
            // Do not retain posts for completely redundant wall-length fences.
            foreach(var post in pendingPosts)
                if(!needed.Remove(post.vertex))post.visual.SetActive(false);
            foreach(var vertex in needed){
                if(!wallTerminations.Contains(vertex))continue;
                int closest=int.MaxValue;GameObject template=null;Vector2Int source=default;
                foreach(var post in pendingPosts){int distance=(post.vertex-vertex).sqrMagnitude;if(distance<closest){closest=distance;template=post.visual;source=post.vertex;}}
                if(!template||closest>4)continue;
                var extra=Object.Instantiate(template,template.transform.parent);
                var delta=vertex-source;extra.transform.position=template.transform.position+root.transform.TransformVector(new Vector3(delta.x,delta.y,0));extra.SetActive(true);
            }
            wallTerminations.Clear();
            pendingPosts.Clear();
        }
        bool Claim(Vector2Int a,Vector2Int b,WorkshopBuilding.BoundaryVisual part){
                var key=EdgeKey(a,b);
                if(sharedWalls.Contains(key)){wallTerminations.Add(a);wallTerminations.Add(b);return false;}
                if(sharedBoundary.TryGetValue(key,out var existing)){
                    // A solid boundary wins over an open gate: navigation is an OR of the two plots.
                    if(part.blocks&&!existing.blocks){existing.visual.SetActive(false);sharedBoundary[key]=part;}
                    else return false;
                }else sharedBoundary.Add(key,part);
                return true;
        }
        Material defaultRoof,defaultProp,commercialProp;
        bool roofVisible;
        public int Count {get;private set;}
        public bool HasModel(int plotId)=>plotId>=0&&plotId<spawned.Length&&spawned[plotId];

        public static bool ValidPrefab(BuildingTemplate t)
        {
            if(t==null||t.visualPrefab==null)return false;
            var m=t.visualPrefab.GetComponent<WorkshopBuilding>();
            return m!=null&&m.entrance!=null&&m.plotSize==new Vector2Int(t.width,t.height)&&BuildingBoundary.SameList(t.boundaries,m.bakedBoundaries);
        }

        // The Workshop authors in local XY, with negative Z representing height.
        // The rotated Urban Grid maps that basis to XZ ground / positive world Y.
        // Apply the SAME continuous-cell transform as DesignerPlotPacker.Norm and At.
        public static void Pose(UrbanPlot p,BuildingTemplate t,out Vector3 localPosition,out Quaternion localRotation)
            =>Pose(p,t,out localPosition,out localRotation,out _);
        public static void Pose(UrbanPlot p,BuildingTemplate t,out Vector3 localPosition,out Quaternion localRotation,out Vector3 scale)
        {
            int normalTurn=0;Vector2 offset=Vector2.zero;
            switch(t.frontage){
                case Frontage.East:normalTurn=1;offset=new Vector2(0,t.width);break;
                case Frontage.North:normalTurn=2;offset=new Vector2(t.width,t.height);break;
                case Frontage.West:normalTurn=3;offset=new Vector2(t.height,0);break;
            }
            scale=Vector3.one;
            if(p.mirrored){
                bool sideways=normalTurn%2!=0;
                offset.x=(sideways?t.height:t.width)-offset.x;
                if(sideways)scale.y=-1;else scale.x=-1;
            }
            int plotTurn=p.away==Vector2Int.up?0:p.away==Vector2Int.right?1:p.away==Vector2Int.down?2:3;
            Vector2 corner=(Vector2)p.front+Vector2.one*.5f-((Vector2)p.right+(Vector2)p.away)*.5f;
            Vector2 origin=corner+(Vector2)p.right*offset.x+(Vector2)p.away*offset.y;
            localPosition=new Vector3(origin.x,origin.y,0);
            localRotation=Quaternion.Euler(0,0,-90*(normalTurn+plotTurn));
        }

        public UrbanBuildingVisuals(UrbanChunk chunk,Transform grid,List<Object> owned)
        {
            this.owned=owned;
            spawned=new bool[chunk.plots.Count];
            root=new GameObject("3D buildings");root.transform.SetParent(grid,false);
            CollectWallEdges(chunk);
            var usedNames=new HashSet<string>(System.StringComparer.OrdinalIgnoreCase);
            var fonts=new Dictionary<Font,Material>();
            foreach(var p in chunk.plots){
                var t=p.template;if(!ValidPrefab(t))continue;
                // Generated previews are independent scene snapshots; mesh and material assets stay shared.
                var go=Object.Instantiate(t.visualPrefab,root.transform,false);
                Pose(p,t,out var position,out var rotation,out var scale);
                go.name=p.id+" "+t.displayName;
                go.transform.localPosition=position;go.transform.localRotation=rotation;go.transform.localScale=scale;
                // Independent per-plot visual streams leave town layout and simulation RNG untouched.
                int seed=unchecked(chunk.seed*486187739+p.id*16777619+p.front.x*397+p.front.y);
                var rng=new System.Random(seed);
                p.businessName=null;
                foreach(var sign in go.GetComponentsInChildren<ShopSign>(true)){
                    if(sign.settings==null||!sign.settings.lettering)continue;
                    if(sign.settings.UsesName&&string.IsNullOrEmpty(p.businessName))p.businessName=ShopSign.Choose(sign.settings,rng,usedNames);
                    sign.Letter(p.businessName,p.mirrored,rng,fonts,owned);
                }
                int index=0;
                foreach(var prop in go.GetComponentsInChildren<PropInstance>(true))
                    prop.Populate(unchecked(seed+7919*(++index)));
                // V2 authored ground is a separate flat mesh; align only that
                // child to terrain, leaving the building and interior floor intact.
                var authoredGround=go.transform.Find("Authored ground");
                if(authoredGround!=null){
                    var filter=authoredGround.GetComponent<MeshFilter>();
                    if(filter!=null&&filter.sharedMesh!=null){
                        var offset=authoredGround.localPosition;
                        offset.z=WorldPlane.TerrainLocalZ-filter.sharedMesh.bounds.center.z;
                        authoredGround.localPosition=offset;
                    }
                }
                // No physics authority: prefab colliders must not affect the simulation.
                foreach(var c in go.GetComponentsInChildren<Collider>(true))if(c.enabled)c.enabled=false;
                foreach(var c in go.GetComponentsInChildren<Collider2D>(true))if(c.enabled)c.enabled=false;
                foreach(var body in go.GetComponentsInChildren<Rigidbody>(true)){body.useGravity=false;body.isKinematic=true;}
                foreach(var body in go.GetComponentsInChildren<Rigidbody2D>(true))body.simulated=false;
                var meta=go.GetComponent<WorkshopBuilding>();
                ShareBoundaries(meta,position,rotation,scale);
                var roof=meta.roof!=null&&meta.roof!=go?meta.roof:MakeRoof(t,go.transform);
                MakeProps(t,meta,go.transform);
                if(roof!=null){roof.SetActive(false);roofs.Add(roof);}
                spawned[p.id]=true;Count++;
            }
            FinishBoundaryPosts();
        }

        // Bind existing baked objects, including Workshop upper storeys and roofs.
        public UrbanBuildingVisuals(UrbanChunk chunk,Transform grid){
            owned=new List<Object>();spawned=new bool[chunk.plots.Count];
            var container=grid.Find("3D buildings");if(container==null)throw new System.InvalidOperationException("Baked building hierarchy missing.");
            root=container.gameObject;
            foreach(Transform child in container){
                int space=child.name.IndexOf(' ');
                if(space<=0||!int.TryParse(child.name.Substring(0,space),out int id)||id<0||id>=spawned.Length)continue;
                if(spawned[id])throw new System.InvalidOperationException("Duplicate baked building "+id);
                spawned[id]=true;Count++;
                var meta=child.GetComponent<WorkshopBuilding>();var roof=meta!=null&&meta.roof!=null&&meta.roof!=child.gameObject?meta.roof:child.Find("Roof (shared visual)")?.gameObject;
                if(roof!=null)roofs.Add(roof);
            }
            roofVisible=false;
        }
        GameObject MakeRoof(BuildingTemplate t,Transform parent)
        {
            if(!roofMeshes.TryGetValue(t,out var mesh)){
                var verts=new List<Vector3>();var uv=new List<Vector2>();var indices=new List<int>();
                float z=-(Mathf.Max(.5f,t.visualWallHeight)+.02f);
                foreach(var p in t.placements){
                    if(p==null||p.piece==null||p.piece.layer!=BuildingLayer.Roof)continue;
                    int i=verts.Count;float x=p.x,y=p.y;
                    verts.Add(new Vector3(x,y,z));verts.Add(new Vector3(x+1,y,z));
                    verts.Add(new Vector3(x+1,y+1,z));verts.Add(new Vector3(x,y+1,z));
                    uv.Add(new Vector2(x,y));uv.Add(new Vector2(x+1,y));uv.Add(new Vector2(x+1,y+1));uv.Add(new Vector2(x,y+1));
                    indices.Add(i);indices.Add(i+2);indices.Add(i+1);indices.Add(i);indices.Add(i+3);indices.Add(i+2);
                }
                mesh=null;
                if(verts.Count>0){
                    mesh=new Mesh{name=t.displayName+" shared roof",indexFormat=verts.Count>65535?UnityEngine.Rendering.IndexFormat.UInt32:UnityEngine.Rendering.IndexFormat.UInt16};
                    mesh.SetVertices(verts);mesh.SetUVs(0,uv);mesh.SetTriangles(indices,0);mesh.RecalculateNormals();mesh.RecalculateBounds();owned.Add(mesh);
                }
                roofMeshes.Add(t,mesh);
            }
            if(mesh==null)return null;
            var material=t.visualRoofMaterial;
            if(material==null){
                if(defaultRoof==null){
                    var shader=Shader.Find("Aftermath/Stylise/World")??Shader.Find("Universal Render Pipeline/Unlit")??Shader.Find("Unlit/Color")??Shader.Find("Sprites/Default");
                    if(shader==null)return null;
                    defaultRoof=new Material(shader){name="Shared workshop roof placeholder"};
                    var tint=new Color(.31f,.33f,.36f);
                    if(defaultRoof.HasProperty("_BaseColor"))defaultRoof.SetColor("_BaseColor",tint);
                    if(defaultRoof.HasProperty("_Color"))defaultRoof.SetColor("_Color",tint);
                    owned.Add(defaultRoof);
                }
                material=defaultRoof;
            }
            var go=new GameObject("Roof (shared visual)");go.transform.SetParent(parent,false);
            go.AddComponent<MeshFilter>().sharedMesh=mesh;go.AddComponent<MeshRenderer>().sharedMaterial=material;
            return go;
        }
        // Keep inherited furniture blockers visible even when their 3D artwork is
        // not yet authored. One shared mesh per template, not one primitive per item.
        void MakeProps(BuildingTemplate t,WorkshopBuilding meta,Transform parent)
        {
            if(!propMeshes.TryGetValue(t,out var mesh)){
                var verts=new List<Vector3>();var uv=new List<Vector2>();var triangles=new List<int>();
                var authored=new HashSet<Vector2Int>(meta.visualPropCells??new Vector2Int[0]);
                void Quad(Vector3 a,Vector3 b,Vector3 c,Vector3 d){
                    int i=verts.Count;verts.Add(a);verts.Add(b);verts.Add(c);verts.Add(d);
                    uv.Add(Vector2.zero);uv.Add(Vector2.right);uv.Add(Vector2.one);uv.Add(Vector2.up);
                    triangles.Add(i);triangles.Add(i+1);triangles.Add(i+2);triangles.Add(i);triangles.Add(i+2);triangles.Add(i+3);
                }
                foreach(var p in t.placements){
                    if(p==null||p.piece==null||p.piece.layer!=BuildingLayer.Props||authored.Contains(new Vector2Int(p.x,p.y)))continue;
                    var size=p.piece.SafeVisualSize*.5f;var center=new Vector3(p.x+.5f,p.y+.5f,0);
                    var rot=Quaternion.Euler(0,0,-90*p.rotation);
                    float height=p.piece.Label=="Cupboard"?1.15f:p.piece.Label=="Counter"?.85f:.42f;
                    Vector3 V(float x,float y,float z)=>center+rot*new Vector3(x*size.x,y*size.y,z);
                    var a=V(-1,-1,-.005f);var b=V(1,-1,-.005f);var c=V(1,1,-.005f);var d=V(-1,1,-.005f);
                    var e=V(-1,-1,-height);var f=V(1,-1,-height);var g=V(1,1,-height);var h=V(-1,1,-height);
                    Quad(e,h,g,f);Quad(a,e,f,b);Quad(b,f,g,c);Quad(c,g,h,d);Quad(d,h,e,a);Quad(a,b,c,d);
                }
                mesh=null;
                if(verts.Count>0){
                    mesh=new Mesh{name=t.displayName+" shared logical props",indexFormat=verts.Count>65535?UnityEngine.Rendering.IndexFormat.UInt32:UnityEngine.Rendering.IndexFormat.UInt16};
                    mesh.SetVertices(verts);mesh.SetUVs(0,uv);mesh.SetTriangles(triangles,0);mesh.RecalculateNormals();mesh.RecalculateBounds();owned.Add(mesh);
                }
                propMeshes.Add(t,mesh);
            }
            if(mesh==null)return;
            bool commercial=t.category==BuildingCategory.Shop||t.category==BuildingCategory.Industrial||t.category==BuildingCategory.Other;
            var propMaterial=commercial?commercialProp:defaultProp;
            if(propMaterial==null){
                var shader=Shader.Find("Aftermath/Stylise/World")??Shader.Find("Universal Render Pipeline/Unlit")??Shader.Find("Unlit/Color")??Shader.Find("Sprites/Default");
                if(shader==null)return;
                propMaterial=new Material(shader){name=commercial?"Shared commercial furniture placeholder":"Shared logical furniture placeholder"};
                var tint=commercial?new Color(.43f,.44f,.45f):new Color(.45f,.39f,.32f);
                if(propMaterial.HasProperty("_BaseColor"))propMaterial.SetColor("_BaseColor",tint);
                if(propMaterial.HasProperty("_Color"))propMaterial.SetColor("_Color",tint);owned.Add(propMaterial);
                if(commercial)commercialProp=propMaterial;else defaultProp=propMaterial;
            }
            var go=new GameObject("Logical props (shared visual)");go.transform.SetParent(parent,false);
            go.AddComponent<MeshFilter>().sharedMesh=mesh;go.AddComponent<MeshRenderer>().sharedMaterial=propMaterial;
        }
        public void SetRoofs(bool show){if(roofVisible==show)return;roofVisible=show;foreach(var r in roofs)if(r!=null)r.SetActive(show);}
        public void SetVisible(bool show){if(root.activeSelf!=show)root.SetActive(show);}
    }
}
