using System;
using System.Collections.Generic;
using UnityEngine;
using Aftermath.Buildings;
using Aftermath.BuildingWorkshop;
using Object=UnityEngine.Object;
using static Aftermath.Prototype.Editor.TownshipBake;
using SurfaceBatch=Aftermath.Prototype.TownshipRoadVisuals.Geometry;

namespace Aftermath.Prototype.Editor
{
    internal sealed class TownshipConstruction
    {
        readonly TownshipBake bake;
        readonly Transform world;
        readonly List<Object> resources;
        readonly HashSet<int> spawned=new HashSet<int>();
        UrbanChunk legacyChunk;
        UrbanChunk scratch=>legacyChunk??=new UrbanChunk(0,Vector2Int.zero);
        readonly Material ground, metal, bulb;
        readonly UrbanSurfaceTiles tiles;
        readonly UrbanSurfaceLibrary lib;

        public TownshipConstruction(TownshipBake data,Transform root,List<Object> owned)
        {
            bake=data; world=root; resources=owned;
            lib=data.settings.surfaces;
            var palette=data.settings.palette;
            tiles=new UrbanSurfaceTiles(palette?palette.solid:null,owned);
            var shader=Shader.Find("Aftermath/Urban Surface Unlit");
            if (!shader) throw new InvalidOperationException("Aftermath surface shader is missing.");
            ground=new Material(shader){name="Township ground"};
            resources.Add(ground);
            var lit=Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard");
            if (lit)
            {
                metal=new Material(lit){color=new Color(.18f,.2f,.19f)};
                bulb=new Material(lit){color=new Color(1,.64f,.23f)};
                bulb.EnableKeyword("_EMISSION");
                bulb.SetColor("_EmissionColor",new Color(1,.44f,.08f)*2);
                resources.Add(metal); resources.Add(bulb);
            }
        }

        // One low-resolution background for the unbuilt area, underneath all tilemaps.
        public void Surroundings(float shade)
        {
            int n=bake.plan.rules.Across*TownshipPlan.Cells;
            int metres=n*TownshipPlan.Metres;
            var pixels=new Color32[n*n];
            for(int i=0;i<pixels.Length;i++)
            {
                var use=bake.plan.At(i%n,i/n);
                Color colour=use==TownshipPlan.Use.Green ? new Color(.25f,.33f,.21f) :
                    use==TownshipPlan.Use.Housing ? new Color(.46f,.39f,.33f) :
                    use==TownshipPlan.Use.Industry || use==TownshipPlan.Use.Shops ? new Color(.38f,.42f,.44f) :
                    new Color(.31f,.33f,.34f);
                pixels[i]=Color.Lerp(colour,new Color(.025f,.035f,.045f),shade);
            }
            var texture=new Texture2D(n,n,TextureFormat.RGBA32,true){name="Distant township",wrapMode=TextureWrapMode.Clamp};
            texture.SetPixels32(pixels);
            texture.Apply();
            resources.Add(texture);
            var mesh=new SurfaceBatch();
            mesh.Quad(Vector2.zero,new Vector2(metres,0),Vector2.one*metres,new Vector2(0,metres),metres);
            var distant=Child("Unloaded area",world,Vector3.forward*.05f);
            TownshipRoadVisuals.Render("Township overview",mesh,distant,-30,ground,texture,Color.white,resources);
        }

        static Transform Child(string name,Transform parent,Vector3 position)
        {
            var t=new GameObject(name).transform;
            t.SetParent(parent,false); t.localPosition=position;
            return t;
        }

        GameObject Fixture(Lamp lamp,out Material emissive)
        {
            var opt=bake.settings;
            var prefab=opt.lamp;emissive=opt.lampEmission;
            float total=0;
            foreach(var item in opt.fixtures) if(item.prefab) total+=item.weight;
            if(total>0)
            {
                var random=new System.Random(unchecked(bake.plan.rules.seed^(int)(lamp.point.x*7919)^(int)(lamp.point.y*101)));
                double pick=random.NextDouble()*total;
                foreach(var item in opt.fixtures)
                    if(item.prefab && item.weight>0 && (pick-=item.weight)<0){ prefab=item.prefab;emissive=item.emissiveMaterial?item.emissiveMaterial:opt.lampEmission; break; }
            }
            return prefab;
        }

        void Streetlight(Lamp lamp,Transform grid,Vector2 origin)
        {
            var opt=bake.settings;
            var pole=Child("Streetlight",grid,lamp.point-origin);
            pole.localRotation=Quaternion.Inverse(WorldPlane.GridRotation)*
                Quaternion.LookRotation(WorldPlane.ToWorld(lamp.inward),Vector3.up);
            float h=opt.lampHeight;
            void Part(string name,Vector3 position,Vector3 dimensions,Material mat)
            {
                var go=GameObject.CreatePrimitive(PrimitiveType.Cube);
                go.name=name; go.transform.SetParent(pole,false);
                go.transform.localPosition=position; go.transform.localScale=dimensions;
                Object.DestroyImmediate(go.GetComponent<Collider>());
                if (mat) go.GetComponent<Renderer>().sharedMaterial=mat;
            }
            var prefab=Fixture(lamp,out var assigned);
            if (prefab){
                var model=Object.Instantiate(prefab,pole,false);
                if(assigned&&assigned.HasProperty("_AMStreetDiffuser")){
                    Material copy=null;
                    foreach(var renderer in model.GetComponentsInChildren<Renderer>(true)){
                        var slots=renderer.sharedMaterials;
                        if(System.Array.IndexOf(slots,assigned)<0)continue;
                        if(!copy){copy=new Material(assigned);copy.SetFloat("_AMStreetDiffuser",1);resources.Add(copy);}
                        for(int j=0;j<slots.Length;j++)if(slots[j]==assigned)slots[j]=copy;
                        renderer.sharedMaterials=slots;
                    }
                }
            }
            else
            {
                Part("Column",Vector3.up*h*.5f,new Vector3(.12f,h,.12f),metal);
                Part("Arm",new Vector3(0,h,.54f),new Vector3(.12f,.1f,1.2f),metal);
                Part("Lantern",new Vector3(0,h-.09f,1.12f),new Vector3(.36f,.17f,.7f),bulb);
            }
            if (opt.intensity<=0 || pole.GetComponentInChildren<Light>(true)) return;
            var head=Child("Sodium",pole,new Vector3(0,h-.22f,1.12f));
            head.localRotation=Quaternion.Euler(90,0,0);
            var light=head.gameObject.AddComponent<Light>();
            light.type=LightType.Spot; light.range=h*2.1f; light.spotAngle=110;
            light.color=new Color(1,.57f,.2f); light.intensity=opt.intensity;
            light.shadows=LightShadows.None;
        }

        internal static UrbanPlot Member(Row row,int j)
        {
            int x=row.gap;
            for(int i=0;i<j;i++) x+=Row.WidthOf(row.At(i));
            var t=row.At(j);
            return new UrbanPlot {id=j,width=Row.WidthOf(t),depth=Row.DepthOf(t),template=t,
                front=new Vector2Int(x,0),right=Vector2Int.right,away=Vector2Int.up,
                mirrored=row.pair && ((j%2==1)^row.firstMirrored)};
        }

        // Resolve authored ground in the same frame as the prefab and its boundary edges.
        void PlotGround(Row row,int id,Transform basis,TownshipDetails details)
        {
            var batches=new Dictionary<UrbanSurfaceDefinition,SurfaceBatch>();
            SurfaceBatch Batch(UrbanSurfaceDefinition surface)
            {
                if (!batches.TryGetValue(surface,out var batch)) batches[surface]=batch=new SurfaceBatch();
                return batch;
            }

            for(int j=0;j<row.count;j++)
            {
                var plot=Member(row,j);
                var t=plot.template;
                int w=plot.width,h=plot.depth,x0=plot.front.x;
                bool yard=t.category==BuildingCategory.Shop || t.category==BuildingCategory.Industrial;
                var cells=new UrbanSurfaceDefinition[w*h];
                var custom=new bool[w*h];
                var blocked=new bool[w*h];
                for(int k=0;k<cells.Length;k++) cells[k]=yard?lib.concrete:lib.grass;
                foreach(var item in t.placements)
                {
                    if (item==null || !item.piece) continue;
                    var q=UrbanSurfaceConnections.WorldCell(plot,t,item.x,item.y);
                    int k=q.y*w+q.x-x0;
                    if (item.piece.layer==BuildingLayer.Ground)
                    {
                        cells[k]=lib.PlotSurface(item.piece);
                        custom[k]=item.groundMaterial!=null;
                        blocked[k]|=item.piece.blocksMovement;
                    }
                    else blocked[k]=true;
                }

                var outline=TownshipGardenDressing.Outline(row,j);
                var access=UrbanSurfaceConnections.WorldCell(plot,t,t.accessCell.x,t.accessCell.y);
                var mask=new Dictionary<int,UrbanSurfaceDefinition>();
                if(t.surfaceMask!=null)
                foreach(var cell in t.surfaceMask)
                {
                    if (cell==null || !cell.surface) continue;
                    var q=UrbanSurfaceConnections.WorldCell(plot,t,cell.x,cell.y);
                    if (q.y<0 && q.y>=-2 && q.x>=x0 && q.x<x0+w && (q.y==-1 || !mask.ContainsKey(q.x)))
                        mask[q.x]=cell.surface;
                }

                if(t.rearGardenMask&&outline!=null&&t.surfaceMask!=null)
                foreach(var cell in t.surfaceMask){
                    if(cell==null||!cell.surface)continue;
                    var q=UrbanSurfaceConnections.WorldCell(plot,t,cell.x,cell.y);
                    if(q.x<x0||q.x>=x0+w||q.y<h||q.y>=h+2)continue;
                    int u=q.x-x0;
                    bool follow=cell.surface==lib.soil||lib.PlotGrass(cell.surface);
                    foreach(var span in TownshipGardenDressing.StripSpans(outline,u,h)){
                        float l=span.x+x0,r=span.y+x0;
                        float rearL=h+span.z,rearR=h+span.w;
                        float yL=follow?q.y+span.z-2:q.y;
                        float yR=follow?q.y+span.w-2:q.y;
                        bool safe=true;
                        for(int y=Mathf.Max(0,Mathf.FloorToInt(Mathf.Min(yL,yR)));y<Mathf.Min(h,Mathf.CeilToInt(Mathf.Max(yL,yR)+1));y++)
                            if(blocked[y*w+u]||custom[y*w+u]||!lib.PlotGrass(cells[y*w+u]))safe=false;
                        if(!safe)continue;
                        if(!follow&&(yL+1>rearL+.001f||yR+1>rearR+.001f))continue;
                        if(!lib.PlotGrass(cell.surface))details.Hard(row,q.x,(yL+yR)*.5f);
                        if(basis&&cell.surface!=lib.grass)Batch(cell.surface).Quad(new Vector2(l,yL),new Vector2(r,yR),
                            new Vector2(r,yR+1),new Vector2(l,yL+1),Mathf.Max(.05f,cell.surface.repeatWorldUnits));
                    }
                }

                for(int y=0;y<h;y++)
                for(int u=0;u<w;u++)
                {
                    int k=y*w+u,x=x0+u;
                    var surface=cells[k];
                    bool grass=lib.PlotGrass(surface);

                    // The terrain under the strip and any newly claimed land
                    // already supplies grass. Keep paving and custom art fixed.
                    if(!t.rearGardenMask&&!yard&&outline!=null&&y>=h-TownshipGardenDressing.Strip&&surface&&surface!=lib.grass&&
                        !custom[k]&&!blocked[k]&&(grass||surface==lib.soil)){
                        foreach(var span in TownshipGardenDressing.StripSpans(outline,u,h)){
                            float a=span.x+x0,b=span.y+x0,ya=y+span.z,yb=y+span.w;
                            if(!grass)details.Hard(row,x,(ya+yb)*.5f);
                            if(basis)Batch(surface).Quad(new Vector2(a,ya),new Vector2(b,yb),new Vector2(b,yb+1),
                                new Vector2(a,ya+1),Mathf.Max(.05f,surface.repeatWorldUnits));
                        }
                        continue;
                    }
                    if (!grass || blocked[k]) details.Hard(row,x,y);
                    // The Workshop prefab already supplies material overrides.
                    if (basis && surface && !custom[k] && surface!=lib.grass)
                        Batch(surface).Quad(new Vector2(x,y),new Vector2(x+1,y),new Vector2(x+1,y+1),
                            new Vector2(x,y+1),Mathf.Max(.05f,surface.repeatWorldUnits));
                    if (y!=0) continue;
                    if (!mask.TryGetValue(x,out var apron))
                    {
                        if (surface && (surface==lib.concrete || surface==lib.pavement)) apron=surface;
                        else if (x==access.x || t.category==BuildingCategory.Shop) apron=lib.pavement;
                    }
                    if (!apron || apron==lib.grass) continue;
                    if (basis) Batch(apron).Quad(new Vector2(x,-row.apron[x]),new Vector2(x+1,-row.apron[x+1]),
                        new Vector2(x+1,0),new Vector2(x,0),Mathf.Max(.05f,apron.repeatWorldUnits));
                    details.Hard(row,x,-Mathf.Min(row.apron[x],row.apron[x+1]),Mathf.Min(row.apron[x],row.apron[x+1]));
                }

            }
            foreach(var pair in batches) Surface(lib.PlotGrass(pair.Key)?"Workshop surface • "+pair.Key.name:"Workshop hard • "+pair.Key.name,pair.Value,basis,-7,pair.Key);
        }

        void Buildings(int id,Row row,TownshipDetails details,bool groundPass=true)
        {
            if (!spawned.Add(id)) { PlotGround(row,id,null,details); return; }
            for(int i=0;i<row.count;i++)
            if (!UrbanBuildingVisuals.ValidPrefab(row.At(i)))
                throw new InvalidOperationException($"Row {id} has a missing or changed Workshop prefab. Re-bake.");
            var basis=Child($"Row {id} • owner {row.owner+1}",world,row.origin);
            basis.localRotation=Quaternion.AngleAxis(Mathf.Atan2(row.right.y,row.right.x)*Mathf.Rad2Deg,Vector3.forward);
            // Offset the local frame to vary the deterministic Workshop prop stream per row.
            int phase=(unchecked(id*7919+bake.plan.rules.seed)&127);
            scratch.plots.Clear();
            for(int j=0;j<row.count;j++) {
                var member=Member(row,j);
                member.front+=Vector2Int.up*phase;
                member.depth+=Mathf.CeilToInt(row.garden);
                scratch.plots.Add(member);
            }
            var shifted=Child("Workshop",basis,Vector3.down*phase);
            var visuals=new UrbanBuildingVisuals(scratch,shifted,resources,null,row.garden,row.sharedRear,row.rearLink,row.rearFit,row.linkDirection,row.sideJoins,lib,gardens:row.gardens);
            visuals.SetRoofs(true);
            if(groundPass) PlotGround(row,id,basis,details);
        }

        void Surface(string name,SurfaceBatch batch,Transform grid,int order,UrbanSurfaceDefinition surface)
        {
            TownshipRoadVisuals.Render(name,batch,grid,order,ground,TownshipRoadVisuals.Tex(surface),
                TownshipRoadVisuals.Tint(surface,new Color(.29f,.38f,.21f)),resources);
        }

        static bool PlantProp(TownshipPayload.GardenProp prop){
            if(!prop.prefab)return false;
            // Collision bounds of foliage often include the canopy. They
            // still reserve navigation, but aren't a solid ground surface.
            var name=prop.prefab.name.ToLowerInvariant();
            if(name.Contains("[underplant]"))return true;
            foreach(var word in new[]{"planter","pot","box","fence","wall","bench","shed","paving","concrete","stand","table","chair","statue","barbecue","bin","fountain"})
                if(name.Contains(word)&&!(word=="box"&&name.Contains("boxwood")))return false;
            return name.Contains("tree")||name.Contains("bush")||name.Contains("shrub")||name.Contains("hedge")||
                name.Contains("plant")||name.Contains("fern")||name.Contains("flower")||name.Contains("foliage")||
                name.Contains("grass")||name.Contains("ivy")||name.Contains("boxwood")||prop.blocked==null||prop.blocked.Length==0;
        }

        // Industrial vegetation uses the actual authored building footprint,
        // not the plot rectangle or the broad zoning district. Keep this mask
        // separate from ground, access, navigation and garden reservations.
        internal static bool HasIndustry(Row row){
            for(int i=0;i<row.count;i++)if(row.At(i)&&row.At(i).category==BuildingCategory.Industrial)return true;
            return false;
        }
        internal static void IndustrialVegetationBuffer(bool[] mask,int size,Vector2 origin,Row row){
            const float buffer=5;
            for(int member=0;member<row.count;member++){
                var t=row.At(member);
                if(!t||t.category!=BuildingCategory.Industrial)continue;
                var plot=Member(row,member);
                var cells=new HashSet<Vector2Int>();
                void Add(int x,int y){
                    if(t.Contains(x,y))cells.Add(UrbanSurfaceConnections.WorldCell(plot,t,x,y));
                }
                var meta=t.visualPrefab?t.visualPrefab.GetComponent<WorkshopBuilding>():null;
                // Project all structural storey footprints, including authored
                // upper overhangs. Do not infer a building from yard surfacing.
                if(meta&&meta.storeys!=null)foreach(var storey in meta.storeys){
                    if(storey?.floors==null)continue;
                    foreach(var floor in storey.floors)if(floor!=null)Add(floor.x,floor.y);
                }
                // Legacy published templates may have logical floor/structure
                // cells instead of the Workshop structural snapshot.
                if(cells.Count==0&&t.placements!=null)foreach(var item in t.placements)
                    if(item!=null&&item.piece&&(item.piece.layer==BuildingLayer.Floor||
                        item.piece.layer==BuildingLayer.Structure))Add(item.x,item.y);
                if(cells.Count==0)continue;
                // Merge each contiguous metre run to avoid repeating the
                // radius scan for each interior cell of a large warehouse.
                for(int y=0;y<plot.depth;y++)for(int x=plot.front.x;x<plot.front.x+plot.width;){
                    if(!cells.Contains(new Vector2Int(x,y))){x++;continue;}
                    int end=x+1;
                    while(end<plot.front.x+plot.width&&cells.Contains(new Vector2Int(end,y)))end++;
                    float half=(end-x)*.5f;
                    var centre=row.origin-origin+row.right*(x+half)+row.Away*(y+.5f);
                    var extent=new Vector2(Mathf.Abs(row.right.x)*half+Mathf.Abs(row.Away.x)*.5f,
                        Mathf.Abs(row.right.y)*half+Mathf.Abs(row.Away.y)*.5f)+Vector2.one*buffer;
                    for(int py=Mathf.Max(0,Mathf.FloorToInt(centre.y-extent.y));py<Mathf.Min(size,Mathf.CeilToInt(centre.y+extent.y));py++)
                    for(int px=Mathf.Max(0,Mathf.FloorToInt(centre.x-extent.x));px<Mathf.Min(size,Mathf.CeilToInt(centre.x+extent.x));px++){
                        int i=py*size+px;if(mask[i])continue;
                        var d=new Vector2(px+.5f,py+.5f)-centre;
                        float a=Mathf.Max(0,Mathf.Abs(Vector2.Dot(d,row.right))-half);
                        float b=Mathf.Max(0,Mathf.Abs(Vector2.Dot(d,row.Away))-.5f);
                        if(a*a+b*b<=buffer*buffer)mask[i]=true;
                    }
                    x=end;
                }
            }
        }

        static void Exclude(TownshipChunk c,Row row,Vector2 origin)
        {
            Vector2 centre=row.origin-origin+(row.right*row.span+row.Away*row.depth)*.5f;
            int radius=Mathf.CeilToInt((row.span+row.depth)*.5f+row.garden+row.GardenPadding);
            for(int y=Mathf.Max(0,(int)centre.y-radius);y<=Mathf.Min(TownshipChunk.Size-1,(int)centre.y+radius);y++)
            for(int x=Mathf.Max(0,(int)centre.x-radius);x<=Mathf.Min(TownshipChunk.Size-1,(int)centre.x+radius);x++)
            {
                var v=new Vector2(x+.5f,y+.5f)+origin-row.origin;
                float a=Vector2.Dot(v,row.right), b=Vector2.Dot(v,row.Away);
                if (!TownshipPayload.InGarden(row.gardens,new Vector2(a,b)) && !(row.sideJoins!=null&&System.Array.Exists(row.sideJoins,j=>j.Contains(new Vector2(a,b)))) && (a<-.7f || a>row.span+.7f || b< -row.apron[Mathf.Clamp(Mathf.RoundToInt(a),0,row.apron.Length-1)]-1 || b>row.depth+TownshipPayload.GardenAt(row.garden,row.rearFit,a)+.7f)) continue;
                c.reserved[y*TownshipChunk.Size+x]=true;
            }
        }

        internal static void ProtectHomes(bool[] mask,int n,Vector2 origin,Row row){
            if(row.At(0).category==BuildingCategory.Shop||row.At(0).category==BuildingCategory.Industrial)return;
            var centre=row.origin-origin+(row.right*row.span+row.Away*row.depth)*.5f;
            int radius=Mathf.CeilToInt((row.span+row.depth)*.5f+row.GardenPadding)+3;
            for(int y=Mathf.Max(0,(int)centre.y-radius);y<=Mathf.Min(n-1,(int)centre.y+radius);y++)
            for(int x=Mathf.Max(0,(int)centre.x-radius);x<=Mathf.Min(n-1,(int)centre.x+radius);x++){
                var d=origin+new Vector2(x+.5f,y+.5f)-row.origin;
                var p=new Vector2(Vector2.Dot(d,row.right),Vector2.Dot(d,row.Away));
                if(p.x>=-3&&p.x<=row.span+3&&p.y>=-3&&p.y<=row.depth+row.garden+3){
                    mask[y*n+x]=true;continue;
                }
                if(row.gardens==null)continue;
                foreach(var g in row.gardens){
                    var point=p-Vector2.right*g.offset;
                    var a=g.outline[g.outline.Length-1];
                    foreach(var b in g.outline){
                        var edge=b-a;
                        float t=Mathf.Clamp01(Vector2.Dot(point-a,edge)/Mathf.Max(.000001f,edge.sqrMagnitude));
                        if((point-a-edge*t).sqrMagnitude<=9){mask[y*n+x]=true;break;}
                        a=b;
                    }
                    if(mask[y*n+x])break;
                }
            }
        }
        public int Layer(int index,int pass,TownshipPayload output)
        {
            var slice=bake.slices[index];
            var origin=bake.Origin(index);
            var grid=Child("Chunk "+(index+1),world,origin);
            output.origin=origin;
            if(pass==4)
            {
                output.lampHeight=bake.settings.lampHeight;
                output.intensity=bake.settings.intensity;
                output.litShader=metal?metal.shader:null;
                foreach(var lamp in slice.lamps){
                    var prefab=Fixture(lamp,out var emission);
                    output.lamps.Add(new TownshipPayload.Lamp{point=lamp.point,inward=lamp.inward,prefab=prefab,emissiveMaterial=emission});
                }
                return slice.lamps.Count;
            }
            var c=new TownshipChunk(bake.plan.rules.seed,index,bake.plan.rules.Across);
            var geo=new TownshipRoadGeometry(bake.plan,slice.routes.ToArray(),origin);
            geo.Rasterize(c);
            // Decal footprints are clipped to road geometry, including the deck over water.
            if(pass!=2)TownshipRiverMesh.Mask(bake.plan.river,origin,c,pass==3);
            try
            {
                if(pass!=3) output.groundShader=ground.shader;
                if(pass==0)
                {
                    output.plotSurfaces=lib;
                    TownshipRiverMesh.Build(bake,origin,output);
                }
                if(pass==2)
                {
                    var marks=TownshipRoadDecals.Plan(c,geo,lib);
                    foreach(var mark in marks) output.AddMark(mark.texture,-3,mark.center,mark.direction,mark.size,mark.opacity);
                    return marks.Count;
                }
                var details=new TownshipDetails(c,geo,lib,pass!=0);
                int count=0;
                foreach(int id in slice.rows)
                {
                    var row=bake.rows[id];
                    if(pass==0)
                    {
                        if(row.owner!=index) continue;
                        var members=new BuildingTemplate[row.count];
                        for(int j=0;j<row.count;j++) members[j]=row.At(j);
                        output.rows.Add(new TownshipPayload.Row{origin=row.origin,right=row.right,gap=row.gap,
                            phase=unchecked(id*7919+bake.plan.rules.seed)&127,pair=row.pair,
                            firstMirrored=row.firstMirrored,members=members,outdoorProps=row.outdoorProps,rearLink=row.rearLink,garden=row.garden,rearFit=row.rearFit,linkDirection=row.linkDirection,sharedRear=row.sharedRear,sideJoins=row.sideJoins,gardens=row.gardens});
                        count+=row.count;
                        continue;
                    }
                    Exclude(c,row,origin);
                    if(pass==3)details.ExcludeIndustry(row);
                    if(row.outdoorProps!=null)foreach(var prop in row.outdoorProps){
                        var point=row.origin+row.right*prop.position.x+row.Away*prop.position.y;
                        bool plant=PlantProp(prop);
                        void Reserve(Vector2 cell){
                            var q=Vector2Int.FloorToInt(cell-origin);
                            if((uint)q.x<TownshipChunk.Size&&(uint)q.y<TownshipChunk.Size){
                                int cellIndex=q.y*TownshipChunk.Size+q.x;
                                if(plant)details.Foliage(cellIndex);else c.hard[cellIndex]=true;
                            }
                        }
                        Reserve(point);
                        if(!plant)details.Hard(row,prop.position.x-.5f,prop.position.y-.5f);
                        if(prop.blocked!=null)foreach(var cell in prop.blocked)Reserve(cell);
                    }
                    Transform basis=null;
                    if(pass==1 && row.owner==index)
                    {
                        basis=Child("Plot "+id,world,row.origin);
                        basis.localRotation=Quaternion.AngleAxis(Mathf.Atan2(row.right.y,row.right.x)*Mathf.Rad2Deg,Vector3.forward);
                        count+=row.count;
                    }
                    PlotGround(row,id,basis,details);
                }
                if(pass==0 && slice.routes.Count>0) TownshipRoadVisuals.Build(c,geo,lib,grid,ground,resources,decals:false);
                if(pass==1) details.Render(grid,ground,resources,true,output);
                if(pass==3)
                {
                    if(bake.settings.trees && slice.trees.Count>0)
                    {
                        output.trees.AddRange(slice.trees);
                        output.treeRange=bake.settings.ranges[6];
                        output.treeZoom=bake.settings.zoomLimits[6];
                        foreach(var tree in slice.trees) c.navigation[tree.cell.y*TownshipChunk.Size+tree.cell.x]=Tile.Divider;
                        count+=slice.trees.Count;
                    }
                    count+=details.Plants(output,bake.settings,bake.plan.river);
                }
                return count;
            }
            finally { geo.ReleaseVisualSamples(); }
        }

        public void Construct(int index)
        {
            var slice=bake.slices[index];
            Vector2 origin=bake.Origin(index);
            var grid=Child("Chunk "+(index+1),world,origin);
            var c=new TownshipChunk(bake.plan.rules.seed,index,bake.plan.rules.Across);
            const int size=TownshipChunk.Size;
            var palette=bake.settings.palette;
            if (tiles.HasArtwork(lib.grass) || (palette && palette.solid))
            {
                grid.gameObject.AddComponent<Grid>();
                var layer=Child("Ground",grid,Vector3.forward*(WorldPlane.TerrainLocalZ+.003f));
                var map=layer.gameObject.AddComponent<UnityEngine.Tilemaps.Tilemap>();
                var renderer=layer.gameObject.AddComponent<UnityEngine.Tilemaps.TilemapRenderer>();
                renderer.sortingOrder=-20;
                renderer.sharedMaterial=palette && palette.material ? palette.material : ground;
                var cells=new UnityEngine.Tilemaps.TileBase[TownshipChunk.Count];
                for(int i=0;i<cells.Length;i++)
                    cells[i]=tiles.TileAt(lib.grass,c.seed,(int)origin.x+i%size,(int)origin.y+i/size);
                map.SetTilesBlock(new BoundsInt(0,0,0,size,size,1),cells);
                if (lib.grass) map.color=tiles.HasArtwork(lib.grass)?lib.grass.tint:lib.grass.placeholder;
            }
            else
            {
                var grass=new SurfaceBatch();
                grass.Quad(Vector2.zero,new Vector2(size,0),new Vector2(size,size),new Vector2(0,size),1);
                Surface("Grass",grass,grid,-21,lib.grass);
                grid.GetChild(0).localPosition+=Vector3.forward*.003f;
            }
            var geo=new TownshipRoadGeometry(bake.plan,slice.routes.ToArray(),origin);
            geo.Rasterize(c);
            TownshipRiverMesh.Mask(bake.plan.river,origin,c);
            var details=new TownshipDetails(c,geo,lib,bake.settings.vegetation);
            foreach(int id in slice.rows)
            {
                var row=bake.rows[id];
                Exclude(c,row,origin);
                details.ExcludeIndustry(row);
                Buildings(id,row,details);
            }
            if (slice.routes.Count>0) TownshipRoadVisuals.Build(c,geo,lib,grid,ground,resources);
            foreach(var lamp in slice.lamps) Streetlight(lamp,grid,origin);
            if (bake.settings.trees)
            {
                scratch.trees.Clear();
                scratch.trees.AddRange(slice.trees);
                foreach(var tree in slice.trees) c.navigation[tree.cell.y*size+tree.cell.x]=Tile.Divider;
                UrbanTrees.Build(scratch,grid);
            }
            details.Render(grid,ground,resources);
            geo.ReleaseVisualSamples();
        }
    }
}
