// Township-specific version of the urban road geometry. Consumes continuous, uncut township routes.
using System;
using System.Collections.Generic;
using UnityEngine;
namespace Aftermath.Prototype
{
    // Continuous road centerlines. Grid cells are consumers of this geometry, not its source.
    public sealed class TownshipRoadGeometry
    {
        // Immutable AABB hierarchy. It only prunes candidates whose lower bound
        // cannot beat the current result; final distances use the original formulas.
        sealed class BoundsTree
        {
            internal struct Box
            {
                internal Vector2 min,max;
                internal Box(Vector2 a,Vector2 b){min=Vector2.Min(a,b);max=Vector2.Max(a,b);}
                internal float LowerSquared(Vector2 p){float x=Mathf.Max(0,Mathf.Max(min.x-p.x,p.x-max.x)),y=Mathf.Max(0,Mathf.Max(min.y-p.y,p.y-max.y));return x*x+y*y;}
                internal float SignedLower(Vector2 p){float x=Mathf.Max(min.x-p.x,p.x-max.x),y=Mathf.Max(min.y-p.y,p.y-max.y);return new Vector2(Mathf.Max(0,x),Mathf.Max(0,y)).magnitude+Mathf.Min(0,Mathf.Max(x,y));}
            }
            internal struct Node {internal Box box;internal int first,count,left,right;}
            internal readonly int[] order;
            internal readonly Node[] nodes;
            readonly Box[] boxes;
            int used;
            internal BoundsTree(Box[] boxes,bool spatialSort)
            {
                this.boxes=boxes;order=new int[boxes.Length];for(int i=0;i<order.Length;i++)order[i]=i;
                nodes=new Node[Mathf.Max(1,boxes.Length*2)];if(boxes.Length>0)Build(0,boxes.Length,spatialSort);
            }
            int Build(int first,int count,bool spatialSort)
            {
                int id=used++;var box=boxes[order[first]];
                for(int i=first+1;i<first+count;i++){var b=boxes[order[i]];box.min=Vector2.Min(box.min,b.min);box.max=Vector2.Max(box.max,b.max);}
                var n=new Node{box=box,first=first,count=count,left=-1,right=-1};
                if(count>6){if(spatialSort){bool x=box.max.x-box.min.x>=box.max.y-box.min.y;Array.Sort(order,first,count,Comparer<int>.Create((a,b)=>{var aa=boxes[a];var bb=boxes[b];float ca=x?aa.min.x+aa.max.x:aa.min.y+aa.max.y,cb=x?bb.min.x+bb.max.x:bb.min.y+bb.max.y;int cmp=ca.CompareTo(cb);return cmp!=0?cmp:a.CompareTo(b);}));}
                    int mid=count/2;n.left=Build(first,mid,spatialSort);n.right=Build(first+mid,count-mid,spatialSort);}
                nodes[id]=n;return id;
            }
        }
        public sealed class Route
        {
            public readonly int priority;
            readonly bool turningHead,squareEnd;
            readonly List<(Vector2 p,Vector2 axis)> corners=new();
            public readonly List<Vector2> points=new List<Vector2>();
            public readonly List<float> arc=new List<float>();
            Vector2 min,max;
            BoundsTree segmentTree;
            struct Segment { public Vector2 a,d; public float lengthSquared; }
            Segment[] segments;
            bool capStart,capEnd; Vector2 startNormal,endNormal;
            public float Half {get;}
            public float Length=>arc[arc.Count-1];
            public bool Vertical=>Mathf.Abs(points[points.Count-1].y-points[0].y)>Mathf.Abs(points[points.Count-1].x-points[0].x);
            public Route(TownshipPlan.Route route,Vector2 origin,TownshipPlan.Rules settings)
            {
                priority=TownshipPlan.Priority(route.use);
                squareEnd=route.squareEnd;
                turningHead=priority==1&&!route.plainLocalEnd&&!squareEnd;
                Half=TownshipPlan.Asphalt(settings,route.use)*.5f;
                var p=new List<Vector2>();
                foreach(var v in route.points) p.Add(v-origin);
                foreach(var q in p) Add(q);
                min=max=points[0];foreach(var q in points){min=Vector2.Min(min,q);max=Vector2.Max(max,q);}}
                        void Add(Vector2 p){float d=points.Count==0?0:Vector2.Distance(p,points[points.Count-1]);if(points.Count>0&&d<.00001f)return;points.Add(p);arc.Add(arc.Count==0?0:arc[arc.Count-1]+d);}
            public Vector2 Point(float s){s=Mathf.Clamp(s,0,Length);int k=arc.BinarySearch(s);if(k>=0)return points[k];k=~k;if(k<=0)return points[0];if(k>=arc.Count)return points[points.Count-1];return Vector2.Lerp(points[k-1],points[k],(s-arc[k-1])/(arc[k]-arc[k-1]));}
            public Vector2 Direction(float s)=>(Point(s+.08f)-Point(s-.08f)).normalized;
            void BuildSegmentTree(){var boxes=new BoundsTree.Box[points.Count-1];segments=new Segment[boxes.Length];for(int i=0;i<boxes.Length;i++){var a=points[i];var d=points[i+1]-a;segments[i]=new Segment{a=a,d=d,lengthSquared=d.sqrMagnitude};boxes[i]=new BoundsTree.Box(a,points[i+1]);}segmentTree=new BoundsTree(boxes,false);}
            void TestSegment(int i,Vector2 p,ref float best,ref int bestIndex,ref float bestT){var seg=segments[i];if(seg.lengthSquared<.0000001f)return;var a=seg.a;var d=seg.d;float t=Mathf.Clamp01(Vector2.Dot(p-a,d)/seg.lengthSquared);float dist=(p-a-t*d).sqrMagnitude;if(dist<best||(dist==best&&i<bestIndex)){best=dist;bestIndex=i;bestT=t;}}
            void Search(int index,Vector2 p,ref float best,ref int bestIndex,ref float bestT)
            {
                var n=segmentTree.nodes[index];float lower=n.box.LowerSquared(p);
                // Conservative float tolerance; equal-distance ties retain earliest segment.
                if(lower>best+Mathf.Max(.0001f,best*.00001f))return;
                if(n.left<0){for(int j=n.first;j<n.first+n.count;j++)TestSegment(segmentTree.order[j],p,ref best,ref bestIndex,ref bestT);return;}
                int a=n.left,b=n.right;if(segmentTree.nodes[b].box.LowerSquared(p)<segmentTree.nodes[a].box.LowerSquared(p)){a=n.right;b=n.left;}
                Search(a,p,ref best,ref bestIndex,ref bestT);Search(b,p,ref best,ref bestIndex,ref bestT);
            }
            public float Nearest(Vector2 p,out float along){float best=float.PositiveInfinity,t=0;int i=int.MaxValue;if(segmentTree==null)BuildSegmentTree();if(segments.Length<=6){for(int j=0;j<segments.Length;j++)TestSegment(j,p,ref best,ref i,ref t);}else Search(0,p,ref best,ref i,ref t);along=i==int.MaxValue?0:Mathf.Lerp(arc[i],arc[i+1],t);return Mathf.Sqrt(best);}
            // Joining endpoints are trimmed at the through-road centreline. A cul-de-sac retains its round cap.
            internal void Join(bool start,Route through,float at){
                int index=start?0:points.Count-1;var target=through.Point(at);var normal=through.Direction(at);normal=new Vector2(-normal.y,normal.x);
                var inward=points[start?1:points.Count-2]-target;if(Vector2.Dot(normal,inward)>0)normal=-normal;
                if(start){capStart=true;startNormal=normal;}else{capEnd=true;endNormal=normal;}
                points[index]=target;segmentTree=null;arc.Clear();arc.Add(0);min=max=points[0];for(int i=1;i<points.Count;i++){arc.Add(arc[i-1]+Vector2.Distance(points[i-1],points[i]));min=Vector2.Min(min,points[i]);max=Vector2.Max(max,points[i]);}
            }
            internal bool EndsAt(float s)=>(capStart&&s<.25f)||(capEnd&&Length-s<.25f);
            internal float CapDistance(Vector2 p){float d=-1000;if(capStart)d=Mathf.Max(d,Vector2.Dot(p-points[0],startNormal));if(capEnd)d=Mathf.Max(d,Vector2.Dot(p-points[points.Count-1],endNormal));return d;}
            internal void Corner(Vector2 p,Vector2 axis)=>corners.Add((p,axis));
            internal bool NearCorner(Vector2 p,float margin){
                foreach(var corner in corners)if(BoxDistance(p,corner.p,corner.axis,Half)<=margin)return true;
                return false;
            }
            float BoxDistance(Vector2 p,Vector2 centre,Vector2 axis,float half){
                var side=new Vector2(-axis.y,axis.x);var q=p-centre;
                return Mathf.Max(Mathf.Abs(Vector2.Dot(q,axis))-half,Mathf.Abs(Vector2.Dot(q,side))-half);
            }
            public float Distance(Vector2 p)
            {
                float d=Mathf.Max(Nearest(p,out _)-Half,CapDistance(p));
                if(turningHead && !capEnd) d=Mathf.Min(d,Vector2.Distance(p,points[points.Count-1])-Half-2.4f);
                if(squareEnd&&!capEnd){
                    var tip=points[points.Count-1];var axis=(tip-points[points.Count-2]).normalized;
                    var side=new Vector2(-axis.y,axis.x);var delta=p-tip;
                    float along=Vector2.Dot(delta,axis);
                    float endBox=Mathf.Max(Mathf.Abs(Vector2.Dot(delta,side))-Half,Mathf.Max(along,-along-Half));
                    d=Mathf.Min(Mathf.Max(d,along),endBox);
                }
                foreach(var corner in corners)d=Mathf.Min(d,BoxDistance(p,corner.p,corner.axis,Half));
                return d;
            }
            public float LowerBound(Vector2 p){float x=Mathf.Max(0,Mathf.Max(min.x-p.x,p.x-max.x)),y=Mathf.Max(0,Mathf.Max(min.y-p.y,p.y-max.y));return Mathf.Sqrt(x*x+y*y)*(squareEnd||corners.Count>0 ? .7071068f : 1f)-Half-(turningHead ? 2.4f : 0)-(squareEnd||corners.Count>0?Half:0);}
        }
        public readonly List<Route> routes=new List<Route>();
        public readonly float pavementWidth,rounding;
        const int N=TownshipChunk.Size;
        
        public TownshipRoadGeometry(TownshipPlan plan,int[] indices,Vector2 origin)
        {
            pavementWidth=plan.rules.pavement;
            rounding=plan.rules.rounding;
            foreach(int id in indices) routes.Add(new Route(plan.routes[id],origin,plan.rules));
            // The halo includes the original approaches on either side of a seam.
            foreach(var r in routes)for(int side=0;side<2;side++){bool start=side==0;float s=start?0:r.Length;var p=r.Point(s);if(p.x< -15||p.y< -15||p.x>N+15||p.y>N+15)continue;
                Route best=null;float bestDistance=float.PositiveInfinity,along=0;
                foreach(var other in routes){if(other==r)continue;float d=other.Nearest(p,out float t);if(d>other.Half+.35f||d>=bestDistance||Mathf.Abs(Vector2.Dot(r.Direction(s),other.Direction(t)))>.85f)continue;best=other;bestDistance=d;along=t;}
                if(best!=null){
                    bool corner=r.priority==1&&best.priority==1&&Mathf.Abs(r.Half-best.Half)<.01f&&
                        bestDistance<.01f&&(along<.01f||best.Length-along<.01f)&&
                        Mathf.Abs(Vector2.Dot(r.Direction(s),best.Direction(along)))<.05f;
                    if(corner)r.Corner(p,r.Direction(s));
                    else r.Join(start,best,along);
                }
            }
        }
        // Smooth only the two closest participating boundaries. A capped side street cannot
        // round (or protrude into) the opposite edge of its through street.
        readonly float[] centerDistances=new float[N*N];
        readonly bool[] centerKnown=new bool[N*N];
        // Road geometry is immutable after construction; raster and visual consumers share exact distances.
        public float CellDistance(int x,int y){if(x<0||y<0||x>=N||y>=N)return Distance(new Vector2(x+.5f,y+.5f));int i=y*N+x;if(!centerKnown[i]){centerDistances[i]=Distance(new Vector2(x+.5f,y+.5f));centerKnown[i]=true;}return centerDistances[i];}
        const int QuarterStride=N*4+1;
        float[] quarterDistances;
        bool[] quarterKnown;
        // The default road mesh and dirt alpha sampler share the same 0.25m grid.
        // Cache only exact geometry values, never the renderer's far-field approximation.
        public float QuarterDistance(int x,int y){
            if(x<0||y<0||x>=QuarterStride||y>=QuarterStride)return Distance(new Vector2(x*.25f,y*.25f));
            if(x%4==2&&y%4==2)return CellDistance(x/4,y/4);
            if(quarterDistances==null){quarterDistances=new float[QuarterStride*QuarterStride];quarterKnown=new bool[quarterDistances.Length];}
            int i=y*QuarterStride+x;if(!quarterKnown[i]){quarterDistances[i]=Distance(new Vector2(x*.25f,y*.25f));quarterKnown[i]=true;}return quarterDistances[i];
        }
        public float QuarterPavementDistance(int x,int y)=>QuarterDistance(x,y)-pavementWidth;
        public void ReleaseVisualSamples(){quarterDistances=null;quarterKnown=null;}
        public float Distance(Vector2 p){float d=1000,second=1000;Route nearest=null,next=null;foreach(var r in routes){if(r.LowerBound(p)>Mathf.Min(second,d+rounding))continue;float b=r.Distance(p);if(b<d){second=d;next=nearest;d=b;nearest=r;}else if(b<second){second=b;next=r;}}
            if(rounding<=.001f||next==null||nearest.CapDistance(p)>0||next.CapDistance(p)>0||nearest.NearCorner(p,pavementWidth+rounding)||next.NearCorner(p,pavementWidth+rounding))return d;
            float h=Mathf.Max(rounding-(second-d),0)/rounding;return d-h*h*rounding*.25f;
        }
        // Continuous road pavement only. Tile-based frontage connections are
        // stored on TownshipChunk and never modify the road distance field.
        public float CellPavementDistance(int x,int y)=>CellDistance(x,y)-pavementWidth;
        public float PavementDistance(Vector2 p)=>Distance(p)-pavementWidth;
        // Conservative whole-cell overlap for plot solids and decorative exclusions.
        public bool TouchesPavement(Vector2Int cell){var p=(Vector2)cell+Vector2.one*.5f;float d=CellDistance(cell.x,cell.y)-pavementWidth;if(d<.49f)return true;if(d>.71f)return false;for(int x=-1;x<=1;x++)for(int y=-1;y<=1;y++)if(Distance(p+new Vector2(x*.499f,y*.499f))<pavementWidth-.001f)return true;return false;}
        public void Rasterize(TownshipChunk c){for(int y=0;y<N;y++)for(int x=0;x<N;x++){int i=y*N+x;var p=new Vector2(x+.5f,y+.5f);float d=CellDistance(x,y);if(d<=.0001f){c.navigation[i]=Tile.Road;continue;} // A reserved pavement cell may extend slightly beyond the visual pavement, but never into buildings.
                // Reserve every cell touched by asphalt/pavement; small epsilon avoids reserving the next straight row on exact boundaries.
                bool reserved=d<pavementWidth+.49f; if(!reserved&&d<pavementWidth+.73f){for(int a=-1;a<=1&&!reserved;a+=2)for(int b=-1;b<=1;b+=2)if(Distance(p+new Vector2(a*.499f,b*.499f))<pavementWidth-.001f){reserved=true;break;}}
                if(reserved){c.surface[i]=UrbanSurface.Pavement;c.navigation[i]=Tile.Pavement;}}
        }
        
    }
}
