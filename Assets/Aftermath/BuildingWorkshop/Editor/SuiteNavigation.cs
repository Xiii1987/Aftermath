using UnityEditor;
using UnityEngine;

namespace Aftermath.BuildingWorkshop.Editor
{
    internal static class SuiteNavigation
    {
        internal const float HeaderHeight=36;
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
