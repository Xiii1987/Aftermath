using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Tilemaps;
using Object=UnityEngine.Object;
namespace Aftermath.Prototype
{
    // All terrain textures are rendered at one tile, independent of the importer's pixels-per-unit.
    public sealed class UrbanSurfaceTiles
    {
        readonly Dictionary<Texture2D,TileBase> cache=new Dictionary<Texture2D,TileBase>();
        readonly Dictionary<UrbanSurfaceDefinition,List<Texture2D>> variants=new Dictionary<UrbanSurfaceDefinition,List<Texture2D>>();
        readonly List<Object> owned;readonly TileBase fallback;
        public UrbanSurfaceTiles(TileBase fallback,List<Object> owned){this.fallback=fallback;this.owned=owned;}
        List<Texture2D> Choices(UrbanSurfaceDefinition def){if(variants.TryGetValue(def,out var v))return v;v=new List<Texture2D>();if(def.texture!=null)v.Add(def.texture);if(def.tileVariants!=null)foreach(var t in def.tileVariants)if(t!=null&&!v.Contains(t))v.Add(t);v.RemoveAll(t=>{if(t.width==t.height)return false;Debug.LogWarning("Aftermath: ground texture must be square: "+t.name);return true;});variants.Add(def,v);return v;}
        public bool HasArtwork(UrbanSurfaceDefinition def)=>def!=null&&Choices(def).Count>0;
        public TileBase TileAt(UrbanSurfaceDefinition def,int seed,int x,int y){if(!HasArtwork(def))return fallback;var v=Choices(def);uint h;unchecked{h=(uint)seed;h=(h^(uint)x)*16777619u;h=(h^(uint)y)*16777619u;h^=h>>16;h*=0x7feb352du;h^=h>>15;}var tex=v[(int)(h%(uint)v.Count)];if(cache.TryGetValue(tex,out var tile))return tile;var sprite=Sprite.Create(tex,new Rect(0,0,tex.width,tex.height),new Vector2(.5f,.5f),tex.width,0,SpriteMeshType.FullRect);sprite.name=tex.name+" Terrain Sprite";owned.Add(sprite);var result=ScriptableObject.CreateInstance<UnityEngine.Tilemaps.Tile>();result.name=tex.name+" Terrain Tile";result.sprite=sprite;result.flags=TileFlags.None;result.colliderType=UnityEngine.Tilemaps.Tile.ColliderType.None;owned.Add(result);cache.Add(tex,result);return result;}
    }
}
