using System;
using System.Collections.Generic;
using Aftermath.Buildings;
using UnityEditor;
using UnityEngine;

namespace Aftermath.BuildingWorkshop.Editor
{
    // Project-wide authoring data. Bakes retain resolved templates, never editor assets.
    internal sealed class WorkshopGroups : ScriptableObject
    {
        [Serializable] internal sealed class Group
        {
            public string title="New group";
            public float weight=1;
            public List<GameObject> members=new List<GameObject>();
            internal bool Includes(BuildingTemplate t)=>t && t.visualPrefab && members.Contains(t.visualPrefab);
        }
        public List<Group> groups=new List<Group>();
        const string Path=WorkshopAssets.Root+"/BuildingGroups.asset";
        internal static WorkshopGroups Load()=>AssetDatabase.LoadAssetAtPath<WorkshopGroups>(Path);
        internal static WorkshopGroups Open(){
            var data=Load();
            if(data)return data;
            WorkshopAssets.Folder(WorkshopAssets.Root);
            data=CreateInstance<WorkshopGroups>();
            AssetDatabase.CreateAsset(data,Path);
            return data;
        }
        internal Group Choose(int seed,Predicate<Group> eligible){
            float total=0;
            foreach(var g in groups)if(g.weight>0&&eligible(g))total+=g.weight;
            if(total<=0)return null;
            double roll=new System.Random(seed).NextDouble()*total;
            foreach(var g in groups)if(g.weight>0&&eligible(g)&&(roll-=g.weight)<0)return g;
            return null;
        }
    }

    public sealed partial class WorkshopWindow
    {
        WorkshopGroups groupsPage;
        int groupIndex;
        Vector2 groupScroll;
        void DrawGroups(){
            var db=groupsPage;
            void Edit(Action apply){
                Undo.RegisterCompleteObjectUndo(db,"Edit building groups");
                apply();EditorUtility.SetDirty(db);AssetDatabase.SaveAssetIfDirty(db);Repaint();
            }
            using(new EditorGUILayout.HorizontalScope()){
                if(GUILayout.Button("Back to Workshop")){groupsPage=null;return;}
                if(GUILayout.Button("+ New group"))Edit(()=>{
                    groupIndex=db.groups.Count;
                    db.groups.Add(new WorkshopGroups.Group{title="Group "+(groupIndex+1)});
                });
                if(GUILayout.Button("Refresh buildings"))RefreshAssets();
            }
            EditorGUILayout.HelpBox("Residential streets favour one group on both sides. Weights are relative. Ungrouped homes can fill gaps. Rebuild Township to apply changes.",MessageType.Info);
            if(db.groups.Count==0)return;
            groupIndex=EditorGUILayout.Popup(Mathf.Clamp(groupIndex,0,db.groups.Count-1),db.groups.ConvertAll(g=>g.title).ToArray());
            var group=db.groups[groupIndex];
            var title=EditorGUILayout.DelayedTextField("Group name",group.title).Trim();
            if(title.Length>0&&title!=group.title)Edit(()=>group.title=title);
            float weight=Mathf.Max(0,EditorGUILayout.DelayedFloatField("Relative weight",group.weight));
            if(!float.IsNaN(weight)&&!float.IsInfinity(weight)&&weight!=group.weight)Edit(()=>group.weight=weight);
            if(GUILayout.Button("Delete group")&&EditorUtility.DisplayDialog("Remove "+group.title+"?","Published buildings will be kept.","Remove","Cancel")){
                Edit(()=>db.groups.RemoveAt(groupIndex));return;
            }
            groupScroll=EditorGUILayout.BeginScrollView(groupScroll,GUILayout.Height(Mathf.Max(130,position.height-340)));
            void Tile(GameObject model,bool assigned){
                using(new EditorGUILayout.HorizontalScope("box")){
                    if(model)GUILayout.Label(ModelThumbnail(model),GUILayout.Width(68),GUILayout.Height(54));
                    GUILayout.Label(model?model.name:"Missing prefab");
                    if(GUILayout.Button(assigned?"Remove":"Add",GUILayout.Width(74)))Edit(()=>{
                        if(assigned)group.members.Remove(model);else group.members.Add(model);
                    });
                }
            }
            GUILayout.Label("Assigned buildings",EditorStyles.boldLabel);
            foreach(var m in group.members.ToArray())Tile(m,true);
            GUILayout.Label("Published buildings",EditorStyles.boldLabel);
            var seen=new HashSet<GameObject>(group.members);
            foreach(var design in designs??Array.Empty<WorkshopDesign>()){
                if(!design||!design.worldTemplate)continue;
                var model=design.worldTemplate.visualPrefab;
                if(model&&seen.Add(model))Tile(model,false);
            }
            EditorGUILayout.EndScrollView();
        }
    }
}
