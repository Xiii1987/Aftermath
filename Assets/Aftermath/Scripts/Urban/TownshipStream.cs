using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using Unity.Profiling;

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
        [Header("Streaming residency")]
        [Range(0,6)] public int warmChunks=4;
        [Range(0,15)] public float warmSeconds=8;
        [Min(16)] public int warmMemoryMB=128;
        [Min(8)] public int poolMemoryMB=32;
        [Tooltip("Unity allocated-memory pressure threshold in MiB; 0 disables the threshold (OS low-memory signals still apply).")]
        [Min(0)] public int streamingMemoryCeilingMB=4096;
        GameObject pendingRoot;
        TownshipPool.Lease pendingLease;
        int pendingId=-1;

        internal static bool StreamingFogEnabled=>owner && owner.ShowStreamingFog;
        internal bool ShowStreamingFog {get;private set;}=true;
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
        Texture2D reveal, lighting, chunkVisibility;
        byte[] visibility, lux, chunkStates;
        const int Feather=16;
        bool maskDirty, lampsDirty, chunkDirty;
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
            chunkVisibility=Field(chunksAcross,"Township owner visibility",TextureFormat.RG16);
            chunkVisibility.filterMode=FilterMode.Point;
            chunkStates=new byte[2*chunksAcross*chunksAcross];
            for(int i=0;i<chunkStates.Length;i++)chunkStates[i]=255;
            chunkVisibility.LoadRawTextureData(chunkStates);chunkVisibility.Apply(false,false);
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
            Shader.SetGlobalTexture("_AM_ChunkVisibility",chunkVisibility);
            Shader.SetGlobalFloat("_AM_ChunkAcross",chunksAcross);
            Shader.SetGlobalTexture("_AM_Sodium",lighting);
            Shader.SetGlobalFloat("_AM_TownScale",1f/(chunksAcross*TownshipPlan.ChunkSize));
        }

        void SetChunkState(int id,float hide,bool dormant){
            int index=id*2;
            byte value=(byte)Mathf.RoundToInt(Mathf.Clamp01(hide)*255),state=dormant?(byte)255:(byte)0;
            if(chunkStates[index]==value&&chunkStates[index+1]==state)return;
            chunkStates[index]=value;chunkStates[index+1]=state;chunkDirty=true;
        }
        internal static bool ChunkFullyHidden(int id)=>owner&&owner.chunkStates!=null&&id>=0&&id*2<owner.chunkStates.Length&&owner.chunkStates[id*2]==255;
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
            using var sample=LightingRefresh.Auto();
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
            diagnosticsVersion++;
            foreach(var entry in live)QueueDiagnostics(entry.Key,entry.Value,leases[entry.Key]);
        }
        void RestoreTerrainFoliage(){
            if(debugTerrain)debugTerrain.drawTreesAndFoliage=terrainFoliage;
            debugTerrain=null;
        }
        int diagnosticsVersion;
        sealed class DiagnosticWork{
            public int id,version;
            public GameObject root;
            public TownshipPool.Lease lease;
            public IEnumerator steps;
        }
        readonly Queue<DiagnosticWork> diagnosticQueue=new Queue<DiagnosticWork>();
        readonly HashSet<GameObject> diagnosticIds=new HashSet<GameObject>();
        bool AnyDiagnostics=>ShowPlotBoundaries||HideFences||HideVegetation||ShowOriginalPlots||ShowProposedPlots||ShowPlotOwnership||ShowExpandedPlots;
        void QueueDiagnostics(int id,GameObject root,TownshipPool.Lease lease){
            if(!diagnosticIds.Add(root))return;
            diagnosticQueue.Enqueue(new DiagnosticWork{id=id,root=root,lease=lease,version=diagnosticsVersion,
                steps=ApplyDiagnostics(id,root,lease)});
        }
        IEnumerator ApplyDiagnostics(int id,GameObject root,TownshipPool.Lease lease){
            var visibility=lease.DiagnosticSteps(HideFences,HideVegetation);
            while(visibility.MoveNext())yield return null;
            if(ShowPlotBoundaries&&!lease.plotOverlay){
                var overlay=BuildPlotOverlay(id,root,lease);
                while(overlay.MoveNext())yield return null;
            }
            if(lease.plotOverlay)lease.plotOverlay.enabled=ShowPlotBoundaries;
            var stages=ApplyPlotStages(id,root,lease);
            while(stages.MoveNext())yield return null;
        }
        bool AdvanceDiagnostics(){
            if(diagnosticQueue.Count==0)return false;
            var work=diagnosticQueue.Dequeue();
            using(DiagnosticsMarker.Auto()){
                if(live.TryGetValue(work.id,out var root)&&root==work.root&&work.steps.MoveNext()){
                    diagnosticQueue.Enqueue(work);return true;
                }
                (work.steps as System.IDisposable)?.Dispose();
                diagnosticIds.Remove(work.root);
                if(live.TryGetValue(work.id,out root)&&root==work.root&&work.version!=diagnosticsVersion)
                    QueueDiagnostics(work.id,root,work.lease);
            }
            return true;
        }
        void IndexDebugSites(){
            if(debugSites.Count==0)for(int i=0;i<sites.Length;i++){
                int chunk=sites[i].owner;
                if(!debugSites.TryGetValue(chunk,out var list))debugSites.Add(chunk,list=new List<int>());
                list.Add(i);
            }
        }
        IEnumerator BuildPlotOverlay(int id,GameObject root,TownshipPool.Lease lease){
            var town=game?game.CurrentTown:null;
            if(town==null||sites==null)yield break;
            IndexDebugSites();
            if(!debugSites.TryGetValue(id,out var ids))yield break;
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
                yield return null;
            }
            if(vertices.Count==0)yield break;
            if(!outlineMaterial){
                var shader=Resources.Load<Shader>("AftermathPlotDiagnostics");
                if(!shader){Debug.LogWarning("Plot diagnostics shader missing.");yield break;}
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
            if(initialized){
                RefreshWanted(initialLoad,out _,out _);
                ScheduleDepartures();
                UpdatePressure();
                PumpPrefetch();
                FlushDeferredDestruction();
                PumpStreamingWork();
                pendingLease?.focus.DrawPending();
                ReportTelemetry();
            }
            if(owner!=this || !reveal) return;
            RefreshDiffusers();
            if(chunkDirty){
                chunkVisibility.LoadRawTextureData(chunkStates);chunkVisibility.Apply(false,false);chunkDirty=false;
            }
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
                if(pendingRoot)pendingRoot.SetActive(false);
                DiscardPending();
            }
            if(loadingGroup)loadingGroup.gameObject.SetActive(false);
            RestoreTerrainFoliage();
            if(owner==this)Shader.SetGlobalFloat("_AM_TownScale",0);
        }

        void OnEnable()
        {
            if(loadingGroup)loadingGroup.gameObject.SetActive(Loading);
            if(HideVegetation){debugTerrain=GetComponent<Terrain>();if(debugTerrain){terrainFoliage=debugTerrain.drawTreesAndFoliage;debugTerrain.drawTreesAndFoliage=false;}}
            if(owner==this && reveal) BindFields();
            if(initialized && worker==null){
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
        readonly Dictionary<GameObject,BuildingFocus> preparedFocus=new Dictionary<GameObject,BuildingFocus>();
        internal BuildingFocus PreparedFocus(GameObject root)=>preparedFocus.TryGetValue(root,out var focus)?focus:null;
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

        // A single managed workload clock for activation, transitions,
        // diagnostics and retirement. Native async integration remains separate.
        static readonly ProfilerMarker DiagnosticsMarker=new ProfilerMarker("Township.Publish.Diagnostics");
        static readonly ProfilerMarker ShownMarker=new ProfilerMarker("Township.Publish.Shown");
        static readonly ProfilerMarker TransitionSetup=new ProfilerMarker("Township.Transition.Setup");
        static readonly ProfilerMarker TransitionFirst=new ProfilerMarker("Township.Transition.FirstFrame");
        static readonly ProfilerMarker TransitionFade=new ProfilerMarker("Township.Transition.Fade");
        static readonly ProfilerMarker RetireMarker=new ProfilerMarker("Township.Retire.Frame");
        static readonly ProfilerMarker RetireFocusNotify=new ProfilerMarker("Township.Retire.FocusDetach");
        static readonly ProfilerMarker CleanupMarker=new ProfilerMarker("Township.UnloadUnusedAssets");
        static readonly ProfilerMarker LightingRefresh=new ProfilerMarker("Township.Lighting.Refresh");
        int budgetFrame=-1;
        double managedMs;
        static double ElapsedMs(long start)=>(System.Diagnostics.Stopwatch.GetTimestamp()-start)*1000.0/System.Diagnostics.Stopwatch.Frequency;
        void ResetBudget(){if(budgetFrame!=Time.frameCount){budgetFrame=Time.frameCount;managedMs=0;}}
        bool ActivationBudgetAvailable(){ResetBudget();return managedMs<3;}
        void ChargeBudget(long start){ResetBudget();managedMs+=ElapsedMs(start);}
        sealed class FadeWork{
            public int id,frame=-1;
            public float hidden;
            public bool first=true;
        }
        sealed class RetireWork{
            public int id;
            public IEnumerator steps;
        }
        readonly HashSet<int> fading=new HashSet<int>();
        readonly Queue<FadeWork> fadeQueue=new Queue<FadeWork>();
        readonly HashSet<int> retiringIds=new HashSet<int>();
        readonly Queue<RetireWork> retirement=new Queue<RetireWork>();
        void Transition(int id,float hidden){
            using(TransitionSetup.Auto()){
                if(!fading.Add(id))return;
                fadeQueue.Enqueue(new FadeWork{id=id,hidden=hidden});
            }
        }
        bool AdvanceFade(){
            int attempts=fadeQueue.Count;
            while(attempts-->0){
                var work=fadeQueue.Dequeue();
                if(!leases.TryGetValue(work.id,out var lease)){fading.Remove(work.id);continue;}
                if(work.frame==Time.frameCount){fadeQueue.Enqueue(work);continue;}
                using((work.first?TransitionFirst:TransitionFade).Auto()){
                    work.frame=Time.frameCount;work.first=false;
                    bool keep=wanted.Contains(work.id)||occupied.Contains(work.id);
                    work.hidden=Mathf.MoveTowards(work.hidden,keep?0:1,Time.unscaledDeltaTime);
                    SetChunkState(work.id,work.hidden,false);
                    Reveal(work.id,Mathf.SmoothStep(0,1,1-work.hidden*1.6f));
                    if(work.hidden==0&&keep){fading.Remove(work.id);return true;}
                    if(work.hidden==1&&!keep){
                        fading.Remove(work.id);MakeWarm(work.id,live[work.id],lease);return true;
                    }
                }
                fadeQueue.Enqueue(work);return true;
            }
            return false;
        }

        sealed class WarmEntry{
            public int id;
            public GameObject root;
            public TownshipPool.Lease lease;
            public float departed;
            public bool waking;
        }
        readonly Dictionary<int,WarmEntry> warm=new Dictionary<int,WarmEntry>();
        readonly Queue<WarmEntry> warmQueue=new Queue<WarmEntry>();
        long warmBytes;
        int warmHits,warmMisses,warmEvictions;
        static readonly ProfilerMarker WarmHit=new ProfilerMarker("Township.Warm.Hit");
        static readonly ProfilerMarker WarmMiss=new ProfilerMarker("Township.Warm.Miss");
        static readonly ProfilerMarker WarmSuspend=new ProfilerMarker("Township.Warm.Suspend");
        static readonly ProfilerMarker WarmResume=new ProfilerMarker("Township.Warm.Resume");
        static readonly ProfilerMarker WarmEvict=new ProfilerMarker("Township.Warm.Evict");
        void ScheduleDepartures(){
            expired.Clear();
            foreach(var entry in live)if(!wanted.Contains(entry.Key)&&!fading.Contains(entry.Key))expired.Add(entry.Key);
            foreach(int id in expired)Transition(id,0);
        }
        void MakeWarm(int id,GameObject root,TownshipPool.Lease lease){
            using(RetireFocusNotify.Auto())Releasing?.Invoke(root);
            live.Remove(id);
            if(lampPositions.ContainsKey(id))lampsDirty=true;
            SetChunkState(id,1,true);
            lease.BeginWarm();
            var entry=new WarmEntry{id=id,root=root,lease=lease,departed=Time.unscaledTime};
            warm.Add(id,entry);warmQueue.Enqueue(entry);warmBytes+=lease.EstimatedBytes;
        }
        void EvictWarm(WarmEntry entry){
            using(WarmEvict.Auto()){
                warm.Remove(entry.id);warmBytes-=entry.lease.EstimatedBytes;warmEvictions++;
                preparedFocus.Remove(entry.root);leases.Remove(entry.id);
                lampPositions.Remove(entry.id);
                QueueRetirement(entry.id,entry.root,entry.lease);
            }
        }
        bool AdvanceWarm(){
            // Never evict a newly wanted or occupied lease. Oldest eligible
            // entry is removed first on count, age or estimated memory pressure.
            WarmEntry victim=null;
            foreach(var entry in warm.Values){
                if(wanted.Contains(entry.id)||occupied.Contains(entry.id))continue;
                if(victim==null||entry.departed<victim.departed)victim=entry;
            }
            if(victim!=null&&(warm.Count>Mathf.Clamp(warmChunks,0,6)||warmBytes>(long)warmMemoryMB*1048576L||
                Time.unscaledTime-victim.departed>=warmSeconds||memoryPressure)){
                EvictWarm(victim);return true;
            }
            int attempts=warmQueue.Count;
            while(attempts-->0){
                var entry=warmQueue.Dequeue();
                if(!warm.TryGetValue(entry.id,out var current)||current!=entry)continue;
                bool wake=wanted.Contains(entry.id)||occupied.Contains(entry.id);
                if(wake&&!entry.waking){using(WarmHit.Auto())warmHits++;entry.waking=true;}
                if(!wake)entry.waking=false;
                if(!wake&&entry.lease.WarmReady){warmQueue.Enqueue(entry);continue;}
                using((wake?WarmResume:WarmSuspend).Auto())entry.lease.WarmStep(!wake);
                if(wake&&entry.lease.AwakeReady){
                    warm.Remove(entry.id);warmBytes-=entry.lease.EstimatedBytes;
                    live.Add(entry.id,entry.root);
                    if(lampPositions.ContainsKey(entry.id))lampsDirty=true;
                    SetChunkState(entry.id,1,false);
                    // Cached diagnostics are updated only if the settings
                    // have changed while the lease was suspended.
                    if(AnyDiagnostics||entry.lease.plotOverlay||entry.lease.plotStages!=null||entry.lease.DiagnosticsDirty)
                        QueueDiagnostics(entry.id,entry.root,entry.lease);
                    using(ShownMarker.Auto())Shown?.Invoke(entry.root);
                    Transition(entry.id,1);return true;
                }
                warmQueue.Enqueue(entry);return true;
            }
            return false;
        }
        void QueueRetirement(int id,GameObject root,TownshipPool.Lease lease){
            if(!retiringIds.Add(id))return;
            SetChunkState(id,1,true);
            lease.FinishAsync();
            retirement.Enqueue(new RetireWork{id=id,steps=lease.ReleaseSteps(root)});
        }
        bool AdvanceRetirement(){
            if(retirement.Count==0||(!tearingDown&&pool.DestructionBacklogFull))return false;
            var work=retirement.Dequeue();
            using(RetireMarker.Auto()){
                if(work.steps.MoveNext())retirement.Enqueue(work);
                else{
                    (work.steps as System.IDisposable)?.Dispose();
                    retiringIds.Remove(work.id);
                }
            }
            return true;
        }
        int serviceCursor,nextDestroyFrame,lastDestroyFrame=-1,lastPayloadActivityFrame=-1;
        bool tearingDown;
        static readonly ProfilerMarker DestroyWindowMarker=new ProfilerMarker("Township.Retire.DestroyWindow");
        bool DestructionDue=>pool!=null&&pool.PendingDestroyCount>0&&Time.frameCount>=nextDestroyFrame;
        bool CanStartNativeWork()=>!DestructionDue&&lastDestroyFrame!=Time.frameCount&&cleanupOperation==null;
        // When destruction is due, don't issue new native loads. Already
        // issued requests finish normally, then one bounded destruction window
        // runs without a new loading lock acquisition in that frame.
        void FlushDeferredDestruction(){
            if(!DestructionDue||OutstandingRequests()!=0||pool.NativePending!=0||cleanupOperation!=null||
                lastPayloadActivityFrame==Time.frameCount||pool.NativeActivityFrame==Time.frameCount)return;
            ResetBudget();
            long began=System.Diagnostics.Stopwatch.GetTimestamp();
            using(DestroyWindowMarker.Auto())pool.FlushDestroy(8);
            ChargeBudget(began);
            lastDestroyFrame=Time.frameCount;
            // Always give demand a launch opportunity between windows.
            nextDestroyFrame=Time.frameCount+(memoryPressure?2:3);
        }
        void PumpStreamingWork(){
            ResetBudget();
            long began=System.Diagnostics.Stopwatch.GetTimestamp();
            // Up to 3 ms for retirement/fades/diagnostics, with a 5 ms
            // combined managed target. Rotate so neither path starves.
            for(int step=0;step<256&&managedMs<5&&ElapsedMs(began)<3;step++){
                long quantum=System.Diagnostics.Stopwatch.GetTimestamp();
                bool moved=false;
                for(int i=0;i<5&&!moved;i++){
                    int lane=serviceCursor;serviceCursor=(serviceCursor+1)%5;
                    moved=lane==0?AdvanceFade():lane==1?AdvanceRetirement():lane==2?AdvanceDiagnostics():lane==3?AdvanceWarm():AdvancePoolTrim();
                }
                ChargeBudget(quantum);
                if(!moved)break;
            }
        }

        void OnDestroy()
        {
            Application.lowMemory-=LowMemory;
            tearingDown=true;DiscardPending();
            // Warm leases also own resources, including retained foliage buffers.
            foreach(var entry in warm.Values)QueueRetirement(entry.id,entry.root,entry.lease);
            foreach(var entry in warm.Values)leases.Remove(entry.id);
            warm.Clear();warmQueue.Clear();payloads.Clear();
            // Scene teardown is not a streaming frame; drain ownership before
            // destroying the pool, including partially recycled leases.
            while(retirement.Count>0)AdvanceRetirement();
            if(loadingGroup)Destroy(loadingGroup.gameObject);
            RestoreTerrainFoliage();
            if(owner==this)
            {
                Shader.SetGlobalFloat("_AM_TownScale",0);
                Shader.SetGlobalFloat("_AM_StreamingFog",0);
                Shader.SetGlobalFloat("_AM_ChunkAcross",0);
                owner=null;
            }
            if(reveal) Destroy(reveal);
            if(lighting) Destroy(lighting);
            if(chunkVisibility)Destroy(chunkVisibility);
            foreach(var lease in leases.Values) lease.DisposeResources();
            leases.Clear();
            if(pool!=null)pool.FlushDestroy(int.MaxValue);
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
            pool=new TownshipPool(container,(long)poolMemoryMB*1048576L,CanStartNativeWork);
            Application.lowMemory+=LowMemory;
            initialized=true;
            worker=StartCoroutine(StreamChunks());
            yield break;
        }

        int wantedFrame=-1,wantedX,wantedY;
        bool wantedInitial;
        void RefreshWanted(bool initial,out int x,out int y)
        {
            if(wantedFrame==Time.frameCount&&wantedInitial==initial){x=wantedX;y=wantedY;return;}
            wantedFrame=Time.frameCount;wantedInitial=initial;
            var cam=Camera.main;
            Vector3 centre=cam?Focus(cam):home;
            if(!cameraSampled){lastCameraFocus=lastMovementFocus=centre;cameraSampled=true;lastMovement=Time.unscaledTime;}
            var delta=centre-lastCameraFocus;
            if(delta.sqrMagnitude>.04f){travelDirection=new Vector2(delta.x,delta.z).normalized;lastCameraFocus=centre;}
            if((centre-lastMovementFocus).sqrMagnitude>4){lastMovementFocus=centre;lastMovement=Time.unscaledTime;}
            x=Mathf.Clamp(Mathf.FloorToInt(centre.x/TownshipPlan.ChunkSize),0,chunksAcross-1);
            y=Mathf.Clamp(Mathf.FloorToInt(centre.z/TownshipPlan.ChunkSize),0,chunksAcross-1);
            if(initial){x=start%chunksAcross;y=start/chunksAcross;}
            if(x!=wantedX||y!=wantedY)lastMovement=Time.unscaledTime;
            wantedX=x;wantedY=y;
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
            CancelDemand(pendingId);
            if(lampPositions.Remove(pendingId))lampsDirty=true;
            if(pendingLease!=null)QueueRetirement(pendingId,pendingRoot,pendingLease);
            else if(pendingRoot){if(pool!=null)pool.DeferDestroy(pendingRoot);else Destroy(pendingRoot);}
            pendingRoot=null;pendingLease=null;pendingId=-1;
        }

        // At most two native ResourceRequests overall and three chunk
        // entries (including the demanded entry). Requests cannot be cancelled
        // by Unity; obsolete requests are drained instead of abandoned.
        sealed class PayloadEntry{
            public int id,index;
            public Object[] assets;
            public ResourceRequest request;
            public bool legacy,failed;
            public float touched;
            public bool Complete=>index==assets.Length;
        }
        const int PayloadCapacity=3,RequestLimit=2;
        readonly Dictionary<int,PayloadEntry> payloads=new Dictionary<int,PayloadEntry>();
        int demandId=-1,prefetchHits,prefetchMisses,prefetchRequests,prefetchEvictions;
        Vector3 lastCameraFocus,lastMovementFocus;
        Vector2 travelDirection;
        bool cameraSampled;
        static readonly ProfilerMarker PrefetchMarker=new ProfilerMarker("Township.Prefetch.Poll");
        static readonly ProfilerMarker PrefetchHit=new ProfilerMarker("Township.Prefetch.Hit");
        static readonly ProfilerMarker PrefetchMiss=new ProfilerMarker("Township.Prefetch.Miss");
        static readonly ProfilerMarker PrefetchRequest=new ProfilerMarker("Township.Prefetch.Request");
        static readonly ProfilerMarker PrefetchEvict=new ProfilerMarker("Township.Prefetch.Evict");
        int OutstandingRequests(){
            int count=0;
            foreach(var entry in payloads.Values)if(entry.request!=null)count++;
            return count;
        }
        void DropPayload(int id){
            using(PrefetchEvict.Auto())if(payloads.Remove(id))prefetchEvictions++;
        }
        bool MakePayloadRoom(int protectedId){
            if(payloads.Count<PayloadCapacity)return true;
            PayloadEntry oldest=null;
            foreach(var entry in payloads.Values){
                if(entry.id==demandId||entry.id==protectedId||entry.request!=null)continue;
                if(oldest==null||entry.touched<oldest.touched)oldest=entry;
            }
            if(oldest==null)return false;
            DropPayload(oldest.id);return true;
        }
        PayloadEntry DemandPayload(int id){
            demandId=id;
            if(payloads.TryGetValue(id,out var entry)){
                using(PrefetchHit.Auto())prefetchHits++;
                if(entry.request!=null)entry.request.priority=10;
                entry.touched=Time.unscaledTime;return entry;
            }
            using(PrefetchMiss.Auto())prefetchMisses++;
            if(!MakePayloadRoom(id))throw new System.InvalidOperationException("Township payload cache has no demand slot.");
            entry=new PayloadEntry{id=id,assets=new Object[layers.Length],touched=Time.unscaledTime};
            payloads.Add(id,entry);return entry;
        }
        void CancelDemand(int id){
            if(demandId==id)demandId=-1;
            if(!payloads.TryGetValue(id,out var entry))return;
            if(entry.request!=null)entry.request.priority=-1;
            else if(entry.failed||memoryPressure)DropPayload(id);
        }
        void AdvancePayload(PayloadEntry entry,bool demand){
            if(entry.Complete||entry.failed)return;
            if(entry.request!=null){
                if(!entry.request.isDone)return;
                var asset=entry.request.asset;entry.request=null;lastPayloadActivityFrame=Time.frameCount;
                if(asset){entry.assets[entry.index++]=asset;entry.legacy=false;}
                else if(!entry.legacy)entry.legacy=true;
                else entry.failed=true;
                return;
            }
            if(OutstandingRequests()>=RequestLimit||!CanStartNativeWork())return;
            using(PrefetchRequest.Auto()){
                string path=layers[entry.index]+"/"+entry.id;
                entry.request=entry.legacy?Resources.LoadAsync<GameObject>(path):Resources.LoadAsync<TownshipPayload>(path);
                entry.request.priority=demand?10:-1;
                prefetchRequests++;lastPayloadActivityFrame=Time.frameCount;
            }
        }
        int PrefetchCandidate(){
            // Fill the next current-window/occupied demand before predicting
            // the leading edge of the future camera window.
            int candidate=-1;float best=float.PositiveInfinity;
            foreach(int id in wanted){
                if(id==demandId||id==pendingId||live.ContainsKey(id)||warm.ContainsKey(id)||retiringIds.Contains(id))continue;
                if(payloads.TryGetValue(id,out var existing)&&(existing.Complete||existing.failed))continue;
                float distance=occupied.Contains(id)?-1:Mathf.Abs(id%chunksAcross-wantedX)+Mathf.Abs(id/chunksAcross-wantedY);
                if(distance<best){best=distance;candidate=id;}
            }
            if(candidate>=0||travelDirection.sqrMagnitude<.01f)return candidate;
            int dx=0,dy=0;
            if(Mathf.Abs(travelDirection.x)>=Mathf.Abs(travelDirection.y))dx=travelDirection.x>0?1:-1;
            else dy=travelDirection.y>0?1:-1;
            for(int offset=0;offset<=radius*2;offset++){
                int side=offset==0?0:((offset+1)/2)*(offset%2==1?1:-1);
                int x=wantedX+dx*(radius+1)+(dy!=0?side:0),y=wantedY+dy*(radius+1)+(dx!=0?side:0);
                if((uint)x>=chunksAcross||(uint)y>=chunksAcross)continue;
                int id=y*chunksAcross+x;
                if(wanted.Contains(id)||live.ContainsKey(id)||warm.ContainsKey(id)||retiringIds.Contains(id)||id==pendingId)continue;
                if(payloads.TryGetValue(id,out var entry)&&(entry.Complete||entry.failed))continue;
                return id;
            }
            return -1;
        }
        bool UsefulPayload(int id){
            if(wanted.Contains(id))return true;
            if(travelDirection.sqrMagnitude<.01f)return false;
            int x=id%chunksAcross-wantedX,y=id/chunksAcross-wantedY;
            if(Mathf.Abs(travelDirection.x)>=Mathf.Abs(travelDirection.y))
                return x==(travelDirection.x>0?radius+1:-radius-1)&&Mathf.Abs(y)<=radius;
            return y==(travelDirection.y>0?radius+1:-radius-1)&&Mathf.Abs(x)<=radius;
        }
        bool MakeSpeculativeRoom(){
            if(payloads.Count<PayloadCapacity)return true;
            PayloadEntry oldest=null;
            foreach(var entry in payloads.Values){
                if(entry.id==demandId||entry.request!=null||UsefulPayload(entry.id))continue;
                if(oldest==null||entry.touched<oldest.touched)oldest=entry;
            }
            if(oldest==null)return false;
            DropPayload(oldest.id);return true;
        }
        void PumpPrefetch(){
            using var sample=PrefetchMarker.Auto();
            // Drain outstanding speculative/cancelled work even under pressure.
            bool speculativeOutstanding=false;
            foreach(var entry in payloads.Values){
                if(entry.id==demandId||entry.request==null)continue;
                AdvancePayload(entry,false);
                if(entry.request!=null)speculativeOutstanding=true;
            }
            if(memoryPressure||cleanupOperation!=null){
                int evict=-1;
                foreach(var entry in payloads.Values)if(entry.id!=demandId&&entry.request==null){evict=entry.id;break;}
                if(evict>=0)DropPayload(evict);
                return;
            }
            if(initialLoad||speculativeOutstanding||OutstandingRequests()>=RequestLimit)return;
            int id=PrefetchCandidate();
            if(id<0)return;
            if(!payloads.TryGetValue(id,out var work)){
                if(!MakeSpeculativeRoom())return;
                work=new PayloadEntry{id=id,assets=new Object[layers.Length]};
                payloads.Add(id,work);
            }
            work.touched=Time.unscaledTime;
            AdvancePayload(work,false);
        }

        bool memoryPressure,lowMemorySignal;
        float pressureCheck,lastMovement,nextTelemetry;
        AsyncOperation cleanupOperation;
        IEnumerator poolTrim;
        static readonly ProfilerMarker PressureMarker=new ProfilerMarker("Township.Resources.MemoryPressure");
        static readonly ProfilerMarker PoolTrimMarker=new ProfilerMarker("Township.Pool.Trim");
        void LowMemory(){lowMemorySignal=true;pressureCheck=0;}
        void UpdatePressure(){
            if(cleanupOperation!=null&&cleanupOperation.isDone){
                cleanupOperation=null;lowMemorySignal=false;pressureCheck=0;
            }
            if(Time.unscaledTime<pressureCheck)return;
            pressureCheck=Time.unscaledTime+1;
            using(PressureMarker.Auto()){
                bool high=streamingMemoryCeilingMB>0&&UnityEngine.Profiling.Profiler.GetTotalAllocatedMemoryLong()>(long)streamingMemoryCeilingMB*1048576L;
                bool next=high||lowMemorySignal;
                if(next&&!memoryPressure)poolTrim=pool.Trim();
                memoryPressure=next;pool.MemoryPressure=next;
            }
        }
        bool AdvancePoolTrim(){
            if(poolTrim==null||pool.DestructionBacklogFull)return false;
            using(PoolTrimMarker.Auto())if(poolTrim.MoveNext())return true;
            (poolTrim as System.IDisposable)?.Dispose();poolTrim=null;return true;
        }
        void MaybeCleanup(){
            if(cleanupOperation!=null)return;
            // Ordinary travel/retirement never triggers global asset GC.
            // Even pressure-triggered cleanup waits for a quiet handover.
            if(!memoryPressure||Time.unscaledTime<nextCleanup||Time.unscaledTime-lastMovement<15||
                pendingId>=0||retirement.Count>0||warm.Count>0||fadeQueue.Count>0||poolTrim!=null||pool.PendingDestroyCount>0||pool.NativePending>0||OutstandingRequests()>0||payloads.Count>0)return;
            using(CleanupMarker.Auto())cleanupOperation=Resources.UnloadUnusedAssets();
            nextCleanup=Time.unscaledTime+120;
        }
        void ReportTelemetry(){
            if(!UnityEngine.Profiling.Profiler.enabled||Time.unscaledTime<nextTelemetry)return;
            nextTelemetry=Time.unscaledTime+10;
            Debug.Log($"Township residency: active {live.Count}, warm {warm.Count} ({warmBytes/1048576.0:F1} MiB est), retiring {retirement.Count}; warm hits {warmHits}, misses {warmMisses}, evictions {warmEvictions}. Prefetch: {payloads.Count} entries/{OutstandingRequests()} requests, hits {prefetchHits}, misses {prefetchMisses}, requests {prefetchRequests}, evictions {prefetchEvictions}. Pool: {pool.Telemetry()}",this);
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
                ScheduleDepartures();
                if(initial) total=wanted.Count*layers.Length;
                int next=-1;
                float best=float.PositiveInfinity;
                foreach(int index in wanted)
                {
                    if(live.ContainsKey(index)||warm.ContainsKey(index)||retiringIds.Contains(index))continue;
                    float distance=index==start?-2:occupied.Contains(index)?-1:Mathf.Abs(index%chunksAcross-x)+Mathf.Abs(index/chunksAcross-y);
                    if(distance<best){ next=index; best=distance; }
                }
                if(next<0)
                {
                    if(initial&&retiringIds.Count>0){yield return null;continue;}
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
                    MaybeCleanup();
                    yield return null;
                    continue;
                }
                using(WarmMiss.Auto())warmMisses++;
                double activationStarted=Time.realtimeSinceStartupAsDouble;
                var root=pendingRoot=new GameObject("Chunk "+(next+1));
                root.transform.SetParent(container,false);
                pendingId=next;
                SetChunkState(next,initial?0:1,false);
                if(initial)stage=next==start?"Loading colony chunk":"Loading surrounding chunk "+(next+1);
                var lease=pendingLease=new TownshipPool.Lease(pool,next);
                lease.focus=new BuildingFocus(root.transform,lease);
                lease.focus.Bind(game?game.CurrentTown:null,Camera.main);
                var payload=DemandPayload(next);
                bool cancelled=false;
                while(!payload.Complete&&!payload.failed){
                    RefreshWanted(initial,out _,out _);
                    if(!wanted.Contains(next)){cancelled=true;break;}
                    AdvancePayload(payload,true);
                    if(!payload.Complete&&!payload.failed)yield return null;
                }
                if(cancelled){CancelDemand(next);DiscardPending();yield return null;continue;}
                if(payload.failed){
                    stage="Missing Township layer "+layers[payload.index]+"/"+next+". Rebuild this layer in Generation.";
                    Debug.LogError(stage,this);CancelDemand(next);DiscardPending();worker=null;yield break;
                }
                var data=new List<ActivationLayer>(layers.Length);
                foreach(var asset in payload.assets)data.Add(asset is TownshipPayload baked?
                    new ActivationLayer{payload=baked}:new ActivationLayer{legacy=(GameObject)asset});
                payloads.Remove(next);demandId=-1;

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
                    preparedFocus.Add(root,lease.focus);
                    using(DiagnosticsMarker.Auto())if(AnyDiagnostics)QueueDiagnostics(next,root,lease);
                    using(ShownMarker.Auto())Shown?.Invoke(root);
                    if(!initial)Transition(next,1);
                }
                if(UnityEngine.Profiling.Profiler.enabled)
                    Debug.Log($"Township.Activation: chunk {next+1} complete in {(Time.realtimeSinceStartupAsDouble-activationStarted)*1000:F1} ms (wall time). Rentals {lease.RentalCount}, renderers {lease.renderers.Count}, fence groups {lease.boundaryGroups} ({lease.groupedBoundaryParts} parts), separate baked boundary parts {lease.boundaryParts}, baked surfaces {lease.bakedSurfaces}, instanced trees {lease.instancedTrees} ({lease.instancedParts} mesh slots), native trees {lease.nativeTrees}, instanced outdoor props {lease.instancedOutdoor}.",this);
                yield return null;
            }
        }
    }
}
