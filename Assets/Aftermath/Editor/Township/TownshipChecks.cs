using System;
using static Aftermath.Prototype.TownshipPlan;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using Aftermath.Buildings;
using Aftermath.BuildingWorkshop;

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
                    if(j.usesSharedLine){
                        Require(j.sharedSpans!=null&&Vector2.Distance(j.join,j.target)>.25f,
                            "Invalid shared fence line.");
                        foreach(var piece in j.sharedSpans)
                            Require(piece.from>=0&&piece.to<=1&&piece.to>piece.from,"Invalid shared fence interval.");
                    }
                }
                if(row.gardens!=null)foreach(var plan in row.gardens){
                    Require(plan.member>=0&&plan.member<row.count&&plan.outline!=null&&plan.outline.Length>=3&&
                        plan.lines!=null&&plan.removed!=null,"Invalid garden ownership data.");
                    var t=row.At(plan.member);
                    foreach(var line in plan.lines)
                        Require(t&&t.boundaries!=null&&(uint)line.source<t.boundaries.Count&&
                            t.boundaries[line.source]?.kind==BoundaryKind.Fence&&(line.a-line.b).sqrMagnitude>.000001f,
                            "Garden source fence changed. Refresh the building mockup.");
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
        static void CheckGardenRuns(){
            var style=ScriptableObject.CreateInstance<BoundaryStyle>();
            var panel=new GameObject("Greenbelt check");
            var template=ScriptableObject.CreateInstance<BuildingTemplate>();
            var other=ScriptableObject.CreateInstance<BuildingTemplate>();
            var roads=new TownshipPlanner.GardenRoads();
            try{
                style.panel=panel;style.twoMetrePanel=panel;style.usePosts=true;style.post=panel;
                void Setup(BuildingTemplate t,bool right){
                    t.category=BuildingCategory.Detached;t.width=4;t.height=6;t.frontage=Frontage.South;
                    t.allowRearExpansion=true;t.extraRearTiles=5;t.allowSideExpansion=true;t.extraSideTiles=5;
                    t.boundaries=new List<BuildingBoundary>();
                    for(int x=0;x<4;x+=2){
                        t.boundaries.Add(new BuildingBoundary{x=x,y=2,span=2,style=style,extendable=true});
                        t.boundaries.Add(new BuildingBoundary{x=x,y=6,span=2,style=style,extendable=true});
                    }
                    for(int y=2;y<6;y+=2)foreach(int x in new[]{0,4})
                        t.boundaries.Add(new BuildingBoundary{x=x,y=y,vertical=true,span=2,style=style,
                            expandable=(x==4)==right,extendable=true});
                }
                Setup(template,true);Setup(other,false);
                TownshipBake.Row Lot(BuildingTemplate t,float x,float y)=>new TownshipBake.Row{
                    template=t,origin=new Vector2(x,y),right=Vector2.right,depth=6,span=4,count=1};
                var a=Lot(template,10,10);var b=Lot(other,22,10);
                void Solve(params TownshipBake.Row[] rows)=>TownshipPlanner.ResolveGardens(rows,roads,64);
                float Vertical(float x,params TownshipBake.Row[] rows){
                    float length=0;
                    foreach(var row in rows)if(row.gardens!=null)foreach(var plan in row.gardens)
                        foreach(var line in plan.lines){
                            if(Mathf.Abs(row.origin.x+plan.offset+line.a.x-x)<.003f&&
                               Mathf.Abs(row.origin.x+plan.offset+line.b.x-x)<.003f)
                                length+=Mathf.Abs(line.a.y-line.b.y);
                        }
                    return length;
                }
                void Check(float x){
                    Require(a.gardens?.Length==1&&b.gardens?.Length==1,"Both gardens must expand.");
                    Require(Mathf.Abs(Vertical(x,a,b)-4)<.003f,"Expected one shared fence.");
                    Require(TownshipPayload.InGarden(a.gardens,new Vector2(x-10-.1f,4))&&
                        TownshipPayload.InGarden(b.gardens,new Vector2(x-b.origin.x+.1f,4)),"Disconnected garden.");
                }
                for(int angle=0;angle<360;angle+=5)
                    Require(TownshipPlanner.CheckFenceSimplification(a,angle*Mathf.PI/180f),
                        "Fence topology simplification failed at "+angle+" degrees.");
                Solve(a);Require(a.gardens==null,"An open field attracted a fence.");
                Setup(other,true);b.origin=new Vector2(21,10);
                Solve(a,b);
                Require(b.gardens==null&&Vertical(21,a)==0&&TownshipPayload.InGarden(a.gardens,new Vector2(10.5f,4)),
                    "Fixed receiver moved or acquired duplicate panels.");
                var third=Lot(other,32,10);
                Solve(a,b,third);
                Require(Vertical(21,a)==0&&Vertical(32,b)==0&&third.gardens==null&&
                    TownshipPayload.InGarden(b.gardens,new Vector2(10.9f,4)),"Three-house ownership step.");
                // A 5.0 to 5.3 m gap against a real Workshop wall.
                var meta=panel.AddComponent<WorkshopBuilding>();
                meta.storeys=new[]{new WorkshopStorey()};
                for(int y=0;y<6;y++)meta.storeys[0].walls.Add(new WorkshopWall{x=0,y=y,vertical=true});
                other.visualPrefab=panel;
                b.right=new Vector2(1,-.075f).normalized;
                b.origin=new Vector2(18.85f,10.02f);
                Solve(a,b);
                Require(a.gardens!=null&&b.gardens==null,"Angled fixed receiver moved.");
                var outline=a.gardens[0].outline;
                foreach(float y in new[]{2f,6f}){
                    var target=new Vector2(18.85f+.075f*(10+y-10.02f),10+y);
                    Require(Array.Exists(outline,p=>Vector2.Distance(p+a.origin,target)<.003f),"Wedge at wall end.");
                }
                Require(a.gardens[0].lines.Length==2,"Fence on top of a wall.");
                b.right=Vector2.right;b.origin=new Vector2(14,10);
                Solve(a,b);
                Require(a.gardens!=null&&a.gardens[0].lines.Length==0&&a.gardens[0].Removes(new Vector2(4,4)),
                    "Coincident wall retained its redundant fence.");
                other.visualPrefab=null;
                foreach(var item in template.boundaries)item.extendable=false;
                b.origin=new Vector2(21,10);Solve(a,b);
                Require(a.gardens==null,"Returns borrowed a non-extendable fence.");
                Setup(template,true);
                Setup(other,false);b.origin=new Vector2(22,10);
                Solve(a,b);Check(18);
                var supports=new List<Vector2>();
                foreach(var row in new[]{a,b})foreach(var line in row.gardens[0].lines){
                    int count=line.Panels(2);
                    for(int k=0;k<=count;k++)if(line.Post(k)){
                        var world=row.origin+line.Point(k,2);
                        Require(!supports.Exists(p=>Vector2.Distance(p,world)<.229f),"Duplicate shared post.");
                        supports.Add(world);
                    }
                }
                Require(supports.Exists(p=>Vector2.Distance(p,new Vector2(18,12))<.001f),"Missing corner post.");
                b.origin=new Vector2(26,10);Solve(a,b);Check(20);
                b.origin=new Vector2(44,10);Solve(a,b);Check(29);
                b.origin=new Vector2(44.1f,10);Solve(a,b);
                Require(a.gardens==null&&b.gardens==null,"Greenbelt outside combined limits was consumed.");
                TownshipPlanner.ResolveGardens(new[]{a,b},roads,64,0,15.1f,10);Check(29.05f);
                b.origin=new Vector2(20,10);b.right=new Vector2(Mathf.Cos(.1f),Mathf.Sin(.1f));
                Solve(a,b);
                Require(a.gardens!=null&&b.gardens!=null,"Angled garden missing.");
                bool diagonal=false;
                foreach(var line in a.gardens[0].lines)
                    if(Mathf.Abs(line.a.x-line.b.x)>.03f&&Mathf.Abs(line.a.y-line.b.y)>1)diagonal=true;
                Require(diagonal,"Angled shared boundary was lost.");
                foreach(var line in a.gardens[0].lines){
                    if(Mathf.Abs(line.a.x-line.b.x)<.03f||Mathf.Abs(line.a.y-line.b.y)<1)continue;
                    foreach(var end in new[]{line.a,line.b})
                        Require(Array.Exists(b.gardens[0].outline,p=>Vector2.Distance(
                            b.origin+b.right*p.x+b.Away*p.y,a.origin+end)<.003f),"Owners disagree on angled seam.");
                }
                b.right=Vector2.right;
                roads.Add(new Vector2(18,0),new Vector2(18,64),2);
                Solve(a);Require(Vertical(16,a)==4&&!TownshipPayload.InGarden(a.gardens,new Vector2(7.5f,4)),
                    "Garden crossed a road or retained a detached island.");
                roads=new TownshipPlanner.GardenRoads();
                for(int k=0;k<16;k++)roads.Add(new Vector2(16+k*.75f,k*4),new Vector2(16+(k+1)*.75f,(k+1)*4),2);
                Solve(a);
                Require(a.gardens?.Length==1,"Angled road rejected the entire garden.");
                var tangent=new Vector2(12,64).normalized;
                var normal=new Vector2(-tangent.y,tangent.x);
                int alongRoad=0;
                foreach(var line in a.gardens[0].lines){
                    float u=Vector2.Dot(a.origin+line.a-new Vector2(16,0),normal);
                    float v=Vector2.Dot(a.origin+line.b-new Vector2(16,0),normal);
                    Require(Mathf.Min(u,v)>=1.997f,"Fence entered the pavement.");
                    if(Mathf.Abs(u-2)<.003f&&Mathf.Abs(v-2)<.003f)alongRoad++;
                }
                Require(alongRoad==1,"A straight kerb should produce a single straight run.");
                roads=new TownshipPlanner.GardenRoads();
                // A terrace frontage facing the expanding side. Its apron
                // must remain accessible even when no road cell blocks it.
                b.origin=new Vector2(19,16);b.right=Vector2.down;
                b.apron=new float[]{2,2,2,2,2};
                other.extraSideTiles=0;
                Solve(a,b);
                Require(!TownshipPayload.InGarden(a.gardens,new Vector2(8,4)),
                    "A garden claimed the front-door approach.");
                Solve(a,Lot(template,18,10));
                var homes=new bool[64*64];
                TownshipConstruction.ProtectHomes(homes,64,Vector2.zero,a);
                Require(homes[14*64+17]&&!homes[14*64+32],"Incorrect industrial buffer near housing.");
                var posts=new TownshipPlanner.GardenPosts();
                Require(posts.Claim(new Vector2(9.99f,10))&&!posts.Claim(new Vector2(10.06f,10))&&
                    posts.Claim(new Vector2(11,10)),"Post spacing failed across a bucket boundary.");
                // The through run must end a panel at the T junction rather
                // than render a separate branch post next to a regular post.
                var stations=TownshipPlanner.FenceStations(Vector2.zero,new Vector2(5,0),2,
                    new List<Vector2>{new Vector2(2.3f,0),new Vector2(2.3f,.1f)});
                var through=new TownshipPayload.GardenLine{a=Vector2.zero,b=new Vector2(5,0),stations=stations};
                Require(Array.Exists(stations,f=>Mathf.Abs(f-.46f)<.0001f)&&through.Panels(2)==4,
                    "The through panel ignored its T junction.");
                for(int k=0;k<through.Panels(2);k++)
                    Require(Vector2.Distance(through.Point(k,2),through.Point(k+1,2))<=2.015f,
                        "A junction station exceeded the panel width.");
                var tinyTail=new TownshipPayload.GardenLine{a=Vector2.zero,b=new Vector2(4.002f,0)};
                Require(tinyTail.Panels(2)==2,"Rounding created a sliver panel.");
                other.extraSideTiles=5;b.origin=new Vector2(20,10);b.right=Vector2.right;b.apron=null;
                template.boundaries[1].expandable=template.boundaries[3].expandable=true;
                Solve(a);Require(a.gardens==null,"Unopposed corner grew.");
                other.boundaries[1].expandable=other.boundaries[3].expandable=true;
                b.right=Vector2.left;b.origin=new Vector2(14,42);
                Solve(a,b);
                Require(a.gardens!=null&&b.gardens!=null&&TownshipPayload.InGarden(a.gardens,new Vector2(2,15.9f)),
                    "Rear limits failed at 20 metres.");
                b.origin+=Vector2.up*.1f;Solve(a,b);
                Require(a.gardens==null&&b.gardens==null,"Rear green space was consumed.");
                Setup(template,true);Setup(other,false);
                b.right=Vector2.right;b.origin=new Vector2(20,7);
                var c=Lot(other,20,13);
                Solve(a,b,c);
                Require(Mathf.Abs(Vertical(17,a,b,c)-2)<.003f&&Mathf.Abs(Vertical(20,a)-2)<.003f,
                    "Staggered plots did not preserve the actual shared spans.");
                // Test the side-to-rear case by rotating a rear fence toward a.
                Setup(other,false);
                foreach(var panelItem in other.boundaries)panelItem.expandable=panelItem.y==6;
                b.origin=new Vector2(26,12);b.right=Vector2.up;
                Solve(a,b);
                Require(a.gardens!=null&&b.gardens!=null&&Mathf.Abs(Vertical(17.6f,a)-4)<.003f,
                    "Rear and side gardens did not meet.");
                Setup(other,false);b.right=Vector2.right;

                template.boundaries[5].expandable=false;
                b.origin=new Vector2(20,10);Solve(a,b);Require(a.gardens!=null&&!a.gardens[0].Removes(new Vector2(4,3))&&
                    a.gardens[0].Removes(new Vector2(4,5)),"Fixed panel was displaced.");
                template.boundaries.RemoveAt(0);
                Solve(a,b);Require(a.gardens==null,"An open garden expanded.");
                Setup(template,true);template.allowMirroredPlots=true;
                a.count=2;a.pair=true;a.firstMirrored=true;a.span=8;
                roads.Add(new Vector2(3,0),new Vector2(3,64),2);
                roads.Add(new Vector2(25,0),new Vector2(25,64),2);
                Solve(a);Require(a.gardens?.Length==2&&Vertical(5,a)==4&&Vertical(23,a)==4&&Vertical(14,a)==0,
                    "Mirrored pair moved its party boundary.");
                a.pair=false;a.count=3;a.span=12;
                Solve(a);Require(a.gardens?.Length==1&&a.gardens[0].member==2,"Internal terrace grew.");
                Setup(template,true);style.gateLeaf=panel;
                template.boundaries.RemoveAt(5);
                template.boundaries.Add(new BuildingBoundary{x=4,y=2,vertical=true,kind=BoundaryKind.Gate,style=style});
                template.boundaries.Add(new BuildingBoundary{x=4,y=3,vertical=true,style=style});
                a=Lot(template,10,10);Solve(a);
                Require(a.gardens!=null&&!a.gardens[0].Removes(new Vector2(4,2.5f)),"Gate moved.");
                Setup(template,true);roads=new TownshipPlanner.GardenRoads();
                a=Lot(template,117,10);b=Lot(other,129,10);a.owner=0;b.owner=1;
                TownshipPlanner.ResolveGardens(new[]{a,b},roads,250);
                Require(Vertical(125,a,b)==4&&a.owner==0&&b.owner==1,"Duplicate seam across chunks.");
                // Exercise float precision at the far side of a 2 km town.
                // The seed drives these synthetic pairs, not a town layout.
                var rng=new System.Random(5616);
                for(int i=0;i<1000;i++){
                    float theta=(float)rng.NextDouble()*Mathf.PI*2;
                    var axis=new Vector2(Mathf.Cos(theta),Mathf.Sin(theta));
                    a=Lot(template,1700,1800);a.right=axis;
                    b=Lot(other,0,0);
                    float turn=(float)rng.NextDouble()*.26f-.13f;
                    b.right=axis*Mathf.Cos(turn)+a.Away*Mathf.Sin(turn);
                    b.origin=a.origin+axis*(5+28*(float)rng.NextDouble())+a.Away*4-b.Away*4;
                    TownshipPlanner.ResolveGardens(new[]{a,b},roads,2000);
                    Require(a.gardens!=null&&b.gardens!=null,"Missing rotated pair "+i);
                    bool Matches(Vector2 v)=>Array.Exists(b.gardens[0].outline,p=>Vector2.Distance(
                        b.origin+b.right*p.x+b.Away*p.y,a.origin+axis*v.x+a.Away*v.y)<.003f);
                    Require(Array.Exists(a.gardens[0].lines,line=>Mathf.Abs(line.a.y-line.b.y)>1&&
                        Matches(line.a)&&Matches(line.b)),"Shared endpoints diverged at pair "+i);
                }
            }finally{
                UnityEngine.Object.DestroyImmediate(template);UnityEngine.Object.DestroyImmediate(other);
                UnityEngine.Object.DestroyImmediate(style);UnityEngine.Object.DestroyImmediate(panel);
            }
            Debug.Log("Greenbelt ownership, enclosure, kerb, frontage, industrial buffer and post checks passed.");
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
