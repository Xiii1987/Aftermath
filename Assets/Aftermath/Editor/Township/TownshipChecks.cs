using System;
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
            Require(data.slices.Length==64 && data.plan.chunks.Length==64,"Expected 64 chunks.");
            var counted=new HashSet<int>();
            var exclusive=new HashSet<(int,BuildingTemplate)>();
            int total=0,lamps=0;
            for(int i=0;i<64;i++)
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
                    Require(TownshipBake.Owner(light.point)==i,"Streetlight in wrong chunk.");
                    lamps++;
                }
            }
            Require(lamps==data.lampCount && counted.Count==data.rows.Length,"Missing lamp or row owner.");
            foreach(var row in data.rows)
            {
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
                    width+=TownshipBake.Row.WidthOf(t);
                    depth=Mathf.Max(depth,TownshipBake.Row.DepthOf(t));
                }
                Require(width==row.span && depth==row.depth,"Changed plot dimensions. Re-bake.");
                Require(row.apron.Length==(int)row.span+1 && Mathf.Abs(row.right.sqrMagnitude-1)<.001f,"Invalid frontage frame.");
                total+=row.count;
            }
            Require(total==data.plan.plots.Length,"2D and 3D building counts disagree.");
        }

        [MenuItem("Aftermath/Checks/Selected Township bake")]
        static void Test()
        {
            var bake=Selection.activeObject as TownshipBake;
            Require(bake,"Select a Township bake asset first.");
            Validate(bake);
            var garden=new[]{true,true,false,true,true,false};
            Require(TownshipDetails.Fits(garden,3,new Vector2(1,1),Vector2.one*.4f),"Grass rejected.");
            Require(!TownshipDetails.Fits(garden,3,new Vector2(1.9f,1),Vector2.one*.2f),"Driveway overlap.");
            Require(!TownshipDetails.Fits(garden,3,new Vector2(.1f,1),Vector2.one*.2f),"Plant outside plot.");
            // Check the same seam in both local coordinate systems, including junctions.
            var fields=new TownshipRoadGeometry[64];
            for(int i=0;i<64;i++)
                fields[i]=new TownshipRoadGeometry(bake.plan,bake.slices[i].routes.ToArray(),TownshipBake.Origin(i));
            for(int i=0;i<64;i++)
            for(int m=0;m<=250;m++)
            {
                void Match(int other,Vector2 a,Vector2 b)
                {
                    float x=fields[i].Distance(a),y=fields[other].Distance(b);
                    if (Mathf.Min(x,y)<bake.plan.rules.pavement+1)
                        Require(Mathf.Abs(x-y)<.015f,$"Seam mismatch between {i+1} and {other+1} at {m} m.");
                }
                if (i%8<7) Match(i+1,new Vector2(250,m),new Vector2(0,m));
                if (i<56) Match(i+8,new Vector2(m,250),new Vector2(m,0));
            }
            Debug.Log("Township ownership, frontage, template and road seam checks passed.");
        }
    }
}
