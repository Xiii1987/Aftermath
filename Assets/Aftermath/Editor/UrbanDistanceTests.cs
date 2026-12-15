using System;
using System.Diagnostics;
using UnityEditor;
using UnityEngine;
using Debug=UnityEngine.Debug;
namespace Aftermath.Prototype.Editor
{
    // The original exhaustive distance formulas are retained here as an independent oracle.
    internal static class UrbanDistanceTests
    {
        static void Check(bool ok,string message){if(!ok)throw new InvalidOperationException(message);}
        static float Linear(UrbanRoadGeometry.Route r,Vector2 p,out float along){float best=float.PositiveInfinity;along=0;for(int i=1;i<r.points.Count;i++){var a=r.points[i-1];var d=r.points[i]-a;if(d.sqrMagnitude<.0000001f)continue;float t=Mathf.Clamp01(Vector2.Dot(p-a,d)/d.sqrMagnitude);float dist=(p-a-t*d).sqrMagnitude;if(dist<best){best=dist;along=Mathf.Lerp(r.arc[i-1],r.arc[i],t);}}return Mathf.Sqrt(best);}
        internal static void Run(){try{
            int n=UrbanChunk.Size;var c=new UrbanChunk(11388,Vector2Int.zero);
            c.roads.Add(new UrbanRoad(new[]{new Vector2Int(0,42),new Vector2Int(62,42),new Vector2Int(83,48),new Vector2Int(166,48),new Vector2Int(187,40),new Vector2Int(n-1,40)},1));
            c.roads.Add(new UrbanRoad(new[]{new Vector2Int(0,100),new Vector2Int(62,100),new Vector2Int(83,90),new Vector2Int(166,90),new Vector2Int(187,102),new Vector2Int(n-1,102)},2));
            c.roads.Add(new UrbanRoad(new[]{new Vector2Int(100,0),new Vector2Int(100,62),new Vector2Int(113,83),new Vector2Int(113,166),new Vector2Int(102,187),new Vector2Int(102,n-1)},2));
            c.roads.Add(new UrbanRoad(new[]{new Vector2Int(50,0),new Vector2Int(50,42)},1)); // joined endpoint / capped side road
            var g=UrbanRoadGeometry.For(c);var rng=new System.Random(11388);
            var queries=new Vector2[12000];for(int i=0;i<queries.Length;i++)queries[i]=i%2==0?new Vector2(rng.Next(n)+.5f,rng.Next(n)+.5f):new Vector2((float)rng.NextDouble()*n,(float)rng.NextDouble()*n);
            var oracle=new float[queries.Length*g.routes.Count];var alongs=new float[oracle.Length];var watch=Stopwatch.StartNew();for(int i=0;i<queries.Length;i++)for(int j=0;j<g.routes.Count;j++){int k=i*g.routes.Count+j;oracle[k]=Linear(g.routes[j],queries[i],out alongs[k]);}double linear=watch.Elapsed.TotalMilliseconds;
            watch.Restart();var indexed=new float[oracle.Length];var indexedAlong=new float[oracle.Length];for(int i=0;i<queries.Length;i++)for(int j=0;j<g.routes.Count;j++){int k=i*g.routes.Count+j;indexed[k]=g.routes[j].Nearest(queries[i],out indexedAlong[k]);}double accelerated=watch.Elapsed.TotalMilliseconds;
            for(int k=0;k<oracle.Length;k++)Check(oracle[k]==indexed[k]&&alongs[k]==indexedAlong[k],"Indexed route differs from original at query "+k);
            // Vertices and exact segment endpoints exercise tie-breaking explicitly.
            foreach(var r in g.routes)foreach(var p in r.points){float expected=Linear(r,p,out float ea),actual=r.Nearest(p,out float aa);Check(expected==actual&&ea==aa,"Vertex tie-break mismatch");}
            for(int i=0;i<queries.Length;i++){var p=queries[i];float expected=g.Distance(p)-g.pavementWidth;Check(g.PavementDistance(p)==expected,"Pavement distance mismatch");if(i%2==0){int x=Mathf.FloorToInt(p.x),y=Mathf.FloorToInt(p.y);Check(g.CellDistance(x,y)==g.Distance(p),"Cell cache mismatch");Check(g.CellPavementDistance(x,y)==expected,"Cached pavement mismatch");}}
            for(int i=0;i<4000;i++){int x=rng.Next(n*4+1),y=rng.Next(n*4+1);var p=new Vector2(x*.25f,y*.25f);Check(g.QuarterDistance(x,y)==g.Distance(p),"Quarter sample mismatch");Check(g.QuarterPavementDistance(x,y)==g.Distance(p)-g.pavementWidth,"Quarter pavement mismatch");}
            g.ReleaseVisualSamples();Check(g.QuarterDistance(4,4)==g.Distance(Vector2.one),"Quarter cache rebuild mismatch");g.ReleaseVisualSamples();
            string message=$"Distance equivalence passed: {oracle.Length} route and {queries.Length} pavement queries, plus vertex ties and cell cache.\nRoute search: {linear:F1} ms exhaustive → {accelerated:F1} ms indexed.\nThese are synthetic Unity timings, not full generation timings.";Debug.Log(message);EditorUtility.DisplayDialog("Distance regression tests",message,"OK");
        }catch(Exception ex){Debug.LogException(ex);EditorUtility.DisplayDialog("Distance regression tests",ex.Message,"OK");}}
    }
}
