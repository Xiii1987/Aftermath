using System.Collections.Generic;
using UnityEngine;
using Aftermath.Buildings;

namespace Aftermath.Prototype
{
    // Only explicitly painted exterior cells connected to the road pavement are paved.
    // No inferred apron, unpainted gap-fill or extra plot reservation.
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
        static readonly Vector2Int[] Neighbours={Vector2Int.left,Vector2Int.right,Vector2Int.up,Vector2Int.down};

        public static bool IsPaintedPavement(UrbanChunk c,int i)=>
            c.surfaceOverrides[i]!=null&&(c.surface[i]==UrbanSurface.Pavement||c.surface[i]==UrbanSurface.FrontagePaving);

        static bool RoadPavement(UrbanChunk c,UrbanRoadGeometry geo,Vector2Int q){
            if(!UrbanChunk.In(q))return false;
            int i=UrbanChunk.I(q);
            return c.navigation[i]==Tile.Pavement&&(c.surface[i]==UrbanSurface.Pavement||c.surface[i]==UrbanSurface.FrontagePaving)
                &&c.plotIds[i]<0&&geo.TouchesPavement(q);
        }

        public static int Apply(UrbanChunk c,UrbanSurfaceLibrary library){
            if(c==null||c.roads.Count==0)return 0;
            var geo=UrbanRoadGeometry.For(c);
            int count=0;
            // Each plot connects its own painted mask to real spline pavement.
            // Contiguous painted cells may extend the pavement; never cross unpainted cells.
            foreach(var p in c.plots){
                var t=p==null?null:p.template;
                if(t==null||t.surfaceMask==null||t.surfaceMask.Count==0)continue;
                var candidates=new Dictionary<Vector2Int,UrbanSurfaceDefinition>();
                foreach(var cell in t.surfaceMask){
                    if(cell==null||cell.surface==null||!BuildingSurfaceMaskCell.Contains(cell.x,cell.y,t.width,t.height))continue;
                    var q=WorldCell(p,t,cell.x,cell.y);if(!UrbanChunk.In(q))continue;
                    int i=UrbanChunk.I(q);
                    if(c.plotIds[i]>=0||c.buildingIds[i]>=0||c.floor[i]||c.roof[i]||c.wall[i]!=UrbanWall.None||
                       c.wallPieces[i]!=null||c.propPieces[i]!=null||c.groundPieces[i]!=null||c.authoredGround[i])continue;
                    if(c.surfaceOverrides[i]!=null||candidates.ContainsKey(q))continue;
                    if(c.navigation[i]!=Tile.Grass&&c.navigation[i]!=Tile.Pavement)continue;
                    if(c.surface[i]!=UrbanSurface.None&&c.surface[i]!=UrbanSurface.Pavement)continue;
                    candidates.Add(q,cell.surface);
                }
                if(candidates.Count==0)continue;
                var queue=new Queue<Vector2Int>();
                var connected=new HashSet<Vector2Int>();
                foreach(var q in candidates.Keys){
                    bool touches=RoadPavement(c,geo,q)||geo.TouchesPavement(q);
                    if(!touches)foreach(var direction in Neighbours)
                        if(RoadPavement(c,geo,q+direction)){touches=true;break;}
                    if(touches&&connected.Add(q))queue.Enqueue(q);
                }
                while(queue.Count>0){
                    var q=queue.Dequeue();int i=UrbanChunk.I(q);
                    // Fill the full painted tile below the continuous road mesh, rather than
                    // merely replacing the already-paved sliver. Asphalt and kerbs stay above it.
                    c.surface[i]=UrbanSurface.FrontagePaving;
                    c.navigation[i]=Tile.Pavement;
                    c.surfaceOverrides[i]=candidates[q];count++;
                    foreach(var direction in Neighbours){
                        var next=q+direction;
                        if(candidates.ContainsKey(next)&&connected.Add(next))queue.Enqueue(next);
                    }
                }
            }
            return count;
        }
    }
}
