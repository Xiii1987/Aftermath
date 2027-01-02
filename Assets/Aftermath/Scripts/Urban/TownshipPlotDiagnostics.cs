using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace Aftermath.Prototype
{
    public sealed partial class TownshipStream
    {
        [HideInInspector] public TownshipPayload.PlotDiagnostic[] plotDiagnostics;
        internal bool HasPlotDiagnostics=>sites!=null&&sites.Length>0&&plotDiagnostics!=null&&plotDiagnostics.Length==sites.Length;
        internal bool HasExpandedPlotDiagnostics=>HasPlotDiagnostics&&System.Array.Exists(plotDiagnostics,p=>p.expanded!=null&&p.expanded.Count>0||p.fill!=null&&p.fill.Count>0);
        internal bool ShowOriginalPlots {get;private set;}
        internal bool ShowProposedPlots {get;private set;}
        internal bool ShowExpandedPlots {get;private set;}
        internal bool ShowPlotOwnership {get;private set;}
        readonly Material[] stageMaterials=new Material[7];
        GUIStyle plotLabel;
        // Ownership and overlap fills sit beneath the lines. Blue is wider than
        // yellow; red is dashed above both, keeping coincident stages legible.
        static readonly string[] stageNames={"Original plots","Proposed expansion","Plot ownership","Plot overlap","Expanded candidates","Expanded outlines","Final infill candidates"};
        static readonly int[] stageQueues={3999,4001,3997,3998,3995,3998,3996};
        static readonly float[] stageWidths={4.5f,1.5f,0,0,0,6.5f,0};
        IEnumerator ApplyPlotStages(int id,GameObject root,TownshipPool.Lease lease){
            if(!HasPlotDiagnostics||(!ShowOriginalPlots&&!ShowProposedPlots&&!ShowPlotOwnership&&!ShowExpandedPlots&&lease.plotStages==null))yield break;
            if(lease.plotStages==null)lease.plotStages=new Renderer[7];
            for(int stage=0;stage<7;stage++){
                bool show=stage==0?ShowOriginalPlots:stage==1?ShowProposedPlots:stage<4?ShowPlotOwnership:ShowExpandedPlots&&HasExpandedPlotDiagnostics;
                if(show&&!lease.plotStages[stage]){
                    var steps=BuildPlotStage(id,root,lease,stage);
                    while(steps.MoveNext())yield return null;
                }
                if(lease.plotStages[stage])lease.plotStages[stage].enabled=show;
                yield return null;
            }
        }
        IEnumerator BuildPlotStage(int id,GameObject root,TownshipPool.Lease lease,int stage){
            var town=game?game.CurrentTown:null;
            if(town==null)yield break;
            IndexDebugSites();
            if(!debugSites.TryGetValue(id,out var ids))yield break;
            var vertices=new List<Vector3>();var data=new List<Vector4>();var dash=new List<Vector2>();
            var colors=new List<Color>();var indices=new List<int>();
            Vector3 Point(Vector2 p)=>root.transform.InverseTransformPoint(WorldPlane.ToWorld(p)+Vector3.up*.05f);
            void Line(Vector2[] loop,Color color,float phase,bool closed=true){
                if(loop==null)return;
                float distance=phase;
                for(int j=0;j<loop.Length-(closed?0:1);j++){
                    var start=Point(loop[j]);var end=Point(loop[(j+1)%loop.Length]);
                    float length=(end-start).magnitude;
                    if(length<.00001f)continue;
                    var direction=(end-start)/length;int v=vertices.Count;
                    vertices.Add(start);vertices.Add(start);vertices.Add(end);vertices.Add(end);
                    var left=new Vector4(direction.x,direction.y,direction.z,-1);
                    var right=new Vector4(direction.x,direction.y,direction.z,1);
                    data.Add(left);data.Add(right);data.Add(right);data.Add(left);
                    dash.Add(new Vector2(distance,0));dash.Add(new Vector2(distance,0));
                    distance+=length;
                    dash.Add(new Vector2(distance,0));dash.Add(new Vector2(distance,0));
                    for(int k=0;k<4;k++)colors.Add(color);
                    indices.Add(v);indices.Add(v+1);indices.Add(v+2);indices.Add(v);indices.Add(v+2);indices.Add(v+3);
                }
            }
            void Fill(Vector2[] loop,Color color){
                var tris=TownshipPayload.DebugTriangles(loop);
                if(tris.Length==0)return;
                int v=vertices.Count;
                foreach(var p in loop){vertices.Add(Point(p));colors.Add(color);data.Add(Vector4.zero);dash.Add(Vector2.zero);}
                foreach(int tri in tris)indices.Add(v+tri);
            }
            foreach(int i in ids){
                var record=plotDiagnostics[i];
                if(stage==0)Line(record.original,new Color(.05f,.45f,1,1),0);
                else if(stage==1){
                    for(int j=0;j<record.proposed.Count;j++)
                        Line(record.proposed[j].points,new Color(1,.08f,.08f,.85f),Mathf.Repeat(j*.31f,1));
                }else if(stage==2){
                    var color=Color.HSVToRGB(Mathf.Repeat(i*.618034f,1),.7f,.95f);color.a=.30f;
                    Fill(town.buildings[i].plotOutline,color);
                }else if(stage==3)foreach(var overlap in record.overlaps)Fill(overlap.points,new Color(1,0,1,.88f));
                else if(stage==4&&record.expanded!=null){
                    var color=Color.HSVToRGB(Mathf.Repeat(i*.618034f,1),.7f,.95f);color.a=.24f;
                    foreach(var candidate in record.expanded)Fill(candidate.points,color);
                }else if(stage==5&&record.expandedEdges!=null){
                    foreach(var edge in record.expandedEdges)Line(edge.points,new Color(1,.48f,.02f,1),0,false);
                }else if(stage==6&&record.fill!=null){
                    foreach(var area in record.fill)Fill(area.points,new Color(1,.08f,.08f,.28f));
                }
                yield return null;
            }
            if(vertices.Count==0)yield break;
            if(!stageMaterials[stage]){
                var shader=Resources.Load<Shader>("AftermathPlotDebugStages");
                if(!shader){Debug.LogWarning("Plot stage diagnostics shader missing.");yield break;}
                var material=new Material(shader){name=stageNames[stage],renderQueue=stageQueues[stage]};
                material.SetFloat("_Width",stageWidths[stage]);
                material.SetFloat("_Dashes",stage==1?1:0);
                stageMaterials[stage]=material;shared.Add(material);
            }
            var mesh=new Mesh{name=stageNames[stage],indexFormat=IndexFormat.UInt32};
            mesh.SetVertices(vertices);mesh.SetColors(colors);mesh.SetUVs(0,data);mesh.SetUVs(1,dash);
            mesh.SetTriangles(indices,0);mesh.UploadMeshData(true);lease.owned.Add(mesh);
            var node=Node(stageNames[stage]+" diagnostics",root.transform,Vector3.zero);
            node.gameObject.AddComponent<MeshFilter>().sharedMesh=mesh;
            var renderer=node.gameObject.AddComponent<MeshRenderer>();
            renderer.sharedMaterial=stageMaterials[stage];renderer.shadowCastingMode=ShadowCastingMode.Off;
            renderer.receiveShadows=false;
            lease.plotStages[stage]=renderer;
        }
        internal void DrawPlotLabels(Camera camera){
            if((!ShowPlotOwnership&&!ShowExpandedPlots)||!HasPlotDiagnostics||!camera||!camera.orthographic||
                camera.pixelHeight/(2*camera.orthographicSize)<6)return;
            if(plotLabel==null){
                plotLabel=new GUIStyle(GUI.skin.label){alignment=TextAnchor.MiddleCenter,fontSize=11,fontStyle=FontStyle.Bold};
                plotLabel.normal.textColor=Color.white;
            }
            IndexDebugSites();
            foreach(var entry in live){
                if(!debugSites.TryGetValue(entry.Key,out var ids))continue;
                foreach(int i in ids){
                    var record=plotDiagnostics[i];
                    if(record.original==null||record.original.Length==0)continue;
                    Vector2 center=Vector2.zero;
                    foreach(var p in record.original)center+=p;
                    center/=record.original.Length;
                    var screen=camera.WorldToScreenPoint(WorldPlane.ToWorld(center));
                    if(screen.z<=0||screen.x<0||screen.x>Screen.width||screen.y<0||screen.y>Screen.height)continue;
                    var rect=new Rect(screen.x-36,Screen.height-screen.y-9,72,18);
                    var previous=GUI.color;
                    GUI.color=new Color(0,0,0,.7f);GUI.DrawTexture(rect,Texture2D.whiteTexture);
                    GUI.color=Color.white;GUI.Label(rect,$"R{record.row}/P{record.member}",plotLabel);
                    GUI.color=previous;
                }
            }
        }
    }
}
