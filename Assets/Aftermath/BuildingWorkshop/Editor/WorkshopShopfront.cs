using System;
using UnityEngine;
using UnityEditor;

namespace Aftermath.BuildingWorkshop.Editor
{
    internal static class WorkshopShopfront
    {
        internal static WorkshopWall At(WorkshopDesign d,WorkshopWall first,int i)=>
            d.FindWall(first.x+(first.vertical?0:i),first.y+(first.vertical?i:0),first.vertical);

        internal static bool Intact(WorkshopDesign d,WorkshopWall first,ShopFront s){
            if(s==null||s.span<1)return false;
            if(s.surroundOnly){
                for(int i=0;i<s.span;i++){
                    var wall=At(d,first,i);
                    if(wall==null||wall.partyWall||!wall.exterior)return false;
                }
                return true;
            }
            for(int i=0;i<s.span;i++){
                var wall=At(d,first,i);
                bool door=i>=s.door&&i<s.door+s.doorSpan;
                int start=i<s.door?0:door?s.door:s.door+s.doorSpan;
                int end=i<s.door?s.door:door?s.door+s.doorSpan:s.span;
                if(wall==null||wall.partyWall||!wall.exterior||wall.kind!=(door?WallKind.Door:WallKind.Window)
                    ||wall.openingOffset!=i-start||i==start&&wall.openingSpan!=end-start)return false;
            }
            return true;
        }
        internal static System.Collections.Generic.HashSet<WorkshopWall> CoveredWalls(WorkshopDesign d){
            var covered=new System.Collections.Generic.HashSet<WorkshopWall>();
            var topology=new WorkshopGeometry.ExteriorTopology(d,d.activeStorey);
            foreach(var lead in d.walls){
                if(lead==null||!lead.hasShop||lead.shop==null||!Intact(d,lead,lead.shop)||!topology.Outside(lead,out _))continue;
                for(int i=0;i<lead.shop.span;i++)covered.Add(At(d,lead,i));
            }
            return covered;
        }
        internal static WorkshopWall Leader(WorkshopDesign d,WorkshopWall wall){
            if(wall==null)return null;
            foreach(var lead in d.walls){
                if(lead==null||!lead.hasShop||lead.shop==null||!Intact(d,lead,lead.shop))continue;
                for(int i=0;i<lead.shop.span;i++)if(At(d,lead,i)==wall)return lead;
            }
            return null;
        }
        // Find a legal three-or-more tile frontage containing the selected wall.
        internal static WorkshopWall FindRun(WorkshopDesign d,WorkshopWall selected,ShopFront proposal,out ShopFront fitted){
            fitted=null;
            for(int span=Mathf.Clamp(proposal.span,3,16);span>=3;span--){
                for(int offset=0;offset<span;offset++){
                    var first=At(d,selected,-offset);
                    if(first==null)continue;
                    var s=proposal.Copy();s.span=span;
                    s.doorSpan=Mathf.Clamp(s.doorSpan,1,Mathf.Min(2,span-2));
                    s.door=Mathf.Clamp(s.door,1,span-s.doorSpan-1);
                    if(Validate(d,first,s)==null){fitted=s;return first;}
                }
            }
            return null;
        }
        internal static Material SectionMaterial(WorkshopDesign d,ShopFront s,WorkshopGeometry.Surface section){
            var trim=s.trim?s.trim:d.frame;
            switch(section){
                case WorkshopGeometry.Surface.ShopBorder:return s.borderMaterial?s.borderMaterial:trim;
                case WorkshopGeometry.Surface.ShopPanel:return s.panelMaterial?s.panelMaterial:trim;
                case WorkshopGeometry.Surface.ShopFascia:return s.sign?s.sign:trim;
                case WorkshopGeometry.Surface.ShopCornice:return s.corniceMaterial?s.corniceMaterial:trim;
                case WorkshopGeometry.Surface.ShopPilaster:return s.pilasterMaterial?s.pilasterMaterial:trim;
                case WorkshopGeometry.Surface.ShopStallriser:return s.stallriserMaterial?s.stallriserMaterial:trim;
                case WorkshopGeometry.Surface.ShopShutter:return s.shutter?s.shutter:trim;
                case WorkshopGeometry.Surface.ShopHousing:return s.shutterHousingMaterial?s.shutterHousingMaterial:trim;
                default:return trim;
            }
        }
        internal static void PaintSection(WorkshopDesign d,WorkshopWall lead,WorkshopGeometry.Surface section,Material material){
            var s=lead.shop;
            switch(section){
                case WorkshopGeometry.Surface.ShopBorder:s.borderMaterial=material;break;
                case WorkshopGeometry.Surface.ShopPanel:s.panelMaterial=material;break;
                case WorkshopGeometry.Surface.ShopFascia:s.sign=material;break;
                case WorkshopGeometry.Surface.ShopCornice:s.corniceMaterial=material;break;
                case WorkshopGeometry.Surface.ShopPilaster:s.pilasterMaterial=material;break;
                case WorkshopGeometry.Surface.ShopStallriser:s.stallriserMaterial=material;break;
                case WorkshopGeometry.Surface.ShopShutter:s.shutter=material;break;
                case WorkshopGeometry.Surface.ShopHousing:s.shutterHousingMaterial=material;break;
                case WorkshopGeometry.Surface.ShopFrame:
                    s.trim=material;
                    if(!s.surroundOnly)foreach(int offset in new[]{0,s.door,s.door+s.doorSpan})At(d,lead,offset).openingFrameMaterial=material;
                    break;
            }
        }
        internal static string Validate(WorkshopDesign d,WorkshopWall first,ShopFront s){
            if(s.span<3||(!s.surroundOnly&&(s.door<1||s.door+s.doorSpan>=s.span)))return "Leave a display bay on each side.";
            var topology=new WorkshopGeometry.ExteriorTopology(d,d.activeStorey);
            for(int i=0;i<s.span;i++){
                var wall=At(d,first,i);
                if(wall==null||!topology.Outside(wall,out _)||Leader(d,wall)!=null||wall.hasShop)return "Select a free, exterior wall run starting here.";
            }
            if(s.surroundOnly)return null;
            string Check(int offset,int count)=>WorkshopOpenings.CanPlace(d,At(d,first,offset),count,Width(d,At(d,first,offset),count,s));
            int right=s.door+s.doorSpan;
            return Check(0,s.door)??Check(s.door,s.doorSpan)??Check(right,s.span-right);
        }
        static float Width(WorkshopDesign d,WorkshopWall wall,int count,ShopFront s)=>
            Mathf.Min(count-s.pier-.04f,WorkshopOpenings.AvailableWidth(d,wall,count)-.04f);
        internal static void Apply(WorkshopDesign d,WorkshopWall first,ShopFront s){
            string error=Validate(d,first,s);
            if(error!=null)throw new InvalidOperationException(error);
            void Bay(int offset,int count,bool door){
                var wall=At(d,first,offset);
                float bottom=door?0:s.baseHeight;
                var preset=new WorkshopOpenings.Preset("Shopfront",Width(d,wall,count,s),d.wallHeight-s.fascia-bottom,bottom,count,
                    door&&count==2?WorkshopOpeningStyle.GlassDouble:WorkshopOpeningStyle.Plain);
                WorkshopOpenings.Apply(d,wall,door?WallKind.Door:WallKind.Window,preset);
                wall.openingFrameMaterial=s.trim;
                wall.openingInsertMaterial=s.glass?s.glass:d.glass;
            }
            if(!s.surroundOnly){Bay(0,s.door,false);Bay(s.door,s.doorSpan,true);Bay(s.door+s.doorSpan,s.span-s.door-s.doorSpan,false);}
            first.hasShop=true;first.shop=s.Copy();
        }
    }

    public sealed partial class WorkshopWindow
    {
        ShopFront proposal=new ShopFront{surroundOnly=true,sharedFrontUV=true,signMode=ShopSignMode.RichText};
        WorkshopWall shopLayoutFor,shopInspectorLeader;
        int shopInspectorTab;
        static void InitialiseProjections(ShopFront s){
            if(s.independentProjections)return;
            s.panelProjection=WorkshopGeometry.ShopProjection(s,WorkshopGeometry.Surface.ShopPanel);
            s.pillarProjection=WorkshopGeometry.ShopProjection(s,WorkshopGeometry.Surface.ShopPilaster);
            s.frameProjection=WorkshopGeometry.ShopProjection(s,WorkshopGeometry.Surface.ShopFrame);
            s.fasciaProjection=WorkshopGeometry.ShopProjection(s,WorkshopGeometry.Surface.ShopFascia);
            s.corniceProjection=WorkshopGeometry.ShopProjection(s,WorkshopGeometry.Surface.ShopCornice);
            s.stallriserProjection=WorkshopGeometry.ShopProjection(s,WorkshopGeometry.Surface.ShopStallriser);
            s.independentProjections=true;
        }
        static void ShopProfileControls(ref ShopTrimProfile profile,ref float amount,ref float width,float min,float max){
            using(new EditorGUILayout.HorizontalScope()){
                DrawProfileIcon(WorkshopGeometry.ShopProfile(profile,amount));
                profile=(ShopTrimProfile)EditorGUILayout.EnumPopup("Profile",profile);
            }
            width=EditorGUILayout.Slider("Width (m)",width,min,max);
            if(profile!=ShopTrimProfile.Square)amount=EditorGUILayout.Slider("Profile depth",amount,0,1);
        }
        void ExportFrontUV(WorkshopWall first){
            var uv=WorkshopGeometry.ShopFrontUVs(draft,first);
            if(uv.Count==0){
                EditorUtility.DisplayDialog("Shopfront UVs","No intact exterior shopfront to export.","OK");
                return;
            }
            string path=EditorUtility.SaveFilePanel("Export shopfront front faces","","Shopfront_UV","png");
            if(string.IsNullOrEmpty(path))return;
            const int size=1024;
            var pixels=new Color32[size*size];
            int Pixel(float v)=>Mathf.RoundToInt(Mathf.Clamp01(v)*(size-1));
            for(int i=0;i<uv.Count;i+=4){
                for(int j=0;j<4;j++){
                    var a=uv[i+j];var b=uv[i+(j+1)%4];
                    int steps=Mathf.Max(1,Mathf.Abs(Pixel(a.x)-Pixel(b.x))+Mathf.Abs(Pixel(a.y)-Pixel(b.y)));
                    for(int k=0;k<=steps;k++){
                        var point=Vector2.Lerp(a,b,k/(float)steps);
                        pixels[Pixel(point.y)*size+Pixel(point.x)]=new Color32(26,168,225,255);
                    }
                }
            }
            var image=new Texture2D(size,size,TextureFormat.RGBA32,false);
            try{
                image.SetPixels32(pixels);image.Apply();
                System.IO.File.WriteAllBytes(path,image.EncodeToPNG());
                if(path.StartsWith(Application.dataPath+"/",StringComparison.OrdinalIgnoreCase))AssetDatabase.Refresh();
            }catch(Exception ex){EditorUtility.DisplayDialog("UV export failed",ex.Message,"OK");}
            finally{UnityEngine.Object.DestroyImmediate(image);}
        }
        bool DrawShop(WorkshopWall selected){
            var first=WorkshopShopfront.Leader(draft,selected)??selected;
            if(!first.exterior||first.partyWall)return false;
            if(!first.hasShop&&shopLayoutFor!=first){
                var start=WorkshopShopfront.FindRun(draft,first,proposal,out var fitted);
                using(new EditorGUI.DisabledScope(start==null)){
                    if(GUILayout.Button("Start empty shopfront")){
                        Change("Manual shopfront");fitted.surroundOnly=true;fitted.manual=true;fitted.hiddenParts=0;
                        fitted.pieces.Clear();WorkshopShopfront.Apply(draft,start,fitted);
                        Select(start);shopLayoutFor=null;shopInspectorLeader=start;shopInspectorTab=1;return true;
                    }
                    if(GUILayout.Button("Generate shopfront",GUILayout.Height(30))){
                        fitted.manual=false;
                        Change("Create shopfront");WorkshopShopfront.Apply(draft,start,fitted);
                        Select(start);shopLayoutFor=null;shopInspectorLeader=start;shopInspectorTab=1;return true;
                    }
                }
                if(start!=null&&GUILayout.Button("Configure shopfront layout")){
                    proposal=fitted;shopLayoutFor=start;shopInspectorLeader=start;shopInspectorTab=1;Select(start);return true;
                }
                return false;
            }
            if(shopInspectorLeader!=first){shopInspectorLeader=first;shopInspectorTab=1;}
            shopInspectorTab=GUILayout.Toolbar(shopInspectorTab,new[]{"Wall / openings","Shopfront"});
            if(shopInspectorTab==0)return false;
            EditorGUILayout.LabelField("SHOPFRONT",EditorStyles.boldLabel);
            if(first.hasShop&&first.shop!=null){
                if(DrawVariants(first))return true;
                var old=first.shop;
                if(!old.surroundOnly&&GUILayout.Button("Convert to independent openings")){
                    Change("Convert shopfront");old.surroundOnly=true;
                    return false;
                }
                if(old.surroundOnly&&GUILayout.Button("Remove shopfront surround (keep openings)")){
                    ClearDetailMaterialPicker();Change("Remove shopfront surround");first.hasShop=false;first.shop=null;return false;
                }
                if(GUILayout.Button("Export front UVs • 1024 × 1024 PNG"))ExportFrontUV(first);
                EditorGUILayout.HelpBox(old.sharedFrontUV?
                    "Front trim shares one layout. Returns and glazing keep their own UVs.":
                    "Panels overlap in UV space. Enable shared front UVs for a single frontage texture.",MessageType.Info);
                if(!old.surroundOnly&&GUILayout.Button("Edit layout (remove generated bays)")){
                    bool intact=WorkshopShopfront.Intact(draft,first,old);
                    if(!EditorUtility.DisplayDialog("Edit shopfront",intact?
                        "Remove these three openings and their entrance assignment? Undo restores them.":"Layout changed. Detach decoration and keep openings?","Continue","Cancel"))return true;
                    Change("Detach shopfront");proposal=old.Copy();proposal.surroundOnly=true;first.hasShop=false;shopLayoutFor=first;Select(first);
                    if(intact){
                        WorkshopOpenings.Clear(draft,WorkshopShopfront.At(draft,first,old.door));
                        WorkshopOpenings.Clear(draft,WorkshopShopfront.At(draft,first,old.door+old.doorSpan));
                        WorkshopOpenings.Clear(draft,first);
                    }
                    return true;
                }
            }
            bool editing=first.hasShop&&first.shop!=null;
            var s=editing?first.shop.Copy():proposal;
            if(s.surroundOnly)InitialiseProjections(s);
            EditorGUI.BeginChangeCheck();
            void ShopMaterial(string label,Func<ShopFront,Material> read,Action<ShopFront,Material> assign,Material inherited=null){
                BrowseDetailMaterial(label,read(s),()=>read(first.shop??proposal),m=>{
                    if(first.hasShop&&first.shop!=null){
                        Change("Paint shopfront "+label);assign(first.shop,m);
                        if(!first.shop.surroundOnly&&WorkshopShopfront.Intact(draft,first,first.shop))
                            foreach(int offset in new[]{0,first.shop.door,first.shop.door+first.shop.doorSpan}){
                                var bay=WorkshopShopfront.At(draft,first,offset);bay.openingFrameMaterial=first.shop.trim;bay.openingInsertMaterial=first.shop.glass?first.shop.glass:draft.glass;
                            }
                    }
                    else{assign(proposal,m);Repaint();}
                },inherited);
            }
            void PartMaterial(FrontPart part,FrontPiece piece=null){
                var trim=s.trim?s.trim:draft.frame;
                void Slot(string label,Func<ShopFront,Material> read,Action<ShopFront,Material> assign,Material inherited){
                    ShopMaterial(label,read,assign,inherited);
                    if(read(s)&&GUILayout.Button("Use inherited material")){assign(s,null);ClearDetailMaterialPicker();GUI.changed=true;}
                }
                switch(part){
                    case FrontPart.Fascia:Slot("Sign face",q=>q.sign,(q,v)=>q.sign=v,trim);break;
                    case FrontPart.Border:Slot("Sign border",q=>q.borderMaterial,(q,v)=>q.borderMaterial=v,trim);break;
                    case FrontPart.Cornice:Slot("Cornice",q=>q.corniceMaterial,(q,v)=>q.corniceMaterial=v,trim);break;
                    case FrontPart.Pilaster:Slot("Pilasters",q=>q.pilasterMaterial,(q,v)=>q.pilasterMaterial=v,trim);break;
                    case FrontPart.Stallriser:Slot("Stallrisers",q=>q.stallriserMaterial,(q,v)=>q.stallriserMaterial=v,trim);break;
                    case FrontPart.Panel:Slot("Panel",q=>q.panelMaterial,(q,v)=>q.panelMaterial=v,trim);break;
                    case FrontPart.Housing:Slot("Shutter housing",q=>q.shutterHousingMaterial,(q,v)=>q.shutterHousingMaterial=v,trim);break;
                    case FrontPart.Shutter:Slot("Shutter",q=>q.shutter,(q,v)=>q.shutter=v,trim);break;
                    default:Slot("Framework / shared trim",q=>q.trim,(q,v)=>q.trim=v,draft.frame);break;
                }
                if(piece!=null){
                    int at=s.pieces.IndexOf(piece);
                    if(at>=0)Slot("Selected piece",q=>q.pieces.Count>at?q.pieces[at].material:null,
                        (q,v)=>{if(q.pieces.Count>at&&q.pieces[at].part==part)q.pieces[at].material=v;},
                        WorkshopShopfront.SectionMaterial(draft,s,(WorkshopGeometry.Surface)((int)WorkshopGeometry.Surface.ShopFascia+(int)part)));
                }
                SurfaceMapping(s,part,piece);
            }
            if(!s.manual&&(!editing||s.surroundOnly)){
                int style=EditorGUILayout.Popup("Preset",s.style,new[]{"Independent","Victorian","Aluminium","1980s retail","Modern","Traditional pub"});
                if(style!=s.style){
                    s.style=style;s.pier=new[]{.12f,.21f,.075f,.16f,.06f,.25f}[style];
                    s.baseHeight=new[]{.32f,.5f,.22f,.3f,.06f,.45f}[style];
                    s.fascia=new[]{.34f,.38f,.28f,.44f,.24f,.42f}[style];
                    s.cornice=style==1?.095f:.035f;s.transom=style<3;s.divisions=style==1?3:1;
                    s.shutters=style==3;
                    if(s.surroundOnly)s.framed=style==2||style==4;
                    if(s.surroundOnly){
                        s.pillarProfile=style==1?ShopTrimProfile.Fluted:style==5?ShopTrimProfile.Rounded:ShopTrimProfile.Square;
                        s.frameProfile=style==1?ShopTrimProfile.Stepped:style==5?ShopTrimProfile.Rounded:ShopTrimProfile.Square;
                        s.pillarProfileAmount=s.frameProfileAmount=1;
                        s.pillarProjection=style==5?.22f:style==1?.17f:.10f;
                        s.frameProjection=style==5?.16f:style==1?.12f:.075f;
                        s.panelProjection=.035f;s.stallriserProjection=.055f;
                        s.fasciaProjection=style==5||style==1?.15f:.09f;
                        s.corniceProjection=style==5||style==1?.22f:.12f;
                    }
                }
            }
            if(!editing){
                EditorGUILayout.HelpBox("Extends from this wall towards increasing X or Y. Use Entrance to assign the road door.",MessageType.Info);
                s.span=EditorGUILayout.IntSlider("Run (tiles)",s.span,3,16);
                if(!s.surroundOnly){s.doorSpan=EditorGUILayout.IntSlider("Door tiles",s.doorSpan,1,Mathf.Min(2,s.span-2));
                s.door=EditorGUILayout.IntSlider("Left bay tiles",s.door,1,s.span-s.doorSpan-1);
                s.baseHeight=EditorGUILayout.Slider("Stallriser",s.baseHeight,.05f,.8f);
                s.pier=EditorGUILayout.Slider("Pilaster width",s.pier,.06f,.25f);}
            }
            if(editing&&s.surroundOnly){
                int span=EditorGUILayout.IntSlider("Surround run (tiles)",s.span,3,16);
                if(span!=s.span){
                    bool valid=true;for(int i=0;i<span;i++){
                        var wall=WorkshopShopfront.At(draft,first,i);
                        var owner=WorkshopShopfront.Leader(draft,wall);
                        if(wall==null||wall.partyWall||!wall.exterior||(owner!=null&&owner!=first)){valid=false;break;}
                    }
                    if(valid)s.span=span;else status="Frame must fit an uninterrupted exterior run.";
                }
            }
            if(s.surroundOnly){
                FrontConstruction(first,ref s,editing);
                FrontDiagram(first,s);
                FrontPiece piece=s.manual?s.pieces.Find(p=>p.part==focusPart):null;
                if(s.manual&&frontIndex>=0&&frontIndex<s.pieces.Count&&s.pieces[frontIndex].part==focusPart)piece=s.pieces[frontIndex];
                if(FrontGroup("Dimensions & profile",key:"Dimensions "+focusPart)){
                if(s.manual)piece=ManualPieces(s,focusPart);
                else{
                FrontVisibility(s);
                if(focusPart==FrontPart.Panel){
                    s.panelProjection=EditorGUILayout.Slider("Projection (m)",s.panelProjection,0,.30f);
                }
                if(focusPart==FrontPart.Pilaster){
                    s.extraPillars=EditorGUILayout.IntSlider("Extra pillars",s.extraPillars,0,20);
                    s.pillarProjection=EditorGUILayout.Slider("Projection (m)",s.pillarProjection,0,.30f);
                    ShopProfileControls(ref s.pillarProfile,ref s.pillarProfileAmount,ref s.pier,.02f,.45f);
                }
                if(focusPart==FrontPart.Frame){
                    s.verticalBars=EditorGUILayout.IntSlider("Bars per window",s.verticalBars,0,20);
                    s.horizontalBars=EditorGUILayout.IntSlider("Rails per window",s.horizontalBars,0,16);
                    s.frameProjection=EditorGUILayout.Slider("Projection (m)",s.frameProjection,0,.30f);
                    ShopProfileControls(ref s.frameProfile,ref s.frameProfileAmount,ref s.frame,.02f,.20f);
                }
                if(focusPart==FrontPart.Stallriser){
                    s.stallriserProjection=EditorGUILayout.Slider("Projection (m)",s.stallriserProjection,0,.30f);
                }
                if(focusPart==FrontPart.Fascia){
                    SignSpan(first,s);
                    s.fascia=EditorGUILayout.Slider("Face height (m)",s.fascia,.05f,1.5f);
                    // Move both edges together. Keep the lower edge above the cutouts.
                    float clearance=draft.wallHeight-s.fascia+s.headerOffset;
                    foreach(var hole in WorkshopGeometry.ShopOpenings(draft,first,s))
                        clearance=Mathf.Min(clearance,draft.wallHeight-s.fascia+s.headerOffset-hole.high);
                    float down=Mathf.Max(0,Mathf.Min(clearance,1+s.headerOffset));
                    float up=Mathf.Max(0,5-Mathf.Max(s.raiseTop,s.headerOffset));
                    if(up+down>.001f){
                        float move=EditorGUILayout.Slider("Vertical offset (m)",s.headerOffset,s.headerOffset-down,s.headerOffset+up)-s.headerOffset;
                        s.raiseTop+=move;s.headerOffset+=move;
                    }
                    s.raiseTop=EditorGUILayout.Slider("Top above storey (m)",s.raiseTop,Mathf.Min(s.raiseTop,Mathf.Max(-1,s.headerOffset-s.fascia+.03f)),5);
                    s.overhang=EditorGUILayout.Slider("Side overhang",s.overhang,0,1);
                    s.fasciaProjection=EditorGUILayout.Slider("Fascia projection (m)",s.fasciaProjection,0,.30f);
                }
                if(focusPart==FrontPart.Cornice){
                    s.linkCornice=EditorGUILayout.Toggle("Follow sign width",s.linkCornice);
                    s.cornice=EditorGUILayout.Slider("Cornice height (m)",s.cornice,0,.1f);
                    s.corniceProjection=EditorGUILayout.Slider("Cornice projection (m)",s.corniceProjection,0,.30f);

                }
                }
                }
                if(FrontGroup("Material & UVs",key:"Material "+focusPart)){
                    s.sharedFrontUV=EditorGUILayout.Toggle("Shared frontage UV layout",s.sharedFrontUV);
                    PartMaterial(focusPart,piece);
                }
                if(focusPart==FrontPart.Fascia){
                    FrontPiece borderPiece=null;
                    if(s.manual&&borderPieceIndex>=0&&borderPieceIndex<s.pieces.Count&&s.pieces[borderPieceIndex].part==FrontPart.Border)
                        borderPiece=s.pieces[borderPieceIndex];
                    if(FrontGroup("Border dimensions & profile")){
                        BorderControls(s);
                    }
                    if(s.manual&&FrontGroup("Manual border pieces",false))borderPiece=ManualPieces(s,FrontPart.Border);
                    if(FrontGroup("Border material & UVs"))PartMaterial(FrontPart.Border,borderPiece);
                }
            }else{
                s.fascia=EditorGUILayout.Slider("Fascia height",s.fascia,.2f,.8f);
                s.sharedFrontUV=EditorGUILayout.Toggle("Shared front UVs",s.sharedFrontUV);
                s.recess=EditorGUILayout.Slider("Door inset (m)",s.recess,0,Mathf.Max(0,draft.Thickness(first)*.5f-.055f));
                ShopMaterial("Glazing",q=>q.glass,(q,v)=>q.glass=v);
                ShopMaterial("Frames / default trim",q=>q.trim,(q,v)=>q.trim=v);
                ShopMaterial("Pilasters",q=>q.pilasterMaterial,(q,v)=>q.pilasterMaterial=v);
                ShopMaterial("Stallrisers",q=>q.stallriserMaterial,(q,v)=>q.stallriserMaterial=v);
                ShopMaterial("Cornice",q=>q.corniceMaterial,(q,v)=>q.corniceMaterial=v);
                ShopMaterial("Fascia / sign",q=>q.sign,(q,v)=>q.sign=v);
            }
            if(!s.surroundOnly||focusPart==FrontPart.Fascia&&FrontGroup("Text & image editor")){
            s.lettering=EditorGUILayout.Toggle("Signage enabled",s.lettering);
            if(s.lettering){
                s.signMode=(ShopSignMode)EditorGUILayout.EnumPopup("Sign mode",s.signMode);
                FormatSign(s);
            }
            if(s.lettering&&s.signMode!=ShopSignMode.Image){
                if(s.UsesName){
                s.previewText=EditorGUILayout.TextField("Preview text",s.previewText??"");
                if(s.fixedNames.Count>0){
                    var names=new System.Collections.Generic.List<string>{"Choose a saved name..."};
                    foreach(var name in s.fixedNames)if(!string.IsNullOrWhiteSpace(name))names.Add(name);
                    int choice=EditorGUILayout.Popup("Preview saved name",0,names.ToArray());
                    if(choice>0){s.previewText=names[choice];GUI.changed=true;}
                }
                }
                if(s.signMode==ShopSignMode.Legacy)s.letteringScale=EditorGUILayout.Slider("Letter size",s.letteringScale<=0?1:s.letteringScale,.1f,1);
                s.letteringOffset=EditorGUILayout.Vector2Field("Letter offset (m)",s.letteringOffset);
                if(s.UsesName){
                GUILayout.Label("Complete names (unique per town)",EditorStyles.boldLabel);
                for(int i=0;i<s.fixedNames.Count;i++){
                    using(new EditorGUILayout.HorizontalScope()){
                        s.fixedNames[i]=EditorGUILayout.TextField(s.fixedNames[i]??"");
                        if(GUILayout.Button("−",GUILayout.Width(26))){s.fixedNames.RemoveAt(i);GUI.changed=true;break;}
                    }
                }
                if(GUILayout.Button("+ Complete name")){s.fixedNames.Add("");GUI.changed=true;}
                }
                s.ink=EditorGUILayout.ColorField("Letter colour",s.ink);
                for(int i=0;i<s.inkOptions.Count;i++){
                    using(new EditorGUILayout.HorizontalScope()){
                        s.inkOptions[i]=EditorGUILayout.ColorField("Alternative",s.inkOptions[i]);
                        if(GUILayout.Button("−",GUILayout.Width(26))){s.inkOptions.RemoveAt(i);GUI.changed=true;break;}
                    }
                }
                if(GUILayout.Button("+ Alternative colour")){s.inkOptions.Add(s.ink);GUI.changed=true;}
                if(s.UsesName){
                    GUILayout.Label("Business endings",EditorStyles.boldLabel);
                    for(int i=0;i<s.endings.Count;i++){
                        using(new EditorGUILayout.HorizontalScope()){
                            s.endings[i]=EditorGUILayout.TextField(s.endings[i]??"");
                            if(GUILayout.Button("−",GUILayout.Width(26))){s.endings.RemoveAt(i);GUI.changed=true;break;}
                        }
                    }
                    if(GUILayout.Button("+ Ending")){s.endings.Add("");GUI.changed=true;}
                    var sample=ShopSign.Choose(s,new System.Random(37),new System.Collections.Generic.HashSet<string>());
                    EditorGUILayout.HelpBox(sample==null?"Add a complete name or business ending.":"Example — "+sample,MessageType.Info);
                }
                if(s.signMode==ShopSignMode.Legacy){
                GUILayout.Label("Random fonts • empty uses Unity default",EditorStyles.wordWrappedMiniLabel);
                for(int i=0;i<s.fonts.Count;i++){
                    using(new EditorGUILayout.HorizontalScope()){
                        s.fonts[i]=(Font)EditorGUILayout.ObjectField(s.fonts[i],typeof(Font),false);
                        if(GUILayout.Button("−",GUILayout.Width(26))){s.fonts.RemoveAt(i);GUI.changed=true;break;}
                    }
                }
                if(GUILayout.Button("+ Font")){s.fonts.Add(null);GUI.changed=true;}
                }
            }
            }
                if(s.surroundOnly&&FrontGroup("All materials",false)){
                    ShopMaterial("Framework / shared trim",q=>q.trim,(q,v)=>q.trim=v,draft.frame);
                    var trim=s.trim?s.trim:draft.frame;
                    void Slot(string label,Func<ShopFront,Material> read,Action<ShopFront,Material> assign){
                        ShopMaterial(label,read,assign,trim);
                        if(read(s)&&GUILayout.Button("Link "+label+" to shared trim")){assign(s,null);ClearDetailMaterialPicker();GUI.changed=true;}
                    }
                    Slot("Panel",q=>q.panelMaterial,(q,v)=>q.panelMaterial=v);
                    Slot("Pilasters",q=>q.pilasterMaterial,(q,v)=>q.pilasterMaterial=v);
                    Slot("Stallrisers",q=>q.stallriserMaterial,(q,v)=>q.stallriserMaterial=v);
                    Slot("Fascia",q=>q.sign,(q,v)=>q.sign=v);
                    Slot("Sign border",q=>q.borderMaterial,(q,v)=>q.borderMaterial=v);
                    Slot("Cornice",q=>q.corniceMaterial,(q,v)=>q.corniceMaterial=v);
                    Slot("Shutter housing",q=>q.shutterHousingMaterial,(q,v)=>q.shutterHousingMaterial=v);
                    Slot("Shutter",q=>q.shutter,(q,v)=>q.shutter=v);
                }
            if(!s.surroundOnly){
            s.projection=EditorGUILayout.Slider("Projection",s.projection,.03f,.18f);
            s.cornice=EditorGUILayout.Slider("Cornice",s.cornice,0,.1f);
            s.divisions=EditorGUILayout.IntSlider("Panes per bay",s.divisions,1,6);
            s.frame=EditorGUILayout.Slider("Mullion width",s.frame,.02f,.08f);
            s.transom=EditorGUILayout.Toggle("Transom",s.transom);
            s.shutters=EditorGUILayout.Toggle("Shutters",s.shutters);
            if(s.shutters){
                s.closed=EditorGUILayout.Toggle("Cover displays",s.closed);
                ShopMaterial("Shutter",q=>q.shutter,(q,v)=>q.shutter=v);
                ShopMaterial("Shutter housing",q=>q.shutterHousingMaterial,(q,v)=>q.shutterHousingMaterial=v);
            }
            }
            if(EditorGUI.EndChangeCheck()&&editing){
                Change("Edit shopfront");first.shop=s;
                if(!s.surroundOnly&&WorkshopShopfront.Intact(draft,first,s))
                    foreach(int offset in new[]{0,s.door,s.door+s.doorSpan}){
                        var bay=WorkshopShopfront.At(draft,first,offset);
                        bay.openingFrameMaterial=s.trim;
                        bay.openingInsertMaterial=s.glass?s.glass:draft.glass;
                    }
            }
            if(editing)return true;
            string error=WorkshopShopfront.Validate(draft,first,s);
            if(error!=null)EditorGUILayout.HelpBox(error,MessageType.Info);
            else if(GUILayout.Button("Create shopfront")){
                Change("Create shopfront");WorkshopShopfront.Apply(draft,first,s);shopLayoutFor=null;
            }
            if(GUILayout.Button("Cancel shopfront layout"))shopLayoutFor=null;
            return true;
        }
    }
}
