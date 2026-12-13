using System;
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Aftermath.Buildings.Editor
{
    internal static class BuildingAssetFactory
    {
        internal const string Root = "Assets/WorldBuilder";
        internal const string Pieces = Root + "/BuildingPieces";
        internal const string Templates = Root + "/BuildingTemplates";
        internal const string Prefabs = Root + "/BuildingPrefabs";
        internal const string Support = Root + "/BuildingSupport";
        internal static void EnsureFolder(string path)
        {
            if (AssetDatabase.IsValidFolder(path)) return;
            string parent = path.Substring(0,path.LastIndexOf('/'));
            EnsureFolder(parent);
            AssetDatabase.CreateFolder(parent,path.Substring(path.LastIndexOf('/')+1));
        }
        internal static List<T> Find<T>() where T : UnityEngine.Object
        {
            var result = new List<T>();
            foreach (string guid in AssetDatabase.FindAssets("t:"+typeof(T).Name, new[]{Root}))
            {
                var a=AssetDatabase.LoadAssetAtPath<T>(AssetDatabase.GUIDToAssetPath(guid));
                if(a!=null) result.Add(a);
            }
            result.Sort((a,b)=>string.CompareOrdinal(a.name,b.name));
            return result;
        }
        internal static void EnsureStarterPieces()
        {
            EnsureFolder(Pieces);
            Add("Grass",BuildingLayer.Ground,"69824A"); Add("Paving",BuildingLayer.Ground,"A39F91");
            Add("Soil",BuildingLayer.Ground,"846347"); Add("Concrete",BuildingLayer.Ground,"85888A"); Add("Wood floor",BuildingLayer.Floor,"BB956C");
            Add("Carpet",BuildingLayer.Floor,"98786F"); Add("Kitchen tiles",BuildingLayer.Floor,"B6BEC0");
            Add("Concrete floor",BuildingLayer.Floor,"8A8B87");
            Add("Brick wall",BuildingLayer.Structure,"59443B",true,false,new Vector2(1,.32f)); Add("Interior wall",BuildingLayer.Structure,"8B7462",true,false,new Vector2(1,.25f));
            Add("Door",BuildingLayer.Structure,"BA8641",false,true,new Vector2(1,.25f));
            Add("Window",BuildingLayer.Structure,"87B6CE",true,false,new Vector2(1,.48f));
            Add("Fence",BuildingLayer.Structure,"806444",true,false,new Vector2(1,.3f));
            Add("Sofa",BuildingLayer.Props,"657E94",true,false,new Vector2(.84f,.60f));
            Add("Bed",BuildingLayer.Props,"8A789A",true,false,new Vector2(.65f,.90f));
            Add("Table",BuildingLayer.Props,"93633E",true,false,new Vector2(.72f,.72f));
            Add("Counter",BuildingLayer.Props,"D3C6AA",true,false,new Vector2(.90f,.62f));
            Add("Toilet",BuildingLayer.Props,"D8D9D4",true,false,new Vector2(.55f,.75f));
            Add("Cupboard",BuildingLayer.Props,"A47748",true,false,new Vector2(.83f,.65f));
            Add("Slate roof",BuildingLayer.Roof,"5E626B"); Add("Tile roof",BuildingLayer.Roof,"985D49");
            AssetDatabase.SaveAssets();
        }
        static void Add(string label, BuildingLayer layer, string hex, bool blocked=false, bool door=false, Vector2 size=default)
        {
            string path=Pieces+"/"+label.Replace(' ','_')+".asset";
            // Do not overwrite user edits, even if the asset at this path is not our type.
            if(AssetDatabase.LoadMainAssetAtPath(path)!=null || File.Exists(path)) return;
            var p=ScriptableObject.CreateInstance<BuildingPiece>();
            p.displayName=label;p.layer=layer;ColorUtility.TryParseHtmlString("#"+hex,out p.placeholderColor);
            p.blocksMovement=blocked;p.isDoor=door;p.visualSize=size==Vector2.zero?Vector2.one:size;
            AssetDatabase.CreateAsset(p,path);
        }
        internal static string SafeName(string value)
        {
            value=(value??"").Trim();
            foreach(char c in Path.GetInvalidFileNameChars()) value=value.Replace(c,'_');
            foreach(char c in "<>:\"/\\|?*") value=value.Replace(c,'_');
            value=value.Trim(' ','.');
            if(value.Length>80) value=value.Substring(0,80).TrimEnd(' ','.');
            // Windows reserved names, including a name with a dotted suffix.
            string stem=value.Split('.')[0].ToUpperInvariant();
            if(stem=="CON"||stem=="PRN"||stem=="AUX"||stem=="NUL"||
                (stem.Length==4&&(stem.StartsWith("COM")||stem.StartsWith("LPT"))&&stem[3]>='1'&&stem[3]<='9')) value="Building_"+value;
            return value;
        }
        static Sprite WhiteSprite()
        {
            EnsureFolder(Support);
            string path=Support+"/PlaceholderWhite.png";
            if(!File.Exists(path))
            {
                var t=new Texture2D(4,4,TextureFormat.RGBA32,false);
                try { var pixels=new Color32[16];for(int i=0;i<pixels.Length;i++)pixels[i]=new Color32(255,255,255,255);
                    t.SetPixels32(pixels);t.Apply();File.WriteAllBytes(path,t.EncodeToPNG()); }
                finally { UnityEngine.Object.DestroyImmediate(t); }
                AssetDatabase.ImportAsset(path,ImportAssetOptions.ForceSynchronousImport);
            }
            var importer=AssetImporter.GetAtPath(path) as TextureImporter;
            if(importer==null) throw new InvalidOperationException("Placeholder texture importer unavailable.");
            if(importer.textureType!=TextureImporterType.Sprite || importer.spriteImportMode!=SpriteImportMode.Single || importer.spritePixelsPerUnit!=4)
            {
                importer.textureType=TextureImporterType.Sprite;importer.spriteImportMode=SpriteImportMode.Single;
                importer.spritePixelsPerUnit=4;importer.filterMode=FilterMode.Point;importer.mipmapEnabled=false;
                importer.textureCompression=TextureImporterCompression.Uncompressed;importer.SaveAndReimport();
            }
            var sprite=AssetDatabase.LoadAssetAtPath<Sprite>(path);
            if(sprite==null)throw new InvalidOperationException("Could not load placeholder sprite.");
            return sprite;
        }
        static Material UnlitMaterial()
        {
            string path=Support+"/PlaceholderUnlit.mat";
            var material=AssetDatabase.LoadAssetAtPath<Material>(path);if(material!=null)return material;
            var shader=Shader.Find("Universal Render Pipeline/2D/Sprite-Unlit-Default")??Shader.Find("Sprites/Default");
            if(shader==null)return null; // SpriteRenderer's default material is the fallback.
            material=new Material(shader);AssetDatabase.CreateAsset(material,path);return material;
        }
        // A regular prefab, not a live preview in the user's scene. No generated per-cell assets.
        internal static GameObject BuildPrefab(string path,string label,List<BuildingPlacement> placements)
        {
            var white=WhiteSprite();var material=UnlitMaterial();EnsureFolder(Prefabs);
            Scene scene=EditorSceneManager.NewPreviewScene();GameObject root=null;
            try
            {
                root=new GameObject(label);SceneManager.MoveGameObjectToScene(root,scene);
                var layers=new Transform[5];
                for(int i=0;i<layers.Length;i++) {var go=new GameObject(((BuildingLayer)i).ToString());
                    SceneManager.MoveGameObjectToScene(go,scene);go.transform.SetParent(root.transform,false);layers[i]=go.transform;}
                foreach(var p in placements)
                {
                    if(p==null||p.piece==null)continue;
                    var piece=p.piece;var go=new GameObject(piece.Label+"_"+p.x+"_"+p.y);
                    SceneManager.MoveGameObjectToScene(go,scene);go.transform.SetParent(layers[(int)piece.layer],false);
                    go.transform.localPosition=new Vector3(p.x+.5f,p.y+.5f,0);
                    go.transform.localRotation=Quaternion.Euler(0,0,-90*(p.rotation&3));
                    var sr=go.AddComponent<SpriteRenderer>();sr.sprite=piece.sprite!=null?piece.sprite:white;
                    sr.color=piece.sprite!=null?Color.white:piece.placeholderColor;
                    if(material!=null)sr.sharedMaterial=material;
                    sr.sortingOrder=10+10*(int)piece.layer;
                    var sz=piece.SafeVisualSize;var bounds=sr.sprite.bounds;
                    go.transform.localScale=new Vector3(sz.x/Mathf.Max(.001f,bounds.size.x),sz.y/Mathf.Max(.001f,bounds.size.y),1);
                    // Align any non-central artwork pivot to cell centre.
                    go.transform.localPosition-=go.transform.localRotation*Vector3.Scale(bounds.center,go.transform.localScale);
                }
                layers[(int)BuildingLayer.Roof].gameObject.SetActive(false);
                var saved=PrefabUtility.SaveAsPrefabAsset(root,path,out bool success);
                if(!success||saved==null)throw new IOException("Prefab save failed: "+path);
                return saved;
            }
            finally { if(root!=null)UnityEngine.Object.DestroyImmediate(root);EditorSceneManager.ClosePreviewScene(scene); }
        }
    }
}
