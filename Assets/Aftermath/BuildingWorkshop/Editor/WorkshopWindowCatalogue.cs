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
        [SerializeField] float doorIconSize=84,windowIconSize=84,furnitureIconSize=84;
        Object hoverAsset,frameHoverAsset;string hoverLabel;double hoverSince;Vector2 hoverScreen;
        readonly Dictionary<Object,Texture2D> fallbackPreviews=new Dictionary<Object,Texture2D>();
        readonly Dictionary<GameObject,Texture2D> modelThumbnails=new Dictionary<GameObject,Texture2D>();
        readonly Queue<GameObject> thumbnailQueue=new Queue<GameObject>();
        readonly HashSet<GameObject> queuedThumbnails=new HashSet<GameObject>();
        // Draw only meshes with temporary albedo materials; never instantiate or edit the source prefab.
        static Texture2D RenderModelThumbnail(GameObject asset){
            var meshes=new List<(Mesh mesh,Matrix4x4 matrix,Material[] materials)>();
            var root=asset.transform.worldToLocalMatrix;
            foreach(var filter in asset.GetComponentsInChildren<MeshFilter>(true)){
                var renderer=filter.GetComponent<MeshRenderer>();
                if(filter.sharedMesh&&renderer&&renderer.enabled&&filter.gameObject.activeSelf)
                    meshes.Add((filter.sharedMesh,root*filter.transform.localToWorldMatrix,renderer.sharedMaterials));
            }
            foreach(var renderer in asset.GetComponentsInChildren<SkinnedMeshRenderer>(true))
                if(renderer.sharedMesh&&renderer.enabled&&renderer.gameObject.activeSelf)
                    meshes.Add((renderer.sharedMesh,root*renderer.transform.localToWorldMatrix,renderer.sharedMaterials));
            if(meshes.Count==0)return null;
            Bounds bounds=default;bool init=false;
            foreach(var item in meshes){
                var box=item.mesh.bounds;
                for(int i=0;i<8;i++){
                    var p=box.center+Vector3.Scale(box.extents,new Vector3((i&1)==0?-1:1,(i&2)==0?-1:1,(i&4)==0?-1:1));
                    p=item.matrix.MultiplyPoint3x4(p);
                    if(!init){bounds=new Bounds(p,Vector3.zero);init=true;}else bounds.Encapsulate(p);
                }
            }
            float radius=Mathf.Max(.01f,bounds.extents.magnitude);
            var shader=Shader.Find("Universal Render Pipeline/Lit");
            if(!shader||!shader.isSupported)shader=Shader.Find("Standard");
            if(!shader||!shader.isSupported)return null;
            var materials=new Dictionary<Material,Material>();Material fallback=null;
            var preview=new PreviewRenderUtility();
            try{
                Material Albedo(Material source){
                    if(source&&materials.TryGetValue(source,out var existing))return existing;
                    if(!source&&fallback)return fallback;
                    var result=new Material(shader){hideFlags=HideFlags.HideAndDontSave};
                    Texture tex=null;Color tint=Color.white;
                    if(source){
                        if(source.HasProperty("_BaseMap"))tex=source.GetTexture("_BaseMap");
                        if(!tex&&source.HasProperty("_MainTex"))tex=source.GetTexture("_MainTex");
                        if(source.HasProperty("_BaseColor"))tint=source.GetColor("_BaseColor");
                        else if(source.HasProperty("_Color"))tint=source.GetColor("_Color");
                    }
                    tint.a=1;
                    result.color=tint;result.mainTexture=tex;
                    if(result.HasProperty("_BaseMap")){
                        result.SetTexture("_BaseMap",tex);result.SetColor("_BaseColor",tint);
                    }
                    if(tex&&source){
                        string property=source.HasProperty("_BaseMap")&&source.GetTexture("_BaseMap")?"_BaseMap":"_MainTex";
                        if(source.HasProperty(property)){result.mainTextureScale=source.GetTextureScale(property);result.mainTextureOffset=source.GetTextureOffset(property);}
                    }
                    if(result.HasProperty("_Smoothness"))result.SetFloat("_Smoothness",.15f);
                    if(result.HasProperty("_Glossiness"))result.SetFloat("_Glossiness",.15f);
                    if(result.HasProperty("_Metallic"))result.SetFloat("_Metallic",0);
                    if(result.HasProperty("_Cull"))result.SetFloat("_Cull",0);
                    if(source)materials[source]=result;else fallback=result;
                    return result;
                }
                var size=bounds.size;
                // Thin imported doors/windows sometimes lie on XZ or YZ instead of XY.
                // Choose a view facing the broad surface, preserving the model's upright axis.
                Vector3 direction=new Vector3(.45f,.28f,-1),up=Vector3.up;
                if(size.y<Mathf.Min(size.x,size.z)*.35f){direction=new Vector3(.22f,1,-.18f);up=Vector3.forward;}
                else if(size.x<Mathf.Min(size.y,size.z)*.35f)direction=new Vector3(-1,.12f,.22f);
                else if(size.z<Mathf.Min(size.x,size.y)*.35f)direction=new Vector3(.15f,.09f,-1);
                var camera=preview.camera;camera.clearFlags=CameraClearFlags.Color;camera.backgroundColor=new Color(.20f,.21f,.23f,1);
                camera.orthographic=true;camera.orthographicSize=radius*1.08f;
                camera.transform.position=bounds.center+direction.normalized*radius*3;
                camera.transform.rotation=Quaternion.LookRotation(bounds.center-camera.transform.position,up);
                camera.nearClipPlane=Mathf.Max(.0001f,radius*.01f);camera.farClipPlane=radius*6;
                preview.ambientColor=new Color(.65f,.65f,.65f);
                preview.lights[0].intensity=1.2f;preview.lights[0].transform.rotation=camera.transform.rotation*Quaternion.Euler(35,-35,0);
                preview.lights[1].intensity=.65f;preview.lights[1].transform.rotation=camera.transform.rotation*Quaternion.Euler(330,145,0);
                preview.BeginStaticPreview(new Rect(0,0,160,160));
                foreach(var item in meshes)for(int i=0;i<item.mesh.subMeshCount;i++)
                    preview.DrawMesh(item.mesh,item.matrix,Albedo(i<item.materials.Length?item.materials[i]:null),i);
                preview.Render(true,false);
                return preview.EndStaticPreview();
            }finally{
                preview.Cleanup();
                foreach(var material in materials.Values)DestroyImmediate(material);
                if(fallback)DestroyImmediate(fallback);
            }
        }
        Texture ModelThumbnail(GameObject asset){
            if(modelThumbnails.TryGetValue(asset,out var thumb))
                return thumb!=null?thumb:AssetPreview.GetMiniThumbnail(asset);
            if(queuedThumbnails.Add(asset))thumbnailQueue.Enqueue(asset);
            cataloguePreviewPending=true;
            return AssetPreview.GetMiniThumbnail(asset);
        }
        void ProcessThumbnailQueue(){
            // Limit the preview cost per editor tick when browsing large libraries.
            for(int i=0;i<2&&thumbnailQueue.Count>0;i++){
                var asset=thumbnailQueue.Dequeue();queuedThumbnails.Remove(asset);
                if(!asset)continue;
                Texture2D thumb=null;
                try{thumb=RenderModelThumbnail(asset);}catch(Exception ex){Debug.LogWarning("Workshop thumbnail "+asset.name+": "+ex.Message);}
                modelThumbnails[asset]=thumb;
            }
            if(thumbnailQueue.Count>0)cataloguePreviewPending=true;
        }
        void TrackAssetHover(Object asset,string label,Rect rect){
            if(asset==null||Event.current.type!=EventType.Repaint||!rect.Contains(Event.current.mousePosition))return;
            frameHoverAsset=asset;hoverLabel=label;hoverScreen=GUIUtility.GUIToScreenPoint(Event.current.mousePosition);
        }
        void DrawAssetHover(){
            if(Event.current.type!=EventType.Repaint)return;
            if(frameHoverAsset!=hoverAsset){hoverAsset=frameHoverAsset;hoverSince=EditorApplication.timeSinceStartup;}
            if(hoverAsset==null||EditorApplication.timeSinceStartup-hoverSince<.4)return;
            var thumb=AssetThumbnail(hoverAsset);if(thumb==null)return;
            var cursor=GUIUtility.ScreenToGUIPoint(hoverScreen);const float size=220;
            float x=Mathf.Clamp(cursor.x+18,0,Mathf.Max(0,position.width-size-12)),y=Mathf.Max(0,cursor.y-size-48);
            GUI.Box(new Rect(x,y,size+8,size+34),GUIContent.none,EditorStyles.helpBox);
            GUI.DrawTexture(new Rect(x+4,y+4,size,size),thumb,ScaleMode.ScaleToFit);
            GUI.Label(new Rect(x+5,y+size+6,size,24),hoverLabel,EditorStyles.wordWrappedMiniLabel);
        }
        bool HasOpeningSelection=>openingPrefab!=null||openingChoice>=0;
        [SerializeField] int openingTileSpan=1;
        [SerializeField] Vector3 openingRotation;
        WorkshopOpenings.Preset[] OpeningPresets=>tool==Tool.Door?WorkshopOpenings.Doors:WorkshopOpenings.Windows;
        void ChooseOpeningPreset(int index){
            selectOnly=layerErase=false;
            openingChoice=index;openingPrefab=null;var p=OpeningPresets[index];openingWidth=p.width;openingHeight=p.height;openingSill=p.sill;openingTileSpan=p.span;openingRotation=Vector3.zero;
            status="Selected "+OpeningPresets[index].name;Repaint();
        }
        void ChooseOpeningModel(GameObject asset){
            selectOnly=layerErase=false;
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
            openingHeight=Mathf.Clamp(EditorGUILayout.DelayedFloatField("Height (m)",openingHeight>0?openingHeight:preset.height),.1f,Mathf.Max(.1f,draft.OpeningCeiling-openingSill));
            if(openingHeight+openingSill>draft.wallHeight)
                EditorGUILayout.HelpBox("Cuts aligned walls above. Edit or remove the opening on this storey.",MessageType.Info);
            if(openingPrefab!=null){
                openingRotation=EditorGUILayout.Vector3Field("Model rotation offset",openingRotation);
                GUILayout.Label("Rotation is local to the opening. For a flat model try X = 90 or -90.",EditorStyles.wordWrappedMiniLabel);
                if(GUILayout.Button("Save asset settings")){
                    WorkshopOpeningAssetSettings.Save(openingPrefab,CurrentOpening());
                    status="Saved opening settings for "+openingPrefab.name;
                }
            }
            GUILayout.Label("Width cuts the hole; span reserves wall tiles. Corners and junctions require clearance.",EditorStyles.wordWrappedMiniLabel);
            if(tool==Tool.Window)GUILayout.Label("For a bay, place a window, select it, then use Bay window under Opening Architectural Detail.",EditorStyles.wordWrappedMiniLabel);
            if(GUILayout.Button("Clear selection")){openingChoice=-1;openingPrefab=null;}
        }
        void ChooseFurnitureModel(GameObject asset){
            if(asset==null)return;selectOnly=layerErase=false;furnitureAction=PropAction.Place;propPrefab=asset;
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
            propRotation=SuiteNavigation.IntSlider("Rotation (90°)",propRotation,0,3);
            if(GUILayout.Button("Clear selection")){propPrefab=null;plotBrush=null;replaceFurniture=false;}
        }
        struct CatalogueTile{internal string name;internal Object asset;internal bool selected;internal Action choose;}
        Texture AssetThumbnail(Object asset){
            if(asset==null)return null;
            if(asset is GameObject model)return ModelThumbnail(model);
            if(asset is Material mat&&mat.shader&&mat.shader.name=="Aftermath/Stylise/World"){
                var albedo=mat.GetTexture("_BaseMap");
                if(albedo)return albedo;
            }
            var thumb=AssetPreview.GetAssetPreview(asset);
            if(thumb==null&&AssetPreview.IsLoadingAssetPreview(asset.GetEntityId()))cataloguePreviewPending=true;
            if(thumb!=null)return thumb;
            if(!AssetPreview.IsLoadingAssetPreview(asset.GetEntityId())&&!fallbackPreviews.TryGetValue(asset,out thumb)){
                UnityEditor.Editor editor=null;
                try{editor=UnityEditor.Editor.CreateEditor(asset);if(editor!=null)thumb=editor.RenderStaticPreview(AssetDatabase.GetAssetPath(asset),null,128,128);}
                catch(System.Exception){thumb=null;}
                finally{if(editor!=null)DestroyImmediate(editor);}
                fallbackPreviews[asset]=thumb;
            }
            return thumb!=null?thumb:AssetPreview.GetMiniThumbnail(asset);
        }
        void OnInspectorUpdate(){
            if(!cataloguePreviewPending&&page!=Page.Lighting&&hoverAsset==null)return;
            cataloguePreviewPending=false;
            ProcessThumbnailQueue();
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
                case Tool.Outdoor:return gardenSelection?.prefab??gardenBrush.prefab;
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
            if(asset!=catalogueViewerAsset||catalogueViewer==null&&asset!=null&&!(asset is GameObject)){
                if(catalogueViewer!=null)DestroyImmediate(catalogueViewer);
                catalogueViewer=null;catalogueViewerAsset=asset;
                if(asset!=null&&!(asset is GameObject))catalogueViewer=UnityEditor.Editor.CreateEditor(asset);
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
            float size=tool==Tool.Door?doorIconSize:tool==Tool.Window?windowIconSize:furnitureIconSize;
            using(new EditorGUILayout.HorizontalScope()){GUILayout.FlexibleSpace();GUILayout.Label(size<=28?"List":"Icon size",EditorStyles.miniLabel);size=GUILayout.HorizontalSlider(size,20,144,GUILayout.Width(110));}
            if(tool==Tool.Door)doorIconSize=size;else if(tool==Tool.Window)windowIconSize=size;else furnitureIconSize=size;
            if(size<=28){
                var style=new GUIStyle(EditorStyles.miniButton){alignment=TextAnchor.MiddleLeft,imagePosition=ImagePosition.ImageLeft};
                foreach(var t in tiles){var old=GUI.backgroundColor;if(t.selected)GUI.backgroundColor=SuiteNavigation.Selected;
                    if(GUILayout.Button(new GUIContent(t.name,t.asset?AssetThumbnail(t.asset):null),style,GUILayout.Height(24)))t.choose();
                    TrackAssetHover(t.asset,t.name,GUILayoutUtility.GetLastRect());GUI.backgroundColor=old;}
                return;
            }
            size=Mathf.Max(36,size);
            int columns=Mathf.Max(1,Mathf.FloorToInt(PaletteGridWidth/(size+10)));
            for(int i=0;i<tiles.Count;){
                EditorGUILayout.BeginHorizontal();
                for(int col=0;col<columns&&i<tiles.Count;col++,i++){
                    var t=tiles[i];EditorGUILayout.BeginVertical(GUILayout.Width(size+4));
                    var old=GUI.backgroundColor;if(t.selected)GUI.backgroundColor=new Color(.45f,.8f,.65f);
                    if(GUILayout.Button(t.asset!=null?AssetTileContent(t.asset,t.name):new GUIContent("Procedural",t.name+" — built by Workshop, no prefab"),GUILayout.Width(size),GUILayout.Height(size*.69f)))t.choose();
                    TrackAssetHover(t.asset,t.name,GUILayoutUtility.GetLastRect());GUI.backgroundColor=old;GUILayout.Label(t.name,EditorStyles.wordWrappedMiniLabel,GUILayout.Width(size));EditorGUILayout.EndVertical();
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
            foreach(var t in fallbackPreviews.Values)if(t!=null)DestroyImmediate(t);fallbackPreviews.Clear();
            foreach(var t in modelThumbnails.Values)if(t!=null)DestroyImmediate(t);modelThumbnails.Clear();
            thumbnailQueue.Clear();queuedThumbnails.Clear();hoverAsset=frameHoverAsset=null;
        }
    }
}
