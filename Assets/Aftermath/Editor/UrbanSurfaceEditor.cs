using System;
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;
using Aftermath.Buildings;
using Object=UnityEngine.Object;
namespace Aftermath.Prototype.Editor
{
    internal static class UrbanSurfaceEditor
    {
        const string Folder="Assets/Aftermath/UrbanData/Surfaces";
        const string PreviewFolder="Assets/Aftermath/UrbanData/GeneratedPreviews";
        static void FolderIfNeeded(string path){if(AssetDatabase.IsValidFolder(path))return;string parent=Path.GetDirectoryName(path).Replace('\\','/');FolderIfNeeded(parent);AssetDatabase.CreateFolder(parent,Path.GetFileName(path));}
        static UrbanSurfaceDefinition Definition(string name,Color fallback){string path=Folder+"/"+name+".asset";var a=AssetDatabase.LoadAssetAtPath<UrbanSurfaceDefinition>(path);if(a!=null)return a;a=ScriptableObject.CreateInstance<UrbanSurfaceDefinition>();a.placeholder=fallback;AssetDatabase.CreateAsset(a,path);return a;}
        internal static void Ensure(UrbanWorldProfile profile){if(profile==null)return;FolderIfNeeded(Folder);if(profile.surfaceLibrary==null){string path=Folder+"/SurfaceLibrary.asset";var lib=AssetDatabase.LoadAssetAtPath<UrbanSurfaceLibrary>(path);if(lib==null){lib=ScriptableObject.CreateInstance<UrbanSurfaceLibrary>();AssetDatabase.CreateAsset(lib,path);lib.grass=Definition("Grass",new Color(.28f,.37f,.25f));lib.asphalt=Definition("Asphalt",new Color(.22f,.25f,.26f));lib.pavement=Definition("Pavement",new Color(.56f,.55f,.51f));lib.kerb=Definition("Kerb",new Color(.70f,.69f,.63f));lib.concrete=Definition("Concrete",new Color(.43f,.44f,.42f));lib.soil=Definition("Soil",new Color(.48f,.34f,.23f));MapStarterPieces(lib);EditorUtility.SetDirty(lib);}profile.surfaceLibrary=lib;EditorUtility.SetDirty(profile);}
            var library=profile.surfaceLibrary;if(library.EnsureRoadDecals())EditorUtility.SetDirty(library);UrbanDecorationEditor.Ensure(library,Folder);if(library.roadMaterial==null){var shader=Shader.Find("Aftermath/Urban Surface Unlit");if(shader!=null){string path=Folder+"/RoadSurfaceUnlit.mat";var mat=AssetDatabase.LoadAssetAtPath<Material>(path);if(mat==null){mat=new Material(shader);AssetDatabase.CreateAsset(mat,path);}library.roadMaterial=mat;EditorUtility.SetDirty(library);}else Debug.LogWarning("Aftermath road shader missing; using palette material fallback.");}AssetDatabase.SaveAssets();}
        internal static void MapStarterPieces(UrbanSurfaceLibrary lib){var mappings=new List<UrbanSurfaceLibrary.PlotMapping>();if(lib.plotMappings!=null)mappings.AddRange(lib.plotMappings);bool changed=false;foreach(string guid in AssetDatabase.FindAssets("t:BuildingPiece")){var p=AssetDatabase.LoadAssetAtPath<BuildingPiece>(AssetDatabase.GUIDToAssetPath(guid));if(p==null||p.layer!=BuildingLayer.Ground||mappings.Exists(m=>m!=null&&m.piece==p))continue;UrbanSurfaceDefinition def=null;switch(p.Label){case "Grass":def=lib.grass;break;case "Paving":def=lib.pavement;break;case "Soil":def=lib.soil;break;case "Concrete":def=lib.concrete;break;}if(def==null)continue;mappings.Add(new UrbanSurfaceLibrary.PlotMapping{piece=p,surface=def});changed=true;}if(changed){Undo.RecordObject(lib,"Map starter surface pieces");lib.plotMappings=mappings.ToArray();EditorUtility.SetDirty(lib);}}
        static int selected;
        static UrbanSurfaceDefinition pending;
        static bool defaultsOpen,mappingsOpen;
        static readonly string[] Slots={"grass","asphalt","pavement","kerb","concrete","soil"};
        static readonly string[] SlotLabels={"Grass / gardens","Asphalt","Paving slabs","Kerb","Concrete / yards","Soil"};
        internal static void Draw(UrbanWorldProfile profile,ref bool open,ref bool advanced){
            var lib=profile.surfaceLibrary;if(lib==null){if(GUILayout.Button("Create surface library"))Ensure(profile);return;}
            var list=new List<UrbanSurfaceDefinition>();foreach(var item in new[]{lib.grass,lib.asphalt,lib.pavement,lib.kerb,lib.concrete,lib.soil})if(item!=null&&!list.Contains(item))list.Add(item);
            if(lib.additionalSurfaces!=null)foreach(var item in lib.additionalSurfaces)if(item!=null&&!list.Contains(item))list.Add(item);
            if(lib.plotMappings!=null)foreach(var mapping in lib.plotMappings)if(mapping!=null&&mapping.surface!=null&&!list.Contains(mapping.surface))list.Add(mapping.surface);
            selected=Mathf.Clamp(selected,0,Mathf.Max(0,list.Count-1));
            int columns=Mathf.Max(1,Mathf.FloorToInt((EditorGUIUtility.currentViewWidth-145)/96));
            for(int i=0;i<list.Count;){EditorGUILayout.BeginHorizontal();for(int j=0;j<columns&&i<list.Count;j++,i++){
                var item=list[i];var color=GUI.backgroundColor;if(selected==i)GUI.backgroundColor=new Color(.45f,.8f,.65f);
                EditorGUILayout.BeginVertical(GUILayout.Width(90));
                if(GUILayout.Button(item.texture==null?new GUIContent(item.name):new GUIContent(item.texture,item.name),GUILayout.Width(86),GUILayout.Height(66)))selected=i;
                GUILayout.Label(item.name,EditorStyles.wordWrappedMiniLabel,GUILayout.Width(86));EditorGUILayout.EndVertical();GUI.backgroundColor=color;
            }GUILayout.FlexibleSpace();EditorGUILayout.EndHorizontal();}
            EditorGUILayout.BeginHorizontal();pending=(UrbanSurfaceDefinition)EditorGUILayout.ObjectField(pending,typeof(UrbanSurfaceDefinition),false);
            using(new EditorGUI.DisabledScope(pending==null||list.Contains(pending))){if(GUILayout.Button("Add existing",GUILayout.Width(94))){Register(lib,pending);selected=list.Count;pending=null;}}
            if(GUILayout.Button("Add New",GUILayout.Width(84))){
                FolderIfNeeded(Folder);string path=EditorUtility.SaveFilePanelInProject("New surface","Surface","asset","Create a surface definition",Folder);
                if(!string.IsNullOrEmpty(path)){var item=ScriptableObject.CreateInstance<UrbanSurfaceDefinition>();item.vegetationConfigured=true;AssetDatabase.CreateAsset(item,path);Register(lib,item);selected=list.Count;}
            }EditorGUILayout.EndHorizontal();
            if(selected<list.Count){
                var item=list[selected];EditorGUILayout.LabelField(item.name,EditorStyles.boldLabel);
                if(GUILayout.Button("Materials Lab")){
                    Aftermath.BuildingWorkshop.Editor.MaterialLabWindow.Open(m=>{
                        if(!item)return;
                        var texture=m.GetTexture("_BaseMap") as Texture2D;
                        if(!texture||!EditorUtility.DisplayDialog("World surface","Assign "+texture.width+" × "+texture.height+" albedo to "+item.name+"?","Assign","Keep current"))return;
                        Undo.RecordObject(item,"Assign Material Lab albedo");
                        item.texture=texture;EditorUtility.SetDirty(item);
                    });
                }
                UrbanInspectorVisuals.TexturePreview(item.texture);
                var so=new SerializedObject(item);so.Update();
                foreach(var field in new[]{"texture","tileVariants","tint","placeholder","repeatWorldUnits"})EditorGUILayout.PropertyField(so.FindProperty(field),true);
                bool enabled=lib.AllowsVegetation(item);bool next=EditorGUILayout.Toggle("Allow vegetation",enabled);
                if(next!=enabled){so.FindProperty("allowVegetation").boolValue=next;so.FindProperty("vegetationConfigured").boolValue=true;}
                so.ApplyModifiedProperties();
                if(item.texture!=null&&item.texture.width!=item.texture.height)EditorGUILayout.HelpBox("Tile textures must be square; road mesh textures may be rectangular.",MessageType.Info);
                if(item==lib.kerb){
                    EditorGUILayout.LabelField("Kerb geometry and texture overrides",EditorStyles.boldLabel);var lso=new SerializedObject(lib);lso.Update();
                    foreach(var field in new[]{"kerbTop","kerbFace","kerbRepeatLength","kerbWidth","kerbFaceWidth"})EditorGUILayout.PropertyField(lso.FindProperty(field));
                    lso.ApplyModifiedProperties();
                    EditorGUILayout.HelpBox("Top uses the default Kerb texture when no override is set. Face uses a dark solid colour when no override is set. Existing road mesh behaviour is unchanged.",MessageType.Info);
                }
                EditorGUILayout.HelpBox("Use default slots or plot mappings below to choose where this surface is used. Tile variants are artwork variations of this one definition.",MessageType.None);
            }
            var settings=new SerializedObject(lib);settings.Update();
            defaultsOpen=EditorGUILayout.Foldout(defaultsOpen,"Default world surface assignments",true,EditorStyles.foldoutHeader);
            if(defaultsOpen)for(int i=0;i<Slots.Length;i++)EditorGUILayout.PropertyField(settings.FindProperty(Slots[i]),new GUIContent(SlotLabels[i]));
            mappingsOpen=EditorGUILayout.Foldout(mappingsOpen,"Workshop ground-piece mappings",true,EditorStyles.foldoutHeader);
            if(mappingsOpen)EditorGUILayout.PropertyField(settings.FindProperty("plotMappings"),true);
            settings.ApplyModifiedProperties();
        }
        static void Register(UrbanSurfaceLibrary lib,UrbanSurfaceDefinition item){
            Undo.RecordObject(lib,"Add surface definition");var items=new List<UrbanSurfaceDefinition>(lib.additionalSurfaces??new UrbanSurfaceDefinition[0]);if(!items.Contains(item))items.Add(item);lib.additionalSurfaces=items.ToArray();EditorUtility.SetDirty(lib);AssetDatabase.SaveAssets();
        }
        internal static void DrawRoadSettings(UrbanSurfaceLibrary lib,ref bool markings){
            if(lib==null)return;var so=new SerializedObject(lib);so.Update();EditorGUILayout.PropertyField(so.FindProperty("roadMeshSpacing"));
            markings=EditorGUILayout.Foldout(markings,"Road markings (advanced)",true,EditorStyles.foldoutHeader);
            if(markings)foreach(var field in new[]{"centreDash","giveWayDash","giveWayTriangle","markingTint","showCentreLines","centreLinesOnMinorRoads","showGiveWay","verticalWinsTies","lineWidth","centreDashLength","centreDashGap","giveWayDashLength","giveWayDashGap","giveWayRowGap","triangleLength","triangleWidth","junctionMarkingGap","solidApproachLength","roadMaterial"})EditorGUILayout.PropertyField(so.FindProperty(field),true);
            so.ApplyModifiedProperties();
        }
        // Editor preview uses real asset references rather than temporary meshes that disappear on reload.
        internal static string SavePreviewResources(List<Object> resources){FolderIfNeeded(PreviewFolder);string path=AssetDatabase.GenerateUniqueAssetPath(PreviewFolder+"/PreviewResources.asset");var container=ScriptableObject.CreateInstance<UrbanPreviewResources>();AssetDatabase.CreateAsset(container,path);try{using(UrbanGenerationProfile.Measure("Attach preview sub-assets"))foreach(var obj in resources)if(obj!=null&&!EditorUtility.IsPersistent(obj)){obj.hideFlags=HideFlags.None;AssetDatabase.AddObjectToAsset(obj,container);EditorUtility.SetDirty(obj);}AssetDatabase.SetMainObject(container,path);EditorUtility.SetDirty(container);using(UrbanGenerationProfile.Measure("Serialize preview resource asset"))AssetDatabase.SaveAssets();return path;}catch{AssetDatabase.DeleteAsset(path);throw;}}
        internal static string PreviousPreviewPath(GameObject preview){if(preview==null)return null;foreach(var mf in preview.GetComponentsInChildren<MeshFilter>(true)){string p=AssetDatabase.GetAssetPath(mf.sharedMesh);if(!string.IsNullOrEmpty(p)&&p.StartsWith(PreviewFolder+"/",StringComparison.Ordinal))return p;}return null;}
        // Do not delete preview assets if any other saved scene/prefab references them.
        internal static void RemoveOldPreview(string previous,string current){if(string.IsNullOrEmpty(previous)||previous==current||!previous.StartsWith(PreviewFolder+"/",StringComparison.Ordinal))return;foreach(var p in AssetDatabase.GetAllAssetPaths()){if(!p.StartsWith("Assets/",StringComparison.Ordinal)||(!p.EndsWith(".unity",StringComparison.OrdinalIgnoreCase)&&!p.EndsWith(".prefab",StringComparison.OrdinalIgnoreCase)))continue;foreach(var d in AssetDatabase.GetDependencies(p,true))if(d==previous)return;}AssetDatabase.DeleteAsset(previous);}
    }
}
