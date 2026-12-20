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
        bool HasOpeningSelection=>openingPrefab!=null||openingChoice>=0;
        [SerializeField] int openingTileSpan=1;
        [SerializeField] Vector3 openingRotation;
        WorkshopOpenings.Preset[] OpeningPresets=>tool==Tool.Door?WorkshopOpenings.Doors:WorkshopOpenings.Windows;
        void ChooseOpeningPreset(int index){
            openingChoice=index;openingPrefab=null;var p=OpeningPresets[index];openingWidth=p.width;openingHeight=p.height;openingSill=p.sill;openingTileSpan=p.span;openingRotation=Vector3.zero;
            status="Selected "+OpeningPresets[index].name;Repaint();
        }
        void ChooseOpeningModel(GameObject asset){
            if(asset==null)return;
            openingChoice=-1;openingPrefab=asset;
            var saved=WorkshopOpeningAssetSettings.Load(asset);var p=OpeningPresets[0];
            openingWidth=saved!=null?saved.width:p.width;openingHeight=saved!=null?saved.height:p.height;
            openingSill=saved!=null?saved.sill:p.sill;openingTileSpan=saved!=null?saved.span:p.span;
            openingRotation=saved!=null?saved.rotation:Vector3.zero;
            status="Selected "+asset.name+". Configure and save its opening settings.";Repaint();
        }
        void DrawOpeningSettings(){
            if(!HasOpeningSelection){GUILayout.Label("Choose a door or window from the catalogue.",EditorStyles.wordWrappedMiniLabel);return;}
            GUILayout.Label(openingPrefab!=null?openingPrefab.name:OpeningPresets[openingChoice].name,EditorStyles.boldLabel);
            var preset=CurrentOpening();
            openingTileSpan=Mathf.Clamp(EditorGUILayout.IntField("Tile span",preset.span),1,Mathf.Max(draft.width,draft.depth));
            openingWidth=Mathf.Clamp(EditorGUILayout.DelayedFloatField("Width (m)",openingWidth>0?openingWidth:preset.width),.1f,openingTileSpan);
            openingSill=tool==Tool.Door?0:Mathf.Clamp(EditorGUILayout.DelayedFloatField("Sill (m)",preset.sill),0,draft.wallHeight-.15f);
            openingHeight=Mathf.Clamp(EditorGUILayout.DelayedFloatField("Height (m)",openingHeight>0?openingHeight:preset.height),.1f,Mathf.Max(.1f,draft.wallHeight-openingSill-.05f));
            if(openingPrefab!=null){
                openingRotation=EditorGUILayout.Vector3Field("Model rotation offset",openingRotation);
                GUILayout.Label("Rotation is local to the opening. For a flat model try X = 90 or -90.",EditorStyles.wordWrappedMiniLabel);
                if(GUILayout.Button("Save asset settings")){
                    WorkshopOpeningAssetSettings.Save(openingPrefab,CurrentOpening());
                    status="Saved opening settings for "+openingPrefab.name;
                }
            }
            GUILayout.Label("Width cuts the hole; span reserves wall tiles. Corners and junctions require clearance.",EditorStyles.wordWrappedMiniLabel);
            if(GUILayout.Button("Clear selection")){openingChoice=-1;openingPrefab=null;}
        }
        void ChooseFurnitureModel(GameObject asset){
            if(asset==null)return;propPrefab=asset;
            if(replaceFurniture&&SelectedProp!=null){Change("Replace furniture model");SelectedProp.prefab=asset;
                var link=asset.GetComponent<PropInstance>();
                if(link&&link.definition&&link.definition.logicalPiece)SelectedProp.piece=link.definition.logicalPiece;
                plotBrush=SelectedProp.piece;replaceFurniture=false;}
            else plotBrush=null;
            var wrapper=asset.GetComponent<PropInstance>();
            if(wrapper&&wrapper.definition&&wrapper.definition.logicalPiece){
                plotBrush=wrapper.definition.logicalPiece;
                status="Selected "+asset.name;
            }else status="Selected "+asset.name+". Choose a logical furniture type before placing.";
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
            if(!cataloguePreviewPending&&page!=Page.Lighting)return;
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
                case Tool.Boundaries:return boundaryBrush==null?null:boundaryAction==BoundaryAction.Bollard?boundaryBrush.bollard:boundaryAction==BoundaryAction.Gate?boundaryBrush.gateLeaf:boundaryBrush.panel!=null?boundaryBrush.panel:boundaryBrush.twoMetrePanel;
                case Tool.Props:return propPrefab;
                case Tool.Anchor:return attachmentBrush;
                case Tool.Roof:return RoofPaletteMaterial();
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
            int columns=Mathf.Max(1,Mathf.FloorToInt(PaletteGridWidth/94));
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
