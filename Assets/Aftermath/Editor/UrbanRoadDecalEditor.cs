using System;
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;
namespace Aftermath.Prototype.Editor
{
    internal static class UrbanRoadDecalEditor
    {
        static readonly string[] Fields={"asphaltCracks","asphaltWorn","oilStains","pavementCracks","pavementDirt","mossPatches","drainCovers","manholeCovers"};
        static readonly string[] Prefixes={"AsphaltCrack","AsphaltWorn","OilStain","PavementCrack","PavementDirt","MossPatch","DrainCover","ManholeCover"};
        static readonly int[] Counts={4,4,3,4,4,3,2,2};
        static int selectedCategory,selectedTexture;
        static Texture2D pending;
        static readonly string[] Labels={"Asphalt cracks","Asphalt worn","Oil stains","Pavement cracks","Pavement dirt","Moss patches","Drain covers","Manhole covers"};
        internal static void Draw(UrbanSurfaceLibrary lib,ref bool open,ref DefaultAsset folder){open=EditorGUILayout.Foldout(open,"Road / pavement decals (V1.5)",true,EditorStyles.foldoutHeader);if(!open||lib==null)return;
            EditorGUILayout.HelpBox("Assign your AsphaltDecor folder or edit individual texture lists. Decal textures: Clamp, alpha transparency; density is the chance per eligible tile, width is in world units. Drains align to kerbs.",MessageType.Info);
            if(folder==null)folder=AssetDatabase.LoadAssetAtPath<DefaultAsset>("Assets/WorldBuilder/Sprites/AsphaltDecor");folder=(DefaultAsset)EditorGUILayout.ObjectField("Artwork folder",folder,typeof(DefaultAsset),false);string path=folder==null?null:AssetDatabase.GetAssetPath(folder);
            using(new EditorGUI.DisabledScope(string.IsNullOrEmpty(path)||!AssetDatabase.IsValidFolder(path))){if(GUILayout.Button("Assign named road decal textures"))Assign(lib,path);}
            var so=new SerializedObject(lib);so.Update();EditorGUILayout.PropertyField(so.FindProperty("enableRoadDecals"));
            int before=selectedCategory;UrbanInspectorVisuals.Tabs(Labels,4,ref selectedCategory);if(before!=selectedCategory){selectedTexture=0;pending=null;}
            var category=so.FindProperty(Fields[selectedCategory]);
            UrbanInspectorVisuals.TextureList(category.FindPropertyRelative("textures"),ref selectedTexture,ref pending);
            EditorGUILayout.LabelField(Labels[selectedCategory]+" — category spawning",EditorStyles.boldLabel);
            foreach(var field in new[]{"density","width","opacity","minScale","maxScale"})EditorGUILayout.PropertyField(category.FindPropertyRelative(field));
            so.ApplyModifiedProperties();}
        static void Assign(UrbanSurfaceLibrary lib,string folder){var byName=new Dictionary<string,Texture2D>(StringComparer.OrdinalIgnoreCase);var duplicate=new HashSet<string>(StringComparer.OrdinalIgnoreCase);foreach(string guid in AssetDatabase.FindAssets("",new[]{folder})){string p=AssetDatabase.GUIDToAssetPath(guid);var t=AssetDatabase.LoadAssetAtPath<Texture2D>(p);if(t==null)continue;string n=Path.GetFileNameWithoutExtension(p);if(byName.ContainsKey(n))duplicate.Add(n);else byName.Add(n,t);}
            Undo.RecordObject(lib,"Assign road decals");var so=new SerializedObject(lib);so.Update();int count=0;var missing=new List<string>();for(int i=0;i<Fields.Length;i++){var list=so.FindProperty(Fields[i]).FindPropertyRelative("textures");var found=new List<Texture2D>();for(int n=1;n<=Counts[i];n++){string key=Prefixes[i]+n;if(!duplicate.Contains(key)&&byName.TryGetValue(key,out var tex)){found.Add(tex);count++;}else missing.Add(key);}
                if(found.Count==0)continue;if(found.Count!=Counts[i]){for(int k=0;k<list.arraySize;k++){var t=list.GetArrayElementAtIndex(k).objectReferenceValue as Texture2D;if(t!=null&&!found.Contains(t))found.Add(t);}}list.arraySize=found.Count;for(int k=0;k<found.Count;k++)list.GetArrayElementAtIndex(k).objectReferenceValue=found[k];}
            so.ApplyModifiedProperties();EditorUtility.SetDirty(lib);AssetDatabase.SaveAssetIfDirty(lib);EditorUtility.DisplayDialog("Road artwork",$"Matched {count}/26 textures. Existing unmatched assignments kept.\n"+(missing.Count==0?"All matched.":"Missing or ambiguous: "+string.Join(", ",missing))+"\nRegenerate preview to apply.","OK");}
    }
}
