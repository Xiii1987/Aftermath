using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using Object=UnityEngine.Object;
namespace Aftermath.BuildingWorkshop.Editor
{
    internal static class WorkshopAssets
    {
        internal const string Root="Assets/Aftermath/BuildingWorkshopData";
        internal static void Folder(string path){if(AssetDatabase.IsValidFolder(path))return;int i=path.LastIndexOf('/');Folder(path.Substring(0,i));AssetDatabase.CreateFolder(path.Substring(0,i),path.Substring(i+1));}
        internal static Material MaterialAsset(string name,Color color){Folder(Root+"/Materials");string path=Root+"/Materials/"+name+".mat";var old=AssetDatabase.LoadAssetAtPath<Material>(path);if(old!=null)return old;
            var shader=Shader.Find("Aftermath/Stylise/World")??Shader.Find("Universal Render Pipeline/Unlit")??Shader.Find("Unlit/Color")??Shader.Find("Standard");if(shader==null)throw new InvalidOperationException("No supported default material shader found.");var m=new Material(shader){name=name};if(m.HasProperty("_BaseColor"))m.SetColor("_BaseColor",color);if(m.HasProperty("_Color"))m.SetColor("_Color",color);AssetDatabase.CreateAsset(m,path);return m;}
        // One persistent checker for all new wall faces. Wall UV0 repeats over
        // 1 x 2.5 metres, so 4 x 10 checks are physically square (25 cm).
        internal static Material WallUVChecker(){
            const string name="Workshop UV Checker";
            string folder=Root+"/Materials",texturePath=folder+"/"+name+".asset";
            Folder(folder);
            var texture=AssetDatabase.LoadAssetAtPath<Texture2D>(texturePath);
            if(texture==null){
                texture=new Texture2D(256,640,TextureFormat.RGBA32,true){name=name,wrapMode=TextureWrapMode.Repeat,filterMode=FilterMode.Trilinear,anisoLevel=4};
                var pixels=new Color32[256*640];
                var light=new Color32(225,225,225,255);var dark=new Color32(40,40,40,255);
                for(int y=0;y<640;y++)for(int x=0;x<256;x++)pixels[y*256+x]=((x/64+y/64)&1)==0?light:dark;
                texture.SetPixels32(pixels);texture.Apply(true,false);
                AssetDatabase.CreateAsset(texture,texturePath);
            }
            string materialPath=folder+"/"+name+".mat";
            var mat=AssetDatabase.LoadAssetAtPath<Material>(materialPath);
            bool changed=false;
            if(mat==null||(!mat.HasProperty("_BaseMap")&&!mat.HasProperty("_MainTex"))){
                var shader=Shader.Find("Aftermath/Stylise/World")??Shader.Find("Universal Render Pipeline/Unlit")??Shader.Find("Unlit/Texture")??Shader.Find("Standard");
                if(shader==null)throw new InvalidOperationException("No texture-capable checker shader found.");
                if(mat==null){mat=new Material(shader){name=name};AssetDatabase.CreateAsset(mat,materialPath);}
                else mat.shader=shader;
                if(mat.HasProperty("_BaseColor"))mat.SetColor("_BaseColor",Color.white);
                if(mat.HasProperty("_Color"))mat.SetColor("_Color",Color.white);
                changed=true;
            }
            string prop=mat.HasProperty("_BaseMap")?"_BaseMap":"_MainTex";
            if(mat.GetTexture(prop)!=texture){
                mat.SetTexture(prop,texture);mat.SetTextureScale(prop,Vector2.one);mat.SetTextureOffset(prop,Vector2.zero);changed=true;
            }
            if(changed){EditorUtility.SetDirty(mat);AssetDatabase.SaveAssets();}
            return mat;
        }
        internal static bool IsLegacyWallPlaceholder(Material material){
            if(material==null)return true;
            string path=AssetDatabase.GetAssetPath(material);
            return path==Root+"/Materials/Brick placeholder.mat"||path==Root+"/Materials/Plaster placeholder.mat";
        }
        internal static int ReplaceLegacyWallPlaceholders(WorkshopDesign d,Material checker){
            int count=0;
            for(int level=0;level<d.StoreyCount;level++){
                var data=d.Snapshot(level);if(data?.walls==null)continue;
                foreach(var wall in data.walls){
                    if(wall==null)continue;
                    if(IsLegacyWallPlaceholder(wall.faceA)){wall.faceA=checker;count++;}
                    if(IsLegacyWallPlaceholder(wall.faceB)){wall.faceB=checker;count++;}
                }
            }
            return count;
        }
        internal static Material GenericCap()=>MaterialAsset("Workshop neutral grey cap",new Color(.48f,.48f,.48f));
        internal static void Defaults(WorkshopDesign d){d.brick=MaterialAsset("Brick placeholder",new Color(.50f,.26f,.17f));d.plaster=MaterialAsset("Plaster placeholder",new Color(.79f,.76f,.65f));d.cap=GenericCap();d.floor=MaterialAsset("Floor placeholder",new Color(.63f,.48f,.32f));d.frame=MaterialAsset("Frame placeholder",new Color(.85f,.82f,.72f));d.door=MaterialAsset("Door placeholder",new Color(.30f,.38f,.27f));d.glass=MaterialAsset("Glass placeholder",new Color(.37f,.60f,.67f));d.paintPalette=new List<Material>{d.brick,d.plaster,d.cap,d.floor,d.frame,d.door,d.glass,MaterialAsset("Kitchen placeholder",new Color(.57f,.68f,.67f)),MaterialAsset("Carpet placeholder",new Color(.42f,.47f,.32f))};AssetDatabase.SaveAssets();}
        internal static string Validate(WorkshopDesign d,bool allowInvalidBay=false){
            if(d==null)return "No design.";
            var maskCells=new HashSet<Vector2Int>();if(d.surfaceMask!=null)foreach(var cell in d.surfaceMask){if(cell==null||!Aftermath.Buildings.BuildingSurfaceMaskCell.Contains(cell.x,cell.y,d.width,d.depth)||!maskCells.Add(new Vector2Int(cell.x,cell.y)))return "Invalid or duplicate external surface mask cell."; }
            int previous=d.activeStorey;
            try{
                for(int i=0;i<d.StoreyCount;i++){
                    d.activeStorey=i;
                    if(i>0&&d.upperStoreys[i-1]==null)return "Missing upper storey.";
                    var error=ValidateLevel(d,allowInvalidBay);if(error!=null)return (i==0?"":"Storey "+i+": ")+error;
                    if(i>0){
                        foreach(var cell in d.floors)if(!d.ContainsCell(i-1,cell.x,cell.y))return "Upper footprint extends beyond the floor below.";
                        foreach(var w in d.walls)if(!d.SupportsEdge(i,w.x,w.y,w.vertical))return "Upper wall has no supporting footprint.";
                        if(d.plotItems.Count!=0)return "Upper storeys are exterior only.";
                    }
                    if(!Enum.IsDefined(typeof(WorkshopRoofType),d.RoofType)||!Enum.IsDefined(typeof(WorkshopRoofDirection),d.RoofDirection)||float.IsNaN(d.RoofPitch)||float.IsInfinity(d.RoofPitch)||d.RoofPitch<5||d.RoofPitch>60)return "Invalid roof settings.";
                    var placedRoofs=new List<WorkshopRoofSection>();foreach(var section in d.RoofSections){
                        if(section==null||section.rect.width<1||section.rect.height<1||section.rect.xMin<0||section.rect.yMin<0||section.rect.xMax>d.width||section.rect.yMax>d.depth||!Enum.IsDefined(typeof(WorkshopRoofType),section.type)||!Enum.IsDefined(typeof(WorkshopRoofDirection),section.direction)||float.IsNaN(section.pitch)||section.pitch<5||section.pitch>60)return "Invalid roof section.";
                        foreach(var prior in placedRoofs)if(section.rect.Overlaps(prior.rect)&&!WorkshopRoof.CrossGable(d,section,prior))return "Only perpendicular gables can overlap.";
                        placedRoofs.Add(section);
                    }
                    var cornerPoints=new HashSet<Vector2Int>();foreach(var corner in d.CornerOverrides){
                        if(corner==null||corner.point.x<0||corner.point.y<0||corner.point.x>d.width||corner.point.y>d.depth||!cornerPoints.Add(corner.point)||!Enum.IsDefined(typeof(WorkshopCornerProfile),corner.profile))return "Invalid corner override.";
                        foreach(float v in new[]{corner.width,corner.projection,corner.startHeight,corner.endHeight,corner.segmentHeight,corner.mortarGap})if(float.IsNaN(v)||float.IsInfinity(v))return "Invalid corner dimensions.";
                    }
                }return WorkshopBoundaryModels.Validate(d,d.boundaries,d.width,d.depth);
            }finally{d.activeStorey=previous;}
        }
        static string ValidateLevel(WorkshopDesign d,bool allowInvalidBay){if(d.width<1||d.width>40||d.depth<1||d.depth>40)return "Plot size must be 1–40 metres.";if(d.wallHeight<.5f||d.wallHeight>6||float.IsNaN(d.wallHeight))return "Wall height must be 0.5–6 metres.";
            foreach(float value in new[]{d.exteriorThickness,d.interiorThickness,d.doorWidth,d.doorHeight,d.windowWidth,d.windowHeight,d.windowSill})if(float.IsNaN(value)||float.IsInfinity(value)||value<=0)return "Module dimensions must be finite positive numbers.";
            if(d.walls==null||d.floors==null||d.anchors==null)return "Missing design lists.";var edges=new HashSet<Vector3Int>();var cells=new HashSet<Vector2Int>();foreach(var w in d.walls){if(w==null||!d.ValidEdge(w.x,w.y,w.vertical)||!edges.Add(new Vector3Int(w.x,w.y,w.vertical?1:0))||!Enum.IsDefined(typeof(WallKind),w.kind))return "Invalid or duplicate wall edge.";if(w.partyWall&&(!w.exterior||w.kind!=WallKind.Solid||w.insertPrefab!=null))return "Party walls must be solid exterior walls without inserts.";if(w.insertPrefab!=null&&!PrefabUtility.IsPartOfPrefabAsset(w.insertPrefab))return "Door/window inserts must be prefab assets.";}
            foreach(var f in d.floors)if(f==null||f.x<0||f.y<0||f.x>=d.width||f.y>=d.depth||!cells.Add(new Vector2Int(f.x,f.y)))return "Invalid or duplicate floor cell.";
            foreach(var a in d.anchors){if(a==null||d.FindWall(a.x,a.y,a.vertical)==null)return "An attachment has no supporting wall.";if(a.prefab!=null&&!PrefabUtility.IsPartOfPrefabAsset(a.prefab))return "Attachments must be prefab assets.";}
            if(d.hasEntrance){var w=d.FindWall(d.entranceX,d.entranceY,d.entranceVertical);if(w==null||w.kind!=WallKind.Door)return "Entrance must reference a door.";}
            var openingError=WorkshopOpenings.Validate(d,allowInvalidBay);if(openingError!=null)return openingError;
            var items=new HashSet<Vector3Int>();if(d.plotItems!=null)foreach(var p in d.plotItems){
                if(p==null||p.piece==null||p.x<0||p.y<0||p.x>=d.width||p.y>=d.depth)return "Invalid logical plot item.";
                var layer=p.piece.layer;if(layer!=Aftermath.Buildings.BuildingLayer.Ground&&layer!=Aftermath.Buildings.BuildingLayer.Props)return "Plot items must be ground or props.";
                if(!items.Add(new Vector3Int(p.x,p.y,(int)layer)))return "Duplicate logical plot item.";
                var wrapper=p.prefab?p.prefab.GetComponent<PropInstance>():null;
                if(wrapper&&wrapper.definition){
                    foreach(var extra in wrapper.definition.extraCells){
                        var q=new Vector2Int(p.x,p.y)+PropDefinition.Turn(extra,p.rotation);
                        if(q.x<0||q.y<0||q.x>=d.width||q.y>=d.depth)return "Furniture footprint outside plot at "+q;
                        if(!items.Add(new Vector3Int(q.x,q.y,(int)layer)))return "Overlapping furniture at "+q;
                    }
                }
                if(p.prefab!=null&&(layer!=Aftermath.Buildings.BuildingLayer.Props||!PrefabUtility.IsPartOfPrefabAsset(p.prefab)))return "Prop visuals must be prefab assets.";
            }
            if(d.roofExcluded!=null)foreach(var p in d.roofExcluded)if(p.x<0||p.y<0||p.x>=d.width||p.y>=d.depth)return "Roof exclusion outside plot.";
            return null;}
        internal static WorkshopDesign Save(WorkshopDesign draft,WorkshopDesign existing){var error=Validate(draft);if(error!=null)throw new InvalidOperationException(error);if(existing==null){Folder(Root+"/Designs");string path=EditorUtility.SaveFilePanelInProject("Save editable building",Safe(draft.buildingName),"asset","Save the editable floor plan",Root+"/Designs");if(string.IsNullOrEmpty(path))return null;if(AssetDatabase.LoadMainAssetAtPath(path)!=null||System.IO.File.Exists(path))throw new InvalidOperationException("Choose a new design filename, or load the existing design first.");existing=Object.Instantiate(draft);existing.hideFlags=HideFlags.None;existing.worldTemplate=null;existing.lastBakedPrefab=null;existing.preserveImportedLayout=false;existing.importedLayoutHash=0;AssetDatabase.CreateAsset(existing,path);}else{Undo.RecordObject(existing,"Save workshop design");EditorUtility.CopySerialized(draft,existing);existing.hideFlags=HideFlags.None;EditorUtility.SetDirty(existing);}AssetDatabase.SaveAssets();return existing;}
        static string Safe(string s){s=(s??"Building").Trim();foreach(char c in System.IO.Path.GetInvalidFileNameChars())s=s.Replace(c,'_');foreach(char c in "<>:\"/\\|?*")s=s.Replace(c,'_');s=s.Trim('.',' ');return string.IsNullOrEmpty(s)?"Building":s.Length>70?s.Substring(0,70):s;}
        static GameObject Child(Scene scene,Transform parent,string name){var go=new GameObject(name);SceneManager.MoveGameObjectToScene(go,scene);go.transform.SetParent(parent,false);return go;}
        static void SetPart(GameObject go,WorkshopGeometry.Part p,Mesh saved){go.AddComponent<MeshFilter>().sharedMesh=saved;go.AddComponent<MeshRenderer>().sharedMaterials=p.materials;go.transform.localPosition=p.matrix.GetColumn(3);go.transform.localRotation=p.matrix.rotation;}
        internal static GameObject Bake(WorkshopDesign d,bool collider,string destination=null,Action<GameObject> publish=null){
            int previous=d.activeStorey;d.activeStorey=0;
            try{return BakeGround(d,destination,publish);}finally{d.activeStorey=previous;}
        }
        static void BakeAttachments(WorkshopDesign d,Scene scene,Transform parent,List<WorkshopBuilding.Attachment> records){
            foreach(var a in d.anchors){
                var point=Child(scene,parent,string.IsNullOrWhiteSpace(a.label)?"Attachment":a.label).transform;
                point.localPosition=WorkshopGeometry.AttachmentPosition(d,a);point.localRotation=WorkshopGeometry.AttachmentRotation(d,a);
                if(a.prefab!=null){
                    var obj=PrefabUtility.InstantiatePrefab(a.prefab,scene) as GameObject;if(obj==null)throw new InvalidOperationException("Unable to instantiate attachment.");
                    obj.transform.SetParent(point,false);obj.transform.localPosition=Vector3.zero;obj.transform.localRotation=Quaternion.identity;
                    obj.transform.localScale=Vector3.Scale(obj.transform.localScale,WorkshopGeometry.SafeScale(a.scale));
                }
                records?.Add(new WorkshopBuilding.Attachment{label=a.label,type=a.type,point=point});
            }
        }
        static void BindDoor(WorkshopBuilding building,WorkshopWall wall,Renderer target,int slot,Material original){
            if(wall.kind!=WallKind.Door||!original||(!(wall.doorColours?.Count>0)&&!(wall.doorTints?.Count>0)))return;
            var choices=new List<Material>{original};
            foreach(var option in wall.doorColours??new List<Material>())
                if(option&&option.shader==original.shader&&!choices.Contains(option))choices.Add(option);
            var tints=new List<Color>();
            foreach(var material in choices)tints.Add(Color.white);
            if(wall.doorTints!=null)foreach(var tint in wall.doorTints){choices.Add(original);tints.Add(tint);}
            if(choices.Count>1)building.paletteBindings.Add(new WorkshopBuilding.PaletteBinding{
                target=target,slot=slot,choices=choices.ToArray(),tints=tints.ToArray()});
        }
        static void BakeCustomOpening(Scene scene,Transform parent,WorkshopGeometry.Custom p,WorkshopDesign design,WorkshopBuilding meta){
            var point=Child(scene,parent,p.name).transform;
            point.localPosition=p.position;point.localRotation=p.rotation;point.localScale=new Vector3(1,1,p.depthScale);
            var obj=PrefabUtility.InstantiatePrefab(p.prefab,scene) as GameObject;
            if(obj==null)throw new InvalidOperationException("Unable to instantiate "+p.prefab.name);
            obj.transform.SetParent(point,false);obj.transform.localPosition=Vector3.zero;
            obj.transform.localRotation=Quaternion.Euler(p.wall.openingRotation);obj.transform.localScale=p.prefab.transform.localScale;
            var lead=WorkshopShopfront.Leader(design,p.wall);
            var renderers=obj.GetComponentsInChildren<MeshRenderer>(true);
            for(int i=0;i<renderers.Length;i++){
                var mats=renderers[i].sharedMaterials;
                for(int slot=0;slot<mats.Length;slot++)mats[slot]=WorkshopGeometry.OpeningPaintMaterial(p.wall,i,slot,mats[slot]);
                renderers[i].sharedMaterials=mats;
                if(!(lead?.shop?.palettes?.Count>0)&&p.wall.doorColourRenderer==i&&
                    p.wall.doorColourSlot>=0&&p.wall.doorColourSlot<mats.Length)
                    BindDoor(meta,p.wall,renderers[i],p.wall.doorColourSlot,mats[p.wall.doorColourSlot]);
                if(lead?.shop?.palettes?.Count>0){
                    int bay=p.wall.vertical?p.wall.y-lead.y:p.wall.x-lead.x;
                    for(int slot=0;slot<mats.Length;slot++){
                        int index=slot,renderer=i;
                        meta.Bind(renderers[i],slot,mats[slot],lead.shop,
                            palette=>palette.Opening(bay,renderer,index,mats[index]));
                    }
                }
            }
        }
        static GameObject BakeGround(WorkshopDesign d,string destination,Action<GameObject> publish){
            string error=Validate(d);if(error!=null)throw new InvalidOperationException(error);
            if(d.walls.Count+d.floors.Count==0)throw new InvalidOperationException("Draw at least one wall or floor before baking.");
            destination=destination??Root+"/Prefabs";Folder(destination);
            using(var files=new WorkshopBakeFiles(d,destination,Safe(d.buildingName),publish!=null)){
            Scene scene=EditorSceneManager.NewPreviewScene();GameObject root=null;
            var generated=new List<MeshFilter>();var temporaryMeshes=new List<Mesh>();
            try{using(var geo=WorkshopGeometry.Build(d,d.plaster)){
                root=new GameObject(d.buildingName);SceneManager.MoveGameObjectToScene(root,scene);var meta=root.AddComponent<WorkshopBuilding>();meta.plotSize=new Vector2Int(d.width,d.depth);meta.geometryVersion=WorkshopGeometry.GeometryVersion;
                void Stage(Transform parent,WorkshopGeometry.Part part,string name){
                    var mesh=Object.Instantiate(part.mesh);mesh.name=name;temporaryMeshes.Add(mesh);
                    var child=Child(scene,parent,name);SetPart(child,part,mesh);
                    if(part.slots!=null)for(int i=0;i<part.slots.Length;i++){
                        var key=part.slots[i];
                        if(key.lead==null)continue;
                        var original=part.materials[i];
                        if(key.role==-1){BindDoor(meta,key.lead,child.GetComponent<MeshRenderer>(),i,original);continue;}
                        meta.Bind(child.GetComponent<MeshRenderer>(),i,original,key.lead.shop,
                            palette=>key.Resolve(palette,original));
                    }
                    generated.Add(child.GetComponent<MeshFilter>());
                }
                Stage(root.transform,geo.shell,"Static shell");
                if(geo.ground!=null&&geo.ground.mesh.vertexCount>0)Stage(root.transform,geo.ground,"Authored ground");
                var inserts=Child(scene,root.transform,"Doors and windows");
                foreach(var part in geo.inserts)Stage(inserts.transform,part,part.name);
                foreach(var p in geo.customs)BakeCustomOpening(scene,inserts.transform,p,d,meta);
                var propCells=new List<Vector2Int>();
                if(d.plotItems!=null)foreach(var p in d.plotItems){
                    if(p.piece.layer!=Aftermath.Buildings.BuildingLayer.Props||p.prefab==null)continue;
                    var obj=PrefabUtility.InstantiatePrefab(p.prefab,scene) as GameObject;if(obj==null)throw new InvalidOperationException("Unable to instantiate prop "+p.prefab.name);
                    obj.transform.SetParent(root.transform,false);obj.transform.localPosition=WorkshopGeometry.PropPosition(p);
                    obj.transform.localRotation=WorkshopGeometry.PropRotation(p);obj.transform.localScale=Vector3.Scale(obj.transform.localScale,WorkshopGeometry.SafeScale(p.visualScale));
                    var origin=new Vector2Int(p.x,p.y);
                    propCells.Add(origin);
                    var link=p.prefab.GetComponent<PropInstance>();
                    if(link&&link.definition)foreach(var cell in link.definition.extraCells)
                        propCells.Add(origin+PropDefinition.Turn(cell,p.rotation));
                }
                meta.visualPropCells=propCells.ToArray();
                WorkshopBoundaryModels.Bake(d,scene,root.transform,meta);
                meta.storeyHeight=d.wallHeight;meta.storeys=new WorkshopStorey[d.StoreyCount];
                for(int level=0;level<d.StoreyCount;level++)meta.storeys[level]=d.Snapshot(level);
                // The runtime's existing roof toggle also hides decorative upper floors.
                // All geometry is generated once here, never by the World Builder.
                var exterior=Child(scene,root.transform,"Upper storeys and roofs");meta.roof=exterior;
                void PersistPart(Transform parent,WorkshopGeometry.Part part){
                    if(part==null||part.mesh==null||part.mesh.vertexCount==0)return;
                    Stage(parent,part,part.name);
                }
                try{
                    for(int level=0;level<d.StoreyCount;level++){
                        d.activeStorey=level;
                        var storey=Child(scene,exterior.transform,level==0?"Ground roof":"Storey "+level);
                        storey.transform.localPosition=Vector3.back*(level*d.wallHeight);
                        if(level>0){
                            using(var upper=WorkshopGeometry.Build(d,d.plaster)){
                                PersistPart(storey.transform,upper.shell);
                                foreach(var part in upper.inserts)PersistPart(storey.transform,part);
                                foreach(var custom in upper.customs)BakeCustomOpening(scene,storey.transform,custom,d,meta);
                            }
                        }
                        WorkshopGeometry.BakeSigns(d,level==0?root.transform:storey.transform);
                        if(level>0)BakeAttachments(d,scene,storey.transform,null);
                        using(var roof=WorkshopRoof.Build(d,level))PersistPart(storey.transform,roof);
                    }
                }finally{d.activeStorey=0;}
                var anchors=Child(scene,root.transform,"Anchors");var records=new List<WorkshopBuilding.Attachment>();BakeAttachments(d,scene,anchors.transform,records);
                foreach(var w in d.walls)if(w.kind!=WallKind.Solid&&w.openingOffset==0){var point=Child(scene,anchors.transform,w.kind+" socket "+w.x+"_"+w.y+(w.vertical?"_V":"_H")).transform;WorkshopGeometry.Opening(d,w,0,d.Span(w),out float l,out float r,out float low,out _);point.localPosition=WorkshopGeometry.FittedPoint(d,w,(l+r)*.5f,0,low);point.localRotation=WorkshopGeometry.Orientation(w,WallFace.A);records.Add(new WorkshopBuilding.Attachment{label=point.name,type=w.kind.ToString(),point=point});}
                meta.attachments=records.ToArray();if(d.hasEntrance){var w=d.FindWall(d.entranceX,d.entranceY,d.entranceVertical);var point=Child(scene,anchors.transform,"Road entrance").transform;point.localPosition=WorkshopGeometry.FittedPoint(d,w,.5f,(d.entranceOutside==WallFace.A?1:-1)*d.Thickness(w)*.5f,0);point.localRotation=WorkshopGeometry.Orientation(w,d.entranceOutside);meta.entrance=point;}
                // Imported visual models may carry colliders. Keep their existing components disabled.
                foreach(var c in root.GetComponentsInChildren<Collider>(true))c.enabled=false;
                foreach(var c in root.GetComponentsInChildren<Collider2D>(true))c.enabled=false;
                return files.Save(root,generated,publish);
            }}finally{
                if(root!=null)Object.DestroyImmediate(root);
                foreach(var mesh in temporaryMeshes)if(mesh&&!AssetDatabase.Contains(mesh))Object.DestroyImmediate(mesh);
                EditorSceneManager.ClosePreviewScene(scene);
            }}
        }
    }
}
