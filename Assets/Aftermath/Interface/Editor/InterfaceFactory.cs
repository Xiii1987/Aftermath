using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;
using UnityEditor;
using TMPro;
using Aftermath.Prototype;
using Object=UnityEngine.Object;

namespace Aftermath.BuildingWorkshop.Editor
{
    internal static class InterfaceFactory {
        internal const string Root="Assets/Aftermath/InterfaceDesigns";
        internal const string Published="Assets/Resources/AftermathInterface.asset";
        internal static readonly string[] Kinds={"Button","Icon Button","Shell","Header","Footer","Title","Body","Caption","Field","Slider","Progress","Toggle","Dropdown","Image","Portrait","Horizontal","Vertical","Grid","Spacer","Separator","Scroll"};
        internal static void Folder(){
            if(!AssetDatabase.IsValidFolder(Root))AssetDatabase.CreateFolder("Assets/Aftermath","InterfaceDesigns");
            if(!AssetDatabase.IsValidFolder("Assets/Resources"))AssetDatabase.CreateFolder("Assets","Resources");
        }
        internal static T Asset<T>(string title) where T:ScriptableObject{
            Folder();var a=ScriptableObject.CreateInstance<T>();
            AssetDatabase.CreateAsset(a,AssetDatabase.GenerateUniqueAssetPath(Root+"/"+title+".asset"));
            if(a is InterfaceLayout l)l.identity=AssetDatabase.AssetPathToGUID(AssetDatabase.GetAssetPath(l));
            EditorUtility.SetDirty(a);return a;
        }
        internal static InterfaceTheme Theme(string title,bool night=false){
            var theme=Asset<InterfaceTheme>(title);
            foreach(var role in Kinds){
                var s=new InterfaceStyle{role=role,font=TMP_Settings.defaultFontAsset};
                s.size=role=="Title"?23:role=="Caption"?14:17;
                if(night){s.background.normal=new Color(.15f,.19f,.28f);s.fill=new Color(.5f,.72f,1);}
                if(role=="Shell"||role=="Header"){s.background.normal=night?new Color(.065f,.09f,.14f,.98f):new Color(.035f,.105f,.08f,.98f);s.outline=1;}
                theme.styles.Add(s);
            }
            EditorUtility.SetDirty(theme);return theme;
        }
        static GameObject Node(string name,Transform parent=null){
            var g=new GameObject(name,typeof(RectTransform));if(parent)g.transform.SetParent(parent,false);return g;
        }
        static void Stretch(Transform t){
            var r=(RectTransform)t;r.anchorMin=Vector2.zero;r.anchorMax=Vector2.one;r.offsetMin=r.offsetMax=Vector2.zero;
        }
        static TextMeshProUGUI Text(GameObject g,string text){
            var t=g.AddComponent<TextMeshProUGUI>();t.text=text;t.font=TMP_Settings.defaultFontAsset;t.fontSize=17;
            t.alignment=TextAlignmentOptions.Center;t.raycastTarget=false;return t;
        }
        internal static void Size(GameObject g,float h,float w=-1,float flex=0){
            var l=g.GetComponent<LayoutElement>()??g.AddComponent<LayoutElement>();
            l.preferredHeight=h;l.preferredWidth=w;l.flexibleWidth=w>0?0:1;l.flexibleHeight=flex;l.minHeight=h>0?h:0;
            ((RectTransform)g.transform).sizeDelta=new Vector2(w<0?300:w,h<0?60:h);
        }
        static void Group(HorizontalOrVerticalLayoutGroup l){
            l.childControlWidth=l.childControlHeight=l.childForceExpandWidth=true;l.childForceExpandHeight=false;
            l.childAlignment=TextAnchor.MiddleCenter;l.spacing=6;l.padding=new RectOffset(6,6,6,6);
        }
        internal static GameObject Create(string kind){
            var resources=new DefaultControls.Resources();
            GameObject g=kind switch {
                "Field"=>TMP_DefaultControls.CreateInputField(new TMP_DefaultControls.Resources()),
                "Dropdown"=>TMP_DefaultControls.CreateDropdown(new TMP_DefaultControls.Resources()),
                "Toggle"=>DefaultControls.CreateToggle(resources),
                "Progress" or "Slider"=>DefaultControls.CreateSlider(resources),
                "Scroll"=>DefaultControls.CreateScrollView(resources),_=>Node(kind)};
            g.name=kind;
            var e=g.AddComponent<InterfaceElement>();e.role=kind;
            Size(g,36);
            if(kind=="Toggle"){
                var toggle=g.GetComponent<Toggle>();
                e.surface=toggle.targetGraphic as Image;e.fill=toggle.graphic as Image;
                var legacy=g.GetComponentInChildren<Text>();if(legacy){
                    var obj=legacy.gameObject;Object.DestroyImmediate(legacy);e.caption=Text(obj,"Toggle");
                }
            }
            if(kind=="Button"||kind=="Icon Button"||kind=="Progress"||kind=="Slider"){
                if(kind.Contains("Button")){
                    e.surface=g.AddComponent<Image>();g.AddComponent<Button>().targetGraphic=e.surface;
                    e.icon=Node("Icon",g.transform).AddComponent<Image>();e.icon.preserveAspect=true;e.icon.raycastTarget=false;
                    e.iconOnly=kind=="Icon Button";
                }else{
                    var slider=g.GetComponent<Slider>();slider.maxValue=100;slider.value=60;
                    e.fill=slider.fillRect.GetComponent<Image>();e.surface=g.transform.Find("Background").GetComponent<Image>();
                    if(kind=="Progress"){slider.handleRect.gameObject.SetActive(false);slider.interactable=false;slider.navigation=new UnityEngine.UI.Navigation{mode=UnityEngine.UI.Navigation.Mode.None};}
                }
                var label=Node("Label",g.transform);Stretch(label.transform);e.caption=Text(label,kind);
            }else if(kind=="Title"||kind=="Body"||kind=="Caption")e.caption=Text(g,kind);
            else if(kind=="Portrait"){
                var r=g.AddComponent<RawImage>();r.raycastTarget=false;Size(g,76,76);
                g.GetComponent<LayoutElement>().minWidth=76;
            }else if(kind=="Scroll"){
                var sc=g.GetComponent<ScrollRect>();sc.horizontal=false;
                if(sc.horizontalScrollbar){var bar=sc.horizontalScrollbar;sc.horizontalScrollbar=null;Object.DestroyImmediate(bar.gameObject);}
                var content=sc.content;Group(content.gameObject.AddComponent<VerticalLayoutGroup>());
                content.gameObject.AddComponent<ContentSizeFitter>().verticalFit=ContentSizeFitter.FitMode.PreferredSize;
                content.anchorMin=new Vector2(0,1);content.anchorMax=Vector2.one;content.pivot=new Vector2(.5f,1);content.sizeDelta=Vector2.zero;
                sc.movementType=ScrollRect.MovementType.Clamped;sc.scrollSensitivity=24;Size(g,0,-1,1);
            }else if(kind=="Spacer")Size(g,0,-1,1);
            else if(kind=="Grid"){g.AddComponent<GridLayoutGroup>();Size(g,120);}
            else if(kind=="Horizontal"||kind=="Vertical"||kind=="Header"||kind=="Footer"||kind=="Shell"){
                Group(kind=="Vertical"||kind=="Shell"?(HorizontalOrVerticalLayoutGroup)g.AddComponent<VerticalLayoutGroup>():g.AddComponent<HorizontalLayoutGroup>());
                Size(g,-1);
                if(kind!="Horizontal"&&kind!="Vertical")e.surface=g.AddComponent<Image>();
            }else if(kind=="Image"||kind=="Separator"){
                e.surface=g.AddComponent<Image>();e.keepSurface=true;e.surface.preserveAspect=true;
                if(kind=="Separator")Size(g,2);
            }
            if(kind=="Scroll"&&g.TryGetComponent<Image>(out var bg))bg.color=new Color(.04f,.09f,.07f,.95f);
            if(!e.caption)e.caption=g.GetComponentInChildren<TMP_Text>(true);
            if(!e.surface)e.surface=g.GetComponent<Image>();
            if(e.surface)e.surface.gameObject.AddComponent<Outline>();
            e.control=g.GetComponent<Selectable>();
            if(e.control&&e.surface)e.control.transition=Selectable.Transition.None;
            return g;
        }
        internal static GameObject Save(GameObject g,string name){
            Folder();var path=AssetDatabase.GenerateUniqueAssetPath(Root+"/"+name+".prefab");
            try{return PrefabUtility.SaveAsPrefabAsset(g,path);}finally{Object.DestroyImmediate(g);}
        }
        internal static GameObject Add(GameObject prefab,Transform parent){
            var g=(GameObject)PrefabUtility.InstantiatePrefab(prefab,parent);
            g.transform.localScale=Vector3.one;return g;
        }
        internal static InterfaceBinding Bind(GameObject g,InspectorValue value,string action=null){
            var b=g.AddComponent<InterfaceBinding>();b.value=value;b.prefix=value.ToString();
            b.label=g.GetComponentInChildren<TMP_Text>(true);b.button=g.GetComponent<Button>();b.toggle=g.GetComponent<Toggle>();
            b.portrait=g.GetComponent<RawImage>();b.bar=g.GetComponent<Slider>();
            if(action!=null){b.method=action;b.target=BindingTarget.SelectedSurvivor;}
            return b;
        }
        internal static InterfacePanel Panel(Dictionary<string,GameObject> library,bool inspector,string panelName="Panel"){
            GameObject Put(string kind,Transform parent,string title=null){
                var g=Add(library[kind],parent);
                if(title!=null){
                    var t=g.GetComponentInChildren<TMP_Text>(true);t.text=title;PrefabUtility.RecordPrefabInstancePropertyModifications(t);
                }
                return g;
            }
            var root=Create("Shell");root.name=inspector?"Survivor Inspector":panelName;
            Object.DestroyImmediate(root.GetComponent<LayoutElement>());
            ((RectTransform)root.transform).sizeDelta=new Vector2(360,490);
            var p=root.AddComponent<InterfacePanel>();p.survivor=inspector;
            var head=Put("Header",root.transform);head.AddComponent<InterfaceGrip>();
            Put("Title",head.transform,root.name);
            var close=Put("Button",head.transform,"×");Size(close,32,34);p.close=close.GetComponent<Button>();
            close.GetComponent<LayoutElement>().flexibleWidth=0;close.GetComponent<LayoutElement>().minWidth=34;
            var scroll=Put("Scroll",root.transform);p.body=scroll.GetComponent<ScrollRect>();
            var body=p.body.content;
            var foot=Put("Footer",root.transform);
            if(inspector){
                var row=Put("Horizontal",body);
                Bind(Put("Portrait",row.transform),InspectorValue.Portrait);
                var info=Put("Vertical",row.transform);
                Bind(Put("Title",info.transform,"Morgan Ellis"),InspectorValue.Name);
                Bind(Put("Caption",info.transform,"Mechanic · Resting"),InspectorValue.Occupation);
                foreach(var stat in new[]{InspectorValue.Health,InspectorValue.Stamina,InspectorValue.Hunger,InspectorValue.Thirst,InspectorValue.Fatigue})
                    Bind(Put("Progress",body,stat+"   60%"),stat);
                Bind(Put("Body",body,"Carrying  3/18"),InspectorValue.Carrying);
                Bind(Put("Caption",body,"Colony"),InspectorValue.Colony);
                var manual=Put("Vertical",body);Bind(manual,InspectorValue.Manual);
                Bind(Put("Toggle",manual.transform,"Autonomous behaviour"),InspectorValue.Automatic,"Automatic");
                var actions=Put("Horizontal",manual.transform);
                Bind(Put("Button",actions.transform,"Return home"),InspectorValue.None,"Rally");
                Bind(Put("Button",actions.transform,"Stop"),InspectorValue.None,"Stop");
                Bind(Put("Button",foot.transform,"Follow"),InspectorValue.Follow,"Follow");
            }
            var grip=Node("Resize",foot.transform);grip.AddComponent<Image>().color=new Color(.28f,.56f,.4f);
            Size(grip,20,20);grip.AddComponent<InterfaceGrip>().resize=true;
            foreach(var c in root.GetComponentsInChildren<Component>(true))if(c&&PrefabUtility.IsPartOfPrefabInstance(c))PrefabUtility.RecordPrefabInstancePropertyModifications(c);
            return Save(root,root.name).GetComponent<InterfacePanel>();
        }
    }
}
