using System.Collections.Generic;
using UnityEngine;
using Aftermath.Prototype;
using Aftermath.BuildingWorkshop;

namespace Aftermath.Stylise
{
    // All coordinates in this file are chunk-local metres. No scene queries or RNG.
    public static class TownLighting
    {
        const int N = UrbanChunk.Size;
        public struct Source
        {
            public Vector2 position, forward;
            public float radius, height;
        }

        public static List<Source> Place(UrbanChunk chunk, UrbanWorldProfile profile, StreetLighting settings)
        {
            var result = new List<Source>();
            var roads = chunk.roadGeometry ?? new UrbanRoadGeometry(chunk,profile);
            var reserved = new HashSet<Vector2Int>();
            foreach (var plot in chunk.plots)
            {
                reserved.Add(plot.door);
                reserved.Add(plot.exit);
                reserved.Add(plot.plotAccess);
                reserved.Add(plot.roadAccess);
            }
            foreach (var route in roads.routes)
            {
                var first=route.road.points[0];var last=route.road.points[route.road.points.Length-1];
                bool through=(first.x==0&&last.x==N-1)||(first.y==0&&last.y==N-1);
                bool main=route.road.radius>=2;
                if(main?!settings.mainRoads:through?!settings.minorRoads:!settings.accessStreets)continue;
                float spacing=Mathf.Max(8,main?settings.mainSpacing:through?settings.minorSpacing:settings.accessSpacing);
                int side = 1;
                for (float s = spacing*.4f; s < route.Length; s += spacing)
                {
                    // Swap sides first, then search a few metres along the kerb.
                    bool placed = false;
                    for (int k=0; k<10 && !placed; k++)
                    {
                        float at = s + (k/2 % 2 == 0 ? -1 : 1)*((k+2)/4)*1.5f;
                        if (at<1 || at>route.Length-1) continue;
                        var normal = Vector2.Perpendicular(route.Direction(at)) * (k%2==0 ? side : -side);
                        var point = route.Point(at) + normal * (route.Half + Mathf.Min(.4f,roads.pavementWidth*.5f));
                        var cell = Vector2Int.FloorToInt(point);
                        if (!chunk.IsPavement(cell) || roads.Distance(point)<.14f) continue;
                        int i = UrbanChunk.I(cell);
                        if (chunk.plotIds[i]>=0 || chunk.floor[i] || chunk.roof[i] || chunk.wall[i]!=UrbanWall.None ||
                            chunk.wallPieces[i] || chunk.propPieces[i]) continue;
                        bool clear = true;
                        for (int y=-1;y<=1;y++) for (int x=-1;x<=1;x++)
                            if (reserved.Contains(cell+new Vector2Int(x,y))) clear=false;
                        foreach (var other in roads.routes)
                            if (other!=route && other.Distance(point)<roads.pavementWidth+1) { clear=false; break; }
                        foreach (var lamp in result)
                            if ((lamp.position-point).sqrMagnitude<spacing*spacing*.42f) { clear=false; break; }
                        if (!clear) continue;
                        result.Add(new Source { position=point, forward=-normal, radius=settings.radius, height=settings.height });
                        placed=true;
                    }
                    side=-side;
                }
            }
            return result;
        }

        // Stamp two receiver elevations. A wall receives light on the near face,
        // but samples further inside the same footprint encounter a blocker.
        public static Color32[] BakeLights(Color32[] field, List<Source> sources)
        {
            var pixels = new Color32[N*N];
            foreach (var source in sources)
            {
                Vector2 p = source.position;
                float radius = Mathf.Max(.1f,source.radius);
                int x0=Mathf.Max(0,Mathf.FloorToInt(p.x-radius)), x1=Mathf.Min(N-1,Mathf.CeilToInt(p.x+radius));
                int y0=Mathf.Max(0,Mathf.FloorToInt(p.y-radius)), y1=Mathf.Min(N-1,Mathf.CeilToInt(p.y+radius));
                for (int y=y0;y<=y1;y++) for (int x=x0;x<=x1;x++)
                {
                    var delta = new Vector2(x+.5f,y+.5f)-p;
                    float length=delta.magnitude;
                    if (length>=radius) continue;
                    int i=y*N+x;
                    float low=1-length/radius, high=low;
                    int steps=Mathf.CeilToInt(length*2);
                    for (int j=1;j<steps;j++)
                    {
                        float u=j/(float)steps;
                        Vector2 q=p+delta*u;
                        int index=(int)q.y*N+(int)q.x;
                        if (index==i) continue;
                        float obstacle=field[index].r*(16f/255);
                        if (obstacle<=0) continue;
                        if (obstacle>source.height*(1-u)) low=0;
                        if (obstacle>source.height*(1-u)+2*u) { high=0; break; }
                    }
                    pixels[i].r=(byte)Mathf.Max(pixels[i].r,Mathf.RoundToInt(low*255));
                    pixels[i].g=(byte)Mathf.Max(pixels[i].g,Mathf.RoundToInt(high*255));
                }
            }
            return pixels;
        }

        // Red = enclosure, green = hard surface response. Blue/alpha encode
        // sill and lintel in 1/16 m units for the four possible edge directions.
        public static Color32[] BakeSurfaces(UrbanChunk chunk, Color32[] field)
        {
            var pixels = new Color32[N*N];
            for (int i=0;i<pixels.Length;i++)
            {
                int x=i%N, y=i/N;
                float enclosure=0;
                for (int axis=0;axis<4;axis++)
                {
                    for (int d=1;d<=4;d++)
                    {
                        int a=x+(axis==0 ? d : axis==1 ? -d : 0);
                        int b=y+(axis==2 ? d : axis==3 ? -d : 0);
                        if (a<0||b<0||a>=N||b>=N) break;
                        var hit=field[b*N+a];
                        if (hit.r==0 || (hit.b==field[i].b && hit.a==field[i].a)) continue;
                        enclosure+=(5-d)*.125f;
                        break;
                    }
                }
                bool hard=chunk.navigation[i]==Tile.Pavement || chunk.surface[i]==UrbanSurface.Yard ||
                    chunk.surface[i]==UrbanSurface.FrontagePaving || chunk.surface[i]==UrbanSurface.Path;
                if (chunk.surfaceOverrides[i] && chunk.surfaceOverrides[i].allowVegetation) hard=false;
                pixels[i]=new Color32((byte)(Mathf.Clamp01(enclosure)*255),
                    (byte)(chunk.navigation[i]==Tile.Road ? 255 : hard ? 174 : 0),0,0);
            }
            foreach (var plot in chunk.plots)
            {
                var t=plot.template;
                if (!t || !t.visualPrefab) continue;
                var data=t.visualPrefab.GetComponent<WorkshopBuilding>();
                if (!data || data.storeys==null || data.storeys.Length==0) continue;
                var walls=data.storeys[0]?.walls;
                if (walls==null) continue;
                UrbanBuildingVisuals.Pose(plot,t,out var origin,out var rotation);
                foreach (var wall in walls)
                {
                    if (wall==null || !wall.exterior || wall.partyWall || wall.kind!=WallKind.Window || wall.openingOffset!=0) continue;
                    Vector3 along=rotation*(wall.vertical ? Vector3.up : Vector3.right);
                    Vector3 start=origin+rotation*new Vector3(wall.x,wall.y,0);
                    float sill=wall.openingSill<0 ? .9f : wall.openingSill;
                    float top=sill+(wall.openingHeight>0 ? wall.openingHeight : 1.2f);
                    int span=Mathf.Max(1,wall.openingSpan);
                    float width=wall.openingWidth>0 ? wall.openingWidth : .7f;
                    for (int j=0;j<span;j++)
                    {
                        if (Mathf.Abs(j+.5f-span*.5f-wall.openingAlignment)>.49f+width*.5f) continue;
                        Vector2 centre=start+along*(j+.5f);
                        for (int side=-1;side<=1;side+=2)
                        {
                            var inward=Vector2.Perpendicular((Vector2)along)*side;
                            var cell=Vector2Int.FloorToInt(centre+inward*.5f);
                            if (!UrbanChunk.In(cell)) continue;
                            int i=UrbanChunk.I(cell);
                            if (chunk.plotIds[i]!=plot.id || !chunk.floor[i]) continue;
                            int edge=inward.x<-.5f ? 0 : inward.x>.5f ? 1 : inward.y<-.5f ? 2 : 3;
                            pixels[i].b=(byte)(edge*64+Mathf.Clamp(Mathf.RoundToInt(sill*16),0,63));
                            pixels[i].a=(byte)Mathf.Clamp(Mathf.RoundToInt(top*16),1,255);
                        }
                    }
                }
            }
            return pixels;
        }
    }
}
