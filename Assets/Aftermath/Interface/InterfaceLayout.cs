using System;
using System.Collections.Generic;
using UnityEngine;
namespace Aftermath.Prototype
{
    [Serializable] public class WindowSlot {
        public string id=Guid.NewGuid().ToString("N");
        public InterfacePanel panel;
        public Vector2 anchor=new Vector2(1,1),pivot=new Vector2(1,1),offset=new Vector2(-24,-160),size=new Vector2(360,490);
        public bool open=true,locked,overrideLimits,allowMove=true,allowResize=true,allowClose=true;
        public Vector2 min=new Vector2(210,150),max=new Vector2(900,960);
    }
    [CreateAssetMenu(menuName="Aftermath/Interface/Layout")]
    public sealed class InterfaceLayout:ScriptableObject {
        public int version=1;
        public string identity;
        public Vector2 resolution=new Vector2(1920,1080);
        public Texture2D backdrop;
        public List<WindowSlot> windows=new List<WindowSlot>();
    }
}
