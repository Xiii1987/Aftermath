using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using Object=UnityEngine.Object;

namespace Aftermath.BuildingWorkshop.Editor
{
    public sealed partial class WorkshopWindow
    {
        const string AttachmentFolder=WorkshopAssets.Root+"/Attachments";
        string OpeningCategoryFolder=>OpeningsFolder+(tool==Tool.Door?"/Doors":"/Windows");
        GameObject attachmentBrush;
        int roofPalette;
        Material inspectedMaterial;
        MaterialEditor materialEditor;
        GameObject importCandidate;
        string importContext;
        GameObject[] doorAssets,windowAssets,attachmentAssets;
        GameObject[] FindCategoryAssets(string folder){
            if(folder==AttachmentFolder)return attachmentAssets??(attachmentAssets=FindAssets<GameObject>("t:Prefab",folder));
            if(folder.EndsWith("/Doors",StringComparison.Ordinal))return doorAssets??(doorAssets=FindAssets<GameObject>("t:Prefab",folder));
            return windowAssets??(windowAssets=FindAssets<GameObject>("t:Prefab",folder));
        }
        void ClearCategoryCache(){doorAssets=windowAssets=attachmentAssets=null;}
        void DrawImportControls(string folder,string label,Action<GameObject> assign){
            if(importContext!=folder){importContext=folder;importCandidate=null;}
            EditorGUILayout.Space();GUILayout.Label("Import "+label,EditorStyles.miniBoldLabel);
            importCandidate=(GameObject)EditorGUILayout.ObjectField("Prefab",importCandidate,typeof(GameObject),false);
            using(new EditorGUI.DisabledScope(importCandidate==null)){
                if(GUILayout.Button("Import into Workshop")){
                    var path=AssetDatabase.GetAssetPath(importCandidate);
                    if(string.IsNullOrEmpty(path)||!path.EndsWith(".prefab",StringComparison.OrdinalIgnoreCase)){
                        status="Create a Unity prefab from your model first.";return;
                    }
                    WorkshopAssets.Folder(folder);
                    GameObject asset=importCandidate;
                    if(!path.StartsWith(folder+"/",StringComparison.Ordinal)){
                        var dest=AssetDatabase.GenerateUniqueAssetPath(folder+"/"+System.IO.Path.GetFileName(path));
                        if(!AssetDatabase.CopyAsset(path,dest)){status="Unable to copy prefab.";return;}
                        asset=AssetDatabase.LoadAssetAtPath<GameObject>(dest);
                    }
                    if(asset!=null){assign(asset);ClearCategoryCache();RefreshAssets();status="Imported "+asset.name;}
                }
            }
        }
        void DrawAssetGrid<T>(T[] assets,T selected,Action<T> choose,string defaultLabel) where T:Object{
            if(assets==null)assets=Array.Empty<T>();
            int columns=Mathf.Max(1,Mathf.FloorToInt((position.width-inspectorWidth)*.55f/94));
            int first=defaultLabel==null?0:1;int count=assets.Length+first;
            for(int i=0;i<count;){
                EditorGUILayout.BeginHorizontal();
                for(int col=0;col<columns&&i<count;col++,i++){
                    T asset=first==1&&i==0?null:assets[i-first];string label=asset==null?defaultLabel:asset.name;
                    EditorGUILayout.BeginVertical(GUILayout.Width(88));
                    var old=GUI.backgroundColor;if(asset==selected)GUI.backgroundColor=new Color(.45f,.8f,.65f);
                    if(GUILayout.Button(AssetTileContent(asset,label),GUILayout.Width(84),GUILayout.Height(58)))choose(asset);
                    GUI.backgroundColor=old;GUILayout.Label(label,EditorStyles.wordWrappedMiniLabel,GUILayout.Width(84));EditorGUILayout.EndVertical();
                }
                GUILayout.FlexibleSpace();EditorGUILayout.EndHorizontal();
            }
        }
        void AssignAttachment(GameObject asset){
            attachmentBrush=asset;
            if(asset!=null&&replaceAttachment&&SelectedAttachment!=null){Change("Assign attachment model");SelectedAttachment.prefab=asset;replaceAttachment=false;}
        }
        void InspectMaterial(Material m){
            if(m==inspectedMaterial&&materialEditor!=null)return;
            ReleaseMaterialInspector();inspectedMaterial=m;
            if(m!=null)materialEditor=(MaterialEditor)UnityEditor.Editor.CreateEditor(m,typeof(MaterialEditor));
        }
        void ReleaseMaterialInspector(){
            if(materialEditor!=null)DestroyImmediate(materialEditor);
            materialEditor=null;inspectedMaterial=null;
        }
        bool wallDetailOpen=true;
        void DrawWallDetailSettings(){
            EditorGUILayout.Space();
            wallDetailOpen=EditorGUILayout.Foldout(wallDetailOpen,"ARCHITECTURAL WALL DETAILING",true);
            if(!wallDetailOpen)return;
            var settings=draft.WallDetail.Copy();
            EditorGUI.BeginChangeCheck();
            settings.corners=EditorGUILayout.Toggle("Corner trim",settings.corners);
            if(settings.corners){
                settings.cornerWidth=EditorGUILayout.Slider("Corner width (m)",settings.cornerWidth,.06f,.45f);
                settings.cornerMaterial=WorkshopMaterialField("Corner material",settings.cornerMaterial);
            }
            if(draft.activeStorey==0){
                settings.plinth=EditorGUILayout.Toggle("Base plinth",settings.plinth);
                if(settings.plinth){
                    settings.plinthHeight=EditorGUILayout.Slider("Plinth height (m)",settings.plinthHeight,.03f,.5f);
                    settings.plinthMaterial=WorkshopMaterialField("Plinth material",settings.plinthMaterial);
                }
            }
            if(draft.activeStorey+1<draft.StoreyCount){
                settings.stringCourse=EditorGUILayout.Toggle("Storey band",settings.stringCourse);
                if(settings.stringCourse){
                    settings.courseHeight=EditorGUILayout.Slider("Band height (m)",settings.courseHeight,.03f,.4f);
                    settings.courseMaterial=WorkshopMaterialField("Band material",settings.courseMaterial);
                }
            }
            settings.projection=EditorGUILayout.Slider("Projection (m)",settings.projection,.003f,.12f);
            if(EditorGUI.EndChangeCheck()){Change("Edit wall detailing");draft.WallDetail=settings;}
            EditorGUILayout.HelpBox("Exposed footprint corners only. Party walls and opening clearances are preserved. Trim uses shared materials and bakes into the shell.",MessageType.None);
            if(GUILayout.Button("Procedural brick lab"))WorkshopBrickLab.Open(RegisterMaterial);
        }
        bool DrawMaterialInspector(){
            if(inspectedMaterial==null||materialEditor==null)return false;
            if(GUILayout.Button("Building / selection properties")){ReleaseMaterialInspector();return true;}
            EditorGUILayout.LabelField("WORKSHOP MATERIAL",EditorStyles.boldLabel);
            EditorGUILayout.LabelField(inspectedMaterial.name);
            EditorGUILayout.HelpBox("Shared material: edits update every building using this asset. Per-wall UV overrides are separate.",MessageType.Info);
            var shader=(Shader)EditorGUILayout.ObjectField("Shader",inspectedMaterial.shader,typeof(Shader),false);
            if(shader!=null&&shader!=inspectedMaterial.shader){
                materialEditor.SetShader(shader);EditorUtility.SetDirty(inspectedMaterial);rebuild=true;
                var m=inspectedMaterial;ReleaseMaterialInspector();InspectMaterial(m);
            }
            // OnInspectorGUI depends on the normal Inspector's expanded state.
            // Draw the actual ShaderGUI even in a custom EditorWindow.
            EditorGUI.BeginChangeCheck();materialEditor.PropertiesGUI();
            if(EditorGUI.EndChangeCheck()){EditorUtility.SetDirty(inspectedMaterial);rebuild=true;Repaint();}
            if(GUILayout.Button("Save material"))AssetDatabase.SaveAssets();
            return true;
        }
    }
}
