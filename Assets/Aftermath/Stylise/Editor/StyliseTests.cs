using System;
using UnityEditor;
using UnityEngine;
using Aftermath.Prototype;

namespace Aftermath.Stylise
{
    public static class StyliseTests
    {
        static void Check(bool condition,string message)
        {
            if(!condition) throw new InvalidOperationException(message);
        }

        [MenuItem("Aftermath/Stylise/Run smoke tests")]
        public static void Run()
        {
            var chunk = new UrbanChunk(1,Vector2Int.zero);
            int center = UrbanChunk.I(new Vector2Int(10,10));
            chunk.floor[center] = true;
            chunk.buildingIds[center] = 0;
            int roof = center+20;
            chunk.roof[roof] = true;
            int hash = chunk.LayoutHash();
            var pixels = StyliseShadowField.BuildPixels(chunk);
            Check(pixels.Length==UrbanChunk.Count,"Unexpected shadow field dimensions.");
            Check(pixels[center].r>35 && pixels[center].g==0,"Building footprint has no height.");
            Check(pixels[center+1].r==0 && pixels[center+1].g>0 && pixels[center+1].g<100,"Contact distance not encoded.");
            Check(pixels[center+UrbanChunk.Size+1].g>pixels[center+1].g,"Diagonal distance is not monotonic.");
            Check(pixels[roof].r>35 && pixels[roof].g==0,"Roof-only footprint has no height.");
            Check(pixels[center+10].g==255,"Far terrain has nonzero contact shadow.");
            Check(chunk.LayoutHash()==hash,"Shadow field changed the simulation layout.");
            foreach(var name in new[]{"Aftermath/Stylise/World","Aftermath/Stylise/Sprite","Aftermath/Urban Surface Unlit"})
            {
                var shader = Shader.Find(name);
                Check(shader!=null && shader.isSupported && !ShaderUtil.ShaderHasError(shader),"Missing or invalid shader: "+name);
            }
            Debug.Log("Aftermath: Stylise shadow-field and shader import smoke tests passed. Visual verification still required.");
        }
    }
}
