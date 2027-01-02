using System;
using System.Collections.Generic;
using Aftermath.Buildings;
using UnityEditor;
using UnityEngine;
using static Aftermath.Prototype.TownshipPlan;

namespace Aftermath.Prototype.Editor
{
    internal sealed partial class TownshipPanel
    {
        // Editor-session-only diagnostics. The accepted plan and bake never contain
        // these events. Geometry is copied at the actual reservation/commit sites.
        enum ReplayKind { Stage, River, Road, RoadEdit, Plots, PlotRemoval, Estate, Woodland }
        sealed class ReplayStep
        {
            internal ReplayKind kind;
            internal string stage, description;
            internal int roadId, unit;
            internal int[] removedUnits;
            internal Use use;
            internal bool head, square, replaceReserve;
            internal Vector2[] points;
            internal EstateBox[] reserves;
            internal ReplayParcel[] parcels;
        }
        struct ReplayParcel
        {
            internal EstateBox core;
            internal BuildingTemplate asset;
            internal Use use;
            internal int group;
        }
        struct ReplayRejection
        {
            internal int step;
            internal EstateBox box;
            internal string reason;
        }
        sealed class GenerationReplay
        {
            internal readonly int size;
            internal readonly List<ReplayStep> steps=new();
            internal readonly List<ReplayRejection> rejected=new();
            internal readonly Dictionary<string,string> reasons=new();
            internal string stage="Ready";
            internal int nextRoad;
            internal GenerationReplay(int size){this.size=size;}
            internal void Add(ReplayStep step){step.stage=stage;steps.Add(step);}
        }

        // The temporary planner owns the writer; the visible panel owns the
        // finished event log. Never retain the temporary planner or its estates.
        GenerationReplay recordingReplay, mockupReplay;
        int replayStep, replayTextureStep=-1, replayTextureMode=-1;
        float replaySpeed=24;
        bool replayPlaying,replayRejected;
        double replayClock,replayCredit;
        EditorWindow replayWindow;
        Texture2D replayTexture;
        Color32[] replayPixels;
        bool ReplayAvailable=>mockupReplay!=null&&plan&&mockupReplay.steps.Count>0&&(tab==2||tab==3);
        bool ReplayPartial=>ReplayAvailable&&replayStep<mockupReplay.steps.Count;

        void ReplayStage(string stage)
        {
            if(recordingReplay==null)return;
            recordingReplay.stage=stage;
            recordingReplay.Add(new ReplayStep{kind=ReplayKind.Stage,description=stage});
        }
        void ReplayRiver()
        {
            if(recordingReplay==null)return;
            var points=new Vector2[tileBanks.Count*2];
            for(int i=0;i<tileBanks.Count;i++){
                points[i*2]=tileBanks[i].left;points[i*2+1]=tileBanks[i].right;
            }
            recordingReplay.Add(new ReplayStep{kind=ReplayKind.River,description="River and bank clearance",
                points=points,reserves=v3Water.all.ToArray()});
        }
        (int steps,int rejects) ReplayMark()=>(recordingReplay?.steps.Count??0,recordingReplay?.rejected.Count??0);
        void ReplayRollback((int steps,int rejects) mark)
        {
            if(recordingReplay==null)return;
            // Rejected trials never become accepted roads. Keep their actual
            // rejected candidate outlines anchored to the next surviving step.
            var log=recordingReplay;
            log.steps.RemoveRange(mark.steps,log.steps.Count-mark.steps);
            for(int i=mark.rejects;i<log.rejected.Count;i++){
                var rejection=log.rejected[i];rejection.step=mark.steps+1;log.rejected[i]=rejection;
            }
        }
        int ReplayRoad(Use use,Vector2[] path,int reserveFirst,EstateBox? extra=null)
        {
            var log=recordingReplay;if(log==null)return -1;
            var reserves=v3Roads.all.GetRange(reserveFirst,v3Roads.all.Count-reserveFirst);
            if(extra.HasValue)reserves.Add(extra.Value);
            int id=log.nextRoad++;
            log.Add(new ReplayStep{kind=ReplayKind.Road,description=use+" road accepted",roadId=id,
                points=path,use=use,reserves=reserves.ToArray()});
            return id;
        }
        void ReplayRoadEdit(int id,Use use,Vector2[] path,bool head=false,bool square=false,EstateBox? extra=null,bool replaceReserve=false,EstateBox[] updatedReserves=null)
        {
            if(recordingReplay==null||id<0)return;
            recordingReplay.Add(new ReplayStep{kind=ReplayKind.RoadEdit,description=head?"Turning head accepted":"Redundant road end trimmed",
                roadId=id,use=use,points=path,head=head,square=square,replaceReserve=replaceReserve,reserves=updatedReserves??(extra.HasValue?new[]{extra.Value}:null)});
        }
        void ReplayPlots(List<V3Lot> batch,int reserveFirst)
        {
            if(recordingReplay==null)return;
            var parcels=new ReplayParcel[batch.Count];
            for(int i=0;i<batch.Count;i++){
                var lot=batch[i];
                parcels[i]=new ReplayParcel{core=new EstateBox(lot.p+lot.along*(lot.width*.5f)+lot.rear*(lot.core*.5f),
                    lot.along,lot.width*.5f,lot.core*.5f),asset=lot.asset,use=lot.use,group=lot.group};
            }
            // A semi/terrace is one atomic accepted unit, including access and
            // side gaps; reveal all its members at the same planner step.
            recordingReplay.Add(new ReplayStep{kind=ReplayKind.Plots,
                description=batch.Count==1?"Plot accepted":batch.Count+" plots accepted together",
                unit=batch[0].unit,parcels=parcels,reserves=v3Plots.all.GetRange(reserveFirst,v3Plots.all.Count-reserveFirst).ToArray()});
        }
        void ReplayRemovePlots(HashSet<int> units,int count)
        {
            if(recordingReplay==null)return;
            var ids=new List<int>(units);ids.Sort();
            recordingReplay.Add(new ReplayStep{kind=ReplayKind.PlotRemoval,description=$"{count} provisional roadside plots replaced",
                removedUnits=ids.ToArray()});
        }
        void ReplayEstate(int reserveFirst)
        {
            if(recordingReplay==null||v3EarlierEstatePlots.all.Count==reserveFirst)return;
            recordingReplay.Add(new ReplayStep{kind=ReplayKind.Estate,description="Estate parcels locked",
                reserves=v3EarlierEstatePlots.all.GetRange(reserveFirst,v3EarlierEstatePlots.all.Count-reserveFirst).ToArray()});
        }
        void ReplayReject(EstateBox box,string reason)
        {
            var log=recordingReplay;if(log==null)return;
            if(!log.reasons.TryGetValue(reason,out var shared))log.reasons[reason]=shared=reason;
            log.rejected.Add(new ReplayRejection{step=log.steps.Count+1,box=box,reason=shared});
        }
        void ReplayWoodland()
        {
            if(recordingReplay==null)return;
            var points=new Vector2[woods.Count];
            for(int i=0;i<woods.Count;i++)points[i]=woods[i].p;
            recordingReplay.Add(new ReplayStep{kind=ReplayKind.Woodland,description="Residual woodland accepted",points=points});
        }
        void AttachReplay(GenerationReplay log)
        {
            mockupReplay=log;replayStep=log?.steps.Count??0;
            replayPlaying=false;replayCredit=0;replayWindow=null;
            replayTextureStep=-1;
            if(EditorWindow.focusedWindow)EditorWindow.focusedWindow.Repaint();
        }
        void ReleaseReplay()
        {
            mockupReplay=null;replayPlaying=false;replayWindow=null;
            replayStep=0;replayTextureStep=-1;replayPixels=null;
            if(replayTexture)DestroyImmediate(replayTexture);
            replayTexture=null;
        }
        // Shared clock with the experimental growth player. Playback is driven
        // by editor time, not the planner or changes to town settings.
        static int GrowthAdvance(ref double clock,ref double credit,float speed)
        {
            double now=EditorApplication.timeSinceStartup;
            credit+=Math.Min(.2,Math.Max(0,now-clock))*speed;clock=now;
            int advance=(int)credit;credit-=advance;return advance;
        }
        void TickReplay()
        {
            if(!ReplayAvailable){replayPlaying=false;return;}
            if(!replayPlaying)return;
            replayStep=Math.Min(mockupReplay.steps.Count,replayStep+GrowthAdvance(ref replayClock,ref replayCredit,replaySpeed));
            if(replayStep>=mockupReplay.steps.Count)replayPlaying=false;
            replayWindow?.Repaint();
        }
        void ReplaySeek(int step)
        {
            replayPlaying=false;replayStep=Mathf.Clamp(step,0,mockupReplay.steps.Count);
            inspectedPlot=-1;
            if(EditorWindow.focusedWindow)EditorWindow.focusedWindow.Repaint();
        }
        void DrawGenerationReplay()
        {
            if(!ReplayAvailable)return;
            int total=mockupReplay.steps.Count;
            GUILayout.Label("Generation playback",EditorStyles.boldLabel);
            int step=EditorGUILayout.IntSlider(replayStep,0,total);
            if(step!=replayStep)ReplaySeek(step);
            var current=replayStep>0?mockupReplay.steps[replayStep-1]:null;
            GUILayout.Label($"{current?.stage??"Ready"} · {replayStep:N0} / {total:N0}",EditorStyles.miniLabel);
            if(current!=null&&current.description!=current.stage)
                GUILayout.Label(current.description,EditorStyles.miniLabel);
            using(new EditorGUILayout.HorizontalScope()){
                using(new EditorGUI.DisabledScope(replayStep==0))
                    if(GUILayout.Button("Previous"))ReplaySeek(replayStep-1);
                if(GUILayout.Button(replayPlaying?"Pause":"Play")){
                    if(replayPlaying)replayPlaying=false;
                    else{
                        if(replayStep>=total)ReplaySeek(0);
                        replayClock=EditorApplication.timeSinceStartup;replayCredit=0;
                        replayPlaying=true;replayWindow=EditorWindow.focusedWindow;replayWindow?.Repaint();
                    }
                }
                using(new EditorGUI.DisabledScope(replayStep==total))
                    if(GUILayout.Button("Next"))ReplaySeek(replayStep+1);
            }
            replaySpeed=EditorGUILayout.Slider("Steps / second",replaySpeed,1,200);
            bool rejected=EditorGUILayout.Toggle("Rejected plot overlay",replayRejected);
            if(rejected!=replayRejected){
                replayRejected=rejected;
                if(EditorWindow.focusedWindow)EditorWindow.focusedWindow.Repaint();
            }
            if(replayRejected)GUILayout.Label("Hover outlines for reasons (latest 350 visible).",EditorStyles.miniLabel);
        }

        // One reusable raster of the event prefix. No map snapshots, no calls
        // back into generation, and no mutation of the canonical plan or bake.
        Texture2D ReplayMapTexture()
        {
            if(!ReplayPartial)return null;
            int n=Math.Min(mockupReplay.size,1024);
            int mode=(landOverlay?1:0)|(groupOverlay?2:0);
            if(replayTexture&&replayTextureStep==replayStep&&replayTextureMode==mode)return replayTexture;
            if(Event.current.type!=EventType.Repaint)return replayTexture;
            SyncTemplateColours();
            if(!replayTexture||replayTexture.width!=n){
                if(replayTexture)DestroyImmediate(replayTexture);
                replayTexture=new Texture2D(n,n,TextureFormat.RGBA32,false){
                    filterMode=FilterMode.Point,hideFlags=HideFlags.HideAndDontSave
                };
                replayPixels=new Color32[n*n];
            }
            float half=mockupReplay.size*.5f,scale=n/(float)mockupReplay.size,metre=1/scale;
            for(int i=0;i<replayPixels.Length;i++)replayPixels[i]=Palette[0];
            int Pixel(float m)=>Mathf.FloorToInt((m+half)*scale);
            float World(int pixel)=>(pixel+.5f)*metre-half;
            void Box(EstateBox b,Color32 fill,Color32 border,bool edge=false,bool outlineOnly=false){
                float sx=b.Span(Vector2.right),sy=b.Span(Vector2.up);
                int x0=Mathf.Max(0,Pixel(b.p.x-sx)),x1=Mathf.Min(n-1,Pixel(b.p.x+sx));
                int y0=Mathf.Max(0,Pixel(b.p.y-sy)),y1=Mathf.Min(n-1,Pixel(b.p.y+sy));
                for(int y=y0;y<=y1;y++)for(int x=x0;x<=x1;x++){
                    Vector2 d=new Vector2(World(x),World(y))-b.p;
                    float a=Mathf.Abs(Vector2.Dot(d,b.u)),c=Mathf.Abs(Vector2.Dot(d,b.v));
                    if(a>b.x||c>b.y)continue;
                    bool isEdge=a>b.x-metre||c>b.y-metre;
                    if(outlineOnly&&!isEdge)continue;
                    replayPixels[y*n+x]=edge&&isEdge?border:fill;
                }
            }
            void Disc(Vector2 p,float radius,Color32 colour){
                int x0=Mathf.Max(0,Pixel(p.x-radius)),x1=Mathf.Min(n-1,Pixel(p.x+radius));
                int y0=Mathf.Max(0,Pixel(p.y-radius)),y1=Mathf.Min(n-1,Pixel(p.y+radius));
                for(int y=y0;y<=y1;y++)for(int x=x0;x<=x1;x++)
                    if((new Vector2(World(x),World(y))-p).sqrMagnitude<=radius*radius)replayPixels[y*n+x]=colour;
            }
            void River(Vector2[] points){
                var colour=new Color32(67,121,112,255);
                for(int i=2;i<points.Length;i+=2){
                    var a=points[i-2];var b=points[i];
                    if(b.y<=a.y)continue;
                    for(int y=Mathf.Max(0,Pixel(a.y));y<=Mathf.Min(n-1,Pixel(b.y));y++){
                        float t=Mathf.Clamp01((World(y)-a.y)/(b.y-a.y));
                        int lo=Mathf.Max(0,Pixel(Mathf.Lerp(a.x,b.x,t)));
                        int hi=Mathf.Min(n-1,Pixel(Mathf.Lerp(points[i-1].x,points[i+1].x,t)));
                        for(int x=lo;x<=hi;x++)replayPixels[y*n+x]=colour;
                    }
                }
            }
            void Road(ReplayStep item,int pass){
                float radius=TownshipPlan.Asphalt(plan.rules,item.use)*.5f+pass*plan.rules.pavement;
                Color32 colour=pass==1?new Color32(8,18,21,255):Palette[(int)item.use];
                if(pass==0&&item.use==Use.Link)colour=new Color32(77,176,221,255);
                var points=item.points;
                for(int i=1;i<points.Length;i++){
                    if((points[i]-points[i-1]).sqrMagnitude<.000001f)continue;
                    Box(V3Strip(points[i-1],points[i],radius),colour,colour);
                    Disc(points[i-1],radius,colour);
                    if(i<points.Length-1||!item.square)Disc(points[i],radius,colour);
                }
                if(item.head&&points.Length>0)Disc(points[points.Length-1],radius+3,colour);
            }
            var roads=new Dictionary<int,ReplayStep>();
            var removedUnits=new HashSet<int>();
            var replacedRoads=new Dictionary<int,int>();
            for(int i=0;i<replayStep;i++){
                var item=mockupReplay.steps[i];
                if(item.kind==ReplayKind.PlotRemoval)foreach(int id in item.removedUnits)removedUnits.Add(id);
                if(item.replaceReserve)replacedRoads[item.roadId]=i;
            }
            var reserved=new Color32(39,60,57,255);
            var outline=new Color32(67,111,98,255);
            for(int i=0;i<replayStep;i++){
                var item=mockupReplay.steps[i];
                bool removed=item.kind==ReplayKind.Plots&&removedUnits.Contains(item.unit);
                bool replaced=(item.kind==ReplayKind.Road||item.kind==ReplayKind.RoadEdit)&&
                    replacedRoads.TryGetValue(item.roadId,out int update)&&i<update;
                if(item.reserves!=null&&item.kind!=ReplayKind.Estate&&!removed&&!replaced)
                    foreach(var box in item.reserves)Box(box,reserved,outline,true);
                if(item.kind==ReplayKind.Road||item.kind==ReplayKind.RoadEdit)roads[item.roadId]=item;
            }
            for(int i=0;i<replayStep;i++){
                var item=mockupReplay.steps[i];
                if(item.kind==ReplayKind.River)River(item.points);
                if(item.kind==ReplayKind.Woodland)
                    foreach(var point in item.points)Disc(point,1.5f,new Color32(43,85,54,255));
                if(item.parcels!=null&&!removedUnits.Contains(item.unit))foreach(var parcel in item.parcels){
                    Color32 colour=parcel.asset?Shade(parcel.asset):(Color32)ZoneColour(parcel.use);
                    if(landOverlay)colour=ZoneColour(parcel.use);
                    if(groupOverlay&&parcel.use==Use.Housing)colour=GroupColour(parcel.group);
                    if(!parcel.asset){
                        Box(parcel.core,reserved,colour,true);continue;
                    }
                    var tint=(Color32)Color.Lerp(Palette[0],colour,.30f);
                    Box(parcel.core,tint,colour,true);
                    Box(new EstateBox(parcel.core.p,parcel.core.u,parcel.core.x*.78f,parcel.core.y*.48f),colour,colour);
                }
            }
            for(int i=0;i<replayStep;i++)if(mockupReplay.steps[i].kind==ReplayKind.Estate)
                foreach(var box in mockupReplay.steps[i].reserves)
                    Box(box,reserved,new Color32(96,169,112,255),true,true);
            for(int pass=1;pass>=0;pass--)
                foreach(var kind in new[]{Use.Local,Use.Link,Use.Secondary,Use.Arterial})
                    foreach(var item in roads.Values)if(item.use==kind)Road(item,pass);
            replayTexture.SetPixels32(replayPixels);replayTexture.Apply(false,false);
            replayTextureStep=replayStep;replayTextureMode=mode;
            return replayTexture;
        }

        void DrawReplayRejections(Rect bounds,Func<Vector2,Vector2> project)
        {
            if(!ReplayAvailable||!replayRejected)return;
            var evt=Event.current;
            if(bounds.Contains(evt.mousePosition)&&EditorWindow.mouseOverWindow){
                EditorWindow.mouseOverWindow.wantsMouseMove=true;
                if(evt.type==EventType.MouseMove)EditorWindow.mouseOverWindow.Repaint();
            }
            if(evt.type!=EventType.Repaint)return;
            var old=Handles.color;
            Handles.color=new Color(1,.28f,.18f,.8f);
            Vector2 shift=Vector2.one*(mockupReplay.size*.5f);
            string hover=null;
            int shown=0;
            // Rejections are chronological. Showing recent visible candidates
            // keeps a fully populated kilometre map responsive while scrubbing.
            int lo=0,hi=mockupReplay.rejected.Count;
            while(lo<hi){
                int mid=lo+(hi-lo)/2;
                if(mockupReplay.rejected[mid].step<=replayStep)lo=mid+1;else hi=mid;
            }
            for(int i=lo-1;i>=0&&shown<350;i--){
                var rejection=mockupReplay.rejected[i];
                var box=rejection.box;
                var centre=project(box.p+shift);
                var a=project(box.p-box.u*box.x-box.v*box.y+shift);
                var b=project(box.p+box.u*box.x-box.v*box.y+shift);
                var c=project(box.p+box.u*box.x+box.v*box.y+shift);
                var d=project(box.p-box.u*box.x+box.v*box.y+shift);
                var ext=new Vector2(Mathf.Max(Mathf.Abs(a.x-centre.x),Mathf.Abs(b.x-centre.x)),
                    Mathf.Max(Mathf.Abs(a.y-centre.y),Mathf.Abs(b.y-centre.y)));
                if(!bounds.Overlaps(new Rect(centre-ext,ext*2)))continue;
                Handles.DrawAAPolyLine(1.5f,a,b,c,d,a);shown++;
                if(hover==null&&bounds.Contains(evt.mousePosition)){
                    var delta=evt.mousePosition-centre;
                    var u=b-a;var v=d-a;
                    if(u.sqrMagnitude>.001f&&v.sqrMagnitude>.001f&&
                        Mathf.Abs(Vector2.Dot(delta,u))<=u.sqrMagnitude*.5f&&
                        Mathf.Abs(Vector2.Dot(delta,v))<=v.sqrMagnitude*.5f)hover=rejection.reason;
                }
            }
            Handles.color=old;
            if(hover!=null)GUI.Box(new Rect(5,5,bounds.width-10,24),hover);
        }

        readonly Dictionary<BuildingTemplate,int> counts=new Dictionary<BuildingTemplate,int>();
        static int Group(BuildingTemplate t)=>t.category==BuildingCategory.Shop?1:t.category==BuildingCategory.Industrial?2:0;
        static string Title(BuildingTemplate t)=>string.IsNullOrEmpty(t.displayName)?t.name:t.displayName;
        // Published templates can share an asset name. Use each template's position
        // in the catalogue, independent of its weight and whether it spawned.
        static readonly Color32[] ShopPalette={
            new Color32(55,190,251,255), new Color32(131,78,226,255),
            new Color32(49,101,221,255), new Color32(217,149,255,255),
            new Color32(37,139,184,255), new Color32(174,84,203,255),
            new Color32(144,202,255,255), new Color32(98,98,179,255)
        };
        static readonly Color32[] IndustryPalette={
            new Color32(255,75,46,255), new Color32(255,185,114,255),
            new Color32(185,38,70,255), new Color32(255,150,15,255),
            new Color32(255,126,137,255), new Color32(182,78,16,255),
            new Color32(255,198,185,255), new Color32(228,48,94,255)
        };
        readonly Dictionary<BuildingTemplate,Color32> templateColours=new Dictionary<BuildingTemplate,Color32>();

        void SyncTemplateColours()
        {
            templateColours.Clear();
            int shops=0, industry=0;
            void Include(BuildingTemplate template)
            {
                if(!template || templateColours.ContainsKey(template)) return;
                int group=Group(template);
                if(group==0) return;
                int i=group==1?shops++:industry++;
                var palette=group==1?ShopPalette:IndustryPalette;
                if(i<palette.Length) templateColours.Add(template,palette[i]);
                else
                {
                    float fraction=Mathf.Repeat(i*.618034f,1);
                    float hue=group==1 ? .55f+.23f*fraction:Mathf.Repeat(.97f+.14f*fraction,1);
                    templateColours.Add(template,Color.HSVToRGB(hue,.68f,.94f));
                }
            }
            // Keep a displayed bake's legend stable while editing the next one.
            if(baked && baked.settings?.catalogue!=null)
                foreach(var t in baked.settings.catalogue) Include(t);
            if(setup.catalogue!=null)
                foreach(var t in setup.catalogue) Include(t);
            foreach(var t in counts.Keys) Include(t);
        }

        Color32 Shade(BuildingTemplate t)
        {
            if(templateColours.TryGetValue(t,out var colour)) return colour;
            if(Group(t)==1) return ShopPalette[0];
            if(Group(t)==2) return IndustryPalette[0];
            float v=0;
            foreach(char c in t.name) v=Mathf.Repeat(v*.69f+c*.137f,1);
            float l=t.TerracedPlacement?.37f:t.category==BuildingCategory.Detached?.81f:.56f;
            return Color.HSVToRGB(.395f,.66f-v*.26f,l+v*.15f);
        }

        void Recount()
        {
            counts.Clear();
            if(!baked || baked.rows==null) return;
            foreach(var row in baked.rows)
                for(int i=0;i<row.count;i++)
                {
                    var t=row.At(i);
                    if(!t) continue;
                    counts.TryGetValue(t,out int n);
                    counts[t]=n+1;
                }
        }

        int inspectedPlot=-1;
        readonly List<BuildingTemplate> plotTemplates=new List<BuildingTemplate>();

        void InspectBuilding(Vector2 point)
        {
            inspectedPlot=-1;
            if(roadsOnly || !baked) return;
            for(int i=0;i<plan.plots.Length && i<plotTemplates.Count;i++)
            {
                var lot=plan.plots[i];
                var delta=point-lot.centre;
                var normal=new Vector2(-lot.along.y,lot.along.x);
                if(Mathf.Abs(Vector2.Dot(delta,lot.along))>lot.frontage*.5f ||
                   Mathf.Abs(Vector2.Dot(delta,normal))>lot.depth*.5f) continue;
                inspectedPlot=i;
                break;
            }
        }

        List<Color32> PlotColours()
        {
            SyncTemplateColours();
            plotTemplates.Clear();
            var result=new List<Color32>();
            if(baked && baked.plan==plan && baked.rows!=null)
                foreach(var row in baked.rows)
                    for(int j=0;j<row.count;j++)
                    {
                        var template=row.At(j);
                        plotTemplates.Add(template);
                        result.Add(template?Shade(template):(Color32)Color.magenta);
                    }
            return result;
        }

        static void Bar(List<(float value,Color color)> values)
        {
            Rect r=EditorGUILayout.GetControlRect(false,13);
            EditorGUI.DrawRect(r,new Color(.1f,.12f,.13f));
            float sum=0;
            foreach(var item in values) sum+=Mathf.Max(0,item.value);
            if(sum<=0) return;
            float x=r.x;
            foreach(var item in values)
            {
                float width=r.width*Mathf.Max(0,item.value)/sum;
                if(width<=0) continue;
                EditorGUI.DrawRect(new Rect(x,r.y,width,r.height),item.color);
                if(x>r.x && width>=2) EditorGUI.DrawRect(new Rect(x,r.y,1,r.height),new Color(.08f,.09f,.12f));
                x+=width;
            }
        }

        void Distribution(int group)
        {
            SyncTemplateColours();
            var values=new List<(float,Color)>();
            int sum=0;
            foreach(var entry in counts)
                if(entry.Key && (group<0 || group==Group(entry.Key)))
                { values.Add((entry.Value,Shade(entry.Key))); sum+=entry.Value; }
            GUILayout.Label($"Last preview • {sum:N0} buildings",EditorStyles.boldLabel);
            Bar(values);
            foreach(var entry in counts)
            {
                if(!entry.Key || group>=0 && group!=Group(entry.Key)) continue;
                using(new EditorGUILayout.HorizontalScope())
                {
                    EditorGUI.DrawRect(GUILayoutUtility.GetRect(12,12,GUILayout.Width(12)),Shade(entry.Key));
                    GUILayout.Label(Title(entry.Key));
                    GUILayout.FlexibleSpace();
                    GUILayout.Label($"{entry.Value:N0}  ({100f*entry.Value/sum:0.0}%)");
                }
            }
        }

        void TemplateControls()
        {
            SyncTemplateColours();
            GUILayout.Label("Town limit • 0 means unlimited",EditorStyles.miniLabel);
            var values=new List<(float,Color)>();
            foreach(var t in setup.catalogue)
            {
                if(!t || Group(t)!=buildingCategory) continue;
                var record=setup.weights.Find(w=>w.template==t);
                int amount=setup.WeightOf(t);
                using(new EditorGUILayout.HorizontalScope())
                {
                    EditorGUI.DrawRect(GUILayoutUtility.GetRect(12,12,GUILayout.Width(12)),Shade(t));
                    GUILayout.Label(Title(t),EditorStyles.boldLabel);
                }
                EditorGUI.BeginChangeCheck();
                amount=EditorGUILayout.IntSlider("Weight",amount,0,Mathf.Max(100,amount));
                int maximum=Mathf.Max(0,EditorGUILayout.IntField("Town limit",record?.maximum??0));
                if(EditorGUI.EndChangeCheck())
                {
                    if(record==null) setup.weights.Add(record=new TownshipBake.Options.Weight{template=t});
                    record.amount=amount; record.maximum=maximum;
                }
                values.Add((amount,Shade(t)));
            }
            GUILayout.Label("Requested weights");
            Bar(values);
            BuildingMockupButton();
            if(baked) Distribution(buildingCategory);
        }

        static Color Segment(int i)=>Color.HSVToRGB(Mathf.Repeat(.36f+i*.217f,1),.53f,.92f);
        void Fixtures()
        {
            var values=new List<(float,Color)>();
            int remove=-1;
            for(int i=0;i<setup.fixtures.Count;i++)
            {
                var f=setup.fixtures[i];
                using(new EditorGUILayout.HorizontalScope())
                {
                    EditorGUI.DrawRect(GUILayoutUtility.GetRect(12,12),Segment(i));
                    f.prefab=(GameObject)EditorGUILayout.ObjectField(f.prefab,typeof(GameObject),false);
                    if(GUILayout.Button("−",GUILayout.Width(24))) remove=i;
                }
                f.emissiveMaterial=(Material)EditorGUILayout.ObjectField("Emissive Material",f.emissiveMaterial,typeof(Material),false);
                if(f.prefab&&f.emissiveMaterial&&!System.Array.Exists(f.prefab.GetComponentsInChildren<Renderer>(true),
                    r=>System.Array.IndexOf(r.sharedMaterials,f.emissiveMaterial)>=0))
                    EditorGUILayout.HelpBox("This material is not used by the selected prefab.",MessageType.Warning);
                f.weight=EditorGUILayout.IntSlider("Weight",f.weight,0,100);
                if(f.prefab) values.Add((f.weight,Segment(i)));
            }
            if(remove>=0){ setup.fixtures.RemoveAt(remove); GUI.changed=true; }
            if(GUILayout.Button("Add streetlight variant")){ setup.fixtures.Add(new TownshipBake.Options.Fixture()); GUI.changed=true; }
            Bar(values);
            GUILayout.Label("Placement follows plot boundaries only.",EditorStyles.miniLabel);
        }

        void VegetationControls(UrbanDecorationLibrary cfg)
        {
            if(category==0)
            {
                setup.wind=EditorGUILayout.Slider("Plant wind",setup.wind,0,.4f);
                return;
            }
            if(category>=8)
            {
                EditorGUILayout.HelpBox(category==8?"Uses small bush visibility distances.":"Uses long grass visibility distances. Higher edge bias keeps more plants in the shallows.",MessageType.Info);
                return;
            }
            int k=category-1;
            if(k>0)
            {
                var v=setup.ranges[k];
                v.x=EditorGUILayout.Slider("Full density (m)",v.x,0,1000);
                v.y=EditorGUILayout.Slider("Cull (m)",v.y,v.x,1200);
                setup.ranges[k]=v;
                setup.zoomLimits[k]=EditorGUILayout.Slider("Zoom cutoff",setup.zoomLimits[k],5,600);
                EditorGUILayout.HelpBox("Density thins with distance from the camera’s ground focus and orthographic zoom. Only loaded chunks render.",MessageType.None);
            }
            var values=new List<(float,Color)>();
            if(k==6)
            {
                if(cfg.trees!=null) foreach(var tree in cfg.trees)
                    if(tree!=null && tree.prefab) values.Add((tree.weight,Segment(values.Count)));
            }
            else
            {
                var cat=new[]{cfg.dirtPatches,cfg.largeBushes,cfg.smallBushes,cfg.longGrass,cfg.shortGrass,cfg.weeds}[k];
                if(cat?.textures!=null) foreach(var tex in cat.textures)
                {
                    if(!tex) continue;
                    var variant=cat.variants==null?null:Array.Find(cat.variants,x=>x!=null && x.texture==tex);
                    values.Add((variant?.weight??1,Segment(values.Count)));
                }
            }
            Bar(values);
        }

        // A small schematic, independent of the full seeded preview.
        void Illustration()
        {
            Rect r=EditorGUILayout.GetControlRect(false,88);
            if(Event.current.type!=EventType.Repaint) return;
            EditorGUI.DrawRect(r,new Color(.08f,.15f,.14f));
            Handles.BeginGUI();
            var previous=Handles.color;
            Vector3 Point(float t)=>new Vector3(r.x+r.width*t,r.center.y+Mathf.Sin(t*Mathf.PI*2)*draft.bend*12);
            Handles.color=new Color(1,.66f,.24f);
            for(int n=0;n<40;n++) Handles.DrawAAPolyLine(4,Point(n/40f),Point((n+1)/40f));
            int steps=tab==1?Mathf.Clamp(draft.streets/30,1,12):Mathf.Clamp((int)(r.width/(draft.frontage*1.5f)),2,28);
            for(int i=0;i<steps;i++)
            {
                var p=Point((i+.5f)/steps);
                int side=i%2==0?1:-1;
                if(tab==1)
                {
                    Handles.color=Color.grey;
                    Handles.DrawAAPolyLine(2,p,p+new Vector3(8,side*draft.length*.08f));
                }
                else
                {
                    if(Mathf.Repeat(i*.618f,1)>(tab==3?setup.fill*.01f:draft.density)) continue;
                    float d=tab==3?Mathf.Min(26,setup.depth*.45f):draft.gardenDepth*.8f;
                    float gap=tab==3?setup.setback*2+3:4;
                    EditorGUI.DrawRect(new Rect(p.x-4,p.y+(side>0?gap:-d-gap),8,d),Palette[4]);
                }
            }
            Handles.color=previous;
            Handles.EndGUI();
        }
    }
}
