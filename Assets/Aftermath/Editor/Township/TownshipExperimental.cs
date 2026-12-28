using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using static Aftermath.Prototype.TownshipPlan;

namespace Aftermath.Prototype.Editor
{
    internal sealed partial class TownshipPanel
    {
        [NonSerialized] bool experimentOpen;
        float streetDepth=25,streetZoom=1;
        Vector2 streetFocus=Vector2.one*.5f;
        bool streetPlots=true,streetLines=true;
        TownshipPlan streetSource;
        List<Vector2[]> streetRuns;
        float lastDepth;

        internal static class Streetbound
        {
            static Vector2 Left(Vector2 d)=>new Vector2(-d.y,d.x);
            struct Front {public int index;public float start,end,setback;}
            sealed class Axis
            {
                public readonly Vector2[] path,normals;
                public readonly float[] arc;
                public readonly List<Front>[] sides={new List<Front>(),new List<Front>()};
                public Axis(Vector2[] points){
                    path=points;arc=new float[path.Length];normals=new Vector2[path.Length];
                    for(int i=1;i<path.Length;i++){
                        var d=path[i]-path[i-1];
                        arc[i]=arc[i-1]+d.magnitude;
                        var n=Left(d.normalized);
                        if(i==1)normals[0]=n;
                        else{
                            var prior=normals[i-1];
                            // The bisector meets both parallel segments at the same offset.
                            normals[i-1]=(prior+n)/Mathf.Max(.8f,1+Vector2.Dot(prior,n));
                        }
                        normals[i]=n;
                    }
                }
                public void Project(Plot p,int index){
                    var away=Left(p.along);
                    var face=p.centre-away*(p.depth*.5f);
                    float best=float.PositiveInfinity,station=0,offset=0;
                    for(int i=1;i<path.Length;i++){
                        var dir=(path[i]-path[i-1]).normalized;
                        if(Mathf.Abs(Vector2.Dot(dir,p.along))<.8f)continue;
                        float u=Mathf.Clamp(Vector2.Dot(face-path[i-1],dir),0,arc[i]-arc[i-1]);
                        var delta=face-(path[i-1]+dir*u);
                        if(delta.sqrMagnitude>=best||Vector2.Dot(delta,away)<=0)continue;
                        best=delta.sqrMagnitude;station=arc[i-1]+u;offset=Vector2.Dot(delta,Left(dir));
                    }
                    if(float.IsInfinity(best))return;
                    sides[offset>0?1:0].Add(new Front{index=index,start=station-p.frontage*.5f,
                        end=station+p.frontage*.5f,setback=offset});
                }
            }

            public static List<Vector2[]> Trace(TownshipPlan input,float depth){
                var result=new List<Vector2[]>();
                var axes=Array.ConvertAll(input.routes,r=>new Axis(r.points));
                var roads=TownshipPlanner.BoundaryRoads(input.routes,input.rules);
                var bins=new Dictionary<Vector2Int,List<int>>();
                Vector2Int Bin(Vector2 p)=>Vector2Int.FloorToInt(p/32);
                for(int i=0;i<input.plots.Length;i++){
                    var p=input.plots[i];
                    if(p.use==Use.Housing&&(uint)p.route<axes.Length)axes[p.route].Project(p,i);
                    var radius=Vector2.one*((p.frontage+p.depth)*.5f+1);
                    var lo=Bin(p.centre-radius);var hi=Bin(p.centre+radius);
                    for(int y=lo.y;y<=hi.y;y++)for(int x=lo.x;x<=hi.x;x++){
                        var k=new Vector2Int(x,y);
                        if(!bins.TryGetValue(k,out var list))bins[k]=list=new List<int>();
                        list.Add(i);
                    }
                }
                foreach(var axis in axes)foreach(var side in axis.sides){
                    side.Sort((a,b)=>a.start.CompareTo(b.start));
                    for(int first=0;first<side.Count;){
                        int next=first+1;float end=side[first].end;
                        var owners=new HashSet<int>{side[first].index};
                        var offsets=new List<float>{side[first].setback};
                        while(next<side.Count&&side[next].start<=end+1f){
                            offsets.Add(side[next].setback);owners.Add(side[next].index);
                            end=Mathf.Max(end,side[next++].end);
                        }
                        offsets.Sort();
                        float offset=offsets[offsets.Count/2];
                        offset+=Mathf.Sign(offset)*depth;
                        float start=side[first].start;first=next;
                        var line=new List<Vector2>();
                        void Break(){
                            if(line.Count>1)result.Add(line.ToArray());
                            line.Clear();
                        }
                        for(int i=1;i<axis.path.Length;i++){
                            float a=axis.arc[i-1],b=axis.arc[i];
                            if(b<=start||a>=end||b<=a)continue;
                            var u=axis.path[i-1]+axis.normals[i-1]*offset;
                            var v=axis.path[i]+axis.normals[i]*offset;
                            if(Vector2.Dot(v-u,axis.path[i]-axis.path[i-1])<=0){Break();continue;}
                            var from=Vector2.Lerp(u,v,(start-a)/(b-a));
                            var to=Vector2.Lerp(u,v,(end-a)/(b-a));
                            var masks=new List<Vector2[]>(roads.Obstacles(new[]{from,to}));
                            bool Blocked(Vector2 point){
                                if(point.x<0||point.y<0||point.x>input.rules.Size||point.y>input.rules.Size)return true;
                                if(input.river!=null&&input.river.Active&&input.river.Clearance(point)<.5f)return true;
                                foreach(var poly in masks)if(TownshipPayload.InPolygon(poly,point))return true;
                                if(bins.TryGetValue(Bin(point),out var near))foreach(int id in near){
                                    if(owners.Contains(id))continue;
                                    var p=input.plots[id];var d=point-p.centre;
                                    if(Mathf.Abs(Vector2.Dot(d,p.along))<p.frontage*.5f+.25f&&
                                        Mathf.Abs(Vector2.Dot(d,Left(p.along)))<p.depth*.5f+.25f)return true;
                                }
                                return false;
                            }
                            int steps=Mathf.Max(1,Mathf.CeilToInt(Vector2.Distance(from,to)*2));
                            for(int j=0;j<=steps;j++){
                                var point=Vector2.Lerp(from,to,(float)j/steps);
                                if(Blocked(point)){Break();continue;}
                                if(line.Count==0||line[line.Count-1]!=point)line.Add(point);
                            }
                        }
                        Break();
                    }
                }
                return result;
            }
        }

        void DrawExperiment(){
            if(!plan||plan.rules==null||plan.routes==null||plan.plots==null||plan.plots.Length==0){
                EditorGUILayout.HelpBox("Open a Township mockup with building plots to preview Streetbound.",MessageType.Info);
                return;
            }
            using(new EditorGUILayout.VerticalScope(GUILayout.Width(235))){
                GUILayout.Label("Streetbound · Experimental",EditorStyles.boldLabel);
                streetDepth=EditorGUILayout.Slider(streetDepth,10,45);
                GUILayout.Label($"Rear depth from frontage  {streetDepth:F1} m");
                streetPlots=GUILayout.Toggle(streetPlots,"Plots");
                streetLines=GUILayout.Toggle(streetLines,"Rear boundaries");
                if(GUILayout.Button("Fit map")){streetZoom=1;streetFocus=Vector2.one*.5f;}
                GUILayout.Label("Wheel to zoom · Drag to pan",EditorStyles.miniLabel);
                if(streetRuns!=null&&streetSource==plan)GUILayout.Label($"{streetRuns.Count} proposed runs",EditorStyles.miniLabel);
            }
            var area=GUILayoutUtility.GetRect(1,10000,1,10000,GUILayout.ExpandWidth(true),GUILayout.ExpandHeight(true));
            float size=Mathf.Min(area.width,area.height);
            if(size<2)return;
            var box=new Rect(area.center-Vector2.one*size*.5f,Vector2.one*size);
            var e=Event.current;
            if(box.Contains(e.mousePosition)){
                if(e.type==EventType.ScrollWheel){
                    float old=streetZoom;
                    streetZoom=Mathf.Clamp(old*Mathf.Pow(1.15f,-e.delta.y),1,32);
                    var mouse=(e.mousePosition-box.center)/size;
                    streetFocus+=new Vector2(mouse.x,-mouse.y)*(1/old-1/streetZoom);e.Use();
                }else if(e.type==EventType.MouseDrag&&e.button==0){
                    streetFocus+=new Vector2(-e.delta.x,e.delta.y)/(size*streetZoom);e.Use();
                }
                if(e.type==EventType.Used&&EditorWindow.focusedWindow)EditorWindow.focusedWindow.Repaint();
            }
            if(e.type!=EventType.Repaint)return;
            if(streetSource!=plan||streetRuns==null||lastDepth!=streetDepth){
                streetRuns=Streetbound.Trace(plan,streetDepth);streetSource=plan;lastDepth=streetDepth;
            }
            float half=.5f/streetZoom;
            streetFocus=new Vector2(Mathf.Clamp(streetFocus.x,half,1-half),Mathf.Clamp(streetFocus.y,half,1-half));
            float scale=size*streetZoom/plan.rules.Size;
            Vector3 XY(Vector2 p){
                var d=p-streetFocus*plan.rules.Size;
                return new Vector3(size*.5f+d.x*scale,size*.5f-d.y*scale,0);
            }
            EditorGUI.DrawRect(box,new Color(.14f,.21f,.17f));
            var oldColor=Handles.color;
            GUI.BeginGroup(box);Handles.BeginGUI();
            try{
                if(plan.river!=null&&plan.river.Active){
                    Handles.color=new Color(.21f,.47f,.65f);
                    Vector3 Bank(int i,int side)=>XY(new Vector2(plan.river.banks[i][side],i*TownshipRiver.Step));
                    for(int i=1;i<plan.river.banks.Length;i++)
                        Handles.DrawAAConvexPolygon(Bank(i-1,0),Bank(i-1,1),Bank(i,1),Bank(i,0));
                }
                if(streetPlots)foreach(var p in plan.plots){
                    var a=p.along*p.frontage*.5f;var b=new Vector2(-p.along.y,p.along.x)*p.depth*.5f;
                    Handles.DrawSolidRectangleWithOutline(new[]{XY(p.centre-a-b),XY(p.centre+a-b),XY(p.centre+a+b),XY(p.centre-a+b)},
                        Palette[(int)p.use],new Color(.15f,.27f,.2f));
                }
                foreach(var route in plan.routes){
                    Handles.color=Color.Lerp(Palette[(int)route.use],Color.gray,.55f);
                    Handles.DrawAAPolyLine(Mathf.Max(2,scale*Asphalt(plan.rules,route.use)),Array.ConvertAll(route.points,XY));
                }
                if(streetLines){
                    Handles.color=Color.yellow;
                    foreach(var run in streetRuns)Handles.DrawAAPolyLine(3.5f,Array.ConvertAll(run,XY));
                }
            }finally{Handles.color=oldColor;Handles.EndGUI();GUI.EndGroup();}
        }
    }
}

