using System.Collections;
using System.Collections.Generic;
using Unity.Profiling;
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
            public readonly List<(Batch batch,Matrix4x4 matrix,int propIndex)> draws=new();
            public Bounds drawBounds;
            public bool hasDrawBounds;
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

        Camera camera;
        Town town;
        readonly Plane[] planes=new Plane[6];
        readonly List<House> houses=new();
        readonly Dictionary<(Mesh,Material,int,int),Batch> batches=new();
        readonly Dictionary<Material,Material> copies=new();
        readonly List<Component> components=new();
        readonly List<MeshRenderer> meshes=new();
        readonly Transform root;
        readonly TownshipPool.Lease lease;
        readonly MaterialPropertyBlock batchProperties;
        readonly MaterialPropertyBlock block=new();
        readonly Dictionary<Renderer,MaterialPropertyBlock> originals=new();
        static readonly int Hidden=Shader.PropertyToID("_AMHidden"),Cutaway=Shader.PropertyToID("_AMCutawayKind");
        static readonly ProfilerMarker Discovery=new ProfilerMarker("Township.Focus.BuildingDiscovery");
        static readonly ProfilerMarker Registration=new ProfilerMarker("Township.Focus.Registration");
        static readonly ProfilerMarker Marking=new ProfilerMarker("Township.Focus.RendererMarking");
        static readonly ProfilerMarker Props=new ProfilerMarker("Township.Focus.PropBatching");
        static readonly ProfilerMarker Canopies=new ProfilerMarker("Township.Focus.CanopyDiscovery");
        static readonly ProfilerMarker Disposal=new ProfilerMarker("Township.Retire.Focus");
        bool disposed;
        void Mark(Renderer renderer,float kind){
            using var sample=Marking.Auto();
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
        internal void MarkCanopies(Transform visual,Renderer[] parts=null)
        {
            using var sample=Canopies.Auto();
            int Classify(Transform node,int inherited){
                string label=node.name;
                bool Has(string value)=>label.IndexOf(value,System.StringComparison.OrdinalIgnoreCase)>=0;
                return Has("trunk")||Has("bark")?0:
                    Has("canopy")||Has("leaves")||Has("foliage")||Has("crown")?2:inherited;
            }
            if(parts!=null){
                // Trees already supplied their renderer list to TownshipTreeRange.
                // Cache the nearest classification once per transform.
                var kinds=new Dictionary<Transform,int>();
                int Kind(Transform node){
                    if(!node)return 0;
                    if(kinds.TryGetValue(node,out int value))return value;
                    value=Classify(node,node==visual?0:Kind(node.parent));
                    kinds.Add(node,value);return value;
                }
                foreach(var r in parts)if(r&&Kind(r.transform)==2)Mark(r,2);
                return;
            }
            void Visit(Transform node,int inherited){
                int kind=Classify(node,inherited);
                if(kind==2)foreach(var renderer in node.GetComponents<Renderer>())Mark(renderer,2);
                foreach(Transform child in node)Visit(child,kind);
            }
            Visit(visual,0);
        }
        // Streamed data owns these records even before a Town exists. The
        // director only binds its simulation/camera and publishes the lease.
        internal BuildingFocus(Transform root,TownshipPool.Lease lease){
            this.root=root;this.lease=lease;
            batchProperties=new MaterialPropertyBlock();
            batchProperties.SetFloat("_AMChunkOwner",lease.ownerId+1);
        }
        internal void Bind(Town value,Camera view){
            if(camera!=view){
                camera=view;
                foreach(var batch in batches.Values){var parameters=batch.parameters;parameters.camera=view;batch.parameters=parameters;}
            }
            if(town==value)return;
            town=value;
            // Initial startup and world/save replacement only. No hierarchy
            // discovery or property changes; classify against the real grid.
            foreach(var h in houses)Resolve(h);
        }
        void Resolve(House h){
            if(town==null||h.id<0||h.id>=town.buildings.Count)return;
            var b=town.buildings[h.id];
            h.bounds=new Bounds(new Vector3(b.x+b.w*.5f,3,b.y+b.h*.5f),new Vector3(b.w+6,12,b.h+6));
            if(h.hasDrawBounds)h.bounds.Encapsulate(h.drawBounds);
            for(int i=0;i<h.props.Count;i++){
                var p=h.props[i];
                if(p.root)h.props[i]=(p.root,Interior(h.id,WorldPlane.ToLogical(p.root.transform.position)),p.batched);
            }
            h.propState=-1;
        }
        internal void RegisterPrepared(int id,GameObject model,GameObject roof)
        {
            using var sample=Registration.Auto();
            if(id<0||!model)return;
            var child=model.transform;
            WorkshopBuilding meta;
            Transform shell,openings;
            using(Discovery.Auto()){
                meta=model.GetComponent<WorkshopBuilding>();
                shell=child.Find("Static shell");
                openings=child.Find("Doors and windows");
            }
            var h=new House{id=id,roof=roof,roofWasActive=roof&&roof.activeSelf};
            houses.Add(h);
            MarkCanopies(child);
            if(shell)foreach(var renderer in shell.GetComponentsInChildren<Renderer>(true))Mark(renderer,1);
            if(openings)foreach(var renderer in openings.GetComponentsInChildren<Renderer>(true))Mark(renderer,1);
            if(meta&&meta.boundaryVisuals!=null)foreach(var boundary in meta.boundaryVisuals)
                if(boundary.visual)foreach(var renderer in boundary.visual.GetComponentsInChildren<Renderer>(true))Mark(renderer,4);
            if(roof){
                h.roofParts=roof.GetComponentsInChildren<Renderer>(true);
                h.dissolve=h.roofWasActive?0:1;
                foreach(var renderer in h.roofParts)Mark(renderer,3);
                Fade(h,h.dissolve);
            }
            using(Props.Auto()){
                // Streamed and standalone props use the same conservative
                // eligibility; only the lease-owned shader tag is exempt.
                foreach(var prop in child.GetComponentsInChildren<PropInstance>(false)){
                    if(!prop.gameObject.activeInHierarchy)continue;
                    var t=prop.transform;
                    if(t==child||t.parent.GetComponentInParent<PropInstance>()||(roof&&t.IsChildOf(roof.transform)))continue;
                    bool batched=TryBatch(prop,h,h.props.Count);
                    h.props.Add((prop.gameObject,false,batched));
                    if(batched)prop.gameObject.SetActive(false);
                }
                Resolve(h);
            }
        }
        internal bool Marked(Renderer renderer)=>originals.ContainsKey(renderer);
        internal void RegisterLegacy(Transform visual){
            // Legacy prefab-only layers have no per-model registration data.
            MarkCanopies(visual);
            foreach(var group in visual.GetComponentsInChildren<Transform>(true)){
                if(group.name!="3D buildings")continue;
                foreach(Transform child in group){
                    int space=child.name.IndexOf(' ');
                    if(space<1||!int.TryParse(child.name.Substring(0,space),out int id))continue;
                    var meta=child.GetComponent<WorkshopBuilding>();
                    var roof=meta&&meta.roof&&meta.roof!=child.gameObject?meta.roof:child.Find("Roof (shared visual)")?.gameObject;
                    RegisterPrepared(id,child.gameObject,roof);
                }
            }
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
                    bool batched=town.Geometry!=null && TryBatch(prop,h,h.props.Count);
                    h.props.Add((prop.gameObject,inside,batched));
                }
            }
        }

        // Keep animated, interactive, transparent and custom-shader props on their authored path.
        bool TryBatch(PropInstance prop,House house,int propIndex)
        {
            using var sample=Props.Auto();
            if(!SystemInfo.supportsInstancing)return false;
            prop.GetComponentsInChildren<Component>(false,components);
            meshes.Clear();
            foreach(var c in components){
                if(c is Transform || c is PropInstance || c is MeshFilter)continue;
                if(!(c is MeshRenderer r)||!r.enabled||r.forceRenderingOff||(r.HasPropertyBlock()&&(lease==null||!lease.OwnershipOnly(r)||Marked(r)))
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
                            parameters=new RenderParams(copy){camera=camera,layer=r.gameObject.layer,matProps=batchProperties}};
                        batches.Add(key,batch);
                    }
                    house.draws.Add((batch,r.localToWorldMatrix,propIndex));
                }
                house.bounds.Encapsulate(r.bounds);
                if(!house.hasDrawBounds){house.drawBounds=r.bounds;house.hasDrawBounds=true;}
                else house.drawBounds.Encapsulate(r.bounds);
            }
            return meshes.Count>0;
        }

        TownshipStaticDraws outdoorDraws;
        readonly List<TownshipStaticDraws.Instance> outdoor=new();
        static readonly ProfilerMarker OutdoorMarker=new ProfilerMarker("Township.Focus.OutdoorInstanced");
        internal bool RegisterOutdoor(TownshipPayload.StaticPrototype prototype,Matrix4x4 matrix){
            using var sample=OutdoorMarker.Auto();
            if(lease==null||matrix.determinant<=0)return false;
            outdoorDraws??=new TownshipStaticDraws(lease.ownerId,lease.owned);
            outdoor.AddRange(outdoorDraws.Register(prototype,matrix));
            return true;
        }
        void DrawOutdoor(bool cull){
            if(outdoorDraws==null||!camera)return;
            using(OutdoorMarker.Auto()){
                foreach(var part in outdoor)if(!cull||GeometryUtility.TestPlanesAABB(planes,part.bounds))part.Draw(0,camera);
                outdoorDraws.Flush(camera);
            }
        }
        internal long EstimatedBytes=>(outdoorDraws?.EstimatedBytes??0)+outdoor.Count*160L+batches.Count*500L*64+copies.Count*2048L+houses.Count*512L+originals.Count*128L;
        SurvivorActor previousSelection;
        public void Update(VisibilityOptions options,SurvivorActor selected)
        {
            if(disposed||town==null||!camera||!root||!root.gameObject.activeInHierarchy)return;
            bool changed=selected!=previousSelection;
            previousSelection=selected;
            GeometryUtility.CalculateFrustumPlanes(camera,planes);
            foreach(var h in houses){
                if(h.id<0||h.id>=town.buildings.Count)continue;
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
                    if(!h.props[d.propIndex].inside||interior)d.batch.Add(d.matrix);
            }
            foreach(var batch in batches.Values)batch.Flush();
            DrawOutdoor(true);
        }

        // While debug visibility exposes unfinished activation, the
        // original prop object is already suspended; draw its identical mesh
        // here until the prepared focus is handed to the director.
        internal void DrawPending(){
            if(disposed||!camera||TownshipStream.StreamingFogEnabled)return;
            foreach(var h in houses)foreach(var d in h.draws)d.batch.Add(d.matrix);
            foreach(var batch in batches.Values)batch.Flush();
            DrawOutdoor(false);
        }

        internal IEnumerator DisposeSteps(bool retiring)
        {
            if(disposed)yield break;
            disposed=true;
            foreach(var h in houses){
                using(Disposal.Auto())if(h.roof)h.roof.SetActive(h.roofWasActive);
                foreach(var p in h.props){
                    using(Disposal.Auto())if(p.root)p.root.SetActive(true);
                    yield return null;
                }
                yield return null;
            }
            // The streamed lease restores its pre-ownership property blocks
            // exactly once; standalone preview retains its original path.
            if(!retiring||lease==null)foreach(var pair in originals){
                using(Disposal.Auto())if(pair.Key)pair.Key.SetPropertyBlock(pair.Value);
                yield return null;
            }
            foreach(var m in copies.Values){
                using(Disposal.Auto()){if(retiring&&lease!=null)lease.DeferDestroy(m);else Object.Destroy(m);}
                yield return null;
            }
        }
        public void Dispose(){
            var steps=DisposeSteps(false);
            while(steps.MoveNext()){}
        }
    }
}
