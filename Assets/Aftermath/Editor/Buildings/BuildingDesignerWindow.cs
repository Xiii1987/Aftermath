using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

namespace Aftermath.Buildings.Editor
{
    public sealed class BuildingDesignerWindow : EditorWindow
    {
        enum Tool { Paint, Rectangle, Erase, Rotate, Access, Entrance }
        [SerializeField] bool hasDraft, dirty;
        [SerializeField] string buildingName="New Building";
        [SerializeField] BuildingCategory category;
        [SerializeField] int width=10,height=10,newWidth=10,newHeight=10,rotation;
        [SerializeField] Frontage frontage=Frontage.South;
        [SerializeField] Vector2Int accessCell=new Vector2Int(4,0),entranceCell=new Vector2Int(-1,-1);
        [SerializeField] List<BuildingPlacement> placements=new List<BuildingPlacement>();
        [SerializeField] BuildingTemplate source;
        [SerializeField] int placementWeight=10, extraRearTiles=6, extraSideTiles;
        [SerializeField] bool allowRearExpansion=true,allowSideExpansion;
        [SerializeField] BuildingPiece expansionGround;
        [SerializeField] BuildingPiece brush;
        [SerializeField] BuildingLayer activeLayer;
        [SerializeField] Tool tool;
        [SerializeField] bool showRoof,showProps=true,showGrid=true,showMarkers=true;
        [SerializeField] Vector2 leftScroll,rightScroll;
        List<BuildingPiece> pieces=new List<BuildingPiece>();
        List<BuildingTemplate> library=new List<BuildingTemplate>();
        int libraryIndex;
        bool dragging,rectangleDrag, actionQueued;
        int dragControl;
        Vector2Int dragStart,lastCell;
        string message="";
        static readonly Vector2Int None=new Vector2Int(-1,-1);
        static readonly Color AccessColor=new Color(.33f,.93f,.86f);
        static readonly Color EntranceColor=new Color(1,.78f,.28f);

        // Legacy designer retained for migration and rollback; Workshop is the public authoring tool.
        public static void Open()
        {
            var w=GetWindow<BuildingDesignerWindow>();w.titleContent=new GUIContent("Building Designer");
            w.minSize=new Vector2(650,440);w.Show();
            if(w.pieces.Count==0) { BuildingAssetFactory.EnsureStarterPieces();w.RefreshAssets(); }
        }
        void OnEnable()
        {
            titleContent=new GUIContent("Building Designer"); minSize=new Vector2(650,440);
            if(placements==null)placements=new List<BuildingPlacement>();
            Undo.undoRedoPerformed+=OnUndo;RefreshAssets();
        }
        void OnDisable(){Undo.undoRedoPerformed-=OnUndo;dragging=false;rectangleDrag=false;}
        void QueueAction(Action action)
        {
            if(actionQueued)return;actionQueued=true;
            EditorApplication.delayCall+=()=>{if(this==null)return;actionQueued=false;if(EditorApplication.isPlayingOrWillChangePlaymode)return;try{action();}catch(Exception ex){message=ex.Message;Debug.LogException(ex);}Repaint();};
        }
        void OnProjectChange(){RefreshAssets();Repaint();}
        void OnUndo(){dirty=hasDraft;Repaint();}
        void RefreshAssets()
        {
            if(!AssetDatabase.IsValidFolder(BuildingAssetFactory.Root))return;
            pieces=BuildingAssetFactory.Find<BuildingPiece>();library=BuildingAssetFactory.Find<BuildingTemplate>();
            libraryIndex=Mathf.Clamp(libraryIndex,0,Mathf.Max(0,library.Count-1));
        }
        void Record(string name){Undo.RegisterCompleteObjectUndo(this,name);dirty=true;}
        bool ConfirmDiscard()=>!dirty||EditorUtility.DisplayDialog("Unsaved building","Discard the unsaved draft?","Discard","Keep editing");
        void NewDraft(int w,int h)
        {
            if(!ConfirmDiscard())return;
            Record("Create building");hasDraft=true;source=null;buildingName="New Building";category=BuildingCategory.Detached;
            placementWeight=10;extraRearTiles=0;extraSideTiles=0;allowRearExpansion=false;allowSideExpansion=false;expansionGround=null;
            width=Mathf.Clamp(w,1,40);height=Mathf.Clamp(h,1,40);frontage=Frontage.South;
            accessCell=BuildingTemplate.DefaultAccess(width,height,frontage);entranceCell=None;
            placements=new List<BuildingPlacement>();tool=Tool.Paint;rotation=0;message="New draft created.";
            var grass=pieces.Find(p=>p.layer==BuildingLayer.Ground&&p.Label=="Grass");
            if(grass!=null) for(int y=0;y<height;y++)for(int x=0;x<width;x++)placements.Add(new BuildingPlacement{x=x,y=y,piece=grass});
            if(brush==null)brush=grass; if(brush!=null)activeLayer=brush.layer;
            showRoof=false;dirty=true;Repaint();
        }
        void LoadDraft(BuildingTemplate t)
        {
            if(t==null||!ConfirmDiscard())return;
            if(t.width<1||t.height<1||t.width>40||t.height>40){message="Template size is outside the V1 editor range (1–40 tiles).";return;}
            Record("Load building");source=t;hasDraft=true;buildingName=t.displayName;category=t.category;width=t.width;height=t.height;
            newWidth=width;newHeight=height;frontage=t.frontage;accessCell=t.accessCell;entranceCell=t.entranceCell;
            placementWeight=t.placementWeight;extraRearTiles=t.extraRearTiles;extraSideTiles=t.extraSideTiles;allowRearExpansion=t.allowRearExpansion;allowSideExpansion=t.allowSideExpansion;expansionGround=t.expansionGround;
            placements=Copy(t.placements);dirty=false;message="Loaded "+t.displayName;Repaint();
        }
        static List<BuildingPlacement> Copy(List<BuildingPlacement> list)
        {
            var result=new List<BuildingPlacement>();if(list!=null)foreach(var p in list)if(p!=null)result.Add(p.Copy());return result;
        }
        void DuplicateDraft()
        {
            if(!hasDraft)return;Record("Duplicate building draft");source=null;buildingName+=" Copy";message="Duplicate draft; Save creates a new template.";
        }
        void OnGUI()
        {
            if(EditorApplication.isPlayingOrWillChangePlaymode){EditorGUILayout.HelpBox("Building Designer is an Edit Mode tool. Exit Play Mode to edit or save templates.",MessageType.Info);return;}
            EditorGUILayout.BeginHorizontal(EditorStyles.toolbar);
            GUILayout.Label("AFTERMATH  /  BUILDING DESIGNER",EditorStyles.boldLabel);GUILayout.FlexibleSpace();
            GUILayout.Label(hasDraft?(dirty?"Unsaved draft":"Saved template"):"No building open",EditorStyles.miniLabel);
            EditorGUILayout.EndHorizontal();
            EditorGUILayout.BeginHorizontal();
            DrawLeft();
            EditorGUILayout.BeginVertical();
            if(!hasDraft)EditorGUILayout.HelpBox("Choose a plot size and click Create building, or load a saved template from the library.",MessageType.Info);
            else DrawRight();
            EditorGUILayout.EndVertical();EditorGUILayout.EndHorizontal();
            if(!string.IsNullOrEmpty(message))EditorGUILayout.HelpBox(message,MessageType.None);
            var e=Event.current;
            if(e.type==EventType.KeyDown&&e.keyCode==KeyCode.R&&!EditorGUIUtility.editingTextField&&hasDraft)
            {rotation=(rotation+1)%4;e.Use();Repaint();}
        }
        void DrawLeft()
        {
            EditorGUILayout.BeginVertical(GUILayout.Width(218));
            leftScroll=EditorGUILayout.BeginScrollView(leftScroll);
            EditorGUILayout.LabelField("CREATE BUILDING",EditorStyles.boldLabel);
            newWidth=Mathf.Clamp(EditorGUILayout.IntField("Plot width",newWidth),1,40);
            newHeight=Mathf.Clamp(EditorGUILayout.IntField("Plot height",newHeight),1,40);
            if(GUILayout.Button("+ Create building",GUILayout.Height(27))){int w=newWidth,h=newHeight;QueueAction(()=>NewDraft(w,h));}
            EditorGUILayout.Space(8);
            EditorGUILayout.LabelField("BUILDING LIBRARY",EditorStyles.boldLabel);
            if(library.Count>0)
            {
                string[] names=library.ConvertAll(t=>t.displayName+"  ("+t.width+"×"+t.height+")").ToArray();
                libraryIndex=EditorGUILayout.Popup(Mathf.Clamp(libraryIndex,0,names.Length-1),names);
                if(GUILayout.Button("Load selected building")){var t=library[libraryIndex];QueueAction(()=>LoadDraft(t));}
            }
            else EditorGUILayout.LabelField("No saved buildings",EditorStyles.miniLabel);
            using(new EditorGUI.DisabledScope(!hasDraft))if(GUILayout.Button("Duplicate current draft"))DuplicateDraft();
            if(GUILayout.Button("Refresh library / palette"))RefreshAssets();
            EditorGUILayout.Space(8);
            EditorGUILayout.LabelField("PIECE PALETTE",EditorStyles.boldLabel);
            if(GUILayout.Button("Create new piece asset"))QueueAction(CreatePiece);
            if(GUILayout.Button("Restore missing starter pieces"))QueueAction(()=>{BuildingAssetFactory.EnsureStarterPieces();RefreshAssets();});
            foreach(BuildingLayer layer in Enum.GetValues(typeof(BuildingLayer)))
            {
                EditorGUILayout.Space(5);EditorGUILayout.LabelField(layer.ToString(),EditorStyles.boldLabel);
                foreach(var piece in pieces)
                {
                    if(piece==null||piece.layer!=layer)continue;
                    EditorGUILayout.BeginHorizontal();
                    Rect swatch=GUILayoutUtility.GetRect(18,18,GUILayout.Width(18),GUILayout.Height(18));
                    if(Event.current.type==EventType.Repaint)EditorGUI.DrawRect(swatch,piece.placeholderColor);
                    var previous=GUI.backgroundColor;if(brush==piece)GUI.backgroundColor=new Color(.53f,.8f,1f);
                    if(GUILayout.Button(piece.Label,EditorStyles.miniButton,GUILayout.Height(20)))
                    {brush=piece;activeLayer=piece.layer;tool=Tool.Paint;if(layer==BuildingLayer.Roof)showRoof=true;if(layer==BuildingLayer.Props)showProps=true;}
                    GUI.backgroundColor=previous;
                    EditorGUILayout.EndHorizontal();
                }
            }
            using(new EditorGUI.DisabledScope(brush==null))if(GUILayout.Button("Inspect selected piece asset")){Selection.activeObject=brush;EditorGUIUtility.PingObject(brush);}
            EditorGUILayout.EndScrollView();EditorGUILayout.EndVertical();
        }
        void CreatePiece()
        {
            BuildingAssetFactory.EnsureFolder(BuildingAssetFactory.Pieces);
            string path=EditorUtility.SaveFilePanelInProject("New building piece","NewBuildingPiece","asset","Choose an asset name",BuildingAssetFactory.Pieces);
            if(string.IsNullOrEmpty(path))return;
            if(!path.StartsWith(BuildingAssetFactory.Root+"/",StringComparison.Ordinal)){message="Save pieces inside Assets/WorldBuilder so the palette can discover them.";return;}
            if(AssetDatabase.LoadMainAssetAtPath(path)!=null||System.IO.File.Exists(path)){message="Choose an unused asset name.";return;}
            var p=CreateInstance<BuildingPiece>();p.displayName=System.IO.Path.GetFileNameWithoutExtension(path);p.layer=activeLayer;
            AssetDatabase.CreateAsset(p,path);AssetDatabase.SaveAssets();RefreshAssets();brush=p;Selection.activeObject=p;EditorGUIUtility.PingObject(p);
        }
        void DrawRight()
        {
            rightScroll=EditorGUILayout.BeginScrollView(rightScroll);
            EditorGUILayout.LabelField(width+" × "+height+" tile plot",EditorStyles.boldLabel);
            EditorGUI.BeginChangeCheck();string nn=EditorGUILayout.TextField("Building name",buildingName);
            var nc=(BuildingCategory)EditorGUILayout.EnumPopup("Category",category);var nf=(Frontage)EditorGUILayout.EnumPopup("Road frontage",frontage);
            if(EditorGUI.EndChangeCheck())
            {Record("Edit building metadata");buildingName=nn;category=nc;if(nf!=frontage){frontage=nf;accessCell=BuildingTemplate.DefaultAccess(width,height,frontage);}}
            EditorGUILayout.BeginHorizontal();
            tool=(Tool)GUILayout.Toolbar((int)tool,new[]{"Paint","Rectangle","Erase","Rotate","Access","Entrance"},EditorStyles.miniButton,GUILayout.Height(24));
            EditorGUILayout.EndHorizontal();
            EditorGUILayout.BeginHorizontal();
            if(tool==Tool.Erase||tool==Tool.Rotate)activeLayer=(BuildingLayer)EditorGUILayout.EnumPopup("Layer",activeLayer);
            else GUILayout.Label(brush==null?"Select a piece from the palette":brush.Label+"  /  "+brush.layer,EditorStyles.miniLabel);
            if(GUILayout.Button("Rotate brush (R)  "+(rotation*90)+"°",EditorStyles.miniButton,GUILayout.Width(135)))rotation=(rotation+1)%4;
            EditorGUILayout.EndHorizontal();
            EditorGUILayout.BeginHorizontal();
            showGrid=GUILayout.Toggle(showGrid,"Grid");showProps=GUILayout.Toggle(showProps,"Props");showRoof=GUILayout.Toggle(showRoof,"Roof");showMarkers=GUILayout.Toggle(showMarkers,"Markers");
            GUILayout.FlexibleSpace();EditorGUILayout.EndHorizontal();
            EditorGUILayout.LabelField("Plot edge: "+frontage+"   |   Cyan = road access   |   Gold = entrance door",EditorStyles.miniLabel);
            DrawCanvas();
            EditorGUI.BeginChangeCheck();int weight=Mathf.Max(0,EditorGUILayout.IntField("Placement weight",placementWeight));
            bool rear=EditorGUILayout.Toggle("Allow rear expansion",allowRearExpansion),side=EditorGUILayout.Toggle("Allow side expansion",allowSideExpansion);
            int re=Mathf.Clamp(EditorGUILayout.IntField("Extra rear tiles",extraRearTiles),0,40),se=Mathf.Clamp(EditorGUILayout.IntField("Extra side tiles",extraSideTiles),0,40);
            var ground=(BuildingPiece)EditorGUILayout.ObjectField("Expansion ground",expansionGround,typeof(BuildingPiece),false);
            if(EditorGUI.EndChangeCheck()){Record("Edit plot allocation");placementWeight=weight;allowRearExpansion=rear;allowSideExpansion=side;extraRearTiles=re;extraSideTiles=se;expansionGround=ground;}
            EditorGUILayout.BeginHorizontal();
            if(GUILayout.Button("Undo"))Undo.PerformUndo();if(GUILayout.Button("Redo"))Undo.PerformRedo();
            if(GUILayout.Button("Clear selected layer")&&EditorUtility.DisplayDialog("Clear layer","Remove all pieces on "+activeLayer+"?","Clear","Cancel"))
            {Record("Clear building layer");placements.RemoveAll(p=>p!=null&&p.piece!=null&&p.piece.layer==activeLayer);CheckEntrance();}
            if(GUILayout.Button("Resize plot…"))Resize();
            EditorGUILayout.EndHorizontal();
            string issue=Validate(false);if(!string.IsNullOrEmpty(issue))EditorGUILayout.HelpBox(issue,MessageType.Warning);
            if(placements.Exists(p=>p==null||p.piece==null))if(GUILayout.Button("Remove missing piece placements")){Record("Remove missing placements");placements.RemoveAll(p=>p==null||p.piece==null);CheckEntrance();}
            int n=0;foreach(var p in placements)if(p!=null&&p.piece!=null&&p.piece.layer!=BuildingLayer.Ground)n++;
            EditorGUILayout.LabelField(n+" non-ground pieces  •  "+placements.Count+" total placements",EditorStyles.miniLabel);
            using(new EditorGUI.DisabledScope(actionQueued))
                if(GUILayout.Button(source==null?"SAVE BUILDING TEMPLATE":"SAVE CHANGES",GUILayout.Height(32)))QueueAction(Save);
            EditorGUILayout.EndScrollView();
        }
        void Resize()
        {
            int w=Mathf.Clamp(newWidth,1,40),h=Mathf.Clamp(newHeight,1,40);
            if(w==width&&h==height){message="Set a different plot width/height in the left panel first.";return;}
            if(!EditorUtility.DisplayDialog("Resize plot","Resize to "+w+" × "+h+"? Pieces outside the new bounds will be removed.","Resize","Cancel"))return;
            Record("Resize building plot");width=w;height=h;placements.RemoveAll(p=>p==null||!Inside(p.x,p.y));
            if(!BuildingTemplate.OnFrontage(accessCell,width,height,frontage))accessCell=BuildingTemplate.DefaultAccess(width,height,frontage);CheckEntrance();
        }
        bool Inside(int x,int y)=>x>=0&&y>=0&&x<width&&y<height;
        BuildingPlacement At(int x,int y,BuildingLayer layer)=>placements.Find(p=>p!=null&&p.piece!=null&&p.x==x&&p.y==y&&p.piece.layer==layer);
        bool DoorAt(Vector2Int c){var p=At(c.x,c.y,BuildingLayer.Structure);return p!=null&&p.piece.isDoor;}
        void CheckEntrance(){if(!Inside(entranceCell.x,entranceCell.y)||!DoorAt(entranceCell))entranceCell=None;}
        Rect Cell(Rect board,int x,int y,float size)=>new Rect(board.x+x*size,board.y+(height-1-y)*size,size,size);
        Vector2Int GetCell(Rect board,Vector2 pos,float size)=>new Vector2Int(Mathf.FloorToInt((pos.x-board.x)/size),height-1-Mathf.FloorToInt((pos.y-board.y)/size));
        void DrawCanvas()
        {
            float available=Mathf.Max(180,position.width-260);float size=Mathf.Clamp(Mathf.Min(available/width,520f/height),6,52);
            Rect outer=GUILayoutUtility.GetRect(width*size+16,height*size+16,GUILayout.ExpandWidth(false));
            Rect board=new Rect(outer.x+8,outer.y+8,width*size,height*size);
            int control=GUIUtility.GetControlID(FocusType.Passive,board);var e=Event.current;
            if(e.type==EventType.Repaint)
            {
                EditorGUI.DrawRect(outer,new Color(.15f,.17f,.16f));EditorGUI.DrawRect(board,new Color(.30f,.32f,.28f));
                for(int l=0;l<5;l++)
                {
                    if((l==(int)BuildingLayer.Props&&!showProps)||(l==(int)BuildingLayer.Roof&&!showRoof))continue;
                    foreach(var p in placements)
                    {
                        if(p==null||p.piece==null||(int)p.piece.layer!=l||!Inside(p.x,p.y))continue;
                        var r=Cell(board,p.x,p.y,size);var v=p.piece.SafeVisualSize;if((p.rotation&1)!=0)v=new Vector2(v.y,v.x);
                        r=new Rect(r.center.x-size*v.x/2,r.center.y-size*v.y/2,size*v.x,size*v.y);
                        EditorGUI.DrawRect(r,p.piece.placeholderColor);
                        if(l==(int)BuildingLayer.Props&&size>=12)GUI.Label(r,new GUIContent(p.piece.Label.Substring(0,1)),EditorStyles.centeredGreyMiniLabel);
                    }
                }
                if(showGrid)
                {
                    Color line=new Color(0,0,0,.32f);for(int x=0;x<=width;x++)EditorGUI.DrawRect(new Rect(board.x+x*size,board.y,1,board.height),line);
                    for(int y=0;y<=height;y++)EditorGUI.DrawRect(new Rect(board.x,board.y+y*size,board.width,1),line);
                }
                switch(frontage){case Frontage.North:EditorGUI.DrawRect(new Rect(board.x,board.y-5,board.width,4),AccessColor);break;
                    case Frontage.East:EditorGUI.DrawRect(new Rect(board.xMax+1,board.y,4,board.height),AccessColor);break;
                    case Frontage.South:EditorGUI.DrawRect(new Rect(board.x,board.yMax+1,board.width,4),AccessColor);break;
                    default:EditorGUI.DrawRect(new Rect(board.x-5,board.y,4,board.height),AccessColor);break;}
                if(showMarkers){Marker(board,accessCell,size,AccessColor,"A");Marker(board,entranceCell,size,EntranceColor,"E");}
                if(rectangleDrag){var end=lastCell;var a=Cell(board,Mathf.Min(dragStart.x,end.x),Mathf.Max(dragStart.y,end.y),size);
                    EditorGUI.DrawRect(new Rect(a.x,a.y,(Mathf.Abs(end.x-dragStart.x)+1)*size,(Mathf.Abs(end.y-dragStart.y)+1)*size),new Color(.6f,.9f,1,.25f));}
            }
            if(e.type==EventType.MouseDown&&e.button==0&&board.Contains(e.mousePosition))
            {
                GUI.FocusControl(null);EditorGUIUtility.editingTextField=false;
                var c=GetCell(board,e.mousePosition,size);if(!Inside(c.x,c.y))return;
                if((tool==Tool.Paint||tool==Tool.Rectangle)&&brush==null){message="Select a building piece first.";e.Use();return;}
                Record("Edit building tiles");dragControl=control;GUIUtility.hotControl=control;dragStart=lastCell=c;dragging=true;rectangleDrag=tool==Tool.Rectangle;
                if(!rectangleDrag)Apply(c);e.Use();Repaint();
            }
            else if(dragging&&GUIUtility.hotControl==dragControl&&e.type==EventType.MouseDrag)
            {
                var c=GetCell(board,e.mousePosition,size);c.x=Mathf.Clamp(c.x,0,width-1);c.y=Mathf.Clamp(c.y,0,height-1);
                if(!rectangleDrag&&(tool==Tool.Paint||tool==Tool.Erase))PaintLine(lastCell,c);
                lastCell=c;e.Use();Repaint();
            }
            else if(dragging&&GUIUtility.hotControl==dragControl&&e.type==EventType.MouseUp&&e.button==0)
            {
                if(rectangleDrag){for(int y=Mathf.Min(dragStart.y,lastCell.y);y<=Mathf.Max(dragStart.y,lastCell.y);y++)for(int x=Mathf.Min(dragStart.x,lastCell.x);x<=Mathf.Max(dragStart.x,lastCell.x);x++)Apply(new Vector2Int(x,y));}
                dragging=rectangleDrag=false;GUIUtility.hotControl=0;e.Use();Repaint();
            }
        }
        void Marker(Rect board,Vector2Int c,float size,Color color,string label)
        {
            if(!Inside(c.x,c.y))return;Rect r=Cell(board,c.x,c.y,size);float d=Mathf.Min(15,size*.46f);
            var m=new Rect(r.x+1,r.y+1,d,d);EditorGUI.DrawRect(m,color);if(d>=11)GUI.Label(m,label,EditorStyles.centeredGreyMiniLabel);
        }
        void PaintLine(Vector2Int a,Vector2Int b)
        {
            int steps=Mathf.Max(Mathf.Abs(a.x-b.x),Mathf.Abs(a.y-b.y));if(steps==0)return;
            for(int i=1;i<=steps;i++)Apply(new Vector2Int(Mathf.RoundToInt(Mathf.Lerp(a.x,b.x,i/(float)steps)),Mathf.RoundToInt(Mathf.Lerp(a.y,b.y,i/(float)steps))));
        }
        void Apply(Vector2Int c)
        {
            if(!Inside(c.x,c.y))return;
            if(tool==Tool.Access){if(BuildingTemplate.OnFrontage(c,width,height,frontage)){accessCell=c;message="Road access marked.";}else message="Access must be on the selected road-facing edge.";return;}
            if(tool==Tool.Entrance){if(DoorAt(c)){entranceCell=c;message="Entrance door marked.";}else message="Place a Door piece first, then mark that tile.";return;}
            if(tool==Tool.Erase){placements.RemoveAll(p=>p!=null&&p.piece!=null&&p.x==c.x&&p.y==c.y&&p.piece.layer==activeLayer);CheckEntrance();return;}
            if(tool==Tool.Rotate){var p=At(c.x,c.y,activeLayer);if(p!=null)p.rotation=(p.rotation+1)%4;return;}
            if(brush==null)return;
            var old=At(c.x,c.y,brush.layer);
            if(brush.layer==BuildingLayer.Props&&At(c.x,c.y,BuildingLayer.Structure)!=null){message="Cannot put furniture on a structure tile.";return;}
            if(brush.layer==BuildingLayer.Structure)placements.RemoveAll(p=>p!=null&&p.piece!=null&&p.x==c.x&&p.y==c.y&&p.piece.layer==BuildingLayer.Props);
            if(old==null)placements.Add(new BuildingPlacement{x=c.x,y=c.y,piece=brush,rotation=rotation});
            else {old.piece=brush;old.rotation=rotation;}
            if(brush.layer==BuildingLayer.Structure)CheckEntrance();
        }
        string Validate(bool strict)
        {
            if(string.IsNullOrWhiteSpace(BuildingAssetFactory.SafeName(buildingName)))return "Enter a building name.";
            if(!BuildingTemplate.OnFrontage(accessCell,width,height,frontage))return "Mark a valid plot access cell.";
            var seen=new HashSet<int>();foreach(var p in placements)
            {
                if(p==null||p.piece==null)return "A piece asset is missing. Undo the deletion or remove the invalid placement.";
                if(!Inside(p.x,p.y)||(int)p.piece.layer<0||(int)p.piece.layer>4)return "Invalid placement bounds or layer.";
                if(!seen.Add(p.x+p.y*width+(int)p.piece.layer*width*height))return "Duplicate pieces in one layer/cell; check piece layer edits.";
            }
            if(strict)return "";
            if(entranceCell==None||!DoorAt(entranceCell))return "No entrance door marked yet. You can still save this draft.";
            if(!Reachable())return "The marked entrance is not reachable from plot access (using current walkability flags).";
            return "";
        }
        bool Reachable()
        {
            var blocked=new bool[width*height];foreach(var p in placements)if(p!=null&&p.piece!=null&&Inside(p.x,p.y)&&p.piece.layer!=BuildingLayer.Roof&&p.piece.blocksMovement)blocked[p.x+p.y*width]=true;
            if(blocked[accessCell.x+accessCell.y*width])return false;
            var seen=new bool[width*height];var q=new Queue<Vector2Int>();q.Enqueue(accessCell);seen[accessCell.x+accessCell.y*width]=true;
            var dirs=new[]{Vector2Int.up,Vector2Int.down,Vector2Int.left,Vector2Int.right};
            while(q.Count>0){var p=q.Dequeue();if(p==entranceCell)return true;foreach(var d in dirs){var n=p+d;if(!Inside(n.x,n.y))continue;int i=n.x+n.y*width;if(seen[i]||blocked[i])continue;seen[i]=true;q.Enqueue(n);}}
            return false;
        }
        void Save()
        {
            string error=Validate(true);if(error!=""){message=error;return;}
            try
            {
                BuildingAssetFactory.EnsureFolder(BuildingAssetFactory.Templates);
                string safe=BuildingAssetFactory.SafeName(buildingName);
                string templatePath=source!=null?AssetDatabase.GetAssetPath(source):AssetDatabase.GenerateUniqueAssetPath(BuildingAssetFactory.Templates+"/"+safe+".asset");
                var t=source!=null?source:CreateInstance<BuildingTemplate>();
                t.displayName=buildingName.Trim();t.category=category;t.width=width;t.height=height;t.frontage=frontage;t.accessCell=accessCell;
                t.entranceCell=DoorAt(entranceCell)?entranceCell:None;t.placements=Copy(placements);t.formatVersion=Mathf.Max(2,t.formatVersion);t.placementWeight=placementWeight;t.allowRearExpansion=allowRearExpansion;t.allowSideExpansion=allowSideExpansion;t.extraRearTiles=extraRearTiles;t.extraSideTiles=extraSideTiles;t.expansionGround=expansionGround;
                if(source==null)AssetDatabase.CreateAsset(t,templatePath);else EditorUtility.SetDirty(t);
                AssetDatabase.SaveAssets();source=t;dirty=false;RefreshAssets();libraryIndex=Mathf.Max(0,library.IndexOf(t));
                message="Saved "+t.displayName+" — tilemap template. "+(string.IsNullOrEmpty(Validate(false))?"":Validate(false));
                EditorGUIUtility.PingObject(t);
            }
            catch(Exception ex){message="Save failed: "+ex.Message;Debug.LogException(ex);}
        }
    }
}
