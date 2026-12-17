using System;
using System.IO;
using UnityEditor;
using UnityEngine;
using Object=UnityEngine.Object;

namespace Aftermath.BuildingWorkshop.Editor
{
    // Editor-only experiment. A 1 x 2.5 m repeat matches existing wall UVs.
    internal sealed class WorkshopBrickLab : EditorWindow
    {
        [Serializable] internal sealed class Recipe
        {
            public int seed=11388,columns=4,rows=32;
            public bool englishBond;
            public Color brick=new Color(.56f,.30f,.23f),mortar=new Color(.36f,.34f,.31f);
            public float variation=.18f,weather=.45f,joint=.009f,normalStrength=2f,smoothness=.22f;
        }
        [SerializeField] Recipe recipe=new Recipe();
        [SerializeField] string materialName="Procedural brick";
        [SerializeField] Vector2 scroll;
        Texture2D preview;
        Action<Material> onCreated;
        const string Folder=WorkshopAssets.Root+"/Materials";
        internal static void Open(Action<Material> callback){
            var w=GetWindow<WorkshopBrickLab>("Brick Lab");w.onCreated=callback;w.minSize=new Vector2(370,420);w.Show();
        }
        void OnDisable(){if(preview!=null)DestroyImmediate(preview);preview=null;}
        void OnGUI(){
            scroll=EditorGUILayout.BeginScrollView(scroll);
            EditorGUILayout.LabelField("PROCEDURAL BRICK EXPERIMENT",EditorStyles.boldLabel);
            EditorGUILayout.HelpBox("Seeded 1 x 2.5 m tile. Generate once in the editor; baked URP materials use regular texture assets.",MessageType.Info);
            materialName=EditorGUILayout.TextField("Material name",materialName);
            recipe.seed=EditorGUILayout.IntField("Seed",recipe.seed);
            if(GUILayout.Button("New seed"))recipe.seed=unchecked(recipe.seed+104729);
            recipe.columns=EditorGUILayout.IntSlider("Bricks per metre",recipe.columns,2,8);
            recipe.rows=2*EditorGUILayout.IntSlider("Courses per 2.5 m / 2",recipe.rows/2,8,24);
            recipe.englishBond=EditorGUILayout.Toggle("English bond",recipe.englishBond);
            recipe.brick=EditorGUILayout.ColorField("Brick colour",recipe.brick);
            recipe.mortar=EditorGUILayout.ColorField("Mortar colour",recipe.mortar);
            recipe.variation=EditorGUILayout.Slider("Brick variation",recipe.variation,0,.5f);
            recipe.weather=EditorGUILayout.Slider("Weathering",recipe.weather,0,1);
            recipe.joint=EditorGUILayout.Slider("Mortar joint (m)",recipe.joint,.003f,.02f);
            recipe.normalStrength=EditorGUILayout.Slider("Normal strength",recipe.normalStrength,0,5);
            recipe.smoothness=EditorGUILayout.Slider("Smoothness",recipe.smoothness,0,.65f);
            if(GUILayout.Button("Generate preview")){
                if(preview!=null)DestroyImmediate(preview);
                var maps=Generate(recipe,128,320);preview=Texture(maps.albedo,128,320,false);preview.hideFlags=HideFlags.HideAndDontSave;
            }
            if(preview!=null){var rect=GUILayoutUtility.GetRect(128,260,GUILayout.ExpandWidth(true));EditorGUI.DrawPreviewTexture(rect,preview,null,ScaleMode.ScaleToFit);}
            if(GUILayout.Button("Create Lit material + maps")){try{var m=Save(recipe,materialName);onCreated?.Invoke(m);Selection.activeObject=m;EditorGUIUtility.PingObject(m);}catch(Exception e){Debug.LogException(e);EditorUtility.DisplayDialog("Brick Lab",e.Message,"OK");}}
            EditorGUILayout.EndScrollView();
        }
        internal sealed class Maps
        {
            public Color32[] albedo,normal,ao,metal,height;
        }
        static int Mod(int n,int m)=>((n%m)+m)%m;
        internal static float Hash(int seed,int x,int y){
            unchecked{uint h=(uint)seed^(uint)x*374761393u^(uint)y*668265263u;h=(h^(h>>13))*1274126177u;return (h^(h>>16)&0xffffffffu)%16777216u/16777215f;}
        }
        internal static float Noise(int seed,float u,float v,int nx,int ny){
            float x=u*nx,y=v*ny;int ix=Mathf.FloorToInt(x),iy=Mathf.FloorToInt(y);
            float a=x-ix,b=y-iy;a=a*a*(3-2*a);b=b*b*(3-2*b);
            float H(int dx,int dy)=>Hash(seed,Mod(ix+dx,nx),Mod(iy+dy,ny));
            return Mathf.Lerp(Mathf.Lerp(H(0,0),H(1,0),a),Mathf.Lerp(H(0,1),H(1,1),a),b);
        }
        internal static Maps Generate(Recipe r,int w,int h){
            var maps=new Maps{albedo=new Color32[w*h],normal=new Color32[w*h],ao=new Color32[w*h],metal=new Color32[w*h],height=new Color32[w*h]};
            var relief=new float[w*h];int rows=Mathf.Max(2,r.rows/2*2),cols=Mathf.Max(2,r.columns);
            for(int y=0;y<h;y++)for(int x=0;x<w;x++){
                int i=y*w+x;float u=(x+.5f)/w,v=(y+.5f)/h;
                float cy=v*rows;int row=Mathf.FloorToInt(cy);float fy=cy-row;
                int n=r.englishBond&&row%2==0?cols*2:cols;
                float cx=u*n+(row%2==1?.5f:0);int col=Mathf.FloorToInt(cx);float fx=cx-col;
                float edge=Mathf.Min(Mathf.Min(fx,1-fx)/n,Mathf.Min(fy,1-fy)*2.5f/rows);
                float grit=Noise(r.seed+9,u,v,160,400),broad=Noise(r.seed+17,u,v,15,38),chips=Noise(r.seed+23,u,v,65,163);
                float j=r.joint*.5f+Mathf.Max(0,chips-.72f)*.012f*r.weather;
                float mask=Mathf.SmoothStep(0,1,Mathf.InverseLerp(j,j+.004f,edge));
                float rand=Hash(r.seed,Mod(col,n),Mod(row,rows));
                float tone=1+(rand*2-1)*r.variation+(grit-.5f)*(.11f+r.weather*.25f)+(broad-.5f)*r.weather*.32f;
                var bc=r.brick*tone;bc.a=1;
                var mc=r.mortar*(.85f+grit*.27f);mc.a=1;
                var color=Color.Lerp(mc,bc,mask);color.a=1;maps.albedo[i]=color;
                float z=mask*(.75f+(grit-.5f)*.12f*r.weather)+(1-mask)*.10f;
                relief[i]=z;maps.height[i]=new Color(z,z,z,1);
                float ao=Mathf.Lerp(.64f,1,mask);maps.ao[i]=new Color(ao,ao,ao,1);
                // URP metallic is red, smoothness is alpha. Painted brick is dielectric.
                maps.metal[i]=new Color(0,0,0,Mathf.Lerp(r.smoothness*.5f,r.smoothness,mask));
            }
            for(int y=0;y<h;y++)for(int x=0;x<w;x++){
                float dx=relief[y*w+(x+1)%w]-relief[y*w+Mod(x-1,w)];
                float dy=relief[((y+1)%h)*w+x]-relief[Mod(y-1,h)*w+x];
                var n=new Vector3(-dx*r.normalStrength,-dy*r.normalStrength,1).normalized;
                maps.normal[y*w+x]=new Color(n.x*.5f+.5f,n.y*.5f+.5f,n.z*.5f+.5f,1);
            }
            return maps;
        }
        static Texture2D Texture(Color32[] pixels,int w,int h,bool linear){
            var t=new Texture2D(w,h,TextureFormat.RGBA32,false,linear);t.SetPixels32(pixels);t.Apply();return t;
        }
        static Texture2D WriteMap(string path,Color32[] pixels,int w,int h,bool srgb,bool normal=false){
            var t=Texture(pixels,w,h,!srgb);
            try{File.WriteAllBytes(path,t.EncodeToPNG());}finally{Object.DestroyImmediate(t);}
            AssetDatabase.ImportAsset(path,ImportAssetOptions.ForceSynchronousImport);
            var importer=AssetImporter.GetAtPath(path) as TextureImporter;
            if(importer==null)throw new InvalidOperationException("Could not import "+path);
            importer.textureType=normal?TextureImporterType.NormalMap:TextureImporterType.Default;
            importer.sRGBTexture=srgb;importer.convertToNormalmap=false;
            importer.alphaSource=TextureImporterAlphaSource.FromInput;importer.alphaIsTransparency=false;
            importer.npotScale=TextureImporterNPOTScale.None;importer.maxTextureSize=2048;
            importer.wrapMode=TextureWrapMode.Repeat;importer.filterMode=FilterMode.Trilinear;importer.mipmapEnabled=true;
            importer.anisoLevel=8;importer.textureCompression=TextureImporterCompression.Uncompressed;
            importer.SaveAndReimport();
            return AssetDatabase.LoadAssetAtPath<Texture2D>(path);
        }
        static Material Save(Recipe recipe,string name){
            var shader=Shader.Find("Universal Render Pipeline/Lit");
            if(shader==null)throw new InvalidOperationException("URP Lit shader unavailable.");
            name=string.IsNullOrWhiteSpace(name)?"Procedural brick":name.Trim();
            foreach(char c in Path.GetInvalidFileNameChars())name=name.Replace(c,'_');
            WorkshopAssets.Folder(Folder);string path=AssetDatabase.GenerateUniqueAssetPath(Folder+"/"+name+".mat");
            string stem=Path.GetFileNameWithoutExtension(path);
            string mapsFolder=AssetDatabase.GenerateUniqueAssetPath(Folder+"/"+stem+" Maps");
            WorkshopAssets.Folder(mapsFolder);
            const int w=256,h=640;var maps=Generate(recipe,w,h);
            var albedo=WriteMap(mapsFolder+"/Albedo.png",maps.albedo,w,h,true);
            var normal=WriteMap(mapsFolder+"/Normal.png",maps.normal,w,h,false,true);
            var ao=WriteMap(mapsFolder+"/AO.png",maps.ao,w,h,false);
            var metal=WriteMap(mapsFolder+"/MetallicSmoothness.png",maps.metal,w,h,false);
            WriteMap(mapsFolder+"/Height.png",maps.height,w,h,false);
            var m=new Material(shader);
            m.SetTexture("_BaseMap",albedo);m.SetColor("_BaseColor",Color.white);
            m.SetTexture("_BumpMap",normal);m.SetFloat("_BumpScale",1);m.EnableKeyword("_NORMALMAP");
            m.SetTexture("_OcclusionMap",ao);m.SetFloat("_OcclusionStrength",1);m.EnableKeyword("_OCCLUSIONMAP");
            m.SetTexture("_MetallicGlossMap",metal);m.SetFloat("_Metallic",0);m.SetFloat("_Smoothness",1);m.EnableKeyword("_METALLICSPECGLOSSMAP");
            if(m.HasProperty("_SmoothnessTextureChannel"))m.SetFloat("_SmoothnessTextureChannel",0);
            AssetDatabase.CreateAsset(m,path);
            // Persist the recipe beside the textures for deterministic recreation.
            File.WriteAllText(mapsFolder+"/Recipe.json",JsonUtility.ToJson(recipe,true));
            AssetDatabase.ImportAsset(mapsFolder+"/Recipe.json");AssetDatabase.SaveAssets();return m;
        }
        internal static void CheckGenerator(){
            var recipe=new Recipe();var a=Generate(recipe,32,80);var b=Generate(recipe,32,80);
            for(int i=0;i<a.albedo.Length;i++)if(!a.albedo[i].Equals(b.albedo[i])||!a.normal[i].Equals(b.normal[i]))throw new InvalidOperationException("Brick recipe is not deterministic.");
            recipe.seed++;var c=Generate(recipe,32,80);bool changed=false;
            for(int i=0;i<a.albedo.Length;i++)if(!a.albedo[i].Equals(c.albedo[i])){changed=true;break;}
            if(!changed)throw new InvalidOperationException("Brick seed had no effect.");
        }
    }
}
