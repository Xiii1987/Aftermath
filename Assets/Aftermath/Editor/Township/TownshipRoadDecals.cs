// Township-specific version of the urban road decals. Consumes continuous, uncut township routes.
using System;
using System.Collections.Generic;
using UnityEngine;
using Object=UnityEngine.Object;
namespace Aftermath.Prototype
{
    public static class TownshipRoadDecals
    {
        public struct Placement {public Texture2D texture;public Vector2 center,size,direction;public float opacity;public int category;}
        static uint Hash(int seed,int x,int y,int salt){unchecked{uint h=(uint)seed;h=(h^(uint)x)*16777619;h=(h^(uint)y)*16777619;h=(h^(uint)salt)*16777619;h^=h>>16;h*=0x7feb352d;h^=h>>15;h*=0x846ca68b;return h^(h>>16);}}
        static float R(int seed,int x,int y,int salt)=>(Hash(seed,x,y,salt)&0xffffff)/16777216f;
        static Vector2 Normal(TownshipRoadGeometry geo,Vector2 p){float h=.05f;return new Vector2(geo.Distance(p+Vector2.right*h)-geo.Distance(p-Vector2.right*h),geo.Distance(p+Vector2.up*h)-geo.Distance(p-Vector2.up*h)).normalized;}
        static bool Valid(TownshipChunk c,TownshipRoadGeometry geo,Vector2 p,int cat,float kerb,float face){if(p.x<0||p.y<0||p.x>=TownshipChunk.Size||p.y>=TownshipChunk.Size)return false;int i=Mathf.FloorToInt(p.y)*TownshipChunk.Size+Mathf.FloorToInt(p.x);if(c.reserved[i])return false;float d=geo.Distance(p);if(cat<=2||cat==6||cat==7)return d<-(face+.015f);return d>kerb+.015f&&geo.PavementDistance(p)<-.015f;}
        static bool Fits(TownshipChunk c,TownshipRoadGeometry geo,Placement p,float kerb,float face){var f=p.direction*p.size.y*.5f;var n=new Vector2(p.direction.y,-p.direction.x)*p.size.x*.5f;for(int a=-1;a<=1;a++)for(int b=-1;b<=1;b++)if(!Valid(c,geo,p.center+f*a+n*b,p.category,kerb,face))return false;return true;}
        public static List<Placement> Plan(TownshipChunk c,TownshipRoadGeometry geo,UrbanSurfaceLibrary lib){var result=new List<Placement>();if(lib==null||!lib.enableRoadDecals)return result;var cats=new[]{lib.asphaltCracks,lib.asphaltWorn,lib.oilStains,lib.pavementCracks,lib.pavementDirt,lib.mossPatches,lib.drainCovers,lib.manholeCovers};float kerb=Mathf.Clamp(lib.kerbWidth,.05f,.4f),face=Mathf.Clamp(lib.kerbFaceWidth,0,.3f);
            for(int k=0;k<cats.Length;k++){var cfg=cats[k];if(cfg==null||cfg.textures==null||cfg.density<=0)continue;var textures=new List<Texture2D>();foreach(var t in cfg.textures)if(t!=null&&!textures.Contains(t))textures.Add(t);if(textures.Count==0)continue;
                for(int y=0;y<TownshipChunk.Size;y++)for(int x=0;x<TownshipChunk.Size;x++){int wx=unchecked(x+c.coordinate.x*TownshipChunk.Size),wy=unchecked(y+c.coordinate.y*TownshipChunk.Size),salt=7000+k*71;int i=y*TownshipChunk.Size+x;if(c.navigation[i]!=Tile.Road&&c.surface[i]!=UrbanSurface.Pavement&&c.surface[i]!=UrbanSurface.FrontagePaving)continue;if(R(c.seed,wx,wy,salt)>=cfg.density)continue;var p=new Vector2(x+R(c.seed,wx,wy,salt+1),y+R(c.seed,wx,wy,salt+2));float d=geo.Distance(p);var tex=textures[(int)(Hash(c.seed,wx,wy,salt+3)%(uint)textures.Count)];float scale=Mathf.Lerp(Mathf.Min(cfg.minScale,cfg.maxScale),Mathf.Max(cfg.minScale,cfg.maxScale),R(c.seed,wx,wy,salt+4));float w=Mathf.Max(.05f,cfg.width*scale);var size=new Vector2(w,w*tex.height/(float)tex.width);float a=R(c.seed,wx,wy,salt+5)*Mathf.PI*2;Vector2 direction=new Vector2(Mathf.Cos(a),Mathf.Sin(a));
                    if(k==6){if(Mathf.Abs(d)>.85f)continue;var n=Normal(geo,p);if(n.sqrMagnitude<.9f)continue;direction=new Vector2(-n.y,n.x);p-=n*(d+face+size.x*.5f+.045f);}
                    if(k==5){if(d<kerb-.15f||d>geo.pavementWidth+.2f)continue;var n=Normal(geo,p);if(n.sqrMagnitude<.9f)continue;// Keep the rotated footprint clear of the kerb. Fits checks curved edges.
                        float extent=.5f*(Mathf.Abs(Vector2.Dot(direction,n))*size.y+
                            Mathf.Abs(Vector2.Dot(new Vector2(direction.y,-direction.x),n))*size.x);
                        float target=kerb+extent+.06f;if(target>geo.pavementWidth-.05f)continue;p+=n*(target-d);}
                    var place=new Placement{texture=tex,center=p,size=size,direction=direction,opacity=Mathf.Clamp01(cfg.opacity),category=k};if(!Fits(c,geo,place,kerb,face))continue;
                    if(k>=6){bool close=false;foreach(var prior in result)if(prior.category>=6&&(prior.center-p).sqrMagnitude<9){close=true;break;}if(close)continue;}result.Add(place);
                }}return result;}
        internal static int Build(TownshipChunk c,TownshipRoadGeometry geo,UrbanSurfaceLibrary lib,Transform parent,Material mat,List<Object> owned){var placements=Plan(c,geo,lib);var batches=new Dictionary<Texture2D,TownshipRoadVisuals.Geometry>();foreach(var p in placements){if(!batches.TryGetValue(p.texture,out var g)){g=new TownshipRoadVisuals.Geometry();batches.Add(p.texture,g);}g.Rect(p.center,p.direction,p.size.x,p.size.y,new Color(1,1,1,p.opacity));}foreach(var pair in batches)TownshipRoadVisuals.RenderDecal("Road decal / "+pair.Key.name,pair.Value,parent,mat,pair.Key,owned);return placements.Count;}
    }
}
