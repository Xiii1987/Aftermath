using UnityEngine;
using Aftermath.Buildings;

namespace Aftermath.Prototype
{
    // Only explicitly painted external tiles are applied. No inferred edge,
    // corner, gap-fill, apron geometry or extra plot reservation remains.
    public static class UrbanSurfaceConnections
    {
        public static Vector2Int NormalCell(BuildingTemplate t,int x,int y){
            Vector2Int q;
            switch(t.frontage){
                case Frontage.North:q=new Vector2Int(t.width-1-x,t.height-1-y);break;
                case Frontage.East:q=new Vector2Int(y,t.width-1-x);break;
                case Frontage.West:q=new Vector2Int(t.height-1-y,x);break;
                default:q=new Vector2Int(x,y);break;
            }
            return q;
        }
        public static Vector2Int WorldCell(UrbanPlot plot,BuildingTemplate t,int x,int y){
            var q=NormalCell(t,x,y);
            if(plot.mirrored)q.x=(t.frontage==Frontage.East||t.frontage==Frontage.West?t.height:t.width)-1-q.x;
            return plot.At(q.x,q.y);
        }
        public static int Apply(UrbanChunk c,UrbanSurfaceLibrary library){
            if(c==null)return 0;
            var geo=c.roads.Count>0?UrbanRoadGeometry.For(c):null;
            int count=0;
            // The established plot order resolves conflicting masks: first wins.
            // All plots are already allocated before this pass runs.
            foreach(var p in c.plots){
                var t=p==null?null:p.template;
                if(t==null||t.surfaceMask==null)continue;
                foreach(var cell in t.surfaceMask){
                    if(cell==null||!BuildingSurfaceMaskCell.Contains(cell.x,cell.y,t.width,t.height))continue;
                    var q=WorldCell(p,t,cell.x,cell.y);if(!UrbanChunk.In(q))continue;
                    int i=UrbanChunk.I(q);
                    if(c.plotIds[i]>=0||c.buildingIds[i]>=0||c.floor[i]||c.roof[i]||c.wall[i]!=UrbanWall.None||
                       c.wallPieces[i]!=null||c.propPieces[i]!=null||c.groundPieces[i]!=null||c.authoredGround[i])continue;
                    if(cell.surface==null||c.surfaceOverrides[i]!=null)continue;
                    if(c.surface[i]!=UrbanSurface.Pavement||c.navigation[i]!=Tile.Pavement)continue;
                    if(geo==null||!geo.TouchesPavement(q))continue;
                    // Only a material override, consumed by the continuous pavement mesh.
                    // Do not expand pavement or replace grass/asphalt/plot ground.
                    c.surfaceOverrides[i]=cell.surface;count++;
                }
            }
            return count;
        }
    }
}
