using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using Aftermath.Buildings;
using static Aftermath.Prototype.TownshipPlan;
using static Aftermath.Prototype.Editor.TownshipBake;

namespace Aftermath.Prototype.Editor
{
    internal sealed partial class TownshipPlanner
    {
        internal sealed class ParcelStudy
        {
            internal sealed class Home
            {
                public Vector2 front,right,door,gate;
                public float width,back,depth;
                public bool housing;
                public Vector2 Away=>Normal(right);
                public Vector2 Rear=>front+Away*back;
                public Vector2 L=>Rear-right*(width*.5f);
                public Vector2 R=>Rear+right*(width*.5f);
                public Vector2[] body,protectedLand,proposal,land;
                public Vector2[] Strip(float start,float finish,float flare=0){
                    var a=front+Away*start;var b=front+Away*finish;
                    var w=right*(width*.5f);
                    return new[]{a-w,a+w,b+w+right*flare,b-w-right*flare};
                }
            }
            internal readonly List<Home> homes=new List<Home>();
            internal readonly List<(Vector2 a,Vector2 b)> shared=new List<(Vector2,Vector2)>();
            internal int added,opposed,empty;
            readonly Dictionary<Vector2Int,List<Home>> bins=new Dictionary<Vector2Int,List<Home>>();
            readonly GardenRoads roads;
            readonly TownshipPlan plan;
            readonly Dictionary<BuildingTemplate,Rect> bounds=new Dictionary<BuildingTemplate,Rect>();
            internal ParcelStudy(TownshipPlan source){
                plan=source;roads=BoundaryRoads(plan.routes,plan.rules);
            }
            static Vector2Int BinAt(Vector2 p)=>Vector2Int.FloorToInt(p/40);
            IEnumerable<Home> Near(Vector2 p,float radius){
                var lo=BinAt(p-Vector2.one*radius);var hi=BinAt(p+Vector2.one*radius);
                var seen=new HashSet<Home>();
                for(int y=lo.y;y<=hi.y;y++)for(int x=lo.x;x<=hi.x;x++)
                    if(bins.TryGetValue(new Vector2Int(x,y),out var bucket))
                        foreach(var h in bucket)if(seen.Add(h))yield return h;
            }
            internal void Add(Home h){
                homes.Add(h);
                var pad=Vector2.one*(h.width*.5f+1);
                var lo=BinAt(Vector2.Min(h.front,h.Rear)-pad);var hi=BinAt(Vector2.Max(h.front,h.Rear)+pad);
                for(int y=lo.y;y<=hi.y;y++)for(int x=lo.x;x<=hi.x;x++){
                    var k=new Vector2Int(x,y);
                    if(!bins.TryGetValue(k,out var bucket))bins[k]=bucket=new List<Home>();
                    bucket.Add(h);
                }
            }

            // The convex building envelope conservatively protects recesses.
            Rect Envelope(BuildingTemplate t){
                if(bounds.TryGetValue(t,out var box))return box;
                int w=Row.WidthOf(t),d=Row.DepthOf(t),l=w,r=0,f=d,b=0;
                if(t.placements!=null)foreach(var piece in t.placements){
                    if(piece==null||!piece.piece||piece.piece.layer!=BuildingLayer.Floor&&piece.piece.layer!=BuildingLayer.Structure)continue;
                    var q=UrbanSurfaceConnections.NormalCell(t,piece.x,piece.y);
                    l=Mathf.Min(l,q.x);r=Mathf.Max(r,q.x+1);f=Mathf.Min(f,q.y);b=Mathf.Max(b,q.y+1);
                }
                return bounds[t]=r>l&&b>f?Rect.MinMaxRect(l,f,r,b):new Rect(0,0,w,d);
            }
            Home Make(PartyLot m,float apron){
                var lot=m.lot;var t=lot.row.At(lot.member);
                var box=Envelope(t);
                if(lot.row.pair&&((lot.member%2==1)^lot.row.firstMirrored))box.x=lot.w-box.xMax;
                var gate=m.NormalCell(t.accessCell);var door=m.NormalCell(t.entranceCell);
                var h=new Home{right=lot.row.right,front=lot.World(new Vector2(lot.w*.5f,0)),width=lot.w,
                    depth=lot.h+(m.soft?2:0),housing=Housing(m),door=lot.World((Vector2)door+Vector2.one*.5f),
                    gate=lot.World(new Vector2(gate.x+.5f,0))};
                h.back=h.housing?Mathf.Max(box.yMax,door.y+1):h.depth;
                h.body=new[]{lot.World(box.min),lot.World(new Vector2(box.xMax,box.yMin)),lot.World(box.max),lot.World(new Vector2(box.xMin,box.yMax))};
                h.protectedLand=h.Strip(-apron,h.back);
                h.proposal=h.Strip(h.back,h.depth);
                return h;
            }
            // River banks are piecewise linear. Build exact convex water strips.
            IEnumerable<Vector2[]> Obstacles(Vector2[] loop){
                foreach(var mask in roads.Obstacles(loop))yield return mask;
                var river=plan.river;if(river==null||!river.Active)yield break;
                float lo=loop[0].y,hi=lo;
                foreach(var p in loop){lo=Mathf.Min(lo,p.y);hi=Mathf.Max(hi,p.y);}
                for(int i=Mathf.Max(0,(int)(lo/TownshipRiver.Step));i<river.banks.Length-1&&i*TownshipRiver.Step<=hi;i++){
                    float y=i*TownshipRiver.Step,z=y+TownshipRiver.Step;
                    var a=river.banks[i];var b=river.banks[i+1];
                    yield return new[]{new Vector2(a.x,y),new Vector2(a.y,y),new Vector2(b.y,z),new Vector2(b.x,z)};
                }
            }

            bool Fits(Home h){
                if(h.back+1>h.depth)return false;
                foreach(var p in h.proposal)if(p.x<0||p.y<0||p.x>plan.rules.Size||p.y>plan.rules.Size)return false;
                var core=h.Strip(0,h.back+1);
                foreach(var obstacle in Obstacles(core))if(PartyOverlap(core,obstacle))return false;
                foreach(var other in Near(h.front,h.width+h.depth+2)){
                    if(PartyOverlap(h.protectedLand,other.protectedLand)||PartyOverlap(core,other.protectedLand))return false;
                    if(other.housing&&PartyOverlap(h.protectedLand,other.Strip(other.back,other.back+1)))return false;
                }
                return true;
            }

            // Retain complete published rows. Only fill available residential
            // frontage, using whole mirrored pairs and known legal terrace mixes.
            internal void Pack(TownshipBake source,bool infill){
                var patterns=new List<Row>();var seen=new HashSet<BuildingTemplate>();
                var sides=new HashSet<(int,int)>();
                var counts=new Dictionary<BuildingTemplate,int>();
                foreach(var row in source.rows){
                    bool residential=true;
                    foreach(var m in PartyMembers(row,0)){
                        var h=Make(m,0);Add(h);residential&=h.housing;
                        var t=row.At(m.lot.member);counts.TryGetValue(t,out int n);counts[t]=n+1;
                    }
                    if(!residential||!infill)continue;
                    var path=plan.routes[row.route].points;
                    float closest=float.PositiveInfinity;int sign=1;
                    for(int j=1;j<path.Length;j++){
                        float d=(path[j]-row.origin).sqrMagnitude;
                        if(d<closest){closest=d;sign=Vector2.Dot(row.right,path[j]-path[j-1])>0?1:-1;}
                    }
                    sides.Add((row.route,sign));
                    if(row.count>=3&&row.At(0).TerracedPlacement&&seen.Add(row.At(0)))patterns.Add(row);
                }
                if(!infill)return;
                var opt=source.settings;
                foreach(var t in opt.catalogue){
                    var d=Read(t);
                    if(d==null||d.zone!=Use.Housing||d.edge!=null||t.uniquePerChunk||opt.WeightOf(t)<=0||!seen.Add(t))continue;
                    patterns.Add(new Row{template=t,count=d.min,pair=d.pair,firstMirrored=d.mirror,span=d.w*d.min});
                }
                patterns.Sort((a,b)=>b.span.CompareTo(a.span));
                for(int id=0;id<plan.routes.Length;id++)foreach(int sign in new[]{1,-1}){
                    if(!sides.Contains((id,sign)))continue;
                    var route=plan.routes[id];var street=new Street(route.points);
                    float road=Asphalt(plan.rules,route.use)*.5f+plan.rules.pavement;
                    float apron=Mathf.Max(.65f,opt.setback)+plan.rules.rounding*.25f;
                    for(float at=4;at<street.Length-4;){
                        float step=1;
                        foreach(var pattern in patterns){
                            float span=pattern.span;
                            if(span<=0||at+span>street.Length-2)continue;
                            var a=street.At(at);var b=street.At(at+span);
                            if(Vector2.Distance(a,b)<span-.5f)continue;
                            var dir=(b-a).normalized*sign;var away=Normal(dir);
                            float rise=0;
                            for(float s=1;s<span;s++)rise=Mathf.Max(rise,Vector2.Dot(street.At(at+s)-a,away));
                            if(rise>opt.tolerance)continue;
                            var row=new Row{route=id,span=span,count=pattern.count,pair=pattern.pair,firstMirrored=pattern.firstMirrored,
                                template=pattern.template,members=pattern.members,right=dir,origin=(a+b-dir*span)*.5f+away*(road+apron+rise)};
                            var members=new List<Home>();var used=new Dictionary<BuildingTemplate,int>();bool valid=true;
                            foreach(var m in PartyMembers(row,0)){
                                var t=row.At(m.lot.member);var gate=m.NormalCell(t.accessCell);var door=m.NormalCell(t.entranceCell);
                                int max=opt.weights?.Find(w=>w.template==t)?.maximum??0;
                                counts.TryGetValue(t,out int n);used.TryGetValue(t,out int k);used[t]=k+1;
                                if(t.uniquePerChunk||max>0&&n+k>=max||gate.y!=0||gate.x<0||gate.x>=m.lot.w||
                                   door.y<0||door.y>=m.lot.h||door.x<0||door.x>=m.lot.w){valid=false;break;}
                                var h=Make(m,apron+rise);
                                if(!Fits(h)){valid=false;break;}
                                members.Add(h);
                            }
                            if(!valid)continue;
                            foreach(var h in members){Add(h);added++;}
                            foreach(var pair in used){counts.TryGetValue(pair.Key,out int n);counts[pair.Key]=n+pair.Value;}
                            step=span;break;
                        }
                        at+=step;
                    }
                }
            }

            // Choose a separating line that leaves the rear frontage intact.
            // Every cut retains the seed side, keeping the remaining cell convex.
            static bool Axis(Home h,Vector2[] other,Vector2 preferred,out Vector2 normal,out float low,out float high){
                Vector2 best=default;float score=-1,l=0,r=0;
                void Test(Vector2 n){
                    if(n.sqrMagnitude<.5f)return;
                    float a=Mathf.Max(Vector2.Dot(h.L,n),Vector2.Dot(h.R,n)),b=float.PositiveInfinity;
                    foreach(var p in other)b=Mathf.Min(b,Vector2.Dot(p,n));
                    if(b<a-.001f)return;
                    float quality=Vector2.Dot(n,preferred);
                    if(quality<=score)return;
                    score=quality;best=n;l=a;r=b;
                }
                Test(preferred);Test(h.Away);Test(h.right);Test(-h.right);Test(-h.Away);
                for(int i=0;i<other.Length;i++){
                    var n=Normal((other[(i+1)%other.Length]-other[i]).normalized);
                    Test(n);Test(-n);
                }
                normal=best;low=l;high=r;return score>-.5f;
            }
            static void Exclude(Home h,Vector2[] block){
                if(h.land.Length<3||!PartyOverlap(h.land,block))return;
                var centre=Vector2.zero;foreach(var p in block)centre+=p;
                if(Axis(h,block,(centre/block.Length-h.Rear).normalized,out var n,out _,out float limit))
                    h.land=ClipLand(h.land,n*limit,-n);
                else h.land=Array.Empty<Vector2>();
            }
            static bool Facing(Home h,Home other,out float gap){
                var d=other.Rear-h.Rear;gap=Vector2.Dot(d,h.Away);
                if(!other.housing||Vector2.Dot(h.Away,other.Away)>-.45f||gap<1||
                    Vector2.Dot(-d,other.Away)<1)return false;
                float reach=(h.depth-h.back)+(other.depth-other.back);
                return d.magnitude<=Mathf.Min(55,reach+15)&&
                    Mathf.Abs(Vector2.Dot(d,h.right))<=(h.width+other.width)*.5f+.35f*gap;
            }
            internal void Divide(){
                var active=new List<Home>();
                foreach(var h in homes){
                    if(!h.housing||h.depth<=h.back)continue;
                    float distance=float.PositiveInfinity;
                    var near=new List<Home>(Near(h.Rear,Mathf.Max(65,h.depth-h.back+h.width)));
                    foreach(var other in near){
                        if(!Facing(h,other,out float gap)||gap>=distance)continue;
                        var delta=other.Rear-h.Rear;
                        var side=Normal(delta.normalized)*.15f;
                        var link=new[]{h.Rear-side,other.Rear-side,other.Rear+side,h.Rear+side};
                        if(near.Exists(b=>b!=h&&b!=other&&PartyOverlap(link,b.protectedLand)))continue;
                        bool blocked=false;
                        foreach(var mask in Obstacles(link))if(PartyOverlap(link,mask)){blocked=true;break;}
                        if(!blocked)distance=gap;
                    }
                    bool pocket=!float.IsInfinity(distance);
                    if(pocket)opposed++;
                    float length=pocket?Mathf.Max(h.depth-h.back,distance*.65f):h.depth-h.back;
                    h.land=h.Strip(h.back,h.back+length);
                    // Only widen into a gap bounded by a neighbouring rear edge.
                    if(pocket)foreach(var other in near){
                        if(other==h||!other.housing||Vector2.Dot(h.right,other.right)<.35f)continue;
                        bool right=Vector2.Dot(other.Rear-h.Rear,h.right)>0;
                        var corner=right?h.R:h.L;var adjacent=right?other.L:other.R;
                        if(Vector2.Distance(corner,adjacent)>Mathf.Min(8,h.width))continue;
                        float flare=Mathf.Min(h.width*.6f,length*.55f);
                        h.land[right?2:3]=corner+h.Away*length+h.right*(right?flare:-flare);
                    }
                    foreach(var other in near)if(other!=h)Exclude(h,other.protectedLand);
                    foreach(var mask in Obstacles(h.land.Length>=3?h.land:h.proposal))Exclude(h,mask);
                    foreach(var n in new[]{Vector2.right,Vector2.up}){
                        h.land=ClipLand(h.land,Vector2.zero,n);
                        h.land=ClipLand(h.land,n*plan.rules.Size,-n);
                    }
                    active.Add(h);
                }
                var done=new HashSet<Home>();
                // Establish side ownership before splitting opposing gardens.
                for(int pass=0;pass<3;pass++){
                    done.Clear();
                    foreach(var h in active){
                        foreach(var b in Near(h.Rear,110)){
                            if(!done.Contains(b)||h.land.Length<3||b.land.Length<3)continue;
                            var delta=b.Rear-h.Rear;
                            int priority=Vector2.Dot(h.Away,b.Away)>.5f?0:
                                Mathf.Abs(Vector2.Dot(delta,h.right-b.right))<(h.width+b.width)*.5f?1:2;
                            if(priority!=pass||!PartyOverlap(h.land,b.land))continue;
                            var direction=(h.Away-b.Away).normalized;
                            if(Vector2.Dot(h.Away,b.Away)>.5f){
                                direction=(h.right+b.right).normalized;
                                if(Vector2.Dot(direction,delta)<0)direction=-direction;
                            }
                            if(!Axis(h,new[]{b.L,b.R},direction,out var n,out float lo,out float hi)){
                                h.land=Array.Empty<Vector2>();break;
                            }
                            var mid=n*((lo+hi)*.5f);
                            h.land=ClipLand(h.land,mid,-n);b.land=ClipLand(b.land,mid,n);
                        }
                        done.Add(h);
                    }
                }
                done.Clear();
                foreach(var h in active){
                    if(!HasWidth(h.land)||Area2(h.land)<h.width*2){empty++;h.land=null;continue;}
                    foreach(var b in Near(h.Rear,110))if(done.Contains(b)){
                        foreach(var a in Edges(h.land))foreach(var e in Edges(b.land)){
                            var dir=(a.b-a.a).normalized;
                            if(Mathf.Abs(Cross2(dir,e.a-a.a))>.005f||Mathf.Abs(Cross2(dir,e.b-a.a))>.005f)continue;
                            float x=Vector2.Dot(e.a-a.a,dir),y=Vector2.Dot(e.b-a.a,dir);
                            float l=Mathf.Max(0,Mathf.Min(x,y)),r=Mathf.Min((a.b-a.a).magnitude,Mathf.Max(x,y));
                            if(r-l>.05f)shared.Add((a.a+dir*l,a.a+dir*r));
                        }
                    }
                    done.Add(h);
                }
            }
        }
    }

    internal sealed partial class TownshipPanel
    {
        [NonSerialized] bool experimentOpen;
        float parcelZoom=1;
        Vector2 parcelFocus=Vector2.one*.5f;
        bool showRoads=true,showBodies=true,showProposals,showParcels=true,showShared=true;
        TownshipBake parcelSource;
        TownshipPlanner.ParcelStudy parcels;
        int packing=1;
        void DrawExperiment(){
            if(!plan||!baked||baked.plan!=plan||baked.rows==null||baked.settings==null||baked.settings.catalogue==null){
                EditorGUILayout.HelpBox("Open a building mockup with published Workshop rows.",MessageType.Info);return;
            }
            using(new EditorGUILayout.VerticalScope(GUILayout.Width(230))){
                GUILayout.Label("Garden Parcel V1",EditorStyles.boldLabel);
                int mode=GUILayout.Toolbar(packing,new[]{"Original","Experimental"});
                if(mode!=packing||parcelSource!=baked){packing=mode;parcels=null;parcelSource=baked;}
                showRoads=GUILayout.Toggle(showRoads,"Roads");
                showBodies=GUILayout.Toggle(showBodies,"Buildings, frontage and entrance");
                showProposals=GUILayout.Toggle(showProposals,"Original garden outlines");
                showParcels=GUILayout.Toggle(showParcels,"Final garden parcels");
                showShared=GUILayout.Toggle(showShared,"Shared fences");
                if(GUILayout.Button("Fit map")){parcelZoom=1;parcelFocus=Vector2.one*.5f;}
                if(GUILayout.Button("Refresh preview"))parcels=null;
                if(parcels==null){
                    var study=new TownshipPlanner.ParcelStudy(plan);
                    study.Pack(baked,packing==1);study.Divide();parcels=study;
                }
                GUILayout.Label($"{parcels.added} infill homes   /   {parcels.opposed} facing gardens");
                GUILayout.Label($"{parcels.empty} unresolved gardens");
                GUILayout.Label("Wheel to zoom · Drag to pan",EditorStyles.miniLabel);
            }
            var area=GUILayoutUtility.GetRect(1,10000,1,10000,GUILayout.ExpandWidth(true),GUILayout.ExpandHeight(true));
            float size=Mathf.Min(area.width,area.height);
            if(size<2)return;
            var box=new Rect(area.center-Vector2.one*size*.5f,Vector2.one*size);
            var e=Event.current;
            if(box.Contains(e.mousePosition)){
                if(e.type==EventType.ScrollWheel){
                    float old=parcelZoom;
                    parcelZoom=Mathf.Clamp(old*Mathf.Pow(1.15f,-e.delta.y),1,32);
                    var mouse=(e.mousePosition-box.center)/size;
                    parcelFocus+=new Vector2(mouse.x,-mouse.y)*(1/old-1/parcelZoom);e.Use();
                }else if(e.type==EventType.MouseDrag&&e.button==0){
                    parcelFocus+=new Vector2(-e.delta.x,e.delta.y)/(size*parcelZoom);e.Use();
                }
                if(e.type==EventType.Used&&EditorWindow.focusedWindow)EditorWindow.focusedWindow.Repaint();
            }
            if(e.type!=EventType.Repaint)return;
            float half=.5f/parcelZoom;
            parcelFocus=new Vector2(Mathf.Clamp(parcelFocus.x,half,1-half),Mathf.Clamp(parcelFocus.y,half,1-half));
            float scale=size*parcelZoom/plan.rules.Size;
            Vector3 XY(Vector2 p){
                var d=p-parcelFocus*plan.rules.Size;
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
                if(showRoads)foreach(var route in plan.routes){
                    Handles.color=Color.Lerp(Palette[(int)route.use],Color.gray,.55f);
                    Handles.DrawAAPolyLine(Mathf.Max(2,scale*Asphalt(plan.rules,route.use)),Array.ConvertAll(route.points,XY));
                }
                void Outline(Vector2[] shape,Color color){
                    Handles.color=color;
                    for(int i=0;i<shape.Length;i++)Handles.DrawAAPolyLine(1.8f,XY(shape[i]),XY(shape[(i+1)%shape.Length]));
                }
                int index=0;
                foreach(var h in parcels.homes){
                    index++;
                    if(showParcels&&h.land!=null){
                        Handles.color=Color.HSVToRGB((index*.618034f)%1,.5f,.74f);
                        Handles.DrawAAConvexPolygon(Array.ConvertAll(h.land,XY));
                    }
                    if(showBodies){
                        Handles.DrawSolidRectangleWithOutline(Array.ConvertAll(h.body,XY),new Color(.74f,.64f,.55f),Color.black);
                        Handles.color=Color.white;
                        var halfSpan=h.right*h.width*.5f;
                        Handles.DrawAAPolyLine(2,XY(h.front-halfSpan),XY(h.front+halfSpan));
                        Handles.color=Color.cyan;Handles.DrawAAPolyLine(2,XY(h.gate),XY(h.door));
                        var pt=XY(h.door);EditorGUI.DrawRect(new Rect(pt.x-2,pt.y-2,4,4),Color.cyan);
                    }
                }
                if(showProposals)foreach(var h in parcels.homes)if(h.housing)Outline(h.proposal,new Color(1,.55f,.2f));
                if(showShared){
                    Handles.color=Color.yellow;
                    foreach(var edge in parcels.shared)Handles.DrawAAPolyLine(3,XY(edge.a),XY(edge.b));
                }
            }finally{Handles.color=oldColor;Handles.EndGUI();GUI.EndGroup();}
        }
    }
}

