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
        void Push(Node n){int i=heap.Count;heap.Add(n);while(i>0){int p=(i-1)/2;if(heap[p].score<=n.score)break;heap[i]=heap[p];i=p;}heap[i]=n;}
        Node Pop(){Node result=heap[0];int last=heap.Count-1;Node n=heap[last];heap.RemoveAt(last);if(last==0)return result;int i=0;while(i*2+1<heap.Count){int c=i*2+1;if(c+1<heap.Count&&heap[c+1].score<heap[c].score)c++;if(heap[c].score>=n.score)break;heap[i]=heap[c];i=c;}heap[i]=n;return result;}
        int H(int x,int y,Vector2Int end)=>10*(Mathf.Abs(x-end.x)+Mathf.Abs(y-end.y));
        static readonly Unity.Profiling.ProfilerMarker search=new Unity.Profiling.ProfilerMarker("Aftermath.Navigation.Find");
        public bool Find(Vector2 start,Vector2Int goal,List<Vector2> result,bool avoidFire=true,int[] danger=null,int maxPops=int.MaxValue){
            using(search.Auto()){
            result.Clear();var a=town.NearestWalk(Town.Cell(start));var b=town.NearestWalk(goal);int from=town.Offset(a.x,a.y),to=town.Offset(b.x,b.y);if(from==to){result.Add(Town.Center(b));return true;}heap.Clear();if(++stamp==int.MaxValue){System.Array.Clear(seen,0,seen.Length);System.Array.Clear(closed,0,closed.Length);stamp=1;}seen[from]=stamp;g[from]=0;parent[from]=-1;Push(new Node(from,H(a.x,a.y,b)));
            while(heap.Count>0 && maxPops-- > 0){int id=Pop().id;if(closed[id]==stamp)continue;closed[id]=stamp;if(id==to){int cur=to;while(cur!=from){result.Add(Town.Center(new Vector2Int(cur%town.Side,cur/town.Side)));cur=parent[cur];}result.Reverse();// Start inside a walkable cell: its first adjacent waypoint is directly reachable.
                    // Re-inserting the current cell center here caused repeated backtracking.
                    if(Town.Cell(start)!=a)result.Insert(0,Town.Center(a));return true;}int x=id%town.Side,y=id/town.Side;
                for(int k=0;k<4;k++){int nx=x+DX[k],ny=y+DY[k];if(!town.CanTraverse(new Vector2Int(x,y),new Vector2Int(nx,ny)))continue;int ni=town.Offset(nx,ny);if(closed[ni]==stamp)continue;int cost=town.Cost(nx,ny);int bi=town.buildingIds[ni];if(avoidFire&&bi>=0&&town.buildings[bi].fire>.05f)cost+=70;if(danger!=null)cost+=danger[ni];int next=g[id]+cost;if(seen[ni]==stamp&&next>=g[ni])continue;seen[ni]=stamp;g[ni]=next;parent[ni]=id;Push(new Node(ni,next+H(nx,ny,b)));}}
            return false;
            }
        }
    }
}
