using UnityEngine;
using UnityEngine.UI;
using UnityEngine.EventSystems;
using TMPro;
using System.Collections.Generic;
namespace Aftermath.Prototype
{
    public sealed class SurvivorCommands {
        readonly AftermathGame game;
        internal readonly SurvivorActor actor;
        internal SurvivorCommands(AftermathGame g,SurvivorActor a){game=g;actor=a;}
        public void Follow(){if(game)game.InterfaceCommand(actor,0);}
        public void Rally(){if(game)game.InterfaceCommand(actor,1);}
        public void Stop(){if(game)game.InterfaceCommand(actor,2);}
        public void Automatic(bool enabled){if(game)game.InterfaceCommand(actor,3,enabled);}
    }
    public sealed class InterfaceHost:MonoBehaviour {
        public InterfacePublication publication;
        public InterfaceTheme activeTheme;
        
        public bool modal;
        readonly List<TMP_Dropdown> dropdowns=new List<TMP_Dropdown>();
        class Item {
            public InterfacePanel panel;
            public InterfaceBinding[] bindings;
            public InterfaceRows[] lists;
            public InterfaceElement[] elements;
            public string id;
            public bool open;
        }
        readonly List<Item> items=new List<Item>();
        Canvas canvas;
        RectTransform safe;
        Rect area;
        float scale;
        InterfaceTheme applied;
        SurvivorCommands context;
        AftermathGame owner;
        int capture,hitFrame=-1;
        public bool ReplacesInspector {get;private set;}
        public bool Typing {
            get {
                var es=EventSystem.current;
                var o=es?es.currentSelectedGameObject:null;
                return o&&o.transform.IsChildOf(transform)&&o.GetComponentInParent<TMP_InputField>();
            }
        }
        public bool Blocks {
            get {
                if(!canvas||!canvas.enabled)return false;
                if(modal||capture!=0||hitFrame==Time.frameCount)return true;
                foreach(var w in items)if(w.panel&&w.panel.gameObject.activeInHierarchy&&RectTransformUtility.RectangleContainsScreenPoint((RectTransform)w.panel.transform,Input.mousePosition))return true;
                foreach(var d in dropdowns)if(d&&d.IsExpanded)return true;
                return false;
            }
        }
        public void SwitchTheme(InterfaceTheme theme){
            if(!theme)return;
            activeTheme=applied=theme;
            foreach(var w in items){
                foreach(var element in w.elements)if(element)element.Apply(theme);
                foreach(var list in w.lists)if(list&&owner)owner.PopulateRows(list,theme,w.panel);
            }
            if(publication.choices!=null){
                int i=System.Array.IndexOf(publication.choices,theme);
                if(i>=0)PlayerPrefs.SetInt("Aftermath.Theme.1",i);
            }
        }
        public void ResetLayout(){foreach(var item in items)item.panel.ResetPlacement();}
        public void Open(string id){foreach(var w in items)if(w.id==id){w.open=true;if(w.panel.survivor)owner.ShowInterface(true);else w.panel.Open();}}
        internal void Init(AftermathGame game,InterfacePublication pub){
            owner=game;publication=pub;
            canvas=gameObject.AddComponent<Canvas>();canvas.renderMode=RenderMode.ScreenSpaceOverlay;canvas.sortingOrder=80;
            var scaler=gameObject.AddComponent<CanvasScaler>();scaler.uiScaleMode=CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution=pub.layout.resolution;scaler.matchWidthOrHeight=.5f;
            gameObject.AddComponent<GraphicRaycaster>();
            if(!EventSystem.current&&!Object.FindAnyObjectByType<EventSystem>()){
                var es=new GameObject("Interface input",typeof(EventSystem),typeof(StandaloneInputModule));es.transform.SetParent(transform,false);
            }
            safe=new GameObject("Safe area",typeof(RectTransform)).GetComponent<RectTransform>();safe.SetParent(transform,false);
            Resize();
            foreach(var slot in pub.layout.windows){
                if(!slot.panel||slot.panel.survivor&&!slot.panel.GetComponentInChildren<InterfaceBinding>(true))continue;
                var panel=game.SceneWindow(slot.id);
                if(panel)panel.transform.SetParent(safe,false);
                else panel=Instantiate(slot.panel,safe,false);
                panel.Setup(slot,pub.layout.identity);
                var item=new Item{panel=panel,open=slot.open,id=slot.id,lists=panel.GetComponentsInChildren<InterfaceRows>(true),bindings=panel.GetComponentsInChildren<InterfaceBinding>(true),elements=panel.GetComponentsInChildren<InterfaceElement>(true)};
                items.Add(item);dropdowns.AddRange(panel.GetComponentsInChildren<TMP_Dropdown>(true));
                panel.closed=()=>{item.open=false;if(panel.survivor)owner.ShowInterface(false);};
                foreach(var b in item.bindings){
                    if(b.target==BindingTarget.Game)b.Bind(game);
                    if(b.target==BindingTarget.Panel)b.Bind(panel);
                }
                panel.gameObject.SetActive(!panel.survivor&&item.open);
            }
            int choice=PlayerPrefs.GetInt("Aftermath.Theme.1",-1);
            SwitchTheme(pub.choices!=null&&choice>=0&&choice<pub.choices.Length&&pub.choices[choice]?pub.choices[choice]:pub.theme);
        }
        void Resize(){
            area=Screen.safeArea;scale=canvas.scaleFactor;
            var dims=new Vector2(Mathf.Max(1,Screen.width),Mathf.Max(1,Screen.height));
            safe.anchorMin=area.min/dims;safe.anchorMax=area.max/dims;
            safe.offsetMin=safe.offsetMax=Vector2.zero;
            foreach(var w in items)w.panel.Fit();
        }
        internal void Sync(SurvivorActor selected,bool visible,bool inspect){
            canvas.enabled=visible;ReplacesInspector=false;
            if(safe.gameObject.activeSelf!=visible)safe.gameObject.SetActive(visible);
            if(!visible){capture=0;return;}
            if(activeTheme!=applied)SwitchTheme(activeTheme);
            if(area!=Screen.safeArea||scale!=canvas.scaleFactor)Resize();
            bool changed=context?.actor!=selected;
            if(changed)context=selected==null?null:new SurvivorCommands(owner,selected);
            foreach(var w in items){
                var panel=w.panel;if(!panel)continue;

                if(changed)foreach(var b in w.bindings)if(b.target==BindingTarget.SelectedSurvivor)b.Bind(context);
                bool show=panel.survivor?inspect&&selected!=null:w.open;
                if(selected==null)foreach(var b in w.bindings)if(b.target==BindingTarget.SelectedSurvivor){
                    if(b.button)b.button.interactable=false;
                    if(b.toggle)b.toggle.interactable=false;
                }
                if(panel.gameObject.activeSelf!=show){
                    panel.gameObject.SetActive(show);
                    if(show)panel.Raise();
                }
                if(!show)continue;
                if(panel.survivor)ReplacesInspector=panel.gameObject.activeInHierarchy&&canvas.isActiveAndEnabled;
                foreach(var list in w.lists)owner.PopulateRows(list,activeTheme,panel);
                if(selected!=null)owner.DisplayInterface(w.bindings,selected);
                if(changed||panel.NeedsFit)panel.Fit();
            }
            for(int i=0;i<3;i++){
                if(Input.GetMouseButtonDown(i)&&Blocks)capture|=1<<i;
                if(Input.GetMouseButtonUp(i)&&(capture&(1<<i))!=0){hitFrame=Time.frameCount;capture&=~(1<<i);}
            }
        }
    }
}
