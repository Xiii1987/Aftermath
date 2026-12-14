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
        readonly Dictionary<string,Texture2D> cataloguePreviews=new Dictionary<string,Texture2D>();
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
        struct CatalogueTile{internal string name;internal Texture image;internal bool selected;internal Action choose;}
        Texture AssetThumbnail(Object asset){
            Texture thumb=AssetPreview.GetAssetPreview(asset);
            if(thumb==null){thumb=AssetPreview.GetMiniThumbnail(asset);if(AssetPreview.IsLoadingAssetPreview(asset.GetEntityId()))Repaint();}
            return thumb;
        }
        void DrawCatalogue(List<CatalogueTile> tiles){
            int columns=Mathf.Max(1,Mathf.FloorToInt((position.width-inspectorWidth)*.55f/94));
            for(int i=0;i<tiles.Count;){
                EditorGUILayout.BeginHorizontal();
                for(int col=0;col<columns&&i<tiles.Count;col++,i++){
                    var t=tiles[i];EditorGUILayout.BeginVertical(GUILayout.Width(88));
                    var old=GUI.backgroundColor;if(t.selected)GUI.backgroundColor=new Color(.45f,.8f,.65f);
                    if(GUILayout.Button(t.image!=null?new GUIContent(t.image,t.name):new GUIContent("Preview",t.name),GUILayout.Width(84),GUILayout.Height(58)))t.choose();
                    GUI.backgroundColor=old;GUILayout.Label(t.name,EditorStyles.wordWrappedMiniLabel,GUILayout.Width(84));EditorGUILayout.EndVertical();
                }
                GUILayout.FlexibleSpace();EditorGUILayout.EndHorizontal();
            }
        }
        void DrawOpeningCatalogue(){
            var list=new List<CatalogueTile>();var presets=OpeningPresets;
            for(int i=0;i<presets.Length;i++){
                int index=i;var p=presets[i];list.Add(new CatalogueTile{name=p.name,image=PresetThumbnail(p,tool==Tool.Door),selected=openingPrefab==null&&openingChoice==i,choose=()=>ChooseOpeningPreset(index)});
            }
            foreach(var prefab in FindCategoryAssets(OpeningCategoryFolder)){
                if(prefab==null)continue;var asset=prefab;
                list.Add(new CatalogueTile{name=asset.name,image=AssetThumbnail(asset),selected=openingPrefab==asset,choose=()=>ChooseOpeningModel(asset)});
            }
            DrawCatalogue(list);
        }
        void DrawFurnitureCatalogue(){
            var list=new List<CatalogueTile>();
            foreach(var p in pieces){
                if(p==null||p.layer!=BuildingLayer.Props)continue;var piece=p;
                list.Add(new CatalogueTile{name=piece.Label,image=FurnitureThumbnail(piece),selected=propPrefab==null&&plotBrush==piece,choose=()=>{
                    if(replaceFurniture&&SelectedProp!=null&&SelectedProp.piece==piece){Change("Restore furniture placeholder");SelectedProp.prefab=null;}
                    replaceFurniture=false;propPrefab=null;plotBrush=piece;
                }});
            }
            foreach(var prefab in furniture){
                if(prefab==null)continue;var asset=prefab;
                list.Add(new CatalogueTile{name=asset.name,image=AssetThumbnail(asset),selected=propPrefab==asset,choose=()=>ChooseFurnitureModel(asset)});
            }
            DrawCatalogue(list);
        }
        Texture2D MakeCatalogueImage(string key,Action<Action<int,int,int,int,Color>> draw){
            if(cataloguePreviews.TryGetValue(key,out var cached)&&cached!=null)return cached;
            const int w=80,h=54;var pixels=new Color[w*h];
            for(int i=0;i<pixels.Length;i++)pixels[i]=new Color(.20f,.22f,.23f);
            void Fill(int x,int y,int width,int height,Color c){
                for(int py=Mathf.Max(0,y);py<Mathf.Min(h,y+height);py++)
                    for(int px=Mathf.Max(0,x);px<Mathf.Min(w,x+width);px++)pixels[py*w+px]=c;
            }
            draw(Fill);
            var tex=new Texture2D(w,h,TextureFormat.RGBA32,false){hideFlags=HideFlags.HideAndDontSave,filterMode=FilterMode.Point,name=key};
            tex.SetPixels(pixels);tex.Apply(false,true);cataloguePreviews[key]=tex;return tex;
        }
        Texture2D PresetThumbnail(WorkshopOpenings.Preset p,bool door){
            return MakeCatalogueImage((door?"door:":"window:")+p.name,fill=>{
                var frame=new Color(.73f,.70f,.64f);var glass=new Color(.38f,.57f,.65f);var panel=new Color(.34f,.42f,.39f);
                float scale=Mathf.Min(64/Mathf.Max(.1f,p.width),42/Mathf.Max(.1f,p.height));
                int w=Mathf.RoundToInt(p.width*scale),h=Mathf.RoundToInt(p.height*scale),x=(80-w)/2,y=(54-h)/2;
                fill(x,y,w,h,frame);fill(x+3,y+3,w-6,h-6,door&&p.style!=WorkshopOpeningStyle.GlassDouble?panel:glass);
                if(!door){
                    if(w>24)fill(x+w/2-1,y+2,2,h-4,frame);
                    if(p.name!="Shopfront"&&h>23)fill(x+2,y+h/2-1,w-4,2,frame);
                    fill(x+5,y+h-8,Mathf.Max(1,w-10),2,new Color(.62f,.74f,.77f));
                }else if(p.style==WorkshopOpeningStyle.Shutter||p.name=="Garage door"){
                    for(int yy=y+5;yy<y+h-3;yy+=4)fill(x+3,yy,w-6,1,frame*.72f);
                }else if(p.span>1){
                    fill(x+w/2-1,y+2,2,h-4,frame);fill(x+w/2-6,y+h/2,3,2,frame);fill(x+w/2+3,y+h/2,3,2,frame);
                }else{fill(x+6,y+h/2,w-12,Mathf.Max(1,h/2-6),glass);fill(x+w-7,y+h/2-2,3,2,frame);}
            });
        }
        Texture2D FurnitureThumbnail(BuildingPiece piece){
            string label=piece.Label;
            return MakeCatalogueImage("furniture:"+label,fill=>{
                var color=piece.placeholderColor;var edge=new Color(color.r*.68f,color.g*.68f,color.b*.68f);
                var pale=new Color(Mathf.Min(1,color.r+.2f),Mathf.Min(1,color.g+.2f),Mathf.Min(1,color.b+.2f));
                if(label=="Bed"){fill(20,7,40,40,edge);fill(23,10,34,34,color);fill(26,34,28,10,pale);}
                else if(label=="Sofa"){fill(12,13,56,30,edge);fill(18,17,44,20,color);fill(18,34,44,8,pale);fill(39,17,2,17,edge);}
                else if(label=="Toilet"){fill(28,31,24,14,pale);fill(25,10,30,25,color);fill(30,14,20,17,edge);fill(33,17,14,11,pale);}
                else if(label=="Table"){fill(14,13,52,29,edge);fill(17,16,46,24,color);fill(18,7,5,7,pale);fill(57,7,5,7,pale);}
                else if(label=="Cupboard"){fill(22,7,36,40,edge);fill(25,10,30,34,color);fill(39,10,2,34,edge);fill(35,26,3,2,pale);fill(42,26,3,2,pale);}
                else {fill(10,13,60,27,edge);fill(13,17,54,24,color);fill(13,35,54,7,pale);}
            });
        }
        void ReleaseCataloguePreviews(){
            foreach(var tex in cataloguePreviews.Values)if(tex!=null)DestroyImmediate(tex);cataloguePreviews.Clear();
        }
    }
}
