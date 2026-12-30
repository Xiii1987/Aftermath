using UnityEditor;
using UnityEngine;

namespace Aftermath.BuildingWorkshop.Editor
{
    internal static class SuiteNavigation
    {
        internal const float HeaderHeight=25;
        // Give the numeric editor its own hit rectangle. The slider track cannot capture
        // its mouse-down, and typing a partial value does not rebuild the preview.
        internal static float Slider(string label,float value,float min,float max,params GUILayoutOption[] options)
            =>Slider(new GUIContent(label),value,min,max,options);
        internal static float Slider(GUIContent label,float value,float min,float max,params GUILayoutOption[] options)
            =>Number(label,value,min,max,false,options);
        internal static int IntSlider(string label,int value,int min,int max,params GUILayoutOption[] options)
            =>IntSlider(new GUIContent(label),value,min,max,options);
        internal static int IntSlider(GUIContent label,int value,int min,int max,params GUILayoutOption[] options)
            =>Mathf.RoundToInt(Number(label,value,min,max,true,options));
        static readonly int NumberHash="Aftermath.SuiteNavigation.Number".GetHashCode();
        static float dragStart,dragPixels,thumbGrabOffset;
        static bool captionDrag;

        static float Number(GUIContent label,float value,float min,float max,bool integral,GUILayoutOption[] options){
            var rect=EditorGUILayout.GetControlRect(true,EditorGUIUtility.singleLineHeight,options);
            var oldWidth=EditorGUIUtility.labelWidth;
            try{
                float prefix=Mathf.Min(oldWidth,Mathf.Max(0,rect.width-108));
                EditorGUIUtility.labelWidth=prefix;
                var track=new Rect(rect.x+prefix,rect.y+2,Mathf.Max(1,rect.width-prefix-65),rect.height);
                var field=new Rect(rect.xMax-60,rect.y,60,rect.height);
                var caption=new Rect(rect.x,rect.y,prefix,rect.height);
                // One stable pointer ID for caption and track, allocated on every GUI event.
                // Neither the drawing styles nor the delayed field need to own this drag.
                int id=GUIUtility.GetControlID(NumberHash,FocusType.Passive);
                GUI.Label(caption,label,EditorStyles.label);
                EditorGUIUtility.AddCursorRect(caption,MouseCursor.SlideArrow);

                var sliderStyle=GUI.skin.horizontalSlider;
                var thumbStyle=GUI.skin.horizontalSliderThumb;
                float thumbWidth=Mathf.Min(track.width,thumbStyle.fixedWidth>0?thumbStyle.fixedWidth:10);
                float thumbHeight=thumbStyle.fixedHeight>0?thumbStyle.fixedHeight:track.height;
                float left=track.x+thumbWidth*.5f,right=track.xMax-thumbWidth*.5f;
                float Center(float number)=>Mathf.Lerp(left,right,Mathf.InverseLerp(min,max,number));
                Rect Thumb(float number)=>new Rect(Center(number)-thumbWidth*.5f,track.center.y-thumbHeight*.5f,thumbWidth,thumbHeight);
                float TrackValue(float x)=>right>left?Mathf.Lerp(min,max,Mathf.Clamp01((x-thumbGrabOffset-left)/(right-left))):value;

                var ev=Event.current;
                bool pointerEdit=false;
                float pointerValue=value;
                var type=ev.GetTypeForControl(id);
                if(GUI.enabled&&GUIUtility.hotControl==0&&type==EventType.MouseDown&&ev.button==0&&
                   (caption.Contains(ev.mousePosition)||track.Contains(ev.mousePosition))){
                    // Transfer keyboard focus only on intentional caption/track clicks.
                    // Never clear it merely because a delayed text field is being redrawn.
                    GUIUtility.keyboardControl=0;
                    GUIUtility.hotControl=id;
                    captionDrag=caption.Contains(ev.mousePosition);
                    dragStart=value;dragPixels=0;
                    if(!captionDrag){
                        bool onThumb=Thumb(value).Contains(ev.mousePosition);
                        thumbGrabOffset=onThumb?ev.mousePosition.x-Center(value):0;
                        pointerValue=onThumb?value:TrackValue(ev.mousePosition.x);pointerEdit=true;
                    }
                    ev.Use();
                }else if(GUIUtility.hotControl==id){
                    if(type==EventType.MouseDrag&&GUI.enabled){
                        if(captionDrag){
                            dragPixels+=ev.delta.x*(ev.shift ? .1f : 1);
                            pointerValue=dragStart+dragPixels*(max-min)/200;
                        }else pointerValue=TrackValue(ev.mousePosition.x);
                        pointerEdit=true;ev.Use();
                    }else if(ev.rawType==EventType.MouseUp&&ev.button==0){
                        // Release even if another IMGUI consumer already used the event.
                        GUIUtility.hotControl=0;
                        if(ev.type!=EventType.Used)ev.Use();
                    }
                }

                bool previousChange=GUI.changed;
                EditorGUI.BeginChangeCheck();
                float precise=integral?EditorGUI.DelayedIntField(field,Mathf.RoundToInt(value)):EditorGUI.DelayedFloatField(field,value);
                bool fieldChanged=EditorGUI.EndChangeCheck();
                // Slider values come from our captured pointer, not GUI.changed or the
                // native slider's event handling. Text values remain strictly delayed.
                float next=pointerEdit?pointerValue:fieldChanged?precise:value;
                if(float.IsFinite(next)){
                    if(integral)next=Mathf.Round(next);
                    next=Mathf.Clamp(next,min,max);
                }else next=value;
                GUI.changed=previousChange||((pointerEdit||fieldChanged)&&next!=value);

                if(ev.type==EventType.Repaint){
                    var thumb=Thumb(next);
                    bool active=GUIUtility.hotControl==id&&!captionDrag;
                    sliderStyle.Draw(track,GUIContent.none,track.Contains(ev.mousePosition),active,false,false);
                    thumbStyle.Draw(thumb,GUIContent.none,thumb.Contains(ev.mousePosition),active,false,false);
                }
                return next;
            }finally{EditorGUIUtility.labelWidth=oldWidth;}
        }
        internal static readonly Color Selected=new Color(.48f,.72f,.52f);
        internal static bool Button(string label,bool selected,params GUILayoutOption[] options){
            var old=GUI.backgroundColor;
            try{
                if(selected)GUI.backgroundColor=Selected;
                return GUILayout.Button(label,options);
            }finally{GUI.backgroundColor=old;}
        }
        internal static int Row(int selected,string[] labels,float height){
            int next=selected;
            using(new EditorGUILayout.HorizontalScope()){
                for(int i=0;i<labels.Length;i++)
                    if(Button(labels[i],selected==i,GUILayout.Height(height),GUILayout.ExpandWidth(true)))next=i;
            }
            return next;
        }
    }
}
