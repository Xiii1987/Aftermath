using UnityEngine;
using UnityEngine.UI;
using UnityEngine.EventSystems;
namespace Aftermath.Prototype
{
    public enum WindowSize { Fixed, FitContent, Stretch }
    public sealed class InterfacePanel:MonoBehaviour,IPointerDownHandler {
        public bool survivor,moveable=true,resizable=true,closeable=true,resizeWidth=true,resizeHeight=true;
        public WindowSize width,height;
        public Vector2 min=new Vector2(230,180),max=new Vector2(850,980);
        public Button close;
        public ScrollRect body;
        public System.Action closed;
        WindowSlot slot;
        string key;
        RectTransform Rect=> (RectTransform)transform;
        Vector2 Min=>slot.overrideLimits?slot.min:min;
        Vector2 Max=>slot.overrideLimits?slot.max:max;
        [System.Serializable] class Placement {public Vector2 offset,size;public bool x,y;}
        Placement user;
        public void Setup(WindowSlot entry,string layout){
            slot=entry;key=layout==null?null:"Aftermath.UI.1."+layout+"."+slot.id;
            Rect.anchorMin=Rect.anchorMax=slot.anchor;Rect.pivot=slot.pivot;
            if(close){close.gameObject.SetActive(closeable&&slot.allowClose);if(key!=null)close.onClick.AddListener(Close);}
            foreach(var g in GetComponentsInChildren<InterfaceGrip>(true)){
                if(g.resize)g.gameObject.SetActive(resizable&&slot.allowResize);
                else g.enabled=moveable&&slot.allowMove;
            }
            user=null;
            if(key!=null&&PlayerPrefs.HasKey(key)){
                try{user=JsonUtility.FromJson<Placement>(PlayerPrefs.GetString(key));}catch(System.ArgumentException){}
            }
            if(user==null||float.IsNaN(user.offset.sqrMagnitude+user.size.sqrMagnitude)||float.IsInfinity(user.offset.sqrMagnitude+user.size.sqrMagnitude)||user.size.x<=0||user.size.y<=0)
                user=new Placement{offset=slot.offset,size=slot.size};
            Fit();
        }
        int layoutPasses=2;
        public bool NeedsFit=>layoutPasses>0;
        public void Invalidate()=>layoutPasses=2;
        void OnEnable()=>Invalidate();
        public void Fit(){
            if(layoutPasses>0)layoutPasses--;
            var bounds=((RectTransform)transform.parent).rect;
            var size=slot.size;
            for(int i=0;i<2;i++){
                var mode=i==0?width:height;
                bool manual=resizable&&slot.allowResize&&(i==0?resizeWidth&&user.x:resizeHeight&&user.y);
                if(manual)size[i]=user.size[i];
                else if(mode==WindowSize.Stretch)size[i]=bounds.size[i];
                else if(mode==WindowSize.FitContent){
                    size[i]=LayoutUtility.GetPreferredSize(Rect,i);
                    if(body&&body.content)size[i]+=Mathf.Max(0,LayoutUtility.GetPreferredSize(body.content,i)-LayoutUtility.GetPreferredSize((RectTransform)body.transform,i));
                }
                size[i]=Mathf.Min(bounds.size[i],Mathf.Clamp(size[i],Min[i],Max[i]));
                if(i==0&&!Mathf.Approximately(Rect.rect.width,size.x))Rect.SetSizeWithCurrentAnchors(RectTransform.Axis.Horizontal,size.x);
            }
            if(Rect.sizeDelta!=size)Rect.sizeDelta=size;
            Vector2 p=moveable&&slot.allowMove?user.offset:slot.offset;
            var lo=Vector2.Scale(size,slot.pivot)-Vector2.Scale(bounds.size,slot.anchor);
            Rect.anchoredPosition=Vector2.Max(lo,Vector2.Min(p,lo+bounds.size-size));
        }
        public void Adjust(Vector2 delta,Vector2 dir){
            if(slot==null)return;
            if(dir==Vector2.zero){
                if(!moveable||!slot.allowMove)return;
                user.offset=Rect.anchoredPosition+delta;
            }else{
                if(!resizable||!slot.allowResize)return;
                user.offset=Rect.anchoredPosition;
                for(int i=0;i<2;i++){
                    if(dir[i]==0||!(i==0?resizeWidth:resizeHeight))continue;
                    float old=Rect.sizeDelta[i];
                    user.size[i]=Mathf.Clamp(old+delta[i]*Mathf.Sign(dir[i]),Min[i],Max[i]);
                    user.offset[i]+=(user.size[i]-old)*(slot.pivot[i]-(dir[i]<0?1:0));
                    if(i==0)user.x=true;else user.y=true;
                }
            }
            Fit();
        }
        public void Save(){if(key!=null)PlayerPrefs.SetString(key,JsonUtility.ToJson(user));}
        public void ResetPlacement(){if(key!=null)PlayerPrefs.DeleteKey(key);user=new Placement{offset=slot.offset,size=slot.size};Fit();}
        public void Raise()=>transform.SetAsLastSibling();
        public void OnPointerDown(PointerEventData e)=>Raise();
        public void Close(){if(slot!=null&&closeable&&slot.allowClose){Save();gameObject.SetActive(false);closed?.Invoke();}}
        public void Open(){gameObject.SetActive(true);Raise();Fit();}
    }
}
