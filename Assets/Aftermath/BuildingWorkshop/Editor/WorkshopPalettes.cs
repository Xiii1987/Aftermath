using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

namespace Aftermath.BuildingWorkshop.Editor
{
    public sealed partial class WorkshopWindow
    {
        WorkshopWall previewFront;
        int previewVariant;
        int VariantFor(WorkshopWall lead)=>lead!=null&&lead==previewFront&&
            previewVariant>0&&lead.shop?.palettes?.Count>=previewVariant?previewVariant:0;
        void PreviewVariant(WorkshopWall lead,int index){
            ClearDetailMaterialPicker();previewFront=lead;previewVariant=index;
            rebuild=true;Repaint();
        }
        Material PreviewSlot(WorkshopGeometry.Part part,int index){
            var original=part.materials[index];
            if(part.slots==null||previewVariant==0)return original;
            var key=part.slots[index];
            int choice=VariantFor(key.lead);
            return choice==0?original:key.Resolve(key.lead.shop.palettes[choice-1],original);
        }
        Material PreviewOpening(WorkshopWall wall,int renderer,int slot,Material original){
            if(previewVariant==0)return original;
            var lead=WorkshopShopfront.Leader(draft,wall);
            int choice=VariantFor(lead);
            if(choice==0)return original;
            int bay=wall.vertical?wall.y-lead.y:wall.x-lead.x;
            return lead.shop.palettes[choice-1].Opening(bay,renderer,slot,original);
        }
        bool DrawVariants(WorkshopWall lead){
            var front=lead.shop;
            var variants=front.palettes;
            int current=VariantFor(lead);
            var labels=new List<string>{"Default • original design"};
            if(variants!=null)foreach(var item in variants)labels.Add(item.title);
            int next=EditorGUILayout.Popup("Palette preview",current,labels.ToArray());
            if(next!=current){PreviewVariant(lead,next);return true;}
            using(new EditorGUILayout.HorizontalScope()){
                bool create=GUILayout.Button("+ Palette");
                bool duplicate=GUILayout.Button("Duplicate");
                if(create||duplicate){
                    Change("Create shopfront palette");
                    if(variants==null)front.palettes=variants=new List<ShopPalette>();
                    var copy=create||current==0?new ShopPalette{ink=front.ink}:variants[current-1].Copy();
                    copy.title=(create?"Palette":labels[current]).Split('•')[0].Trim()+" "+(variants.Count+1);
                    variants.Add(copy);PreviewVariant(lead,variants.Count);return true;
                }
            }
            if(current==0)return false;
            var p=variants[current-1];
            EditorGUILayout.HelpBox("Previewing a complete shopfront. Empty slots inherit the default design. Select Default to edit geometry.",MessageType.Info);
            var title=EditorGUILayout.DelayedTextField("Palette name",p.title).Trim();
            var ink=EditorGUILayout.ColorField("Sign lettering",p.ink);
            if((title.Length>0&&title!=p.title)||ink!=p.ink){
                Change("Edit shopfront palette");if(title.Length>0)p.title=title;p.ink=ink;
            }
            if(GUILayout.Button("Remove palette")){
                Change("Remove shopfront palette");variants.RemoveAt(current-1);PreviewVariant(lead,0);return true;
            }
            void Slot(string label,Func<Material> read,Action<Material> assign,Material inherited){
                void Set(Material m){
                    if(VariantFor(lead)!=current||lead.shop.palettes[current-1]!=p)return;
                    Change("Palette • "+label);assign(m);
                }
                BrowseDetailMaterial(label,read(),read,Set,inherited);
                if(read()&&GUILayout.Button("Restore default • "+label)){Set(null);ClearDetailMaterialPicker();}
            }
            for(int i=0;i<10;i++){
                int k=i;
                var original=k==9?front.glass:WorkshopShopfront.SectionMaterial(draft,front,
                    (WorkshopGeometry.Surface)((int)WorkshopGeometry.Surface.ShopFascia+k));
                string label=k==9?"Opening insert":k==0?"Sign background":k==4?"Door / window frames":((FrontPart)k).ToString();
                Slot(label,()=>p.parts[k],m=>p.parts[k]=m,original);
            }
            if(front.manual)for(int i=0;i<front.pieces.Count;i++){
                int k=i;var piece=front.pieces[k];
                Slot(piece.part+" #"+(k+1),()=>k<p.pieces.Count?p.pieces[k]:null,m=>{
                    while(p.pieces.Count<=k)p.pieces.Add(null);
                    p.pieces[k]=m;
                },piece.material);
            }
            for(int i=0;i<front.span;i++){
                int bay=i;var wall=WorkshopShopfront.At(draft,lead,bay);
                if(wall==null||wall.openingOffset>0||!wall.insertPrefab)continue;
                var renderers=wall.insertPrefab.GetComponentsInChildren<MeshRenderer>(true);
                for(int j=0;j<renderers.Length;j++){
                    int renderer=j;var materials=renderers[j].sharedMaterials;
                    for(int h=0;h<materials.Length;h++){
                        int slot=h;
                        Slot("Bay "+(bay+1)+" / "+renderers[j].name+" "+slot,
                            ()=>p.Opening(bay,renderer,slot,null),m=>{
                                p.openings.RemoveAll(x=>x.bay==bay&&x.renderer==renderer&&x.slot==slot);
                                if(m)p.openings.Add(new ShopPalette.CustomSlot{bay=bay,renderer=renderer,slot=slot,material=m});
                            },WorkshopGeometry.OpeningPaintMaterial(wall,j,h,materials[h]));
                    }
                }
            }
            return true;
        }
    }
}
