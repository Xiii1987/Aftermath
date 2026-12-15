using UnityEngine;

namespace Aftermath.Prototype
{
    // Connect hard, street-facing plot edges to pavement within two public tiles.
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
        const int Reach=2;
        public static int Apply(UrbanChunk c,UrbanSurfaceLibrary library)
        {
            if(c==null||c.roads.Count==0)return 0;
            var geo=UrbanRoadGeometry.For(c);int count=0;
            // Stage the candidates so the result cannot depend on plot order,
            // and a new connection cannot seed another extension.
            var pending=new System.Collections.Generic.HashSet<int>();
            bool Safe(Vector2Int q){
                if(!UrbanChunk.In(q))return false;
                int i=UrbanChunk.I(q);
                if(c.plotIds[i]>=0||c.buildingIds[i]>=0||c.floor[i]||c.roof[i]||
                   c.wall[i]!=UrbanWall.None||c.wallPieces[i]!=null||c.propPieces[i]!=null||
                   c.groundPieces[i]!=null||c.authoredGround[i])return false;
                if(c.surface[i]!=UrbanSurface.None&&c.surface[i]!=UrbanSurface.Pavement&&c.surface[i]!=UrbanSurface.FrontagePaving)return false;
                if(c.navigation[i]!=Tile.Grass&&c.navigation[i]!=Tile.Pavement)return false;
                return geo.CellDistance(q.x,q.y)>.0001f;
            }
            bool Street(Vector2Int q){
                // A navigation reservation can still be mostly grass. Test the
                // physical pavement, accepting an exact tile-edge contact.
                if(!Safe(q))return false;
                float d=geo.CellPavementDistance(q.x,q.y);
                if(d<=.50f+.0001f)return true;
                if(d>.72f)return false;
                var center=(Vector2)q+Vector2.one*.5f;
                for(int y=-1;y<=1;y++)for(int x=-1;x<=1;x++)
                    if(geo.PavementDistance(center+new Vector2(x*.5f,y*.5f))<=.001f)return true;
                return false;
            }
            bool Hard(UrbanPlot plot,Vector2Int q)=>UrbanChunk.In(q)&&c.plotIds[UrbanChunk.I(q)]==plot.id&&HardEdge(c,UrbanChunk.I(q),library);
            bool Connected(Vector2Int q)=>Safe(q)&&pending.Contains(UrbanChunk.I(q));
            void Extend(UrbanPlot plot,Vector2Int edge,Vector2Int outward){
                if(!Hard(plot,edge))return;
                float edgeDistance=geo.CellDistance(edge.x,edge.y);
                for(int step=1;step<=Reach;step++){
                    var q=edge+outward*step;
                    if(!Safe(q))return;
                    if(!Street(q)||geo.CellDistance(q.x,q.y)>=edgeDistance-.05f)continue;
                    // Fill every intervening tile, not just the destination.
                    for(int k=1;k<=step;k++)pending.Add(UrbanChunk.I(edge+outward*k));
                    return;
                }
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
            // A corner is missed by both straight edge scans. Close only the
            // bounded exterior quadrant of a hard plot corner, using the
            // already validated cardinal connections as support.
            var corners=new System.Collections.Generic.HashSet<int>();
            void Corner(UrbanPlot p,Vector2Int edge,Vector2Int a,Vector2Int b){
                if(!Hard(p,edge))return;
                for(int i=1;i<=Reach;i++)for(int j=1;j<=Reach;j++){
                    var q=edge+a*i+b*j;
                    if(!Safe(q))continue;
                    // Never jump across an obstruction or another plot.
                    bool clear=true;for(int x=0;x<=i&&clear;x++)for(int y=0;y<=j;y++){
                        if(x==0&&y==0)continue;
                        if(!Safe(edge+a*x+b*y)){clear=false;break;}
                    }
                    if(!clear)continue;
                    bool sideA=Connected(edge+a*i),sideB=Connected(edge+b*j);
                    if(!sideA&&!sideB)continue;
                    if(!(sideA&&sideB)&&!Street(q))continue;
                    // Fill the small corner rectangle back to its connected
                    // sides. This eliminates single diagonal grass/dirt holes.
                    for(int x=1;x<=i;x++)for(int y=1;y<=j;y++)corners.Add(UrbanChunk.I(edge+a*x+b*y));
                }
            }
            foreach(var p in c.plots){
                if(p==null||p.width<=0||p.depth<=0)continue;
                Corner(p,p.At(0,0),-p.right,-p.away);
                Corner(p,p.At(p.width-1,0),p.right,-p.away);
                Corner(p,p.At(0,p.depth-1),-p.right,p.away);
                Corner(p,p.At(p.width-1,p.depth-1),p.right,p.away);
            }
            pending.UnionWith(corners);
            foreach(int i in pending){
                if(c.surface[i]==UrbanSurface.FrontagePaving)continue;
                c.surface[i]=UrbanSurface.FrontagePaving;c.navigation[i]=Tile.Pavement;count++;
            }
            return count;
        }
    }
}
