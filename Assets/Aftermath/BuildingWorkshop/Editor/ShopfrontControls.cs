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
        ShopFace uvFace;
        int frontIndex,selectionA,selectionB,fontPercent=100;
        int borderPieceIndex=-1;
        Color tagColour=Color.white;
        bool localFaces;
        FrontPart focusPart=FrontPart.Fascia;
        readonly Dictionary<string,bool> frontGroups=new Dictionary<string,bool>();
        bool FrontGroup(string title,bool defaultOpen=true,string key=null){
            bool changed=GUI.changed;
            key=key??title;
            bool open=frontGroups.TryGetValue(key,out var value)?value:defaultOpen;
            open=EditorGUILayout.Foldout(open,title,true);
            frontGroups[key]=open;GUI.changed=changed;return open;
        }
        void FocusFrontPick(WorkshopGeometry.Pick pick){
            if(pick.wall==null||pick.wall.shop==null||(int)pick.surface<(int)WorkshopGeometry.Surface.ShopFascia)return;
            var part=(FrontPart)((int)pick.surface-(int)WorkshopGeometry.Surface.ShopFascia);
            focusPart=part==FrontPart.Border?FrontPart.Fascia:part;
            if(pick.piece!=null){
                int index=pick.wall.shop.pieces.IndexOf(pick.piece);
                if(part==FrontPart.Border)borderPieceIndex=index;else frontIndex=index;
            }
            shopInspectorTab=1;shopInspectorLeader=pick.wall;
            ClearDetailMaterialPicker();
        }
        static string FrontLabel(FrontPart part)=>part switch{
            FrontPart.Fascia=>"Sign",FrontPart.Pilaster=>"Pillars / pilasters",FrontPart.Frame=>"Opening surrounds",
            FrontPart.Panel=>"Main panel / infill",FrontPart.Stallriser=>"Stallrisers",FrontPart.Housing=>"Shutter housing",
            FrontPart.Border=>"Sign border",_=>part.ToString()
        };
        WorkshopWall diagramWall;
        WorkshopGeometry.Surface diagramSurface;

        void FrontDiagram(WorkshopWall wall,ShopFront s){
            bool changed=GUI.changed;
            var rect=GUILayoutUtility.GetRect(1,146,GUILayout.ExpandWidth(true));
            var ev=Event.current;
            var caption=new GUIStyle(EditorStyles.miniBoldLabel){alignment=TextAnchor.MiddleCenter};
            caption.normal.textColor=Color.white;
            EditorGUI.DrawRect(rect,new Color(.09f,.11f,.12f));
            FrontPart? hit=null;
            void Zone(FrontPart part,float x,float y,float width,float height,string label=""){
                var box=new Rect(rect.x+rect.width*x,rect.y+y,rect.width*width,height);
                bool active=s.Visible(part)&&(part!=FrontPart.Border||s.framed)&&(part!=FrontPart.Housing||s.shutters);
                bool hot=box.Contains(ev.mousePosition);
                if(hot)hit=part;
                Color tint=(part==focusPart||part==FrontPart.Border&&focusPart==FrontPart.Fascia)?new Color(.16f,.57f,.48f):new Color(.36f,.41f,.44f);
                if(!active)tint*=.55f;
                if(hot)tint=new Color(.22f,.59f,.76f);
                EditorGUI.DrawRect(box,tint);
                if(label.Length>0)GUI.Label(box,label,caption);
                EditorGUIUtility.AddCursorRect(box,MouseCursor.Link);
            }
            Zone(FrontPart.Cornice,.02f,3,.96f,17,"CORNICE");
            Zone(FrontPart.Border,.04f,22,.92f,42);
            Zone(FrontPart.Fascia,.09f,29,.82f,28,"SIGN");
            Zone(FrontPart.Pilaster,.04f,66,.07f,76);
            Zone(FrontPart.Pilaster,.89f,66,.07f,76);
            Zone(FrontPart.Housing,.12f,66,.76f,16,"SHUTTER HOUSING");
            Zone(FrontPart.Frame,.12f,84,.76f,58);
            EditorGUI.DrawRect(new Rect(rect.x+rect.width*.14f,rect.y+89,rect.width*.41f,28),new Color(.14f,.24f,.29f));
            EditorGUI.DrawRect(new Rect(rect.x+rect.width*.63f,rect.y+89,rect.width*.23f,53),new Color(.14f,.24f,.29f));
            Zone(FrontPart.Panel,.57f,84,.04f,58);
            Zone(FrontPart.Stallriser,.14f,120,.41f,22,"STALLRISER");
            if(ev.type==EventType.Repaint&&hit.HasValue){
                diagramWall=wall;diagramSurface=(WorkshopGeometry.Surface)((int)WorkshopGeometry.Surface.ShopFascia+(int)hit.Value);
            }
            if(ev.type==EventType.MouseDown&&ev.button==0&&hit.HasValue){
                focusPart=hit.Value==FrontPart.Border?FrontPart.Fascia:hit.Value;
                if(s.manual){
                    int index=s.pieces.FindIndex(piece=>piece.part==focusPart);
                    if(index>=0)frontIndex=index;
                }
                ClearDetailMaterialPicker();ev.Use();Repaint();
            }
            // Shutters and narrow diagram targets remain reachable by keyboard/menu.
            var parts=new[]{FrontPart.Fascia,FrontPart.Cornice,FrontPart.Pilaster,FrontPart.Frame,FrontPart.Stallriser,FrontPart.Panel,FrontPart.Housing,FrontPart.Shutter};
            int current=Array.IndexOf(parts,focusPart);
            int selected=EditorGUILayout.Popup("Component",Mathf.Max(0,current),parts.Select(FrontLabel).ToArray());
            if(selected!=current){focusPart=parts[selected];ClearDetailMaterialPicker();Repaint();}
            EditorGUILayout.LabelField(FrontLabel(focusPart)+" properties",EditorStyles.boldLabel);
            GUI.changed=changed;
        }
        void BorderControls(ShopFront s){
            bool enabled=s.framed&&s.Visible(FrontPart.Border);
            bool next=EditorGUILayout.Toggle("Sign border",enabled);
            if(next!=enabled){s.framed=next;s.hiddenParts&=~(1<<(int)FrontPart.Border);}
            if(next){
                    s.borderWidth=SuiteNavigation.Slider("Border width, outside face (m)",s.borderWidth,.005f,.15f);
                    s.borderDepth=SuiteNavigation.Slider("Face recess (m)",s.borderDepth,0,.08f);
                    using(new EditorGUILayout.HorizontalScope()){
                        DrawProfileIcon(WorkshopGeometry.ShopProfile(s.borderProfile,1));
                        s.borderProfile=(ShopTrimProfile)EditorGUILayout.EnumPopup("Border profile",s.borderProfile);
                    }
            }
        }
        void FrontVisibility(ShopFront s){
            if(focusPart==FrontPart.Housing&&!s.manual)s.shutters=EditorGUILayout.Toggle("Shutter housings",s.shutters);
            int bit=1<<(int)focusPart;
            if(EditorGUILayout.Toggle("Show "+FrontLabel(focusPart),s.Visible(focusPart)))s.hiddenParts&=~bit;
            else s.hiddenParts|=bit;
        }

        void SignSpan(WorkshopWall wall,ShopFront s){
            WorkshopGeometry.SignBounds(s,out float centre,out float width);
            float span=s.span+2*s.overhang;
            EditorGUI.BeginChangeCheck();
            width=SuiteNavigation.Slider("Sign width (m)",width,.05f,span);
            float limit=(span-width)*.5f;
            float offset=limit>0?SuiteNavigation.Slider("Horizontal offset",centre-s.span*.5f,-limit,limit):0;
            if(EditorGUI.EndChangeCheck()){s.signWidth=width;s.signOffset=offset;}
            using(new EditorGUILayout.HorizontalScope()){
                if(GUILayout.Button("Fit frontage")){s.signWidth=s.signOffset=0;GUI.changed=true;}
                var holes=WorkshopGeometry.ShopOpenings(draft,wall,s);
                using(new EditorGUI.DisabledScope(holes.Count==0))if(GUILayout.Button("Fit openings")){
                    float left=Mathf.Max(0,holes.Min(h=>h.l)),right=Mathf.Min(s.span,holes.Max(h=>h.r));
                    s.signWidth=right-left;s.signOffset=(left+right-s.span)*.5f;GUI.changed=true;
                }
            }
        }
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
        }
        FrontPiece ManualPieces(ShopFront s,FrontPart part){
            var indices=Enumerable.Range(0,s.pieces.Count).Where(i=>s.pieces[i].part==part).ToList();
            ref int index=ref (part==FrontPart.Border?ref borderPieceIndex:ref frontIndex);
            if(GUILayout.Button("+ "+FrontLabel(part)+" piece")){
                bool rail=part==FrontPart.Fascia||part==FrontPart.Cornice||part==FrontPart.Stallriser||part==FrontPart.Border;
                s.pieces.Add(new FrontPiece{part=part,horizontal=rail,width=rail?s.span:.12f,height=rail?.3f:draft.wallHeight-.3f,
                    bottom=part==FrontPart.Fascia||part==FrontPart.Border?draft.wallHeight-.3f:part==FrontPart.Cornice?draft.wallHeight:0});
                index=s.pieces.Count-1;indices.Add(index);s.hiddenParts&=~(1<<(int)part);GUI.changed=true;
                ClearDetailMaterialPicker();
            }
            if(indices.Count==0)return null;
            int local=EditorGUILayout.Popup("Edit piece",Mathf.Max(0,indices.IndexOf(index)),
                indices.Select(i=>$"{i+1} ({s.pieces[i].x:0.##}, {s.pieces[i].bottom:0.##})").ToArray());
            if(index!=indices[local]){index=indices[local];ClearDetailMaterialPicker();}
            var p=s.pieces[index];
            int bit=1<<(int)p.part;
            if(EditorGUILayout.Toggle("Show all "+p.part,s.Visible(p.part)))s.hiddenParts&=~bit;else s.hiddenParts|=bit;
            p.hidden=EditorGUILayout.Toggle("Hide piece",p.hidden);
            p.x=EditorGUILayout.FloatField("Start (m)",p.x);
            p.bottom=EditorGUILayout.FloatField("Bottom (m)",p.bottom);
            p.width=Mathf.Max(.005f,EditorGUILayout.FloatField("Width (m)",p.width));
            p.height=Mathf.Max(.005f,EditorGUILayout.FloatField("Height (m)",p.height));
            p.depth=SuiteNavigation.Slider("Projection (m)",p.depth,.002f,.3f);
            p.horizontal=EditorGUILayout.Toggle("Horizontal profile",p.horizontal);
            p.profile=(ShopTrimProfile)EditorGUILayout.EnumPopup("Profile",p.profile);
            if(p.profile!=ShopTrimProfile.Square)p.relief=SuiteNavigation.Slider("Relief",p.relief,0,1);
            int count=SuiteNavigation.IntSlider("Repeat",p.count,1,64);
            if(count>1&&p.count<=1&&p.step==Vector2.zero)p.step=new Vector2((s.span-p.width-p.x)/(count-1),0);
            p.count=count;
            if(count>1){
                p.step=EditorGUILayout.Vector2Field("Repeat step (m)",p.step);
                if(GUILayout.Button("Distribute across frontage")){p.step=new Vector2((s.span-p.width-p.x)/(count-1),0);GUI.changed=true;}
            }
            using(new EditorGUILayout.HorizontalScope()){
                if(GUILayout.Button("Duplicate piece")){var copy=p.Copy();copy.x+=p.width;s.pieces.Add(copy);index=s.pieces.Count-1;p=copy;ClearDetailMaterialPicker();GUI.changed=true;}
                if(GUILayout.Button("Remove piece")){s.pieces.RemoveAt(index);ClearDetailMaterialPicker();GUI.changed=true;return null;}
            }
            return p;
        }
        void SurfaceMapping(ShopFront s,FrontPart part,FrontPiece piece=null){
            bool local=piece!=null&&(localFaces=EditorGUILayout.Toggle("Selected piece only",localFaces));
            var list=local?piece.faces:s.faces;
            var uvPart=part;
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
            s.textDepth=SuiteNavigation.Slider("Extra projection",s.textDepth,0,.3f);
            s.outline=SuiteNavigation.Slider("Outline",s.outline,0,1);
            s.shadow=EditorGUILayout.Toggle("Shadow",s.shadow);
            if(s.shadow){
                s.shadowOffset=EditorGUILayout.Vector2Field("Shadow offset",s.shadowOffset);
                s.shadowColour=EditorGUILayout.ColorField("Shadow colour",s.shadowColour);
            }
            if(s.outline>0)s.outlineColour=EditorGUILayout.ColorField("Outline colour",s.outlineColour);
        }
    }
}
