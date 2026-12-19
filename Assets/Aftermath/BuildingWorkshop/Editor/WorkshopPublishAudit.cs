// Put in Assets/Aftermath/BuildingWorkshop/Editor. Read-only audit.
using System;
using System.Text;
using UnityEditor;
using UnityEngine;
using Aftermath.Buildings.Editor;
using Aftermath.Prototype;

namespace Aftermath.BuildingWorkshop.Editor
{
    internal static class WorkshopPublishAudit
    {
        [MenuItem("Window/Aftermath Utilities/Diagnostics/Audit Workshop publishing")]
        static void Audit()
        {
            var selected=Selection.activeObject as WorkshopDesign;
            int count=0;
            foreach(string guid in AssetDatabase.FindAssets("t:WorkshopDesign")){
                var d=AssetDatabase.LoadAssetAtPath<WorkshopDesign>(AssetDatabase.GUIDToAssetPath(guid));
                if(!d || (selected && d!=selected))continue;
                count++;
                try{Inspect(d);}catch(Exception error){Debug.LogException(error,d);}
            }
            if(count==0)Debug.LogWarning("No saved Workshop designs found.");
        }

        static string PathOf(UnityEngine.Object asset)=>asset?AssetDatabase.GetAssetPath(asset):"(missing)";

        static void Inspect(WorkshopDesign d)
        {
            var t=d.worldTemplate;
            var report=new StringBuilder("Workshop audit — "+d.buildingName);
            report.AppendLine().AppendLine("Design "+PathOf(d));
            report.AppendLine("Last bake "+PathOf(d.lastBakedPrefab));
            report.AppendLine("Published template "+PathOf(t));
            if(!t){
                Debug.LogWarning(report+"No linked template. Check the Workshop publication status.",d);
                return;
            }
            report.AppendLine("World prefab "+PathOf(t.visualPrefab));
            bool current=d.lastBakedPrefab && t.visualPrefab==d.lastBakedPrefab;
            bool visual=UrbanBuildingVisuals.ValidPrefab(t);
            bool retired=StarterBuildings.Retired(t);
            bool spawnable=DesignerPlotPacker.IsSpawnable(t);
            report.AppendLine($"Matches latest bake {current}, valid prefab {visual}, retired {retired}");
            report.AppendLine($"Category {t.category}, weight {t.placementWeight}, spawnable {spawnable}");
            int profiles=0;
            foreach(string guid in AssetDatabase.FindAssets("t:UrbanWorldProfile")){
                string path=AssetDatabase.GUIDToAssetPath(guid);
                var profile=AssetDatabase.LoadAssetAtPath<UrbanWorldProfile>(path);
                if(!profile)continue;
                bool listed=profile.templates!=null && Array.IndexOf(profile.templates,t)>=0;
                if(listed)profiles++;
                report.AppendLine(path+" lists template: "+listed);
            }
            if(!current||!visual||retired||!spawnable||profiles==0)Debug.LogWarning(report.ToString(),d);
            else Debug.Log(report.ToString(),d);
        }
    }
}
