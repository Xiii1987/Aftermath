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
        static float LinearAprons(UrbanRoadGeometry g,Vector2 p){float d=g.Distance(p)-g.pavementWidth;foreach(var a in g.frontages){float x=Mathf.Max(a.min.x-p.x,p.x-a.max.x),y=Mathf.Max(a.min.y-p.y,p.y-a.max.y);if(Mathf.Max(x,y)>d)continue;d=Mathf.Min(d,a.SignedDistance(p));}return d;}
        internal static void Run(){try{
            int n=UrbanChunk.Size;var c=new UrbanChunk(11388,Vector2Int.zero);
            c.roads.Add(new UrbanRoad(new[]{new Vector2Int(0,42),new Vector2Int(62,42),new Vector2Int(83,48),new Vector2Int(166,48),new Vector2Int(187,40),new Vector2Int(n-1,40)},1));
            c.roads.Add(new UrbanRoad(new[]{new Vector2Int(0,100),new Vector2Int(62,100),new Vector2Int(83,90),new Vector2Int(166,90),new Vector2Int(187,102),new Vector2Int(n-1,102)},2));
            c.roads.Add(new UrbanRoad(new[]{new Vector2Int(100,0),new Vector2Int(100,62),new Vector2Int(113,83),new Vector2Int(113,166),new Vector2Int(102,187),new Vector2Int(102,n-1)},2));
            c.roads.Add(new UrbanRoad(new[]{new Vector2Int(50,0),new Vector2Int(50,42)},1)); // joined endpoint / capped side road
            var g=UrbanRoadGeometry.For(c);var rng=new System.Random(11388);
            for(int i=0;i<522;i++){float x=(float)rng.NextDouble()*(n-12),y=(float)rng.NextDouble()*(n-12);g.frontages.Add(new UrbanRoadGeometry.FrontageApron{plotId=i,min=new Vector2(x,y),max=new Vector2(x+1+i%8,y+.1f+i%4)});}
            var queries=new Vector2[12000];for(int i=0;i<queries.Length;i++)queries[i]=i%2==0?new Vector2(rng.Next(n)+.5f,rng.Next(n)+.5f):new Vector2((float)rng.NextDouble()*n,(float)rng.NextDouble()*n);
            var oracle=new float[queries.Length*g.routes.Count];var alongs=new float[oracle.Length];var watch=Stopwatch.StartNew();for(int i=0;i<queries.Length;i++)for(int j=0;j<g.routes.Count;j++){int k=i*g.routes.Count+j;oracle[k]=Linear(g.routes[j],queries[i],out alongs[k]);}double linear=watch.Elapsed.TotalMilliseconds;
            watch.Restart();var indexed=new float[oracle.Length];var indexedAlong=new float[oracle.Length];for(int i=0;i<queries.Length;i++)for(int j=0;j<g.routes.Count;j++){int k=i*g.routes.Count+j;indexed[k]=g.routes[j].Nearest(queries[i],out indexedAlong[k]);}double accelerated=watch.Elapsed.TotalMilliseconds;
            for(int k=0;k<oracle.Length;k++)Check(oracle[k]==indexed[k]&&alongs[k]==indexedAlong[k],"Indexed route differs from original at query "+k);
            // Vertices and exact segment endpoints exercise tie-breaking explicitly.
            foreach(var r in g.routes)foreach(var p in r.points){float expected=Linear(r,p,out float ea),actual=r.Nearest(p,out float aa);Check(expected==actual&&ea==aa,"Vertex tie-break mismatch");}
            var apronExpected=new float[queries.Length];watch.Restart();for(int i=0;i<queries.Length;i++)apronExpected[i]=LinearAprons(g,queries[i]);double apronLinear=watch.Elapsed.TotalMilliseconds;
            watch.Restart();var apronActual=new float[queries.Length];for(int i=0;i<queries.Length;i++)apronActual[i]=g.PavementDistance(queries[i]);double apronIndexed=watch.Elapsed.TotalMilliseconds;
            for(int i=0;i<queries.Length;i++){Check(apronExpected[i]==apronActual[i],"Apron union mismatch "+i);var p=queries[i];int x=Mathf.FloorToInt(p.x),y=Mathf.FloorToInt(p.y);if(i%2==0){Check(g.CellDistance(x,y)==g.Distance(p),"Cell cache mismatch");Check(g.CellPavementDistance(x,y)==apronExpected[i],"Cached pavement mismatch");}}
            for(int i=0;i<4000;i++){int x=rng.Next(n*4+1),y=rng.Next(n*4+1);var p=new Vector2(x*.25f,y*.25f);Check(g.QuarterDistance(x,y)==g.Distance(p),"Quarter sample mismatch");Check(g.QuarterPavementDistance(x,y)==LinearAprons(g,p),"Quarter pavement mismatch");}
            g.ReleaseVisualSamples();Check(g.QuarterDistance(4,4)==g.Distance(Vector2.one),"Quarter cache rebuild mismatch");g.ReleaseVisualSamples();
            // A direct addition (used by synthetic fixtures) must invalidate the index.
            var added=new UrbanRoadGeometry.FrontageApron{min=new Vector2(5,5),max=new Vector2(15,15)};g.frontages.Add(added);Check(g.PavementDistance(new Vector2(10,10))==LinearAprons(g,new Vector2(10,10)),"New apron not indexed");
            string message=$"Distance equivalence passed: {oracle.Length} route and {queries.Length} apron queries, plus vertex ties and cell cache.\nRoute search: {linear:F1} ms exhaustive → {accelerated:F1} ms indexed.\nPavement union: {apronLinear:F1} ms exhaustive → {apronIndexed:F1} ms indexed.\nThese are synthetic Unity timings, not full generation timings.";Debug.Log(message);EditorUtility.DisplayDialog("Distance regression tests",message,"OK");
        }catch(Exception ex){Debug.LogException(ex);EditorUtility.DisplayDialog("Distance regression tests",ex.Message,"OK");}}
    }
}
