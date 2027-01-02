using System.Collections;
using System.Collections.Generic;
using Aftermath.Buildings;
using UnityEngine;
using UnityEngine.Rendering;
using Unity.Profiling;
using System.Linq;

namespace Aftermath.Prototype
{
    public sealed partial class TownshipStream
    {
        UrbanChunk scratch;
        readonly Dictionary<BuildingTemplate,Texture2D> wetMasks=new Dictionary<BuildingTemplate,Texture2D>();
        readonly Mesh[] cards=new Mesh[2];
        readonly Dictionary<(Shader,Texture,Color,float),Material> materials=new Dictionary<(Shader,Texture,Color,float),Material>();

        Material Art(Shader shader,Texture texture,Color tint,float wind=0)
        {
            var key=(shader,texture,tint,wind);
            if(materials.TryGetValue(key,out var value)) return value;
            value=new Material(shader);
            if(value.HasProperty("_MainTex")) value.SetTexture("_MainTex",texture?texture:Texture2D.whiteTexture);
            if(value.HasProperty("_BaseMap")) value.SetTexture("_BaseMap",texture?texture:Texture2D.whiteTexture);
            if(value.HasProperty("_Color")) value.SetColor("_Color",tint);
            if(value.HasProperty("_BaseColor")) value.SetColor("_BaseColor",tint);
            if(value.HasProperty("_Wind")){value.SetFloat("_Wind",wind); value.enableInstancing=true;}
            materials.Add(key,value);
            shared.Add(value);
            return value;
        }

        readonly Dictionary<Material,Material> diffuserMaterials=new Dictionary<Material,Material>();
        readonly List<Material> standardDiffusers=new List<Material>();
        Vector4 lastDiffuserEmission;
        void AssignDiffuser(GameObject lamp,Material assigned,TownshipPool.Lease lease){
            // Prefer exact prefab slots. Variants and pooled models may carry a
            // cloned material. Only accept one unambiguous diffuser in that case.
            var renderers=lamp.GetComponentsInChildren<Renderer>(true);
            if(!assigned||!System.Array.Exists(renderers,r=>System.Array.IndexOf(r.sharedMaterials,assigned)>=0)){
                Material candidate=null;
                foreach(var renderer in renderers)foreach(var slot in renderer.sharedMaterials){
                    if(!slot)continue;
                    string name=slot.name.Replace(" (Instance)","").Trim();
                    bool marked=slot.HasProperty("_AMStreetDiffuser")&&slot.GetFloat("_AMStreetDiffuser")>.5f;
                    if(!marked&&!(assigned&&slot.shader==assigned.shader&&name==assigned.name)&&
                        name.IndexOf("diffuser",System.StringComparison.OrdinalIgnoreCase)<0)continue;
                    if(candidate&&candidate!=slot)return;
                    candidate=slot;
                }
                assigned=candidate;
            }
            if(!assigned)return;
            Material replacement=null;
            foreach(var renderer in renderers){
                var slots=renderer.sharedMaterials;
                if(System.Array.IndexOf(slots,assigned)<0)continue;
                if(!replacement&&!diffuserMaterials.TryGetValue(assigned,out replacement)){
                    if(!assigned.HasProperty("_AMStreetDiffuser")&&!assigned.HasProperty("_EmissionColor")){
                        Debug.LogWarning("Unsupported streetlight diffuser shader on "+assigned.name,assigned);return;
                    }
                    replacement=new Material(assigned){name=assigned.name+" (Township diffuser)"};
                    if(replacement.HasProperty("_AMStreetDiffuser")){
                        replacement.SetFloat("_AMStreetDiffuser",1);
                        if(replacement.HasProperty("_EmissionEnabled"))replacement.SetFloat("_EmissionEnabled",1);
                        if(replacement.HasProperty("_EmissionIntensity"))replacement.SetFloat("_EmissionIntensity",1);
                        replacement.SetColor("_LabEmission",Color.black);
                    }else{
                        replacement.EnableKeyword("_EMISSION");
                        replacement.SetVector("_EmissionColor",Shader.GetGlobalVector("_AM_DiffuserEmission"));
                        standardDiffusers.Add(replacement);
                    }
                    diffuserMaterials.Add(assigned,replacement);shared.Add(replacement);
                }
                lease.LampMaterials(renderer,slots);
                var copy=(Material[])slots.Clone();
                for(int i=0;i<copy.Length;i++)if(copy[i]==assigned)copy[i]=replacement;
                renderer.sharedMaterials=copy;
            }
        }
        void RefreshDiffusers(){
            if(standardDiffusers.Count==0)return;
            var emission=Shader.GetGlobalVector("_AM_DiffuserEmission");
            if(emission==lastDiffuserEmission)return;
            lastDiffuserEmission=emission;
            foreach(var material in standardDiffusers)if(material)material.SetVector("_EmissionColor",emission);
        }

        Mesh Card(bool upright)
        {
            int i=upright?1:0;
            if(cards[i]) return cards[i];
            var m=cards[i]=new Mesh{name="Shared township plant"};
            float y=upright?0:-.5f;
            m.vertices=new[]{new Vector3(-.5f,y),new Vector3(.5f,y),new Vector3(.5f,y+1),new Vector3(-.5f,y+1)};
            m.colors=new[]{Color.white,Color.white,Color.white,Color.white};
            m.uv=new[]{Vector2.zero,Vector2.right,Vector2.one,Vector2.up};
            m.triangles=new[]{0,2,1,0,3,2};
            shared.Add(m);
            return m;
        }

        static Transform Node(string name,Transform parent,Vector3 point)
        {
            var t=new GameObject(name).transform;
            t.SetParent(parent,false);
            t.localPosition=point;
            return t;
        }

        static readonly ProfilerMarker BakedSurfaceMarker=new ProfilerMarker("Township.Activation.BakedSurface");
        static readonly ProfilerMarker LegacySurfaceMarker=new ProfilerMarker("Township.Activation.LegacySurface");
        void DrawSurface(TownshipPayload.Surface s,Transform root,Shader shader,TownshipPool.Lease lease)
        {
            using var sample=(s.bakedMesh?BakedSurfaceMarker:LegacySurfaceMarker).Auto();
            var t=Node("Town surface",root,s.position);
            t.localRotation=s.rotation;
            var mesh=s.bakedMesh;
            if(mesh){lease.bakedSurfaces++;lease.TrackBakedMesh(mesh);}
            if(!mesh){
                mesh=s.CreateMesh();
                lease.owned.Add(mesh);
                mesh.UploadMeshData(true);
            }
            t.gameObject.AddComponent<MeshFilter>().sharedMesh=mesh;
            var renderer=t.gameObject.AddComponent<MeshRenderer>();
            renderer.sharedMaterial=s.riverMaterial?s.riverMaterial:
                s.riverShader?Art(s.riverShader,null,s.riverTint):Art(shader,s.texture,Color.white);
            // Existing road layers use -4 for asphalt and -5 for pavement. Plot surfaces carry an explicit flag.
            if(s.order==-4 || s.order==-5 || s.paved)
            {
                var block=new MaterialPropertyBlock();
                block.SetFloat("_AMRoadSurface",s.order==-4?1f:.65f);
                renderer.SetPropertyBlock(block);
            }
            renderer.sortingOrder=s.order;
            renderer.shadowCastingMode=ShadowCastingMode.Off;
            renderer.receiveShadows=false;
            lease.HideWhileLoading(t.gameObject);
        }

        int indexedSites;
        readonly Dictionary<Vector2Int,int> siteIds=new Dictionary<Vector2Int,int>();
        void RegisterSite(TownshipPayload.Row row,UrbanPlot plot,GameObject model,GameObject roof,TownshipPool.Lease lease)
        {
            if(sites==null||sites.Length==0)return;
            var origin=row.origin+row.right*plot.front.x;
            if(!siteIds.TryGetValue(Vector2Int.RoundToInt(origin*100),out int id))return;
            model.name=id+" "+plot.template.displayName;
            lease.focus.RegisterPrepared(id,model,roof);
        }

        sealed class ActivationRow
        {
            internal TownshipPayload.Row data;
            internal Transform basis;
        }
        sealed class ActivationLayer
        {
            internal TownshipPayload payload;
            internal GameObject legacy;
            internal Transform world,grid;
            internal readonly List<ActivationRow> rows=new List<ActivationRow>();
        }

        sealed class ActivationState
        {
            internal bool buildingsDone;
            internal readonly Queue<IEnumerator> fences=new Queue<IEnumerator>();
        }

        static readonly ProfilerMarker ActivationFrame=new ProfilerMarker("Township.Activation.Frame");
        static readonly ProfilerMarker[] LaneMarkers={
            new ProfilerMarker("Township.Activation.Buildings"),
            new ProfilerMarker("Township.Activation.Trees"),
            new ProfilerMarker("Township.Activation.Fences"),
            new ProfilerMarker("Township.Activation.GroundPropsLighting")
        };
        const int MaxLaneSteps=96;

        // One serial chunk lease, up to four cooperative lanes. No Unity API
        // runs on worker threads; InstantiateAsync performs native work behind
        // the scenes. A false yield parks that lane until the next frame.
        IEnumerator Activate(List<ActivationLayer> pending,Transform parent,TownshipPool.Lease lease,int owner,bool initial)
        {
            if(initial)stage="Loading chunk "+(owner+1)+" • four lanes";
            foreach(var layer in pending){
                if(!layer.payload)continue;
                layer.world=Node("Township layer",parent,Vector3.zero);
                layer.world.localRotation=WorldPlane.GridRotation;
                layer.grid=Node("Local",layer.world,layer.payload.origin);
            }
            var state=new ActivationState();
            var buildingSupply=lease.CreateSupply(TownshipPool.Category.Buildings);
            var treeSupply=lease.CreateSupply(TownshipPool.Category.Trees);
            var lanes=new IEnumerator[]{
                BuildingsLane(pending,parent,lease,state,buildingSupply),
                TreesLane(pending,lease,treeSupply),
                FencesLane(state),
                GroundLane(pending,parent,lease,state,owner,initial)
            };
            int cursor=0,remaining=lanes.Length;
            try{
                while(remaining>0){
                    using(ActivationFrame.Auto()){
                        int blocked=0,steps=0;
                        // Round robin across lanes, and carry the cursor across
                        // frames so a slow building cannot starve other work.
                        while(remaining>0&&steps<MaxLaneSteps&&
                              ActivationBudgetAvailable()){
                            int index=-1;
                            for(int i=0;i<lanes.Length;i++){
                                int candidate=cursor;cursor=(cursor+1)%lanes.Length;
                                if(lanes[candidate]!=null&&(blocked&(1<<candidate))==0){index=candidate;break;}
                            }
                            if(index<0)break;
                            var lane=lanes[index];steps++;
                            bool moved;
                            long quantum=System.Diagnostics.Stopwatch.GetTimestamp();
                            using(LaneMarkers[index].Auto())moved=lane.MoveNext();
                            ChargeBudget(quantum);
                            if(!moved){
                                (lane as System.IDisposable)?.Dispose();
                                lanes[index]=null;remaining--;
                            }else if(lane.Current is bool ready&&!ready)blocked|=1<<index;
                        }
                    }
                    if(remaining>0)yield return null;
                }
                var estimates=lease.EstimateResources();
                while(true){
                    if(!ActivationBudgetAvailable()){yield return null;continue;}
                    long quantum=System.Diagnostics.Stopwatch.GetTimestamp();
                    bool moved=estimates.MoveNext();ChargeBudget(quantum);
                    if(!moved)break;
                }
            }finally{
                foreach(var lane in lanes)(lane as System.IDisposable)?.Dispose();
                while(state.fences.Count>0)(state.fences.Dequeue() as System.IDisposable)?.Dispose();
                lease.FinishAsync();
            }
        }

        IEnumerator BuildingsLane(List<ActivationLayer> pending,Transform parent,TownshipPool.Lease lease,ActivationState state,TownshipPool.AsyncSupply supply)
        {
            if(sites!=null&&indexedSites<sites.Length){
                for(int i=indexedSites;i<sites.Length;i++){
                    siteIds[Vector2Int.RoundToInt(sites[i].origin*100)]=i;
                    if(!debugSites.TryGetValue(sites[i].owner,out var ids))debugSites.Add(sites[i].owner,ids=new List<int>());
                    ids.Add(i);indexedSites=i+1;
                    if((i&127)==127)yield return null;
                }
            }
            for(int layerIndex=0;layerIndex<pending.Count;layerIndex++){
                var layer=pending[layerIndex];var payload=layer.payload;
                if(!payload){
                    if(layerIndex==0&&layer.legacy){
                        var old=Instantiate(layer.legacy,parent,false);lease.RegisterLegacy(old);
                        yield return null;
                    }
                    continue;
                }
                if(payload.rows.Count==0)continue;
                scratch??=new UrbanChunk(0,Vector2Int.zero);
                foreach(var row in payload.rows){
                    var basis=Node("Frontage",layer.world,row.origin);
                    basis.localRotation=Quaternion.AngleAxis(Mathf.Atan2(row.right.y,row.right.x)*Mathf.Rad2Deg,Vector3.forward);
                    scratch.plots.Clear();
                    int x=row.gap;
                    for(int j=0;j<row.members.Length;j++){
                        var t=row.members[j];
                        bool sideways=t.frontage==Frontage.East||t.frontage==Frontage.West;
                        int w=sideways?t.height:t.width;
                        scratch.plots.Add(new UrbanPlot{id=j,width=w,depth=(sideways?t.width:t.height)+Mathf.CeilToInt(row.garden),template=t,
                            front=new Vector2Int(x,row.phase),right=Vector2Int.right,away=Vector2Int.up,
                            mirrored=row.pair&&((j%2==1)^row.firstMirrored)});
                        x+=w;
                    }
                    var visuals=new UrbanBuildingVisuals(scratch,Node("Workshop",basis,Vector3.down*row.phase),lease.owned,
                        (prefab,modelParent)=>lease.Workshop(prefab,modelParent,supply),row.garden,row.sharedRear,row.rearLink,row.rearFit,row.linkDirection,row.sideJoins,
                        payload.plotSurfaces,wetMasks,shared,row.gardens,lease.Fence,incremental:true,prepared:lease.HideWhileLoading,modelReady:supply.Prepare,boundaryRent:lease.Workshop,
                        registered:(plot,model,roof)=>RegisterSite(row,plot,model,roof,lease),
                        bakedBoundaries:row.boundaryPlan,groupPrepared:(go,group)=>{
                            lease.HideWhileLoading(go);lease.boundaryGroups++;lease.groupedBoundaryParts+=group.parts.Length;
                            if(group.sections!=null&&group.sections.Count>0)foreach(var section in group.sections)lease.TrackBakedMesh(section.mesh);
                            else lease.TrackBakedMesh(group.mesh);
                        },
                        boundaryPartPrepared:()=>lease.boundaryParts++);
                    foreach(var step in visuals.BuildModelsIncrementally())yield return step;
                    layer.rows.Add(new ActivationRow{data=row,basis=basis});
                    state.fences.Enqueue(visuals.BuildBoundariesIncrementally().GetEnumerator());
                    scratch.plots.Clear();
                    yield return null;
                }
            }
            state.buildingsDone=true;
        }

        IEnumerator TreesLane(List<ActivationLayer> pending,TownshipPool.Lease lease,TownshipPool.AsyncSupply supply)
        {
            foreach(var layer in pending){
                var payload=layer.payload;if(!payload)continue;
                if(payload.trees.Count>0){
                    var forest=Node("Trees",layer.grid,Vector3.zero);
                    var range=forest.gameObject.AddComponent<TownshipTreeRange>();
                    range.range=payload.treeRange;range.zoom=payload.treeZoom;
                    range.BeginRegistration();
                    var prototypes=new Dictionary<GameObject,TownshipPayload.StaticPrototype>();
                    if(payload.instancedTrees!=null)foreach(var prototype in payload.instancedTrees)
                        if(prototype!=null&&prototype.prefab&&TownshipStaticDraws.Usable(prototype,Matrix4x4.identity))prototypes[prototype.prefab]=prototype;
                    lease.trees.Add(range);
                    // Group by prefab only for bounded native batches; authored
                    // placement, rotation and scale remain unchanged.
                    foreach(var group in payload.trees.Where(t=>t.prefab).GroupBy(t=>t.prefab)){
                        var batch=group.ToArray();
                        for(int i=0;i<batch.Length;i++){
                        var tree=batch[i];
                        if(prototypes.TryGetValue(tree.prefab,out var prototype)){
                            var matrix=forest.localToWorldMatrix*Matrix4x4.TRS(
                                new Vector3(tree.cell.x+.5f,tree.cell.y+.5f,WorldPlane.TerrainLocalZ),
                                Quaternion.Inverse(WorldPlane.GridRotation)*Quaternion.Euler(0,tree.yaw,0)*Quaternion.Euler(-90f,0f,0f),
                                tree.prefab.transform.localScale*tree.scale);
                            if(range.RegisterInstanced(prototype,matrix,lease)){yield return null;continue;}
                        }
                        while(!supply.Prepare(tree.prefab,prototypes.ContainsKey(tree.prefab)?1:Mathf.Min(4,batch.Length-i)))yield return false;
                        var go=lease.Rent(tree.prefab,forest,true,supply,TownshipPool.Category.Trees);
                        if(!go.GetComponent<LODGroup>())UrbanTrees.ConfigureLods(go);
                        go.transform.localPosition=new Vector3(tree.cell.x+.5f,tree.cell.y+.5f,WorldPlane.TerrainLocalZ);
                        go.transform.localRotation=Quaternion.Inverse(WorldPlane.GridRotation)*Quaternion.Euler(0,tree.yaw,0)*Quaternion.Euler(-90f,0f,0f);
                        go.transform.localScale=tree.prefab.transform.localScale*tree.scale;
                        var renderers=go.GetComponentsInChildren<Renderer>(true);
                        foreach(var r in renderers)r.forceRenderingOff=false;
                        foreach(var c in go.GetComponentsInChildren<Collider>(true))c.enabled=false;
                        foreach(var body in go.GetComponentsInChildren<Rigidbody>(true)){body.isKinematic=true;body.useGravity=false;}
                        lease.TrackRenderers(renderers);
                        go.SetActive(tree.prefab.activeSelf);
                        range.RegisterTree(renderers);lease.nativeTrees++;
                        lease.focus.MarkCanopies(go.transform,renderers);
                        yield return null;
                        }
                    }
                    yield return null;
                }
            }

        }

        IEnumerator FencesLane(ActivationState state)
        {
            while(!state.buildingsDone||state.fences.Count>0){
                if(state.fences.Count==0){yield return false;continue;}
                // Each row internally rotates through plots; rows rotate here.
                var row=state.fences.Dequeue();
                bool moved=false;
                try{moved=row.MoveNext();}
                finally{
                    if(moved)state.fences.Enqueue(row);
                    else (row as System.IDisposable)?.Dispose();
                }
                yield return null;
            }
        }

        IEnumerator GroundLane(List<ActivationLayer> pending,Transform parent,TownshipPool.Lease lease,ActivationState state,int owner,bool initial)
        {
            for(int layerIndex=0;layerIndex<pending.Count;layerIndex++){
                var layer=pending[layerIndex];var payload=layer.payload;
                if(!payload){
                    if((layerIndex==1||layerIndex==2)&&layer.legacy){
                        var old=Instantiate(layer.legacy,parent,false);lease.RegisterLegacy(old);
                        yield return null;
                    }
                    continue;
                }
                foreach(var s in payload.surfaces){
                    DrawSurface(s,layer.world,payload.groundShader,lease);
                    yield return null;
                }
                foreach(var marks in payload.marks){
                    DrawSurface(TownshipPayload.MarkSurface(marks),layer.grid,payload.groundShader,lease);
                    yield return null;
                }
            }

            foreach(var layer in pending){
                var payload=layer.payload;if(!payload)continue;
                foreach(var p in payload.plants){
                    var group=Node("Plants",layer.grid,Vector3.forward*p.z).gameObject.AddComponent<TownshipPlants>();
                    group.plants=p.records;group.upright=p.upright;group.zoom=p.zoom;group.range=p.range;
                    group.quad=Card(p.upright);group.material=Art(payload.plantShader,p.texture,p.tint,p.floating?0:payload.wind);
                    group.ownerId=owner;
                    lease.foliage.Add(group);
                    group.Prepare();
                    yield return null;
                }
            }
            // Outdoor props depend on the frontage transforms, not fences.
            while(!state.buildingsDone)yield return false;
            for(int layerIndex=0;layerIndex<pending.Count;layerIndex++){
                var layer=pending[layerIndex];var payload=layer.payload;
                if(!payload){
                    if(layerIndex==3&&layer.legacy){
                        var old=Instantiate(layer.legacy,parent,false);lease.RegisterLegacy(old);
                        yield return null;
                    }
                    continue;
                }
                var prototypes=new Dictionary<GameObject,TownshipPayload.StaticPrototype>();
                if(payload.instancedOutdoor!=null)foreach(var prototype in payload.instancedOutdoor)
                    if(prototype!=null&&prototype.prefab&&TownshipStaticDraws.Usable(prototype,Matrix4x4.identity))prototypes[prototype.prefab]=prototype;
                int budget=0;
                foreach(var row in layer.rows){
                    if(row.data.outdoorProps!=null)foreach(var prop in row.data.outdoorProps){
                        if(!prop.prefab)continue;
                        if(prototypes.TryGetValue(prop.prefab,out var prototype)){
                            var matrix=row.basis.localToWorldMatrix*Matrix4x4.TRS(
                                new Vector3(prop.position.x,prop.position.y,WorldPlane.TerrainLocalZ),prop.rotation,prop.scale);
                            if(lease.focus.RegisterOutdoor(prototype,matrix)){
                                lease.instancedOutdoor++;
                                if(++budget>=4){budget=0;yield return null;}
                                continue;
                            }
                        }
                        var instance=lease.Rent(prop.prefab,row.basis).transform;
                        instance.localPosition=new Vector3(prop.position.x,prop.position.y,WorldPlane.TerrainLocalZ);
                        instance.localRotation=prop.rotation;
                        instance.localScale=prop.scale;
                        lease.focus.MarkCanopies(instance);
                        if(++budget>=4){budget=0;yield return null;}
                    }
                    budget=0;yield return null;
                }
            }
            for(int layerIndex=0;layerIndex<pending.Count;layerIndex++){
                var layer=pending[layerIndex];var payload=layer.payload;
                if(!payload){
                    if(layerIndex==4&&layer.legacy){
                        var old=Instantiate(layer.legacy,parent,false);lease.RegisterLegacy(old);
                        yield return null;
                    }
                    continue;
                }
                var world=layer.world;
            foreach(var lamp in payload.lamps)
            {
                var pole=Node("Streetlight",world,lamp.point);
                pole.localRotation=Quaternion.Inverse(WorldPlane.GridRotation)*Quaternion.LookRotation(WorldPlane.ToWorld(lamp.inward),Vector3.up);
                float h=payload.lampHeight;
                if(lamp.prefab) AssignDiffuser(lease.Rent(lamp.prefab,pole),lamp.emissiveMaterial,lease);
                else
                {
                    void Part(Vector3 position,Vector3 scale,Color tint,bool diffuser=false)
                    {
                        var part=GameObject.CreatePrimitive(PrimitiveType.Cube);
                        part.transform.SetParent(pole,false); part.transform.localPosition=position; part.transform.localScale=scale;
                        part.GetComponent<Collider>().enabled=false;
                        var shader=diffuser?Shader.Find("Aftermath/Stylise/World"):payload.litShader;
                        if(!shader)shader=payload.litShader;
                        if(shader){
                            var material=Art(shader,null,tint);
                            part.GetComponent<Renderer>().sharedMaterial=material;
                            if(diffuser)AssignDiffuser(part,material,lease);
                        }
                    }
                    var metal=new Color(.18f,.2f,.19f);
                    Part(Vector3.up*h*.5f,new Vector3(.12f,h,.12f),metal);
                    Part(new Vector3(0,h,.54f),new Vector3(.12f,.1f,1.2f),metal);
                    Part(new Vector3(0,h-.09f,1.12f),new Vector3(.36f,.17f,.7f),new Color(1,.64f,.23f),true);
                }
                if(payload.intensity>0)
                {
                    if(!lampPositions.TryGetValue(owner,out var points))
                        lampPositions.Add(owner,points=new List<Vector2>());
                    points.Add(WorldPlane.ToLogical(pole.TransformPoint(new Vector3(0,h-.22f,1.12f))));
                }
                if(payload.intensity>0&&!pole.GetComponentInChildren<Light>(true)){
                    var head=Node("Sodium",pole,new Vector3(0,h-.22f,1.12f));
                    head.localRotation=Quaternion.Euler(90,0,0);
                    var light=head.gameObject.AddComponent<Light>();
                    light.type=LightType.Spot;light.range=h*2.1f;light.spotAngle=110;
                    light.color=new Color(1,.57f,.2f);light.intensity=payload.intensity;light.shadows=LightShadows.None;
                }
                lease.HideWhileLoading(pole.gameObject);
                yield return null;
            }
            }
        }
    }
}
