using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using Aftermath.Buildings;
using Aftermath.BuildingWorkshop;

namespace Aftermath.Prototype.Editor
{
    public sealed partial class UrbanWorldBuilder
    {
        readonly List<BuildingTemplate> library=new List<BuildingTemplate>();
        readonly Dictionary<BuildingTemplate,WorkshopDesign> designs=new Dictionary<BuildingTemplate,WorkshopDesign>();
        bool weightsReady;
        internal void InvalidateWeights()=>weightsReady=false;
        void ReadWeights(){
            library.Clear();
            designs.Clear();
            foreach(string guid in AssetDatabase.FindAssets("t:WorkshopDesign")){
                var d=AssetDatabase.LoadAssetAtPath<WorkshopDesign>(AssetDatabase.GUIDToAssetPath(guid));
                if(d&&d.worldTemplate&&d.worldTemplate.visualPrefab==d.lastBakedPrefab)designs[d.worldTemplate]=d;
            }
            foreach(string guid in AssetDatabase.FindAssets("t:BuildingTemplate")){
                var t=AssetDatabase.LoadAssetAtPath<BuildingTemplate>(AssetDatabase.GUIDToAssetPath(guid));
                if(!t||Aftermath.Buildings.Editor.StarterBuildings.Retired(t)||!UrbanBuildingVisuals.ValidPrefab(t))continue;
                // Include disabled templates so the user can restore them after generation.
                if(t.placementWeight>0&&!DesignerPlotPacker.IsSpawnable(t))continue;
                library.Add(t);
            }
            library.Sort((a,b)=>string.CompareOrdinal(AssetDatabase.GetAssetPath(a),AssetDatabase.GetAssetPath(b)));
            weightsReady=true;
        }
        static int Weight(BuildingTemplate t)=>Mathf.Clamp(t.placementWeight,0,100000);
        static Color Swatch(int i)=>Color.HSVToRGB(Mathf.Repeat(.48f+i*.618034f,1),.65f,.87f);
        void DrawWeights(){
            EditorGUILayout.LabelField("Spawn weights",EditorStyles.boldLabel);
            EditorGUILayout.HelpBox("Base shares within each category. Plot fit, zoning and terrace rows affect final counts. Zero disables a building.",MessageType.Info);
            if(GUILayout.Button("Refresh published weights")||!weightsReady)ReadWeights();
            foreach(BuildingCategory category in System.Enum.GetValues(typeof(BuildingCategory))){
                var group=library.FindAll(t=>t&&t.category==category);
                if(group.Count==0)continue;
                long total=0;
                foreach(var t in group)total+=Weight(t);
                EditorGUILayout.LabelField(category==BuildingCategory.Shop?"Commercial (shops)":category.ToString(),EditorStyles.boldLabel);
                Rect bar=GUILayoutUtility.GetRect(10,22,GUILayout.ExpandWidth(true));
                EditorGUI.DrawRect(bar,new Color(.12f,.12f,.12f));
                float left=bar.x;
                var labelStyle=new GUIStyle(EditorStyles.boldLabel){alignment=TextAnchor.MiddleCenter,clipping=TextClipping.Clip};
                for(int i=0;i<group.Count;i++){
                    var t=group[i];
                    float share=total==0?0:Weight(t)/(float)total;
                    string label=t.displayName+"  "+share.ToString("P1");
                    var segment=new Rect(left,bar.y,bar.width*share,bar.height);
                    if(share>0){
                        var colour=Swatch(i);
                        EditorGUI.DrawRect(segment,colour);
                        // Compare WCAG relative luminance against the black/white crossover.
                        var linear=colour.linear;
                        float luminance=.2126f*linear.r+.7152f*linear.g+.0722f*linear.b;
                        labelStyle.normal.textColor=luminance>.179f?Color.black:Color.white;
                        string shortLabel=share.ToString("P1");
                        string visible=segment.width>labelStyle.CalcSize(new GUIContent(label)).x+4?label:
                            segment.width>labelStyle.CalcSize(new GUIContent(shortLabel)).x+4?shortLabel:"";
                        GUI.Label(segment,new GUIContent(visible,label),labelStyle);
                        left=segment.xMax;
                    }
                    using(new EditorGUILayout.HorizontalScope()){
                        EditorGUI.DrawRect(GUILayoutUtility.GetRect(14,14,GUILayout.Width(14)),Swatch(i));
                        if(GUILayout.Button(t.displayName,EditorStyles.linkLabel))Selection.activeObject=t;
                        GUILayout.Label(share.ToString("P1"),GUILayout.Width(64));
                        int quick=Mathf.Clamp(t.placementWeight,0,100);
                        int moved=Mathf.RoundToInt(GUILayout.HorizontalSlider(quick,0,100,GUILayout.MinWidth(60),GUILayout.MaxWidth(150)));
                        int value=Mathf.Clamp(EditorGUILayout.IntField(moved==quick?t.placementWeight:moved,GUILayout.Width(68)),0,100000);
                        if(value!=t.placementWeight){
                            Undo.RecordObject(t,"Change spawn weight");
                            t.placementWeight=value;
                            EditorUtility.SetDirty(t);
                            if(designs.TryGetValue(t,out var d)&&d){
                                Undo.RecordObject(d,"Change spawn weight");
                                d.placementWeight=value;
                                EditorUtility.SetDirty(d);
                                host.SyncWeight(d,value);
                            }
                            Repaint();
                        }
                    }
                }
            }
        }
    }
}
