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
        string labInputs,labError;
        bool labFenceGroups=true,labOriginal,labGroups,labRear,labSide,labGaps,labFinal=true,labNotes=true;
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
        void BoundaryControls(){
            if(lab==null)lab=JsonUtility.FromJson<TownshipPlanner.LabSettings>(
                EditorPrefs.GetString(LabKey,JsonUtility.ToJson(new TownshipPlanner.LabSettings())));
            EditorGUI.BeginChangeCheck();
            lab.rear=EditorGUILayout.Slider("Rear search (m)",lab.rear,0,40);
            lab.side=EditorGUILayout.Slider("Side search (m)",lab.side,0,40);
            lab.alignment=EditorGUILayout.Slider("Row alignment (°)",lab.alignment,0,45);
            lab.strength=EditorGUILayout.Slider("Row priority strength",lab.strength,0,4);
            lab.snap=EditorGUILayout.Slider("Junction snap (m)",lab.snap,0,2);
            lab.gap=EditorGUILayout.Slider("Gap fill limit (m²)",lab.gap,0,20);
            bool changed=EditorGUI.EndChangeCheck();
            if(GUILayout.Button("Reset to Defaults")){lab=new TownshipPlanner.LabSettings();changed=true;}
            if(changed)EditorPrefs.SetString(LabKey,JsonUtility.ToJson(lab));
            if(!baked||!plan||baked.plan!=plan||baked.rows==null||baked.rows.Length==0||plan.routes==null){
                labPlots=null;
                EditorGUILayout.HelpBox("Open a town with a building mockup to inspect its Workshop plots.",MessageType.Info);
                return;
            }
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
            string hint=null;
            foreach(var plot in labPlots){
                var centre=screen((plot.original[0]+plot.original[2])*.5f);
                float padding=110*bounds.width*zoom/Size;
                if(centre.x< -padding||centre.y< -padding||centre.x>bounds.width+padding||centre.y>bounds.height+padding)continue;
                if(labOriginal)Loop(plot.original,new Color(.15f,.5f,1));
                if(labGroups)Loop(plot.original,Color.HSVToRGB(Mathf.Repeat(plot.group*.618034f,1),.65f,1));
                if(labRear)Loop(plot.depth,Color.cyan);
                if(labSide)foreach(var cell in plot.sides)Loop(cell,new Color(1,.45f,0));
                if(labFinal)Loop(plot.final,Color.yellow);
                if(labGaps)foreach(var cell in plot.gaps)Loop(cell,Color.magenta);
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
                    hint=$"{id}   {plot.reason}   {plot.gaps.Count} remaining side regions";
            }
            Handles.color=old;
            if(hint!=null){
                var rect=new Rect(6,6,bounds.width-12,36);
                EditorGUI.DrawRect(rect,new Color(0,0,0,.85f));GUI.Label(rect,hint,EditorStyles.whiteLabel);
            }
        }
    }
}
