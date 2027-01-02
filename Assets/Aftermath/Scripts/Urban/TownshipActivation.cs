using System.Collections;
using System.Collections.Generic;
using Aftermath.Buildings;
using UnityEngine;
using UnityEngine.Rendering;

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

        void DrawSurface(TownshipPayload.Surface s,Transform root,Shader shader,TownshipPool.Lease lease)
        {
            s.UnpackRoad();
            var t=Node("Town surface",root,s.position);
            t.localRotation=s.rotation;
            var mesh=new Mesh{indexFormat=s.vertices.Length>65535?IndexFormat.UInt32:IndexFormat.UInt16};
            lease.owned.Add(mesh);
            mesh.vertices=s.vertices;
            mesh.colors32=s.colours;
            mesh.uv=s.uv;
            mesh.triangles=s.triangles;
            if(s.riverShader)
            {
                mesh.RecalculateNormals();
                if(s.riverMaterial)mesh.RecalculateTangents();
            }
            mesh.UploadMeshData(true);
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

        static TownshipPayload.Surface Batch(TownshipPayload.Marks group)
        {
            int n=group.records.Count;
            var s=new TownshipPayload.Surface{position=Vector3.forward*WorldPlane.GroundOverlayLocalZ(group.order),
                rotation=Quaternion.identity,texture=group.texture,order=group.order,vertices=new Vector3[n*4],
                uv=new Vector2[n*4],colours=new Color32[n*4],triangles=new int[n*6]};
            for(int j=0;j<n;j++)
            {
                var d=group.records[j];
                int i=j*4,k=j*6;
                var a=new Vector2(d.forward.y,-d.forward.x)*(d.size.x*.5f);
                var b=d.forward*(d.size.y*.5f);
                s.vertices[i]=d.point-a-b; s.vertices[i+1]=d.point+a-b;
                s.vertices[i+2]=d.point+a+b; s.vertices[i+3]=d.point-a+b;
                s.uv[i]=Vector2.zero; s.uv[i+1]=Vector2.right; s.uv[i+2]=Vector2.one; s.uv[i+3]=Vector2.up;
                Color c=group.tint; c.a*=d.opacity;
                for(int m=0;m<4;m++) s.colours[i+m]=c;
                s.triangles[k]=i; s.triangles[k+1]=i+2; s.triangles[k+2]=i+1;
                s.triangles[k+3]=i; s.triangles[k+4]=i+3; s.triangles[k+5]=i+2;
            }
            return s;
        }

        readonly Dictionary<Vector2Int,int> siteIds=new Dictionary<Vector2Int,int>();
        void BindSites(Transform frontage,TownshipPayload.Row row,UrbanChunk chunk)
        {
            if(sites==null || sites.Length==0) return;
            if(siteIds.Count==0)
                for(int i=0;i<sites.Length;i++) siteIds[Vector2Int.RoundToInt(sites[i].origin*100)]=i;
            var models=frontage.Find("Workshop/3D buildings");
            if(!models) return;
            foreach(Transform model in models)
            {
                int space=model.name.IndexOf(' ');
                if(space<1 || !int.TryParse(model.name.Substring(0,space),out int j)) continue;
                var origin=row.origin+row.right*chunk.plots[j].front.x;
                if(siteIds.TryGetValue(Vector2Int.RoundToInt(origin*100),out int id))
                    model.name=id+model.name.Substring(space);
            }
        }

        sealed class ActivationRow
        {
            internal TownshipPayload.Row data;
            internal Transform basis;
            internal UrbanPlot[] plots;
            internal UrbanBuildingVisuals visuals;
        }
        sealed class ActivationLayer
        {
            internal TownshipPayload payload;
            internal GameObject legacy;
            internal Transform world,grid;
            internal readonly List<ActivationRow> rows=new List<ActivationRow>();
        }

        // One flat iterator, advanced by the existing serial chunk queue.
        // Never start independent coroutines for individual layers or rows.
        IEnumerator Activate(List<ActivationLayer> pending,Transform parent,TownshipPool.Lease lease,int owner,bool initial)
        {
            if(initial)stage="Buildings • chunk "+(owner+1);
            for(int layerIndex=0;layerIndex<pending.Count;layerIndex++){
                var layer=pending[layerIndex];var payload=layer.payload;
                if(!payload){
                    // Unsplittable old prefab layers retain their original
                    // order; the current binary payloads are fully staged.
                    if(layerIndex==0&&layer.legacy){
                        var old=Instantiate(layer.legacy,parent,false);lease.HideWhileLoading(old);
                        yield return null;
                    }
                    continue;
                }
                layer.world=Node("Township layer",parent,Vector3.zero);
                layer.world.localRotation=WorldPlane.GridRotation;
                layer.grid=Node("Local",layer.world,payload.origin);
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
                        lease.Workshop,row.garden,row.sharedRear,row.rearLink,row.rearFit,row.linkDirection,row.sideJoins,
                        payload.plotSurfaces,wetMasks,shared,row.gardens,lease.Fence,incremental:true,prepared:lease.HideWhileLoading);
                    foreach(var step in visuals.BuildModelsIncrementally())yield return step;
                    BindSites(basis,row,scratch);
                    layer.rows.Add(new ActivationRow{data=row,basis=basis,plots=scratch.plots.ToArray(),visuals=visuals});
                    scratch.plots.Clear();
                    yield return null;
                }
            }

            if(initial)stage="Roads and pavements • chunk "+(owner+1);
            yield return null;
            for(int layerIndex=0;layerIndex<pending.Count;layerIndex++){
                var layer=pending[layerIndex];var payload=layer.payload;
                if(!payload){
                    if((layerIndex==1||layerIndex==2)&&layer.legacy){
                        var old=Instantiate(layer.legacy,parent,false);lease.HideWhileLoading(old);
                        yield return null;
                    }
                    continue;
                }
                foreach(var s in payload.surfaces){
                    DrawSurface(s,layer.world,payload.groundShader,lease);
                    yield return null;
                }
                foreach(var marks in payload.marks){
                    DrawSurface(Batch(marks),layer.grid,payload.groundShader,lease);
                    yield return null;
                }
            }

            if(initial)stage="Vegetation and props • chunk "+(owner+1);
            yield return null;
            for(int layerIndex=0;layerIndex<pending.Count;layerIndex++){
                var layer=pending[layerIndex];var payload=layer.payload;
                if(!payload){
                    if(layerIndex==3&&layer.legacy){
                        var old=Instantiate(layer.legacy,parent,false);lease.HideWhileLoading(old);
                        yield return null;
                    }
                    continue;
                }
                int budget=0;
                foreach(var row in layer.rows){
                    scratch.plots.Clear();scratch.plots.AddRange(row.plots);
                    foreach(var step in row.visuals.BuildBoundariesIncrementally())yield return step;
                    scratch.plots.Clear();
                    if(row.data.outdoorProps!=null)foreach(var prop in row.data.outdoorProps){
                        if(!prop.prefab)continue;
                        var instance=lease.Rent(prop.prefab,row.basis).transform;
                        instance.localPosition=new Vector3(prop.position.x,prop.position.y,WorldPlane.TerrainLocalZ);
                        instance.localRotation=prop.rotation;
                        instance.localScale=prop.scale;
                        if(++budget>=4){budget=0;yield return null;}
                    }
                    // A small row must not run into the next row's fence work
                    // in the same frame.
                    budget=0;yield return null;
                }
                foreach(var p in payload.plants){
                    var group=Node("Plants",layer.grid,Vector3.forward*p.z).gameObject.AddComponent<TownshipPlants>();
                    group.plants=p.records;group.upright=p.upright;group.zoom=p.zoom;group.range=p.range;
                    group.quad=Card(p.upright);group.material=Art(payload.plantShader,p.texture,p.tint,p.floating?0:payload.wind);
                    group.hidden=initial?0:1;
                    lease.foliage.Add(group);
                    group.Prepare();
                    yield return null;
                }
                if(payload.trees.Count>0){
                    var forest=Node("Trees",layer.grid,Vector3.zero);
                    budget=0;
                    foreach(var tree in payload.trees){
                        if(!tree.prefab)continue;
                        var go=lease.Rent(tree.prefab,forest);
                        if(!go.GetComponent<LODGroup>())UrbanTrees.ConfigureLods(go);
                        go.transform.localPosition=new Vector3(tree.cell.x+.5f,tree.cell.y+.5f,WorldPlane.TerrainLocalZ);
                        go.transform.localRotation=Quaternion.Inverse(WorldPlane.GridRotation)*Quaternion.Euler(0,tree.yaw,0)*Quaternion.Euler(-90f,0f,0f);
                        go.transform.localScale=tree.prefab.transform.localScale*tree.scale;
                        foreach(var r in go.GetComponentsInChildren<Renderer>(true))r.forceRenderingOff=false;
                        foreach(var c in go.GetComponentsInChildren<Collider>(true))c.enabled=false;
                        foreach(var body in go.GetComponentsInChildren<Rigidbody>(true)){body.isKinematic=true;body.useGravity=false;}
                        if(++budget>=4){budget=0;yield return null;}
                    }
                    var range=forest.gameObject.AddComponent<TownshipTreeRange>();
                    range.range=payload.treeRange;range.zoom=payload.treeZoom;
                    lease.trees=range;
                    yield return null;
                }
            }

            if(initial)stage="Lighting • chunk "+(owner+1);
            yield return null;
            for(int layerIndex=0;layerIndex<pending.Count;layerIndex++){
                var layer=pending[layerIndex];var payload=layer.payload;
                if(!payload){
                    if(layerIndex==4&&layer.legacy){
                        var old=Instantiate(layer.legacy,parent,false);lease.HideWhileLoading(old);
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
