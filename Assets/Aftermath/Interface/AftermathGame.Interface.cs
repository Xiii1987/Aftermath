using UnityEngine;
namespace Aftermath.Prototype
{
    public sealed partial class AftermathGame {
        public bool useInterfaceWorkshop=true;
        [System.Serializable] public struct SceneWindowOverride {public string slotId;public InterfacePanel instance;}
        public SceneWindowOverride[] interfaceSceneWindows;
        internal InterfacePanel SceneWindow(string id){
            if(interfaceSceneWindows!=null)foreach(var item in interfaceSceneWindows)
                if(item.slotId==id&&item.instance&&item.instance.gameObject.scene.IsValid())return item.instance;
            return null;
        }
        internal void PopulateRows(InterfaceRows list,InterfaceTheme theme,InterfacePanel panel){
            if(actors!=null)list.Sync(this,actors.survivors,theme,panel);
        }
        InterfaceHost workshopHUD;
        bool attemptedWorkshop;
        internal void ShowInterface(bool show){showInspector=show;}
        public void ResetInterfaceLayout(){if(workshopHUD)workshopHUD.ResetLayout();}
        public void NextInterfaceTheme(){
            if(!workshopHUD)return;
            var choices=workshopHUD.publication.choices;
            if(choices!=null&&choices.Length>0)workshopHUD.SwitchTheme(choices[(System.Array.IndexOf(choices,workshopHUD.activeTheme)+1)%choices.Length]);
        }
        void SyncWorkshop(){
            if(!attemptedWorkshop&&useInterfaceWorkshop&&ready&&!Loading){
                attemptedWorkshop=true;
                var pub=Resources.Load<InterfacePublication>("AftermathInterface");
                if(pub&&pub.layout&&pub.theme){
                    var root=new GameObject("Interface Workshop",typeof(RectTransform));
                    root.transform.SetParent(transform,false);
                    try{workshopHUD=root.AddComponent<InterfaceHost>();workshopHUD.Init(this,pub);}
                    catch(System.Exception e){Debug.LogException(e);root.SetActive(false);Destroy(root);workshopHUD=null;}
                }
            }
            if(workshopHUD)workshopHUD.Sync(selected,useInterfaceWorkshop&&!hideHud&&ready&&!Loading,showInspector&&!showSandbox);
        }
        internal void InterfaceCommand(SurvivorActor a,int command,bool enabled=false){
            if(!ready||Loading||a==null||a.state.health<=0||hideHud||showSandbox||!actors.survivors.Contains(a))return;
            if(a!=selected)SelectSurvivor(a,false);
            if(command==0){tracking=!tracking;return;}
            if(!manualOrders)return;
            if(command==1)actors.Rally(a);
            else{a.state.automatic=command==3&&enabled;if(!a.state.automatic)actors.Cancel(a);}
        }
        internal void DisplayInterface(InterfaceBinding[] bindings,SurvivorActor a){
            var s=a.state;
            foreach(var b in bindings){
                if(!b)continue;
                if(b.target==BindingTarget.SelectedSurvivor||b.target==BindingTarget.Row){
                    bool enabled=s.health>0&&(b.method=="Follow"||manualOrders);
                    if(b.button)b.button.interactable=enabled;
                    if(b.toggle)b.toggle.interactable=enabled;
                }
                switch(b.value){
                    case InspectorValue.Name:b.Text(s.name);break;
                    case InspectorValue.Occupation:b.Text(occupationLabel.Get((s.profession,s.activity),v=>string.IsNullOrWhiteSpace(v.Item1)?v.Item2.ToString():v.Item1+" · "+v.Item2));break;
                    case InspectorValue.Health:b.Meter(s.health);break;
                    case InspectorValue.Stamina:b.Meter(s.motion!=null&&s.motion.capacity>0?s.stamina*100/s.motion.capacity:-1);break;
                    case InspectorValue.Hunger:b.Meter(s.hunger);break;
                    case InspectorValue.Thirst:b.Meter(s.thirst);break;
                    case InspectorValue.Fatigue:b.Meter(s.fatigue);break;
                    case InspectorValue.Carrying:b.Text(carryingLabel.Get((s.CarryTotal,s.carried[0],s.carried[1]),v=>$"Carrying: {v.Item1}/18  |  F {v.Item2}  W {v.Item3}"));break;
                    case InspectorValue.Portrait:
                        var c=Character(s.appearanceId,Pool(s));
                        if(b.portrait)b.portrait.texture=c!=null&&c.portrait?c.portrait:(s.gender==SurvivorGender.Female?femaleSurvivorPortrait:maleSurvivorPortrait);
                        break;
                    case InspectorValue.Follow:b.Text(tracking&&a==selected?"Unfollow":"Follow");break;
                    case InspectorValue.Automatic:if(b.toggle)b.toggle.SetIsOnWithoutNotify(s.automatic);break;
                    case InspectorValue.Manual:if(b.gameObject.activeSelf!=manualOrders)b.gameObject.SetActive(manualOrders);break;
                    case InspectorValue.Colony:b.Text(colonyTitle.Get(town.Colony.DisplayName,v=>"Colony — "+v));break;
                }
            }
        }
    }
}
