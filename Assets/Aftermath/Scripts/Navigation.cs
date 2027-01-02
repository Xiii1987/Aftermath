using System.Collections.Generic;
using UnityEngine;
namespace Aftermath.Prototype
{
    // Weighted A*, four-way grid. Scratch arrays reused, no allocations per explored cell.
    public sealed class Navigation
    {
        struct Node { public int id,score;public Node(int i,int s){id=i;score=s;} }
        readonly Town town;readonly int[] g,parent,seen,closed;
        readonly List<Node> heap=new List<Node>(1024);int stamp;
        static readonly int[] DX={1,-1,0,0},DY={0,0,1,-1};
        public Navigation(Town town){this.town=town;int n=town.tiles.Length;g=new int[n];parent=new int[n];seen=new int[n];closed=new int[n];}
        static void Push(List<Node> heap,Node n){int i=heap.Count;heap.Add(n);while(i>0){int p=(i-1)/2;if(heap[p].score<=n.score)break;heap[i]=heap[p];i=p;}heap[i]=n;}
        static Node Pop(List<Node> heap){Node result=heap[0];int last=heap.Count-1;Node n=heap[last];heap.RemoveAt(last);if(last==0)return result;int i=0;while(i*2+1<heap.Count){int c=i*2+1;if(c+1<heap.Count&&heap[c+1].score<heap[c].score)c++;if(heap[c].score>=n.score)break;heap[i]=heap[c];i=c;}heap[i]=n;return result;}
        static int H(int x,int y,Vector2Int end)=>10*(Mathf.Abs(x-end.x)+Mathf.Abs(y-end.y));
        static readonly Unity.Profiling.ProfilerMarker search=new Unity.Profiling.ProfilerMarker("Aftermath.Navigation.Find");
        internal enum Outcome { Pending, Found, NoPath, Limit }
        // Sparse frontier so zombie Find calls can still reuse their dense scratch arrays.
        internal sealed class Request {
            readonly List<Node> open=new List<Node>();
            readonly Dictionary<int,(int cost,int parent)> visited=new Dictionary<int,(int,int)>();
            readonly HashSet<int> done=new HashSet<int>();
            readonly Dictionary<int,int> danger=new Dictionary<int,int>();
            readonly Town town;
            readonly int from,to,limit;
            readonly float preferredClearance;
            readonly Vector2Int a,b;
            public readonly Vector2 start;
            public int explored=>done.Count;
            public int pops;
            internal int DangerAt(int index)=>danger.TryGetValue(index,out int extra)?extra:0;
            public double milliseconds;
            internal Request(Navigation nav,Vector2 start,Vector2Int goal,int limit,int[] map,IEnumerable<int> touched,float preferredClearance=CharacterLibrary.DefaultObstacleClearance){
                town=nav.town;this.start=start;this.limit=limit;this.preferredClearance=preferredClearance;
                a=Town.Cell(start);b=goal;
                if(!town.Walk(a.x,a.y)||!town.Walk(b.x,b.y))return;
                from=town.Offset(a.x,a.y);to=town.Offset(b.x,b.y);
                if(from!=to){
                    bool entrance=false;
                    for(int i=0;i<4;i++)if(town.CanTraverse(b+new Vector2Int(DX[i],DY[i]),b)){entrance=true;break;}
                    if(!entrance)return;
                }
                if(map!=null)foreach(int i in touched)danger[i]=map[i];
                visited[from]=(0,-1);Push(open,new Node(from,0));
            }
            internal Outcome Step(int budget,List<Vector2> path){
                using(search.Auto()){
                    while(open.Count>0&&budget-->0){
                        if(pops>=limit)return Outcome.Limit;
                        pops++;
                        int id=Pop(open).id;
                        if(!done.Add(id))continue;
                        if(id==to){
                            path.Clear();
                            for(int cur=id;cur!=from;cur=visited[cur].parent)
                                path.Add(Town.Center(new Vector2Int(cur%town.Side,cur/town.Side)));
                            if(from==to)path.Add(Town.Center(b));
                            path.Reverse();return Outcome.Found;
                        }
                        int x=id%town.Side,y=id/town.Side,g=visited[id].cost;
                        for(int i=0;i<4;i++){
                            int nx=x+DX[i],ny=y+DY[i];
                            if(!town.CanTraverse(new Vector2Int(x,y),new Vector2Int(nx,ny)))continue;
                            int next=town.Offset(nx,ny);
                            if(done.Contains(next))continue;
                            int cost=g+town.Cost(nx,ny)+town.SurvivorClearanceCost(nx,ny,preferredClearance),building=town.buildingIds[next];
                            if(building>=0&&town.buildings[building].fire>.05f)cost+=70;
                            if(danger.TryGetValue(next,out int extra))cost+=extra;
                            if(visited.TryGetValue(next,out var old)&&old.cost<=cost)continue;
                            visited[next]=(cost,id);
                            // Slightly prefer goal progress on long runs across higher-cost garden tiles.
                            int heuristic=H(nx,ny,b);
                            Push(open,new Node(next,cost+heuristic+(limit>8192?heuristic/2:0)));
                        }
                    }
                    return open.Count==0?Outcome.NoPath:pops>=limit?Outcome.Limit:Outcome.Pending;
                }
            }
        }
        public bool Find(Vector2 start,Vector2Int goal,List<Vector2> result,bool avoidFire=true,int[] danger=null,int maxPops=int.MaxValue){
            using(search.Auto()){
            result.Clear();var a=town.NearestWalk(Town.Cell(start));var b=town.NearestWalk(goal);int from=town.Offset(a.x,a.y),to=town.Offset(b.x,b.y);if(from==to){result.Add(Town.Center(b));return true;}heap.Clear();if(++stamp==int.MaxValue){System.Array.Clear(seen,0,seen.Length);System.Array.Clear(closed,0,closed.Length);stamp=1;}seen[from]=stamp;g[from]=0;parent[from]=-1;Push(heap,new Node(from,H(a.x,a.y,b)));
            while(heap.Count>0 && maxPops-- > 0){int id=Pop(heap).id;if(closed[id]==stamp)continue;closed[id]=stamp;if(id==to){int cur=to;while(cur!=from){result.Add(Town.Center(new Vector2Int(cur%town.Side,cur/town.Side)));cur=parent[cur];}result.Reverse();// Start inside a walkable cell: its first adjacent waypoint is directly reachable.
                    // Re-inserting the current cell center here caused repeated backtracking.
                    if(Town.Cell(start)!=a)result.Insert(0,Town.Center(a));return true;}int x=id%town.Side,y=id/town.Side;
                for(int k=0;k<4;k++){int nx=x+DX[k],ny=y+DY[k];if(!town.CanTraverse(new Vector2Int(x,y),new Vector2Int(nx,ny)))continue;int ni=town.Offset(nx,ny);if(closed[ni]==stamp)continue;int cost=town.Cost(nx,ny);int bi=town.buildingIds[ni];if(avoidFire&&bi>=0&&town.buildings[bi].fire>.05f)cost+=70;if(danger!=null)cost+=danger[ni];int next=g[id]+cost;if(seen[ni]==stamp&&next>=g[ni])continue;seen[ni]=stamp;g[ni]=next;parent[ni]=id;Push(heap,new Node(ni,next+H(nx,ny,b)));}}
            return false;
            }
        }
    }
}
