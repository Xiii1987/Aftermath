using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using Aftermath.Buildings;
using Object=UnityEngine.Object;

namespace Aftermath.BuildingWorkshop.Editor
{
    public sealed partial class WorkshopWindow
    {
        bool replaceAttachment,replaceFurniture;
        Object catalogueViewerAsset;
        UnityEditor.Editor catalogueViewer;
        bool cataloguePreviewPending;
        bool HasOpeningSelection=>openingChoice>=0;
        WorkshopOpenings.Preset[] OpeningPresets=>tool==Tool.Door?WorkshopOpenings.Doors:WorkshopOpenings.Windows;
        void ChooseOpeningPreset(int index){
            openingChoice=index;openingPrefab=null;openingWidth=openingHeight=0;openingSill=-1;
            status="Selected "+OpeningPresets[index].name;Repaint();
        }
        void ChooseOpeningModel(GameObject asset){
            if(asset==null)return;
            openingChoice=0;openingPrefab=asset;openingWidth=openingHeight=0;openingSill=-1;
            status="Selected "+asset.name+". Set an opening size to fit the model.";Repaint();
        }
        void DrawOpeningSettings(){
            if(!HasOpeningSelection){GUILayout.Label("Choose a door or window from the catalogue.",EditorStyles.wordWrappedMiniLabel);return;}
            GUILayout.Label(openingPrefab!=null?openingPrefab.name:OpeningPresets[openingChoice].name,EditorStyles.boldLabel);
            if(openingPrefab!=null){
                int chosen=EditorGUILayout.Popup("Opening size",openingChoice,Array.ConvertAll(OpeningPresets,p=>p.name));
                if(chosen!=openingChoice){openingChoice=chosen;openingWidth=openingHeight=0;openingSill=-1;}
            }
            var preset=CurrentOpening();
            openingWidth=Mathf.Clamp(EditorGUILayout.FloatField("Width (m)",preset.width),.2f,preset.span-.1f);
            if(tool==Tool.Window)openingSill=Mathf.Clamp(EditorGUILayout.FloatField("Sill (m)",preset.sill),.05f,draft.wallHeight-.2f);
            openingHeight=Mathf.Clamp(EditorGUILayout.FloatField("Height (m)",preset.height),.1f,Mathf.Max(.1f,draft.wallHeight-(tool==Tool.Window?openingSill:0)-.05f));
            GUILayout.Label("Spans "+preset.span+" tile(s). Existing openings must be erased first.",EditorStyles.wordWrappedMiniLabel);
            if(GUILayout.Button("Clear selection")){openingChoice=-1;openingPrefab=null;}
        }
        void ChooseFurnitureModel(GameObject asset){
            if(asset==null)return;propPrefab=asset;
            if(replaceFurniture&&SelectedProp!=null){Change("Replace furniture model");SelectedProp.prefab=asset;plotBrush=SelectedProp.piece;replaceFurniture=false;}
            else plotBrush=null;
            status="Selected "+asset.name+". Choose a logical furniture type before placing.";
        }
        void DrawFurnitureSettings(){
            if(propPrefab==null&&plotBrush==null){GUILayout.Label("Choose furniture from the catalogue.",EditorStyles.wordWrappedMiniLabel);return;}
            GUILayout.Label(propPrefab!=null?propPrefab.name:plotBrush.Label,EditorStyles.boldLabel);
            if(propPrefab!=null){
                var logical=Array.FindAll(pieces,p=>p!=null&&p.layer==BuildingLayer.Props);
                var labels=new string[logical.Length+1];labels[0]="Choose type...";
                for(int i=0;i<logical.Length;i++)labels[i+1]=logical[i].Label;
                int idx=Array.IndexOf(logical,plotBrush)+1;
                idx=EditorGUILayout.Popup("Logical furniture",idx,labels);plotBrush=idx==0?null:logical[idx-1];
                if(plotBrush==null)GUILayout.Label("A logical type is required for gameplay export.",EditorStyles.wordWrappedMiniLabel);
            }
            propRotation=EditorGUILayout.IntSlider("Rotation (90°)",propRotation,0,3);
            if(GUILayout.Button("Clear selection")){propPrefab=null;plotBrush=null;replaceFurniture=false;}
        }
        struct CatalogueTile{internal string name;internal Object asset;internal bool selected;internal Action choose;}
        Texture AssetThumbnail(Object asset){
            if(asset==null)return null;
            var thumb=AssetPreview.GetAssetPreview(asset);
            if(thumb==null&&AssetPreview.IsLoadingAssetPreview(asset.GetEntityId()))cataloguePreviewPending=true;
            return thumb;
        }
        void OnInspectorUpdate(){
            if(!cataloguePreviewPending)return;
            cataloguePreviewPending=false;
            Repaint();
        }
        GUIContent AssetTileContent(Object asset,string label){
            var thumb=AssetThumbnail(asset);
            return thumb!=null?new GUIContent(thumb,label):
                new GUIContent(asset==null?"Default":AssetPreview.IsLoadingAssetPreview(asset.GetEntityId())?"Loading...":"No preview",label);
        }
        Object SelectedCatalogueAsset(){
            switch(tool){
                case Tool.Door:case Tool.Window:return openingPrefab;
                case Tool.Props:return propPrefab;
                case Tool.Anchor:return attachmentBrush;
                case Tool.Roof:return roofPalette==2?draft.RoofWallMaterial:draft.roofMaterial;
                case Tool.Ground:return groundBrush;
                case Tool.Floor:return floorBrush;
                case Tool.Paint:return brush;
                default:return null;
            }
        }
        void DrawCatalogueAssetViewer(Object asset){
            if(asset!=catalogueViewerAsset||catalogueViewer==null&&asset!=null){
                ReleaseCataloguePreviews();
                catalogueViewerAsset=asset;
                if(asset!=null)catalogueViewer=UnityEditor.Editor.CreateEditor(asset);
            }
            if(asset==null)return;
            EditorGUILayout.Space();
            GUILayout.Label("Asset preview",EditorStyles.miniBoldLabel);
            var rect=GUILayoutUtility.GetRect(80,128,GUILayout.ExpandWidth(true));
            if(catalogueViewer!=null&&catalogueViewer.HasPreviewGUI()){
                catalogueViewer.OnInteractivePreviewGUI(rect,EditorStyles.helpBox);
            }else{
                GUI.Box(rect,GUIContent.none,EditorStyles.helpBox);
                var thumbnail=AssetThumbnail(asset);
                if(thumbnail!=null)GUI.DrawTexture(rect,thumbnail,ScaleMode.ScaleToFit);
                else GUI.Label(rect,AssetPreview.IsLoadingAssetPreview(asset.GetEntityId())?"Loading preview...":"Preview unavailable",EditorStyles.centeredGreyMiniLabel);
            }
            GUILayout.Label(asset.name,EditorStyles.wordWrappedMiniLabel);
        }
        void DrawCatalogue(List<CatalogueTile> tiles){
            int columns=Mathf.Max(1,Mathf.FloorToInt((position.width-inspectorWidth)*.55f/94));
            for(int i=0;i<tiles.Count;){
                EditorGUILayout.BeginHorizontal();
                for(int col=0;col<columns&&i<tiles.Count;col++,i++){
                    var t=tiles[i];EditorGUILayout.BeginVertical(GUILayout.Width(88));
                    var old=GUI.backgroundColor;if(t.selected)GUI.backgroundColor=new Color(.45f,.8f,.65f);
                    if(GUILayout.Button(t.asset!=null?AssetTileContent(t.asset,t.name):new GUIContent("Procedural",t.name+" — built by Workshop, no prefab"),GUILayout.Width(84),GUILayout.Height(58)))t.choose();
                    GUI.backgroundColor=old;GUILayout.Label(t.name,EditorStyles.wordWrappedMiniLabel,GUILayout.Width(84));EditorGUILayout.EndVertical();
                }
                GUILayout.FlexibleSpace();EditorGUILayout.EndHorizontal();
            }
        }
        void DrawOpeningCatalogue(){
            GUILayout.Label("Procedural sizes and imported prefab models",EditorStyles.miniLabel);
            var list=new List<CatalogueTile>();var presets=OpeningPresets;
            for(int i=0;i<presets.Length;i++){
                int index=i;var p=presets[i];list.Add(new CatalogueTile{name=p.name,selected=openingPrefab==null&&openingChoice==i,choose=()=>ChooseOpeningPreset(index)});
            }
            foreach(var prefab in FindCategoryAssets(OpeningCategoryFolder)){
                if(prefab==null)continue;var asset=prefab;
                list.Add(new CatalogueTile{name=asset.name,asset=asset,selected=openingPrefab==asset,choose=()=>ChooseOpeningModel(asset)});
            }
            DrawCatalogue(list);
        }
        void DrawFurnitureCatalogue(){
            GUILayout.Label("Logical placeholders and imported prefab models",EditorStyles.miniLabel);
            var list=new List<CatalogueTile>();
            foreach(var p in pieces){
                if(p==null||p.layer!=BuildingLayer.Props)continue;var piece=p;
                list.Add(new CatalogueTile{name=piece.Label,selected=propPrefab==null&&plotBrush==piece,choose=()=>{
                    if(replaceFurniture&&SelectedProp!=null&&SelectedProp.piece==piece){Change("Restore furniture placeholder");SelectedProp.prefab=null;}
                    replaceFurniture=false;propPrefab=null;plotBrush=piece;
                }});
            }
            foreach(var prefab in furniture){
                if(prefab==null)continue;var asset=prefab;
                list.Add(new CatalogueTile{name=asset.name,asset=asset,selected=propPrefab==asset,choose=()=>ChooseFurnitureModel(asset)});
            }
            DrawCatalogue(list);
        }
        void ReleaseCataloguePreviews(){
            if(catalogueViewer!=null)DestroyImmediate(catalogueViewer);
            catalogueViewer=null;catalogueViewerAsset=null;
        }
    }
}
