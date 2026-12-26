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

        static void CheckAtmosphere()
        {
            var settings=new StreetLighting();
            Check(settings.Active(23) && settings.Active(0) && !settings.Active(12),"Clock did not cross midnight.");
            Check(settings.Active(18) && !settings.Active(6),"Invalid lamp switching boundary.");
            Check(settings.IntensityAt(12)==0&&settings.IntensityAt(0)==1,"Lamp fade endpoints");
            Check(Mathf.Abs(settings.IntensityAt(18)-.5f)<.001f&&Mathf.Abs(settings.IntensityAt(6)-.5f)<.001f,"Lamp twilight midpoint");
            Check(settings.IntensityAt(17.5f)>0&&settings.IntensityAt(17.5f)<settings.IntensityAt(18.5f),"Sunset must ramp up");
            Check(settings.IntensityAt(5.5f)>settings.IntensityAt(6.5f)&&settings.IntensityAt(6.5f)>0,"Sunrise must ramp down");
            Check(settings.diffuserExposure==5,"Incorrect default diffuser HDR exposure.");
            var day=settings.DiffuserEmission(settings.IntensityAt(12));
            var twilight=settings.DiffuserEmission(settings.IntensityAt(18));
            var night=settings.DiffuserEmission(settings.IntensityAt(0));
            Check(day.r==0&&day.g==0&&day.b==0,"Daytime diffuser emits.");
            Check(Mathf.Abs(night.r-settings.colour.r*32)<.001f&&
                Mathf.Abs(night.g-settings.colour.g*32)<.001f&&
                Mathf.Abs(night.b-settings.colour.b*32)<.001f,"HDR sodium colour/exposure mismatch.");
            Check(Mathf.Abs(twilight.r-night.r*.5f)<.001f,"Diffuser does not share the twilight fade.");
            settings.enabled=false;
            Check(!settings.Active(23)&&settings.DiffuserEmission(settings.IntensityAt(23)).r==0,"Disabled lights came on.");
            settings.enabled=true;
            for(int i=0;i<IlluminationPreview.Labels.Length;i++)
            {
                var p=IlluminationPreview.Scenario(i);
                var sun=DayNightController.Sun(p.hour/24,30);
                Check(p.enabled && Mathf.Abs(sun.magnitude-1)<.001f && sun.y>0,"Invalid preview sun.");
                Check(settings.Active(p.hour)==(i==3 || i==5 || i==8),"Preview lamp mismatch "+i);
                if(i==4 || i==5) Check(p.fog>0,"Missing fog.");
                if(i==7 || i==8) Check(p.rain>0 && p.wetness>0,"Missing rain or road wetness.");
                if(i==6) Check(p.clouds==1,"Missing overcast.");
                if(i==9) Check(p.snow==1 && p.frost>0,"Missing snow or frost.");
            }
            // Weather fades are frame-rate independent, gradual and reversible.
            Check(DayNightController.WeatherBlend(0,4)==0,"Paused weather transition advanced.");
            float fade=0, reverse=1;
            for(int k=0;k<240;k++){
                float blend=DayNightController.WeatherBlend(1f/60,4);
                fade=Mathf.Lerp(fade,1,blend);reverse=Mathf.Lerp(reverse,0,blend);
                if(k==0)Check(fade>0&&fade<.05f,"Weather onset snapped.");
            }
            Check(fade>.94f&&fade<.96f&&reverse>.04f&&reverse<.06f,"Weather fade duration incorrect.");
            var rates=new SurfaceRates();
            var state=new SurfaceWeather();
            state.Advance(rates,WeatherKind.Rain,.6f,4,.25f);
            Check(Mathf.Abs(state.wetness-.3f)<.001f,"Rain did not accumulate progressively.");
            state.Advance(rates,WeatherKind.Clear,0,4,.25f);
            Check(state.wetness>0 && state.wetness<.3f,"Wetness dried instantly or never dried.");
            state.Advance(rates,WeatherKind.Snow,.6f,-2,2);
            Check(state.snow==1 && state.frost==.5f,"Incorrect cold coverage.");
            var copy=JsonUtility.FromJson<SavedTown>(JsonUtility.ToJson(new SavedTown { surfaces=state }));
            Check(copy.surfaces.Equals(state),"Saved coverage changed.");
            state.Advance(rates,WeatherKind.Clear,0,8,.5f);
            Check(state.snow>0 && state.snow<1 && state.frost>0 && state.frost<.5f,"Incorrect thaw.");
            for(int k=0;k<600;k++) state.Advance(rates,WeatherKind.Clear,0,8,1f/60);
            Check(state.snow+state.frost+state.wetness==0,"Surfaces did not clear.");

            var c=new UrbanChunk(11388,Vector2Int.zero);
            int middle=UrbanChunk.I(new Vector2Int(10,10));
            c.floor[middle-1]=c.floor[middle+1]=true;
            c.buildingIds[middle-1]=0;
            c.buildingIds[middle+1]=510;
            var field=StyliseShadowField.BuildPixels(c);
            Check(field[middle-1].b==1 && field[middle+1].a==1 && field[middle+1].b==255,"Owner byte packing failed.");
            var surface=TownLighting.BakeSurfaces(c,field);
            Check(surface[middle].r>surface[middle+2].r,"No extra alley occlusion.");
            var source=new TownLighting.Source {position=new Vector2(6.5f,10.5f),radius=10,height=4};
            var lights=TownLighting.BakeLights(field,new System.Collections.Generic.List<TownLighting.Source>{source});
            Check(lights[middle-1].r>0 && lights[middle].r==0,"Light failed to reach the facade or crossed it.");
            c.roads.Add(new UrbanRoad(new[]{new Vector2Int(0,40),new Vector2Int(249,40)},1));
            c.roads.Add(new UrbanRoad(new[]{new Vector2Int(90,0),new Vector2Int(90,249)},2));
            c.roadGeometry=new UrbanRoadGeometry(c,null);
            c.roadGeometry.Rasterize(c);
            var first=TownLighting.Place(c,null,settings);
            Check(first.Count>0,"No lamps on synthetic paved streets.");
            var entry=Vector2Int.FloorToInt(first[0].position);
            c.plots.Add(new UrbanPlot { door=entry, plotAccess=entry, exit=entry, roadAccess=entry });
            int hash=c.LayoutHash();
            var a=TownLighting.Place(c,null,settings);
            var b=TownLighting.Place(c,null,settings);
            Check(a.Count>0 && a.Count==b.Count && hash==c.LayoutHash(),"Placement changed the town or was not repeatable.");
            for(int i=0;i<a.Count;i++)
            {
                var cell=Vector2Int.FloorToInt(a[i].position);
                Check(c.IsPavement(cell) && a[i].position==b[i].position,"Lamp off pavement or nondeterministic.");
                Check((cell-entry).sqrMagnitude>2,"Blocked entrance.");
                for(int j=0;j<i;j++) Check(Vector2.Distance(a[i].position,a[j].position)>9,"Lamps too close.");
            }
        }

        [MenuItem("Window/Aftermath Utilities/Stylise/Measure town lighting cache")]
        public static void Measure()
        {
            var style=UnityEngine.Object.FindFirstObjectByType<StyliseController>();
            Check(style && style.game && style.game.bakedChunk,"Select illumination controls in a baked scene first.");
            var game=style.game;
            var layout=game.bakedChunk.Restore();
            int hash=layout.LayoutHash();
            var timer=System.Diagnostics.Stopwatch.StartNew();
            var field=StyliseShadowField.BuildPixels(layout);
            var surface=TownLighting.BakeSurfaces(layout,field);
            long townMs=timer.ElapsedMilliseconds;
            var lamps=TownLighting.Place(layout,game.urbanProfile,style.streets);
            var pools=TownLighting.BakeLights(field,lamps);
            timer.Stop();
            Check(hash==layout.LayoutHash(),"Lighting cache changed the layout.");
            Debug.Log($"Illumination CPU cache, no mesh or GPU upload: town {townMs} ms, {lamps.Count} lamps {timer.ElapsedMilliseconds-townMs} ms, {(field.Length+surface.Length+pools.Length)*4} texture bytes.");
        }

        [MenuItem("Window/Aftermath Utilities/Stylise/Run smoke tests")]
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
            CheckAtmosphere();
            var worldShader=Shader.Find("Aftermath/Stylise/World");
            Check(worldShader!=null,"Missing World shader.");
            var material=new Material(worldShader);
            try{
                Check(material.HasProperty("_AMStreetDiffuser")&&material.GetFloat("_AMStreetDiffuser")==0,
                    "Unassigned World materials must not emit as streetlights.");
                WorldShaderGUI.SetMode(material,WorldSurfaceMode.Transparent);
                Check(WorldShaderGUI.Mode(material)==WorldSurfaceMode.Transparent && material.GetFloat("_ZWrite")==0 && material.renderQueue==3050 &&
                    material.GetFloat("_SrcBlend")==(float)UnityEngine.Rendering.BlendMode.SrcAlpha && material.GetFloat("_DstBlend")==(float)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha,"Transparent blend/depth/queue state incorrect.");
                WorldShaderGUI.SetMode(material,WorldSurfaceMode.Cutout);
                Check(WorldShaderGUI.Mode(material)==WorldSurfaceMode.Cutout && material.GetFloat("_ZWrite")==1 && material.renderQueue==2450 &&
                    material.IsKeywordEnabled("_ALPHATEST_ON"),"Cutout state incorrect.");
                WorldShaderGUI.SetMode(material,WorldSurfaceMode.Opaque);
                Check(WorldShaderGUI.Mode(material)==WorldSurfaceMode.Opaque && material.GetFloat("_ZWrite")==1 && material.renderQueue==2000 &&
                    !material.IsKeywordEnabled("_ALPHATEST_ON"),"Opaque state incorrect.");
            }finally{UnityEngine.Object.DestroyImmediate(material);}

            var debugShader=Resources.Load<Shader>("AftermathPlotDiagnostics");
            Check(debugShader&&debugShader.isSupported&&!ShaderUtil.ShaderHasError(debugShader),"Plot diagnostics shader missing or invalid.");
            foreach(var name in new[]{"Aftermath/Stylise/Atmosphere","Aftermath/Stylise/World","Aftermath/Stylise/Sprite","Aftermath/Urban Surface Unlit"})
            {
                var shader = Shader.Find(name);
                Check(shader!=null && shader.isSupported && !ShaderUtil.ShaderHasError(shader),"Missing or invalid shader: "+name);
            }
            Debug.Log("Aftermath: Stylise shadow-field and shader import smoke tests passed. Visual verification still required.");
        }
    }
}
