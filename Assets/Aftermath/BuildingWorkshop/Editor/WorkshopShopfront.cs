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
        internal static string Validate(WorkshopDesign d,WorkshopWall first,ShopFront s){
            if(s.span<3||s.door<1||s.door+s.doorSpan>=s.span)return "Leave a display bay on each side.";
            var topology=new WorkshopGeometry.ExteriorTopology(d,d.activeStorey);
            for(int i=0;i<s.span;i++){
                var wall=At(d,first,i);
                if(wall==null||!topology.Outside(wall,out _)||wall.hasShop)return "Select a free, exterior wall run starting here.";
            }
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
            Bay(0,s.door,false);Bay(s.door,s.doorSpan,true);Bay(s.door+s.doorSpan,s.span-s.door-s.doorSpan,false);
            first.hasShop=true;first.shop=s.Copy();
        }
    }

    public sealed partial class WorkshopWindow
    {
        ShopFront proposal=new ShopFront();
        bool shopOpen;
        void DrawShop(WorkshopWall first){
            if(!first.exterior||first.partyWall||(!first.hasShop&&first.kind!=WallKind.Solid))return;
            shopOpen=EditorGUILayout.Foldout(shopOpen,"Shopfront",true);
            if(!shopOpen)return;
            if(first.hasShop&&first.shop!=null){
                var old=first.shop;
                if(GUILayout.Button("Edit layout (remove generated bays)")){
                    bool intact=WorkshopShopfront.Intact(draft,first,old);
                    if(!EditorUtility.DisplayDialog("Edit shopfront",intact?
                        "Remove these three openings and their entrance assignment? Undo restores them.":"Layout changed. Detach decoration and keep openings?","Continue","Cancel"))return;
                    Change("Detach shopfront");proposal=old.Copy();first.hasShop=false;
                    if(intact){
                        WorkshopOpenings.Clear(draft,WorkshopShopfront.At(draft,first,old.door));
                        WorkshopOpenings.Clear(draft,WorkshopShopfront.At(draft,first,old.door+old.doorSpan));
                        WorkshopOpenings.Clear(draft,first);
                    }
                    return;
                }
            }
            bool editing=first.hasShop&&first.shop!=null;
            var s=editing?first.shop.Copy():proposal;
            EditorGUI.BeginChangeCheck();
            if(!editing){
                EditorGUILayout.HelpBox("Extends from this wall towards increasing X or Y. Use Entrance to assign the road door.",MessageType.Info);
                int style=EditorGUILayout.Popup("Preset",s.style,new[]{"Independent","Victorian","Aluminium","1980s retail","Modern"});
                if(style!=s.style){
                    s.style=style;s.pier=new[]{.12f,.21f,.075f,.16f,.06f}[style];
                    s.baseHeight=new[]{.32f,.5f,.22f,.3f,.06f}[style];
                    s.fascia=new[]{.34f,.38f,.28f,.44f,.24f}[style];
                    s.cornice=style==1?.095f:.035f;s.transom=style<3;s.divisions=style==1?3:1;
                    s.shutters=style==3;
                }
                s.span=EditorGUILayout.IntSlider("Run (tiles)",s.span,3,16);
                s.doorSpan=EditorGUILayout.IntSlider("Door tiles",s.doorSpan,1,Mathf.Min(2,s.span-2));
                s.door=EditorGUILayout.IntSlider("Left bay tiles",s.door,1,s.span-s.doorSpan-1);
                s.fascia=EditorGUILayout.Slider("Fascia height",s.fascia,.2f,.47f);
                s.baseHeight=EditorGUILayout.Slider("Stallriser",s.baseHeight,.05f,.8f);
                s.pier=EditorGUILayout.Slider("Pilaster width",s.pier,.06f,.25f);
                s.glass=WorkshopMaterialField("Glazing",s.glass);
            }
            s.recess=EditorGUILayout.Slider("Door inset (m)",s.recess,0,Mathf.Max(0,draft.Thickness(first)*.5f-.055f));
            s.trim=WorkshopMaterialField("Trim",s.trim);
            s.sign=WorkshopMaterialField("Fascia / sign",s.sign);
            s.lettering=EditorGUILayout.Toggle("Shop lettering",s.lettering);
            if(s.lettering){
                s.fixedName=EditorGUILayout.TextField("Fixed name (optional)",s.fixedName??"");
                s.ink=EditorGUILayout.ColorField("Letter colour",s.ink);
                for(int i=0;i<s.inkOptions.Count;i++){
                    using(new EditorGUILayout.HorizontalScope()){
                        s.inkOptions[i]=EditorGUILayout.ColorField("Alternative",s.inkOptions[i]);
                        if(GUILayout.Button("−",GUILayout.Width(26))){s.inkOptions.RemoveAt(i);GUI.changed=true;break;}
                    }
                }
                if(GUILayout.Button("+ Alternative colour")){s.inkOptions.Add(s.ink);GUI.changed=true;}
                if(string.IsNullOrWhiteSpace(s.fixedName)){
                    GUILayout.Label("Business endings",EditorStyles.boldLabel);
                    for(int i=0;i<s.endings.Count;i++){
                        using(new EditorGUILayout.HorizontalScope()){
                            s.endings[i]=EditorGUILayout.TextField(s.endings[i]??"");
                            if(GUILayout.Button("−",GUILayout.Width(26))){s.endings.RemoveAt(i);GUI.changed=true;break;}
                        }
                    }
                    if(GUILayout.Button("+ Ending")){s.endings.Add("");GUI.changed=true;}
                    var sample=ShopSign.Choose(s,new System.Random(37),new System.Collections.Generic.HashSet<string>());
                    EditorGUILayout.HelpBox(sample==null?"Add an ending to generate a name.":"Example — "+sample,MessageType.Info);
                }
                GUILayout.Label("Random fonts • empty uses Unity default",EditorStyles.wordWrappedMiniLabel);
                for(int i=0;i<s.fonts.Count;i++){
                    using(new EditorGUILayout.HorizontalScope()){
                        s.fonts[i]=(Font)EditorGUILayout.ObjectField(s.fonts[i],typeof(Font),false);
                        if(GUILayout.Button("−",GUILayout.Width(26))){s.fonts.RemoveAt(i);GUI.changed=true;break;}
                    }
                }
                if(GUILayout.Button("+ Font")){s.fonts.Add(null);GUI.changed=true;}
            }
            s.projection=EditorGUILayout.Slider("Projection",s.projection,.03f,.18f);
            s.cornice=EditorGUILayout.Slider("Cornice",s.cornice,0,.1f);
            s.divisions=EditorGUILayout.IntSlider("Panes per bay",s.divisions,1,6);
            s.frame=EditorGUILayout.Slider("Mullion width",s.frame,.02f,.08f);
            s.transom=EditorGUILayout.Toggle("Transom",s.transom);
            s.shutters=EditorGUILayout.Toggle("Shutters",s.shutters);
            if(s.shutters){
                s.closed=EditorGUILayout.Toggle("Cover displays",s.closed);
                s.shutter=WorkshopMaterialField("Shutter",s.shutter);
            }
            if(EditorGUI.EndChangeCheck()&&editing){
                Change("Edit shopfront");first.shop=s;
                if(WorkshopShopfront.Intact(draft,first,s))
                    foreach(int offset in new[]{0,s.door,s.door+s.doorSpan})WorkshopShopfront.At(draft,first,offset).openingFrameMaterial=s.trim;
            }
            if(editing)return;
            string error=WorkshopShopfront.Validate(draft,first,s);
            if(error!=null)EditorGUILayout.HelpBox(error,MessageType.Info);
            else if(GUILayout.Button("Create shopfront")){
                Change("Create shopfront");WorkshopShopfront.Apply(draft,first,s);
            }
        }
    }
}
