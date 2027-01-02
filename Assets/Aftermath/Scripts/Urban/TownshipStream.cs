using System.Collections;
using System.Collections.Generic;
using UnityEngine;

namespace Aftermath.Prototype
{
    // Only the simulation plan and resource keys persist between visual chunk leases.
    public sealed partial class TownshipStream : MonoBehaviour
    {
        public string[] layers;
        public int start=-1;
        public int chunksAcross=TownshipPlan.DefaultAcross;
        public Vector3 home;
        [Range(0,4)] public int radius=1;
        readonly Dictionary<int,GameObject> live=new Dictionary<int,GameObject>();
        readonly HashSet<int> wanted=new HashSet<int>();
        readonly List<int> expired=new List<int>();
        Transform container;
        Coroutine worker;
        bool initialized, initialLoad=true, simulationStarted, cameraPositioned;
        float nextCleanup;
        GameObject pendingRoot;
        TownshipPool.Lease pendingLease;
        int pendingId=-1, lastRetireFrame=-1;

        internal static bool StreamingFogEnabled=>owner && owner.ShowStreamingFog;
        internal bool ShowStreamingFog {get;private set;}
        internal void SetStreamingFog(bool enabled)
        {
            if(ShowStreamingFog==enabled)return;
            ShowStreamingFog=enabled;
            if(owner==this)Shader.SetGlobalFloat("_AM_StreamingFog",enabled?1:0);
        }
        TownshipPool pool;
        readonly Dictionary<int,TownshipPool.Lease> leases=new Dictionary<int,TownshipPool.Lease>();
        readonly List<Object> shared=new List<Object>();

        readonly HashSet<int> occupied=new HashSet<int>();
        AftermathGame game;
        int occupancyFrame=-1;
        void RefreshOccupancy()
        {
            if(occupancyFrame==Time.frameCount || !game) return;
            occupancyFrame=Time.frameCount;
            game.OccupiedChunks(occupied,chunksAcross);
        }

        readonly Dictionary<int,List<Vector2>> lampPositions=new Dictionary<int,List<Vector2>>();
        Texture2D reveal, lighting;
        byte[] visibility, lux;
        const int Feather=16;
        bool maskDirty, lampsDirty;
        float lampRadius;
        static TownshipStream owner;

        static Texture2D Field(int side,string label,TextureFormat format=TextureFormat.R8) => new Texture2D(side,side,format,false,true)
        {
            name=label, filterMode=FilterMode.Bilinear, wrapMode=TextureWrapMode.Clamp
        };

        void InitFields()
        {
            int side=chunksAcross*TownshipPlan.ChunkSize;
            reveal=Field(chunksAcross*Feather,"Township streaming visibility",TextureFormat.RG16);
            lighting=Field((side+1)/2,"Township sodium light");
            visibility=new byte[2*reveal.width*reveal.height];
            lux=new byte[lighting.width*lighting.height];
            maskDirty=lampsDirty=true;
            owner=this;
            BindFields();
        }

        void BindFields()
        {
            Shader.SetGlobalFloat("_AM_StreamingFog",ShowStreamingFog?1:0);
            Shader.SetGlobalTexture("_AM_Reveal",reveal);
            Shader.SetGlobalTexture("_AM_Sodium",lighting);
            Shader.SetGlobalFloat("_AM_TownScale",1f/(chunksAcross*TownshipPlan.ChunkSize));
        }

        void Reveal(int id,float amount)
        {
            int corner=(id/chunksAcross*reveal.width+id%chunksAcross)*Feather;
            byte value=(byte)Mathf.RoundToInt(Mathf.Clamp01(amount)*255);
            if(visibility[2*corner]==value) return;
            // R keeps the original mist. G softens colour across 25 m on
            // the loaded side. Revisit only this chunk and its neighbours.
            int width=reveal.width;
            for(int y=0;y<Feather;y++)
                for(int x=0;x<Feather;x++) visibility[2*(corner+y*width+x)]=value;
            int cx=corner%width,cy=corner/width;
            const int pad=4;
            for(int y=Mathf.Max(0,cy-pad);y<Mathf.Min(width,cy+Feather+pad);y++)
            for(int x=Mathf.Max(0,cx-pad);x<Mathf.Min(width,cx+Feather+pad);x++)
            {
                int index=2*(x+y*width);
                float colour=visibility[index];
                int ax=x/Feather*Feather,ay=y/Feather*Feather;
                for(int j=-1;j<=1;j++)
                for(int i=-1;i<=1;i++){
                    int u=ax+i*Feather,v=ay+j*Feather;
                    if((uint)u>=width || (uint)v>=width) continue;
                    byte adjacent=visibility[2*(u+v*width)];
                    if(adjacent>=colour) continue;
                    float dx=x+.5f-Mathf.Clamp(x+.5f,u,u+Feather);
                    float dy=y+.5f-Mathf.Clamp(y+.5f,v,v+Feather);
                    float t=Mathf.Sqrt(dx*dx+dy*dy)*TownshipPlan.ChunkSize/(25f*Feather);
                    colour=Mathf.Min(colour,Mathf.SmoothStep(adjacent,255,t));
                }
                visibility[index+1]=(byte)Mathf.RoundToInt(colour);
            }
            maskDirty=true;
        }

        // Rebuild only on lamp membership/radius changes. Overlapping pools survive
        // unloading either neighbour, even when the lamp head crosses the boundary.
        void RefreshLights(float radius)
        {
            lampRadius=radius;
            lampsDirty=false;
            System.Array.Clear(lux,0,lux.Length);
            int n=lighting.width;
            float step=(float)(chunksAcross*TownshipPlan.ChunkSize)/n;
            foreach(var entry in lampPositions)
            {
                if(!live.ContainsKey(entry.Key)) continue;
                foreach(var pos in entry.Value)
                {
                    int x0=Mathf.Max(0,Mathf.FloorToInt((pos.x-radius)/step));
                    int y0=Mathf.Max(0,Mathf.FloorToInt((pos.y-radius)/step));
                    int x1=Mathf.Min(n-1,Mathf.FloorToInt((pos.x+radius)/step));
                    int y1=Mathf.Min(n-1,Mathf.FloorToInt((pos.y+radius)/step));
                    for(int y=y0;y<=y1;y++)
                    for(int x=x0;x<=x1;x++)
                    {
                        float dx=(x+.5f)*step-pos.x,dy=(y+.5f)*step-pos.y;
                        float power=1-(dx*dx+dy*dy)/(radius*radius);
                        int index=y*n+x;
                        if(power>0) lux[index]=(byte)Mathf.Max(lux[index],Mathf.RoundToInt(power*255));
                    }
                }
            }
            lighting.LoadRawTextureData(lux);
            lighting.Apply(false,false);
        }

        [System.Serializable]
        public sealed class Episode
        {
            public string publicTitle;
            public string subtitle="An Aftermath Simulation";
            public Texture2D artwork;
            public bool useAsLogo;
            [System.Serializable]
            public sealed class Caption
            {
                public TMPro.TMP_FontAsset font;
                [Min(1)] public float size=56;
                public Color colour=Color.white;
                public TMPro.TextAlignmentOptions alignment=TMPro.TextAlignmentOptions.Center;
                [Tooltip("Offset from screen centre at 1920 × 1080. Positive Y is up.")]
                public Vector2 offset=new Vector2(0,116);
            }
            public Caption titleStyle=new Caption();
            public Caption subtitleStyle=new Caption{size=26,offset=new Vector2(0,56)};
        }
        public Episode episode=new Episode();
        public string DisplayName=>!string.IsNullOrWhiteSpace(episode?.publicTitle)?episode.publicTitle.Trim():
            string.IsNullOrWhiteSpace(townName)?"Aftermath":townName.Trim();

        // A temporary overlay belongs to this stream only. It reads the same
        // counters and fade as the IMGUI fallback and owns no streaming state.
        CanvasGroup loadingGroup;
        TMPro.TextMeshProUGUI layerLabel,stageLabel;
        RectTransform progress;
        void BuildLoadingScreen(){
            if(signBackdrop)return; // The sign uses the pixel-aligned overlay and dynamic TTFs.
            var data=episode??new Episode();
            var title=data.titleStyle??new Episode.Caption();
            var sub=data.subtitleStyle??new Episode.Caption{size=26,offset=new Vector2(0,56)};
            var font=title.font?title.font:sub.font?sub.font:TMPro.TMP_Settings.defaultFontAsset;
            if(!font)return;
            var root=new GameObject("Town loading",typeof(RectTransform),typeof(Canvas),typeof(CanvasGroup));
            root.transform.SetParent(transform,false);
            var canvas=root.GetComponent<Canvas>();
            canvas.renderMode=RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder=32000;
            loadingGroup=root.GetComponent<CanvasGroup>();
            loadingGroup.blocksRaycasts=false;
            var scaler=root.AddComponent<UnityEngine.UI.CanvasScaler>();
            scaler.uiScaleMode=UnityEngine.UI.CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution=new Vector2(1920,1080);
            scaler.screenMatchMode=UnityEngine.UI.CanvasScaler.ScreenMatchMode.Expand;
            RectTransform Box(string label,Vector2 size,Vector2 offset,bool stretch=false){
                var rect=(RectTransform)new GameObject(label,typeof(RectTransform)).transform;
                rect.SetParent(root.transform,false);
                rect.anchorMin=stretch?Vector2.zero:Vector2.one*.5f;
                rect.anchorMax=stretch?Vector2.one:Vector2.one*.5f;
                rect.sizeDelta=size;rect.anchoredPosition=offset;
                return rect;
            }
            RectTransform Image(string label,Texture texture,Color tint,Vector2 size,Vector2 offset,bool stretch=false){
                var rect=Box(label,size,offset,stretch);
                var image=rect.gameObject.AddComponent<UnityEngine.UI.RawImage>();
                image.texture=texture;image.color=tint;image.raycastTarget=false;
                return rect;
            }
            TMPro.TextMeshProUGUI Text(string label,string value,Episode.Caption style){
                var rect=Box(label,new Vector2(1740,style.size*1.6f),style.offset);
                var tmp=rect.gameObject.AddComponent<TMPro.TextMeshProUGUI>();
                tmp.font=style.font?style.font:font;tmp.fontSize=style.size;
                tmp.color=style.colour;tmp.alignment=style.alignment;
                tmp.richText=false;tmp.raycastTarget=false;tmp.text=value;
                return tmp;
            }
            Image("Backdrop",Texture2D.whiteTexture,Color.black,Vector2.zero,Vector2.zero,true);
            var art=data.artwork?data.artwork:loadingLogo;
            if(art){
                bool logo=!data.artwork||data.useAsLogo;
                float aspect=(float)art.width/Mathf.Max(1,art.height);
                float width=Mathf.Min(880,310*aspect);
                var rect=Image("Artwork",art,Color.white,logo?new Vector2(width,width/aspect):Vector2.zero,
                    logo?new Vector2(0,348):Vector2.zero,!logo);
                if(!logo){
                    var fit=rect.gameObject.AddComponent<UnityEngine.UI.AspectRatioFitter>();
                    fit.aspectRatio=aspect;
                    fit.aspectMode=UnityEngine.UI.AspectRatioFitter.AspectMode.EnvelopeParent;
                }
            }
            Text("Title",DisplayName,title);
            Text("Subtitle",data.subtitle??"",sub);
            layerLabel=Text("Layers","",new Episode.Caption{size=20,offset=Vector2.zero});
            stageLabel=Text("Stage","",new Episode.Caption{size=20,offset=new Vector2(0,-64)});
            Image("Track",Texture2D.whiteTexture,Color.gray,new Vector2(640,7),new Vector2(0,-25));
            progress=Image("Progress",Texture2D.whiteTexture,new Color(.75f,.78f,.65f),new Vector2(640,7),new Vector2(-320,-25));
            progress.pivot=new Vector2(0,.5f);
            RefreshLoadingScreen();
        }
        int displayedLayers=-1,displayedTotal=-1;
        void RefreshLoadingScreen(){
            if(!loadingGroup)return;
            loadingGroup.alpha=opacity;
            if(displayedLayers!=loaded||displayedTotal!=total){
                displayedLayers=loaded;displayedTotal=total;
                progress.localScale=new Vector3(Mathf.Clamp01((float)loaded/Mathf.Max(1,total)),1,1);
                layerLabel.text=loaded+" / "+total+" layers";
            }
            if(stageLabel.text!=stage)stageLabel.text=stage;
        }

        internal bool ShowPlotBoundaries {get;private set;}
        internal bool HideFences {get;private set;}
        internal bool HideVegetation {get;private set;}
        readonly Dictionary<int,List<int>> debugSites=new Dictionary<int,List<int>>();
        Material outlineMaterial;
        Terrain debugTerrain;
        bool terrainFoliage;
        internal void SetDiagnostics(bool plots,bool fences,bool vegetation,bool original,bool proposed,bool ownership,bool expanded){
            if(plots==ShowPlotBoundaries&&fences==HideFences&&vegetation==HideVegetation&&original==ShowOriginalPlots&&proposed==ShowProposedPlots&&ownership==ShowPlotOwnership&&expanded==ShowExpandedPlots)return;
            ShowOriginalPlots=original;ShowProposedPlots=proposed;ShowPlotOwnership=ownership;ShowExpandedPlots=expanded;
            ShowPlotBoundaries=plots;HideFences=fences;
            if(vegetation!=HideVegetation){
                if(vegetation){
                    debugTerrain=GetComponent<Terrain>();
                    if(debugTerrain){terrainFoliage=debugTerrain.drawTreesAndFoliage;debugTerrain.drawTreesAndFoliage=false;}
                }else RestoreTerrainFoliage();
            }
            HideVegetation=vegetation;
            foreach(var entry in live)
                ApplyDiagnostics(entry.Key,entry.Value,leases[entry.Key]);
        }
        void RestoreTerrainFoliage(){
            if(debugTerrain)debugTerrain.drawTreesAndFoliage=terrainFoliage;
            debugTerrain=null;
        }
        void ApplyDiagnostics(int id,GameObject root,TownshipPool.Lease lease){
            lease.SetFencesHidden(HideFences);
            lease.SetVegetationHidden(HideVegetation);
            if(ShowPlotBoundaries&&!lease.plotOverlay)BuildPlotOverlay(id,root,lease);
            if(lease.plotOverlay)lease.plotOverlay.enabled=ShowPlotBoundaries;
            ApplyPlotStages(id,root,lease);
        }
        void IndexDebugSites(){
            if(debugSites.Count==0)for(int i=0;i<sites.Length;i++){
                int chunk=sites[i].owner;
                if(!debugSites.TryGetValue(chunk,out var list))debugSites.Add(chunk,list=new List<int>());
                list.Add(i);
            }
        }
        void BuildPlotOverlay(int id,GameObject root,TownshipPool.Lease lease){
            var town=game?game.CurrentTown:null;
            if(town==null||sites==null)return;
            IndexDebugSites();
            if(!debugSites.TryGetValue(id,out var ids))return;
            var vertices=new List<Vector3>();var tangents=new List<Vector4>();var indices=new List<int>();
            // World-space ownership polygons come directly from StampSite, which
            // consumes the final baked garden outline (including simplification).
            foreach(int i in ids){
                var loop=town.buildings[i].plotOutline;
                if(loop==null||loop.Length<3)continue;
                for(int j=0;j<loop.Length;j++){
                    Vector2 a=loop[j],b=loop[(j+1)%loop.Length];
                    if((b-a).sqrMagnitude<.000001f)continue;
                    var start=root.transform.InverseTransformPoint(WorldPlane.ToWorld(a)+Vector3.up*.05f);
                    var end=root.transform.InverseTransformPoint(WorldPlane.ToWorld(b)+Vector3.up*.05f);
                    var direction=(end-start).normalized;
                    int v=vertices.Count;
                    // Expand a constant screen-space width in the debug shader.
                    // The centre of every segment remains the baked boundary.
                    vertices.Add(start);vertices.Add(start);vertices.Add(end);vertices.Add(end);
                    var left=new Vector4(direction.x,direction.y,direction.z,-1);
                    var right=new Vector4(direction.x,direction.y,direction.z,1);
                    tangents.Add(left);tangents.Add(right);tangents.Add(right);tangents.Add(left);
                    indices.Add(v);indices.Add(v+1);indices.Add(v+2);
                    indices.Add(v);indices.Add(v+2);indices.Add(v+3);
                }
            }
            if(vertices.Count==0)return;
            if(!outlineMaterial){
                var shader=Resources.Load<Shader>("AftermathPlotDiagnostics");
                if(!shader){Debug.LogWarning("Plot diagnostics shader missing.");return;}
                outlineMaterial=new Material(shader){name="Plot diagnostics"};
                shared.Add(outlineMaterial);
            }
            var mesh=new Mesh{name="Final plot boundaries",indexFormat=UnityEngine.Rendering.IndexFormat.UInt32};
            mesh.SetVertices(vertices);mesh.SetUVs(0,tangents);mesh.SetTriangles(indices,0);mesh.UploadMeshData(true);lease.owned.Add(mesh);
            var node=Node("Plot boundary diagnostics",root.transform,Vector3.zero);
            node.gameObject.AddComponent<MeshFilter>().sharedMesh=mesh;
            var renderer=node.gameObject.AddComponent<MeshRenderer>();
            renderer.sharedMaterial=outlineMaterial;renderer.shadowCastingMode=UnityEngine.Rendering.ShadowCastingMode.Off;
            renderer.receiveShadows=false;lease.plotOverlay=renderer;
        }

        void LateUpdate()
        {
            if(Loading)RefreshLoadingScreen();
            if(owner!=this || !reveal) return;
            RefreshDiffusers();
            if(maskDirty)
            {
                reveal.LoadRawTextureData(visibility);
                reveal.Apply(false,false);
                maskDirty=false;
            }
            float radius=Shader.GetGlobalVector("_AM_LampShape").z;
            radius=radius>0?radius:9;
            if(lampsDirty || !Mathf.Approximately(radius,lampRadius)) RefreshLights(radius);
        }

        void OnDisable()
        {
            if(initialized){
                StopAllCoroutines();
                worker=null;
                DiscardPending();
                fading.Clear();
            }
            if(loadingGroup)loadingGroup.gameObject.SetActive(false);
            RestoreTerrainFoliage();
            if(owner==this) Shader.SetGlobalFloat("_AM_TownScale",0);
        }

        void OnEnable()
        {
            if(loadingGroup)loadingGroup.gameObject.SetActive(Loading);
            if(HideVegetation){debugTerrain=GetComponent<Terrain>();if(debugTerrain){terrainFoliage=debugTerrain.drawTreesAndFoliage;debugTerrain.drawTreesAndFoliage=false;}}
            if(owner==this && reveal) BindFields();
            if(initialized && worker==null){
                var block=new MaterialPropertyBlock();
                foreach(var entry in live){
                    foreach(var renderer in entry.Value.GetComponentsInChildren<Renderer>(true)){
                        renderer.GetPropertyBlock(block);block.SetFloat("_AMStreamHide",0);renderer.SetPropertyBlock(block);
                    }
                    foreach(var group in entry.Value.GetComponentsInChildren<TownshipPlants>(true))group.hidden=0;
                    Reveal(entry.Key,1);
                }
                worker=StartCoroutine(StreamChunks());
            }
        }

        [Tooltip("Optional town-specific loading screen logo. Assign a Lichwick logo here, or leave blank for the active town name.")]
        public Texture2D loadingLogo;
        public Texture2D signBackdrop;
        public Font townFont,supportFont;
#if UNITY_EDITOR
        public void ResolveSignAssets(){
            if(!signBackdrop)signBackdrop=UnityEditor.AssetDatabase.LoadAssetAtPath<Texture2D>("Assets/Logo2.png");
            if(!townFont)townFont=UnityEditor.AssetDatabase.LoadAssetAtPath<Font>("Assets/Fonts/Cinzel/static/Cinzel-SemiBold.ttf");
            if(!supportFont)supportFont=UnityEditor.AssetDatabase.LoadAssetAtPath<Font>("Assets/Fonts/Barlow_Condensed/BarlowCondensed-Regular.ttf");
        }
#endif
        internal bool Loading {get;private set;}
        float opacity=1;
        int loaded,total;
        string stage;
        internal event System.Action<GameObject> Shown,Releasing;
        internal IEnumerable<GameObject> ActiveChunks=>live.Values;
        internal static TownshipStream Configured()
        {
            foreach(var s in FindObjectsByType<TownshipStream>(FindObjectsSortMode.None))
                if(s.isActiveAndEnabled && s.start>=0 && s.layers?.Length==5) return s;
            return null;
        }

        void OnGUI()
        {
            if(!Loading) return;
            if(loadingGroup)return;
            int depth=GUI.depth;
            Color color=GUI.color;
            GUI.depth=-32000;
            float w=Mathf.Min(460,Screen.width*.8f), x=(Screen.width-w)*.5f,y=Screen.height*.5f;
            void Bar(Rect rect,Color tint)
            {
                tint.a=opacity;
                GUI.color=tint;
                GUI.DrawTexture(rect,Texture2D.whiteTexture);
            }
            Bar(new Rect(0,0,Screen.width,Screen.height),Color.black);
            if(signBackdrop){
                float aspect=(float)signBackdrop.width/signBackdrop.height;
                float h=Mathf.Min(Screen.height*.73f,Screen.width*.91f/aspect);
                float top=(Screen.height*.84f-h)*.5f;
                var art=new Rect((Screen.width-h*aspect)*.5f,top,h*aspect,h);
                GUI.color=new Color(1,1,1,opacity);
                GUI.DrawTexture(art,signBackdrop,ScaleMode.ScaleToFit,true);
                void Caption(string value,Font font,float size,float centre,float width){
                    var style=new GUIStyle(GUI.skin.label){font=font,alignment=TextAnchor.MiddleCenter,
                        fontSize=Mathf.Max(1,Mathf.RoundToInt(size)),padding=new RectOffset(),richText=false};
                    style.normal.textColor=new Color(1,.94f,.81f);
                    float measured=style.CalcSize(new GUIContent(value)).x;
                    if(measured>width)style.fontSize=Mathf.Max(1,(int)(style.fontSize*width/measured));
                    GUI.Label(new Rect((Screen.width-width)*.5f,centre-size,width,size*2),value,style);
                }
                Caption(DisplayName.ToUpperInvariant(),townFont,h*.19f,top+h*.665f,art.width*.86f);
                Caption("AN AFTERMATH SIMULATION",supportFont,h*.057f,top+h*.855f,art.width*.81f);
                float baseY=art.yMax+Screen.height*.035f;
                Bar(new Rect(x,baseY,w,5),new Color(.24f,.22f,.19f));
                Bar(new Rect(x,baseY,w*Mathf.Clamp01((float)loaded/Mathf.Max(1,total)),5),new Color(1,.78f,.42f));
                GUI.color=new Color(1,1,1,opacity);
                Caption(stage+"    •    "+loaded+" / "+total+" layers",supportFont,
                    Mathf.Clamp(Screen.height*.023f,14,32),baseY+Screen.height*.044f,Screen.width*.91f);
                GUI.color=color;GUI.depth=depth;return;
            }
            Bar(new Rect(x,y+12,w,5),Color.gray);
            Bar(new Rect(x,y+12,w*loaded/Mathf.Max(1,total),5),new Color(.75f,.78f,.65f));
            GUI.color=new Color(1,1,1,opacity);
            var fallbackArt=episode!=null&&episode.artwork?episode.artwork:loadingLogo;
            if(fallbackArt)
            {
                float aspect=(float)fallbackArt.width/Mathf.Max(1,fallbackArt.height);
                float logoWidth=Mathf.Min(w,Mathf.Max(1,y-82)*aspect);
                float logoHeight=logoWidth/aspect;
                GUI.DrawTexture(new Rect((Screen.width-logoWidth)*.5f,y-74-logoHeight,logoWidth,logoHeight),
                    fallbackArt,ScaleMode.ScaleToFit,true);
            }
            GUI.Label(new Rect(x,y-66,w,34),DisplayName.ToUpperInvariant(),
                new GUIStyle(GUI.skin.label){fontSize=24,alignment=TextAnchor.MiddleCenter});
            GUI.Label(new Rect(x,y-36,w,22),episode?.subtitle??"An Aftermath Simulation",
                new GUIStyle(GUI.skin.label){alignment=TextAnchor.MiddleCenter});
            GUI.Label(new Rect(x,y-13,w,24),loaded+" / "+total+" layers",
                new GUIStyle(GUI.skin.label){alignment=TextAnchor.MiddleCenter});
            GUI.Label(new Rect(x,y+26,w,88),stage,new GUIStyle(GUI.skin.label){wordWrap=true});
            GUI.color=color;
            GUI.depth=depth;
        }

        // Keep the lease alive until the final transparent frame. A camera reversal
        // changes the target of the existing transition instead of renting twice.
        readonly HashSet<int> fading=new HashSet<int>();
        IEnumerator Transition(int id,GameObject root,float hidden)
        {
            fading.Add(id);
            var renderers=root.GetComponentsInChildren<Renderer>(true);
            var plants=root.GetComponentsInChildren<TownshipPlants>(true);
            var block=new MaterialPropertyBlock();
            int property=Shader.PropertyToID("_AMStreamHide");
            while(true)
            {
                RefreshOccupancy();
                float target=wanted.Contains(id) || occupied.Contains(id)?0:1;
                hidden=Mathf.MoveTowards(hidden,target,Time.unscaledDeltaTime);
                Reveal(id,Mathf.SmoothStep(0,1,1-hidden*1.6f));
                foreach(var renderer in renderers) if(renderer)
                {
                    renderer.GetPropertyBlock(block);
                    block.SetFloat(property,hidden);
                    renderer.SetPropertyBlock(block);
                }
                foreach(var group in plants) if(group) group.hidden=hidden;
                if(hidden==target){
                    if(hidden==0)break;
                    // At most one expensive return-to-pool in a frame.
                    if(lastRetireFrame!=Time.frameCount){lastRetireFrame=Time.frameCount;break;}
                }
                yield return null;
            }
            fading.Remove(id);
            if(hidden==0) yield break;
            Releasing?.Invoke(root);
            root.SetActive(false);
            foreach(var renderer in renderers) if(renderer)
            {
                renderer.GetPropertyBlock(block);
                block.SetFloat(property,0);
                renderer.SetPropertyBlock(block);
            }
            leases[id].Release();
            leases.Remove(id);
            live.Remove(id);
            if(lampPositions.Remove(id)) lampsDirty=true;
            Destroy(root);
            release=true;
        }
        bool release;

        void OnDestroy()
        {
            DiscardPending();
            if(loadingGroup)Destroy(loadingGroup.gameObject);
            RestoreTerrainFoliage();
            if(owner==this)
            {
                Shader.SetGlobalFloat("_AM_TownScale",0);
                Shader.SetGlobalFloat("_AM_StreamingFog",0);
                owner=null;
            }
            if(reveal) Destroy(reveal);
            if(lighting) Destroy(lighting);
            foreach(var lease in leases.Values) lease.DisposeResources();
            leases.Clear();
            foreach(var asset in shared) if(asset) Destroy(asset);
            if(container) Destroy(container.gameObject);
        }

        public static Vector3 Focus(Camera camera)
        {
            var ray=camera.ViewportPointToRay(new Vector3(.5f,.5f));
            return new Plane(Vector3.up,0).Raycast(ray,out float distance)?ray.GetPoint(distance):camera.transform.position;
        }

        IEnumerator Start()
        {
            if(Configured()!=this) yield break;
#if UNITY_EDITOR
            ResolveSignAssets();
            if(!loadingLogo&&string.Equals(townName,"Grimwick",System.StringComparison.OrdinalIgnoreCase))
                loadingLogo=UnityEditor.AssetDatabase.LoadAssetAtPath<Texture2D>("Assets/Logo.png");
#endif
            Loading=true;
            stage="Preparing colony";
            try { BuildLoadingScreen(); }
            catch(System.Exception error){
                if(loadingGroup)Destroy(loadingGroup.gameObject);
                loadingGroup=null;
                Debug.LogWarning("Using basic loading screen. "+error.Message,this);
            }
            InitFields();
            var terrain=GetComponent<Terrain>();
            if(terrain && (!terrain.materialTemplate || !terrain.materialTemplate.shader ||
                terrain.materialTemplate.shader.name!="Aftermath/Stylise/Terrain"))
                Debug.LogWarning("Township fog requires the Aftermath terrain material. Use Township → World → Set Aftermath Shader.",this);
            game=FindFirstObjectByType<AftermathGame>();
            if(!game) game=new GameObject("Aftermath Game").AddComponent<AftermathGame>();
            game.enabled=true;
            if(sites==null || sites.Length==0)
                stage="Use Town review → Save and enable streaming, then save the scene to connect the simulation.";
            container=new GameObject("Township chunks").transform;
            container.SetParent(transform,false);
            // The terrain is lowered to clear the authored XY ground overlays.
            // The logical grid and simulation share world zero, not the terrain height.
            container.position=Vector3.zero;
            pool=new TownshipPool(container);
            initialized=true;
            worker=StartCoroutine(StreamChunks());
            yield break;
        }

        void RefreshWanted(bool initial,out int x,out int y)
        {
            var cam=Camera.main;
            Vector3 centre=cam?Focus(cam):home;
            x=Mathf.Clamp(Mathf.FloorToInt(centre.x/TownshipPlan.ChunkSize),0,chunksAcross-1);
            y=Mathf.Clamp(Mathf.FloorToInt(centre.z/TownshipPlan.ChunkSize),0,chunksAcross-1);
            if(initial){x=start%chunksAcross;y=start/chunksAcross;}
            wanted.Clear();
            wanted.Add(start);
            if(!initial && game)
            {
                RefreshOccupancy();
                foreach(int id in occupied) wanted.Add(id);
            }
            foreach(var cell in TownshipPlan.Window(y*chunksAcross+x,initial?1:radius,chunksAcross).allPositionsWithin)
                wanted.Add(cell.y*chunksAcross+cell.x);
        }

        void DiscardPending()
        {
            if(pendingId<0)return;
            scratch?.plots.Clear();
            if(lampPositions.Remove(pendingId))lampsDirty=true;
            if(pendingRoot)pendingRoot.SetActive(false);
            pendingLease?.Release();
            if(pendingRoot)Destroy(pendingRoot);
            pendingRoot=null;pendingLease=null;pendingId=-1;
            release=true;
        }

        static readonly Unity.Profiling.ProfilerMarker PublishChunk=new Unity.Profiling.ProfilerMarker("Township.Activation.Publish");

        IEnumerator StreamChunks()
        {
            yield return null;
            if(!cameraPositioned){
                var cam=Camera.main;
                if(cam)cam.transform.position+=home-Focus(cam);
                cameraPositioned=true;
            }
            while(true)
            {
                bool initial=initialLoad;
                RefreshWanted(initial,out int x,out int y);
                expired.Clear();
                foreach(var entry in live)
                    if(!wanted.Contains(entry.Key) && !fading.Contains(entry.Key)) expired.Add(entry.Key);
                foreach(int index in expired) StartCoroutine(Transition(index,live[index],0));
                if(initial) total=wanted.Count*layers.Length;
                int next=-1;
                float best=float.PositiveInfinity;
                foreach(int index in wanted)
                {
                    if(live.ContainsKey(index)) continue;
                    float distance=index==start?-2:occupied.Contains(index)?-1:Mathf.Abs(index%chunksAcross-x)+Mathf.Abs(index/chunksAcross-y);
                    if(distance<best){ next=index; best=distance; }
                }
                if(next<0)
                {
                    if(initial)
                    {
                        stage="Starting simulation";
                        yield return null;
                        if(sites==null || sites.Length==0)
                        {
                            stage="Town review → Save and enable streaming is required for the simulation.";
                            Debug.LogWarning(stage,this);
                            yield return new WaitForSecondsRealtime(2);
                        }
                        else if(!simulationStarted)
                        {
                            try { game.BeginTownship(this); simulationStarted=true; stage="Colony ready"; }
                            catch(System.Exception e){stage=e.Message;Debug.LogException(e,this);yield break;}
                        }
                        while(opacity>0){yield return null;opacity=Mathf.Max(0,opacity-Time.unscaledDeltaTime);}
                        Loading=false;
                        if(loadingGroup)Destroy(loadingGroup.gameObject);
                        initialLoad=false;
                    }
                    if(release && Time.unscaledTime>nextCleanup)
                    {
                        yield return Resources.UnloadUnusedAssets();
                        release=false;
                        nextCleanup=Time.unscaledTime+5;
                    }
                    yield return new WaitForSecondsRealtime(.15f);
                    continue;
                }
                double activationStarted=Time.realtimeSinceStartupAsDouble;
                var root=pendingRoot=new GameObject("Chunk "+(next+1));
                root.transform.SetParent(container,false);
                pendingId=next;
                if(initial)stage=next==start?"Loading colony chunk":"Loading surrounding chunk "+(next+1);
                var lease=pendingLease=new TownshipPool.Lease(pool,!initial);
                var data=new List<ActivationLayer>(layers.Length);
                bool cancelled=false;
                foreach(string path in layers){
                    var request=Resources.LoadAsync<TownshipPayload>(path+"/"+next);
                    while(!request.isDone){RefreshWanted(initial,out _,out _);yield return null;}
                    RefreshWanted(initial,out _,out _);
                    if(!wanted.Contains(next)){cancelled=true;break;}
                    if(request.asset)data.Add(new ActivationLayer{payload=(TownshipPayload)request.asset});
                    else{
                        // Preserve older prefab-only towns; their baked hierarchy
                        // cannot be split into individual models at runtime.
                        var legacy=Resources.LoadAsync<GameObject>(path+"/"+next);
                        while(!legacy.isDone){RefreshWanted(initial,out _,out _);yield return null;}
                        RefreshWanted(initial,out _,out _);
                        if(!wanted.Contains(next)){cancelled=true;break;}
                        if(legacy.asset)data.Add(new ActivationLayer{legacy=(GameObject)legacy.asset});
                        else{
                            stage="Missing Township layer "+path+"/"+next+". Rebuild this layer in Generation.";
                            Debug.LogError(stage,this);
                            DiscardPending();worker=null;yield break;
                        }
                    }
                    yield return null;
                }
                if(cancelled){DiscardPending();yield return null;continue;}

                // Only this worker advances the visual builder. Keep the lease
                // private until all stages finish; cancellation returns it once.
                var activation=Activate(data,root.transform,lease,next,initial);
                System.Exception failure=null;
                bool complete=false;
                try{
                    while(true){
                        RefreshWanted(initial,out _,out _);
                        if(!wanted.Contains(next))break;
                        bool moved;
                        try{moved=activation.MoveNext();}
                        catch(System.Exception error){failure=error;break;}
                        if(!moved){complete=true;break;}
                        yield return activation.Current;
                    }
                }finally{(activation as System.IDisposable)?.Dispose();}
                if(!complete){
                    DiscardPending();
                    if(failure!=null){stage=failure.Message;Debug.LogException(failure,this);worker=null;yield break;}
                    yield return null;continue;
                }

                using(PublishChunk.Auto()){
                    leases.Add(next,lease);
                    live.Add(next,root);
                    pendingRoot=null;pendingLease=null;pendingId=-1;
                    if(lampPositions.ContainsKey(next))lampsDirty=true;
                    if(initial){loaded+=layers.Length;Reveal(next,1);}
                    ApplyDiagnostics(next,root,lease);
                    Shown?.Invoke(root);
                    if(!initial)StartCoroutine(Transition(next,root,1));
                }
                if(UnityEngine.Profiling.Profiler.enabled)
                    Debug.Log($"Township.Activation: chunk {next+1} complete in {(Time.realtimeSinceStartupAsDouble-activationStarted)*1000:F1} ms (wall time).",this);
                yield return null;
            }
        }
    }
}
