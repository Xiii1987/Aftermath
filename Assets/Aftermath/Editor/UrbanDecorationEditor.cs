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
        static int selectedTab,selectedTexture;
        static Texture2D pending;
        static readonly string[] Tabs={"Global","Dirt patches","Large bushes","Small bushes","Long grass","Short grass","Weeds","Trees"};
        internal static void Draw(UrbanSurfaceLibrary lib,ref bool open,ref DefaultAsset folder){
            if(lib==null)return;
            int before=selectedTab;UrbanInspectorVisuals.Tabs(Tabs,4,ref selectedTab);if(before!=selectedTab){selectedTexture=0;pending=null;}
            var lso=new SerializedObject(lib);lso.Update();
            if(selectedTab==0)EditorGUILayout.PropertyField(lso.FindProperty("decorations"),new GUIContent("Decoration library"));
            lso.ApplyModifiedProperties();var cfg=lib.decorations;if(cfg==null){EditorGUILayout.HelpBox("Generate or assign a decoration library first.",MessageType.Info);return;}
            var so=new SerializedObject(cfg);so.Update();
            if(selectedTab==0){
                EditorGUILayout.LabelField("Global spawning",EditorStyles.boldLabel);
                foreach(var field in new[]{"enableDecorations","decorateGardenGrass","clustering","clusterSize","plantClearance","denseGrass","grassAttempts","grassScatterSpread","grassCoverageFloor","grassOverlap","grassClusterStrength"})EditorGUILayout.PropertyField(so.FindProperty(field));
                so.ApplyModifiedProperties();UrbanInspectorVisuals.Vegetation(cfg);
                EditorGUILayout.LabelField("Grass / hard surface transitions",EditorStyles.boldLabel);
                so.Update();foreach(var field in new[]{"enableTransitions","blendGardenEdges","edgeWidth","edgeRoughness","edgeOpacity","dirtRepeat","edgeTint"})EditorGUILayout.PropertyField(so.FindProperty(field));so.ApplyModifiedProperties();
                folder=(DefaultAsset)EditorGUILayout.ObjectField("Artwork folder",folder,typeof(DefaultAsset),false);string path=folder==null?null:AssetDatabase.GetAssetPath(folder);
                using(new EditorGUI.DisabledScope(string.IsNullOrEmpty(path)||!AssetDatabase.IsValidFolder(path)||!path.StartsWith("Assets",StringComparison.Ordinal))){if(GUILayout.Button("Assign named decoration textures"))Assign(lib,path);}
                if(lib.soil==null||lib.soil.texture==null)EditorGUILayout.HelpBox("Assign Dirt in the Soil surface slot for textured transitions.",MessageType.Info);
                else if(lib.soil.texture.wrapModeU!=TextureWrapMode.Repeat||lib.soil.texture.wrapModeV!=TextureWrapMode.Repeat)EditorGUILayout.HelpBox("Set the Dirt texture Wrap Mode to Repeat.",MessageType.Warning);
                return;
            }
            if(selectedTab==Tabs.Length-1){
                EditorGUILayout.LabelField("Green Zone trees",EditorStyles.boldLabel);
                EditorGUILayout.HelpBox("Trees generate only in Green Zones. Place garden trees manually as Workshop props. Prefabs need ground-centred origins. Native LODGroups are preserved; named LOD0/1/2 meshes are grouped automatically. Select tree prefabs in the Project window to register them.",MessageType.Info);
                foreach(var field in new[]{"enableTrees","treeDensity","treeSpacing","treeClearance","treeMinScale","treeMaxScale","trees"})EditorGUILayout.PropertyField(so.FindProperty(field),true);
                so.ApplyModifiedProperties();
                if(GUILayout.Button("Register selected tree prefabs")){
                    Undo.RecordObject(cfg,"Register trees");var list=new List<UrbanDecorationLibrary.TreeVariant>(cfg.trees??Array.Empty<UrbanDecorationLibrary.TreeVariant>());
                    foreach(var selectedTree in Selection.gameObjects){
                        if(!EditorUtility.IsPersistent(selectedTree)||list.Exists(x=>x!=null&&x.prefab==selectedTree))continue;
                        var renderers=selectedTree.GetComponentsInChildren<Renderer>(true);if(renderers.Length==0)continue;
                        var bounds=renderers[0].bounds;foreach(var renderer in renderers)bounds.Encapsulate(renderer.bounds);
                        list.Add(new UrbanDecorationLibrary.TreeVariant{prefab=selectedTree,height=Mathf.Max(.1f,bounds.size.y)});
                    }
                    cfg.trees=list.ToArray();EditorUtility.SetDirty(cfg);AssetDatabase.SaveAssets();
                }
                if(GUILayout.Button("Select tree materials in Stylise Migrator")){
                    var selectedMaterials=new HashSet<Material>();
                    foreach(var tree in cfg.trees??Array.Empty<UrbanDecorationLibrary.TreeVariant>())if(tree!=null&&tree.prefab)
                        foreach(var renderer in tree.prefab.GetComponentsInChildren<Renderer>(true))
                            foreach(var material in renderer.sharedMaterials)if(material&&EditorUtility.IsPersistent(material))selectedMaterials.Add(material);
                    var selection=new List<UnityEngine.Object>();foreach(var material in selectedMaterials)selection.Add(material);
                    Selection.objects=selection.ToArray();EditorApplication.ExecuteMenuItem("Window/Aftermath Utilities/Stylise/Material Migrator");
                }
                if(GUILayout.Button("Configure native LODs on registered prefabs")){
                    foreach(var tree in cfg.trees??Array.Empty<UrbanDecorationLibrary.TreeVariant>()){
                        if(tree==null||!tree.prefab)continue;
                        var path=AssetDatabase.GetAssetPath(tree.prefab);
                        if(!path.EndsWith(".prefab",StringComparison.OrdinalIgnoreCase))continue;
                        var root=PrefabUtility.LoadPrefabContents(path);
                        try{if(UrbanTrees.ConfigureLods(root))PrefabUtility.SaveAsPrefabAsset(root,path);}
                        finally{PrefabUtility.UnloadPrefabContents(root);}
                    }
                    AssetDatabase.SaveAssets();
                }
                return;
            }
            var category=so.FindProperty(Fields[selectedTab-1]);EditorGUILayout.LabelField(Tabs[selectedTab],EditorStyles.boldLabel);
            UrbanInspectorVisuals.TextureList(category.FindPropertyRelative("textures"),ref selectedTexture,ref pending);
            EditorGUILayout.LabelField("Category spawning",EditorStyles.boldLabel);
            foreach(var field in new[]{"enabled","density","width","minScale","maxScale","edgeBias","randomRotation","tint"})EditorGUILayout.PropertyField(category.FindPropertyRelative(field),true);
            so.ApplyModifiedProperties();
            var cats=new[]{cfg.dirtPatches,cfg.largeBushes,cfg.smallBushes,cfg.longGrass,cfg.shortGrass,cfg.weeds};var selected=cats[selectedTab-1];
            if(selected==null||selected.textures==null||selectedTexture>=selected.textures.Length)return;
            var tex=selected.textures[selectedTexture];if(tex==null)return;
            var variant=selected.variants==null?null:Array.Find(selected.variants,v=>v!=null&&v.texture==tex);
            EditorGUILayout.LabelField(tex.name+" — individual settings",EditorStyles.boldLabel);EditorGUI.BeginChangeCheck();
            float weight=Mathf.Max(0,EditorGUILayout.FloatField("Relative spawn weight",variant==null?1:variant.weight));
            float size=Mathf.Max(.05f,EditorGUILayout.FloatField("Size multiplier",variant==null?1:variant.sizeMultiplier));
            if(EditorGUI.EndChangeCheck()){
                Undo.RecordObject(cfg,"Edit vegetation texture settings");
                if(variant==null){variant=new UrbanDecorationLibrary.Variant{texture=tex};var list=new List<UrbanDecorationLibrary.Variant>(selected.variants??new UrbanDecorationLibrary.Variant[0]);list.Add(variant);selected.variants=list.ToArray();}
                variant.weight=weight;variant.sizeMultiplier=size;EditorUtility.SetDirty(cfg);
            }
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
