using UnityEditor;
using UnityEngine;
using Aftermath.Prototype.Editor;

namespace Aftermath.BuildingWorkshop.Editor
{
    // Keep the existing Workshop window identity so Unity restores saved layouts and drafts.
    public sealed partial class WorkshopWindow
    {
        internal enum Page { Sandbox, World, Workshop, Materials }
        static readonly string[] Pages={"Sandbox Manager","World Builder","Building Workshop","Materials Lab"};
        [SerializeField] Page page=Page.Workshop;
        [SerializeField] PrototypeTools sandbox;
        [SerializeField] UrbanWorldBuilder world;
        [SerializeField] MaterialLabWindow lab;

        [MenuItem("Aftermath/Aftermath Suite",false,1)]
        static void OpenSuite()=>GetWindow<WorkshopWindow>("Aftermath Suite").Focus();

        internal static WorkshopWindow Navigate(Page destination){
            var host=GetWindow<WorkshopWindow>("Aftermath Suite");
            host.page=destination;
            host.Repaint();
            return host;
        }

        T Panel<T>(ref T panel) where T:ScriptableObject {
            if(!panel){
                panel=CreateInstance<T>();
                panel.hideFlags=HideFlags.HideAndDontSave;
            }
            return panel;
        }
        internal UrbanWorldBuilder WorldPanel {
            get { var p=Panel(ref world);p.host=this;return p; }
        }
        internal MaterialLabWindow LabPanel {
            get { var p=Panel(ref lab);p.host=this;return p; }
        }
        internal void SyncWeight(WorkshopDesign design,int value){
            if(source!=design||!draft)return;
            Undo.RecordObject(draft,"Change spawn weight");
            draft.placementWeight=value;
        }
        void OnProjectChange(){if(world)world.InvalidateWeights();}
        void Update(){if(lab)LabPanel.Tick();}
        void DrawSuite(){
            int next=GUILayout.Toolbar((int)page,Pages,EditorStyles.toolbarButton,GUILayout.Height(22));
            if(next!=(int)page){
                GUI.FocusControl(null);
                page=(Page)next;
                Repaint();
                GUIUtility.ExitGUI();
            }
            switch(page){
                case Page.Sandbox: Panel(ref sandbox).Draw(this);break;
                case Page.World: WorldPanel.Draw();break;
                case Page.Workshop: DrawV2();break;
                case Page.Materials: LabPanel.Draw();break;
            }
            hasUnsavedChanges=dirty||(lab&&lab.Modified);
        }
    }
}
