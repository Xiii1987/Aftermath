using System;
using System.Collections.Generic;
using UnityEngine;
using Aftermath.Buildings;
using Aftermath.BuildingWorkshop;
namespace Aftermath.Prototype
{
    // Normalizes every designer template to a south-facing local plot. The plot is
    // allocated only after a viable asset (including its access route) is selected.
    public static class DesignerPlotPacker
    {
        sealed class Design
        {
            public BuildingTemplate asset; public int w,h,weight,side,rear;
            public Vector2Int access,door,interior,exit,min,max;
            public BuildingPlacement[] pieces; public bool[] floor,blocked; public byte[] boundary;
            public BuildingKind kind; public bool paved,mirrored; public Design pair;public int gap; public string terraceEdge;
            public Vector2Int Norm(Vector2Int p){
                var q=UrbanSurfaceConnections.NormalCell(asset,p.x,p.y);
                if(mirrored)q.x=w-1-q.x;
                return q;
            }
            public int Turn=>asset.frontage==Frontage.East?1:asset.frontage==Frontage.North?2:asset.frontage==Frontage.West?3:0;
        }
        static readonly Vector2Int[] dirs={Vector2Int.up,Vector2Int.right,Vector2Int.down,Vector2Int.left};
        static Design Prepare(BuildingTemplate t,bool mirrored=false,bool geometryOnly=false)
        {
            if(t==null||(!geometryOnly&&t.placementWeight<=0)||t.placements==null||!Enum.IsDefined(typeof(Frontage),t.frontage))return null;
            var d=new Design{asset=t,mirrored=mirrored,weight=Mathf.Clamp(t.placementWeight,1,100000),side=t.allowSideExpansion?Mathf.Clamp(t.extraSideTiles,0,40):0,rear=t.allowRearExpansion?Mathf.Clamp(t.extraRearTiles,0,40):0};
            bool flip=t.frontage==Frontage.East||t.frontage==Frontage.West;d.w=flip?t.height:t.width;d.h=flip?t.width:t.height;
            if(d.w<1||d.h<1||d.w>100||d.h>100||!BuildingTemplate.OnFrontage(t.accessCell,t.width,t.height,t.frontage)||!t.Contains(t.entranceCell.x,t.entranceCell.y))return null;
            d.access=d.Norm(t.accessCell);d.door=d.Norm(t.entranceCell);d.floor=new bool[d.w*d.h];d.blocked=new bool[d.floor.Length];d.min=new Vector2Int(100,100);d.max=new Vector2Int(-1,-1);var pieces=new List<BuildingPlacement>();bool door=false;
            var seenLayers=new HashSet<int>();
            foreach(var p in t.placements){if(p==null||p.piece==null||!t.Contains(p.x,p.y)||(int)p.piece.layer<0||(int)p.piece.layer>4)return null;var q=d.Norm(new Vector2Int(p.x,p.y));int i=q.y*d.w+q.x;if(!seenLayers.Add(i+(int)p.piece.layer*d.floor.Length))return null;
                pieces.Add(new BuildingPlacement{x=q.x,y=q.y,piece=p.piece,groundMaterial=p.groundMaterial,rotation=((d.mirrored?-(p.rotation+d.Turn):p.rotation+d.Turn))&3});
                if(p.piece.layer==BuildingLayer.Floor){d.floor[i]=true;d.min=Vector2Int.Min(d.min,q);d.max=Vector2Int.Max(d.max,q);}
                if(p.piece.layer!=BuildingLayer.Roof&&p.piece.blocksMovement)d.blocked[i]=true;
                if(p.piece.layer==BuildingLayer.Structure&&p.piece.isDoor&&q==d.door)door=true;
            }
            var gardenRect=BuildingSurfaceMaskCell.GardenRect(t.width,t.height,t.frontage,t.rearGardenMask);
            var validated=t.boundaries==null?null:new List<BuildingBoundary>();
            if(t.boundaries!=null)foreach(var panel in t.boundaries){
                if(panel==null){validated.Add(null);continue;}
                var copy=panel.Copy();copy.x-=gardenRect.xMin;copy.y-=gardenRect.yMin;validated.Add(copy);
            }
            if(BuildingBoundary.Validate(validated,gardenRect.width,gardenRect.height)!=null)return null;
            d.boundary=new byte[d.floor.Length];
            if(t.boundaries!=null)foreach(var b in t.boundaries)if(b.Blocks)for(int offset=0;offset<b.span;offset++){
                b.Cells(offset,out var a,out var z);
                BoundaryTraversal.Block(d.boundary,d.w,d.h,d.Norm(a),d.Norm(z));
            }
            bool Fence(Vector2Int a,Vector2Int b)=>BoundaryTraversal.Blocked(d.boundary,d.w,d.h,a,b);
            if(Fence(d.access,d.access+Vector2Int.down))return null;
            if(!door||d.max.x<0||d.blocked[d.access.x]||d.blocked[d.door.y*d.w+d.door.x]||!d.floor[d.door.y*d.w+d.door.x])return null;
            // Reachability on the authored land. Exterior pavement is accessible only through its marked access point.
            var reachable=new bool[d.floor.Length];var queue=new Queue<Vector2Int>();queue.Enqueue(d.access);reachable[d.access.x]=true;
            while(queue.Count>0){var p=queue.Dequeue();foreach(var dir in dirs){var n=p+dir;if(n.x<0||n.x>=d.w||n.y<0||n.y>=d.h)continue;int i=n.y*d.w+n.x;if(reachable[i]||d.blocked[i]||Fence(p,n))continue;reachable[i]=true;queue.Enqueue(n);}}
            if(!reachable[d.door.y*d.w+d.door.x])return null;
            bool foundInside=false,foundOutside=false;foreach(var dir in dirs){var n=d.door+dir;if(Fence(d.door,n))continue;if(n.y==-1&&n.x>=0&&n.x<d.w){foundOutside=true;d.exit=n;continue;}if(n.x<0||n.x>=d.w||n.y<0||n.y>=d.h)continue;int i=n.y*d.w+n.x;if(d.blocked[i]||!reachable[i])continue;if(d.floor[i]){if(!foundInside)d.interior=n;foundInside=true;}else{if(!foundOutside)d.exit=n;foundOutside=true;}}
            if(!foundInside||!foundOutside)return null;
            for(int i=0;i<d.floor.Length;i++)if(d.floor[i]&&!d.blocked[i]&&!reachable[i])return null;
            d.pieces=pieces.ToArray();switch(t.category){case BuildingCategory.Shop:d.kind=BuildingKind.Shop;d.paved=true;break;case BuildingCategory.Industrial:d.kind=BuildingKind.Warehouse;d.paved=true;break;default:d.kind=BuildingKind.House;break;}return d;
        }
        // Reuse Workshop validation and orientation without retaining any prefab references.
        public static TownshipStream.Footprint SimulationFootprint(BuildingTemplate template,bool mirror,int extra=0,bool fitted=false,int skipLeft=-1,int skipRight=-1,TownshipPayload.Garden? plan=null)
        {
            var d=Prepare(template,mirror,geometryOnly:true);
            if(d==null) throw new InvalidOperationException("Invalid Township template "+template.name);
            var tiles=new Tile[d.w*d.h];
            for(int i=0;i<tiles.Length;i++)
                tiles[i]=d.blocked[i]?Tile.Wall:d.floor[i]?Tile.Floor:Tile.Garden;
            tiles[d.door.y*d.w+d.door.x]=Tile.Door;
            if(extra>0){
                int height=d.h+extra;
                Array.Resize(ref tiles,d.w*height);
                for(int i=d.w*d.h;i<tiles.Length;i++) tiles[i]=Tile.Garden;
            }
            if(extra>0||skipLeft>=0||skipRight>=0||plan.HasValue){
                int height=d.h+extra;
                d.boundary=new byte[tiles.Length];
                foreach(var panel in template.boundaries){
                    if(panel==null || !panel.Blocks) continue;
                    for(int k=0;k<panel.span;k++){
                        panel.Cells(k,out var u,out var v);
                        var a=d.Norm(u);var b=d.Norm(v);
                        if(plan.HasValue&&panel.kind==BoundaryKind.Fence&&
                            plan.Value.Removes(((Vector2)a+(Vector2)b+Vector2.one)*.5f))continue;
                        if(panel.kind==BoundaryKind.Fence&&a.y==b.y&&((skipLeft>=0&&Mathf.Max(a.x,b.x)==0&&a.y>=skipLeft)||
                            (skipRight>=0&&Mathf.Max(a.x,b.x)==d.w&&a.y>=skipRight)))continue;
                        // Fitted extensions are rasterised from the final world lines in StampSite.
                        if(fitted&&extra>0){
                            if(Mathf.Max(a.y,b.y)!=d.h)BoundaryTraversal.Block(d.boundary,d.w,height,a,b);
                            continue;
                        }
                        int first=Mathf.Max(a.y,b.y)==d.h?extra:0;
                        bool terminal=panel.kind==BoundaryKind.Fence && a.y==d.h-1 && b.y==a.y &&
                            (Mathf.Min(a.x,b.x)==-1 || Mathf.Max(a.x,b.x)==d.w);
                        for(int n=first;n<=(terminal?extra:first);n++)
                            BoundaryTraversal.Block(d.boundary,d.w,height,a+Vector2Int.up*n,b+Vector2Int.up*n);
                    }
                }
            }
            return new TownshipStream.Footprint{width=d.w,depth=d.h+extra,kind=d.kind,tiles=tiles,
                edges=d.boundary,door=d.door,inside=d.interior,exit=d.exit,
                label=template.displayName};
        }

        static int PartySide(Design d){
            var meta=d.asset.visualPrefab?d.asset.visualPrefab.GetComponent<WorkshopBuilding>():null;
            if(meta==null||meta.storeys==null||meta.storeys.Length==0||meta.storeys[0]?.walls==null)return 0;
            int side=0;
            foreach(var wall in meta.storeys[0].walls){
                if(wall==null||!wall.partyWall)continue;
                var a=d.Norm(wall.Start);var b=d.Norm(wall.Start-(wall.vertical?Vector2Int.right:Vector2Int.up));
                int next=a.x==-1||b.x==-1?-1:a.x==d.w||b.x==d.w?1:0;
                if(next==0||side!=0&&next!=side)return 0;side=next;
            }
            return side;
        }
        static string TerraceEdge(Design d){
            var meta=d.asset.visualPrefab?d.asset.visualPrefab.GetComponent<WorkshopBuilding>():null;
            if(!meta||meta.storeys==null||meta.storeys.Length==0)return null;
            var signature=new System.Text.StringBuilder();
            foreach(var level in meta.storeys){
                if(level?.walls==null)return null;
                var left=new SortedSet<int>();var right=new SortedSet<int>();
                foreach(var wall in level.walls){
                    if(wall==null||!wall.partyWall)continue;
                    var a=d.Norm(wall.Start);var b=d.Norm(wall.Start-(wall.vertical?Vector2Int.right:Vector2Int.up));
                    if(a.x==-1||b.x==-1)left.Add(Mathf.Clamp(Mathf.Min(a.y,b.y),0,d.h-1));
                    else if(a.x==d.w||b.x==d.w)right.Add(Mathf.Clamp(Mathf.Min(a.y,b.y),0,d.h-1));
                }
                if(!left.SetEquals(right))return null;
                if(signature.Length==0&&left.Count==0)return null;
                signature.Append('|').Append(string.Join(",",left));
            }
            return d.h+":"+meta.storeyHeight+signature.ToString();
        }
        static bool Pair(Design d,out Design left){
            left=null;var mirror=Prepare(d.asset,true);if(mirror==null)return false;
            int side=PartySide(d);
            if(side==0){
                if(d.asset.category==BuildingCategory.SemiDetached)return false;
                side=1; // Regular mirrored plots need no party-wall metadata.
            }else if(PartySide(mirror)!=-side)return false;
            left=side==1?d:mirror;left.pair=side==1?mirror:d;
            left.gap=d.asset.category==BuildingCategory.SemiDetached?Mathf.Clamp(d.asset.semiDetachedGap,1,8):0;
            return true;
        }
        static int Width(Design d)=>d.pair==null?d.w+d.side:2*d.w+2*d.gap;
        // Township weights can override a zero Workshop default. Keep the legacy
        // generator's selection gate separate from structural validation.
        public static bool TownshipGeometryValid(BuildingTemplate t)=>Prepare(t,geometryOnly:true)!=null;
        public static bool IsSpawnable(BuildingTemplate t)=>Prepare(t)!=null;
        static bool Front(UrbanChunk c,Vector2Int p,Vector2Int away)=>c.Free(p)&&UrbanChunkGenerator.RoadAccess(c,p,away,out _);
        static int FreeDepth(UrbanChunk c,Vector2Int p,Vector2Int away,int blockId){int n=0;while(c.Free(p+away*n)&&UrbanChunkGenerator.SafePlotCell(c,p+away*n,n)&&(blockId<0||c.blockIds[UrbanChunk.I(p+away*n)]==blockId))n++;return n;}
        static bool SolidClear(UrbanChunk c,Design d,Vector2Int f,Vector2Int away,Vector2Int right){
            foreach(var q in d.pieces){if(q.piece.layer==BuildingLayer.Ground&&!q.piece.blocksMovement)continue;var cell=f+right*q.x+away*q.y;if(c.roadOverlap[UrbanChunk.I(cell)])return false;}return true;
        }
        struct Choice{public Design d;public int w,h;public List<Choice> row;public Choice(Design d,int w,int h){this.d=d;this.w=w;this.h=h;row=null;}}
        static int Weight(Choice c,bool terraceRow,UrbanZone zone){
            int multiplier=terraceRow&&c.d.asset.TerracedPlacement?5:1;
            if(zone==UrbanZone.LowDensity&&c.d.asset.category!=BuildingCategory.Terraced&&c.d.asset.category!=BuildingCategory.Shop)multiplier=8;
            if(zone==UrbanZone.Industrial)multiplier=Mathf.Clamp(c.d.w*c.d.h/200,1,5);
            return c.d.weight*multiplier*(c.d.asset.allowMirroredPlots?1:2);
        }
        public static void Pack(UrbanChunk c,BuildingTemplate[] library,System.Random rng,int maxDepth,int fill,int rearAlley=0,int terraceRowChance=80)
        {
            var designs=new List<Design>();foreach(var t in library){var d=Prepare(t);if(d!=null){
                if(t.allowMirroredPlots||t.category==BuildingCategory.SemiDetached){
                    if(t.uniquePerChunk||!Pair(d,out var pair)){
                        Debug.LogWarning("Aftermath: cannot pair "+t.name+". Check unique-per-chunk and semi-detached party walls.");
                        continue;
                    }
                    d=pair;
                }
                if(t.TerracedPlacement){
                    d.side=0;d.terraceEdge=TerraceEdge(d);
                    if(d.terraceEdge==null||(d.pair!=null&&TerraceEdge(d.pair)!=d.terraceEdge)){
                        Debug.LogWarning("Aftermath: skipping terrace "+t.name+"; matching party walls required on both plot sides.");
                        continue;
                    }
                }
                designs.Add(d);
            }else if(t!=null&&t.placementWeight>0)Debug.LogWarning("Aftermath: skipping invalid building template "+t.name+" (check door, floor and road access).");}
            if(designs.Count==0&&Array.Exists(library,t=>t!=null&&(t.TerracedPlacement||t.allowMirroredPlots||t.category==BuildingCategory.SemiDetached)&&Prepare(t)!=null))return;
            if(designs.Count==0)throw new InvalidOperationException("No spawnable designer templates. Create a reachable building or restore starter designs.");
            int minDepth=100,maxWidth=0;foreach(var d in designs){minDepth=Mathf.Min(minDepth,d.h);maxWidth=Mathf.Max(maxWidth,Width(d));}
            var usedUnique=new HashSet<BuildingTemplate>();
            bool Available(Choice o){
                if(o.row!=null){var seen=new HashSet<BuildingTemplate>();foreach(var member in o.row)if(member.d.asset.uniquePerChunk&&(usedUnique.Contains(member.d.asset)||!seen.Add(member.d.asset)))return false;return true;}
                return !o.d.asset.uniquePerChunk||!usedUnique.Contains(o.d.asset);
            }
            void Mark(Choice o){if(o.row!=null){foreach(var member in o.row)if(member.d.asset.uniquePerChunk)usedUnique.Add(member.d.asset);}else if(o.d.asset.uniquePerChunk)usedUnique.Add(o.d.asset);}
            int start=rng.Next(4);for(int k=0;k<4;k++){var away=dirs[(start+k)%4];var right=new Vector2Int(away.y,-away.x);
                for(int line=0;line<UrbanChunk.Size;line++){int u=0;while(u<UrbanChunk.Size){int v=right.x+right.y>0?u:UrbanChunk.Size-1-u;var f=away.x==0?new Vector2Int(v,line):new Vector2Int(line,v);
                    if(!Front(c,f,away)){u++;continue;}var block=UrbanZoning.At(c,f);int blockId=block==null?-1:block.id;
                    var zone=block==null?UrbanZone.None:block.zone;
                    int length=0;while(u+length<UrbanChunk.Size&&Front(c,f+right*length,away)&&(blockId<0||c.blockIds[UrbanChunk.I(f+right*length)]==blockId))length++;
                    if(zone==UrbanZone.Green){u+=length;continue;}
                    if(rng.Next(100)>=fill){u+=length;continue;}bool terraceRow=rng.Next(100)<terraceRowChance&&zone!=UrbanZone.LowDensity;
                    bool corner=block!=null&&block.cornerShop&&!block.cornerUsed&&(zone==UrbanZone.Residential||zone==UrbanZone.LowDensity);
                    // Restrict candidates once per frontage, rather than inside every
                    // geometry/clearance check. Legacy unzoned packing is unchanged.
                    var eligible=designs;int rowMinDepth=minDepth,rowMaxWidth=maxWidth;
                    if(zone!=UrbanZone.None){
                        eligible=new List<Design>();rowMinDepth=100;rowMaxWidth=0;
                        foreach(var d in designs)if(UrbanZoning.Allows(zone,d.asset.category,corner)){
                            eligible.Add(d);rowMinDepth=Mathf.Min(rowMinDepth,d.h);rowMaxWidth=Mathf.Max(rowMaxWidth,Width(d));
                        }
                        if(eligible.Count==0){u+=length;continue;}
                    }
                    // Dynamic programming: maximize packed frontage, then weighted selection among equally good solutions.
                    var options=new List<Choice>[length];var best=new int[length+1];
                    var depths=new int[length];for(int j=0;j<length;j++){var p=f+right*j;int available=FreeDepth(c,p,away,blockId);var far=p+away*available;
                        if(zone!=UrbanZone.Industrial&&UrbanChunkGenerator.RoadAccess(c,far-away,-away,out _)&&available>=2*rowMinDepth)available=Mathf.Max(rowMinDepth,(available-rearAlley+1)/2);
                        depths[j]=available;}
                    for(int j=length-1;j>=0;j--){options[j]=new List<Choice>();int depth=UrbanChunk.Size;for(int w=1;w<=Mathf.Min(rowMaxWidth,length-j);w++){
                            depth=Mathf.Min(depth,depths[j+w-1]);if(depth==0)break;
                            foreach(var d in eligible){
                                if(corner&&d.asset.category==BuildingCategory.Shop&&j!=0&&j+w!=length)continue;
                                if(depth<d.h)continue;
                                if(d.pair!=null){
                                    if(w!=Width(d)||!SolidClear(c,d,f+right*(j+d.gap),away,right)||!SolidClear(c,d.pair,f+right*(j+d.gap+d.w),away,right))continue;
                                }else if(w<d.w||w>Width(d)||!SolidClear(c,d,f+right*j,away,right))continue;
                                int h=Mathf.Min(depth,Mathf.Min(d.h+d.rear,Mathf.Max(maxDepth,d.h)));options[j].Add(new Choice(d,w,h));}}
                        }
                    // Only whole validated rows become packing choices. Every member must fit
                    // before stamping; no isolated terrace can enter the dynamic programme.
                    var singles=new List<Choice>[length];
                    for(int j=0;j<length;j++){
                        singles[j]=options[j].FindAll(o=>o.d.terraceEdge!=null);
                        options[j].RemoveAll(o=>o.d.terraceEdge!=null);
                    }
                    for(int j=0;j<length;j++){
                        foreach(var first in singles[j]){
                            var row=new List<Choice>{first};int end=j+first.w;
                            int units=first.d.pair==null?1:2;
                            int minimum=Mathf.Clamp(first.d.asset.minimumTerraceLength,3,12);
                            while(end<length&&units<12){
                                var candidates=singles[end].FindAll(o=>units+(o.d.pair==null?1:2)<=12&&o.d.terraceEdge==first.d.terraceEdge&&o.h==first.h&&
                                    o.d.asset.category==first.d.asset.category&&(!o.d.asset.uniquePerChunk||(!usedUnique.Contains(o.d.asset)&&!row.Exists(member=>member.d.asset==o.d.asset))));
                                if(candidates.Count==0)break;
                                long sum=0;foreach(var o in candidates)sum+=o.d.weight;
                                double r=rng.NextDouble()*sum;var next=candidates[candidates.Count-1];
                                foreach(var o in candidates){r-=o.d.weight;if(r<0){next=o;break;}}
                                row.Add(next);units+=next.d.pair==null?1:2;end+=next.w;minimum=Mathf.Max(minimum,Mathf.Clamp(next.d.asset.minimumTerraceLength,3,12));
                                if(units>=minimum)options[j].Add(new Choice(first.d,end-j,first.h){row=new List<Choice>(row)});
                            }
                        }
                    }
                    // Industrial estates value occupied area. A deep warehouse can
                    // beat narrow sheds even if the sheds cover more road frontage.
                    int Score(Choice option)=>zone==UrbanZone.Industrial?
                        option.w*option.d.h:option.w;
                    for(int j=length-1;j>=0;j--){best[j]=best[j+1];foreach(var o in options[j])best[j]=Mathf.Max(best[j],Score(o)+best[j+o.w]);}
                    int pos=0;while(pos<length){var valid=new List<Choice>();long total=0;foreach(var o in options[pos])if(Available(o)&&Score(o)+best[pos+o.w]==best[pos]&&!(corner&&block.cornerUsed&&o.d.asset.category==BuildingCategory.Shop)){valid.Add(o);total+=Weight(o,terraceRow,zone);}
                        // Once a designated corner shop is possible on an optimal
                        // frontage, prefer it; never scatter more than one per block.
                        if(corner&&!block.cornerUsed){
                            var shops=valid.FindAll(o=>o.d.asset.category==BuildingCategory.Shop);
                            if(shops.Count>0){valid=shops;total=0;foreach(var o in valid)total+=Weight(o,terraceRow,zone);}
                        }
                        if(valid.Count==0&&zone==UrbanZone.Industrial&&best[pos+1]==best[pos]){pos++;continue;}
                        if(valid.Count==0){foreach(var o in options[pos])if(Available(o)&&!(corner&&block.cornerUsed&&o.d.asset.category==BuildingCategory.Shop)){valid.Add(o);total+=Weight(o,terraceRow,zone);}}
                        if(valid.Count==0){pos++;continue;}double roll=rng.NextDouble()*total;var chosen=valid[valid.Count-1];foreach(var o in valid){roll-=Weight(o,terraceRow,zone);if(roll<0){chosen=o;break;}}
                        Mark(chosen);
                        void Place(Choice member,int offset){
                            var d=member.d;var startCell=f+right*offset;
                            if(d.pair==null){Stamp(c,startCell,away,right,member);return;}
                            Stamp(c,startCell+right*d.gap,away,right,new Choice(d,d.w,member.h));
                            Stamp(c,startCell+right*(d.gap+d.w),away,right,new Choice(d.pair,d.w,member.h));
                            for(int y=0;y<member.h;y++)for(int x=0;x<d.gap;x++){
                                foreach(int margin in new[]{x,member.w-1-x}){
                                    int index=UrbanChunk.I(startCell+right*margin+away*y);
                                    c.surface[index]=UrbanSurface.Garden;c.navigation[index]=Tile.Garden;
                                }
                            }
                        }
                        if(chosen.row==null)Place(chosen,pos);
                        else{
                            int cursor=pos;foreach(var member in chosen.row){Place(member,cursor);cursor+=member.w;}
                        }if(corner&&chosen.d.asset.category==BuildingCategory.Shop)block.cornerUsed=true;pos+=chosen.w;}
                    u+=length;
                }}
            }
            UrbanBuildingVisuals.ResolveBoundaries(c);
        }
        // Optional shared paved rear passages between opposing compact rows. Only existing
        // one/two-cell gaps qualify; never move a house or pave another owner's land.
        internal static void PaintRearAlleys(UrbanChunk c,int width){
            if(width<=0)return;var cells=new HashSet<int>();
            foreach(var p in c.plots)for(int u=0;u<p.width;u++){
                var q=p.At(u,p.depth-1);var gap=new List<int>(width);
                for(int k=1;k<=width+1;k++){var a=q+p.away*k;if(!UrbanChunk.In(a))break;int i=UrbanChunk.I(a),other=c.plotIds[i];
                    if(other>=0){var target=c.plots[other];if(gap.Count>0&&target.away==-p.away&&((a.x-target.front.x)*target.away.x+(a.y-target.front.y)*target.away.y)==target.depth-1)foreach(int j in gap)cells.Add(j);break;}
                    if(k>width||c.navigation[i]!=Tile.Grass||c.surface[i]!=UrbanSurface.None||c.roadOverlap[i])break;gap.Add(i);
                }
            }
            foreach(int i in cells){c.surface[i]=UrbanSurface.Path;c.navigation[i]=Tile.Pavement;}
        }
        static void Stamp(UrbanChunk c,Vector2Int f,Vector2Int away,Vector2Int right,Choice choice)
        {
            var d=choice.d;UrbanChunkGenerator.RoadAccess(c,f+right*d.access.x,away,out var access);var p=new UrbanPlot{id=c.plots.Count,front=f,away=away,right=right,width=choice.w,depth=choice.h,kind=d.kind,paved=d.paved,mirrored=d.mirrored,definitionName=d.asset.displayName,template=d.asset,roadAccess=access,plotAccess=f+right*d.access.x,min=new Vector2Int(UrbanChunk.Size,UrbanChunk.Size),max=new Vector2Int(-1,-1)};
            for(int y=0;y<p.depth;y++)for(int x=0;x<p.width;x++){int i=UrbanChunk.I(p.At(x,y));c.plotIds[i]=p.id;c.surface[i]=d.paved?UrbanSurface.Yard:UrbanSurface.Garden;c.navigation[i]=Tile.Garden;if(x>=d.w||y>=d.h)c.groundPieces[i]=d.asset.expansionGround;}
            int turn=away==Vector2Int.up?0:away==Vector2Int.right?1:away==Vector2Int.down?2:3;
            foreach(var q in d.pieces){var world=p.At(q.x,q.y);int i=UrbanChunk.I(world);switch(q.piece.layer){case BuildingLayer.Ground:c.groundPieces[i]=q.piece;c.authoredGround[i]=q.groundMaterial!=null;break;case BuildingLayer.Floor:c.floor[i]=true;c.floorPieces[i]=q.piece;c.buildingIds[i]=p.id;c.navigation[i]=Tile.Floor;p.min=Vector2Int.Min(p.min,world);p.max=Vector2Int.Max(p.max,world);break;case BuildingLayer.Structure:c.wallPieces[i]=q.piece;c.wallRotation[i]=(byte)((q.rotation+turn)&3);c.wall[i]=q.piece.isDoor?(c.wallRotation[i]%2==0?UrbanWall.DoorHorizontal:UrbanWall.DoorVertical):(c.wallRotation[i]%2==0?UrbanWall.Horizontal:UrbanWall.Vertical);break;case BuildingLayer.Props:c.propPieces[i]=q.piece;c.propRotation[i]=(byte)((q.rotation+turn)&3);break;case BuildingLayer.Roof:c.roof[i]=true;c.roofPieces[i]=q.piece;break;}}
            // Apply blocking after floor paint (placement list order is arbitrary).
            foreach(var q in d.pieces){int i=UrbanChunk.I(p.At(q.x,q.y));if(q.piece.layer!=BuildingLayer.Roof&&q.piece.blocksMovement)c.navigation[i]=Tile.Wall;else if(q.piece.layer==BuildingLayer.Structure&&q.piece.isDoor&&!d.blocked[q.y*d.w+q.x])c.navigation[i]=Tile.Door;}
            p.door=p.At(d.door.x,d.door.y);p.interior=p.At(d.interior.x,d.interior.y);p.exit=p.At(d.exit.x,d.exit.y);c.plots.Add(p);
        }
    }
}
