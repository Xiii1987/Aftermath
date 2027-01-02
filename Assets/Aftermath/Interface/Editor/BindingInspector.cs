using UnityEngine;
using UnityEditor;
using Aftermath.Prototype;
using System.Linq;
using System.Reflection;
namespace Aftermath.BuildingWorkshop.Editor
{
    [CustomEditor(typeof(InterfaceBinding))]
    public sealed class BindingInspector:UnityEditor.Editor {
        public override void OnInspectorGUI(){
            serializedObject.Update();
            DrawPropertiesExcluding(serializedObject,"m_Script","method");
            serializedObject.ApplyModifiedProperties();
            var b=(InterfaceBinding)target;
            if(b.target==BindingTarget.None)return;
            var methods=InterfaceBinding.TypeOf(b.target).GetMethods(BindingFlags.Instance|BindingFlags.Public|BindingFlags.DeclaredOnly)
                .Where(m=>!m.IsSpecialName&&!m.ContainsGenericParameters&&m.ReturnType==typeof(void)&&
                    (b.stringArgument?m.GetParameters().Length==1&&m.GetParameters()[0].ParameterType==typeof(string):
                    b.toggle?m.GetParameters().Length==1&&m.GetParameters()[0].ParameterType==typeof(bool):m.GetParameters().Length==0))
                .Select(m=>m.Name).Distinct().OrderBy(n=>n).ToList();
            methods.Insert(0,"Choose method");
            int before=Mathf.Max(0,methods.IndexOf(b.method));
            int after=EditorGUILayout.Popup("Action",before,methods.ToArray());
            if(after!=before){Undo.RecordObject(b,"Bind action");b.method=methods[after];EditorUtility.SetDirty(b);}
            if(after==0)EditorGUILayout.HelpBox("Choose a compatible action and assign a Button or Toggle.",MessageType.Warning);
        }
    }
}
