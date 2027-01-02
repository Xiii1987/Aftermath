using UnityEngine;
using UnityEngine.UI;
using TMPro;
using System.Reflection;
namespace Aftermath.Prototype
{
    public enum InspectorValue { None,Name,Occupation,Health,Stamina,Hunger,Thirst,Fatigue,Carrying,Portrait,Automatic,Follow,Manual,Colony }
    public enum BindingTarget { None,SelectedSurvivor,Panel,Game,Row }
    public sealed class InterfaceBinding:MonoBehaviour {
        public InspectorValue value;
        public BindingTarget target;
        public string method,argument;
        public bool stringArgument;
        public TMP_Text label;
        public Slider bar;
        public RawImage portrait;
        public Toggle toggle;
        public Button button;
        public string prefix;
        public static System.Type TypeOf(BindingTarget t)=>t==BindingTarget.Panel?typeof(InterfacePanel):t==BindingTarget.Game?typeof(AftermathGame):typeof(SurvivorCommands);
        public MethodInfo Resolve()=>target==BindingTarget.None?null:TypeOf(target).GetMethod(method??"",BindingFlags.Instance|BindingFlags.Public,null,
            stringArgument?new[]{typeof(string)}:toggle?new[]{typeof(bool)}:System.Type.EmptyTypes,null);
        object bound;
        System.Action action;
        System.Action<string> withText;
        System.Action<bool> withBool;
        public void Bind(object context){
            if(target==BindingTarget.None||ReferenceEquals(bound,context))return;
            if(button)button.onClick.RemoveListener(InvokeBound);
            if(toggle)toggle.onValueChanged.RemoveListener(Change);
            bound=context;action=null;withText=null;withBool=null;
            if(context==null)return;
            var m=Resolve();if(m==null)return;
            if(stringArgument)withText=(System.Action<string>)m.CreateDelegate(typeof(System.Action<string>),context);
            else if(toggle)withBool=(System.Action<bool>)m.CreateDelegate(typeof(System.Action<bool>),context);
            else action=(System.Action)m.CreateDelegate(typeof(System.Action),context);
            if(button)button.onClick.AddListener(InvokeBound);
            if(toggle)toggle.onValueChanged.AddListener(Change);
        }
        void InvokeBound(){if(bound is Object o&&!o)return;if(stringArgument)withText?.Invoke(argument);else action?.Invoke();}
        void Change(bool b){if(stringArgument)InvokeBound();else withBool?.Invoke(b);}
        void OnDestroy()=>Bind(null);
        public void Text(string s){
            if(!label||label.text==s)return;
            label.text=s;var panel=GetComponentInParent<InterfacePanel>();
            if(panel&&(panel.width==WindowSize.FitContent||panel.height==WindowSize.FitContent))panel.Invalidate();
        }
        int last=int.MinValue;
        public void Meter(float v){
            if(bar)bar.SetValueWithoutNotify(Mathf.Clamp(v,0,100));
            int n=Mathf.RoundToInt(v);if(n==last)return;last=n;
            Text(n<0?prefix+" —":prefix+"   "+n+"%");
        }
    }
}
