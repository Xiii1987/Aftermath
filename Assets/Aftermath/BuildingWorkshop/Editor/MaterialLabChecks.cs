using System;
using System.Linq;
using UnityEditor;
using UnityEngine;
using Object=UnityEngine.Object;

namespace Aftermath.BuildingWorkshop.Editor
{
    internal static class MaterialLabChecks
    {
        [MenuItem("Window/Aftermath Utilities/Tests/Material Lab")]
        static void Run(){
            WorkshopBrickLab.CheckGenerator();
            var recipe=ScriptableObject.CreateInstance<MaterialLabRecipe>();
            var input=new Texture2D(31,57,TextureFormat.RGBA32,false);
            var data=new Color32[31*57];
            for(int i=0;i<data.Length;i++)data[i]=new Color32((byte)(i%251),87,12,(byte)(i%256));
            input.SetPixels32(data);input.Apply();
            try{
                if(!MaterialLabAssets.World||!MaterialLabAssets.World.isSupported)throw new Exception("World shader unavailable");
                recipe.width=32;recipe.height=64;recipe.albedo=input;
                foreach(LabSource source in Enum.GetValues(typeof(LabSource))){
                    recipe.source=source;
                    int count=source==LabSource.Metal?4:source==LabSource.Plastic||source==LabSource.Wood?2:
                        source==LabSource.Concrete||source==LabSource.Roofing||source==LabSource.Render?3:1;
                    for(int k=0;k<count;k++){
                        recipe.style=k;
                        var a=new MaterialLabBake(recipe,true);var b=new MaterialLabBake(recipe,true);
                        if(!a.colour.SequenceEqual(b.colour)||!a.normal.SequenceEqual(b.normal)||
                           !a.surface.SequenceEqual(b.surface)||!a.height.SequenceEqual(b.height))
                            throw new Exception("Non-deterministic output for "+source);
                        if(recipe.Imported&&(a.w!=31||a.h!=57||!a.colour.SequenceEqual(data)))
                            throw new Exception("Albedo layout or alpha changed");
                    }
                }
                Debug.Log("Materials Lab generator, seed and RGBA layout checks passed.");
            }finally{Object.DestroyImmediate(input);Object.DestroyImmediate(recipe);}
        }
    }
}
