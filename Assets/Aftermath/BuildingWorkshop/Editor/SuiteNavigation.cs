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
        static float dragStart,dragPixels;
        static float Number(GUIContent label,float value,float min,float max,bool integral,GUILayoutOption[] options){
            var rect=EditorGUILayout.GetControlRect(true,EditorGUIUtility.singleLineHeight,options);
            var oldWidth=EditorGUIUtility.labelWidth;
            try{
                float prefix=Mathf.Min(oldWidth,Mathf.Max(0,rect.width-108));
                EditorGUIUtility.labelWidth=prefix;
                var track=new Rect(rect.x+prefix,rect.y+2,Mathf.Max(1,rect.width-prefix-65),rect.height);
                var field=new Rect(rect.xMax-60,rect.y,60,rect.height);
                var caption=new Rect(rect.x,rect.y,prefix,rect.height);
                GUI.Label(caption,label,EditorStyles.label);
                EditorGUIUtility.AddCursorRect(caption,MouseCursor.SlideArrow);
                int id=GUIUtility.GetControlID(FocusType.Passive,caption);
                var ev=Event.current;
                if(GUI.enabled&&GUIUtility.hotControl==0&&ev.type==EventType.MouseDown&&ev.button==0&&(caption.Contains(ev.mousePosition)||track.Contains(ev.mousePosition)))
                    GUIUtility.keyboardControl=0; // Commit only on explicit pointer transfer.
                if(GUI.enabled&&GUIUtility.hotControl==0&&ev.type==EventType.MouseDown&&ev.button==0&&caption.Contains(ev.mousePosition)){
                    GUIUtility.hotControl=id;dragStart=value;dragPixels=0;ev.Use();
                }else if(GUIUtility.hotControl==id&&ev.type==EventType.MouseDrag){
                    dragPixels+=ev.delta.x*(ev.shift ? .1f : 1);
                    value=dragStart+dragPixels*(max-min)/200;
                    GUI.changed=true;ev.Use();
                }else if(GUIUtility.hotControl==id&&ev.rawType==EventType.MouseUp){
                    GUIUtility.hotControl=0;ev.Use();
                }
                bool previousChange=GUI.changed;
                EditorGUI.BeginChangeCheck();
                float dragged=GUI.HorizontalSlider(track,value,min,max);
                if(EditorGUI.EndChangeCheck()&&float.IsFinite(dragged)&&
                   (ev.rawType==EventType.MouseDown||ev.rawType==EventType.MouseDrag||ev.rawType==EventType.MouseUp)){
                    value=integral?Mathf.Round(dragged):dragged;
                }
                else GUI.changed=previousChange;
                previousChange=GUI.changed;
                EditorGUI.BeginChangeCheck();
                float precise=integral?EditorGUI.DelayedIntField(field,Mathf.RoundToInt(value)):EditorGUI.DelayedFloatField(field,value);
                if(EditorGUI.EndChangeCheck()&&float.IsFinite(precise))value=precise;
                else GUI.changed=previousChange;
                return Mathf.Clamp(value,min,max);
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
