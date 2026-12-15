using UnityEngine;

namespace Aftermath.Prototype
{
    // Convert one public ground tile outside each hard, street-facing plot edge.
    // No new meshes, no changes to the continuous road or private plot data.
    public static class UrbanSurfaceConnections
    {
        static bool HardEdge(UrbanChunk c,int i,UrbanSurfaceLibrary library)
        {
            if(c.floor[i]||c.wall[i]!=UrbanWall.None||c.wallPieces[i]!=null||
               c.navigation[i]==Tile.Wall||c.navigation[i]==Tile.Door||c.navigation[i]==Tile.Floor)return false;
            var piece=c.groundPieces[i];
            if(piece!=null){
                var mapped=library==null?null:library.ForPiece(piece);
                if(mapped!=null){
                    if(mapped==library.grass||mapped==library.soil)return false;
                    if(mapped==library.pavement||mapped==library.concrete)return true;
                }
                // Existing Workshop logical ground categories remain authoritative
                // when an artwork material is assigned separately.
                return piece.Label=="Paving"||piece.Label=="Concrete";
            }
            return c.surface[i]==UrbanSurface.Yard||c.surface[i]==UrbanSurface.Path;
        }
        public static int Apply(UrbanChunk c,UrbanSurfaceLibrary library)
        {
            if(c==null||c.roads.Count==0)return 0;
            var geo=UrbanRoadGeometry.For(c);int count=0;
            void Extend(UrbanPlot plot,Vector2Int edge,Vector2Int outward)
            {
                var target=edge+outward;
                if(!UrbanChunk.In(edge)||!UrbanChunk.In(target))return;
                int a=UrbanChunk.I(edge),b=UrbanChunk.I(target);
                if(c.plotIds[a]!=plot.id||!HardEdge(c,a,library))return;
                if(c.plotIds[b]>=0||c.buildingIds[b]>=0||c.floor[b]||c.roof[b]||
                   c.wall[b]!=UrbanWall.None||c.wallPieces[b]!=null||c.propPieces[b]!=null||
                   c.groundPieces[b]!=null||c.authoredGround[b])return;
                if(c.surface[b]!=UrbanSurface.None&&c.surface[b]!=UrbanSurface.Pavement)return;
                if(c.navigation[b]!=Tile.Grass&&c.navigation[b]!=Tile.Pavement)return;
                float distance=geo.CellDistance(target.x,target.y);
                float pavement=distance-geo.pavementWidth;
                // A tile must touch or nearly touch the pavement (diagonal corner
                // tolerance). Require the outward direction to approach a road,
                // so the sides of ordinary plots are not paved by a parallel road.
                if(distance<=.0001f||pavement>.72f||
                   distance>=geo.CellDistance(edge.x,edge.y)-.05f)return;
                c.surface[b]=UrbanSurface.FrontagePaving;c.navigation[b]=Tile.Pavement;count++;
            }
            foreach(var p in c.plots){
                if(p==null||p.width<=0||p.depth<=0)continue;
                for(int u=0;u<p.width;u++){
                    Extend(p,p.At(u,0),-p.away);
                    Extend(p,p.At(u,p.depth-1),p.away);
                }
                for(int v=0;v<p.depth;v++){
                    Extend(p,p.At(0,v),-p.right);
                    Extend(p,p.At(p.width-1,v),p.right);
                }
            }
            return count;
        }
    }
}
