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
                    foreach(var line in plan.lines)ValidateGardenLine(t,line);
                }
                bool mixed=row.members!=null && row.members.Length>0;
                Require(!mixed || row.members.Length==row.count,"Incomplete terrace manifest.");
                Require(!TownshipPlanner.RepeatedTerrace(row),"Three consecutive identical terrace prefabs. Update the building mockup.");
                Require(!row.pair || row.count%2==0,"Incomplete mirrored pair.");
                int width=2*row.gap,depth=0;
                for(int j=0;j<row.count;j++)
                {
                    var t=row.At(j);
                    Require(t && t.visualPrefab,"Missing Workshop reference. Refresh catalogue and re-bake.");
                    Require(!row.pair || j%2==0 || t==row.At(j-1),"Mirrored pair must share a template.");
                    Require(!mixed || t.TerracedPlacement,"Invalid terrace member.");
                    Require(!t.TerracedPlacement || row.count>=Mathf.Max(3,t.minimumTerraceLength),"Incomplete terrace.");
                    Require(!t.uniquePerChunk || ((row.count==1||mixed) && exclusive.Add((row.owner,t))),"Repeated unique template.");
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

        internal static void ValidateGardenLine(BuildingTemplate template,TownshipPayload.GardenLine line){
            TownshipPlanner.GardenFenceSource(template,line.source);
            Require(TownshipPlanner.HasGardenLineLength(line.a,line.b),
                "Invalid garden fence length. Refresh the building mockup.");
        }

        [MenuItem("Aftermath/Checks/Party fence masks")]
        static void CheckPartyFenceMasks(){
            var model=new GameObject("Party fence check");
            var style=ScriptableObject.CreateInstance<BoundaryStyle>();
            var t=ScriptableObject.CreateInstance<BuildingTemplate>();
            try{
                style.panel=model;t.width=8;t.height=23;t.category=BuildingCategory.Detached;t.rearGardenMask=true;
                for(int y=0;y<25;y++)foreach(int x in new[]{0,8})
                    t.boundaries.Add(new BuildingBoundary{x=x,y=y,vertical=true,style=style});
                for(int x=0;x<8;x++)t.boundaries.Add(new BuildingBoundary{x=x,y=25,style=style});
                Require(t.ContainsGarden(0,24)&&!t.Contains(0,24)&&!t.ContainsGarden(0,25),"Protected versus soft grid.");
                foreach(var f in new[]{Frontage.South,Frontage.North,Frontage.East,Frontage.West}){
                    var r=BuildingSurfaceMaskCell.GardenRect(8,23,f,true);
                    Require(r.width*r.height==8*23+2*(f==Frontage.South||f==Frontage.North?8:23),"Wrong mask orientation.");
                }
                TownshipBake.Row Make(Vector2 origin,Vector2 right)=>new TownshipBake.Row{template=t,origin=origin,right=right,count=1,depth=23,width=8,span=8};
                var a=Make(new Vector2(10,10),Vector2.right);
                var b=Make(new Vector2(18,59),Vector2.left); // 3 m between protected rears, 1 m overlap
                TownshipPlanner.ResolvePartyGardens(new[]{a,b});
                Require(Mathf.Abs(a.gardens[0].outline[2].y-24.5f)<.002f&&
                    Mathf.Abs(b.gardens[0].outline[2].y-24.5f)<.002f,"Rear split moved outside overlap.");
                float RearLength(TownshipBake.Row row){
                    float length=0;
                    foreach(var line in row.gardens[0].lines)
                        if(Mathf.Abs(line.a.y-line.b.y)<.001f&&line.a.y>23)length+=Vector2.Distance(line.a,line.b);
                    return length;
                }
                Require(Mathf.Abs(RearLength(a)+RearLength(b)-8)<.001f,"Duplicate shared rear fence.");
                b=Make(new Vector2(18,10),Vector2.right);
                TownshipPlanner.ResolvePartyGardens(new[]{a,b});
                float seam=0;
                foreach(var row in new[]{a,b})foreach(var line in row.gardens[0].lines){
                    float x=row.origin.x+line.a.x;
                    if(Mathf.Abs(x-18)<.002f&&Mathf.Abs(line.a.x-line.b.x)<.002f)seam+=Vector2.Distance(line.a,line.b);
                }
                Require(Mathf.Abs(seam-25)<.001f,"Duplicate side fence.");
                TownshipPlanner.ResolvePartyGardens(new[]{a});
                Require(Mathf.Abs(a.gardens[0].outline[2].y-25)<.002f,"Isolated authored garden changed.");
                Debug.Log("Party fence mask geometry checks passed.");
            }finally{UnityEngine.Object.DestroyImmediate(t);UnityEngine.Object.DestroyImmediate(style);UnityEngine.Object.DestroyImmediate(model);}
        }

        [MenuItem("Aftermath/Checks/Party side merge")]
        static void CheckPartySideMerge(){
            var model=new GameObject("Side merge check");
            var style=ScriptableObject.CreateInstance<BoundaryStyle>();
            var t=ScriptableObject.CreateInstance<BuildingTemplate>();
            try{
                style.panel=model;t.width=8;t.height=8;t.category=BuildingCategory.Detached;
                for(int y=0;y<8;y++)foreach(int x in new[]{0,8})
                    t.boundaries.Add(new BuildingBoundary{x=x,y=y,vertical=true,style=style});
                for(int x=0;x<8;x++)foreach(int y in new[]{0,8})
                    t.boundaries.Add(new BuildingBoundary{x=x,y=y,style=style});
                TownshipBake.Row Make(Vector2 origin,Vector2 right)=>new TownshipBake.Row{
                    template=t,origin=origin,right=right,count=1,depth=8,width=8,span=8,route=1};
                var a=Make(new Vector2(10,10),Vector2.right);
                var b=Make(new Vector2(18,10),Vector2.right);
                void Shared(TownshipBake.Row left,TownshipBake.Row right){
                    // Reverse input order to prove the anchor is not chosen by ID.
                    TownshipPlanner.ResolvePartyGardens(new[]{right,left});
                    Require(left.gardens!=null&&right.gardens!=null,"Missing side merge.");
                    Require(left.gardens[0].Removes(new Vector2(8,4)),"Left side was not removed.");
                    Require(right.gardens[0].Removes(new Vector2(0,4)),"Anchor was not published.");
                    float seam=0;
                    foreach(var line in right.gardens[0].lines)
                        if(Mathf.Abs(line.a.x)<.002f&&Mathf.Abs(line.b.x)<.002f)
                            seam+=Vector2.Distance(line.a,line.b);
                    Require(Mathf.Abs(seam-8)<.002f,"Expected exactly one anchor fence.");
                }
                Shared(a,b);
                Require(a.gardens[0].outline.Length==4&&b.gardens[0].outline.Length==4,"Touching plots changed shape.");
                var tilt=new Vector2(Mathf.Cos(4*Mathf.Deg2Rad),-Mathf.Sin(4*Mathf.Deg2Rad));
                b=Make(new Vector2(18.3f,10),tilt);
                Shared(a,b);
                Require(b.gardens[0].outline.Length==4&&TownshipPayload.InGarden(a.gardens,new Vector2(8.25f,4)),
                    "Anchor moved or the narrow sliver was not claimed.");
                int joins=0;
                foreach(var line in a.gardens[0].lines)
                    if(Mathf.Max(line.a.x,line.b.x)>8.002f)joins++;
                Require(joins==2,"Missing front/rear connecting fence extensions.");
                b=Make(new Vector2(19.3f,10),tilt);
                TownshipPlanner.ResolvePartyGardens(new[]{a,b});
                Require(a.gardens==null&&b.gardens==null,"Wide gap should stay open.");
                b=Make(new Vector2(18.3f,10),tilt);b.route=2;
                TownshipPlanner.ResolvePartyGardens(new[]{a,b});
                Require(a.gardens==null&&b.gardens==null,"Merged across different streets.");
                Debug.Log("Party side merge checks passed.");
            }finally{UnityEngine.Object.DestroyImmediate(t);UnityEngine.Object.DestroyImmediate(style);UnityEngine.Object.DestroyImmediate(model);}
        }
        [MenuItem("Aftermath/Checks/Garden fence publication")]
        static void CheckGardenFencePublication(){
            var template=ScriptableObject.CreateInstance<BuildingTemplate>();
            var style=ScriptableObject.CreateInstance<BoundaryStyle>();
            var alternate=ScriptableObject.CreateInstance<BoundaryStyle>();
            try{
                template.boundaries=new List<BuildingBoundary>{
                    new BuildingBoundary{style=style},new BuildingBoundary{style=alternate},
                    new BuildingBoundary{style=style,flipDirection=true},new BuildingBoundary{kind=BoundaryKind.Gate,style=style},
                    new BuildingBoundary{kind=BoundaryKind.Bollard,style=style},null
                };
                var stations=TownshipPlanner.FenceSplitStations(new List<float>{1,.5f,.50001f,0,.5f,.99995f,.00005f,.75f},10);
                Require(stations.Count==4&&stations[0]==0&&stations[1]==.5f&&stations[2]==.75f&&stations[3]==1,
                    "Duplicate or endpoint-adjacent style stations survived.");
                var shortStations=TownshipPlanner.FenceSplitStations(new List<float>{.5f},.0015f);
                Require(shortStations.Count==2&&shortStations[0]==0&&shortStations[1]==1,
                    "A short fence lost its endpoints.");

                var lines=new List<TownshipPayload.GardenLine>();
                TownshipPlanner.AppendLine(lines,template,Vector2.zero,Vector2.right,0);
                TownshipPlanner.AppendLine(lines,template,Vector2.right,Vector2.right,1);
                TownshipPlanner.AppendLine(lines,template,Vector2.right,Vector2.right*1.0005f,1);
                Require(lines.Count==1,"Degenerate garden fences were published.");
                TownshipPlanner.AppendLine(lines,template,Vector2.right,Vector2.right*2,0);
                TownshipPlanner.AppendLine(lines,template,Vector2.right*2,Vector2.right*3,1);
                TownshipPlanner.AppendLine(lines,template,Vector2.right*3,Vector2.right*4,2);
                Require(lines.Count==3&&lines[0].b==Vector2.right*2&&lines[1].source==1&&lines[2].source==2,
                    "Valid fences failed to merge or preserve the authored style/flip.");
                foreach(var line in lines)ValidateGardenLine(template,line);
                void Reject(int source,Vector2 end,string message){
                    bool rejected=false;
                    try{ValidateGardenLine(template,new TownshipPayload.GardenLine{a=Vector2.zero,b=end,source=source});}
                    catch(InvalidOperationException ex){rejected=ex.Message.Contains(message);}
                    Require(rejected,"Invalid garden fence was not rejected: "+message);
                }
                Reject(-1,Vector2.right,"index");
                Reject(template.boundaries.Count,Vector2.right,"index");
                Reject(3,Vector2.right,"not a fence");
                Reject(4,Vector2.right,"not a fence");
                Reject(5,Vector2.right,"not a fence");
                Reject(0,Vector2.zero,"length");
                Reject(0,Vector2.right*.0005f,"length");
                var posts=TownshipPlanner.FenceStations(Vector2.zero,Vector2.right*.0015f,2,new List<Vector2>());
                Require(posts.Length==2&&posts[0]==0&&posts[1]==1,"Short fence support endpoints were lost.");
            }finally{
                UnityEngine.Object.DestroyImmediate(template);
                UnityEngine.Object.DestroyImmediate(style);
                UnityEngine.Object.DestroyImmediate(alternate);
            }
            Debug.Log("Garden fence publication checks passed.");
        }

        [MenuItem("Aftermath/Checks/Boundary preview and bake parity")]
        static void CheckBoundaryParity(){
            var source=Selection.activeObject as TownshipBake;
            Require(source&&source.plan&&source.rows!=null,"Select a saved Packed_<seed> building mockup.");
            var copy=UnityEngine.Object.Instantiate(source);
            try{
                var rules=source.plan.rules;
                var config=source.BoundaryConfig();
                var roads=TownshipPlanner.BoundaryRoads(source.plan.routes,rules);
                var preview=TownshipPlanner.PreviewBoundaries(copy.rows,roads,rules.Size,rules.plotBuffer,config);
                var diagnostics=new List<TownshipPayload.PlotDiagnostic>();
                TownshipPlanner.ResolveGardens(copy.rows,roads,rules.Size,rules.plotBuffer,diagnostics:diagnostics,config:config);
                int id=0,lines=0;
                foreach(var plot in preview){
                    var row=copy.rows[plot.row];
                    TownshipPayload.Garden? garden=null;
                    if(row.gardens!=null)foreach(var g in row.gardens)if(g.member==plot.member){garden=g;break;}
                    Require(diagnostics[id].row==plot.row&&diagnostics[id].member==plot.member,"Diagnostic order differs.");
                    id++;
                    if(!garden.HasValue){
                        Require(plot.final.Length==plot.original.Length,"Missing changed ownership polygon.");
                        for(int k=0;k<plot.final.Length;k++)
                            Require(Vector2.Distance(plot.final[k],plot.original[k])<.002f,"Unpublished changed plot.");
                        continue;
                    }
                    var plan=garden.Value;
                    Require(plan.outline.Length==plot.final.Length,"Different vertex count in R"+plot.row+"/P"+plot.member);
                    for(int k=0;k<plot.final.Length;k++){
                        var point=plan.outline[k];
                        var world=row.origin+row.right*(plan.offset+point.x)+row.Away*point.y;
                        Require(Vector2.Distance(world,plot.final[k])<.002f,"Preview/bake ownership mismatch.");
                    }
                    foreach(var line in plan.lines){ValidateGardenLine(row.At(plot.member),line);lines++;}
                }
                Require(id==diagnostics.Count,"Diagnostic count differs.");
                if(source.authoredGardens)
                    Debug.Log("Production uses authored gardens. This check compares the expanded Lab preview with its publication path only.");
                else if(!string.IsNullOrEmpty(source.boundarySettings))
                    for(int r=0;r<copy.rows.Length;r++)
                        Require(JsonUtility.ToJson(source.rows[r])==JsonUtility.ToJson(copy.rows[r]),
                            "Saved row differs from current Workshop inputs or Lab solution: R"+r+". Rebuild mockup.");
                else Debug.LogWarning("Selected town predates Boundary Integration. Replay parity passed, but rebuild the mockup to check saved payload parity.");
                Debug.Log($"Boundary parity passed: {id} plots, {lines} resolved fence lines, settings {JsonUtility.ToJson(config)}.");
            }finally{UnityEngine.Object.DestroyImmediate(copy);}
        }

        // Historical V4 solver assertions are retained as a reference, not run
        // against the deliberately different Lab ownership rules.
        static void CheckGardenRuns(){
            var style=ScriptableObject.CreateInstance<BoundaryStyle>();
            var panel=new GameObject("Greenbelt check");
            var template=ScriptableObject.CreateInstance<BuildingTemplate>();
            var other=ScriptableObject.CreateInstance<BuildingTemplate>();
            var blocker=ScriptableObject.CreateInstance<BuildingTemplate>();
            var alternate=ScriptableObject.CreateInstance<BoundaryStyle>();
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
                var issues=new List<string>();
                var diagnostics=new List<TownshipPayload.PlotDiagnostic>();
                string Signature(TownshipBake.Row[] rows){
                    var values=new List<string>();
                    foreach(var row in rows){
                        values.Add(row.gardens==null?"none":row.gardens.Length.ToString());
                        if(row.gardens==null)continue;
                        foreach(var g in row.gardens){
                            values.Add(g.member+":"+g.offset);
                            foreach(var v in g.outline)values.Add(v.x.ToString("R")+","+v.y.ToString("R"));
                            foreach(var v in g.removed)values.Add(v.x.ToString("R")+","+v.y.ToString("R")+","+v.z.ToString("R")+","+v.w.ToString("R"));
                            foreach(var l in g.lines){
                                values.Add(l.source+":"+l.a.x.ToString("R")+","+l.a.y.ToString("R")+":"+l.b.x.ToString("R")+","+l.b.y.ToString("R"));
                                values.Add(l.omit==null?"null":string.Join(",",l.omit));
                                values.Add(l.stations==null?"null":string.Join(",",Array.ConvertAll(l.stations,v=>v.ToString("R"))));
                            }
                        }
                    }
                    return string.Join("|",values);
                }
                void CaptureCheck(TownshipBake.Row[] rows,TownshipPlanner.GardenRoads street,int size,float margin=0){
                    TownshipPlanner.ResolveGardens(rows,street,size,margin,issues:issues);
                    Require(issues.Count==0,string.Join(", ",issues));
                    var before=Signature(rows);
                    TownshipPlanner.ResolveGardens(rows,street,size,margin,diagnostics:diagnostics);
                    Require(before==Signature(rows),"Diagnostic capture changed baked garden or fence data.");
                    int id=0;
                    for(int r=0;r<rows.Length;r++){
                        var row=rows[r];int offset=row.gap;
                        for(int m=0;m<row.count;m++){
                            var record=diagnostics[id++];
                            int w=TownshipBake.Row.WidthOf(row.At(m)),h=TownshipBake.Row.DepthOf(row.At(m));
                            Require(record.row==r&&record.member==m&&record.original.Length==4,"Diagnostic index mismatch.");
                            Require(Vector2.Distance(record.original[0],row.origin+row.right*offset)<.001f&&
                                Vector2.Distance(record.original[2],row.origin+row.right*(offset+w)+row.Away*h)<.001f,"Authored plot transform mismatch.");
                            offset+=w;
                        }
                    }
                    Require(id==diagnostics.Count,"Diagnostic member count mismatch.");
                }
                void Solve(params TownshipBake.Row[] rows)=>CaptureCheck(rows,roads,64);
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
                Solve(a);Require(a.gardens==null,"An open field attracted a fence.");
                Require(diagnostics[0].proposed.Count==0,"An open field acquired a proposed strip.");
                var concave=new[]{new Vector2(0,0),new Vector2(3,0),new Vector2(3,1),new Vector2(1,1),new Vector2(1,3),new Vector2(0,3)};
                var triangles=TownshipPayload.DebugTriangles(concave);
                float sum=0;
                for(int n=0;n<triangles.Length;n+=3){
                    var u=concave[triangles[n+1]]-concave[triangles[n]];
                    var v=concave[triangles[n+2]]-concave[triangles[n]];
                    sum+=(u.x*v.y-u.y*v.x)*.5f;
                }
                Require(Mathf.Abs(sum-5)<.0001f,"Concave ownership fill covers the wrong area.");
                var zero=Vector2.zero;var east=new Vector2(2,0);var north=new Vector2(0,2);
                Require(TownshipPayload.DebugIntersection(zero,east,north,zero,east,north).Length==3,
                    "Coincident ownership was not highlighted.");
                Require(TownshipPayload.DebugIntersection(zero,east,north,east,new Vector2(2,2),north).Length==0,
                    "A shared edge was incorrectly highlighted as overlap.");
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
                Require(diagnostics[0].proposed.Count>0,"A rejected candidate was missing from the red overlay.");
                Setup(template,true);
                Setup(other,false);b.origin=new Vector2(22,10);
                a.owner=0;b.owner=1;
                Solve(a,b);Check(18);
                Require(diagnostics[0].proposed.Count>0&&diagnostics[1].proposed.Count>0,
                    "One side of a cross-chunk proposal was missing.");
                Require(diagnostics[0].overlaps.Count==0&&diagnostics[1].overlaps.Count==0,
                    "A shared boundary was flagged as an ownership overlap.");
                bool CandidateContains(int owner,Vector2 p)=>diagnostics[owner].expanded.Exists(
                    cell=>TownshipPayload.InPolygon(cell.points,p));
                Require(CandidateContains(0,new Vector2(18,14))&&CandidateContains(1,new Vector2(18,14)),
                    "Orange candidates were divided before the ownership stage.");
                foreach(var d in diagnostics)foreach(var proposal in d.proposed){
                    var p=proposal.points;
                    Require(p.Length==4&&Vector2.Distance(p[1]-p[0],p[2]-p[3])<.002f,
                        "Raw red sweep did not retain parallel full-width orientation.");
                }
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
                Require(a.gardens!=null&&b.gardens!=null&&c.gardens!=null,
                    "The staggered three-owner competition failed to discover land.");
                // Test the side-to-rear case by rotating a rear fence toward a.
                Setup(other,false);
                foreach(var panelItem in other.boundaries)panelItem.expandable=panelItem.y==6;
                b.origin=new Vector2(26,12);b.right=Vector2.up;
                Solve(a,b);
                Require(a.gardens!=null&&b.gardens!=null&&Mathf.Abs(Vertical(17f,a)-4)<.003f,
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
                Solve(a);Require(a.gardens?.Length==2&&Mathf.Abs(Vertical(5,a)-4)<.003f&&Mathf.Abs(Vertical(23,a)-4)<.003f&&Vertical(14,a)==0,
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

                // Whole-run V3: a 12m side with a nearer fixed receiver
                // across only part of its length. The entire fence must
                // move to the first clear bearing rather than buy strips.
                void Long(BuildingTemplate t,bool right,bool movable){
                    Setup(t,right);t.height=14;
                    t.boundaries.RemoveAll(item=>!item.vertical&&item.y==6);
                    for(int x=0;x<4;x+=2)t.boundaries.Add(new BuildingBoundary{x=x,y=14,span=2,style=style,extendable=true});
                    for(int y=6;y<14;y+=2)foreach(int x in new[]{0,4})
                        t.boundaries.Add(new BuildingBoundary{x=x,y=y,vertical=true,span=2,style=style,
                            expandable=movable&&(x==4)==right,extendable=true});
                    if(!movable)foreach(var item in t.boundaries)item.expandable=false;
                }
                Long(template,true,true);Long(other,true,false);
                Setup(blocker,true);foreach(var item in blocker.boundaries)item.expandable=false;
                a=Lot(template,10,10);a.depth=14;
                b=Lot(other,28,10);b.depth=14;
                var obstruction=Lot(blocker,18,15);
                roads=new TownshipPlanner.GardenRoads();
                Solve(a,b,obstruction);
                Require(a.gardens?.Length==1&&a.gardens[0].removed.Length==1&&
                    !TownshipPayload.InGarden(a.gardens,new Vector2(9,7)),
                    "The nearer receiver's authored land was claimed.");
                foreach(var candidate in diagnostics[0].proposed){
                    Require(Array.Exists(candidate.points,p=>Vector2.Distance(p,new Vector2(14,12))<.003f)&&
                        Array.Exists(candidate.points,p=>Vector2.Distance(p,new Vector2(14,24))<.003f),
                        "Red diagnostic proposed an interior base fragment.");
                }
                // A protected entrance crosses the middle of the authored
                // edge; no positive-width full convex move is possible.
                // Previously the top/bottom free intervals could grow alone.
                obstruction.origin=new Vector2(19,20);obstruction.right=Vector2.down;
                obstruction.apron=new float[]{5,5,5,5,5};
                Solve(a,b,obstruction);
                Require(diagnostics[0].proposed.Count>0&&
                    !TownshipPayload.InGarden(a.gardens,new Vector2(8,8)),
                    "A protected approach was claimed.");
                // An artwork/flip change is not an ownership permission
                // change. Both styles must survive one continuous road seam.
                alternate.panel=panel;alternate.twoMetrePanel=panel;alternate.post=panel;alternate.usePosts=true;
                foreach(var item in template.boundaries)if(item.vertical&&item.x==4&&item.y>=8){
                    item.style=alternate;item.flipDirection=true;
                }
                roads.Add(new Vector2(22,0),new Vector2(22,64),2);
                Solve(a);
                Require(a.gardens?.Length==1&&a.gardens[0].removed.Length==1&&
                    a.gardens[0].outline.Length==6&&Mathf.Abs(Vertical(20,a)-12)<.003f,
                    "Rendering style change fragmented plot ownership.");
                Require(Array.Exists(a.gardens[0].lines,l=>template.boundaries[l.source].style==alternate)&&
                    Array.Exists(a.gardens[0].lines,l=>template.boundaries[l.source].style==style),
                    "Whole-run move discarded authored fence artwork.");
                roads=new TownshipPlanner.GardenRoads();

                // Packed_5616, chunk 52. Zero-based rows 581, 667–669.
                // Retain measured row transforms, aprons and road samples.
                // Reconstruct runs from the removal masks. The referenced
                // templates aren't embedded, so use a single test style.
                void House(BuildingTemplate t,int w,bool pair){
                    t.width=w;t.height=19;t.boundaries.Clear();
                    for(int x=0;x<w;x++)foreach(int y in new[]{5,19})
                        t.boundaries.Add(new BuildingBoundary{x=x,y=y,style=style,extendable=true,expandable=y==19});
                    for(int y=5;y<19;y++)foreach(int x in new[]{0,w})
                        t.boundaries.Add(new BuildingBoundary{x=x,y=y,vertical=true,style=style,extendable=true,
                            expandable=pair?x==w:x==0||y>=16});
                }
                template.category=BuildingCategory.SemiDetached;
                House(template,13,true);House(other,14,false);
                other.visualPrefab=panel;
                var ground=new WorkshopStorey();
                meta.storeys=new[]{ground};
                for(int y=0;y<16;y++)ground.walls.Add(new WorkshopWall{x=14,y=y,vertical=true});
                var row581=new TownshipBake.Row{origin=new Vector2(604.6937f,827.0425f),right=new Vector2(0.87352544f,0.4867784f),
                    owner=52,span=32,depth=19,gap=3,count=2,template=template,pair=true,firstMirrored=true,
                    apron=new float[]{1.7459242f,1.6860595f,1.6261117f,1.5662172f,1.5062162f,1.446132f,1.3860478f,1.3259873f,1.2659032f,1.2058724f,1.1457883f,1.0857041f,1.026195f,0.96690536f,0.907586f,0.8482963f,0.7890066f,0.7296872f,0.6703975f,0.6111078f,0.65f,0.74134433f,0.832659f,0.92400336f,1.015318f,1.1066326f,1.1979771f,1.2892916f,1.380636f,1.4719507f,1.5632653f,1.6546097f,1.7459244f}};
                var row667=new TownshipBake.Row{origin=new Vector2(580.0183f,850.10675f),right=new Vector2(0.6926625f,-0.72126186f),
                    owner=52,span=14,depth=19,gap=0,count=1,template=other,
                    apron=new float[]{0.6500002f,0.6529535f,0.6558645f,0.6587755f,0.66172874f,0.6646398f,0.6675948f,0.66541064f,0.6631842f,0.6610018f,0.6587754f,0.65659297f,0.65436655f,0.65222645f,0.65f}};
                var row668=new TownshipBake.Row{origin=new Vector2(570.0992f,860.60443f),right=new Vector2(0.6866737f,-0.7269658f),
                    owner=52,span=14,depth=19,gap=0,count=1,template=other,
                    apron=new float[]{0.6500004f,0.6532766f,0.65655035f,0.6598266f,0.66314465f,0.6642614f,0.6634355f,0.6626072f,0.6617813f,0.66099733f,0.6601715f,0.6593875f,0.65856165f,0.6553593f,0.65f}};
                var row669=new TownshipBake.Row{origin=new Vector2(560.1175f,871.32117f),right=new Vector2(0.6814384f,-0.7318755f),
                    owner=52,span=14,depth=19,gap=0,count=1,template=other,
                    apron=new float[]{0.6500006f,0.6537f,0.6573994f,0.66105413f,0.6616004f,0.6614981f,0.66148216f,0.6613799f,0.6613223f,0.6612617f,0.66120404f,0.6611018f,0.6578048f,0.65385926f,0.65f}};
                var savedRoads=new TownshipPlanner.GardenRoads();
                void Road(params Vector2[] path){
                    for(int i=1;i<path.Length;i++)savedRoads.Add(path[i-1],path[i],4.2f);
                }
                Road(new Vector2(576.37946f,802.76825f),
                    new Vector2(583.15186f,807.02673f),
                    new Vector2(589.914f,811.3015f),
                    new Vector2(596.6672f,815.5904f),
                    new Vector2(603.4135f,819.89f),
                    new Vector2(610.1558f,824.196f),
                    new Vector2(616.8975f,828.5029f),
                    new Vector2(623.6425f,832.8047f),
                    new Vector2(630.47296f,835.82996f),
                    new Vector2(637.3034f,838.8552f),
                    new Vector2(644.1338f,841.88055f));
                Road(new Vector2(603.4135f,819.89f),
                    new Vector2(597.82574f,825.6151f),
                    new Vector2(592.238f,831.3402f),
                    new Vector2(586.6502f,837.0653f),
                    new Vector2(581.09625f,842.8232f),
                    new Vector2(575.5719f,848.6095f));
                var savedRows=new[]{row581,row667,row668,row669};
                void Replay(){
                    CaptureCheck(savedRows,savedRoads,1000,5);
                    Require(diagnostics.Exists(d=>d.proposed.Count>0),"Lichwick fixture has no recorded proposals.");
                }
                Replay();
                Require(row581.gardens!=null&&Array.Exists(row581.gardens,g=>g.member==0),
                    "Measured Lichwick side failed to expand.");
                Require(diagnostics[0].expanded.Count>1,"Measured Lichwick lacks an expanded candidate.");
                string savedSignature=Signature(savedRows);
                Replay();
                Require(savedSignature==Signature(savedRows),"Non-deterministic Lichwick corner.");
                other.visualPrefab=null;
                Setup(template,true);Setup(other,false);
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
                    TownshipPlanner.ResolveGardens(new[]{a,b},roads,2000,issues:issues);
                    Require(issues.Count==0,string.Join(", ",issues));
                    Require(a.gardens!=null&&b.gardens!=null,"Missing rotated pair "+i);
                    bool Matches(Vector2 v){
                        var point=a.origin+axis*v.x+a.Away*v.y;
                        var loop=b.gardens[0].outline;
                        for(int k=0;k<loop.Length;k++){
                            var start=b.origin+b.right*loop[k].x+b.Away*loop[k].y;
                            var end=b.origin+b.right*loop[(k+1)%loop.Length].x+b.Away*loop[(k+1)%loop.Length].y;
                            var d=end-start;float t=Vector2.Dot(point-start,d)/d.sqrMagnitude;
                            if(Vector2.Distance(point,start+d*Mathf.Clamp01(t))<.003f)return true;
                        }
                        return false;
                    }
                    Require(Array.Exists(a.gardens[0].lines,line=>Mathf.Abs(line.a.y-line.b.y)>1&&
                        Matches(Vector2.Lerp(line.a,line.b,.25f))&&Matches(Vector2.Lerp(line.a,line.b,.75f))),"Shared seam diverged at pair "+i);
                }
            }finally{
                UnityEngine.Object.DestroyImmediate(template);UnityEngine.Object.DestroyImmediate(other);
                UnityEngine.Object.DestroyImmediate(blocker);UnityEngine.Object.DestroyImmediate(alternate);
                UnityEngine.Object.DestroyImmediate(style);UnityEngine.Object.DestroyImmediate(panel);
            }
            Debug.Log("Greenbelt land discovery, collective ownership, kerb, frontage, Lichwick and post checks passed.");
        }

        [Serializable] sealed class BoundaryCapture {
            public Rules rules;
            public string boundarySettings;
            public Route[] routes;
            public List<BoundaryRow> rows=new List<BoundaryRow>();
            public List<TownshipPayload.PlotDiagnostic> stages=new List<TownshipPayload.PlotDiagnostic>();
            public List<string> issues=new List<string>();
        }
        [Serializable] sealed class BoundaryRow {
            public int owner,gap;
            public Vector2 origin,right;
            public bool pair,firstMirrored;
            public float[] apron;
            public List<BoundaryMember> members=new List<BoundaryMember>();
            public TownshipPayload.Garden[] before,after;
        }
        [Serializable] sealed class BoundaryMember {
            public string template;
            public int width,height;
            public Frontage frontage;
            public List<Vector4> walls=new List<Vector4>();
            public List<Vector2Int> floors=new List<Vector2Int>();
            public List<PanelInput> panels=new List<PanelInput>();
        }
        [Serializable] struct PanelInput {
            public Vector2Int start,end;
            public BoundaryKind kind;
            public FenceGroup fenceGroup;
            public bool expandable,extendable,flip,model;
            public string style;
        }

        [MenuItem("Aftermath/Checks/Replay selected Township boundaries")]
        static void ReplayBoundaries(){
            var source=Selection.activeObject as TownshipBake;
            Require(source&&source.plan&&source.rows!=null,"Select the saved Packed_<seed> bake before rebuilding.");
            var rules=source.plan.rules;
            string path=EditorUtility.SaveFilePanel("Save boundary comparison","",$"Boundaries-{rules.seed}","json");
            if(string.IsNullOrEmpty(path))return;
            var capture=new BoundaryCapture{rules=rules,routes=source.plan.routes,boundarySettings=JsonUtility.ToJson(source.BoundaryConfig())};
            var copy=UnityEngine.Object.Instantiate(source);
            try{
                var roads=TownshipPlanner.BoundaryRoads(capture.routes,rules);
                TownshipPlanner.ResolveGardens(copy.rows,roads,rules.Size,rules.plotBuffer,issues:capture.issues,diagnostics:capture.stages,config:copy.BoundaryConfig());
                int changed=0;
                for(int i=0;i<copy.rows.Length;i++){
                    var row=source.rows[i];
                    var item=new BoundaryRow{owner=row.owner,origin=row.origin,right=row.right,apron=row.apron,
                        pair=row.pair,firstMirrored=row.firstMirrored,gap=row.gap,before=row.gardens,after=copy.rows[i].gardens};
                    if(JsonUtility.ToJson(row)!=JsonUtility.ToJson(copy.rows[i]))changed++;
                    capture.rows.Add(item);
                    for(int m=0;m<row.count;m++){
                        var t=row.At(m);
                        var input=new BoundaryMember{template=t.name,width=t.width,height=t.height,frontage=t.frontage};
                        item.members.Add(input);
                        var meta=t.visualPrefab?t.visualPrefab.GetComponent<WorkshopBuilding>():null;
                        if(meta&&meta.storeys!=null&&meta.storeys.Length>0&&meta.storeys[0]?.walls!=null)
                            foreach(var w in meta.storeys[0].walls)if(w!=null)
                                input.walls.Add(new Vector4(w.Start.x,w.Start.y,w.End.x,w.End.y));
                        if(t.placements!=null)foreach(var f in t.placements)
                            if(f!=null&&f.piece&&f.piece.layer==BuildingLayer.Floor)input.floors.Add(new Vector2Int(f.x,f.y));
                        if(t.boundaries!=null)foreach(var b in t.boundaries)if(b!=null)
                            input.panels.Add(new PanelInput{start=b.Start,end=b.End,kind=b.kind,fenceGroup=b.fenceGroup,expandable=b.expandable,
                                extendable=b.extendable,flip=b.flipDirection,style=AssetDatabase.GetAssetPath(b.style),model=b.Model!=null});
                    }
                }
                System.IO.File.WriteAllText(path,JsonUtility.ToJson(capture));
                var summary=$"Boundary replay for seed {rules.seed}. {changed} changed rows, {capture.issues.Count} findings. {path}";
                if(capture.issues.Count==0)Debug.Log(summary);else Debug.LogWarning(summary);
            }finally{UnityEngine.Object.DestroyImmediate(copy);}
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
