using System;
using System.Linq;
using System.Collections.Generic;
using UnityEngine;
using UnityEditor;

namespace Aftermath.BuildingWorkshop.Editor
{
    public sealed partial class WorkshopWindow
    {
        ShopfrontPreset frontPreset;
        FrontPart newPart=FrontPart.Pilaster,uvPart;
        ShopFace uvFace;
        int frontIndex,selectionA,selectionB,fontPercent=100;
        Color tagColour=Color.white;
        bool partsOpen=true,materialList,localFaces;
        string selectedTemplate;
        void FrontConstruction(WorkshopWall first,ref ShopFront s,bool editing){
            using(new EditorGUILayout.HorizontalScope()){
                frontPreset=(ShopfrontPreset)EditorGUILayout.ObjectField(frontPreset,typeof(ShopfrontPreset),false);
                using(new EditorGUI.DisabledScope(!frontPreset||frontPreset.layout==null)){
                    if(GUILayout.Button("Apply",GUILayout.Width(55))){
                        var copy=frontPreset.layout.Copy();
                        if(copy.manual&&copy.span!=s.span)EditorUtility.DisplayDialog("Run width","Manual presets need a "+copy.span+" tile frontage.","OK");
                        else{copy.span=s.span;s=copy;ClearDetailMaterialPicker();GUI.changed=true;}
                    }
                }
                if(GUILayout.Button("Save as",GUILayout.Width(70))){
                    var path=EditorUtility.SaveFilePanelInProject("Save shopfront preset","Shopfront","asset","Choose a new asset");
                    if(!string.IsNullOrEmpty(path)&&!AssetDatabase.LoadMainAssetAtPath(path)){
                        frontPreset=CreateInstance<ShopfrontPreset>();frontPreset.layout=s.Copy();
                        AssetDatabase.CreateAsset(frontPreset,path);AssetDatabase.SaveAssets();
                    }
                }
            }
            if(!editing)return;
            if(!s.manual){
                if(GUILayout.Button("Convert generated layout to editable pieces")){
                    s.pieces=WorkshopGeometry.EditableFront(draft,first);s.manual=true;frontIndex=0;GUI.changed=true;
                }
            }else if(GUILayout.Button("Use automatic layout")&&EditorUtility.DisplayDialog("Regenerate surround?","Replace the manual pieces using the current openings.","Regenerate","Cancel")){
                s.manual=false;s.pieces.Clear();ClearDetailMaterialPicker();GUI.changed=true;
            }
            if(!(partsOpen=ShopFoldout(partsOpen,"Visible parts")))return;
            foreach(FrontPart part in Enum.GetValues(typeof(FrontPart))){
                int bit=1<<(int)part;
                if(EditorGUILayout.Toggle(part.ToString(),s.Visible(part)))s.hiddenParts&=~bit;else s.hiddenParts|=bit;
            }
        }
        void ManualPieces(ShopFront s){
            using(new EditorGUILayout.HorizontalScope()){
                newPart=(FrontPart)EditorGUILayout.EnumPopup(newPart);
                if(GUILayout.Button("+ Piece")){
                    bool rail=newPart==FrontPart.Fascia||newPart==FrontPart.Cornice||newPart==FrontPart.Stallriser;
                    s.pieces.Add(new FrontPiece{part=newPart,horizontal=rail,width=rail?s.span:.12f,height=rail?.3f:draft.wallHeight-.3f,
                        bottom=newPart==FrontPart.Fascia?draft.wallHeight-.3f:newPart==FrontPart.Cornice?draft.wallHeight:0});
                    frontIndex=s.pieces.Count-1;s.hiddenParts&=~(1<<(int)newPart);GUI.changed=true;
                }
            }
            if(s.pieces.Count==0)return;
            frontIndex=EditorGUILayout.Popup("Edit piece",Mathf.Clamp(frontIndex,0,s.pieces.Count-1),
                s.pieces.Select((item,i)=>$"{i+1}  {item.part} ({item.x:0.##}, {item.bottom:0.##})").ToArray());
            var p=s.pieces[frontIndex];
            p.hidden=EditorGUILayout.Toggle("Hide piece",p.hidden);
            p.x=EditorGUILayout.FloatField("Start (m)",p.x);
            p.bottom=EditorGUILayout.FloatField("Bottom (m)",p.bottom);
            p.width=Mathf.Max(.005f,EditorGUILayout.FloatField("Width (m)",p.width));
            p.height=Mathf.Max(.005f,EditorGUILayout.FloatField("Height (m)",p.height));
            p.depth=EditorGUILayout.Slider("Projection (m)",p.depth,.002f,.3f);
            p.horizontal=EditorGUILayout.Toggle("Horizontal profile",p.horizontal);
            p.profile=(ShopTrimProfile)EditorGUILayout.EnumPopup("Profile",p.profile);
            if(p.profile!=ShopTrimProfile.Square)p.relief=EditorGUILayout.Slider("Relief",p.relief,0,1);
            int count=EditorGUILayout.IntSlider("Repeat",p.count,1,64);
            if(count>1&&p.count<=1&&p.step==Vector2.zero)p.step=new Vector2((s.span-p.width-p.x)/(count-1),0);
            p.count=count;
            if(count>1){
                p.step=EditorGUILayout.Vector2Field("Repeat step (m)",p.step);
                if(GUILayout.Button("Distribute across frontage")){p.step=new Vector2((s.span-p.width-p.x)/(count-1),0);GUI.changed=true;}
            }
            using(new EditorGUILayout.HorizontalScope()){
                if(GUILayout.Button("Duplicate piece")){var copy=p.Copy();copy.x+=p.width;s.pieces.Add(copy);frontIndex=s.pieces.Count-1;GUI.changed=true;}
                if(GUILayout.Button("Remove piece")){s.pieces.RemoveAt(frontIndex);ClearDetailMaterialPicker();GUI.changed=true;}
            }
        }
        void SurfaceMapping(ShopFront s){
            s.sharedFrontUV=EditorGUILayout.Toggle("Shared front layout",s.sharedFrontUV);
            bool local=s.manual&&s.pieces.Count>0&&(localFaces=EditorGUILayout.Toggle("Selected piece only",localFaces));
            var list=s.faces;
            if(local){
                var piece=s.pieces[Mathf.Clamp(frontIndex,0,s.pieces.Count-1)];list=piece.faces;uvPart=piece.part;
            }else uvPart=(FrontPart)EditorGUILayout.EnumPopup("Part",uvPart);
            uvFace=(ShopFace)EditorGUILayout.EnumPopup("Face",uvFace);
            var rule=list.Find(f=>f.part==uvPart&&f.face==uvFace);
            if(rule==null){
                if(GUILayout.Button("Override UVs")){list.Add(new FrontUV{part=uvPart,face=uvFace});GUI.changed=true;}
                return;
            }
            int mapping=EditorGUILayout.Popup("Mapping",rule.metres?1:rule.stretch?2:0,new[]{"Original","Metres","Stretch to fit"});
            rule.metres=mapping==1;rule.stretch=mapping==2;
            rule.tiling=EditorGUILayout.Vector2Field("Tiling",rule.tiling);rule.offset=EditorGUILayout.Vector2Field("Offset",rule.offset);
            rule.angle=EditorGUILayout.FloatField("Rotation (°)",rule.angle);
            rule.flipU=EditorGUILayout.Toggle("Flip U",rule.flipU);rule.flipV=EditorGUILayout.Toggle("Flip V",rule.flipV);
            if(GUILayout.Button("Reset UVs")){list.Remove(rule);GUI.changed=true;}
        }
        void FormatSign(ShopFront s){
            if(s.signMode==ShopSignMode.Legacy)return;
            if(s.signMode!=ShopSignMode.RichText){
                s.artwork=(Texture2D)EditorGUILayout.ObjectField("Artwork",s.artwork,typeof(Texture2D),false);
                s.keepAspect=EditorGUILayout.Toggle("Preserve aspect",s.keepAspect);
                s.imageOffset=EditorGUILayout.Vector2Field("Image offset",s.imageOffset);
                s.imageScale=EditorGUILayout.Vector2Field("Image scale",s.imageScale);
            }
            if(s.signMode==ShopSignMode.Image)return;
            s.typeface=(TMPro.TMP_FontAsset)EditorGUILayout.ObjectField("TMP font",s.typeface,typeof(TMPro.TMP_FontAsset),false);
            if(!s.typeface)EditorGUILayout.HelpBox("Uses the project's default TMP font. Assign a font if TMP Essential Resources are missing.",MessageType.Info);
            const string control="AftermathSignText";
            GUI.SetNextControlName(control);
            var rect=GUILayoutUtility.GetRect(100,96,GUILayout.ExpandWidth(true));
            s.template=GUI.TextArea(rect,s.template??"");
            if(GUI.GetNameOfFocusedControl()==control&&Event.current.type==EventType.Repaint){
                var editor=(TextEditor)GUIUtility.GetStateObject(typeof(TextEditor),GUIUtility.keyboardControl);
                selectionA=Mathf.Min(editor.cursorIndex,editor.selectIndex);selectionB=Mathf.Max(editor.cursorIndex,editor.selectIndex);
                selectedTemplate=s.template;
            }
            void Wrap(string start,string end){
                string text=s.template;
                int a=selectedTemplate==text?Mathf.Clamp(selectionA,0,text.Length):text.Length;
                int b=selectedTemplate==text?Mathf.Clamp(selectionB,a,text.Length):a;
                s.template=text.Substring(0,a)+start+text.Substring(a,b-a)+end+text.Substring(b);
                GUI.FocusControl(null);GUI.changed=true;selectedTemplate=null;
            }
            using(new EditorGUILayout.HorizontalScope()){
                if(GUILayout.Button("B"))Wrap("<b>","</b>");
                if(GUILayout.Button("I"))Wrap("<i>","</i>");
                if(GUILayout.Button("U"))Wrap("<u>","</u>");
                fontPercent=Mathf.Clamp(EditorGUILayout.IntField(fontPercent,GUILayout.Width(48)),1,999);
                if(GUILayout.Button("Size %"))Wrap("<size="+fontPercent+"%>","</size>");
                tagColour=EditorGUILayout.ColorField(tagColour,GUILayout.Width(48));
                if(GUILayout.Button("Colour"))Wrap("<color=#"+ColorUtility.ToHtmlStringRGBA(tagColour)+">","</color>");
            }
            if(GUILayout.Button("Insert {BusinessName}"))Wrap("{BusinessName}","");
            s.autoFit=EditorGUILayout.Toggle("Auto fit",s.autoFit);
            s.fontSize=EditorGUILayout.Slider(s.autoFit?"Maximum size":"Font size",s.fontSize,1,250);
            s.alignment=(TMPro.TextAlignmentOptions)EditorGUILayout.EnumPopup("Alignment",s.alignment);
            s.wrap=EditorGUILayout.Toggle("Word wrap",s.wrap);
            s.spacing=EditorGUILayout.FloatField("Character spacing",s.spacing);
            s.wordGap=EditorGUILayout.FloatField("Word spacing",s.wordGap);
            s.lineGap=EditorGUILayout.FloatField("Line spacing",s.lineGap);
            s.textBounds=Vector2.Max(Vector2.one*.01f,EditorGUILayout.Vector2Field("Bounds scale",s.textBounds));
            s.textAngle=EditorGUILayout.FloatField("Rotation (°)",s.textAngle);
            s.textDepth=EditorGUILayout.Slider("Extra projection",s.textDepth,0,.3f);
            s.outline=EditorGUILayout.Slider("Outline",s.outline,0,1);
            s.shadow=EditorGUILayout.Toggle("Shadow",s.shadow);
            if(s.shadow){
                s.shadowOffset=EditorGUILayout.Vector2Field("Shadow offset",s.shadowOffset);
                s.shadowColour=EditorGUILayout.ColorField("Shadow colour",s.shadowColour);
            }
            if(s.outline>0)s.outlineColour=EditorGUILayout.ColorField("Outline colour",s.outlineColour);
        }
    }
}
