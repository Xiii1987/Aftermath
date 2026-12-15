using System;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace Aftermath.Prototype
{
    internal static class CharacterProfileBuilder
    {
        const string Menu="Aftermath/Characters/Create Zombie 01 Profile from Selected Sheet";
        const string Folder="Assets/Aftermath/Resources";
        const string Path=Folder+"/AftermathZombie01.asset";

        [MenuItem(Menu,false,20)]
        static void Build()=>BuildProfile(Path,"Zombie 01",false);

        [MenuItem("Aftermath/Characters/Create Male Survivor Profile from Selected Sheet",false,22)]
        static void BuildMale()=>BuildProfile(Folder+"/AftermathSurvivorMale.asset","Male Survivor",true);

        [MenuItem("Aftermath/Characters/Create Female Survivor Profile from Selected Sheet",false,23)]
        static void BuildFemale()=>BuildProfile(Folder+"/AftermathSurvivorFemale.asset","Female Survivor",true);

        static void BuildProfile(string outputPath,string label,bool survivor)
        {
            string path=AssetDatabase.GetAssetPath(Selection.activeObject);
            if(string.IsNullOrEmpty(path)){EditorUtility.DisplayDialog(label+" profile","Select your imported 8-column, 4-row sprite sheet in the Project window.","OK");return;}
            var sprites=AssetDatabase.LoadAllAssetsAtPath(path).OfType<Sprite>().ToArray();
            if(!TryMap(sprites,out var directions,out var error)){EditorUtility.DisplayDialog(label+" profile",error,"OK");return;}
            var existing=AssetDatabase.LoadAssetAtPath<CharacterVisualProfile>(outputPath);
            if(existing!=null&&!EditorUtility.DisplayDialog("Replace sprite assignments?","Update the eight directions in the existing "+label+" profile? Your scale and other settings will be preserved.","Update","Cancel"))return;
            if(!AssetDatabase.IsValidFolder(Folder))AssetDatabase.CreateFolder("Assets/Aftermath","Resources");
            var profile=existing!=null?existing:ScriptableObject.CreateInstance<CharacterVisualProfile>();
            Undo.RecordObject(profile,"Assign "+label+" sprites");
            profile.directions=directions;
            if(existing==null){
                if(survivor){profile.displayName=label;profile.spriteHeight=1.65f;profile.walkFramesPerSecond=10f;profile.footHeightOffset=.002f;
                    profile.useSpritePivots=false;profile.footAnchor=new Vector2(.5f,.035f);}
                AssetDatabase.CreateAsset(profile,outputPath);
            }
            EditorUtility.SetDirty(profile);AssetDatabase.SaveAssets();Selection.activeObject=profile;EditorGUIUtility.PingObject(profile);
            Debug.Log("Aftermath: "+label+" profile ready. The game automatically loads it at startup; no scene changes required.",profile);
        }
        // The user's current sheet is 8 columns x 4 rows. Sort by rect centres,
        // never by importer-generated names (which can be lexicographically wrong).
        internal static bool TryMap(Sprite[] sprites,out CharacterVisualProfile.DirectionFrames[] directions,out string error)
        {
            directions=null;error=null;
            if(sprites==null||sprites.Length!=32||sprites.Any(s=>s==null)){
                error="Expected exactly 32 sliced sprites. Use Sprite Mode Multiple and Slice > Grid by Cell Count (8 columns, 4 rows), then Apply.";return false;
            }
            var ordered=sprites.OrderByDescending(s=>s.rect.center.y).ToArray();
            var grid=new Sprite[4,8];
            for(int row=0;row<4;row++){
                var cells=ordered.Skip(row*8).Take(8).OrderBy(s=>s.rect.center.x).ToArray();
                float minY=cells.Min(s=>s.rect.center.y),maxY=cells.Max(s=>s.rect.center.y);
                if(maxY-minY>cells.Min(s=>s.rect.height)*.45f){
                    error="Sprite rows are not aligned. Check that the sheet is sliced into 8 columns and 4 rows.";return false;
                }
                for(int col=0;col<8;col++){
                    if(col>0&&cells[col].rect.center.x<=cells[col-1].rect.center.x){error="Overlapping sprite columns.";return false;}
                    if(row>0&&Mathf.Abs(cells[col].rect.center.x-grid[0,col].rect.center.x)>grid[0,col].rect.width*.45f){error="Sprite columns are not aligned.";return false;}
                    grid[row,col]=cells[col];
                }
            }
            directions=new CharacterVisualProfile.DirectionFrames[8];
            for(int col=0;col<8;col++)directions[col]=new CharacterVisualProfile.DirectionFrames{
                idle=grid[0,col],walk=new[]{grid[1,col],grid[2,col],grid[3,col]}
            };
            return true;
        }
    }
}
