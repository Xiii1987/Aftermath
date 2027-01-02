using UnityEngine;
using UnityEngine.EventSystems;
namespace Aftermath.Prototype
{
    public sealed class InterfaceGrip:MonoBehaviour,IDragHandler,IBeginDragHandler,IEndDragHandler {
        public bool resize;
        public Vector2 direction=new Vector2(1,-1);
        InterfacePanel panel;
        public void OnBeginDrag(PointerEventData e){panel=GetComponentInParent<InterfacePanel>();if(panel)panel.Raise();}
        public void OnDrag(PointerEventData e){
            if(!panel||e.button!=PointerEventData.InputButton.Left)return;
            panel.Adjust(e.delta/panel.GetComponentInParent<Canvas>().rootCanvas.scaleFactor,resize?direction:Vector2.zero);
        }
        public void OnEndDrag(PointerEventData e){if(panel)panel.Save();}
    }
}
