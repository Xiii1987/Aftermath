using System;
using UnityEngine;
namespace Aftermath.Prototype
{
    // Static layout only. Simulation state is reconstructed separately on each Play.
    public sealed class UrbanBakedChunk : ScriptableObject
    {
        public const int Version=1;
        public int version=Version,seed,layoutHash;
        public UrbanTilePalette palette;
        public UrbanSurfaceLibrary surfaceLibrary;
        [SerializeField] Tile[] navigation;
        [SerializeField] byte[] boundaryEdges;
        [SerializeField] UrbanSurface[] surface;
        [SerializeField] UrbanSurfaceDefinition[] surfaceOverrides;
        [SerializeField] bool[] floor;
        [SerializeField] bool[] roof;
        [SerializeField] UrbanWall[] wall;
        [SerializeField] bool[] authoredGround;
        [SerializeField] Aftermath.Buildings.BuildingPiece[] groundPieces;
        [SerializeField] Aftermath.Buildings.BuildingPiece[] floorPieces;
        [SerializeField] Aftermath.Buildings.BuildingPiece[] wallPieces;
        [SerializeField] Aftermath.Buildings.BuildingPiece[] propPieces;
        [SerializeField] Aftermath.Buildings.BuildingPiece[] roofPieces;
        [SerializeField] byte[] wallRotation;
        [SerializeField] byte[] propRotation;
        [SerializeField] int[] plotIds;
        [SerializeField] int[] buildingIds;
        [SerializeField] bool[] roadOverlap;
        [SerializeField] UrbanPlot[] plots;
        [SerializeField] UrbanRoad[] roads;
        [SerializeField] UrbanTreePlacement[] trees;
        public static UrbanBakedChunk Capture(UrbanChunk source,UrbanWorldProfile profile){
            var data=CreateInstance<UrbanBakedChunk>();data.seed=source.seed;data.layoutHash=source.LayoutHash();data.palette=profile.palette;data.surfaceLibrary=profile.surfaceLibrary;
            data.navigation=(Tile[])source.navigation.Clone();
            data.boundaryEdges=(byte[])source.boundaryEdges.Clone();
            data.surface=(UrbanSurface[])source.surface.Clone();
            data.surfaceOverrides=(UrbanSurfaceDefinition[])source.surfaceOverrides.Clone();
            data.floor=(bool[])source.floor.Clone();
            data.roof=(bool[])source.roof.Clone();
            data.wall=(UrbanWall[])source.wall.Clone();
            data.authoredGround=(bool[])source.authoredGround.Clone();
            data.groundPieces=(Aftermath.Buildings.BuildingPiece[])source.groundPieces.Clone();
            data.floorPieces=(Aftermath.Buildings.BuildingPiece[])source.floorPieces.Clone();
            data.wallPieces=(Aftermath.Buildings.BuildingPiece[])source.wallPieces.Clone();
            data.propPieces=(Aftermath.Buildings.BuildingPiece[])source.propPieces.Clone();
            data.roofPieces=(Aftermath.Buildings.BuildingPiece[])source.roofPieces.Clone();
            data.wallRotation=(byte[])source.wallRotation.Clone();
            data.propRotation=(byte[])source.propRotation.Clone();
            data.plotIds=(int[])source.plotIds.Clone();
            data.buildingIds=(int[])source.buildingIds.Clone();
            data.roadOverlap=(bool[])source.roadOverlap.Clone();
            data.trees=source.trees.ToArray();data.plots=source.plots.ToArray();data.roads=source.roads.ToArray();return data;
        }
        static void Copy<T>(T[] source,T[] dest){if(source==null||source.Length!=dest.Length)throw new InvalidOperationException("Invalid baked chunk array; regenerate in World Builder.");Array.Copy(source,dest,dest.Length);}
        public UrbanChunk Restore(){
            if(version!=Version||plots==null||roads==null)throw new InvalidOperationException("Unsupported baked chunk; regenerate in World Builder.");
            var chunk=new UrbanChunk(seed,Vector2Int.zero);
            Copy(navigation,chunk.navigation);
            if(boundaryEdges!=null&&boundaryEdges.Length>0)Copy(boundaryEdges,chunk.boundaryEdges);
            Copy(surface,chunk.surface);
            // Older baseline snapshots have no explicit surface overrides.
            if(surfaceOverrides!=null&&surfaceOverrides.Length>0)Copy(surfaceOverrides,chunk.surfaceOverrides);
            Copy(floor,chunk.floor);
            Copy(roof,chunk.roof);
            Copy(wall,chunk.wall);
            Copy(authoredGround,chunk.authoredGround);
            Copy(groundPieces,chunk.groundPieces);
            Copy(floorPieces,chunk.floorPieces);
            Copy(wallPieces,chunk.wallPieces);
            Copy(propPieces,chunk.propPieces);
            Copy(roofPieces,chunk.roofPieces);
            Copy(wallRotation,chunk.wallRotation);
            Copy(propRotation,chunk.propRotation);
            Copy(plotIds,chunk.plotIds);
            Copy(buildingIds,chunk.buildingIds);
            Copy(roadOverlap,chunk.roadOverlap);
            foreach(var p in plots){if(p==null||p.id!=chunk.plots.Count)throw new InvalidOperationException("Invalid baked plot sequence.");chunk.plots.Add(new UrbanPlot{id=p.id,width=p.width,depth=p.depth,front=p.front,away=p.away,right=p.right,roadAccess=p.roadAccess,plotAccess=p.plotAccess,door=p.door,interior=p.interior,exit=p.exit,min=p.min,max=p.max,kind=p.kind,paved=p.paved,mirrored=p.mirrored,definitionName=p.definitionName,businessName=p.businessName,template=p.template});}
            if(trees!=null)chunk.trees.AddRange(trees);
            foreach(var road in roads)chunk.roads.Add(new UrbanRoad((Vector2Int[])road.points.Clone(),road.radius));
            if(chunk.LayoutHash()!=layoutHash)throw new InvalidOperationException("Baked layout hash mismatch; regenerate in World Builder.");
            return chunk;
        }
    }
}
