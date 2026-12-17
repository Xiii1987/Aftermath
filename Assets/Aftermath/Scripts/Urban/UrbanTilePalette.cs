using UnityEngine;
using UnityEngine.Tilemaps;
using System.Collections.Generic;
namespace Aftermath.Prototype
{
    // Editor creates persistent palette assets; old demo can use generated runtime fallback.
    public sealed class UrbanTilePalette : ScriptableObject
    {
        public TileBase solid,horizontal,vertical,cross;
        public Sprite marker;
        public Material material;
        public bool Complete=>solid!=null&&horizontal!=null&&vertical!=null&&cross!=null&&marker!=null&&material!=null;
        public static Color32[] Pixels(int shape){var pixels=new Color32[64];for(int y=0;y<8;y++)for(int x=0;x<8;x++){bool h=y==3||y==4,v=x==3||x==4;bool paint=shape==0||shape==1&&h||shape==2&&v||shape==3&&(h||v);pixels[y*8+x]=new Color32(255,255,255,paint?(byte)255:(byte)0);}return pixels;}
        public static Shader FindShader(){var shader=UnityEngine.Rendering.GraphicsSettings.currentRenderPipeline!=null?
            Shader.Find("Aftermath/Stylise/Sprite")??Shader.Find("Universal Render Pipeline/2D/Sprite-Unlit-Default"):null;return shader!=null?shader:Shader.Find("Sprites/Default");}
        public static UrbanTilePalette Runtime(List<Object> owned){var p=CreateInstance<UrbanTilePalette>();owned.Add(p);var tiles=new TileBase[4];for(int i=0;i<4;i++){var tex=new Texture2D(8,8,TextureFormat.RGBA32,false){filterMode=FilterMode.Point,wrapMode=TextureWrapMode.Clamp};tex.SetPixels32(Pixels(i));tex.Apply(false,false);owned.Add(tex);var sprite=Sprite.Create(tex,new Rect(0,0,8,8),new Vector2(.5f,.5f),8,0,SpriteMeshType.FullRect);owned.Add(sprite);if(i==0)p.marker=sprite;var tile=CreateInstance<UnityEngine.Tilemaps.Tile>();tile.sprite=sprite;tile.flags=TileFlags.None;tiles[i]=tile;owned.Add(tile);}p.solid=tiles[0];p.horizontal=tiles[1];p.vertical=tiles[2];p.cross=tiles[3];var shader=FindShader();if(shader==null)throw new System.InvalidOperationException("No compatible sprite shader found.");p.material=new Material(shader){name="Aftermath unlit placeholder material"};owned.Add(p.material);return p;}
    }
}
