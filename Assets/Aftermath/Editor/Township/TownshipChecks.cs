using System;
using static Aftermath.Prototype.TownshipPlan;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using Aftermath.Buildings;

namespace Aftermath.Prototype.Editor
{
    internal static class TownshipChecks
    {
        static void Require(bool condition,string message)
        {
            if (!condition) throw new InvalidOperationException("Township: "+message);
        }

        public static void Validate(TownshipBake data)
        {
            Require(data && data.plan && data.settings!=null && data.settings.surfaces,"Missing bake inputs.");
            int Total=data.plan.rules.Total;
            Require(data.slices!=null && data.slices.Length==Total && data.plan.chunks.Length==Total,"This bake needs re-slicing. Update the building mockup again.");
            var counted=new HashSet<int>();
            var exclusive=new HashSet<(int,BuildingTemplate)>();
            var amounts=new Dictionary<BuildingTemplate,int>();
            int total=0,lamps=0;
            for(int i=0;i<Total;i++)
            {
                var slice=data.slices[i];
                foreach(int id in slice.rows)
                {
                    Require((uint)id<data.rows.Length,"Invalid row reference.");
                    if (data.rows[id].owner==i) Require(counted.Add(id),"Duplicate owner.");
                }
                foreach(int route in slice.routes) Require((uint)route<data.plan.routes.Length,"Invalid road reference.");
                foreach(var light in slice.lamps)
                {
                    Require(data.Owner(light.point)==i,"Streetlight in wrong chunk.");
                    lamps++;
                }
            }
            Require(lamps==data.lampCount && counted.Count==data.rows.Length,"Missing lamp or row owner.");
            foreach(var row in data.rows)
            {
                Require(row.garden>=0 && row.garden<=5 && row.rearLink>=0 && row.rearLink<=5,"Invalid garden span.");
                if(row.garden>0)
                    for(int j=0;j<row.count;j++)
                        Require(row.At(j) && row.At(j).category!=BuildingCategory.Shop &&
                            row.At(j).category!=BuildingCategory.Industrial,"Non-residential garden extension.");
                if(row.garden>0){
                    int limit=TownshipPlanner.GardenLimit(row,out bool continuous);
                    Require(row.garden<=limit,"Garden permissions or depth changed. Refresh the building mockup.");
                    if(row.rearFit!=Vector2.zero){
                        float a=row.garden+row.rearFit.x+row.rearFit.y*row.gap;
                        float b=row.garden+row.rearFit.x+row.rearFit.y*(row.span-row.gap);
                        Require(continuous && Mathf.Min(a,b)>=-.001f && Mathf.Max(a,b)<=limit+.001f,
                            "Angled boundary is outside its permitted garden.");
                    }
                    if(row.rearLink>0)Require(Mathf.Abs(row.linkDirection.sqrMagnitude-1)<.001f &&
                        row.rearLink<=limit,"Invalid garden connector. Refresh the building mockup.");
                }
                if(row.sideJoins!=null)foreach(var j in row.sideJoins){
                    bool right=j.x==row.span-row.gap;
                    Require((right||j.x==row.gap)&&TownshipPlanner.SideRun(row,right,out int x,out int start,out int allowance)&&
                        x==j.x&&start==j.fromY&&allowance>0&&
                        Vector2.Distance(j.anchor,j.join)<=allowance+.01f&&Vector2.Distance(j.rear,j.target)<=allowance+.01f,
                        "Side expansion permissions or anchors changed. Refresh the building mockup.");
                }
                bool mixed=row.members!=null && row.members.Length>0;
                Require(!mixed || row.members.Length==row.count,"Incomplete terrace manifest.");
                Require(!row.pair || row.count%2==0,"Incomplete mirrored pair.");
                int width=2*row.gap,depth=0;
                for(int j=0;j<row.count;j++)
                {
                    var t=row.At(j);
                    Require(t && t.visualPrefab,"Missing Workshop reference. Refresh catalogue and re-bake.");
                    Require(!row.pair || j%2==0 || t==row.At(j-1),"Mirrored pair must share a template.");
                    Require(!mixed || t.TerracedPlacement,"Invalid terrace member.");
                    Require(!t.TerracedPlacement || row.count>=Mathf.Max(3,t.minimumTerraceLength),"Incomplete terrace.");
                    Require(!t.uniquePerChunk || (row.count==1 && exclusive.Add((row.owner,t))),"Repeated unique template.");
                    amounts.TryGetValue(t,out int used);
                    amounts[t]=used+1;
                    width+=TownshipBake.Row.WidthOf(t);
                    depth=Mathf.Max(depth,TownshipBake.Row.DepthOf(t));
                }
                Require(width==row.span && depth==row.depth,"Changed plot dimensions. Re-bake.");
                Require(row.apron.Length==(int)row.span+1 && Mathf.Abs(row.right.sqrMagnitude-1)<.001f,"Invalid frontage frame.");
                total+=row.count;
            }
            if(data.settings.weights!=null)
                foreach(var limit in data.settings.weights)
                    if(limit.template && limit.maximum>0 && amounts.TryGetValue(limit.template,out int n))
                        Require(n<=limit.maximum,"Town limit exceeded for "+limit.template.name);
            Require(total==data.plan.plots.Length,"2D and 3D building counts disagree.");
        }

        [MenuItem("Aftermath/Checks/Greenbelt shared runs")]
        static void CheckGardenRuns()
        {
            // A long fence receives two separately rotated gardens. The
            // retained line must survive both joins.
            var owner=new TownshipBake.Row{origin=Vector2.zero,right=Vector2.right,span=30,depth=10,garden=3};
            Vector2 Direction(float angle)=>new Vector2(-Mathf.Cos(angle),Mathf.Sin(angle));
            var a=new TownshipBake.Row{origin=new Vector2(10,26),right=Direction(.08f),span=8,depth=10,garden=2};
            var b=new TownshipBake.Row{origin=new Vector2(24,26),right=Direction(-.09f),span=8,depth=10,garden=2};
            var rows=new List<TownshipBake.Row>{owner,a,b};
            var pairs=new List<(TownshipBake.Row,TownshipBake.Row)>{(owner,a),(owner,b)};
            var limits=new Dictionary<TownshipBake.Row,float>{{owner,5},{a,5},{b,5}};
            var flexible=new HashSet<TownshipBake.Row>(rows);
            var nearby=new Dictionary<TownshipBake.Row,List<TownshipBake.Row>>{
                {owner,new List<TownshipBake.Row>{a,b}},
                {a,new List<TownshipBake.Row>{owner,b}},
                {b,new List<TownshipBake.Row>{owner,a}}};
            TownshipPlanner.ResolveRearRuns(rows,pairs,limits,flexible,nearby);
            foreach(var row in new[]{a,b}){
                Require(row.sharedRear!=null&&row.sharedRear.Length==1&&row.sharedRear[0].x<.01f&&
                    row.sharedRear[0].y>row.span-.01f,"A neighbouring garden did not join the retained fence.");
                foreach(float x in new[]{0f,row.span}){
                    float depth=TownshipPayload.GardenAt(row.garden,row.rearFit,x);
                    var end=row.origin+row.right*x+row.Away*(row.depth+depth);
                    Require(depth>=0&&depth<=5&&Mathf.Abs(end.y-owner.depth-owner.garden)<.006f,
                        "Side fence did not terminate on the retained run.");
                }
            }
            Require(owner.sharedRear==null,"Retained fence was removed.");
            var pieces=new List<Vector2>(TownshipPayload.RearSpans(0,1,new[]{new Vector2(.2f,.7f)}));
            Require(pieces.Count==2&&Mathf.Abs(pieces[0].y-.2f)<.0001f&&Mathf.Abs(pieces[1].x-.7f)<.0001f,
                "A cut inside one panel must split it into two scaled pieces.");
            // Existing permissions: rear expandable, only terminating sides extendable.
            var template=ScriptableObject.CreateInstance<BuildingTemplate>();
            var style=ScriptableObject.CreateInstance<BoundaryStyle>();
            var panel=new GameObject("Test fence");
            try{
                style.panel=panel;style.twoMetrePanel=panel;
                template.width=4;template.height=6;template.frontage=Frontage.South;
                template.category=BuildingCategory.Detached;template.allowRearExpansion=true;template.extraRearTiles=5;
                template.boundaries=new List<BuildingBoundary>{
                    new BuildingBoundary{x=0,y=6,span=2,style=style,expandable=true},
                    new BuildingBoundary{x=2,y=6,span=2,style=style,expandable=true},
                    new BuildingBoundary{x=0,y=4,vertical=true,span=2,style=style,extendable=true},
                    new BuildingBoundary{x=4,y=4,vertical=true,span=2,style=style,extendable=true}};
                var row=new TownshipBake.Row{template=template,count=1,span=4,depth=6,right=Vector2.right};
                Require(TownshipPlanner.GardenLimit(row,out bool continuous)==5&&continuous,"Expandable rear should not need Extendable.");
                // Offset detached houses with a narrow parallel side gap.
                // The shared fence stays on exactly one side; both endpoints
                // of the redundant run connect to it, including angled ends.
                var left=new TownshipBake.Row{template=template,count=1,span=4,depth=6,right=Vector2.right,
                    origin=new Vector2(10,10),garden=2};
                var right=new TownshipBake.Row{template=template,count=1,span=4,depth=6,right=Vector2.right,
                    origin=new Vector2(15.5f,10),garden=2};
                var sidePairs=new List<(TownshipBake.Row,TownshipBake.Row)>{(left,right)};
                var sideNearby=new Dictionary<TownshipBake.Row,List<TownshipBake.Row>>{
                    {left,new List<TownshipBake.Row>{right}},{right,new List<TownshipBake.Row>{left}}};
                var roads=new bool[64*64];
                TownshipPlanner.ResolveSideRuns(sidePairs,sideNearby,roads,64);
                Require((left.sideJoins?.Length??0)+(right.sideJoins?.Length??0)==1,"Both or neither parallel fences removed.");
                var moving=left.sideJoins!=null?left:right;
                var join=moving.sideJoins[0];
                Require(join.anchor.y==4&&Mathf.Abs(Vector2.Distance(join.anchor,join.join)-1.5f)<.001f&&
                    join.Contains((join.anchor+join.target)*.5f),"Side gap did not close from original anchor.");
                left.sideJoins=right.sideJoins=null;
                right.right=new Vector2(Mathf.Cos(.07f),Mathf.Sin(.07f));
                right.origin=new Vector2(16,10);
                TownshipPlanner.ResolveSideRuns(sidePairs,sideNearby,roads,64);
                Require((left.sideJoins?.Length??0)+(right.sideJoins?.Length??0)==1,"Angled sides did not merge.");
                left.sideJoins=right.sideJoins=null;
                for(int y=13;y<=19;y++)roads[y*64+14]=roads[y*64+15]=true;
                TownshipPlanner.ResolveSideRuns(sidePairs,sideNearby,roads,64);
                Require(left.sideJoins==null&&right.sideJoins==null,"A side join crossed a road.");
                // Identical frontage/depth with different provisional expansion:
                // the short rear should recover the same straight datum.
                left.origin=new Vector2(10,10);right.origin=new Vector2(15.5f,10);
                right.right=Vector2.right;left.garden=5;right.garden=3.5f;
                var straightRows=new List<TownshipBake.Row>{left,right};
                var straightLimits=new Dictionary<TownshipBake.Row,float>{{left,5},{right,5}};
                var straightFlexible=new HashSet<TownshipBake.Row>(straightRows);
                TownshipPlanner.ResolveRearRuns(straightRows,sidePairs,straightLimits,straightFlexible,sideNearby);
                Require(Mathf.Abs(right.garden-5)<.001f,"Same-depth gardens did not align to the deeper valid run.");
                // Perpendicular neighbour's side supplies the moving rear.
                left.origin=new Vector2(25,10);left.right=Vector2.up;left.garden=2;
                right.origin=new Vector2(17,1);right.right=Vector2.right;right.garden=2;
                var locked=new HashSet<(TownshipBake.Row,int)>();
                TownshipPlanner.ResolveRearRuns(straightRows,sidePairs,straightLimits,straightFlexible,sideNearby,straightFlexible,locked);
                Require(right.sharedRear!=null&&right.sharedRear.Length==1&&Mathf.Abs(right.garden-3)<.001f&&locked.Contains((left,0)),
                    "Near-parallel rear-to-side run did not retain one shared boundary.");
                template.boundaries[2].extendable=false;
                Require(TownshipPlanner.GardenLimit(row,out _)==0,"Fixed side end was expanded.");
            }finally{
                UnityEngine.Object.DestroyImmediate(template);UnityEngine.Object.DestroyImmediate(style);UnityEngine.Object.DestroyImmediate(panel);
            }
            Debug.Log("Greenbelt shared rear, sideways joins, permissions and panel clipping checks passed.");
        }

        [MenuItem("Aftermath/Checks/Township road compression")]
        static void CheckRoadCompression()
        {
            Color32 white=Color.white, red=Color.red;
            var surface=new TownshipPayload.Surface {
                vertices=new[]{Vector3.zero,Vector3.right,Vector3.up,Vector3.zero,Vector3.zero,Vector3.zero},
                uv=new[]{Vector2.zero,Vector2.right,Vector2.up,Vector2.zero,Vector2.one,Vector2.zero},
                colours=new[]{white,white,white,white,white,red},
                triangles=new[]{0,1,2,3,1,2,4,1,2,5,1,2}
            };
            surface.UnpackRoad(); // Legacy arrays must pass through unchanged.
            Require(surface.VertexCount==6,"Legacy surface changed.");
            surface.PackRoad();
            Require(surface.VertexCount==5 && surface.IndexCount==12,"Incorrect weld count.");
            var loaded=surface;
            loaded.UnpackRoad();
            Require(surface.vertices==null && loaded.uv[3].Equals(Vector2.one) &&
                loaded.colours[4].Equals(red),"Lost UV seam, tint or compressed copy.");
            int[] expected={0,1,2,0,1,2,3,1,2,4,1,2};
            for(int i=0;i<expected.Length;i++)
                Require(loaded.triangles[i]==expected[i],"Triangle remap mismatch.");
            Debug.Log("Township road compression checks passed.");
        }

        [MenuItem("Aftermath/Checks/Selected Township bake")]
        static void Test()
        {
            var bake=Selection.activeObject as TownshipBake;
            Require(bake,"Select a Township bake asset first.");
            Validate(bake);
            int Across=bake.plan.rules.Across,Total=bake.plan.rules.Total;
            for(int centre=0;centre<Total;centre++)
            for(int radius=0;radius<=4;radius++)
            {
                var window=TownshipPlan.Window(centre,radius,Across);
                for(int j=0;j<Total;j++)
                {
                    var q=new Vector2Int(j%Across,j/Across);
                    bool inside=Mathf.Max(Mathf.Abs(q.x-centre%Across),Mathf.Abs(q.y-centre/Across))<=radius;
                    Require(window.Contains(q)==inside,"Start area bounds mismatch.");
                }
            }
            // Check the same seam in both local coordinate systems, including junctions.
            var fields=new TownshipRoadGeometry[Total];
            for(int i=0;i<Total;i++)
                fields[i]=new TownshipRoadGeometry(bake.plan,bake.slices[i].routes.ToArray(),bake.Origin(i));
            for(int i=0;i<Total;i++)
            for(int m=0;m<=ChunkSize;m++)
            {
                void Match(int other,Vector2 a,Vector2 b)
                {
                    float x=fields[i].Distance(a),y=fields[other].Distance(b);
                    if (Mathf.Min(x,y)<bake.plan.rules.pavement+1)
                        Require(Mathf.Abs(x-y)<.015f,$"Seam mismatch between {i+1} and {other+1} at {m} m.");
                }
                if (i%Across<Across-1) Match(i+1,new Vector2(ChunkSize,m),new Vector2(0,m));
                if (i<Total-Across) Match(i+Across,new Vector2(m,ChunkSize),new Vector2(m,0));
            }
            Debug.Log("Township ownership, frontage, template and road seam checks passed.");
        }
    }
}
