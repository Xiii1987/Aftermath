using System;
using System.IO;
using UnityEditor;
using UnityEngine;
using Object=UnityEngine.Object;
using R=Aftermath.BuildingWorkshop.Editor.MaterialLabRecipe;

namespace Aftermath.BuildingWorkshop.Editor
{
    internal static class MaterialLabAssets
    {
        const string Root=WorkshopAssets.Root+"/Materials";
        internal static Shader World=>Shader.Find("Aftermath/Stylise/World");
        internal static R Find(Material material){
            if(!material)return null;
            foreach(string guid in AssetDatabase.FindAssets("t:MaterialLabRecipe")){
                var recipe=AssetDatabase.LoadAssetAtPath<R>(AssetDatabase.GUIDToAssetPath(guid));
                if(recipe&&recipe.output==material)return recipe;
            }
            return null;
        }
        internal static void Apply(Material m,R r,Texture2D colour,Texture2D normal,Texture2D packed){
            m.SetTexture("_BaseMap",colour);
            m.SetTexture("_BumpMap",normal);
            m.SetFloat("_BumpScale",normal?r.brick.normalStrength:0);
            m.SetTexture("_LabMap",packed);
            m.SetVector("_LabValues",new Vector4(r.painted?0:r.metallic,r.brick.smoothness,1,1));
            m.SetColor("_LabEmission",r.emission);
            m.SetFloat("_EmissionEnabled",r.emissionEnabled?1:0);
            m.SetFloat("_EmissionIntensity",Mathf.Max(0,r.emissionIntensity));
            m.EnableKeyword("_AM_LAB");
            if(packed)m.EnableKeyword("_AM_PACKED");else m.DisableKeyword("_AM_PACKED");
            // Keep a previously configured glass material transparent on regeneration.
            var current=Aftermath.Stylise.WorldShaderGUI.Mode(m);
            if(current!=Aftermath.Stylise.WorldSurfaceMode.Transparent)
                Aftermath.Stylise.WorldShaderGUI.SetMode(m,r.Imported&&r.clipAlpha?Aftermath.Stylise.WorldSurfaceMode.Cutout:Aftermath.Stylise.WorldSurfaceMode.Opaque);
        }
        static Texture2D Write(string path,Color32[] pixels,MaterialLabBake b,bool data,bool normal,bool atlas){
            var temp=new Texture2D(b.w,b.h,TextureFormat.RGBA32,false,data);
            try{
                temp.SetPixels32(pixels);temp.Apply();
                File.WriteAllBytes(path,temp.EncodeToPNG());
            }finally{Object.DestroyImmediate(temp);}
            AssetDatabase.ImportAsset(path,ImportAssetOptions.ForceSynchronousImport);
            var importer=(TextureImporter)AssetImporter.GetAtPath(path);
            importer.textureType=normal?TextureImporterType.NormalMap:TextureImporterType.Default;
            importer.sRGBTexture=!data;
            importer.npotScale=TextureImporterNPOTScale.None;
            importer.maxTextureSize=Mathf.Max(128,Mathf.NextPowerOfTwo(Mathf.Max(b.w,b.h)));
            importer.wrapMode=TextureWrapMode.Repeat;
            importer.mipmapEnabled=!atlas;
            importer.alphaSource=data?TextureImporterAlphaSource.None:TextureImporterAlphaSource.FromInput;
            importer.textureCompression=atlas?TextureImporterCompression.Uncompressed:TextureImporterCompression.CompressedHQ;
            importer.SaveAndReimport();
            return AssetDatabase.LoadAssetAtPath<Texture2D>(path);
        }
        // Repair only maps owned by existing Lab definitions, never the source textures.
        [MenuItem("Window/Aftermath Utilities/Materials Lab/Repair generated texture wrapping")]
        static void RepairGeneratedWrapping(){
            int changed=0;
            foreach(var guid in AssetDatabase.FindAssets("t:MaterialLabRecipe")){
                var recipe=AssetDatabase.LoadAssetAtPath<R>(AssetDatabase.GUIDToAssetPath(guid));
                if(!recipe||!recipe.output||string.IsNullOrEmpty(recipe.folder))continue;
                if(AssetDatabase.GetAssetPath(recipe)!=recipe.folder+"/Definition.asset")continue;
                if(!recipe.folder.StartsWith(Root+"/",StringComparison.Ordinal))continue;
                foreach(var name in new[]{"Albedo","Normal","Surface","Height"}){
                    var path=recipe.folder+"/"+name+".png";
                    if(!(AssetImporter.GetAtPath(path) is TextureImporter importer))continue;
                    if(importer.wrapModeU==TextureWrapMode.Repeat&&importer.wrapModeV==TextureWrapMode.Repeat)continue;
                    importer.wrapMode=TextureWrapMode.Repeat;
                    importer.SaveAndReimport();
                    changed++;
                }
            }
            Debug.Log("Materials Lab: repaired wrapping on "+changed+" generated maps.");
        }
        internal static R Save(R r,R target,string title){
            if(!World)throw new Exception("Aftermath World shader missing.");
            if(target&&(!target.output||!AssetDatabase.IsValidFolder(target.folder)))throw new Exception("Output missing. Use Save As.");
            var b=new MaterialLabBake(r,true);
            WorkshopAssets.Folder(Root);
            foreach(char ch in Path.GetInvalidFileNameChars())title=title.Replace(ch,'_');
            if(string.IsNullOrWhiteSpace(title))title="Material";
            string folder=target?target.folder:AssetDatabase.GenerateUniqueAssetPath(Root+"/"+title.Trim()+" Maps");
            foreach(var source in new[]{r.albedo,r.normalMap,r.heightMap,r.surfaceMap,r.mask,r.islands})
                if(source&&AssetDatabase.GetAssetPath(source).StartsWith(folder+"/",StringComparison.OrdinalIgnoreCase))
                    throw new Exception("Input inside output folder. Use Save As to protect the source.");
            WorkshopAssets.Folder(folder);
            Texture2D Map(string name,Color32[] pixels,bool data=true,bool normal=false)=>
                Write(folder+"/"+name+".png",pixels,b,data,normal,r.Imported);
            var colour=Map("Albedo",b.colour,false);
            var normalMap=r.normal?Map("Normal",b.normal,true,true):null;
            var packed=r.packed?Map("Surface",b.surface):null;
            if(r.saveHeight)Map("Height",b.height);
            var m=target?target.output:new Material(World);
            Apply(m,r,colour,normalMap,packed);
            if(!target){
                AssetDatabase.CreateAsset(m,AssetDatabase.GenerateUniqueAssetPath(Root+"/"+title.Trim()+".mat"));
                target=ScriptableObject.CreateInstance<R>();
                AssetDatabase.CreateAsset(target,folder+"/Definition.asset");
            }
            EditorUtility.CopySerialized(r,target);
            target.name="Definition";target.hideFlags=HideFlags.None;
            target.output=m;target.folder=folder;
            EditorUtility.SetDirty(m);EditorUtility.SetDirty(target);AssetDatabase.SaveAssets();
            return target;
        }
    }
}
