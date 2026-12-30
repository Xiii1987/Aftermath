using System;
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;
using Aftermath.Buildings;
using Aftermath.Buildings.Editor;
using Aftermath.Prototype;
using Object=UnityEngine.Object;

namespace Aftermath.BuildingWorkshop.Editor
{
    // Publishing is an editor operation. Runtime generation reads ordinary persistent
    // BuildingTemplates, never Workshop designs or editor-generated temporary objects.
    internal static class WorkshopWorldLibrary
    {
        const string ExportFolder=WorkshopAssets.Root+"/WorldTemplates";
        static bool In(WorkshopDesign d,Vector2Int p)=>p.x>=0&&p.y>=0&&p.x<d.width&&p.y<d.depth;
        static int Index(WorkshopDesign d,Vector2Int p)=>p.y*d.width+p.x;
        static Vector2Int A(WorkshopWall w)=>w.vertical?new Vector2Int(w.x-1,w.y):new Vector2Int(w.x,w.y);
        static Vector2Int B(WorkshopWall w)=>w.vertical?new Vector2Int(w.x,w.y):new Vector2Int(w.x,w.y-1);
        static Vector2Int Interior(WorkshopDesign d,WorkshopWall w)=>d.entranceOutside==WallFace.A?B(w):A(w);
        static Vector2Int Outside(WorkshopDesign d,WorkshopWall w)=>d.entranceOutside==WallFace.A?A(w):B(w);
        static bool IsRoof(WorkshopDesign d,Vector2Int p){
            bool manual=false;for(int i=0;i<d.StoreyCount;i++)manual|=d.Snapshot(i).manualRoofs;
            if(!manual)return d.roofEnabled&&(d.roofExcluded==null||!d.roofExcluded.Contains(p));
            for(int level=0;level<d.StoreyCount;level++){
                if(!d.ContainsCell(level,p.x,p.y)||level+1<d.StoreyCount&&d.ContainsCell(level+1,p.x,p.y))continue;
                var data=d.Snapshot(level);
                if(data.manualRoofs){if(data.roofSections!=null&&data.roofSections.Exists(s=>s!=null&&s.type!=WorkshopRoofType.None&&s.rect.Contains(p)))return true;}
                else if(data.roofEnabled&&data.roofType!=WorkshopRoofType.None&&(data.roofExcluded==null||!data.roofExcluded.Contains(p)))return true;
            }return false;
        }

        // Stable within a project. Do not use Unity instance IDs: they change after reload.
        static int Hash(WorkshopDesign d)
        {
            unchecked{
                int h=17;void Add(int v){h=h*31+v;}
                Add(d.width);Add(d.depth);Add(d.hasEntrance?1:0);Add(d.entranceX);Add(d.entranceY);Add(d.entranceVertical?1:0);Add((int)d.entranceOutside);
                Add(d.roofEnabled?1:0);
                bool authored=false;for(int level=0;level<d.StoreyCount;level++)authored|=d.Snapshot(level).manualRoofs;
                if(authored){Add(83741);foreach(var f in d.floors)Add(IsRoof(d,new Vector2Int(f.x,f.y))?1:0);}
                foreach(var f in d.floors){Add(f.x);Add(f.y);if(f.piece!=null){Add(12345);foreach(char c in AssetDatabase.AssetPathToGUID(AssetDatabase.GetAssetPath(f.piece)))Add(c);}}
                foreach(var w in d.walls){Add(w.x);Add(w.y);Add(w.vertical?1:0);Add((int)w.kind);Add(w.exterior?1:0);if(w.openingOffset==0&&!Mathf.Approximately(w.openingAlignment,0)){Add(7341);Add(Mathf.RoundToInt(w.openingAlignment*10));}}
                if(d.roofExcluded!=null)foreach(var p in d.roofExcluded){Add(p.x);Add(p.y);}
                if(d.plotItems!=null)foreach(var p in d.plotItems){
                    if(p==null){Add(-1);continue;}Add(p.x);Add(p.y);Add(p.rotation);
                    var link=p.prefab?p.prefab.GetComponent<PropInstance>():null;
                    if(link&&link.definition)foreach(var cell in link.definition.extraCells){Add(971);Add(cell.x);Add(cell.y);}
                    if(p.piece!=null){foreach(char c in AssetDatabase.AssetPathToGUID(AssetDatabase.GetAssetPath(p.piece)))Add(c);Add((int)p.piece.layer);Add(p.piece.blocksMovement?1:0);}
                }
                return h;
            }
        }
        internal static bool ImportedLayoutUnchanged(WorkshopDesign d)=>d.preserveImportedLayout&&d.worldTemplate!=null&&d.importedLayoutHash==Hash(d);
        internal static void RebaseImportedGeometry(WorkshopDesign d){if(d.preserveImportedLayout)d.importedLayoutHash=Hash(d);}
        static bool PrefabMatches(WorkshopDesign d,GameObject prefab)
        {
            if(prefab==null||!PrefabUtility.IsPartOfPrefabAsset(prefab))return false;
            var meta=prefab.GetComponent<WorkshopBuilding>();var w=d.hasEntrance?d.FindWall(d.entranceX,d.entranceY,d.entranceVertical):null;
            if(meta==null||!WorkshopBoundaryModels.Matches(d,meta)||meta.entrance==null||meta.plotSize!=new Vector2Int(d.width,d.depth)||w==null||w.kind!=WallKind.Door)return false;
            var actual=prefab.transform.InverseTransformPoint(meta.entrance.position);
            float side=(d.entranceOutside==WallFace.A?1:-1)*d.Thickness(w)*.5f;
            var expected=meta.geometryVersion>=WorkshopGeometry.GeometryVersion?WorkshopGeometry.FittedPoint(d,w,.5f,side,0):WorkshopGeometry.Point(w,.5f,side,0);
            var direction=prefab.transform.InverseTransformDirection(meta.entrance.forward);
            return Vector3.Distance(actual,expected)<.025f&&Vector3.Dot(direction,WorkshopGeometry.Normal(w)*(d.entranceOutside==WallFace.A?1:-1))>.98f;
        }

        // Existing starter prefabs were built from these templates. Retain their exact
        // logical footprints, order, category and placement weight on first migration.
        internal static bool AdoptStarter(WorkshopDesign d,BuildingTemplate t)
        {
            if(d==null||t==null||d.worldTemplate!=null||!DesignerPlotPacker.IsSpawnable(t)||t.width!=d.width||t.height!=d.depth||!PrefabMatches(d,d.lastBakedPrefab))return false;
            if(t.visualPrefab!=null&&t.visualPrefab.GetComponent<WorkshopBuilding>()==null)return false;
            Undo.RecordObject(d,"Link Workshop starter design");Undo.RecordObject(t,"Link Workshop starter template");
            d.worldTemplate=t;d.category=t.category;d.roadFrontage=t.frontage;d.roadAccessCell=t.accessCell;
            d.semiDetachedGap=Mathf.Clamp(t.semiDetachedGap,0,8);d.allowMirroredPlots=t.allowMirroredPlots;d.terracedPlacement=t.TerracedPlacement;d.terraceConfigured=true;d.minimumTerraceLength=t.minimumTerraceLength;d.placementWeight=t.placementWeight;d.uniquePerChunk=t.uniquePerChunk;d.colonyEligible=t.colonyEligible;d.allowRearExpansion=t.allowRearExpansion;d.allowSideExpansion=t.allowSideExpansion;
            d.extraRearTiles=t.extraRearTiles;d.extraSideTiles=t.extraSideTiles;d.expansionGround=t.expansionGround;
            d.rearGardenMask=t.rearGardenMask;
            d.surfaceMask=t.surfaceMask==null?new List<BuildingSurfaceMaskCell>():t.surfaceMask.ConvertAll(cell=>cell.Copy());
            d.plotItems=new List<WorkshopPlotItem>();d.roofExcluded=new List<Vector2Int>();
            var roofs=new HashSet<Vector2Int>();
            foreach(var p in t.placements){
                if(p==null||p.piece==null)continue;
                if(p.piece.layer==BuildingLayer.Ground||p.piece.layer==BuildingLayer.Props)d.plotItems.Add(new WorkshopPlotItem{x=p.x,y=p.y,piece=p.piece,rotation=p.rotation,material=p.groundMaterial});
                if(p.piece.layer==BuildingLayer.Floor){var f=d.FindFloor(p.x,p.y);if(f!=null)f.piece=p.piece;}
                if(p.piece.layer==BuildingLayer.Roof)roofs.Add(new Vector2Int(p.x,p.y));
            }
            d.roofEnabled=roofs.Count>0;
            foreach(var f in d.floors)if(!roofs.Contains(new Vector2Int(f.x,f.y)))d.roofExcluded.Add(new Vector2Int(f.x,f.y));
            d.preserveImportedLayout=true;d.importedLayoutHash=Hash(d);
            t.visualPrefab=d.lastBakedPrefab;t.visualWallHeight=d.wallHeight;t.visualRoofMaterial=d.roofMaterial;
            t.boundaries=d.boundaries==null?new List<BuildingBoundary>():d.boundaries.ConvertAll(b=>b.Copy());
            EditorUtility.SetDirty(d);EditorUtility.SetDirty(t);return true;
        }

        static BuildingPiece Piece(List<BuildingPiece> pieces,string label,BuildingLayer layer,bool blocked=false,bool door=false)
        {
            var p=pieces.Find(x=>x!=null&&x.Label==label&&x.layer==layer&&x.blocksMovement==blocked&&x.isDoor==door);
            if(p==null)throw new InvalidOperationException("Missing logical piece: "+label+". Check starter Building Pieces.");
            return p;
        }

        // Compatibility rasterization for new designs. The legacy one-metre cell
        // navigation cannot represent arbitrary edge-only corridors. Fail closed:
        // refuse layouts where doors and walls cannot safely share the existing grid.
        internal static BuildingTemplate CreateDraft(WorkshopDesign d,bool ensurePieces=true)
        {
            string error=WorkshopAssets.Validate(d);if(error!=null)throw new InvalidOperationException(error);
            if(!d.hasEntrance)throw new InvalidOperationException("Assign an exterior entrance door before publishing.");
            if(d.expansionGround!=null&&d.expansionGround.layer!=BuildingLayer.Ground)throw new InvalidOperationException("Expansion ground must be a Ground piece.");
            var entry=d.FindWall(d.entranceX,d.entranceY,d.entranceVertical);
            var inside=Interior(d,entry);var outside=Outside(d,entry);
            var t=ScriptableObject.CreateInstance<BuildingTemplate>();
            try{
                t.formatVersion=200;t.displayName=string.IsNullOrWhiteSpace(d.buildingName)?"Building":d.buildingName.Trim();
                t.category=d.category;t.width=d.width;t.height=d.depth;t.frontage=d.roadFrontage;t.rearGardenMask=d.rearGardenMask;
                t.semiDetachedGap=Mathf.Clamp(d.semiDetachedGap,0,8);t.allowMirroredPlots=d.allowMirroredPlots;t.terracedPlacement=d.TerracedPlacement;t.terraceConfigured=true;t.minimumTerraceLength=Mathf.Clamp(d.minimumTerraceLength,3,12);t.placementWeight=Mathf.Max(0,d.placementWeight);t.uniquePerChunk=d.uniquePerChunk;t.colonyEligible=d.colonyEligible;t.allowRearExpansion=d.allowRearExpansion;t.allowSideExpansion=d.allowSideExpansion;
                t.extraRearTiles=Mathf.Clamp(d.extraRearTiles,0,40);t.extraSideTiles=Mathf.Clamp(d.extraSideTiles,0,40);t.expansionGround=d.expansionGround;
                if(d.surfaceMask!=null)foreach(var cell in d.surfaceMask){
                    if(cell==null||!BuildingSurfaceMaskCell.Contains(cell.x,cell.y,d.width,d.depth))throw new InvalidOperationException("Invalid external surface mask cell.");
                    t.surfaceMask.Add(cell.Copy());
                }
                if(d.boundaries!=null)foreach(var boundary in d.boundaries)t.boundaries.Add(boundary.Copy());
                if(d.outdoorProps!=null)foreach(var prop in d.outdoorProps){
                    if(prop==null||!prop.prefab||!t.ContainsGarden(prop.cell.x,prop.cell.y))
                        throw new InvalidOperationException("Check missing or out-of-bounds outdoor props in Detailing.");
                    t.outdoorProps.Add(prop.Copy());
                }
                t.entranceCell=inside;
                var access=d.roadAccessCell;
                if(access==new Vector2Int(-1,-1)){
                    switch(d.roadFrontage){
                        case Frontage.South:access=new Vector2Int(inside.x,0);break;
                        case Frontage.North:access=new Vector2Int(inside.x,d.depth-1);break;
                        case Frontage.East:access=new Vector2Int(d.width-1,inside.y);break;
                        default:access=new Vector2Int(0,inside.y);break;
                    }
                }
                if(!BuildingTemplate.OnFrontage(access,d.width,d.depth,d.roadFrontage))throw new InvalidOperationException("Road access must be on the selected plot frontage.");
                t.accessCell=access;
                var bays=WorkshopGeometry.BayRuns(d,out _);
                bool imported=bays.Count==0&&d.preserveImportedLayout&&d.worldTemplate!=null&&d.importedLayoutHash==Hash(d);
                if(imported){
                    // Visual-only edits retain every original logical tile.
                    var old=d.worldTemplate;t.formatVersion=old.formatVersion;
                    if(d.buildingName==old.displayName+" 3D")t.displayName=old.displayName;
                    t.entranceCell=old.entranceCell;
                    foreach(var p in old.placements)t.placements.Add(p.Copy());
                }else{
                    if(ensurePieces)BuildingAssetFactory.EnsureStarterPieces();var pieces=BuildingAssetFactory.Find<BuildingPiece>();
                    bool paved=d.category==BuildingCategory.Industrial||d.category==BuildingCategory.Shop;
                    var floorPiece=Piece(pieces,paved?"Concrete floor":"Wood floor",BuildingLayer.Floor);
                    var wallPiece=Piece(pieces,"Brick wall",BuildingLayer.Structure,true);
                    var innerWallPiece=Piece(pieces,"Interior wall",BuildingLayer.Structure,true);
                    var windowPiece=Piece(pieces,"Window",BuildingLayer.Structure,true);
                    var doorPiece=Piece(pieces,"Door",BuildingLayer.Structure,false,true);
                    var roofPiece=Piece(pieces,"Slate roof",BuildingLayer.Roof);
                    int count=d.width*d.depth;
                    var floor=new bool[count];var protectedCell=new bool[count];var blocked=new bool[count];
                    var structure=new BuildingPlacement[count];var occupied=new HashSet<int>();
                    void Add(Vector2Int p,BuildingPiece piece,int turn=0){
                        if(!In(d,p))throw new InvalidOperationException("Logical item outside plot: "+p);
                        int key=Index(d,p)+(int)piece.layer*count;
                        if(!occupied.Add(key))throw new InvalidOperationException("Duplicate logical "+piece.layer+" at "+p);
                        t.placements.Add(new BuildingPlacement{x=p.x,y=p.y,piece=piece,rotation=turn&3});
                        if(piece.blocksMovement&&piece.layer!=BuildingLayer.Roof)blocked[Index(d,p)]=true;
                    }
                    bool HasFloor(Vector2Int p)=>In(d,p)&&floor[Index(d,p)];
                    foreach(var f in d.floors){var p=new Vector2Int(f.x,f.y);floor[Index(d,p)]=true;if(f.piece!=null&&f.piece.layer!=BuildingLayer.Floor)throw new InvalidOperationException("Invalid logical floor piece.");Add(p,f.piece!=null?f.piece:floorPiece);if(IsRoof(d,p))Add(p,roofPiece);}
                    if(!HasFloor(inside)||HasFloor(outside))throw new InvalidOperationException("Entrance must face out of a floor cell into an exterior yard or pavement.");
                    if(!In(d,outside)){
                        var expected=d.roadFrontage==Frontage.South?Vector2Int.down:d.roadFrontage==Frontage.North?Vector2Int.up:d.roadFrontage==Frontage.East?Vector2Int.right:Vector2Int.left;
                        if(outside-inside!=expected)throw new InvalidOperationException("A side/rear entrance needs a walkable yard inside the plot.");
                    }
                    if(d.plotItems!=null)foreach(var p in d.plotItems){
                        if(p==null||p.piece==null)continue;
                        if(p.piece.layer!=BuildingLayer.Ground&&p.piece.layer!=BuildingLayer.Props)throw new InvalidOperationException("Plot items must use Ground or Props pieces.");
                        var origin=new Vector2Int(p.x,p.y);
                        Add(origin,p.piece,p.rotation);
                        var link=p.prefab?p.prefab.GetComponent<PropInstance>():null;
                        if(link&&link.definition&&p.piece.layer==BuildingLayer.Props)
                            foreach(var cell in link.definition.extraCells)
                                Add(origin+PropDefinition.Turn(cell,p.rotation),p.piece,p.rotation);
                    }
                    protectedCell[Index(d,access)]=true;
                    // Reserve both sides of every door before placing coarse wall cells.
                    foreach(var w in d.walls){
                        if(w.kind!=WallKind.Door)continue;
                        var a=A(w);var b=B(w);var cell=d.IsEntrance(w)?inside:HasFloor(a)?a:b;
                        if(!HasFloor(cell))throw new InvalidOperationException("Door has no adjoining floor: "+w.Start);
                        if(In(d,a))protectedCell[Index(d,a)]=true;
                        if(In(d,b))protectedCell[Index(d,b)]=true;
                        int i=Index(d,cell);
                        if(structure[i]!=null){
                            if(!structure[i].piece.isDoor)throw new InvalidOperationException("Overlapping door cells at "+cell);
                            if(d.IsEntrance(w))structure[i].rotation=w.vertical?1:0;
                        }else structure[i]=new BuildingPlacement{x=cell.x,y=cell.y,piece=doorPiece,rotation=w.vertical?1:0};
                    }
                    var bayWalls=new HashSet<WorkshopWall>();
                    foreach(var bay in bays){
                        foreach(var cell in bay.cells){
                            int index=Index(d,cell);
                            if(protectedCell[index]||blocked[index]||HasFloor(cell)||structure[index]!=null||t.outdoorProps.Exists(prop=>prop.cell==cell))
                                throw new InvalidOperationException("Bay obstructs occupied or protected cell "+cell);
                            Add(cell,floorPiece);Add(cell,roofPiece);
                            structure[index]=new BuildingPlacement{x=cell.x,y=cell.y,piece=windowPiece,rotation=bay.wall.vertical?1:0};
                        }
                        foreach(var wall in d.walls)if(d.OpeningLeader(wall)==bay.wall&&bay.Covers(wall))bayWalls.Add(wall);
                    }
                    foreach(var w in d.walls){
                        if(w.kind==WallKind.Door||bayWalls.Contains(w))continue;
                        var a=A(w);var b=B(w);
                        // Prefer the inside floor for outer walls; use either side for partitions.
                        if(!HasFloor(a)&&HasFloor(b)){var tmp=a;a=b;b=tmp;}
                        bool Can(Vector2Int q)=>In(d,q)&&!protectedCell[Index(d,q)];
                        var cell=Can(a)?a:Can(b)?b:new Vector2Int(-1,-1);
                        if(!In(d,cell))throw new InvalidOperationException("Wall at "+w.Start+" conflicts with a door/access cell on the 1m grid.");
                        int i=Index(d,cell);
                        if(structure[i]==null)structure[i]=new BuildingPlacement{x=cell.x,y=cell.y,piece=w.kind==WallKind.Window?windowPiece:w.exterior?wallPiece:innerWallPiece,rotation=w.vertical?1:0};
                    }
                    foreach(var p in structure)if(p!=null)Add(new Vector2Int(p.x,p.y),p.piece,p.rotation);
                    for(int i=0;i<count;i++)if(protectedCell[i]&&blocked[i])throw new InvalidOperationException("A prop or wall blocks a door/access cell at "+new Vector2Int(i%d.width,i/d.width));
                    // Every solid edge must have a blocked adjacent cell; no hidden wall crossing.
                    foreach(var w in d.walls)if(w.kind!=WallKind.Door){
                        var a=A(w);var b=B(w);
                        if(!(In(d,a)&&blocked[Index(d,a)]||In(d,b)&&blocked[Index(d,b)]))throw new InvalidOperationException("Unrepresented wall at "+w.Start);
                    }
                }
                // Ground material is deliberately not part of the navigation hash.
                var groundMaterials=new Dictionary<Vector2Int,Material>();
                if(d.plotItems!=null)foreach(var item in d.plotItems)if(item!=null&&item.piece!=null&&item.piece.layer==BuildingLayer.Ground)groundMaterials[new Vector2Int(item.x,item.y)]=item.material;
                foreach(var p in t.placements)if(p.piece.layer==BuildingLayer.Ground){groundMaterials.TryGetValue(new Vector2Int(p.x,p.y),out var m);p.groundMaterial=m;}
                // Disabled templates can still be published; validate with a temporary positive weight.
                int weight=t.placementWeight;t.placementWeight=Mathf.Max(1,weight);
                bool valid=DesignerPlotPacker.IsSpawnable(t);t.placementWeight=weight;
                if(!valid)throw new InvalidOperationException("Logical layout is not reachable on the existing 1m grid. Check walls, door, road access, furniture and narrow rooms; the previous published template is unchanged.");
                t.visualWallHeight=d.wallHeight;t.visualRoofMaterial=d.roofMaterial;return t;
            }catch{Object.DestroyImmediate(t);throw;}
        }

        internal static bool PartyEdge(WorkshopDesign d,int x,int y){
            if(x<0||x>=d.width)return d.FindWall(x<0?0:d.width,Mathf.Clamp(y,0,d.depth-1),true)?.partyWall==true;
            if(y<0||y>=d.depth)return d.FindWall(x,y<0?0:d.depth,false)?.partyWall==true;
            return false;
        }
        internal static string PublicationPath(WorkshopDesign d){
            if(d.worldTemplate)return AssetDatabase.GetAssetPath(d.worldTemplate);
            string guid=AssetDatabase.AssetPathToGUID(AssetDatabase.GetAssetPath(d));
            return string.IsNullOrEmpty(guid)?null:ExportFolder+"/"+guid+".asset";
        }
        internal static BuildingTemplate FindPublication(WorkshopDesign d){
            var path=PublicationPath(d);return string.IsNullOrEmpty(path)?null:AssetDatabase.LoadAssetAtPath<BuildingTemplate>(path);
        }
        internal static BuildingTemplate Publish(WorkshopDesign d,GameObject bakedPrefab=null)
        {
            var prefab=bakedPrefab?bakedPrefab:d.lastBakedPrefab;
            if(!PrefabMatches(d,prefab))throw new InvalidOperationException("Bake a prefab matching this plot and entrance first.");
            var draft=CreateDraft(d);draft.visualPrefab=prefab;
            try{
                var target=d.worldTemplate;
                if(target==null){
                    string guid=AssetDatabase.AssetPathToGUID(AssetDatabase.GetAssetPath(d));
                    if(string.IsNullOrEmpty(guid))throw new InvalidOperationException("Save the design asset before publishing.");
                    WorkshopAssets.Folder(ExportFolder);
                    string path=ExportFolder+"/"+guid+".asset";
                    target=AssetDatabase.LoadAssetAtPath<BuildingTemplate>(path);
                    if(target==null){if(AssetDatabase.LoadMainAssetAtPath(path)!=null)throw new InvalidOperationException("Export path occupied: "+path);AssetDatabase.CreateAsset(draft,path);target=draft;draft=null;}
                }
                foreach(var guid in AssetDatabase.FindAssets("t:WorkshopDesign")){
                    var other=AssetDatabase.LoadAssetAtPath<WorkshopDesign>(AssetDatabase.GUIDToAssetPath(guid));
                    if(other&&other!=d&&other.worldTemplate==target)
                        throw new InvalidOperationException("This world template belongs to another Workshop design. Use Save as new to create an independent building.");
                }
                if(draft!=null){Undo.RecordObject(target,"Publish Workshop layout");EditorUtility.CopySerialized(draft,target);EditorUtility.SetDirty(target);}
                Undo.RecordObject(d,"Publish Workshop template");d.worldTemplate=target;d.lastBakedPrefab=prefab;
                if(d.preserveImportedLayout&&d.importedLayoutHash!=Hash(d))d.preserveImportedLayout=false;
                EditorUtility.SetDirty(d);AssetDatabase.SaveAssets();return target;
            }finally{if(draft!=null)Object.DestroyImmediate(draft);}
        }

        internal static BuildingTemplate[] Refresh()
        {
            var paths=new List<string>();
            foreach(string guid in AssetDatabase.FindAssets("t:WorkshopDesign"))paths.Add(AssetDatabase.GUIDToAssetPath(guid));
            paths.Sort(StringComparer.Ordinal);
            foreach(var path in paths){
                var d=AssetDatabase.LoadAssetAtPath<WorkshopDesign>(path);
                if(d==null||d.lastBakedPrefab==null)continue;
                if(d.worldTemplate!=null){
                    if(d.worldTemplate.visualPrefab!=d.lastBakedPrefab)
                        Debug.LogWarning("Stale publication for "+path+". Keeping previous template until Bake / Publish succeeds.",d);
                    continue;
                }
                try{
                    string starterFolder=WorkshopAssets.Root+"/StarterDesigns/";
                    if(path.StartsWith(starterFolder,StringComparison.Ordinal)){
                        if(!path.StartsWith(WorkshopStarterLibrary.PlanningFolder+"/",StringComparison.Ordinal))continue;
                        string stem=Path.GetFileNameWithoutExtension(path);string legacyPath=Guid.TryParseExact(stem,"N",out _)?AssetDatabase.GUIDToAssetPath(stem):null;
                        var legacy=string.IsNullOrEmpty(legacyPath)?null:AssetDatabase.LoadAssetAtPath<BuildingTemplate>(legacyPath);
                        if(legacy==null)legacy=WorkshopStarterLibrary.FindTemplateForName(Path.GetFileNameWithoutExtension(path));
                        if(AdoptStarter(d,legacy))continue;
                        if(legacy!=null){Debug.LogWarning("Aftermath: unable to safely link starter "+d.name+"; use Workshop Bake to publish it explicitly.");continue;}
                    }
                    Publish(d);
                }catch(Exception ex){Debug.LogWarning("Aftermath: skipping unpublishable Workshop design "+d.name+": "+ex.Message);}
            }
            // Preserve original deterministic library ordering. No duplicate exported
            // starter templates, and no old sprite prefab enters the normal library.
            paths.Clear();foreach(string guid in AssetDatabase.FindAssets("t:BuildingTemplate"))paths.Add(AssetDatabase.GUIDToAssetPath(guid));
            paths.Sort(StringComparer.Ordinal);var list=new List<BuildingTemplate>();
            foreach(var path in paths){var t=AssetDatabase.LoadAssetAtPath<BuildingTemplate>(path);
                if(t==null||StarterBuildings.Retired(t)||t.placementWeight<=0)continue;
                if(!UrbanBuildingVisuals.ValidPrefab(t))Debug.LogWarning("Invalid visual prefab or entrance: "+path,t);
                else if(!DesignerPlotPacker.IsSpawnable(t))Debug.LogWarning("Invalid logical layout or access: "+path,t);
                else list.Add(t);}
            AssetDatabase.SaveAssets();return list.ToArray();
        }
    }
}
