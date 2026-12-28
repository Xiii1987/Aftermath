using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using Aftermath.Buildings;
using Aftermath.BuildingWorkshop.Editor;
using static Aftermath.Prototype.TownshipPlan;
using static Aftermath.Prototype.Editor.TownshipBake;

namespace Aftermath.Prototype.Editor
{
    internal sealed partial class TownshipPlanner
    {
        internal sealed class Study
        {
            internal int size,overlaps,unused,bridges,locals,paired,accessIssues,shifted;
            internal double ms;
            internal float area;
            internal TownshipRiver water;
            internal Route[] routes;
            internal Plot[] lots;
            internal readonly List<(Vector2 gate,Vector2 door)> access=new List<(Vector2,Vector2)>();
            internal readonly Dictionary<string,int> rejected=new Dictionary<string,int>();
            internal void Reject(string reason){rejected.TryGetValue(reason,out int n);rejected[reason]=n+1;}
        }

        // The public Rules API starts at 500 m. A half-size copy of its river
        // preserves metre widths and leaves serialized chunk dimensions alone.
        TownshipPlanner(Rules rules,int metres):this(rules)
        {
            if(metres==Size)return;
            if(metres!=250||Size!=500)throw new ArgumentException("Unsupported study size.");
            Size=250;Across=2;Total=4;Width=Across*Cells;Columns=Size/Bin;
            scale*=.5f;core*=.5f;
            if(!river.Active)return;
            var banks=new Vector2[Size/TownshipRiver.Step+1];
            for(int i=0;i<banks.Length;i++){
                var b=river.banks[i*2];
                banks[i]=b-Vector2.one*((b.x+b.y)*.25f);
            }
            river=new TownshipRiver{banks=banks};
        }

        static bool Hits(Plot a,Plot b)=>!Separated(a,b,a.along)&&!Separated(a,b,Normal(a.along))&&
            !Separated(a,b,b.along)&&!Separated(a,b,Normal(b.along));

        void StudyPack(int id,WorkshopGroups groups,bool oneSide=false){
            var street=new Street(roads[id].points);
            var style=groups?groups.Choose(unchecked(r.seed*486187739+id*7919),
                g=>library.Exists(d=>d.zone==Use.Housing&&g.Includes(d.asset)&&d.w*d.min+2*d.gap<=street.Length-4)):null;
            int side=oneSide&&((r.seed^id)&1)!=0?-1:1;
            Pack(id,side,street,style);
            if(!oneSide)Pack(id,-side,street,style);
        }

        // Candidates own their collision masks, quota counters and garden bins.
        // Only immutable route and row data are shared with the previous layout.
        TownshipPlanner Trial(List<Vector2> path,Study report){
            // A new junction must not cross an intervening road, or run
            // alongside another carriageway inside its pavement reserve.
            for(int j=2;j<path.Count-2;j++){
                var near=Nearest(path[j],16);
                if(Vector2.Distance(near,path[j])<13){report.Reject("Road spacing");return null;}
            }
            var q=new TownshipPlanner(r,Size){manifest=manifest,state=state};
            q.library.AddRange(library);q.districts.AddRange(districts);
            foreach(var road in roads){
                q.roads.Add(road);
                foreach(var p in road.points){
                    int k=(int)p.y/Bin*Columns+(int)p.x/Bin;
                    (q.nearby[k]??=new List<Vector2>()).Add(p);
                }
            }
            if(!q.Add(path,Use.Local)){report.Reject("River or bridge");return null;}
            var corridor=BoundaryRoads(new[]{q.roads[roads.Count]},r);
            foreach(var row in placed)foreach(var member in PartyMembers(row,0)){
                var loop=member.Full;
                foreach(var strip in corridor.Obstacles(loop))
                    if(PartyOverlap(loop,strip)){report.Reject("Existing garden");return null;}
            }
            q.ReserveRoads();
            foreach(var row in placed){
                var box=Parcel(row,0);
                if(!q.Stamp(box,false)||!q.AcceptPartyPlots(row)){report.Reject("Road clearance");return null;}
                q.Stamp(box,true);q.Overlap(box,true);q.placed.Add(row);
            }
            foreach(var pair in counts)q.counts.Add(pair.Key,pair.Value);
            q.exclusive.UnionWith(exclusive);q.plots.AddRange(plots);
            return q;
        }

        // A rear midpoint must face a real opposing frontage, within its span.
        static float RearGap(Plot p,List<Plot> existing,int limit){
            float best=12;
            var away=Normal(p.along);var rear=p.centre+away*(p.depth*.5f);
            for(int i=0;i<limit;i++){
                var b=existing[i];
                if(Vector2.Dot(p.along,b.along)>-.96f)continue;
                var delta=b.centre+Normal(b.along)*(b.depth*.5f)-rear;
                if(Mathf.Abs(Vector2.Dot(delta,b.along))>b.frontage*.5f)continue;
                float gap=Vector2.Dot(delta,away);
                if(gap>=-.001f)best=Mathf.Min(best,Mathf.Max(0,gap));
            }
            return best;
        }
        TownshipPlanner Joint(Study report,WorkshopGroups groups,int shift){
            var current=this;
            var starts=new List<Vector2>();
            int budget=Mathf.Min(180,r.streets*10);
            for(int attempt=0;attempt<budget&&starts.Count<r.streets;attempt++){
                var parent=current.roads[(int)Range(0,current.roads.Count)].points;
                if(parent.Length<6)continue;
                int k=(int)Range(2,parent.Length-2);
                int sign=Range(0,1)<.5f?-1:1;
                float bend=Range(-1,1)*r.bend;
                int length=(int)(r.length*Range(.65f,1.35f));
                bool close=Range(0,1)<r.closes;
                if(close)length=Mathf.Min(length,120);
                var arc=new Street(parent);
                float station=0;
                for(int i=1;i<=k;i++)station+=Vector2.Distance(parent[i-1],parent[i]);
                float best=float.NegativeInfinity;
                TownshipPlanner winner=null;int winningShift=0;
                uint trialSeed=state;
                var tried=new HashSet<int>();
                foreach(int move in new[]{0,-shift,shift,-shift/2,shift/2}){
                    float t=station+move;
                    if(t<12||t>arc.Length-12)continue;
                    // Use real parent vertices for the same junction representation as Grow.
                    var start=arc.At(t);int index=k;
                    for(int j=1;j<parent.Length-1;j++)
                        if((parent[j]-start).sqrMagnitude<(parent[index]-start).sqrMagnitude)index=j;
                    if(!tried.Add(index))continue;
                    start=parent[index];
                    if(Vector2.Distance(start,parent[k])>shift+.001f||
                        starts.Exists(s=>Vector2.Distance(s,start)<r.spacing*.78f)){report.Reject("Junction spacing");continue;}
                    var dir=Normal((parent[index+1]-parent[index-1]).normalized)*sign;
                    var path=new List<Vector2>{start};var point=start;
                    for(int s=8;s<=length;s+=8){
                        if(s>24)dir=Turn(dir,bend*.034f);
                        point+=dir*8;if(!Inside(point))break;
                        var end=current.Nearest(point,r.spacing);
                        float gap=Vector2.Distance(point,end);
                        if(s>32&&gap<r.spacing*.8f&&Vector2.Distance(end,start)>r.spacing*.55f){
                            if(!close&&s>=56&&gap>.01f&&Vector2.Dot(end-point,dir)>gap*.68f){
                                path.Add(point);int n=Mathf.CeilToInt(gap/8);
                                for(int j=1;j<=n;j++)path.Add(Vector2.Lerp(point,end,(float)j/n));
                            }
                            break;
                        }
                        path.Add(point);
                    }
                    if(path.Count<8){report.Reject("Short street");continue;}
                    var q=current.Trial(path,report);if(q==null)continue;
                    q.state=trialSeed;
                    int id=current.roads.Count,first=current.plots.Count;
                    q.StudyPack(id,groups);
                    bool left=false,right=false;float score=0;
                    for(int i=first;i<q.plots.Count;i++){
                        var p=q.plots[i];
                        if(p.use!=Use.Housing)continue;
                        if(Vector2.Dot(p.along,path[1]-start)>0)left=true;else right=true;
                        score+=p.frontage*(p.depth+12-RearGap(p,current.plots,first));
                    }
                    if(!left||!right){report.Reject("Missing housing on one side");continue;}
                    if(!q.CheckAccess(0,null)){report.Reject("Access");continue;}
                    if(score>best){winner=q;best=score;winningShift=move;}
                }
                if(winner==null)continue;
                starts.Add(winner.roads[current.roads.Count].points[0]);
                if(winningShift!=0)report.shifted++;
                current=winner;
            }
            return current;
        }

        bool CheckAccess(int first,Study report){
            bool ok=true;
            for(int i=first;i<placed.Count;i++){
                var row=placed[i];
                foreach(var m in PartyMembers(row,0)){
                    var t=row.At(m.lot.member);
                    var gate=m.NormalCell(t.accessCell);var door=m.NormalCell(t.entranceCell);
                    var a=m.lot.World(new Vector2(gate.x+.5f,0));
                    var b=m.lot.World((Vector2)door+Vector2.one*.5f);
                    report?.access.Add((a,b));
                    bool valid=gate.y==0&&gate.x>=0&&gate.x<m.lot.w&&door.x>=0&&door.x<m.lot.w&&door.y>=0&&door.y<m.lot.h;
                    if(valid){
                        int x=m.lot.offset+gate.x;
                        float len=(row.apron[x]+row.apron[x+1])*.5f;
                        var link=new Plot{centre=a-row.Away*(len*.5f),along=row.right,frontage=.85f,depth=len};
                        valid=!plots.Exists(p=>Hits(link,p))&&(!river.Active||river.Clearance(a-row.Away*len)>0);
                    }
                    if(!valid){ok=false;if(report!=null)report.accessIssues++;}
                }
            }
            return ok;
        }

        internal static Study CompareLayout(Rules rules,int size,Options options,bool joint,int shift){
            var clock=System.Diagnostics.Stopwatch.StartNew();
            var data=ScriptableObject.CreateInstance<TownshipBake>();
            var temp=ScriptableObject.CreateInstance<TownshipPlan>();
            try{
                data.hideFlags=temp.hideFlags=HideFlags.HideAndDontSave;
                temp.rules=rules;data.plan=temp;data.settings=options;
                var q=new TownshipPlanner(rules,size){manifest=data};
                var report=new Study{size=size,water=q.river};
                foreach(var asset in options.catalogue){
                    var d=Read(asset);
                    if(d!=null&&d.h<=options.depth&&(d.weight=options.WeightOf(asset))>0)q.library.Add(d);
                }
                if(!q.library.Exists(d=>d.zone==Use.Housing))throw new InvalidOperationException("No eligible housing in the selected catalogue and depth limit.");
                var groups=WorkshopGroups.Load();
                uint packSeed=q.state;
                q.ThroughRoads();
                if(q.roads.Count==0)throw new InvalidOperationException("No main road fits this seed.");
                q.Grow(rules.feeders,Use.Secondary);q.Grow(rules.links,Use.Link);
                if(!joint)q.Grow(rules.streets,Use.Local);
                q.ReserveRoads();
                q.state=packSeed;
                int skeleton=q.roads.Count;
                if(joint)q=q.Joint(report,groups,shift);
                // Keep openings for local junctions before filling trunk frontages.
                for(int i=0;i<skeleton;i++)q.StudyPack(i,groups,joint&&q.roads[i].use==Use.Link);
                report.routes=q.roads.ToArray();report.lots=q.plots.ToArray();
                foreach(var route in q.roads){
                    if(route.HasBridge)report.bridges++;
                    if(route.use==Use.Local)report.locals++;
                }
                for(int i=0;i<q.plots.Count;i++){
                    var p=q.plots[i];report.area+=p.depth*p.frontage;
                    if(RearGap(p,q.plots,q.plots.Count)<=2)report.paired++;
                    for(int j=0;j<i;j++)if(Hits(p,q.plots[j]))report.overlaps++;
                }
                // Include soft strips in land use without running a fence solver.
                foreach(var row in q.placed)foreach(var member in PartyMembers(row,0)){
                    if(!member.soft)continue;
                    var lot=member.lot;
                    var mid=lot.World(new Vector2(lot.w*.5f,lot.h+1));
                    int radius=lot.w/2+3;
                    for(int y=(int)mid.y-radius;y<=mid.y+radius;y++)
                    for(int x=(int)mid.x-radius;x<=mid.x+radius;x++){
                        var v=new Vector2(x+.5f,y+.5f)-mid;
                        if((uint)x<size&&(uint)y<size&&Mathf.Abs(Vector2.Dot(v,row.right))<=lot.w*.5f&&
                            Mathf.Abs(Vector2.Dot(v,row.Away))<=1)q.occupied[y*size+x]=true;
                    }
                }
                for(int i=0;i<size*size;i++)if(!q.occupied[i])report.unused++;
                q.CheckAccess(0,report);
                report.ms=clock.Elapsed.TotalMilliseconds;return report;
            }finally{UnityEngine.Object.DestroyImmediate(data);UnityEngine.Object.DestroyImmediate(temp);}
        }
    }

    internal sealed partial class TownshipPanel
    {
        [NonSerialized] bool experimentOpen;
        int studySeed=11388,studySize,studyShift=16,studyDepth=40,studyTarget=12;
        bool studyWater=true,showWater=true,showLots=true,showRoads=true,showDoors=true;
        Vector2 studyScroll;
        TownshipPlanner.Study baseline,combined;
        string studyError;
        int selectedStudy=1;
        void DrawExperiment(){
            using(var controls=new EditorGUILayout.ScrollViewScope(studyScroll,GUILayout.Width(280))){
                studyScroll=controls.scrollPosition;
                GUILayout.Label("Experimental Layout",EditorStyles.boldLabel);
                GUILayout.Label("Residential comparison · preview only",EditorStyles.miniLabel);
                EditorGUI.BeginChangeCheck();
                studySeed=EditorGUILayout.IntField("Seed",studySeed);
                studySize=EditorGUILayout.Popup("Map",studySize,new[]{"250 m","500 m"});
                studyWater=EditorGUILayout.Toggle("River",studyWater);
                studyTarget=EditorGUILayout.IntSlider("Local streets",studyTarget,1,32);
                studyShift=EditorGUILayout.IntSlider("Max shift (m)",studyShift,8,24);
                studyDepth=EditorGUILayout.IntSlider("Max depth (m)",studyDepth,12,60);
                if(EditorGUI.EndChangeCheck()){baseline=combined=null;studyError=null;}
                if(GUILayout.Button("Compare layouts",GUILayout.Height(28))){
                    baseline=combined=null;studyError=null;
                    try{
                        var rules=new Rules{chunksAcross=4,seed=studySeed,enableRiver=studyWater,
                            mains=1,feeders=studySize==0?1:3,links=studySize==0?1:2,streets=studyTarget,
                            industry=0,shops=0,centres=0,estates=0,housing=100};
                        if(setup.catalogue==null||setup.catalogue.Length==0)throw new InvalidOperationException("Select a Township profile with a published building catalogue.");
                        var options=new Options{catalogue=setup.catalogue,weights=setup.weights,surfaces=setup.surfaces,
                            depth=studyDepth,fill=setup.fill,terraceChance=setup.terraceChance,
                            tolerance=setup.tolerance,setback=setup.setback};
                        int size=studySize==0?250:500;
                        baseline=TownshipPlanner.CompareLayout(rules,size,options,false,studyShift);
                        combined=TownshipPlanner.CompareLayout(rules,size,options,true,studyShift);
                    }catch(Exception e){studyError=e.Message;Debug.LogException(e);}
                }
                if(studyError!=null)EditorGUILayout.HelpBox(studyError,MessageType.Warning);
                if(combined==null)return;
                selectedStudy=GUILayout.Toolbar(selectedStudy,new[]{"Roads first","Combined"});
                using(new EditorGUILayout.HorizontalScope()){
                    showWater=GUILayout.Toggle(showWater,"River");showRoads=GUILayout.Toggle(showRoads,"Roads");
                    showLots=GUILayout.Toggle(showLots,"Plots");showDoors=GUILayout.Toggle(showDoors,"Access");
                }
                void Metric(string label,Func<TownshipPlanner.Study,string> value){
                    using var line=new EditorGUILayout.HorizontalScope();
                    GUILayout.Label(label,GUILayout.Width(114));GUILayout.Label(value(baseline),GUILayout.Width(57));GUILayout.Label(value(combined));
                }
                Metric("Layout",s=>s==baseline?"Current":"Joint");
                Metric("Buildings",s=>s.lots.Length.ToString());
                Metric("Local streets",s=>s.locals.ToString());
                Metric("Bridges",s=>s.bridges.ToString());
                Metric("Plot cover",s=>(s.area/(s.size*s.size)).ToString("P1"));
                Metric("Unused m²",s=>s.unused.ToString());
                Metric("Rear gap ≤2m",s=>s.paired.ToString());
                Metric("Overlaps",s=>s.overlaps.ToString());
                Metric("Access flags",s=>s.accessIssues.ToString());
                Metric("Time (ms)",s=>s.ms.ToString("F1"));
                GUILayout.Label($"Combined · {combined.shifted} shifted streets",EditorStyles.boldLabel);
                foreach(var entry in combined.rejected)EditorGUILayout.LabelField(entry.Key,entry.Value.ToString());
                EditorGUILayout.HelpBox("Unused counts unreserved 1 m cells, including green space. Access checks the frontage and apron. Gold lines mark entrance direction.",MessageType.None);
            }
            var area=GUILayoutUtility.GetRect(1,10000,1,10000,GUILayout.ExpandWidth(true),GUILayout.ExpandHeight(true));
            if(Event.current.type!=EventType.Repaint)return;
            var view=selectedStudy==0?baseline:combined;
            if(view==null)return;
            float side=Mathf.Min(area.width,area.height);
            var box=new Rect(area.center-Vector2.one*side*.5f,Vector2.one*side);
            EditorGUI.DrawRect(box,new Color(.15f,.22f,.18f));
            Vector3 XY(Vector2 p)=>new Vector3(box.x+p.x*side/view.size,box.yMax-p.y*side/view.size,0);
            var old=Handles.color;
            Handles.BeginGUI();
            try{
                if(showWater&&view.water.Active){
                    Handles.color=new Color(.23f,.48f,.66f);
                    Vector3 Bank(int i,int axis)=>XY(new Vector2(view.water.banks[i][axis],i*TownshipRiver.Step));
                    for(int i=1;i<view.water.banks.Length;i++)
                        Handles.DrawAAConvexPolygon(Bank(i-1,0),Bank(i-1,1),Bank(i,1),Bank(i,0));
                }
                if(showLots)foreach(var p in view.lots){
                    var a=p.along*p.frontage*.5f;var b=new Vector2(-p.along.y,p.along.x)*p.depth*.5f;
                    Handles.DrawSolidRectangleWithOutline(new[]{XY(p.centre-a-b),XY(p.centre+a-b),XY(p.centre+a+b),XY(p.centre-a+b)},
                        new Color(.48f,.68f,.46f,.8f),new Color(.15f,.27f,.2f));
                }
                if(showRoads)foreach(var route in view.routes){
                    Handles.color=Palette[(int)route.use];
                    Handles.DrawAAPolyLine(Mathf.Max(2,side/view.size*(route.use==Use.Arterial?8:5)),Array.ConvertAll(route.points,XY));
                }
                if(showDoors){
                    Handles.color=new Color(1,.8f,.38f);
                    foreach(var pair in view.access)Handles.DrawAAPolyLine(2,XY(pair.gate),XY(pair.door));
                }
            }finally{Handles.color=old;Handles.EndGUI();}
        }
    }
}

