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
        [MenuItem("Aftermath/Characters/Combine Survivor Walk Sheets",false,24)]
        static void Combine()=>EditorWindow.GetWindow<SurvivorWalkSheetWindow>("Survivor Walk Sheets");

        internal static bool TryCombine(Sprite[] first,Sprite[] second,CharacterVisualProfile.DirectionFrames[] idleSource,out CharacterVisualProfile.DirectionFrames[] directions,out string error)
        {
            directions=null;
            if(!TryGrid(first,out var a,out error)||!TryGrid(second,out var b,out error))return false;
            if(idleSource==null||idleSource.Length!=8||idleSource.Any(d=>d==null||d.idle==null)){error="Create the existing survivor profile first, or supply an idle reference sheet.";return false;}
            var reference=a[0,0];
            bool SameCell(Sprite sprite)=>Mathf.Abs(sprite.rect.width/reference.rect.width-1)<.001f&&Mathf.Abs(sprite.rect.height/reference.rect.height-1)<.001f&&Mathf.Abs(sprite.pixelsPerUnit/reference.pixelsPerUnit-1)<.001f;
            foreach(var sprite in a)if(!SameCell(sprite)){error="Sheet A requires uniform cell dimensions and pixels per unit.";return false;}
            foreach(var sprite in b)if(!SameCell(sprite)){error="Sheet B must use the same cell size and pixels per unit as sheet A.";return false;}
            // The animator uses one scale for all frames. Prevent an accidental
            // size jump when mixing sheets with different resolution or slicing.
            foreach(var d in idleSource)if(!SameCell(d.idle)){error="Idle cells must match the walking cell dimensions and pixels per unit. Reslice matching sheets or choose an aligned idle reference sheet.";return false;}
            directions=new CharacterVisualProfile.DirectionFrames[8];
            for(int col=0;col<8;col++){
                var frames=new Sprite[8];
                for(int row=0;row<4;row++){frames[row]=a[row,col];frames[row+4]=b[row,col];}
                directions[col]=new CharacterVisualProfile.DirectionFrames{idle=idleSource[col].idle,walk=frames};
            }
            return true;
        }

        // The user's current sheet is 8 columns x 4 rows. Sort by rect centres,
        // never by importer-generated names (which can be lexicographically wrong).
        internal static bool TryMap(Sprite[] sprites,out CharacterVisualProfile.DirectionFrames[] directions,out string error)
        {
            directions=null;
            if(!TryGrid(sprites,out var grid,out error))return false;
            directions=new CharacterVisualProfile.DirectionFrames[8];
            for(int col=0;col<8;col++)directions[col]=new CharacterVisualProfile.DirectionFrames{
                idle=grid[0,col],walk=new[]{grid[1,col],grid[2,col],grid[3,col]}
            };
            return true;
        }
        internal static bool TryGrid(Sprite[] sprites,out Sprite[,] grid,out string error)
        {
            grid=null;error=null;
            if(sprites==null||sprites.Length!=32||sprites.Any(s=>s==null)){
                error="Expected exactly 32 sliced sprites. Use Sprite Mode Multiple and Slice > Grid by Cell Count (8 columns, 4 rows), then Apply.";return false;
            }
            var ordered=sprites.OrderByDescending(s=>s.rect.center.y).ToArray();
            grid=new Sprite[4,8];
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
            return true;
        }
    }

    internal sealed class SurvivorWalkSheetWindow:EditorWindow
    {
        [SerializeField] int survivor;
        [SerializeField] Texture2D sheetA,sheetB,idleSheet;
        const string Folder="Assets/Aftermath/Resources";
        static Sprite[] Sprites(Texture2D sheet)=>sheet==null?null:AssetDatabase.LoadAllAssetsAtPath(AssetDatabase.GetAssetPath(sheet)).OfType<Sprite>().ToArray();
        void OnGUI(){
            EditorGUILayout.HelpBox("Two 8 x 4 walking sheets: A = phases 1–4, B = phases 5–8. Same cell size and PPU. Columns S, SE, E, NE, N, NW, W, SW. All eight rows are walking poses.",MessageType.Info);
            survivor=EditorGUILayout.Popup("Survivor",survivor,new[]{"Male","Female"});
            sheetA=(Texture2D)EditorGUILayout.ObjectField("Sheet A (1–4)",sheetA,typeof(Texture2D),false);
            sheetB=(Texture2D)EditorGUILayout.ObjectField("Sheet B (5–8)",sheetB,typeof(Texture2D),false);
            idleSheet=(Texture2D)EditorGUILayout.ObjectField("Optional idle reference",idleSheet,typeof(Texture2D),false);
            EditorGUILayout.HelpBox("Leave idle reference empty to keep existing idle poses. Otherwise use row 1 of an aligned 8 x 4 sheet. Existing height, material and pivot settings are preserved.",MessageType.None);
            using(new EditorGUI.DisabledScope(sheetA==null||sheetB==null||sheetA==sheetB))if(GUILayout.Button("Build eight-frame survivor profile"))Build();
        }
        void Build(){
            string label=survivor==0?"Male Survivor":"Female Survivor";
            string path=Folder+(survivor==0?"/AftermathSurvivorMale.asset":"/AftermathSurvivorFemale.asset");
            var existing=AssetDatabase.LoadAssetAtPath<CharacterVisualProfile>(path);
            var idle=existing==null?null:existing.directions;
            if(idleSheet!=null){
                if(!CharacterProfileBuilder.TryMap(Sprites(idleSheet),out idle,out var idleError)){EditorUtility.DisplayDialog(label,idleError,"OK");return;}
            }
            if(!CharacterProfileBuilder.TryCombine(Sprites(sheetA),Sprites(sheetB),idle,out var directions,out var error)){EditorUtility.DisplayDialog(label,error,"OK");return;}
            if(existing!=null&&!EditorUtility.DisplayDialog(label,"Replace walking frames with the eight ordered poses? Idle and visual settings are retained unless an idle reference is supplied.","Update","Cancel"))return;
            if(!AssetDatabase.IsValidFolder(Folder))AssetDatabase.CreateFolder("Assets/Aftermath","Resources");
            var profile=existing!=null?existing:ScriptableObject.CreateInstance<CharacterVisualProfile>();
            Undo.RecordObject(profile,"Combine survivor walk sheets");
            bool alreadyEight=profile.IsComplete&&profile.FrameCount(0)==8;
            profile.directions=directions;
            if(existing==null){profile.displayName=label;profile.spriteHeight=1.65f;profile.walkFramesPerSecond=10f;profile.footHeightOffset=.002f;profile.useSpritePivots=false;profile.footAnchor=new Vector2(.5f,.035f);}
            if(!alreadyEight){profile.distanceDrivenWalk=true;profile.walkCycleDistance=1.5f;}
            if(existing==null)AssetDatabase.CreateAsset(profile,path);
            EditorUtility.SetDirty(profile);AssetDatabase.SaveAssets();Selection.activeObject=profile;EditorGUIUtility.PingObject(profile);
            Debug.Log("Aftermath: "+label+" eight-frame walk profile ready.",profile);
        }
    }
}
