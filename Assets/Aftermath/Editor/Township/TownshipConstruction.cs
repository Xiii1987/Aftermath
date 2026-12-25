using System;
using System.Collections.Generic;
using UnityEngine;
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
        readonly UrbanChunk scratch=new UrbanChunk(0,Vector2Int.zero);
        readonly Material ground, metal, bulb;
        readonly UrbanSurfaceLibrary lib;

        public TownshipConstruction(TownshipBake data,Transform root,List<Object> owned)
        {
            bake=data; world=root; resources=owned;
            lib=data.settings.surfaces;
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

        static Transform Child(string name,Transform parent,Vector3 position)
        {
            var t=new GameObject(name).transform;
            t.SetParent(parent,false); t.localPosition=position;
            return t;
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
            if (opt.lamp) Object.Instantiate(opt.lamp,pole,false);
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

        static UrbanPlot Member(Row row,int j)
        {
            return new UrbanPlot {id=j,width=row.width,depth=row.depth,template=row.template,
                front=new Vector2Int(row.gap+j*row.width,0),right=Vector2Int.right,away=Vector2Int.up,
                mirrored=row.pair && ((j%2==1)^row.firstMirrored)};
        }

        void Buildings(int id,Row row)
        {
            if (!spawned.Add(id)) return;
            if (!UrbanBuildingVisuals.ValidPrefab(row.template))
                throw new InvalidOperationException($"Row {id} has a missing or changed Workshop prefab. Re-bake.");
            var basis=Child($"Row {id} • owner {row.owner+1}",world,row.origin);
            basis.localRotation=Quaternion.AngleAxis(Mathf.Atan2(row.right.y,row.right.x)*Mathf.Rad2Deg,Vector3.forward);
            // Offset the local frame to vary the deterministic Workshop prop stream per row.
            int phase=(unchecked(id*7919+bake.plan.rules.seed)&127);
            scratch.plots.Clear();
            for(int j=0;j<row.count;j++) {
                var member=Member(row,j);
                member.front+=Vector2Int.up*phase;
                scratch.plots.Add(member);
            }
            var shifted=Child("Workshop",basis,Vector3.down*phase);
            var visuals=new UrbanBuildingVisuals(scratch,shifted,resources);
            visuals.SetRoofs(true);
            Aprons(row,basis);
        }

        void Aprons(Row row,Transform basis)
        {
            var batches=new Dictionary<UrbanSurfaceDefinition,SurfaceBatch>();
            var t=row.template;
            for(int j=0;j<row.count;j++)
            {
                var plot=Member(row,j);
                var access=UrbanSurfaceConnections.WorldCell(plot,t,t.accessCell.x,t.accessCell.y);
                var mask=new Dictionary<int,UrbanSurfaceDefinition>();
                if (t.surfaceMask!=null)
                foreach(var cell in t.surfaceMask)
                {
                    if (cell==null || !cell.surface) continue;
                    var q=UrbanSurfaceConnections.WorldCell(plot,t,cell.x,cell.y);
                    if (q.y<0 && q.y>=-2 && q.x>=plot.front.x && q.x<plot.front.x+row.width)
                        mask[q.x]=cell.surface;
                }
                for(int x=plot.front.x;x<plot.front.x+row.width;x++)
                {
                    if (!mask.TryGetValue(x,out var surface))
                    {
                        if (x!=access.x && t.category!=Aftermath.Buildings.BuildingCategory.Shop) continue;
                        surface=lib.pavement;
                    }
                    if (!surface) continue;
                    if (!batches.TryGetValue(surface,out var batch)) batches[surface]=batch=new SurfaceBatch();
                    batch.Quad(new Vector2(x,-row.apron[x]),new Vector2(x+1,-row.apron[x+1]),
                        new Vector2(x+1,0),new Vector2(x,0),Mathf.Max(.05f,surface.repeatWorldUnits));
                }
            }
            foreach(var pair in batches) Surface("Frontage mask",pair.Value,basis,-7,pair.Key);
        }

        void Surface(string name,SurfaceBatch batch,Transform grid,int order,UrbanSurfaceDefinition surface)
        {
            TownshipRoadVisuals.Render(name,batch,grid,order,ground,TownshipRoadVisuals.Tex(surface),
                TownshipRoadVisuals.Tint(surface,new Color(.29f,.38f,.21f)),resources);
        }

        static void Exclude(UrbanChunk c,Row row,Vector2 origin,int id)
        {
            Vector2 centre=row.origin-origin+(row.right*row.span+row.Away*row.depth)*.5f;
            int radius=Mathf.CeilToInt((row.span+row.depth)*.5f)+6;
            for(int y=Mathf.Max(0,(int)centre.y-radius);y<=Mathf.Min(249,(int)centre.y+radius);y++)
            for(int x=Mathf.Max(0,(int)centre.x-radius);x<=Mathf.Min(249,(int)centre.x+radius);x++)
            {
                var v=new Vector2(x+.5f,y+.5f)+origin-row.origin;
                float a=Vector2.Dot(v,row.right), b=Vector2.Dot(v,row.Away);
                if (a<-.7f || a>row.span+.7f || b< -row.apron[Mathf.Clamp(Mathf.RoundToInt(a),0,row.apron.Length-1)]-1 || b>row.depth+.7f) continue;
                int k=y*250+x;
                c.plotIds[k]=id;
                c.authoredGround[k]=true;
            }
        }

        public void Construct(int index)
        {
            var slice=bake.slices[index];
            Vector2 origin=Origin(index);
            var grid=Child("Chunk "+(index+1),world,origin);
            var c=new UrbanChunk(bake.plan.rules.seed,new Vector2Int(index%8,index/8));
            var grass=new SurfaceBatch();
            grass.Quad(Vector2.zero,new Vector2(250,0),new Vector2(250,250),new Vector2(0,250),
                lib.grass?Mathf.Max(.1f,lib.grass.repeatWorldUnits):1);
            Surface("Grass",grass,grid,-21,lib.grass);
            grid.GetChild(0).localPosition+=Vector3.forward*.003f;
            var geo=new TownshipRoadGeometry(bake.plan,slice.routes.ToArray(),origin);
            geo.Rasterize(c);
            foreach(int id in slice.rows)
            {
                var row=bake.rows[id];
                Exclude(c,row,origin,id);
                Buildings(id,row);
            }
            if (slice.routes.Count>0) TownshipRoadVisuals.Build(c,geo,lib,grid,ground,resources);
            geo.ReleaseVisualSamples();
            foreach(var lamp in slice.lamps) Streetlight(lamp,grid,origin);
            if (bake.settings.trees)
            {
                c.trees.AddRange(slice.trees);
                foreach(var tree in slice.trees) c.navigation[UrbanChunk.I(tree.cell)]=Tile.Divider;
                UrbanTrees.Build(c,grid);
            }
            if (bake.settings.vegetation) UrbanGroundDecorations.Build(c,lib,grid,resources);
        }
    }
}
