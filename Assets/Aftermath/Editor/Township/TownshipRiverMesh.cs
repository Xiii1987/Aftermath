using System.Collections.Generic;
using UnityEngine;

namespace Aftermath.Prototype.Editor
{
    // Clip in town coordinates, including UVs. The same span is used on both
    // sides of a chunk seam, without generating artificial end caps there.
    internal static class TownshipRiverMesh
    {
        const int N=TownshipPlan.ChunkSize;
        struct Vertex
        {
            public Vector3 p;
            public Vector2 uv;
            public Vertex(Vector3 point,float u,float v){p=point;uv=new Vector2(u,v);}
        }

        sealed class Batch
        {
            readonly Vector2 origin;
            readonly List<Vector3> points=new List<Vector3>();
            readonly List<Vector2> uv=new List<Vector2>();
            readonly List<int> triangles=new List<int>();
            List<Vertex> poly=new List<Vertex>(8),temp=new List<Vertex>(8);
            public Batch(Vector2 origin){this.origin=origin;}

            void Clip(int axis,float edge,int sign)
            {
                if(poly.Count==0)return;
                temp.Clear();
                var a=poly[poly.Count-1];
                foreach(var b in poly)
                {
                    bool inside=(a.p[axis]-edge)*sign>=0;
                    bool next=(b.p[axis]-edge)*sign>=0;
                    if(inside!=next)
                    {
                        float t=(edge-a.p[axis])/(b.p[axis]-a.p[axis]);
                        var v=new Vertex{p=Vector3.Lerp(a.p,b.p,t),uv=Vector2.Lerp(a.uv,b.uv,t)};
                        v.p[axis]=edge;
                        temp.Add(v);
                    }
                    if(next)temp.Add(b);
                    a=b;
                }
                var swap=temp;temp=poly;poly=swap;
            }

            public void Quad(Vector3 a,Vector3 b,Vector3 c,Vector3 d,float width,float from,float to)
            {
                poly.Clear();
                poly.Add(new Vertex(a,0,from));poly.Add(new Vertex(b,width,from));
                poly.Add(new Vertex(c,width,to));poly.Add(new Vertex(d,0,to));
                Clip(0,origin.x,1);Clip(0,origin.x+N,-1);
                Clip(1,origin.y,1);Clip(1,origin.y+N,-1);
                if(poly.Count<3)return;
                int start=points.Count;
                foreach(var v in poly){points.Add(v.p);uv.Add(v.uv);}
                for(int j=2;j<poly.Count;j++)
                {
                    if(Vector3.Cross(poly[j].p-poly[0].p,poly[j-1].p-poly[0].p).sqrMagnitude<1e-12f)continue;
                    triangles.Add(start);triangles.Add(start+j);triangles.Add(start+j-1);
                }
            }

            public void Emit(TownshipPayload output,Material material,Color colour,bool water=false)
            {
                if(triangles.Count==0)return;
                output.surfaces.Add(new TownshipPayload.Surface{
                    rotation=Quaternion.identity,vertices=points.ToArray(),uv=uv.ToArray(),
                    triangles=triangles.ToArray(),colours=System.Array.Empty<Color32>(),
                    order=water?-6:0,riverShader=water?Resources.Load<Shader>("AftermathRiver"):Shader.Find("Aftermath/Stylise/World"),
                    riverMaterial=material,riverTint=colour});
            }
        }

        public static void Mask(TownshipRiver river,Vector2 origin,TownshipChunk chunk,bool vegetation=false)
        {
            if(river?.Active!=true)return;
            for(int y=0;y<N;y++)
            {
                var b=river.Banks(origin.y+y+.5f);
                for(int x=Mathf.Max(0,(int)b.x-(int)origin.x-2);x<N && origin.x+x<=b.y+2;x++)
                {
                    int k=y*N+x;
                    if(vegetation)
                    {
                        chunk.riverMargin??=new bool[N*N];
                        chunk.riverMargin[k]=true;
                    }
                    else chunk.hard[k]=chunk.reserved[k]=true;
                    if(chunk.navigation[k]==Tile.Grass && origin.x+x+1>b.x && origin.x+x<b.y)
                        chunk.navigation[k]=Tile.Divider;
                }
            }
        }

        public static void Build(TownshipBake bake,Vector2 origin,TownshipPayload output)
        {
            var plan=bake.plan;
            var river=plan.river;
            if(river?.Active!=true)return;
            var water=new Batch(origin);
            float z=WorldPlane.GroundOverlayLocalZ(-6);
            for(int y=(int)origin.y;y<origin.y+N;y+=TownshipRiver.Step)
            {
                int next=y+TownshipRiver.Step;
                var a=river.Banks(y);var b=river.Banks(next);
                if(Mathf.Max(a.y,b.y)<origin.x || Mathf.Min(a.x,b.x)>origin.x+N)continue;
                water.Quad(new Vector3(a.x,y,z),new Vector3(a.y,y,z),
                    new Vector3(b.y,next,z),new Vector3(b.x,next,z),1,y,next);
            }
            water.Emit(output,null,Color.white,true);
            var wall=new Batch(origin);
            foreach(var road in plan.routes)
            {
                if(!road.HasBridge)continue;
                var a=road.bridgeStart;var b=road.bridgeEnd;
                float half=TownshipPlan.Asphalt(plan.rules,road.use)*.5f;
                float outside=half+plan.rules.pavement;
                if(Mathf.Min(a.x,b.x)>origin.x+N+outside || Mathf.Max(a.x,b.x)<origin.x-outside ||
                   Mathf.Min(a.y,b.y)>origin.y+N+outside || Mathf.Max(a.y,b.y)<origin.y-outside)continue;
                var along=(b-a).normalized;
                var right=new Vector2(along.y,-along.x);
                float length=(b-a).magnitude;
                Vector3 P(float x,float h,float s)
                {
                    var p=a+right*x+along*s;
                    return new Vector3(p.x,p.y,-h);
                }
                // RoadVisuals already spans the crossing at grade, including the kerbs
                // and markings. Only the masonry needs additional geometry.
                float start=4, end=length-4;
                const float height=.86f, thickness=.23f;
                for(int sign=-1;sign<=1;sign+=2)
                {
                    float l=sign>0?outside-thickness:-outside,r=l+thickness;
                    // U follows the span in metres, V is height. Clip after UV assignment.
                    wall.Quad(P(l,0,end),P(l,0,start),P(l,height,start),P(l,height,end),end-start,0,height);
                    wall.Quad(P(r,0,start),P(r,0,end),P(r,height,end),P(r,height,start),end-start,0,height);
                    wall.Quad(P(l,height,start),P(r,height,start),P(r,height,end),P(l,height,end),thickness,start,end);
                    wall.Quad(P(l,0,start),P(r,0,start),P(r,height,start),P(l,height,start),thickness,0,height);
                    wall.Quad(P(r,0,end),P(l,0,end),P(l,height,end),P(r,height,end),thickness,0,height);
                }
            }
            wall.Emit(output,bake.settings.bridgeParapet,new Color(.42f,.31f,.25f));
        }
    }
}
