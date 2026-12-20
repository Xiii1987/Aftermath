using UnityEngine;
using UnityEngine.Tilemaps;
using System.Collections.Generic;
using Object=UnityEngine.Object;
namespace Aftermath.Prototype
{
    // Terrain tilemaps plus road meshes. Roof is above actors, floors under partial walls.
    public sealed class UrbanTileView
    {
        readonly Town town;readonly UrbanTilePalette palette;readonly UrbanSurfaceLibrary library;readonly UrbanSurfaceTiles textureTiles;
        readonly Tilemap ground,surfaces,floors,walls,props,roofs,plotLines;
        readonly UrbanBuildingVisuals models;Tilemap logical;
        public int ModelCount=>models.Count;
        public bool HasModel(int plotId)=>models.HasModel(plotId);
        readonly Color32[] groundColors=new Color32[UrbanChunk.Count],floorColors=new Color32[UrbanChunk.Count],roofColors=new Color32[UrbanChunk.Count];
        public GameObject Root {get;}
        public UrbanRoadVisuals.MarkingStats Markings {get;}
        public UrbanGroundDecorations.Stats Decorations {get;}
        public UrbanTileView(Town town,Transform parent,UrbanTilePalette palette,bool showRoofs,bool showPlots,UrbanSurfaceLibrary library,List<Object> owned,float viewYaw=AftermathCamera.DefaultYaw,float viewPitch=AftermathCamera.DefaultPitch,bool showLogical=false){this.town=town;this.palette=palette;this.library=library;textureTiles=new UrbanSurfaceTiles(palette.solid,owned);Root=new GameObject("Urban Grid ("+UrbanChunk.Size+" x "+UrbanChunk.Size+")");Root.transform.SetParent(parent,false);Root.transform.localRotation=WorldPlane.GridRotation;Root.AddComponent<Grid>();ground=Layer("00 Ground",-20);using(UrbanGenerationProfile.Measure("Road and pavement visuals"))Markings=UrbanRoadVisuals.Build(town.Geometry,library,Root.transform,palette.material,owned,viewYaw);using(UrbanGenerationProfile.Measure("Ground details and transitions"))Decorations=UrbanGroundDecorations.Build(town.Geometry,library,Root.transform,owned,viewYaw,viewPitch);UrbanTrees.Build(town.Geometry,Root.transform);town.Geometry.roadGeometry?.ReleaseVisualSamples();surfaces=Layer("07 Plot surfaces",-15);surfaces.transform.localPosition=ground.transform.localPosition;BindTerrainWeather(owned);floors=Layer("03 Structures - Floors",4);walls=Layer("04 Structures - Walls",5);props=Layer("05 Objects",6);plotLines=Layer("Plot boundaries (debug)",7);roofs=Layer("07 Structures - Roofs",20);
            var geo=town.Geometry;using(UrbanGenerationProfile.Measure("Instantiate 3D building prefabs"))models=new UrbanBuildingVisuals(geo,Root.transform,owned);var g=new TileBase[UrbanChunk.Count];var s=new TileBase[g.Length];var f=new TileBase[g.Length];var w=new TileBase[g.Length];var roof=new TileBase[g.Length];var lines=new TileBase[g.Length];var objects=new TileBase[g.Length];
            using(UrbanGenerationProfile.Measure("Prepare Tilemap arrays"))for(int i=0;i<g.Length;i++){g[i]=textureTiles.TileAt(library==null?null:library.grass,town.seed,i%Town.Width,i/Town.Width);if(geo.surface[i]!=UrbanSurface.None&&geo.surface[i]!=UrbanSurface.Pavement){s[i]=textureTiles.TileAt(PlotSurface(i),town.seed,i%Town.Width,i/Town.Width);g[i]=null;if(geo.authoredGround[i]&&models.HasModel(geo.plotIds[i]))s[i]=null;}if(!models.HasModel(geo.plotIds[i])){if(geo.floor[i])f[i]=palette.solid;if(geo.roof[i])roof[i]=palette.solid;switch(geo.wall[i]){case UrbanWall.Horizontal:case UrbanWall.DoorHorizontal:w[i]=palette.horizontal;break;case UrbanWall.Vertical:case UrbanWall.DoorVertical:w[i]=palette.vertical;break;case UrbanWall.Cross:w[i]=palette.cross;break;}if(geo.wallPieces[i]!=null)w[i]=palette.solid;if(geo.propPieces[i]!=null)objects[i]=palette.solid;}int id=geo.plotIds[i],x=i%Town.Width,y=i/Town.Width;if(id>=0&&(x==0||geo.plotIds[i-1]!=id||y==0||geo.plotIds[i-Town.Width]!=id||x==Town.Width-1||geo.plotIds[i+1]!=id||y==Town.Height-1||geo.plotIds[i+Town.Width]!=id))lines[i]=palette.solid;}
            var bounds=new BoundsInt(0,0,0,Town.Width,Town.Height,1);using(UrbanGenerationProfile.Measure("Upload Tilemap blocks")){ground.SetTilesBlock(bounds,g);surfaces.SetTilesBlock(bounds,s);floors.SetTilesBlock(bounds,f);walls.SetTilesBlock(bounds,w);props.SetTilesBlock(bounds,objects);roofs.SetTilesBlock(bounds,roof);plotLines.SetTilesBlock(bounds,lines);}
            using(UrbanGenerationProfile.Measure("Apply Tilemap colors and transforms"))for(int i=0;i<g.Length;i++){var pos=Pos(i);if(s[i]!=null){Color color;switch(geo.surface[i]){case UrbanSurface.Yard:color=new Color(.43f,.44f,.42f);break;case UrbanSurface.Path:color=new Color(.66f,.60f,.48f);break;case UrbanSurface.FrontagePaving:color=new Color(.56f,.55f,.51f);break;default:color=new Color(.36f,.47f,.29f);break;}int plotId=geo.plotIds[i];if(plotId>=0&&geo.surface[i]!=UrbanSurface.Path){float shade=1+((plotId*17%7)-3)*.018f;color.r*=shade;color.g*=shade;color.b*=shade;}if(geo.groundPieces[i]!=null)color=geo.groundPieces[i].placeholderColor;var style=PlotSurface(i);if(textureTiles.HasArtwork(style))color=style.tint;else if(style!=null&&geo.groundPieces[i]==null)color=style.placeholder;surfaces.SetColor(pos,color);}if(w[i]!=null)walls.SetColor(pos,geo.navigation[i]==Tile.Door?new Color(.89f,.69f,.35f):new Color(.17f,.16f,.15f));if(w[i]!=null&&geo.wallPieces[i]!=null)PaintPiece(walls,pos,geo.wallPieces[i],geo.wallRotation[i]);if(objects[i]!=null&&geo.propPieces[i]!=null)PaintPiece(props,pos,geo.propPieces[i],geo.propRotation[i]);if(lines[i]!=null)plotLines.SetColor(pos,new Color(.95f,.82f,.38f,.36f));}
            SetRoofs(showRoofs);SetPlots(showPlots);SetLogical(showLogical);using(UrbanGenerationProfile.Measure("Initial terrain / building tint"))Paint();}
        public UrbanTileView(Town town,Transform baked,UrbanTilePalette palette,UrbanSurfaceLibrary library,List<Object> owned){
            this.town=town;this.palette=palette;this.library=library;textureTiles=new UrbanSurfaceTiles(palette.solid,owned);
            var grid=baked.Find("Urban Grid ("+UrbanChunk.Size+" x "+UrbanChunk.Size+")");
            if(grid==null)throw new System.InvalidOperationException("Baked urban grid is missing; regenerate in World Builder.");
            Root=grid.gameObject;
            Tilemap Bind(string name){var child=grid.Find(name);var map=child==null?null:child.GetComponent<Tilemap>();if(map==null)throw new System.InvalidOperationException("Baked tilemap missing: "+name);return map;}
            ground=Bind("00 Ground");surfaces=Bind("07 Plot surfaces");floors=Bind("03 Structures - Floors");walls=Bind("04 Structures - Walls");props=Bind("05 Objects");plotLines=Bind("Plot boundaries (debug)");roofs=Bind("07 Structures - Roofs");
            BindTerrainWeather(owned);
            models=new UrbanBuildingVisuals(town.Geometry,grid);
            var overlay=grid.Find("Logical navigation (debug)");logical=overlay==null?null:overlay.GetComponent<Tilemap>();
            // Normal Play shows the complete building, irrespective of editor debug overlays.
            SetRoofs(true);SetPlots(false);SetLogical(false);Paint();
        }
        void BindTerrainWeather(List<Object> owned){
            // Persisted palettes can predate Stylise. Ensure open ground participates
            // in weather even when its original palette still uses a legacy shader.
            var shader=Shader.Find("Aftermath/Stylise/Sprite");
            if(!shader||!shader.isSupported)return;
            Material weather=null;
            foreach(var map in new[]{ground,surfaces}){
                var renderer=map.GetComponent<TilemapRenderer>();
                var original=renderer.sharedMaterial;
                if(original&&(original.shader==shader||original.shader.name=="Aftermath/Urban Surface Unlit"))continue;
                if(!weather){
                    weather=new Material(shader){name="Weather-aware terrain material"};
                    if(original&&original.HasProperty("_Color"))weather.SetColor("_Color",original.GetColor("_Color"));
                    owned.Add(weather);
                }
                renderer.sharedMaterial=weather;
            }
        }
        UrbanSurfaceDefinition PlotSurface(int i){var geo=town.Geometry;if(geo.surfaceOverrides[i]!=null)return geo.surfaceOverrides[i];if(library==null)return null;var piece=geo.groundPieces[i];if(piece!=null)return library.ForPiece(piece);switch(geo.surface[i]){case UrbanSurface.Garden:return library.grass;case UrbanSurface.Yard:return library.concrete;case UrbanSurface.Path:case UrbanSurface.FrontagePaving:return library.pavement;default:return null;}}
        static void PaintPiece(Tilemap map,Vector3Int pos,Aftermath.Buildings.BuildingPiece p,int turn){map.SetColor(pos,p.placeholderColor);var size=p.SafeVisualSize;map.SetTransformMatrix(pos,Matrix4x4.TRS(Vector3.zero,Quaternion.Euler(0,0,-90*turn),new Vector3(size.x,size.y,1)));}
        static Vector3Int Pos(int i)=>new Vector3Int(i%Town.Width,i/Town.Width,0);
        Tilemap Layer(string name,int order){var go=new GameObject(name);go.transform.SetParent(Root.transform,false);if(order<0)go.transform.localPosition=new Vector3(0,0,WorldPlane.GroundOverlayLocalZ(order));var map=go.AddComponent<Tilemap>();var renderer=go.AddComponent<TilemapRenderer>();renderer.sortingOrder=order;renderer.sharedMaterial=palette.material;return map;}
        public void SetRoofs(bool show){roofs.GetComponent<TilemapRenderer>().enabled=show;models.SetRoofs(show);}
        public void SetLogical(bool show){
            models.SetVisible(!show);
            if(!show){if(logical!=null)logical.gameObject.SetActive(false);return;}
            if(logical==null){
                logical=Layer("Logical navigation (debug)",8);logical.transform.localPosition=new Vector3(0,0,-.005f);
                var tiles=new TileBase[UrbanChunk.Count];var colors=new Color[tiles.Length];
                for(int i=0;i<tiles.Length;i++){
                    switch(town.tiles[i]){
                        case Tile.Wall:case Tile.Divider:colors[i]=new Color(.83f,.20f,.19f,.88f);break;
                        case Tile.Door:colors[i]=new Color(.98f,.72f,.20f,.88f);break;
                        case Tile.Floor:colors[i]=new Color(.25f,.78f,.42f,.72f);break;
                        case Tile.Road:colors[i]=new Color(.22f,.46f,.70f,.32f);break;
                        case Tile.Pavement:colors[i]=new Color(.65f,.74f,.83f,.32f);break;
                        case Tile.Garden:colors[i]=new Color(.48f,.72f,.30f,.24f);break;
                        default:continue;
                    }tiles[i]=palette.solid;
                }
                logical.SetTilesBlock(new BoundsInt(0,0,0,Town.Width,Town.Height,1),tiles);
                for(int i=0;i<tiles.Length;i++)if(tiles[i]!=null)logical.SetColor(Pos(i),colors[i]);
            }
            if(!logical.gameObject.activeSelf)logical.gameObject.SetActive(true);
        }
        public void SetPlots(bool show)=>plotLines.GetComponent<TilemapRenderer>().enabled=show;
        static void Tint(Tilemap map,int index,Color color,Color32[] cache){Color32 value=color;if(cache[index].Equals(value))return;cache[index]=value;map.SetColor(Pos(index),value);}
        static Color PieceCondition(Color color,BuildingState b){color=Color.Lerp(new Color(.29f,.27f,.24f),color,b.condition);if(b.fire>.01f)color=Color.Lerp(color,new Color(.97f,.33f,.10f),Mathf.Clamp01(.35f+b.fire*.6f));return color;}
        public void Paint(){for(int i=0;i<UrbanChunk.Count;i++){int x=i%Town.Width,y=i/Town.Width;var region=town.regions[Town.RegionAt(x,y)];var grass=library==null?null:library.grass;Color groundColor=textureTiles.HasArtwork(grass)?grass.tint*Color.Lerp(Color.white,new Color(.65f,.76f,.64f,1),region.vegetation):Color.Lerp(grass==null?new Color(.28f,.37f,.25f):grass.placeholder,new Color(.13f,.28f,.14f),region.vegetation);if(town.Geometry.surface[i]==UrbanSurface.None||town.Geometry.surface[i]==UrbanSurface.Pavement)Tint(ground,i,groundColor,groundColors);if(models.HasModel(town.Geometry.plotIds[i]))continue;int id=town.buildingIds[i];if(id<0){if(town.Geometry.roof[i]&&town.Geometry.roofPieces[i]!=null)Tint(roofs,i,town.Geometry.roofPieces[i].placeholderColor,roofColors);continue;}var b=town.buildings[id];Color color=b.colony?new Color(.34f,.53f,.57f):PrototypeView.KindColor(b.kind);color=Color.Lerp(new Color(.29f,.27f,.24f),color,b.condition);if(b.revealed&&b.Total==0&&!b.colony)color*=.77f;if(b.fire>.01f)color=Color.Lerp(color,new Color(.97f,.33f,.10f),Mathf.Clamp01(.35f+b.fire*.6f));if(town.Geometry.floor[i])Tint(floors,i,town.Geometry.floorPieces[i]!=null?PieceCondition(town.Geometry.floorPieces[i].placeholderColor,b):color,floorColors);if(town.Geometry.roof[i])Tint(roofs,i,town.Geometry.roofPieces[i]!=null?PieceCondition(town.Geometry.roofPieces[i].placeholderColor,b):Color.Lerp(new Color(.24f,.26f,.28f),color,.45f),roofColors);}}
    }
}
