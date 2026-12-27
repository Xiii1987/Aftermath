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
        [NonSerialized] public WorkshopWall previewSource;
        [NonSerialized] public int paletteRoll;
        public Color LetterColour(int legacyIndex){
            int count=settings.palettes?.Count??0;
            if(count==0)return legacyIndex==0?settings.ink:settings.inkOptions[legacyIndex-1];
            int choice=paletteRoll%(count+1);
            return choice==0?settings.ink:settings.palettes[choice-1].ink;
        }
        static readonly string[] Prefixes={"Dave's","Whitehouse","Harris","Bennett's","Wilson","Clarke's","Midland","Taylor's","Oakley","Smith's","Brookfield","Evans","Turner's","Morris","Patel's","Edwards","Cooper's","Jones","Baker's","Davies","Robinson","Hughes","Shaw","Weston","Harrison","Dunn's","Walters","Hill","Fletcher's","Powell","Wood","Green's"};
        public static string Choose(ShopFront s,System.Random rng,HashSet<string> used){
            // Pick between the two available pools, keeping authored complete names unique.
            var fixedChoices=new List<string>();
            var unique=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            void AddFixed(string name){
                if(string.IsNullOrWhiteSpace(name))return;
                var value=name.Trim();
                if(!used.Contains(value)&&unique.Add(value))fixedChoices.Add(value);
            }
            AddFixed(s.fixedName); // Old prefabs remain readable.
            if(s.fixedNames!=null)foreach(var name in s.fixedNames)AddFixed(name);
            var endings=new List<string>();
            if(s.endings!=null)foreach(var ending in s.endings)
                if(!string.IsNullOrWhiteSpace(ending))endings.Add(ending.Trim());
            string ChooseFixed(){
                if(fixedChoices.Count==0)return null;
                var value=fixedChoices[rng.Next(fixedChoices.Count)];
                used.Add(value);return value;
            }
            if(fixedChoices.Count>0&&(endings.Count==0||rng.Next(2)==0))return ChooseFixed();
            if(endings.Count==0)return null;
            int first=rng.Next(Prefixes.Length),last=rng.Next(endings.Count);
            for(int j=0;j<endings.Count;j++){
                var ending=endings[(last+j)%endings.Count];
                for(int i=0;i<Prefixes.Length;i++){
                    var prefix=Prefixes[(first+i)%Prefixes.Length];
                    if(ending.StartsWith("&")&&prefix.EndsWith("'s"))prefix=prefix.Substring(0,prefix.Length-2);
                    var value=prefix+" "+ending;
                    if(used.Add(value))return value;
                }
            }
            return ChooseFixed(); // Exhausted pools leave the sign blank, rather than duplicating a name.
        }
        public static string FormatName(string template,string value){
            if(string.IsNullOrWhiteSpace(template))return "";
            if(template.Contains("{BusinessName}")&&string.IsNullOrWhiteSpace(value))return "";
            return template.Replace("{BusinessName}",(value??"").Replace("<","‹").Replace(">","›"));
        }
        void RichSign(string value,bool mirrored,System.Random rng,List<UnityEngine.Object> owned){
            var s=settings;
            GameObject Layer(string title,float z){
                var layer=new GameObject(title);
                layer.transform.SetParent(transform,false);
                layer.transform.localPosition=new Vector3(0,0,z);
                layer.transform.localScale=new Vector3(mirrored?-1:1,1,1);
                return layer;
            }
            if(s.signMode!=ShopSignMode.RichText&&s.artwork){
                var image=Layer("Sign artwork",-.003f);
                var tex=s.artwork;
                var sprite=Sprite.Create(tex,new Rect(0,0,tex.width,tex.height),Vector2.one*.5f,1,0,SpriteMeshType.FullRect);
                owned.Add(sprite);
                var renderer=image.AddComponent<SpriteRenderer>();renderer.sprite=sprite;
                float sx=size.x/tex.width,sy=size.y/tex.height;
                if(s.keepAspect)sx=sy=Mathf.Min(sx,sy);
                image.transform.localScale=new Vector3((mirrored?-1:1)*sx*s.imageScale.x,sy*s.imageScale.y,1);
                image.transform.localPosition+=(Vector3)s.imageOffset;
            }
            if(s.signMode==ShopSignMode.Image)return;
            string content=FormatName(s.template,value);
            if(string.IsNullOrEmpty(content))return;
            var font=s.typeface?s.typeface:TMPro.TMP_Settings.defaultFontAsset;
            if(!font){Debug.LogWarning("Assign a TMP font to the shopfront or import TMP Essential Resources.",this);return;}
            var label=Layer("Shop name",-.008f-s.textDepth);
            var tmp=label.AddComponent<TMPro.TextMeshPro>();
            tmp.font=font;tmp.richText=true;tmp.alignment=s.alignment;
            int colour=rng.Next((s.inkOptions?.Count??0)+1);
            tmp.color=LetterColour(colour);
            tmp.characterSpacing=s.spacing;tmp.wordSpacing=s.wordGap;tmp.lineSpacing=s.lineGap;
            tmp.enableWordWrapping=s.wrap;
            tmp.fontSize=s.fontSize;tmp.enableAutoSizing=s.autoFit;
            tmp.fontSizeMin=.1f;tmp.fontSizeMax=s.fontSize;
            tmp.rectTransform.sizeDelta=Vector2.Scale(size,s.textBounds)*10;
            tmp.rectTransform.localScale=new Vector3(mirrored?-.1f:.1f,.1f,.1f);
            tmp.rectTransform.localRotation=Quaternion.Euler(0,0,s.textAngle);
            tmp.rectTransform.localPosition=new Vector3(s.letteringOffset.x,s.letteringOffset.y,-.008f-s.textDepth);
            if(s.outline>0||s.shadow){
                var instance=new Material(font.material);owned.Add(instance);
                instance.SetFloat("_OutlineWidth",s.outline);instance.SetColor("_OutlineColor",s.outlineColour);
                if(s.shadow&&instance.HasProperty("_UnderlayColor")){
                    instance.EnableKeyword("UNDERLAY_ON");
                    instance.SetColor("_UnderlayColor",s.shadowColour);
                    instance.SetFloat("_UnderlayOffsetX",s.shadowOffset.x);
                    instance.SetFloat("_UnderlayOffsetY",s.shadowOffset.y);
                }
                tmp.fontSharedMaterial=instance;
            }
            tmp.text=content;tmp.ForceMeshUpdate();
        }
        public void Letter(string value,bool mirrored,System.Random rng,Dictionary<Font,Material> materials,List<UnityEngine.Object> owned){
            if(settings.signMode!=ShopSignMode.Legacy){RichSign(value,mirrored,rng,owned);return;}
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
            text.richText=false;text.color=LetterColour(colour);text.text=value;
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
            // Center only in the lettering plane; keep depth independent of font bounds.
            label.transform.localPosition=new Vector3(-b.center.x*label.transform.localScale.x,-b.center.y*k,-.008f-Mathf.Max(0,b.max.z*k));
        }
    }
}
