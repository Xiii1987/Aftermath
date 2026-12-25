using System.Collections.Generic;
using UnityEngine;
using Aftermath.BuildingWorkshop;

namespace Aftermath.Prototype
{
    // One decision per building. Socket children inherit the visibility of the counter etc.
    sealed class BuildingFocus : System.IDisposable
    {
        sealed class House
        {
            public int id;
            public GameObject roof;
            public bool roofWasActive,open;
            public float dissolve,restoreDelay;
            public Renderer[] roofParts;
            public int propState=-1;
            public Bounds bounds;
            public readonly List<(GameObject root,bool inside,bool batched)> props=new();
            public readonly List<(Batch batch,Matrix4x4 matrix,bool inside)> draws=new();
        }
        sealed class Batch
        {
            public Mesh mesh;
            public int submesh;
            public RenderParams parameters;
            // Non-uniform scale needs both object and inverse matrices.
            readonly Matrix4x4[] matrices=new Matrix4x4[500];
            int used;
            public void Add(Matrix4x4 matrix){
                matrices[used++]=matrix;
                if(used==matrices.Length)Flush();
            }
            public void Flush(){
                if(used==0)return;
                Graphics.RenderMeshInstanced(parameters,mesh,submesh,matrices,used);
                used=0;
            }
        }

        readonly Camera camera;
        readonly Town town;
        readonly Plane[] planes=new Plane[6];
        readonly List<House> houses=new();
        readonly Dictionary<(Mesh,Material,int,int),Batch> batches=new();
        readonly Dictionary<Material,Material> copies=new();
        readonly List<Component> components=new();
        readonly List<MeshRenderer> meshes=new();
        readonly Transform root;
        readonly MaterialPropertyBlock block=new();
        readonly Dictionary<Renderer,MaterialPropertyBlock> originals=new();
        static readonly int Hidden=Shader.PropertyToID("_AMHidden"),Cutaway=Shader.PropertyToID("_AMCutawayKind");
        void Mark(Renderer renderer,float kind){
            if(!renderer)return;
            if(!originals.ContainsKey(renderer)){
                var original=new MaterialPropertyBlock();
                renderer.GetPropertyBlock(original);
                originals.Add(renderer,original);
            }
            renderer.GetPropertyBlock(block);block.SetFloat(Cutaway,kind);renderer.SetPropertyBlock(block);
        }
        static bool Canopy(Transform t,Transform stop){
            for(;t&&t!=stop;t=t.parent)
                {
                    string label=t.name.ToLowerInvariant();
                    if(label.Contains("trunk")||label.Contains("bark"))return false;
                    if(label.Contains("canopy")||label.Contains("leaves")||label.Contains("foliage")||label.Contains("crown"))return true;
                }
            return false;
        }
        void Fade(House house,float value){
            if(house.roofParts==null)return;
            foreach(var renderer in house.roofParts)if(renderer){
                renderer.GetPropertyBlock(block);
                block.SetFloat(Hidden,value);
                renderer.SetPropertyBlock(block);
            }
        }

        bool Interior(int id,Vector2 position)
        {
            var cell=Town.Cell(position);
            if(!town.Contains(cell.x,cell.y))return false;
            int i=town.Offset(cell.x,cell.y);
            if(town.Geometry==null)return town.buildingIds[i]==id;
            return town.Geometry.plotIds[i]==id && (town.Geometry.floor[i]||town.tiles[i]==Tile.Door);
        }

        public BuildingFocus(Town town,Transform preview,Camera camera,bool streamed=false)
        {
            this.town=town;
            this.camera=camera;
            root=streamed?preview:preview.Find($"Urban Grid ({UrbanChunk.Size} x {UrbanChunk.Size})/3D buildings");
            if(!root)return;
            var grid=streamed?root:root.parent;
            foreach(var renderer in grid.GetComponentsInChildren<Renderer>(true))
                if(Canopy(renderer.transform,grid))Mark(renderer,2);
            if(streamed)
            {
                foreach(var group in root.GetComponentsInChildren<Transform>(true))
                    if(group.name=="3D buildings") Register(group);
            }
            else Register(root);
        }

        void Register(Transform group)
        {
            foreach(Transform child in group){
                int space=child.name.IndexOf(' ');
                if(space<1||!int.TryParse(child.name.Substring(0,space),out int id)
                    ||id<0||id>=town.buildings.Count)continue;
                var meta=child.GetComponent<WorkshopBuilding>();
                var roof=meta && meta.roof && meta.roof!=child.gameObject?
                    meta.roof:child.Find("Roof (shared visual)")?.gameObject;
                var b=town.buildings[id];
                var h=new House{id=id,roof=roof,roofWasActive=roof&&roof.activeSelf,
                    bounds=new Bounds(new Vector3(b.x+b.w*.5f,3,b.y+b.h*.5f),new Vector3(b.w+6,12,b.h+6))};
                houses.Add(h);
                var shell=child.Find("Static shell");
                if(shell)foreach(var renderer in shell.GetComponentsInChildren<Renderer>(true))Mark(renderer,1);
                // Door and window inserts fill openings in the shell. Keep fences separate.
                var openings=child.Find("Doors and windows");
                if(openings)foreach(var renderer in openings.GetComponentsInChildren<Renderer>(true))Mark(renderer,1);
                if(meta&&meta.boundaryVisuals!=null)foreach(var boundary in meta.boundaryVisuals)
                    if(boundary.visual)foreach(var renderer in boundary.visual.GetComponentsInChildren<Renderer>(true))Mark(renderer,4);
                if(roof){
                    h.roofParts=roof.GetComponentsInChildren<Renderer>(true);
                    h.dissolve=h.roofWasActive?0:1;
                    foreach(var renderer in h.roofParts)Mark(renderer,3);
                    Fade(h,h.dissolve);
                }
                foreach(var prop in child.GetComponentsInChildren<PropInstance>(false)){
                    var t=prop.transform;
                    if(t==child||t.parent.GetComponentInParent<PropInstance>()||
                        (roof&&t.IsChildOf(roof.transform)))continue;
                    bool inside=Interior(id,WorldPlane.ToLogical(t.position));
                    bool batched=town.Geometry!=null && TryBatch(prop,h,inside);
                    h.props.Add((prop.gameObject,inside,batched));
                }
            }
        }

        // Keep animated, interactive, transparent and custom-shader props on their authored path.
        bool TryBatch(PropInstance prop,House house,bool inside)
        {
            if(!SystemInfo.supportsInstancing)return false;
            prop.GetComponentsInChildren<Component>(false,components);
            meshes.Clear();
            foreach(var c in components){
                if(c is Transform || c is PropInstance || c is MeshFilter)continue;
                if(!(c is MeshRenderer r)||!r.enabled||r.forceRenderingOff||r.HasPropertyBlock()
                    ||r.isPartOfStaticBatch||r.localToWorldMatrix.determinant<=0)return false;
                var filter=r.GetComponent<MeshFilter>();
                var mesh=filter?filter.sharedMesh:null;
                if(!mesh||mesh.subMeshCount!=r.sharedMaterials.Length)return false;
                foreach(var m in r.sharedMaterials)
                    if(!m||m.shader.name!="Aftermath/Stylise/World"||m.renderQueue>2500)return false;
                meshes.Add(r);
            }
            foreach(var r in meshes){
                var mesh=r.GetComponent<MeshFilter>().sharedMesh;
                var slots=r.sharedMaterials;
                for(int i=0;i<slots.Length;i++){
                    var m=slots[i];
                    var key=(mesh,m,i,r.gameObject.layer);
                    if(!batches.TryGetValue(key,out var batch)){
                        if(!copies.TryGetValue(m,out var copy)){
                            copy=new Material(m){enableInstancing=true};
                            copies.Add(m,copy);
                        }
                        batch=new Batch{mesh=mesh,submesh=i,
                            parameters=new RenderParams(copy){camera=camera,layer=r.gameObject.layer}};
                        batches.Add(key,batch);
                    }
                    house.draws.Add((batch,r.localToWorldMatrix,inside));
                }
                house.bounds.Encapsulate(r.bounds);
            }
            return meshes.Count>0;
        }

        SurvivorActor previousSelection;
        public void Update(VisibilityOptions options,SurvivorActor selected)
        {
            if(!root||!root.gameObject.activeInHierarchy)return;
            bool changed=selected!=previousSelection;
            previousSelection=selected;
            GeometryUtility.CalculateFrustumPlanes(camera,planes);
            foreach(var h in houses){
                bool open=false;
                if(options.cutRoofs && h.roof && selected!=null){
                    Vector2 p=selected.state.position;
                    float buffer=options.exitBuffer;
                    open=Interior(h.id,p)||(!changed&&h.open&&buffer>0&&
                        (p-Town.Center(town.buildings[h.id].Door)).sqrMagnitude<=buffer*buffer);
                }
                h.open=open;
                if(h.roof){
                    float delta=Time.unscaledDeltaTime;
                    if(selected==null||changed||!options.cutRoofs)h.restoreDelay=0;
                    else if(open)h.restoreDelay=options.roofRestoreDelay;
                    else h.restoreDelay=Mathf.Max(0,h.restoreDelay-delta);
                    bool hide=open||h.restoreDelay>0;
                    float target=hide?1:0;
                    if(h.dissolve!=target){
                        h.dissolve=Mathf.MoveTowards(h.dissolve,target,delta/Mathf.Max(.05f,options.roofFadeSeconds));
                        Fade(h,h.dissolve);
                    }
                    bool show=h.dissolve<1;
                    if(h.roof.activeSelf!=show)h.roof.SetActive(show);
                }
                bool visible=GeometryUtility.TestPlanesAABB(planes,h.bounds);
                bool interior=open||!h.roof||h.dissolve>0;
                int state=!visible?0:interior?2:1;
                if(state!=h.propState){
                    h.propState=state;
                    foreach(var p in h.props){
                        bool show=!p.batched && visible && (!p.inside||interior);
                        if(p.root && p.root.activeSelf!=show)p.root.SetActive(show);
                    }
                }
                if(visible)foreach(var d in h.draws)
                    if(!d.inside||interior)d.batch.Add(d.matrix);
            }
            foreach(var batch in batches.Values)batch.Flush();
        }

        public void Dispose()
        {
            foreach(var h in houses){
                if(h.roof)h.roof.SetActive(h.roofWasActive);
                foreach(var p in h.props)if(p.root)p.root.SetActive(true);
            }
            foreach(var pair in originals)if(pair.Key)pair.Key.SetPropertyBlock(pair.Value);
            foreach(var m in copies.Values)Object.Destroy(m);
        }
    }
}
