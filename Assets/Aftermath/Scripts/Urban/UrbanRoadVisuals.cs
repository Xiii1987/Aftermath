using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using Object=UnityEngine.Object;
using Route=Aftermath.Prototype.UrbanRoadGeometry.Route;
namespace Aftermath.Prototype
{
    public static class UrbanRoadVisuals
    {
        const int N=UrbanChunk.Size;
        public struct MarkingStats { public int junctions,approaches,centreDashes,giveWayDashes,triangles,singleDashes,solidApproaches,decals; }
        internal sealed class Geometry
        {
            internal readonly List<Vector3> v=new List<Vector3>();internal readonly List<Vector2> uv=new List<Vector2>();internal readonly List<int> indices=new List<int>();readonly List<Color32> colors=new List<Color32>();
            public int Count=>indices.Count;
            public void Poly(List<Vector2> p,float scale){if(p.Count<3)return;int start=v.Count;foreach(var q in p){v.Add(q);uv.Add(q/scale);colors.Add(Color.white);}for(int i=1;i+1<p.Count;i++){indices.Add(start);indices.Add(start+i+1);indices.Add(start+i);}}
            public void Quad(Vector2 a,Vector2 b,Vector2 c,Vector2 d,Vector2 ua,Vector2 ub,Vector2 uc,Vector2 ud,Color color){int i=v.Count;v.Add(a);v.Add(b);v.Add(c);v.Add(d);uv.Add(ua);uv.Add(ub);uv.Add(uc);uv.Add(ud);for(int k=0;k<4;k++)colors.Add(color);indices.Add(i);indices.Add(i+2);indices.Add(i+1);indices.Add(i);indices.Add(i+3);indices.Add(i+2);}
            public void Quad(Vector2 a,Vector2 b,Vector2 c,Vector2 d,float scale){Quad(a,b,c,d,a/scale,b/scale,c/scale,d/scale,Color.white);}
            public void Rect(Vector2 center,Vector2 forward,float width,float length,Color color){var n=new Vector2(forward.y,-forward.x)*width*.5f;var f=forward*length*.5f;Quad(center-n-f,center+n-f,center+n+f,center-n+f,Vector2.zero,Vector2.right,Vector2.one,Vector2.up,color);}
            public void Stroke(Vector2 a,Vector2 b,float width){var d=b-a;if(d.sqrMagnitude<.000001f)return;Rect((a+b)*.5f,d.normalized,width,d.magnitude,Color.white);}
            internal void MarkPoly(List<MarkVertex> poly){if(poly.Count<3)return;int start=v.Count;foreach(var q in poly){v.Add(q.p);uv.Add(q.uv);colors.Add(Color.white);}for(int i=1;i+1<poly.Count;i++){indices.Add(start);indices.Add(start+i);indices.Add(start+i+1);}}
            public Mesh Make(string name,Color tint){var m=new Mesh{name=name,indexFormat=v.Count>65535?IndexFormat.UInt32:IndexFormat.UInt16};m.SetVertices(v);m.SetUVs(0,uv);m.SetTriangles(indices,0);var c=new Color32[v.Count];for(int i=0;i<c.Length;i++)c[i]=(Color)colors[i]*tint;m.colors32=c;m.RecalculateBounds();return m;}
        }
        static float Cross(Vector2 a,Vector2 b)=>a.x*b.y-a.y*b.x;
        static Vector2 Clamp(Vector2 p)=>new Vector2(Mathf.Clamp(p.x,0,N),Mathf.Clamp(p.y,0,N));
        static float Repeat(UrbanSurfaceDefinition s)=>s==null?1:Mathf.Max(.05f,s.repeatWorldUnits);
        // Mesh sampling is independent of the navigation grid. Interpolate the zero contour inside subcells.
        internal struct MarkVertex {public Vector2 p,uv;public MarkVertex(Vector2 p,Vector2 uv){this.p=p;this.uv=uv;}}
        sealed class Field
        {
            public readonly int cells;readonly float step;readonly float[] values;
            public Field(UrbanRoadGeometry road,float spacing){cells=Mathf.CeilToInt(N/Mathf.Clamp(spacing,.15f,.5f));step=N/(float)cells;values=new float[(cells+1)*(cells+1)];// Only samples near the asphalt/pavement contour need exact distances. A conservative
                // 2m margin is greater than the diagonal of a coarse 1m cell and a subcell.
                var coarse=new float[N*N];for(int y=0;y<N;y++)for(int x=0;x<N;x++)coarse[y*N+x]=road.CellDistance(x,y);
                for(int y=0;y<=cells;y++)for(int x=0;x<=cells;x++){float px=x*step,py=y*step;float d=coarse[Mathf.Min(N-1,Mathf.FloorToInt(py))*N+Mathf.Min(N-1,Mathf.FloorToInt(px))];values[y*(cells+1)+x]=d>road.pavementWidth+2?d:(step==.25f?road.QuarterDistance(x,y):road.Distance(new Vector2(px,py)));}}
            public float At(Vector2 p){float x=Mathf.Clamp(p.x/step,0,cells),y=Mathf.Clamp(p.y/step,0,cells);int i=Mathf.Min(cells-1,Mathf.FloorToInt(x)),j=Mathf.Min(cells-1,Mathf.FloorToInt(y));int k=j*(cells+1)+i;return Mathf.Lerp(Mathf.Lerp(values[k],values[k+1],x-i),Mathf.Lerp(values[k+cells+1],values[k+cells+2],x-i),y-j);}
            public Vector2 Normal(Vector2 p){float h=.04f;return new Vector2(At(p+Vector2.right*h)-At(p-Vector2.right*h),At(p+Vector2.up*h)-At(p-Vector2.up*h)).normalized;}
            public void Mesh(Geometry g,float level,float repeat,List<Edge> edges){var p=new Vector2[4];var d=new float[4];var poly=new List<Vector2>(5);for(int y=0;y<cells;y++)for(int x=0;x<cells;x++){int k=y*(cells+1)+x;d[0]=values[k]-level;d[1]=values[k+1]-level;d[2]=values[k+cells+2]-level;d[3]=values[k+cells+1]-level;int inside=0;for(int a=0;a<4;a++)if(d[a]<=0)inside++;if(inside==0)continue;p[0]=new Vector2(x*step,y*step);p[1]=p[0]+Vector2.right*step;p[2]=p[1]+Vector2.up*step;p[3]=p[0]+Vector2.up*step;if(inside==4){g.Quad(p[0],p[1],p[2],p[3],repeat);continue;}Clip(0,1,2,p,d,g,repeat,edges,poly);Clip(0,2,3,p,d,g,repeat,edges,poly);}}
            static void Cut(List<MarkVertex> input,List<MarkVertex> output,Func<Vector2,float> signed){output.Clear();if(input.Count==0)return;var prev=input[input.Count-1];float pd=signed(prev.p);foreach(var cur in input){float cd=signed(cur.p);bool a=pd>=0,b=cd>=0;if(a!=b){float t=pd/(pd-cd);output.Add(new MarkVertex(Vector2.Lerp(prev.p,cur.p,t),Vector2.Lerp(prev.uv,cur.uv,t)));}if(b)output.Add(cur);prev=cur;pd=cd;}}
            // Exact intersection with the triangulated zero contour used for the asphalt itself.
            public Geometry ClipMarkings(Geometry source){var result=new Geometry();var one=new List<MarkVertex>(10);var two=new List<MarkVertex>(10);var p=new Vector2[4];var d=new float[4];
                for(int k=0;k<source.indices.Count;k+=3){int ia=source.indices[k],ib=source.indices[k+1],ic=source.indices[k+2];Vector2 a=source.v[ia],b=source.v[ib],c=source.v[ic];var lo=Vector2.Min(a,Vector2.Min(b,c));var hi=Vector2.Max(a,Vector2.Max(b,c));int x0=Mathf.Clamp(Mathf.FloorToInt(lo.x/step),0,cells-1),x1=Mathf.Clamp(Mathf.FloorToInt(hi.x/step),0,cells-1),y0=Mathf.Clamp(Mathf.FloorToInt(lo.y/step),0,cells-1),y1=Mathf.Clamp(Mathf.FloorToInt(hi.y/step),0,cells-1);
                    for(int y=y0;y<=y1;y++)for(int x=x0;x<=x1;x++){int i=y*(cells+1)+x;d[0]=values[i];d[1]=values[i+1];d[2]=values[i+cells+2];d[3]=values[i+cells+1];if(d[0]>0&&d[1]>0&&d[2]>0&&d[3]>0)continue;p[0]=new Vector2(x*step,y*step);p[1]=p[0]+Vector2.right*step;p[2]=p[1]+Vector2.up*step;p[3]=p[0]+Vector2.up*step;
                        for(int tri=0;tri<2;tri++){int j=tri==0?1:2,l=tri==0?2:3;if(d[0]>0&&d[j]>0&&d[l]>0)continue;Vector2 u=p[0],v=p[j],w=p[l];float du=d[0],dv=d[j],dw=d[l],den=Cross(v-u,w-u);
                            one.Clear();one.Add(new MarkVertex(a,source.uv[ia]));one.Add(new MarkVertex(b,source.uv[ib]));one.Add(new MarkVertex(c,source.uv[ic]));
                            Cut(one,two,q=>Cross(v-u,q-u));Cut(two,one,q=>Cross(w-v,q-v));Cut(one,two,q=>Cross(u-w,q-w));
                            Cut(two,one,q=>-(du+(dv-du)*Cross(q-u,w-u)/den+(dw-du)*Cross(v-u,q-u)/den));result.MarkPoly(one);
                        }
                    }
                }return result;
            }
            static void Clip(int a,int b,int c,Vector2[] p,float[] d,Geometry g,float scale,List<Edge> edges,List<Vector2> poly){poly.Clear();int prev=c;Vector2 enter=default,exit=default;bool hasEnter=false,hasExit=false;for(int k=0;k<3;k++){int cur=k==0?a:k==1?b:c;bool u=d[prev]<=0,w=d[cur]<=0;if(u!=w){var q=Vector2.Lerp(p[prev],p[cur],d[prev]/(d[prev]-d[cur]));poly.Add(q);if(w){enter=q;hasEnter=true;}else{exit=q;hasExit=true;}}if(w)poly.Add(p[cur]);prev=cur;}g.Poly(poly,scale);if(edges!=null&&hasEnter&&hasExit&&(enter-exit).sqrMagnitude>1e-9f)edges.Add(new Edge{a=exit,b=enter});}
        }
        struct Edge{public Vector2 a,b;}
        static Vector2Int Key(Vector2 p)=>new Vector2Int(Mathf.RoundToInt(p.x*10000),Mathf.RoundToInt(p.y*10000));
        static void Kerbs(Field f,List<Edge> edges,UrbanSurfaceLibrary lib,Geometry top,Geometry face,float viewYaw){Vector2 viewDirection=WorldPlane.Forward(viewYaw);var links=new Dictionary<Vector2Int,List<int>>();for(int i=0;i<edges.Count;i++){foreach(var p in new[]{edges[i].a,edges[i].b}){var k=Key(p);if(!links.TryGetValue(k,out var list)){list=new List<int>();links[k]=list;}list.Add(i);}}
            var used=new bool[edges.Count];float width=Mathf.Clamp(lib.kerbWidth,.05f,.4f),height=Mathf.Clamp(lib.kerbFaceWidth,0,.3f),repeat=Mathf.Max(.1f,lib.kerbRepeatLength);
            // Open strips first, then closed loops. Arc length UVs align top and face stone seams.
            for(int pass=0;pass<2;pass++)for(int i=0;i<edges.Count;i++){if(used[i])continue;var e=edges[i];bool aEnd=links[Key(e.a)].Count==1,bEnd=links[Key(e.b)].Count==1;if(pass==0&&!aEnd&&!bEnd)continue;var path=new List<Vector2>();var start=bEnd&&!aEnd?e.b:e.a;path.Add(start);int next=i;while(next>=0){used[next]=true;var q=edges[next];var last=path[path.Count-1];var end=Key(q.a)==Key(last)?q.b:q.a;path.Add(end);next=-1;foreach(int candidate in links[Key(end)])if(!used[candidate]){next=candidate;break;}}
                bool closed=Key(path[0])==Key(path[path.Count-1]);float total=0;for(int j=1;j<path.Count;j++)total+=Vector2.Distance(path[j-1],path[j]);float period=closed?total/Mathf.Max(1,Mathf.RoundToInt(total/repeat)):repeat;float s=0;for(int j=1;j<path.Count;j++){var a=path[j-1];var b=path[j];var na=f.Normal(a);var nb=f.Normal(b);if(na.sqrMagnitude<.1f)na=nb;if(nb.sqrMagnitude<.1f)nb=na;float u=s/period;s+=Vector2.Distance(a,b);float v=s/period;var oa=Clamp(a+na*width);var ob=Clamp(b+nb*width);top.Quad(a,b,ob,oa,new Vector2(u,0),new Vector2(v,0),new Vector2(v,1),new Vector2(u,1),Color.white);
                    // Fake kerb face is projected toward the viewer using the fixed camera yaw.
                    float ha=height*Mathf.Max(0,Vector2.Dot(na,viewDirection)),hb=height*Mathf.Max(0,Vector2.Dot(nb,viewDirection));if(ha+hb>.0001f)face.Quad(Clamp(a-na*ha),Clamp(b-nb*hb),b,a,new Vector2(u,0),new Vector2(v,0),new Vector2(v,1),new Vector2(u,1),Color.white);}}
        }
        struct Junction{public int a,b;public float sa,sb;public Vector2 point;}
        static List<Junction> Junctions(List<Route> r){var list=new List<Junction>();for(int a=0;a<r.Count;a++)for(int b=a+1;b<r.Count;b++){var x=r[a];var y=r[b];for(int i=1;i<x.points.Count;i++)for(int j=1;j<y.points.Count;j++){var u=x.points[i]-x.points[i-1];var v=y.points[j]-y.points[j-1];float den=Cross(u,v);if(Mathf.Abs(den)<.00001f||Mathf.Abs(Cross(u.normalized,v.normalized))<.4f)continue;var delta=y.points[j-1]-x.points[i-1];float t=Cross(delta,v)/den,q=Cross(delta,u)/den;if(t<-.0001f||t>1.0001f||q<-.0001f||q>1.0001f)continue;Add(list,new Junction{a=a,b=b,sa=Mathf.Lerp(x.arc[i-1],x.arc[i],t),sb=Mathf.Lerp(y.arc[j-1],y.arc[j],q),point=x.points[i-1]+u*Mathf.Clamp01(t)});}Near(list,x,y,a,b,false);Near(list,y,x,a,b,true);}return list;}
        static void Add(List<Junction> list,Junction j){foreach(var p in list)if(p.a==j.a&&p.b==j.b&&(p.point-j.point).sqrMagnitude<9)return;list.Add(j);}
        static void Near(List<Junction> list,Route x,Route y,int a,int b,bool swap){foreach(float s in new[]{0f,x.Length}){var p=x.Point(s);if(p.x<.01f||p.y<.01f||p.x>N-.01f||p.y>N-.01f)continue;if(y.Nearest(p,out float t)>y.Half||Mathf.Abs(Cross(x.Direction(s),y.Direction(t)))<.4f)continue;Add(list,new Junction{a=a,b=b,sa=swap?t:s,sb=swap?s:t,point=p});}}
        struct Interval{public int route;public float a,b;}
        static bool Other(List<Route> routes,int index,Vector2 p,float margin){for(int i=0;i<routes.Count;i++)if(i!=index&&routes[i].Distance(p)<margin)return true;return false;}
        static bool Inside(Vector2 p)=>p.x>=0&&p.y>=0&&p.x<=N&&p.y<=N;
        static void Strip(Geometry g,Route r,float a,float b,float width,bool useTexture){if(b-a<.001f)return;int count=Mathf.Max(1,Mathf.CeilToInt((b-a)/.16f));for(int j=0;j<count;j++){float s=Mathf.Lerp(a,b,j/(float)count),t=Mathf.Lerp(a,b,(j+1)/(float)count);var p=r.Point(s);var q=r.Point(t);var d=r.Direction(s);var e=r.Direction(t);var n=new Vector2(d.y,-d.x)*width*.5f;var m=new Vector2(e.y,-e.x)*width*.5f;g.Quad(Clamp(p-n),Clamp(p+n),Clamp(q+m),Clamp(q-m),new Vector2(0,j/(float)count),new Vector2(1,j/(float)count),new Vector2(1,(j+1)/(float)count),new Vector2(0,(j+1)/(float)count),Color.white);}}
        static float EdgeWidth(UrbanRoadGeometry geo,Vector2 p,Vector2 direction,float max){float s=0;while(s<max&&Inside(p+direction*s)&&geo.Distance(p+direction*s)<0)s+=.035f;if(s>=max)return -1;return Mathf.Max(0,s-.035f);}
        static int DashRow(Geometry g,Vector2 p,Vector2 across,Vector2 outward,float from,float to,float len,float gap,float line,bool connected){float available=to-from;if(available<.09f)return 0;int n=Mathf.Max(1,Mathf.RoundToInt((available+gap)/(len+gap)));float actual=(available-(n-1)*gap)/n;if(actual<=.04f){n=1;actual=available;}for(int i=0;i<n;i++){float a=from+i*(actual+gap);g.Rect(p+across*(a+actual*.5f),outward,actual,line,Color.white);}return n;}
        static void Marks(UrbanRoadGeometry geo,UrbanSurfaceLibrary lib,Geometry centre,Geometry dash,Geometry solid,Geometry triangle,ref MarkingStats stats){var routes=geo.routes;var js=Junctions(routes);stats.junctions=js.Count;var blocks=new List<Interval>();float line=Mathf.Clamp(lib.lineWidth,.05f,.3f);float rowGap=Mathf.Clamp(lib.giveWayRowGap,.15f,.7f);float gap=Mathf.Clamp(lib.junctionMarkingGap,.05f,.5f);float len=Mathf.Clamp(lib.giveWayDashLength,.25f,1);float spacing=Mathf.Clamp(lib.giveWayDashGap,.1f,.7f);
            foreach(var j in js){var a=routes[j.a];var b=routes[j.b];bool aMajor;bool aEnds=a.EndsAt(j.sa),bEnds=b.EndsAt(j.sb);if(aEnds!=bEnds)aMajor=bEnds;else if(a.road.radius!=b.road.radius)aMajor=a.road.radius>b.road.radius;else if(lib.verticalWinsTies&&a.Vertical!=b.Vertical)aMajor=a.Vertical;else continue;int idx=aMajor?j.b:j.a;var main=aMajor?a:b;var minor=routes[idx];float at=aMajor?j.sb:j.sa;if(!lib.showGiveWay)continue;
                for(int sign=-1;sign<=1;sign+=2){float available=sign<0?at:minor.Length-at;if(available<1.2f)continue;float dist=0;while(dist<available&&main.Distance(minor.Point(at+sign*dist))<.12f)dist+=.05f;dist+=.18f;float mouth=0,w1=-1,w2=-1,w3=-1;Vector2 p=default,q=default,outward=default,left=default;for(;dist+rowGap+.2f<available;dist+=.08f){mouth=at+sign*dist;p=minor.Point(mouth);q=minor.Point(mouth+sign*rowGap);outward=minor.Direction(mouth)*sign;left=new Vector2(outward.y,-outward.x);float max=minor.Half+geo.rounding+1;w1=EdgeWidth(geo,p,left,max);w2=EdgeWidth(geo,q,left,max);w3=EdgeWidth(geo,p,-left,max);if(w1>minor.Half*.7f&&w2>minor.Half*.7f&&w3>minor.Half*.7f)break;}
                    if(dist+rowGap+.2f>=available||w1<0||w2<0||w3<0)continue;float end=at+sign*Mathf.Min(available-.12f,dist+rowGap+Mathf.Max(.5f,lib.solidApproachLength));if(Mathf.Abs(end-mouth)<.25f)continue;
                    // Approaching lane is left of the incoming direction. Start both rows at the solid line (backwards F).
                    stats.giveWayDashes+=DashRow(dash,p,left,outward,0,Mathf.Max(0,w1-.025f),len,spacing,line,true);stats.giveWayDashes+=DashRow(dash,q,left,outward,0,Mathf.Max(0,w2-.025f),len,spacing,line,true);stats.singleDashes+=DashRow(dash,p,-left,outward,gap,Mathf.Max(gap,w3-.025f),len,spacing,line,false);Strip(solid,minor,Mathf.Min(mouth,end),Mathf.Max(mouth,end),line,false);stats.solidApproaches++;stats.approaches++;blocks.Add(new Interval{route=idx,a=Mathf.Min(at,end)-.1f,b=Mathf.Max(at,end)+.1f});
                    float tl=Mathf.Clamp(lib.triangleLength,.5f,2),tw=Mathf.Clamp(lib.triangleWidth,.4f,1.4f);float ts=mouth+sign*(rowGap+.5f+tl*.5f);if(ts-tl*.5f<0||ts+tl*.5f>minor.Length)continue;var dir=minor.Direction(ts)*sign;var side=new Vector2(dir.y,-dir.x);var tc=minor.Point(ts)+side*minor.Half*.5f;var forward=-dir;bool fit=true;foreach(var v in new[]{tc+forward*tl*.5f+side*tw*.5f,tc+forward*tl*.5f-side*tw*.5f,tc-forward*tl*.5f+side*tw*.5f,tc-forward*tl*.5f-side*tw*.5f})if(!Inside(v)||geo.Distance(v)>-.02f)fit=false;if(!fit)continue;
                    if(lib.giveWayTriangle!=null)triangle.Rect(tc,forward,tw,tl,Color.white);else{var apex=tc+forward*tl*.5f;var bas=tc-forward*tl*.5f;triangle.Stroke(bas-side*tw*.5f,bas+side*tw*.5f,line);triangle.Stroke(bas-side*tw*.5f,apex,line);triangle.Stroke(bas+side*tw*.5f,apex,line);}stats.triangles++;
                }}
            if(!lib.showCentreLines)return;float dl=Mathf.Clamp(lib.centreDashLength,.4f,3),dg=Mathf.Clamp(lib.centreDashGap,.4f,4);for(int i=0;i<routes.Count;i++){var r=routes[i];if(r.road.radius<2&&!lib.centreLinesOnMinorRoads)continue;for(float s=.2f;s+dl<=r.Length-.2f;s+=dl+dg){bool clear=true;foreach(var block in blocks)if(block.route==i&&s+dl>=block.a&&s<=block.b){clear=false;break;}if(!clear)continue;for(float t=s;t<=s+dl+.01f;t+=.15f){var p=r.Point(Mathf.Min(t,s+dl));if(Other(routes,i,p,.55f)){clear=false;break;}}if(!clear||Other(routes,i,r.Point(s+dl),.55f))continue;Strip(centre,r,s,s+dl,line,true);stats.centreDashes++;}}
        }
        static void Render(string name,Geometry g,Transform parent,int order,Material baseMaterial,Texture2D tex,Color tint,List<Object> owned){if(g.Count==0)return;var mesh=g.Make(name+" Mesh",tint);owned.Add(mesh);var mat=new Material(baseMaterial){name=name+" Material"};owned.Add(mat);if(mat.HasProperty("_MainTex"))mat.SetTexture("_MainTex",tex!=null?tex:Texture2D.whiteTexture);if(mat.HasProperty("_BaseMap"))mat.SetTexture("_BaseMap",tex!=null?tex:Texture2D.whiteTexture);if(mat.HasProperty("_Color"))mat.SetColor("_Color",Color.white);if(mat.HasProperty("_BaseColor"))mat.SetColor("_BaseColor",Color.white);if(mat.HasProperty("_RendererColor"))mat.SetColor("_RendererColor",Color.white);var go=new GameObject(name);go.transform.SetParent(parent,false);go.transform.localPosition=new Vector3(0,0,WorldPlane.GroundOverlayLocalZ(order));go.AddComponent<MeshFilter>().sharedMesh=mesh;var renderer=go.AddComponent<MeshRenderer>();renderer.sharedMaterial=mat;renderer.sortingOrder=order;renderer.shadowCastingMode=ShadowCastingMode.Off;renderer.receiveShadows=false;}
        // Partition pavement triangles touched by authored full-cell overrides. The original
        // contour, asphalt and kerb meshes remain exactly where they were.
        static Dictionary<UrbanSurfaceDefinition,Geometry> SplitPavement(UrbanChunk c,Geometry pavement,float defaultRepeat){
            var groups=new Dictionary<UrbanSurfaceDefinition,Geometry>();
            bool any=false;for(int i=0;i<c.surfaceOverrides.Length;i++)if(UrbanSurfaceConnections.IsPaintedPavement(c,i)){any=true;break;}
            if(!any)return groups;
            var keep=new List<int>(pavement.indices.Count);
            int originalCount=pavement.indices.Count;
            var one=new List<Vector2>(8);var two=new List<Vector2>(8);
            void Cut(List<Vector2> input,List<Vector2> output,int axis,float edge,bool above){
                output.Clear();if(input.Count==0)return;
                var prev=input[input.Count-1];float pd=(above?1:-1)*(prev[axis]-edge);
                foreach(var cur in input){
                    float cd=(above?1:-1)*(cur[axis]-edge);
                    if((pd>=0)!=(cd>=0))output.Add(Vector2.Lerp(prev,cur,pd/(pd-cd)));
                    if(cd>=0)output.Add(cur);
                    prev=cur;pd=cd;
                }
            }
            for(int i=0;i<originalCount;i+=3){
                int ia=pavement.indices[i],ib=pavement.indices[i+1],ic=pavement.indices[i+2];
                Vector2 a=pavement.v[ia],b=pavement.v[ib],d=pavement.v[ic];
                var lo=Vector2.Min(a,Vector2.Min(b,d));var hi=Vector2.Max(a,Vector2.Max(b,d));
                int x0=Mathf.Clamp(Mathf.FloorToInt(lo.x),0,N-1),x1=Mathf.Clamp(Mathf.CeilToInt(hi.x)-1,x0,N-1);
                int y0=Mathf.Clamp(Mathf.FloorToInt(lo.y),0,N-1),y1=Mathf.Clamp(Mathf.CeilToInt(hi.y)-1,y0,N-1);
                bool hit=false;
                for(int y=y0;y<=y1&&!hit;y++)for(int x=x0;x<=x1;x++)
                    if(UrbanSurfaceConnections.IsPaintedPavement(c,y*N+x)){hit=true;break;}
                if(!hit){keep.Add(ia);keep.Add(ib);keep.Add(ic);continue;}
                for(int y=y0;y<=y1;y++)for(int x=x0;x<=x1;x++){
                    one.Clear();one.Add(a);one.Add(d);one.Add(b); // Poly expects counter-clockwise input.
                    Cut(one,two,0,x,true);Cut(two,one,0,x+1,false);
                    Cut(one,two,1,y,true);Cut(two,one,1,y+1,false);
                    if(one.Count<3)continue;
                    float area=0;for(int k=0;k<one.Count;k++)area+=Cross(one[k]-one[0],one[(k+1)%one.Count]-one[0]);
                    if(Mathf.Abs(area)<1e-9f)continue;
                    var style=UrbanSurfaceConnections.IsPaintedPavement(c,y*N+x)?c.surfaceOverrides[y*N+x]:null;
                    if(style==null)pavement.Poly(one,defaultRepeat);
                    else{
                        if(!groups.TryGetValue(style,out var mesh)){mesh=new Geometry();groups.Add(style,mesh);}
                        mesh.Poly(one,Repeat(style));
                    }
                }
            }
            for(int i=originalCount;i<pavement.indices.Count;i++)keep.Add(pavement.indices[i]);
            pavement.indices.Clear();pavement.indices.AddRange(keep);
            return groups;
        }
        static Color Tint(UrbanSurfaceDefinition s,Color fallback)=>s==null?fallback:s.texture==null?s.placeholder:s.tint;
        static Texture2D Tex(UrbanSurfaceDefinition s)=>s==null?null:s.texture;
        public static MarkingStats Build(UrbanChunk c,UrbanSurfaceLibrary lib,Transform parent,Material material,List<Object> owned,float viewYaw=AftermathCamera.DefaultYaw){if(lib==null){lib=ScriptableObject.CreateInstance<UrbanSurfaceLibrary>();owned.Add(lib);}if(lib.roadMaterial!=null)material=lib.roadMaterial;
            // All generated road, pavement and decal meshes need the weather
            // receiver, including worlds with a saved legacy road material.
            var shader=Shader.Find("Aftermath/Urban Surface Unlit");
            if(shader!=null&&shader.isSupported&&(!material||material.shader!=shader)){
                material=new Material(shader){name="Weather-aware road material"};owned.Add(material);
            }
            var geo=UrbanRoadGeometry.For(c);Field field;using(UrbanGenerationProfile.Measure("Road distance field sampling"))field=new Field(geo,lib.roadMeshSpacing);var a=new Geometry();var p=new Geometry();var k=new Geometry();var f=new Geometry();var edges=new List<Edge>();using(UrbanGenerationProfile.Measure("Pavement and asphalt triangulation")){field.Mesh(p,geo.pavementWidth,Repeat(lib.pavement),null);field.Mesh(a,0,Repeat(lib.asphalt),edges);}using(UrbanGenerationProfile.Measure("Directional kerb geometry"))Kerbs(field,edges,lib,k,f,viewYaw);
            using(UrbanGenerationProfile.Measure("Upload road surface meshes")){
            var masks=SplitPavement(c,p,Repeat(lib.pavement));
            Render("01 Smooth pavement",p,parent,-5,material,Tex(lib.pavement),Tint(lib.pavement,new Color(.56f,.55f,.51f)),owned);
            foreach(var pair in masks)Render("01 Pavement override "+pair.Key.name,pair.Value,parent,-5,material,Tex(pair.Key),Tint(pair.Key,Color.white),owned);
            Render("02 Smooth asphalt",a,parent,-4,material,Tex(lib.asphalt),Tint(lib.asphalt,new Color(.22f,.25f,.26f)),owned);
            }var stats=new MarkingStats();using(UrbanGenerationProfile.Measure("Road and pavement decals"))stats.decals=UrbanRoadDecals.Build(c,geo,lib,parent,material,owned);
            using(UrbanGenerationProfile.Measure("Upload kerb meshes")){Render("03 Kerb tops",k,parent,-1,material,lib.kerbTop!=null?lib.kerbTop:Tex(lib.kerb),lib.kerbTop!=null?Color.white:Tint(lib.kerb,new Color(.70f,.69f,.63f)),owned);Render("04 Directional kerb faces",f,parent,0,material,lib.kerbFace,lib.kerbFace!=null?Color.white:new Color(.24f,.22f,.19f),owned);
            }var centre=new Geometry();var dash=new Geometry();var solid=new Geometry();var triangle=new Geometry();using(UrbanGenerationProfile.Measure("Plan junction and centre markings"))Marks(geo,lib,centre,dash,solid,triangle,ref stats);using(UrbanGenerationProfile.Measure("Clip and upload road markings")){Render("05 Centre lines",field.ClipMarkings(centre),parent,-2,material,lib.centreDash,lib.markingTint,owned);Render("06 Give way and exit lines",field.ClipMarkings(dash),parent,-2,material,lib.giveWayDash,lib.markingTint,owned);Render("07 Solid approaches",field.ClipMarkings(solid),parent,-2,material,null,lib.markingTint,owned);Render("08 Give way triangles",field.ClipMarkings(triangle),parent,-2,material,lib.giveWayTriangle,lib.markingTint,owned);}return stats;
        }
        internal static void RenderDecal(string name,Geometry g,Transform parent,Material material,Texture2D tex,List<Object> owned){Render(name,g,parent,-3,material,tex,Color.white,owned);}
        public static MarkingStats InspectMarkings(UrbanChunk c,UrbanSurfaceLibrary lib){var stats=new MarkingStats();Marks(UrbanRoadGeometry.For(c),lib,new Geometry(),new Geometry(),new Geometry(),new Geometry(),ref stats);return stats;}
    }
}
