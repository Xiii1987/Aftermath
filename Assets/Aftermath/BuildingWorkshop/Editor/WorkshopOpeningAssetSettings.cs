using System;
using UnityEditor;
using UnityEngine;

namespace Aftermath.BuildingWorkshop.Editor
{
    public sealed class WorkshopOpeningAssetSettings : ScriptableObject
    {
        public GameObject prefab;
        public float width,height,sill;
        public int span;
        public Vector3 rotation;
        const string Folder=WorkshopAssets.Root+"/OpeningSettings";
        static string PathFor(GameObject asset){
            var guid=AssetDatabase.AssetPathToGUID(AssetDatabase.GetAssetPath(asset));
            if(string.IsNullOrEmpty(guid))throw new InvalidOperationException("Opening settings require a saved prefab asset.");
            return Folder+"/"+guid+".asset";
        }
        internal static WorkshopOpeningAssetSettings Load(GameObject asset)=>AssetDatabase.LoadAssetAtPath<WorkshopOpeningAssetSettings>(PathFor(asset));
        internal static void Save(GameObject asset,WorkshopOpenings.Preset p){
            var path=PathFor(asset);WorkshopAssets.Folder(Folder);
            var settings=AssetDatabase.LoadAssetAtPath<WorkshopOpeningAssetSettings>(path);
            if(settings==null){settings=CreateInstance<WorkshopOpeningAssetSettings>();AssetDatabase.CreateAsset(settings,path);}
            Undo.RecordObject(settings,"Save opening asset settings");
            settings.prefab=asset;settings.width=p.width;settings.height=p.height;settings.sill=p.sill;settings.span=p.span;settings.rotation=p.rotation;
            EditorUtility.SetDirty(settings);AssetDatabase.SaveAssets();
        }
    }
}
