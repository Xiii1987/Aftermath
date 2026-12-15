using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using Aftermath.Buildings;

namespace Aftermath.BuildingWorkshop.Editor
{
    // Height-field roofs split at exact plane intersections. Nonrectangular
    // footprints are partitioned into disjoint rectangles (separate roof bays).
    internal static class WorkshopRoof
    {
        struct Plane2
        {
            internal Vector2 n;internal float c;
            internal Plane2(float x,float y,float c){n=new Vector2(x,y);this.c=c;}
            internal float At(Vector2 p)=>Vector2.Dot(n,p)+c;
        }
        static List<Vector2> Clip(List<Vector2> poly,Plane2 a,Plane2 b){
            var output=new List<Vector2>();
            for(int i=0;i<poly.Count;i++){
                var p=poly[i];var q=poly[(i+1)%poly.Count];float dp=a.At(p)-b.At(p),dq=a.At(q)-b.At(q);
                if(dp<=0)output.Add(p);
                if((dp<0&&dq>0)||(dp>0&&dq<0))output.Add(Vector2.Lerp(p,q,dp/(dp-dq)));
            }return output;
        }
        internal static WorkshopGeometry.Part Build(WorkshopDesign d,int level){
            var data=d.Snapshot(level);if(!data.roofEnabled||data.roofType==WorkshopRoofType.None)return null;
            var cells=new HashSet<Vector2Int>();
            foreach(var f in data.floors){var p=new Vector2Int(f.x,f.y);if((data.roofExcluded==null||!data.roofExcluded.Contains(p))&&(level+1>=d.StoreyCount||!d.ContainsCell(level+1,p.x,p.y)))cells.Add(p);}
            if(cells.Count==0)return null;
            var footprint=new HashSet<Vector2Int>();foreach(var floor in data.floors)footprint.Add(new Vector2Int(floor.x,floor.y));
            var wallByEdge=new Dictionary<Vector3Int,WorkshopWall>();foreach(var wall in data.walls)if(wall!=null)wallByEdge[new Vector3Int(wall.x,wall.y,wall.vertical?1:0)]=wall;
            var fit=new WorkshopGeometry.BoundaryFit(d,data.walls);
            // Expand only complete external runs. Internal bay seams and boundaries
            // against an upper storey stay on the shared grid line.
            float EdgeOffset(int x,int y,int count,bool vertical,int outside){
                float half=float.PositiveInfinity;
                for(int i=0;i<count;i++){
                    int ex=x+(vertical?0:i),ey=y+(vertical?i:0);
                    var neighbour=new Vector2Int(ex+(vertical&&outside<0?-1:0),ey+(!vertical&&outside<0?-1:0));
                    if(footprint.Contains(neighbour))return 0;
                    if(!wallByEdge.TryGetValue(new Vector3Int(ex,ey,vertical?1:0),out var wall)||!wall.exterior)return 0;
                    half=Mathf.Min(half,d.Thickness(wall)*.5f);
                }return float.IsInfinity(half)?0:half;
            }
            var verts=new List<Vector3>();var uv=new List<Vector2>();var roof=new List<int>();var ends=new List<int>();
            float slope=Mathf.Tan(Mathf.Clamp(data.roofPitch,5,60)*Mathf.Deg2Rad);
            bool alongX=d.roadFrontage==Frontage.North||d.roadFrontage==Frontage.South;
            void Tri(Vector3 a,Vector3 b,Vector3 c,Vector3 desired,List<int> triangles,Vector2 ua,Vector2 ub,Vector2 uc){
                var cross=Vector3.Cross(b-a,c-a);if(cross.sqrMagnitude<1e-10f)return;
                if(Vector3.Dot(cross,desired)<0){var t=b;b=c;c=t;var u=ub;ub=uc;uc=u;}
                int k=verts.Count;verts.Add(a);verts.Add(b);verts.Add(c);uv.Add(ua);uv.Add(ub);uv.Add(uc);triangles.Add(k);triangles.Add(k+1);triangles.Add(k+2);
            }
            for(int y=0;y<d.depth;y++)for(int x=0;x<d.width;x++){
                if(!cells.Contains(new Vector2Int(x,y)))continue;
                int w=1,h=1;while(cells.Contains(new Vector2Int(x+w,y)))w++;
                bool row=true;while(row){for(int j=0;j<w;j++)if(!cells.Contains(new Vector2Int(x+j,y+h))){row=false;break;}if(row)h++;}
                for(int j=0;j<w;j++)for(int k=0;k<h;k++)cells.Remove(new Vector2Int(x+j,y+k));
                float l=x-EdgeOffset(x,y,h,true,-1),r=x+w+EdgeOffset(x+w,y,h,true,1),b=y-EdgeOffset(x,y,w,false,-1),t=y+h+EdgeOffset(x,y+h,w,false,1);
                var lo=fit.Map(new Vector3(l,b,0));var hi=fit.Map(new Vector3(r,t,0));l=lo.x;b=lo.y;r=hi.x;t=hi.y;
                var polygon=new List<Vector2>{new Vector2(l,b),new Vector2(r,b),new Vector2(r,t),new Vector2(l,t)};
                var west=new Plane2(1,0,-l);var east=new Plane2(-1,0,r);var south=new Plane2(0,1,-b);var north=new Plane2(0,-1,t);
                Plane2[] planes;
                switch(data.roofType){
                    case WorkshopRoofType.Hipped:planes=new[]{west,east,south,north};break;
                    case WorkshopRoofType.GabledTerrace:planes=alongX?new[]{south,north}:new[]{west,east};break;
                    case WorkshopRoofType.MonoPitch:planes=alongX?new[]{south}:new[]{west};break;
                    default:planes=new[]{new Plane2(0,0,0)};break;
                }
                float Height(Vector2 p){float z=float.PositiveInfinity;foreach(var plane in planes)z=Mathf.Min(z,plane.At(p));return d.wallHeight+Mathf.Max(0,z)*slope+.025f;}
                Vector3 P(Vector2 p)=>new Vector3(p.x,p.y,-Height(p));
                for(int i=0;i<planes.Length;i++){
                    var poly=new List<Vector2>(polygon);
                    for(int j=0;j<planes.Length&&poly.Count>0;j++)if(i!=j)poly=Clip(poly,planes[i],planes[j]);
                    Vector2 RoofUV(Vector2 p){
                        var n=planes[i].n;
                        Vector2 raw=n.sqrMagnitude<.5f?p:new Vector2(n.y!=0?p.x:p.y,planes[i].At(p)*Mathf.Sqrt(1+slope*slope));
                        return Vector2.Scale(raw,data.roofUVScale)+data.roofUVOffset;
                    }
                    for(int j=1;j+1<poly.Count;j++)Tri(P(poly[0]),P(poly[j]),P(poly[j+1]),Vector3.back,roof,RoofUV(poly[0]),RoofUV(poly[j]),RoofUV(poly[j+1]));
                }
                // Close exposed roof ends and flat fascia. Gable ends need a
                // midpoint to meet the ridge; avoid a single flat chord.
                for(int edge=0;edge<4;edge++){
                    var a=polygon[edge];var c=polygon[(edge+1)%4];var mid=(a+c)*.5f;
                    Vector2[] pts={a,mid,c};var tangent=(c-a).normalized;var normal=new Vector3(tangent.y,-tangent.x,0);
                    for(int j=0;j<2;j++){
                        var aa=pts[j];var bb=pts[j+1];var pa=P(aa);var pb=P(bb);
                        var ba=new Vector3(aa.x,aa.y,-d.wallHeight);var bc=new Vector3(bb.x,bb.y,-d.wallHeight);
                        float u0=Vector2.Dot(aa,tangent),u1=Vector2.Dot(bb,tangent);
                        Tri(ba,bc,pb,normal,ends,new Vector2(u0,0),new Vector2(u1,0),new Vector2(u1,(-pb.z-d.wallHeight)/WorkshopDesign.StandardStoreyHeight));
                        Tri(ba,pb,pa,normal,ends,new Vector2(u0,0),new Vector2(u1,(-pb.z-d.wallHeight)/WorkshopDesign.StandardStoreyHeight),new Vector2(u0,(-pa.z-d.wallHeight)/WorkshopDesign.StandardStoreyHeight));
                    }
                }
            }
            var mesh=new Mesh{name="Generated "+data.roofType+" roof",indexFormat=verts.Count>65535?IndexFormat.UInt32:IndexFormat.UInt16};
            mesh.SetVertices(verts);mesh.SetUVs(0,uv);mesh.subMeshCount=2;mesh.SetTriangles(roof,0);mesh.SetTriangles(ends,1);mesh.RecalculateNormals();mesh.RecalculateBounds();if(verts.Count>0)mesh.RecalculateTangents();
            return new WorkshopGeometry.Part{name=mesh.name,mesh=mesh,materials=new[]{data.roofMaterial!=null?data.roofMaterial:d.cap!=null?d.cap:d.plaster,data.roofWallMaterial!=null?data.roofWallMaterial:d.brick!=null?d.brick:d.plaster}};
        }
    }
}
