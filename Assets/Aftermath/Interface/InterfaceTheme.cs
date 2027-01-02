using UnityEngine;
using TMPro;
using System.Collections.Generic;

namespace Aftermath.Prototype
{
    public enum UIState { Normal, Hover, Pressed, Selected, Focused, Disabled }
    [System.Serializable] public class Ink {
        public Color normal=new Color(.07f,.19f,.14f),hover=new Color(.13f,.36f,.24f),
            pressed=new Color(.04f,.12f,.08f),selected=new Color(.16f,.44f,.25f),
            focused=new Color(.11f,.32f,.23f),disabled=Color.gray;
        public Color Get(UIState s)=>s switch {
            UIState.Hover=>hover,UIState.Pressed=>pressed,UIState.Selected=>selected,
            UIState.Focused=>focused,UIState.Disabled=>disabled,_=>normal};
    }
    [System.Serializable] public class InterfaceStyle {
        public string role="Body";
        public TMP_FontAsset font;
        public TMP_SpriteAsset sprites;
        public Material preset;
        public float size=18;
        public Color text=Color.white,fill=new Color(.35f,.8f,.52f),border=new Color(.25f,.54f,.38f);
        public Ink background=new Ink(),icon=new Ink{normal=Color.white,hover=Color.white,pressed=Color.gray,selected=Color.white,focused=Color.white};
        public Sprite surface,defaultIcon;
        public float outline,spacing=6;
        public int padding=6;
    }
    [CreateAssetMenu(menuName="Aftermath/Interface/Theme")]
    public sealed class InterfaceTheme:ScriptableObject {
        public int version=1;
        public List<InterfaceStyle> styles=new List<InterfaceStyle>();
        public InterfaceStyle Find(string key)=>styles.Find(s=>s.role==key);
    }
}
