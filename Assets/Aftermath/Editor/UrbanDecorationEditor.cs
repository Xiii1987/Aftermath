using System;
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;

namespace Aftermath.Prototype.Editor
{
    internal static class UrbanDecorationEditor
    {
        static readonly string[] Fields={"dirtPatches","largeBushes","smallBushes","longGrass","shortGrass","weeds"};
        static readonly string[] Labels={"Dirt patches","Large bushes","Small bushes","Long grass","Short grass","Weeds"};
        static readonly string[] Prefixes={"Dirt","LBush","SBush","LGrass","SGrass","Weed"};
        internal static void Ensure(UrbanSurfaceLibrary lib,string folder)
        {
            if(lib==null||lib.decorations!=null)return;string path=folder+"/GroundDecorations.asset";var cfg=AssetDatabase.LoadAssetAtPath<UrbanDecorationLibrary>(path);if(cfg==null){cfg=ScriptableObject.CreateInstance<UrbanDecorationLibrary>();AssetDatabase.CreateAsset(cfg,path);}lib.decorations=cfg;EditorUtility.SetDirty(lib);
        }
        static int selectedCategory,selectedTexture;
        internal static void Draw(UrbanSurfaceLibrary lib,ref bool open,ref DefaultAsset folder)
        {
            open=EditorGUILayout.Foldout(open,"Ground decorations / material transitions",true,EditorStyles.foldoutHeader);if(!open||lib==null)return;
            var lso=new SerializedObject(lib);lso.Update();EditorGUILayout.PropertyField(lso.FindProperty("decorations"),new GUIContent("Decoration library"));lso.ApplyModifiedProperties();var cfg=lib.decorations;if(cfg==null){EditorGUILayout.HelpBox("Refresh the World Builder to create a default decoration library.",MessageType.Info);return;}
            EditorGUILayout.HelpBox("Put your individual transparent PNGs and Dirt texture in a folder under Assets. Assign manually or use the filename importer. Widths are world units; PNG aspect is preserved. Wild decoration stays below plots by default.",MessageType.Info);
            folder=(DefaultAsset)EditorGUILayout.ObjectField("Artwork folder",folder,typeof(DefaultAsset),false);string path=folder==null?null:AssetDatabase.GetAssetPath(folder);
            using(new EditorGUI.DisabledScope(string.IsNullOrEmpty(path)||!AssetDatabase.IsValidFolder(path)||!path.StartsWith("Assets",StringComparison.Ordinal))){if(GUILayout.Button("Assign named decoration textures"))Assign(lib,path);}
            var so=new SerializedObject(cfg);so.Update();foreach(var field in new[]{"enableDecorations","decorateGardenGrass","clustering","clusterSize","plantClearance","denseGrass","grassAttempts","grassScatterSpread","grassCoverageFloor","grassOverlap","grassClusterStrength"})EditorGUILayout.PropertyField(so.FindProperty(field));
            selectedCategory=EditorGUILayout.Popup("Category",selectedCategory,Labels);
            var category=so.FindProperty(Fields[selectedCategory]);
            foreach(var field in new[]{"enabled","density","width","minScale","maxScale","edgeBias","randomRotation","tint","textures"})EditorGUILayout.PropertyField(category.FindPropertyRelative(field),true);
            so.ApplyModifiedProperties();
            var cats=new[]{cfg.dirtPatches,cfg.largeBushes,cfg.smallBushes,cfg.longGrass,cfg.shortGrass,cfg.weeds};
            var selected=cats[selectedCategory];
            if(selected!=null&&selected.textures!=null&&selected.textures.Length>0){
                selectedTexture=Mathf.Clamp(selectedTexture,0,selected.textures.Length-1);
                int columns=Mathf.Max(1,Mathf.FloorToInt((EditorGUIUtility.currentViewWidth-145)/82));
                for(int i=0;i<selected.textures.Length;){
                    EditorGUILayout.BeginHorizontal();
                    for(int j=0;j<columns&&i<selected.textures.Length;j++,i++){
                        var texture=selected.textures[i];if(texture==null)continue;
                        var color=GUI.backgroundColor;if(i==selectedTexture)GUI.backgroundColor=new Color(.45f,.8f,.65f);
                        EditorGUILayout.BeginVertical(GUILayout.Width(76));
                        if(GUILayout.Button(new GUIContent(texture,texture.name),GUILayout.Width(72),GUILayout.Height(62)))selectedTexture=i;
                        GUILayout.Label(texture.name,EditorStyles.wordWrappedMiniLabel,GUILayout.Width(72));EditorGUILayout.EndVertical();GUI.backgroundColor=color;
                    }
                    GUILayout.FlexibleSpace();EditorGUILayout.EndHorizontal();
                }
                var tex=selected.textures[selectedTexture];
                if(tex!=null){
                    var variant=selected.variants==null?null:Array.Find(selected.variants,v=>v!=null&&v.texture==tex);
                    EditorGUILayout.LabelField(tex.name,EditorStyles.boldLabel);
                    EditorGUI.BeginChangeCheck();
                    float weight=Mathf.Max(0,EditorGUILayout.FloatField("Relative spawn weight",variant==null?1:variant.weight));
                    float size=Mathf.Max(.05f,EditorGUILayout.FloatField("Size multiplier",variant==null?1:variant.sizeMultiplier));
                    if(EditorGUI.EndChangeCheck()){
                        Undo.RecordObject(cfg,"Edit vegetation texture settings");
                        if(variant==null){variant=new UrbanDecorationLibrary.Variant{texture=tex};var list=new List<UrbanDecorationLibrary.Variant>(selected.variants??new UrbanDecorationLibrary.Variant[0]);list.Add(variant);selected.variants=list.ToArray();}
                        variant.weight=weight;variant.sizeMultiplier=size;EditorUtility.SetDirty(cfg);
                    }
                }
            }
            so.Update();
            EditorGUILayout.Space(4);EditorGUILayout.LabelField("Grass / hard surface transitions",EditorStyles.boldLabel);foreach(var field in new[]{"enableTransitions","blendGardenEdges","edgeWidth","edgeRoughness","edgeOpacity","dirtRepeat","edgeTint"})EditorGUILayout.PropertyField(so.FindProperty(field));so.ApplyModifiedProperties();
            if(lib.soil==null||lib.soil.texture==null)EditorGUILayout.HelpBox("Assign Dirt in the Soil surface slot for textured transitions. A brown fallback is used otherwise.",MessageType.Info);
            else if(lib.soil.texture.wrapModeU!=TextureWrapMode.Repeat||lib.soil.texture.wrapModeV!=TextureWrapMode.Repeat)EditorGUILayout.HelpBox("Set the Dirt texture Wrap Mode to Repeat for the transition mesh.",MessageType.Warning);
            if(GUILayout.Button("Inspect Decoration Library asset"))Selection.activeObject=cfg;
        }
        static void Assign(UrbanSurfaceLibrary lib,string folder)
        {
            var paths=new List<string>();foreach(string guid in AssetDatabase.FindAssets("",new[]{folder}))paths.Add(AssetDatabase.GUIDToAssetPath(guid));paths.Sort(StringComparer.Ordinal);
            var byName=new Dictionary<string,Texture2D>(StringComparer.OrdinalIgnoreCase);var duplicate=new HashSet<string>(StringComparer.OrdinalIgnoreCase);foreach(string p in paths){var t=AssetDatabase.LoadAssetAtPath<Texture2D>(p);if(t==null)continue;string n=Path.GetFileNameWithoutExtension(p);if(byName.ContainsKey(n)){duplicate.Add(n);continue;}byName.Add(n,t);}
            var cfg=lib.decorations;var cats=new[]{cfg.dirtPatches,cfg.largeBushes,cfg.smallBushes,cfg.longGrass,cfg.shortGrass,cfg.weeds};var missing=new List<string>();int count=0;Undo.RecordObject(cfg,"Assign decoration artwork");
            for(int i=0;i<cats.Length;i++){if(cats[i]==null)continue;var textures=new List<Texture2D>();int max=i==1?3:4;for(int j=1;j<=max;j++){string name=Prefixes[i]+j;if(!duplicate.Contains(name)&&byName.TryGetValue(name,out var t)){textures.Add(t);count++;}else missing.Add(name+(duplicate.Contains(name)?" (duplicate)":""));}if(textures.Count>0){if(textures.Count==max||cats[i].textures==null||cats[i].textures.Length==0)cats[i].textures=textures.ToArray();else{var merged=new List<Texture2D>(cats[i].textures);foreach(var t in textures)if(!merged.Contains(t))merged.Add(t);cats[i].textures=merged.ToArray();}}}
            EditorUtility.SetDirty(cfg);
            if(!duplicate.Contains("Dirt")&&byName.TryGetValue("Dirt",out var soil)&&lib.soil!=null){Undo.RecordObject(lib.soil,"Assign Dirt texture");lib.soil.texture=soil;EditorUtility.SetDirty(lib.soil);}else missing.Add("Dirt (soil texture)");
            AssetDatabase.SaveAssets();string message="Matched "+count+" / 23 decoration textures. Existing categories with no matches were preserved. Complete matches replace their category; partial matches merge with existing entries.\n"+(missing.Count==0?"All expected filenames found.":"Missing or ambiguous: "+string.Join(", ",missing))+"\nRefresh the demo to apply.";Debug.Log("Aftermath: "+message);EditorUtility.DisplayDialog("Decoration artwork",message,"OK");
        }
    }
}
