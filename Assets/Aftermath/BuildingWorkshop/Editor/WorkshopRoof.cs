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
            var detail=data.roofDetail??new WorkshopRoofDetail();
            var footprint=new HashSet<Vector2Int>();foreach(var floor in data.floors)footprint.Add(new Vector2Int(floor.x,floor.y));
            var wallByEdge=new Dictionary<Vector3Int,WorkshopWall>();foreach(var wall in data.walls)if(wall!=null)wallByEdge[new Vector3Int(wall.x,wall.y,wall.vertical?1:0)]=wall;
            var fit=new WorkshopGeometry.BoundaryFit(d,data.walls);
            // Expand only complete external runs. Internal bay seams and boundaries
            // against an upper storey stay on the shared grid line.
            bool Exposed(int x,int y,int count,bool vertical,int outside){
                for(int i=0;i<count;i++){
                    int ex=x+(vertical?0:i),ey=y+(vertical?i:0);
                    var neighbour=new Vector2Int(ex+(vertical&&outside<0?-1:0),ey+(!vertical&&outside<0?-1:0));
                    if(footprint.Contains(neighbour))return false;
                    if(!wallByEdge.TryGetValue(new Vector3Int(ex,ey,vertical?1:0),out var wall)||!wall.exterior||wall.partyWall)return false;
                }return true;
            }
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
            var edgeTris=new List<int>();var ridgeTris=new List<int>();var gutterTris=new List<int>();
            float slope=Mathf.Tan(Mathf.Clamp(data.roofPitch,5,60)*Mathf.Deg2Rad);
            bool alongX=d.roadFrontage==Frontage.North||d.roadFrontage==Frontage.South;
            void Tri(Vector3 a,Vector3 b,Vector3 c,Vector3 desired,List<int> triangles,Vector2 ua,Vector2 ub,Vector2 uc){
                var cross=Vector3.Cross(b-a,c-a);if(cross.sqrMagnitude<1e-10f)return;
                if(Vector3.Dot(cross,desired)<0){var t=b;b=c;c=t;var u=ub;ub=uc;uc=u;}
                int k=verts.Count;verts.Add(a);verts.Add(b);verts.Add(c);uv.Add(ua);uv.Add(ub);uv.Add(uc);triangles.Add(k);triangles.Add(k+1);triangles.Add(k+2);
            }
            // Extrude a cross-section along one straight run. Profile coordinates
            // are metres across the run and metres vertically above its reference.
            // Clockwise profile viewed in (across, up); UVs use physical distances.
            void Sweep(Vector3[] a,Vector3[] b,List<int> bucket,bool cap){
                float length=Vector3.Distance(a[0],b[0]),v=0;
                for(int k=0;k<a.Length;k++){
                    int j=(k+1)%a.Length;
                    float next=v+Vector3.Distance(a[k],a[j]);
                    var normal=Vector3.Cross(a[j]-a[k],b[k]-a[k]);
                    if(normal.sqrMagnitude<1e-10f)normal=Vector3.Cross(a[j]-a[k],b[j]-a[k]);
                    Tri(a[k],a[j],b[j],normal,bucket,new Vector2(0,v),new Vector2(0,next),new Vector2(length,next));
                    Tri(a[k],b[j],b[k],normal,bucket,new Vector2(0,v),new Vector2(length,next),new Vector2(length,v));
                    v=next;
                }
                if(!cap)return;
                var dir=b[0]-a[0];
                for(int k=1;k+1<a.Length;k++){
                    Tri(a[0],a[k],a[k+1],-dir,bucket,Vector2.zero,new Vector2(Vector3.Distance(a[0],a[k]),0),new Vector2(0,Vector3.Distance(a[0],a[k+1])));
                    Tri(b[0],b[k],b[k+1],dir,bucket,Vector2.zero,new Vector2(Vector3.Distance(b[0],b[k]),0),new Vector2(0,Vector3.Distance(b[0],b[k+1])));
                }
            }
            for(int y=0;y<d.depth;y++)for(int x=0;x<d.width;x++){
                if(!cells.Contains(new Vector2Int(x,y)))continue;
                int w=1,h=1;while(cells.Contains(new Vector2Int(x+w,y)))w++;
                bool row=true;while(row){for(int j=0;j<w;j++)if(!cells.Contains(new Vector2Int(x+j,y+h))){row=false;break;}if(row)h++;}
                for(int j=0;j<w;j++)for(int k=0;k<h;k++)cells.Remove(new Vector2Int(x+j,y+k));
                float l=x-EdgeOffset(x,y,h,true,-1),r=x+w+EdgeOffset(x+w,y,h,true,1),b=y-EdgeOffset(x,y,w,false,-1),t=y+h+EdgeOffset(x,y+h,w,false,1);
                var lo=fit.Map(new Vector3(l,b,0));var hi=fit.Map(new Vector3(r,t,0));l=lo.x;b=lo.y;r=hi.x;t=hi.y;
                var wallPolygon=new List<Vector2>{new Vector2(l,b),new Vector2(r,b),new Vector2(r,t),new Vector2(l,t)};
                bool[] exposed={Exposed(x,y,w,false,-1),Exposed(x+w,y,h,true,1),Exposed(x,y+h,w,false,1),Exposed(x,y,h,true,-1)};
                float overhang=Mathf.Clamp(detail.overhang,0,.5f),clear=WorkshopGeometry.BoundaryClearance;
                float L=exposed[3]?Mathf.Max(clear,l-overhang):l,R=exposed[1]?Mathf.Min(d.width-clear,r+overhang):r;
                float B=exposed[0]?Mathf.Max(clear,b-overhang):b,T=exposed[2]?Mathf.Min(d.depth-clear,t+overhang):t;
                var polygon=new List<Vector2>{new Vector2(L,B),new Vector2(R,B),new Vector2(R,T),new Vector2(L,T)};
                var west=new Plane2(1,0,-l);var east=new Plane2(-1,0,r);var south=new Plane2(0,1,-b);var north=new Plane2(0,-1,t);
                Plane2[] planes;
                switch(data.roofType){
                    case WorkshopRoofType.Hipped:planes=new[]{west,east,south,north};break;
                    case WorkshopRoofType.GabledTerrace:planes=alongX?new[]{south,north}:new[]{west,east};break;
                    case WorkshopRoofType.MonoPitch:planes=alongX?new[]{south}:new[]{west};break;
                    default:planes=new[]{new Plane2(0,0,0)};break;
                }
                float Height(Vector2 p){float z=float.PositiveInfinity;foreach(var plane in planes)z=Mathf.Min(z,plane.At(p));return d.wallHeight+z*slope+.025f;}
                Vector3 P(Vector2 p)=>new Vector3(p.x,p.y,-Height(p));
                // Profile vertices conform to the actual roof height field. Clamp
                // across the ends at hips/plot boundaries rather than overshooting.
                Vector3[] Section(Vector2 p,Vector2 across,Vector2[] profile,bool followRoof){
                    var result=new Vector3[profile.Length];
                    for(int k=0;k<profile.Length;k++){
                        var q=p+across*profile[k].x;q=new Vector2(Mathf.Clamp(q.x,L,R),Mathf.Clamp(q.y,B,T));
                        result[k]=new Vector3(q.x,q.y,-(followRoof?Height(q):Height(p))-profile[k].y);
                    }return result;
                }
                void Ridge(Vector2 a,Vector2 c){
                    if(!detail.ridge||Vector2.Distance(a,c)<.005f)return;
                    var dir=(c-a).normalized;var across=new Vector2(-dir.y,dir.x);
                    float half=Mathf.Clamp(detail.ridgeWidth,.05f,.8f)*.5f,high=Mathf.Clamp(detail.ridgeHeight,.02f,.4f);
                    var profile=new[]{new Vector2(-half,.008f),new Vector2(-half*.65f,high*.65f),new Vector2(0,high),new Vector2(half*.65f,high*.65f),new Vector2(half,.008f),new Vector2(half,-.008f),new Vector2(-half,-.008f)};
                    Sweep(Section(a,across,profile,true),Section(c,across,profile,true),ridgeTris,false);
                }
                for(int i=0;i<planes.Length;i++){
                    var poly=new List<Vector2>(polygon);
                    for(int j=0;j<planes.Length&&poly.Count>0;j++)if(i!=j)poly=Clip(poly,planes[i],planes[j]);
                    Vector2 RoofUV(Vector2 p){
                        var n=planes[i].n;
                        Vector2 raw=n.sqrMagnitude<.5f?p:new Vector2(n.y!=0?p.x:p.y,planes[i].At(p)*Mathf.Sqrt(1+slope*slope));
                        return Vector2.Scale(raw,data.roofUVScale)+data.roofUVOffset;
                    }
                    // Shared edges of clipped planes are the exact ridge/hip lines.
                    // Emit once per pair, excluding duplicate zero-length edges.
                    if(detail.ridge)for(int j=0;j<poly.Count;j++){
                        var a=poly[j];var c=poly[(j+1)%poly.Count];
                        for(int k=i+1;k<planes.Length;k++)if(Mathf.Abs(planes[i].At(a)-planes[k].At(a))<.0005f&&Mathf.Abs(planes[i].At(c)-planes[k].At(c))<.0005f){Ridge(a,c);break;}
                    }
                    for(int j=1;j+1<poly.Count;j++)Tri(P(poly[0]),P(poly[j]),P(poly[j+1]),Vector3.back,roof,RoofUV(poly[0]),RoofUV(poly[j]),RoofUV(poly[j+1]));
                }
                // Follow each exposed perimeter run; split at slope changes so
                // gabled verges follow the peak. No trim on party walls, internal
                // bays or upper-storey abutments. Keep all profiles inside the plot.
                for(int edge=0;edge<4;edge++){
                    if(!exposed[edge])continue;
                    var a=polygon[edge];var c=polygon[(edge+1)%4];var dir=(c-a).normalized;var inward=new Vector2(-dir.y,dir.x);
                    var cuts=new List<float>{0,1};
                    for(int i=0;i<planes.Length;i++)for(int j=i+1;j<planes.Length;j++){
                        float f=planes[i].At(a)-planes[j].At(a),g=planes[i].At(c)-planes[j].At(c);
                        if(f*g<0)cuts.Add(f/(f-g));
                    }
                    cuts.Sort();
                    float ew=Mathf.Clamp(detail.edgeWidth,.02f,.5f),eh=Mathf.Clamp(detail.edgeHeight,.02f,.8f);
                    float gw=Mathf.Clamp(detail.gutterWidth,.04f,.4f),gh=Mathf.Clamp(detail.gutterDepth,.03f,.3f);
                    for(int k=0;k+1<cuts.Count;k++){
                        var p=Vector2.Lerp(a,c,cuts[k]);var q=Vector2.Lerp(a,c,cuts[k+1]);
                        if(Vector2.Distance(p,q)<.001f)continue;
                        if(detail.edgeStyle!=WorkshopRoofEdgeStyle.None){
                            float top=detail.edgeStyle==WorkshopRoofEdgeStyle.Parapet?eh:detail.edgeStyle==WorkshopRoofEdgeStyle.Flashing?Mathf.Min(eh,.035f):.012f;
                            float bottom=detail.edgeStyle==WorkshopRoofEdgeStyle.Parapet?-.015f:-eh;
                            var profile=new[]{new Vector2(0,top),new Vector2(ew,top),new Vector2(ew,bottom),new Vector2(0,bottom)};
                            Sweep(Section(p,inward,profile,true),Section(q,inward,profile,true),edgeTris,true);
                        }
                        // Gutters only on genuinely draining, level eaves.
                        var mid=(p+q)*.5f;
                        if(detail.gutter&&planes.Length>0&&Mathf.Abs(Height(p)-Height(q))<.001f&&Height(mid+inward*.02f)>Height(mid)+.0001f){
                            float offset=detail.edgeStyle==WorkshopRoofEdgeStyle.None?0:ew;
                            float upper=-.025f,lower=upper-gh,thick=Mathf.Min(.012f,gh*.25f);
                            // Open U-section (with a solid wall thickness). Its ends
                            // remain open for future downpipe/end-cap assets.
                            var profile=new[]{new Vector2(offset,upper),new Vector2(offset+thick,upper),new Vector2(offset+thick,lower+thick),new Vector2(offset+gw-thick,lower+thick),new Vector2(offset+gw-thick,upper),new Vector2(offset+gw,upper),new Vector2(offset+gw,lower),new Vector2(offset,lower)};
                            Sweep(Section(p,inward,profile,false),Section(q,inward,profile,false),gutterTris,false);
                        }
                    }
                }
                // Close exposed roof ends and flat fascia. Gable ends need a
                // midpoint to meet the ridge; avoid a single flat chord.
                for(int edge=0;edge<4;edge++){
                    var a=wallPolygon[edge];var c=wallPolygon[(edge+1)%4];var mid=(a+c)*.5f;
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
            var materials=new List<Material>{data.roofMaterial!=null?data.roofMaterial:d.cap!=null?d.cap:d.plaster,data.roofWallMaterial!=null?data.roofWallMaterial:d.brick!=null?d.brick:d.plaster};
            var buckets=new List<List<int>>{roof,ends};
            void AddDetail(List<int> tris,Material material){
                if(tris.Count==0)return;
                if(material==null)material=d.cap!=null?d.cap:materials[0];
                int slot=materials.IndexOf(material);
                if(slot<0){materials.Add(material);buckets.Add(tris);}else buckets[slot].AddRange(tris);
            }
            AddDetail(edgeTris,detail.edgeMaterial);AddDetail(ridgeTris,detail.ridgeMaterial);AddDetail(gutterTris,detail.gutterMaterial);
            mesh.SetVertices(verts);mesh.SetUVs(0,uv);mesh.subMeshCount=buckets.Count;
            for(int i=0;i<buckets.Count;i++)mesh.SetTriangles(buckets[i],i);
            mesh.RecalculateNormals();mesh.RecalculateBounds();if(verts.Count>0)mesh.RecalculateTangents();
            return new WorkshopGeometry.Part{name=mesh.name,mesh=mesh,materials=materials.ToArray()};
        }
    }
}
