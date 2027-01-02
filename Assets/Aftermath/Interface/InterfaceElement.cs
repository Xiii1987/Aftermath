using UnityEngine;
using UnityEngine.UI;
using UnityEngine.EventSystems;
using TMPro;

namespace Aftermath.Prototype
{
    public enum IconSide { Left,Right,Top }
    public sealed class InterfaceElement:MonoBehaviour,IPointerEnterHandler,IPointerExitHandler,IPointerDownHandler,IPointerUpHandler,ISelectHandler,IDeselectHandler {
        public string role="Body";
        public bool localStyle,keepTypography,keepSurface,keepSpacing;
        public InterfaceStyle local=new InterfaceStyle();
        public Image surface,icon,fill;
        public Sprite symbol;
        public Graphic caption;
        public IconSide iconSide;
        public bool iconOnly;
        public bool useThemeFont=true,useThemeMaterial=true,useThemeColour=true,useThemeSize=true;
        public float iconSize=22,gap=6;
        public Selectable control;
        InterfaceStyle active;
        bool hover,down,focus,disabled,chosen;
        public void Apply(InterfaceTheme theme){
            active=localStyle||!theme?local:theme.Find(role)??local;
            if(caption is TMP_Text t&&!keepTypography){
                if(useThemeFont&&(active.font||TMP_Settings.defaultFontAsset))t.font=active.font?active.font:TMP_Settings.defaultFontAsset;
                if(useThemeMaterial&&t.font)t.fontSharedMaterial=active.preset?active.preset:t.font.material;
                t.spriteAsset=active.sprites;
                if(useThemeSize)t.fontSize=active.size;if(useThemeColour)t.color=active.text;
            }
            if(surface&&!keepSurface){
                surface.sprite=active.surface;surface.type=active.surface?Image.Type.Sliced:Image.Type.Simple;
                if(surface.TryGetComponent<Outline>(out var o)){
                    o.enabled=active.outline>0;o.effectColor=active.border;o.effectDistance=new Vector2(active.outline,-active.outline);
                }
            }
            if(fill)fill.color=active.fill;
            if(!keepSpacing&&TryGetComponent<HorizontalOrVerticalLayoutGroup>(out var group)){
                group.spacing=active.spacing;int p=active.padding;group.padding=new RectOffset(p,p,p,p);
            }
            if(icon){
                icon.sprite=symbol?symbol:active.defaultIcon;icon.enabled=icon.sprite;
                var r=icon.rectTransform;bool top=iconSide==IconSide.Top;
                float sign=iconSide==IconSide.Right?-1:1;
                r.anchorMin=r.anchorMax=iconOnly?Vector2.one*.5f:top?new Vector2(.5f,1):new Vector2(sign>0?0:1,.5f);
                r.sizeDelta=Vector2.one*iconSize;
                r.anchoredPosition=iconOnly?Vector2.zero:(top?Vector2.down:Vector2.right*sign)*(gap+iconSize*.5f);
                if(caption){
                    caption.enabled=!iconOnly;float inset=icon.enabled?iconSize+gap*2:0;
                    caption.rectTransform.offsetMin=new Vector2(!top&&sign>0?inset:0,0);
                    caption.rectTransform.offsetMax=new Vector2(sign<0?-inset:0,top?-inset:0);
                }
            }
            Refresh();
        }
        public void Paint(UIState state){
            if(active==null)return;
            if(surface&&!keepSurface)surface.color=active.background.Get(state);
            if(icon)icon.color=active.icon.Get(state);
        }
        void Refresh(){
            disabled=control&&!control.IsInteractable();chosen=control is Toggle t&&t.isOn;
            Paint(!control?UIState.Normal:disabled?UIState.Disabled:down?UIState.Pressed:chosen?UIState.Selected:focus?UIState.Focused:hover?UIState.Hover:UIState.Normal);
        }
        void LateUpdate(){if(control&&(disabled==control.IsInteractable()||chosen!=(control is Toggle t&&t.isOn)))Refresh();}
        void OnDisable(){hover=down=focus=false;Refresh();}
        public void OnPointerEnter(PointerEventData e){hover=true;Refresh();}
        public void OnPointerExit(PointerEventData e){hover=false;Refresh();}
        public void OnPointerDown(PointerEventData e){
            var panel=GetComponentInParent<InterfacePanel>();if(panel)panel.Raise();down=true;Refresh();
        }
        public void OnPointerUp(PointerEventData e){down=false;Refresh();}
        public void OnSelect(BaseEventData e){focus=true;Refresh();}
        public void OnDeselect(BaseEventData e){focus=false;down=false;Refresh();}
    }
}
