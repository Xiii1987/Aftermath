using System;
using System.Collections.Generic;
using UnityEngine;

namespace Aftermath.BuildingWorkshop
{
    // The transform is baked at the fitted fascia, with local -Z facing the street.
    [ExecuteAlways]
    public sealed class ShopSign : MonoBehaviour
    {
        public Vector2 size;
        [SerializeField] TextMesh lettering;
        void OnEnable(){Font.textureRebuilt+=RefreshAtlas;if(lettering)RefreshAtlas(lettering.font);}
        void OnDisable(){Font.textureRebuilt-=RefreshAtlas;}
        // Dynamic fonts may replace their texture when glyphs are added or a scene is reopened.
        void RefreshAtlas(Font font){
            if(!lettering||!font||lettering.font!=font||!font.material)return;
            var r=lettering.GetComponent<MeshRenderer>();
            if(!r||!font.material.mainTexture)return;
            var properties=new MaterialPropertyBlock();
            r.GetPropertyBlock(properties);
            properties.SetTexture("_MainTex",font.material.mainTexture);
            r.SetPropertyBlock(properties);
        }
        public ShopFront settings;
        static readonly string[] Prefixes={"Dave's","Whitehouse","Harris","Bennett's","Wilson","Clarke's","Midland","Taylor's","Oakley","Smith's","Brookfield","Evans","Turner's","Morris","Patel's","Edwards","Cooper's","Jones","Baker's","Davies","Robinson","Hughes","Shaw","Weston","Harrison","Dunn's","Walters","Hill","Fletcher's","Powell","Wood","Green's"};
        public static string Choose(ShopFront s,System.Random rng,HashSet<string> used){
            if(!string.IsNullOrWhiteSpace(s.fixedName)){var value=s.fixedName.Trim();used.Add(value);return value;}
            if(s.endings==null||s.endings.Count==0)return null;
            int first=rng.Next(Prefixes.Length),last=rng.Next(s.endings.Count);
            string fallback=null;
            for(int j=0;j<s.endings.Count;j++){
                var ending=s.endings[(last+j)%s.endings.Count];
                if(string.IsNullOrWhiteSpace(ending))continue;
                for(int i=0;i<Prefixes.Length;i++){
                    var prefix=Prefixes[(first+i)%Prefixes.Length];
                    if(ending.TrimStart().StartsWith("&")&&prefix.EndsWith("'s"))prefix=prefix.Substring(0,prefix.Length-2);
                    var value=prefix+" "+ending.Trim();
                    if(fallback==null)fallback=value;
                    if(used.Add(value))return value;
                }
            }
            return fallback;
        }
        public void Letter(string value,bool mirrored,System.Random rng,Dictionary<Font,Material> materials,List<UnityEngine.Object> owned){
            if(string.IsNullOrWhiteSpace(value))return;
            Font font=null;
            var fonts=settings.fonts;
            if(fonts!=null&&fonts.Count>0){
                int start=rng.Next(fonts.Count);
                for(int i=0;i<fonts.Count&&!font;i++)font=fonts[(start+i)%fonts.Count];
            }
            if(!font)font=Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            if(!font)return;
            var label=new GameObject(value);
            label.transform.SetParent(transform,false);
            var text=label.AddComponent<TextMesh>();lettering=text;
            text.font=font;text.fontSize=96;text.characterSize=1;
            text.anchor=TextAnchor.MiddleCenter;text.alignment=TextAlignment.Center;
            int colour=rng.Next((settings.inkOptions?.Count??0)+1);
            text.richText=false;text.color=colour==0?settings.ink:settings.inkOptions[colour-1];text.text=value;
            var renderer=label.GetComponent<MeshRenderer>();
            if(!materials.TryGetValue(font,out var mat)){
                var shader=Shader.Find("Aftermath/Stylise/Shop lettering");
                if(shader&&shader.isSupported){
                    mat=new Material(shader){name="Shop lettering "+font.name};
                    owned.Add(mat);
                }else mat=font.material;
                materials.Add(font,mat);
            }
            renderer.sharedMaterial=mat;RefreshAtlas(font);
            renderer.shadowCastingMode=UnityEngine.Rendering.ShadowCastingMode.Off;
            var b=renderer.localBounds;
            if(b.size.x<.0001f||b.size.y<.0001f){
                // Some editor renderers defer their bounds update until repaint.
                var style=new GUIStyle{font=font,fontSize=text.fontSize};
                var estimate=style.CalcSize(new GUIContent(value));
                b=new Bounds(Vector3.zero,new Vector3(estimate.x,estimate.y,0)*.1f);
            }
            float k=Mathf.Min(size.x/Mathf.Max(.001f,b.size.x),size.y/Mathf.Max(.001f,b.size.y));
            label.transform.localScale=new Vector3(mirrored?-k:k,k,k);
            label.transform.localPosition=-Vector3.Scale(b.center,label.transform.localScale);
        }
    }
}
