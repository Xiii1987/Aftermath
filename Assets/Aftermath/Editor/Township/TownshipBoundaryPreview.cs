using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

namespace Aftermath.Prototype.Editor
{
    internal sealed partial class TownshipPanel
    {
        TownshipPlanner.LabSettings lab;
        List<TownshipPlanner.LabPlot> labPlots;
        TownshipBake labBake;
        TownshipSettings labTown;
        string labInputs,labError;
        bool labFenceGroups=true,labOriginal,labGroups,labRear,labSide,labGaps,labFills,labFinal=true,labNotes=true;
        int labRevision;
        double labCheck;
        string LabKey=>PrefKey+".BoundaryLab.V1";
        int LabRevision(){
            unchecked{
                int hash=EditorUtility.GetDirtyCount(baked)*31+EditorUtility.GetDirtyCount(plan);
                var seen=new HashSet<UnityEngine.Object>();
                foreach(var row in baked.rows){
                    hash=hash*31+row.origin.GetHashCode();
                    hash=hash*31+row.right.GetHashCode();
                    hash=hash*31+row.route;
                    hash=hash*31+row.gap;
                    hash=hash*31+row.firstMirrored.GetHashCode();
                    hash=hash*31+row.pair.GetHashCode();
                    if(row.apron!=null)foreach(float a in row.apron)hash=hash*31+a.GetHashCode();
                    for(int m=0;m<row.count;m++){
                        var t=row.At(m);
                        hash=hash*31+(t?t.GetEntityId().GetHashCode():0);
                        if(!t||!seen.Add(t))continue;
                        hash=hash*31+EditorUtility.GetDirtyCount(t);
                        if(t.visualPrefab)hash=hash*31+EditorUtility.GetDirtyCount(t.visualPrefab);
                    }
                }
                foreach(var route in plan.routes)foreach(var p in route.points)hash=hash*31+p.GetHashCode();
                return hash;
            }
        }
        void EnsureBoundarySettings(){
            if(lab!=null&&labTown==settings)return;
            labTown=settings;labPlots=null;
            lab=new TownshipPlanner.LabSettings();
            if(string.IsNullOrEmpty(settings.boundarySettings)){
                // Migrate the existing tuned Lab preferences once per town.
                JsonUtility.FromJsonOverwrite(EditorPrefs.GetString(LabKey,"{}"),lab);
                lab.rear=12;
                StoreBoundarySettings();
            }else JsonUtility.FromJsonOverwrite(settings.boundarySettings,lab);
        }
        void StoreBoundarySettings(){
            settings.boundarySettings=JsonUtility.ToJson(lab);
            EditorPrefs.SetString(LabKey,settings.boundarySettings);
            Remember();
        }
        bool BoundarySettingsChanged()=>baked&&(TownshipPlanner.ExpandProductionGardens
            ?baked.authoredGardens||baked.boundarySettings!=settings.boundarySettings
            :!baked.authoredGardens);
        void BoundaryControls(){
            EnsureBoundarySettings();
            EditorGUI.BeginChangeCheck();
            lab.rear=EditorGUILayout.Slider("Rear search (m)",lab.rear,0,40);
            lab.side=EditorGUILayout.Slider("Side search (m)",lab.side,0,40);
            lab.alignment=EditorGUILayout.Slider("Row alignment (°)",lab.alignment,0,45);
            lab.strength=EditorGUILayout.Slider("Row priority strength",lab.strength,0,4);
            lab.snap=EditorGUILayout.Slider("Junction snap (m)",lab.snap,0,2);
            lab.gap=EditorGUILayout.Slider("Gap fill limit (m²)",lab.gap,0,20);
            lab.infill=EditorGUILayout.Slider("Final Infill Width (m)",lab.infill,0,2);
            bool changed=EditorGUI.EndChangeCheck();
            if(GUILayout.Button("Reset to Defaults")){lab=new TownshipPlanner.LabSettings();changed=true;}
            if(changed)StoreBoundarySettings();
            if(!baked||!plan||baked.plan!=plan||baked.rows==null||baked.rows.Length==0||plan.routes==null){
                labPlots=null;
                EditorGUILayout.HelpBox("Open a town with a building mockup to inspect its Workshop plots.",MessageType.Info);
                return;
            }
            if(!TownshipPlanner.ExpandProductionGardens)
                EditorGUILayout.HelpBox("Expansion is preview only. Production uses authored Workshop boundaries."+
                    (baked.authoredGardens?"":" Update the building mockup to remove previous expansions."),MessageType.Info);
            else if(BoundarySettingsChanged())EditorGUILayout.HelpBox("Boundary settings differ from the baked mockup. Update Mockup in Buildings to apply them.",MessageType.Warning);
            else GUILayout.Label("Boundary settings match the building mockup.",EditorStyles.miniLabel);
            if(labBake!=baked)labPlots=null;
            if(labPlots!=null&&EditorApplication.timeSinceStartup>=labCheck){
                labCheck=EditorApplication.timeSinceStartup+1;
                if(labRevision!=LabRevision())labPlots=null;
            }
            if(GUILayout.Button("Recalculate Boundaries",GUILayout.Height(30))){
                labPlots=null;labError=null;
                try{
                    var rules=plan.rules;
                    labRevision=LabRevision();
                    labPlots=TownshipPlanner.PreviewBoundaries(baked.rows,TownshipPlanner.BoundaryRoads(plan.routes,rules),
                        rules.Size,rules.plotBuffer,lab);
                    labInputs=JsonUtility.ToJson(lab);labBake=baked;
                    EditorWindow.focusedWindow?.Repaint();
                }catch(Exception ex){labError=ex.Message;Debug.LogException(ex);}
            }
            if(labError!=null)EditorGUILayout.HelpBox(labError,MessageType.Error);
            if(labPlots==null||labInputs!=JsonUtility.ToJson(lab))
                EditorGUILayout.HelpBox("Boundary preview out of date. Recalculate to refresh.",MessageType.Warning);
            else GUILayout.Label($"{labPlots.Count} properties • {labPlots.FindAll(p=>p.gaps.Count>0).Count} with side gaps");
            labOriginal=GUILayout.Toggle(labOriginal,"Workshop plots (blue)");
            labFenceGroups=GUILayout.Toggle(labFenceGroups,"Fence groups · Rear gold / Left blue / Right purple");
            labGroups=GUILayout.Toggle(labGroups,"Street groups / homes / weight");
            labRear=GUILayout.Toggle(labRear,"Resolved depth (cyan)");
            labSide=GUILayout.Toggle(labSide,"Side candidates (orange)");
            labGaps=GUILayout.Toggle(labGaps,"Remaining side gaps (magenta)");
            labFills=GUILayout.Toggle(labFills,"Fill Candidates — Red Checkerboard");
            labFinal=GUILayout.Toggle(labFinal,"Final ownership (yellow)");
            labNotes=GUILayout.Toggle(labNotes,"Plot IDs and warnings");
            GUILayout.Label("Zoom in and hover a plot for its constraints.",EditorStyles.miniLabel);
        }
        void DrawBoundaryLab(Rect bounds,Func<Vector2,Vector2> screen){
            if(labPlots==null||labBake!=baked)return;
            var old=Handles.color;
            var points=new Vector3[2];
            void Loop(Vector2[] loop,Color colour){
                Handles.color=colour;
                for(int i=0;i<loop.Length;i++){
                    points[0]=screen(loop[i]);points[1]=screen(loop[(i+1)%loop.Length]);
                    Handles.DrawAAPolyLine(1.6f,points);
                }
            }
            void Hatch(Vector2[] polygon){
                if(polygon.Length<3)return;
                var vertices=Array.ConvertAll(polygon,p=>screen(p));
                Handles.color=new Color(1,.08f,.08f,.12f);
                Handles.DrawAAConvexPolygon(Array.ConvertAll(vertices,p=>(Vector3)p));
                Handles.color=new Color(1,.12f,.12f,.65f);
                // Screen-space crosshatching clipped to the actual convex
                // polygon. No bounding-box texture or filled finger outside it.
                foreach(var n in new[]{new Vector2(1,1).normalized,new Vector2(1,-1).normalized}){
                    var d=new Vector2(-n.y,n.x);
                    float low=float.PositiveInfinity,high=float.NegativeInfinity;
                    foreach(var p in vertices){float t=Vector2.Dot(p,n);low=Mathf.Min(low,t);high=Mathf.Max(high,t);}
                    float step=Mathf.Max(6,(high-low)/160);
                    for(float station=high-low<step?(low+high)*.5f:Mathf.Ceil(low/step)*step;station<high;station+=step){
                        float a=float.PositiveInfinity,b=float.NegativeInfinity;
                        for(int i=0;i<vertices.Length;i++){
                            var u=vertices[i];var v=vertices[(i+1)%vertices.Length];
                            float du=Vector2.Dot(u,n)-station,dv=Vector2.Dot(v,n)-station;
                            if((du<0&&dv<0)||(du>0&&dv>0)||Mathf.Abs(du-dv)<.0001f)continue;
                            float t=Vector2.Dot(Vector2.Lerp(u,v,du/(du-dv)),d);
                            a=Mathf.Min(a,t);b=Mathf.Max(b,t);
                        }
                        if(b>a){
                            points[0]=n*station+d*a;points[1]=n*station+d*b;
                            Handles.DrawAAPolyLine(1.4f,points);
                        }
                    }
                }
            }
            bool OverCandidate(Vector2[] polygon,Vector2 point){
                float sign=0;
                for(int i=0;i<polygon.Length;i++){
                    var a=screen(polygon[i]);var d=screen(polygon[(i+1)%polygon.Length])-a;var p=point-a;
                    float cross=d.x*p.y-d.y*p.x;
                    if(Mathf.Abs(cross)<.001f)continue;
                    if(sign*cross<0)return false;
                    sign=cross;
                }
                return sign!=0;
            }
            string hint=null,fillHint=null;
            foreach(var plot in labPlots){
                var centre=screen((plot.original[0]+plot.original[2])*.5f);
                float padding=110*bounds.width*zoom/Size;
                if(centre.x< -padding||centre.y< -padding||centre.x>bounds.width+padding||centre.y>bounds.height+padding)continue;
                if(labOriginal)Loop(plot.original,new Color(.15f,.5f,1));
                if(labGroups)Loop(plot.original,Color.HSVToRGB(Mathf.Repeat(plot.group*.618034f,1),.65f,1));
                if(labRear)Loop(plot.depth,Color.cyan);
                if(labSide)foreach(var cell in plot.sides)Loop(cell,new Color(1,.45f,0));
                if(labGaps)foreach(var cell in plot.gaps)Loop(cell,Color.magenta);
                if(labFills)for(int i=0;i<plot.fills.Count;i++){
                    var cell=plot.fills[i];Hatch(cell);
                    if(OverCandidate(cell,Event.current.mousePosition))fillHint=plot.fillNotes[i];
                }
                if(labFinal)Loop(plot.final,Color.yellow);
                if(labFenceGroups)foreach(var fence in plot.fences){
                    Handles.color=Aftermath.BuildingWorkshop.Editor.WorkshopWindow.FenceColour(fence.group);
                    points[0]=screen(fence.a);points[1]=screen(fence.b);
                    Handles.DrawAAPolyLine(3,points);
                }
                string id=$"R{plot.row}/P{plot.member}";
                bool warning=plot.reason.Contains("constrained")||plot.gaps.Count>0;
                if(labNotes&&warning)EditorGUI.DrawRect(new Rect(centre.x-2,centre.y-2,4,4),new Color(1,.3f,.1f));
                if((labGroups||labNotes)&&zoom*bounds.width/Size>=8){
                    GUI.Label(new Rect(centre.x-26,centre.y+3,130,20),labGroups?
                        $"G{plot.group} · {plot.homes} · ×{plot.weight:0.#}":id,EditorStyles.whiteMiniLabel);
                }
                if(Vector2.Distance(centre,Event.current.mousePosition)<18)
                    hint=$"{id}   {plot.reason}   {plot.gaps.Count} remaining side regions, {plot.fills.Count} infill candidates";
            }
            Handles.color=old;
            if(fillHint!=null)hint=fillHint;
            if(hint!=null){
                var rect=new Rect(6,6,bounds.width-12,36);
                EditorGUI.DrawRect(rect,new Color(0,0,0,.85f));GUI.Label(rect,hint,EditorStyles.whiteLabel);
            }
        }
    }
}
