using System;
using UnityEditor;
using UnityEngine;
using static UnityEngine.Mathf;
using Brick=Aftermath.BuildingWorkshop.Editor.WorkshopBrickLab;
using Object=UnityEngine.Object;
using R=Aftermath.BuildingWorkshop.Editor.MaterialLabRecipe;

namespace Aftermath.BuildingWorkshop.Editor
{
    internal sealed class MaterialLabBake
    {
        internal readonly int w,h;
        internal readonly Color32[] colour,normal,surface,height;
        readonly R r;
        readonly Color32[] mask,ids,existing;
        static float Frac(float f)=>f-Floor(f);
        static float Edge(float f)=>Min(Frac(f),1-Frac(f));
        static float Grey(Color32 c)=>(c.r*.299f+c.g*.587f+c.b*.114f)/255;
        static byte Byte(float v)=>(byte)RoundToInt(255*Clamp01(v));
        static Color32[] Read(Texture2D src,int w,int h,bool data){
            if(!src)return null;
            string path=AssetDatabase.GetAssetPath(src);
            Texture2D raw=null;
            var old=RenderTexture.active;
            RenderTexture rt=null;
            Texture2D copy=null;
            try{
                // Read the original PNG before Unity's normal swizzle, compression or NPOT scaling.
                if(path.EndsWith(".png",StringComparison.OrdinalIgnoreCase)){
                    raw=new Texture2D(2,2,TextureFormat.RGBA32,false,data);
                    if(!raw.LoadImage(System.IO.File.ReadAllBytes(path)))throw new Exception("Invalid PNG: "+path);
                    src=raw;
                }else if(AssetImporter.GetAtPath(path) is TextureImporter ti){
                    if(ti.textureType==TextureImporterType.NormalMap)
                        throw new Exception("Use an unpacked RGB normal PNG.");
                    if(data&&ti.sRGBTexture)throw new Exception("Use linear data maps or PNG: "+path);
                    ti.GetSourceTextureWidthAndHeight(out int x,out int y);
                    if(x!=src.width||y!=src.height)throw new Exception("Use an original-size import or PNG: "+path);
                }
                if(src.isReadable&&src.width==w&&src.height==h)return src.GetPixels32();
                rt=RenderTexture.GetTemporary(w,h,0,RenderTextureFormat.ARGB32,data?RenderTextureReadWrite.Linear:RenderTextureReadWrite.sRGB);
                Graphics.Blit(src,rt);
                RenderTexture.active=rt;
                copy=new Texture2D(w,h,TextureFormat.RGBA32,false,data);
                copy.ReadPixels(new Rect(0,0,w,h),0,0);
                return copy.GetPixels32();
            }finally{
                RenderTexture.active=old;
                if(rt)RenderTexture.ReleaseTemporary(rt);
                if(copy)Object.DestroyImmediate(copy);
                if(raw)Object.DestroyImmediate(raw);
            }
        }
        internal static Vector2Int Size(R recipe){
            if(!recipe.Imported)return new Vector2Int(recipe.width,recipe.height);
            if(!recipe.albedo)throw new Exception("Choose a source albedo.");
            if(AssetImporter.GetAtPath(AssetDatabase.GetAssetPath(recipe.albedo)) is TextureImporter ti){
                ti.GetSourceTextureWidthAndHeight(out int x,out int y);
                return new Vector2Int(x,y);
            }
            return new Vector2Int(recipe.albedo.width,recipe.albedo.height);
        }
        internal MaterialLabBake(R recipe,bool full){
            r=recipe;
            var size=Size(r);
            float scale=full?1:Min(1,256f/Max(size.x,size.y));
            w=Max(1,RoundToInt(size.x*scale));h=Max(1,RoundToInt(size.y*scale));
            if(Max(w,h)>8192||(long)w*h>16777216)throw new Exception("Bake limit is 8192 per axis and 16 megapixels.");
            int count=w*h;
            var bricks=r.source==LabSource.Brick?Brick.Generate(r.brick,w,h):null;
            if(r.Imported&&full){
                foreach(var input in new[]{r.heightMap,r.normalMap,r.surfaceMap,r.mask,r.islands}){
                    if(!input)continue;
                    int x=input.width,y=input.height;
                    if(AssetImporter.GetAtPath(AssetDatabase.GetAssetPath(input)) is TextureImporter ti)
                        ti.GetSourceTextureWidthAndHeight(out x,out y);
                    if(x!=w||y!=h)throw new Exception("Atlas map dimensions must match albedo: "+input.name);
                }
            }
            colour=r.Imported?Read(r.albedo,w,h,false):bricks?.albedo??new Color32[count];
            height=bricks?.height??new Color32[count];
            surface=new Color32[count];
            normal=r.normal?new Color32[count]:null;
            mask=r.Imported?Read(r.mask,w,h,true):null;
            ids=r.Imported?Read(r.islands,w,h,true):null;
            existing=r.Imported&&r.normal?Read(r.normalMap,w,h,true):null;
            var heights=r.Imported?Read(r.heightMap,w,h,true):null;
            var props=r.Imported?Read(r.surfaceMap,w,h,true):null;
            for(int y=0,i=0;y<h;y++)for(int x=0;x<w;x++,i++){
                float u=(x+.5f)/w,v=(y+.5f)/h;
                Color c=colour[i];
                float z=0,m=r.metallic,s=r.brick.smoothness,a=1;
                if(bricks!=null){
                    z=height[i].r/255f;a=bricks.ao[i].r/255f;s=bricks.metal[i].a/255f;
                }else if(r.Imported){
                    z=Grey(heights==null?colour[i]:heights[i]);
                    if(props!=null){Color p=props[i];m=p.r;s=p.g;a=p.b;}
                }else Pattern(u,v,out c,out z,ref m);
                float weight=mask==null?1:Grey(mask[i]);
                if(r.Imported&&c.a==0)weight=0;
                float alpha=r.Imported&&r.preserveAlpha?c.a:1;
                Color original=c;
                if(r.hue!=0){
                    Color.RGBToHSV(c,out float hue,out float sat,out float value);
                    c=Color.HSVToRGB(Frac(hue+r.hue),sat,value);
                }
                c=Color.LerpUnclamped(Color.white*c.grayscale,c,r.saturation)*r.tint;
                c=(c-Color.white*.5f)*r.contrast+Color.white*(.5f+r.brightness);
                float baseM=m,baseS=s,baseZ=z;
                foreach(var layer in r.layers)Weather(layer,u,v,ref c,ref z,ref m,ref s);
                c=Color.Lerp(original,c,weight);c.a=alpha;colour[i]=c;
                z=Lerp(baseZ,z,weight);
                byte b=Byte(r.invertHeight?1-z:z);
                height[i]=new Color32(b,b,b,255);
                surface[i]=new Color(Lerp(props==null?0:baseM,m,weight),Lerp(props==null?.3f:baseS,s,weight),Lerp(1,a,r.ao),1);
            }
            if(normal!=null||r.ao>0)Relief();
        }

        void Pattern(float u,float v,out Color c,out float z,ref float metal){
            if(r.horizontal){float temp=u;u=v;v=temp;}
            int seed=r.Seed,f=r.frequency,k=r.style;
            // Zero means an absent world-axis joint even on horizontally oriented metal.
            bool swap=r.horizontal&&r.source==LabSource.Metal&&(r.columns==0||r.rows==0);
            int columns=swap?r.rows:r.columns,rows=swap?r.columns:r.rows;
            float x=u*columns,y=v*rows;
            float noise=Brick.Noise(seed,u,v,f,f),broad=Brick.Noise(seed+1,u,v,6,6);
            float grit=(noise-.5f)*r.grain;
            float edge=Min(columns==0?1:Edge(x),rows==0?1:Edge(y));
            c=r.pigment;z=.5f;
            switch(r.source){
                case LabSource.Wood:
                    float bend=(Brick.Noise(seed,u,v,8,3)-.5f)*r.distortion;
                    float knot=Clamp01(1-new Vector2((Frac(x)-.5f)*3,(Frac(v*3)-.5f)*6).magnitude)*r.knots;
                    float ring=Sin(2*PI*(u*f+bend+2*knot));
                    z=k==1&&Edge(x)<r.gap?.08f:.58f+ring*.09f*r.grain;
                    c*=z<.2f?.35f:1+ring*r.grain*.28f-knot*.5f+(k==1?(Brick.Hash(seed,FloorToInt(x),0)-.5f)*.25f:0);
                    break;
                case LabSource.Metal:
                    if(k==1)z=.48f+.38f*Cos(x*2*PI);
                    if(k==2)z=Edge(x)<.12f?.85f:.35f;
                    if(k==3)c*=.72f+noise*.55f;
                    if(edge<r.gap){z=.15f;c*=.68f;}
                    if(r.columns>0&&r.rows>0&&r.rivets&&new Vector2(Edge(x)-.09f,Edge(y)-.09f).sqrMagnitude<.0014f){z=.94f;c*=1.3f;}
                    break;
                case LabSource.Roofing:
                    x+=.5f*(FloorToInt(y)%2);
                    float tile=Brick.Hash(seed,FloorToInt(x)%Max(1,r.columns),FloorToInt(y));
                    z=.8f-Frac(y)*.42f+(k==1?.14f*Cos(x*2*PI):0)+grit*(k==2?.28f:.1f);
                    c*=1+(tile-.5f)*r.grain+grit*.18f;
                    if(Edge(x)<r.gap||Frac(y)<r.gap){z=.08f;c*=.44f;}
                    break;
                case LabSource.Plastic:
                    z+=k==1?grit*.24f:0;c*=1+grit*.05f;break;
                default:
                    float stone=SmoothStep(0,1,InverseLerp(1-r.density,1,noise));
                    float relief=k==0?.04f:k==2&&r.source==LabSource.Render?.64f:.31f;
                    z+=((stone-.5f)*r.grain+grit*.3f)*relief+(broad-.5f)*.07f;
                    if(noise<r.pits*.45f)z-=.24f;
                    c*=1+(z-.5f)*.6f+grit*.25f;
                    if(r.source==LabSource.Concrete&&k==2&&edge<r.gap){c*=.6f;z=.08f;}
                    break;
            }
            if(r.painted){c=Color.Lerp(c,r.paint*(.8f+.35f*z),.92f);metal=0;}
            c.a=1;
        }
        void Weather(WearLayer l,float u,float v,ref Color c,ref float z,ref float m,ref float smooth){
            if(l.amount<=0)return;
            int f=l.scale,seed=r.Seed+l.variation+97*(int)l.effect;
            float t=Brick.Noise(seed,u,v,f,f);
            float n=Lerp(t,Brick.Noise(seed+5,u,v,f*4,f*4),l.distribution);
            switch(l.effect){
                case Wear.Crack:n=1-Abs(t-.5f)*35;break;
                case Wear.Scratch:n=Brick.Noise(seed,u,v,f,f*22);break;
                case Wear.Scuff:n=Brick.Noise(seed,u,v,f*3,f);break;
                case Wear.Damp:n=Brick.Noise(seed,u,v,f*2,Max(1,f/3));break;
                case Wear.Dust:n+=.12f*(1-z);break;
                case Wear.Moss:n+=.25f*(1-z);break;
                case Wear.Variation:c*=1+(n-.5f)*l.intensity*l.amount;return;
            }
            float b=l.intensity*SmoothStep(0,1,InverseLerp(1-l.amount,1.18f-l.amount,n));
            Color target=l.colour;
            if(l.effect==Wear.Peel){target=r.pigment*(.8f+.35f*z);m=Lerp(m,r.metallic,b);z-=.08f*b;}
            else if(l.effect==Wear.Fade){c=Color.Lerp(c,Color.Lerp(c,Color.white,.55f),b);return;}
            else if(l.effect==Wear.Crack||l.effect==Wear.Scratch)z-=.24f*b;
            else {m*=1-b;if(l.effect==Wear.Rust||l.effect==Wear.Moss)z+=.12f*b;}
            smooth=Lerp(smooth,l.effect==Wear.Damp?.72f:.12f,b);
            c=Color.Lerp(c,target,b);
        }
        int Sample(int i,int dx,int dy){
            int x=i%w+dx,y=i/w+dy;
            if(!r.Imported)return ((y%h+h)%h)*w+(x%w+w)%w;
            if(x<0||x>=w||y<0||y>=h)return i;
            int j=y*w+x;
            if(colour[j].a==0)return i;
            if(ids!=null){
                var a=ids[i];var b=ids[j];
                if(a.r!=b.r||a.g!=b.g||a.b!=b.b)return i;
            }
            return j;
        }
        void Relief(){
            var values=new float[w*h];
            for(int i=0;i<values.Length;i++)values[i]=height[i].r/255f;
            float Neighbours(int i)=>(values[Sample(i,1,0)]+values[Sample(i,-1,0)]+values[Sample(i,0,1)]+values[Sample(i,0,-1)])*.25f;
            if(r.smoothing>0){
                var temp=new float[values.Length];
                for(int pass=0;pass<r.smoothing;pass++){
                    for(int i=0;i<values.Length;i++)temp[i]=.5f*(values[i]+Neighbours(i));
                    var swap=values;values=temp;temp=swap;
                }
            }
            for(int i=0;i<values.Length;i++){
                float weight=colour[i].a==0?0:mask==null?1:Grey(mask[i]);
                surface[i].b=Byte(surface[i].b/255f-r.ao*Max(0,Neighbours(i)-values[i])*weight);
                if(normal==null)continue;
                float Delta(int x,int y)=>values[Sample(i,-x,-y)]-values[Sample(i,x,y)];
                int k=Max(0,r.radius);
                Vector3 n=new Vector3(Delta(1,0)*r.fine+Delta(k,0)*r.depth,Delta(0,1)*r.fine+Delta(0,k)*r.depth,1);
                n.x*=weight;n.y*=weight;
                if(existing!=null){
                    Color p=existing[i];
                    n=new Vector3(2*p.r-1,2*p.g-1,2*p.b-1)+new Vector3(n.x,n.y,0)*r.blend;
                }
                if(r.flipY)n.y=-n.y;
                n.Normalize();
                normal[i]=new Color(.5f+.5f*n.x,.5f+.5f*n.y,.5f+.5f*n.z,1);
            }
        }
    }
}
