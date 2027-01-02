using System.Linq;
using System.Collections.Generic;
using UnityEngine;
using UnityEditor;
using System.IO;

namespace Aftermath.Prototype
{
    internal sealed partial class CharacterAnimationPreviewWindow
    {
        int labPage=1,detailPage;
        Vector2 cards,details,pan;
        float cardSize=76,zoom=1,split=.47f;
        string query="",jobFilter="",captureStatus;
        CharacterPoolEntry chosen;
        AnimationClip audition;
        bool rest,framing,autoPortrait=true;
        static readonly string[] Pages={"Animation Preview","Characters","Zombies","Professions","Attributes","Spawn Settings","Pathfinding"};
        internal void DrawInSuite(){
            mode=PreviewMode.Humanoid3D;
            using(new EditorGUILayout.HorizontalScope()){
                using(new EditorGUILayout.VerticalScope(GUILayout.Width(145))){
                    int page=GUILayout.SelectionGrid(labPage,Pages,1,GUILayout.Height(210));
                    if(page!=labPage){PausePreview();labPage=page;query=jobFilter="";scroll=details=cards=Vector2.zero;GUIUtility.ExitGUI();}
                    // DrawCharacterLibrary can populate library later in this same layout pass.
                    using(new EditorGUI.DisabledScope(!library))
                        if(GUILayout.Button("Save library") && library)SaveLibrary();
                }
                using(new EditorGUILayout.VerticalScope()){
                    if(labPage==0){using(var area=new EditorGUILayout.ScrollViewScope(scroll)){scroll=area.scrollPosition;DrawHumanoid();}return;}
                    DrawCharacterLibrary();
                    if(!library){if(humanoidPreview!=null)ReleaseHumanoid();return;}
                    if(labPage<3){Roster(labPage==2);return;}
                    using(var area=new EditorGUILayout.ScrollViewScope(scroll)){
                        scroll=area.scrollPosition;
                        if(labPage==5){SpawnWeights();return;}
                        if(labPage==6){PathfindingCards();return;}
                        using(var data=new SerializedObject(library)){
                            if(labPage==4){
                                foreach(var field in new[]{"baseStats","minimum","maximum","variation","defaults"})
                                    EditorGUILayout.PropertyField(data.FindProperty(field),true);
                                MovementDurationCards(data.FindProperty("defaults"));
                                EditorGUILayout.HelpBox("Base + profession + personal modifier ± variation, clamped at spawn. Movement defaults apply to new survivors.",MessageType.Info);
                            }else{
                                var jobs=data.FindProperty("professions");
                                for(int i=0;i<jobs.arraySize;i++){
                                    var job=jobs.GetArrayElementAtIndex(i);
                                    var name=job.FindPropertyRelative("name");
                                    job.isExpanded=EditorGUILayout.Foldout(job.isExpanded,name.stringValue,true);
                                    if(!job.isExpanded)continue;
                                    EditorGUILayout.PropertyField(name);
                                    EditorGUILayout.PropertyField(job.FindPropertyRelative("bonuses"),true);
                                    EditorGUILayout.PropertyField(job.FindPropertyRelative("skills"),true);
                                    string id=job.FindPropertyRelative("id").stringValue;
                                    bool inUse=library.prefabs.Any(e=>e!=null&&e.professionId==id);
                                    using(new EditorGUI.DisabledScope(inUse))
                                        if(GUILayout.Button(inUse?"Assigned to characters":"Remove profession")){jobs.DeleteArrayElementAtIndex(i);break;}
                                }
                                if(GUILayout.Button("+ Profession")){
                                    data.ApplyModifiedProperties();Undo.RecordObject(library,"Add profession");
                                    library.professions.Add(new LabProfession());SaveLibrary();GUIUtility.ExitGUI();
                                }
                            }
                            data.ApplyModifiedProperties();
                        }
                    }
                }
            }
        }
        // Same 88px transparent green-border cards and centred 72px diagram
        // used in Township, with a short explanatory line below the control.
        float PathCard(string title,string explanation,float value,float min,float max,int diagram=0,bool integer=false){
            Rect frame=EditorGUILayout.GetControlRect(false,88);
            Rect aid=new Rect(frame.xMax-80,frame.y+8,72,72);
            Rect left=new Rect(frame.x+10,frame.y+8,Mathf.Max(40,frame.width-101),19);
            EditorGUI.LabelField(left,title,EditorStyles.boldLabel);
            left.y+=23;
            EditorGUI.BeginChangeCheck();
            float next=integer?EditorGUI.IntSlider(left,Mathf.RoundToInt(value),(int)min,(int)max):
                EditorGUI.Slider(left,value,min,max);
            if(EditorGUI.EndChangeCheck())value=next;
            left.y+=22;left.height=32;
            EditorGUI.LabelField(left,explanation,EditorStyles.wordWrappedMiniLabel);
            if(Event.current.type==EventType.Repaint){
                var green=new Color(.28f,.77f,.48f);
                EditorGUI.DrawRect(new Rect(frame.x,frame.y,frame.width,1),green);
                EditorGUI.DrawRect(new Rect(frame.x,frame.yMax-1,frame.width,1),green);
                EditorGUI.DrawRect(new Rect(frame.x,frame.y,1,frame.height),green);
                EditorGUI.DrawRect(new Rect(frame.xMax-1,frame.y,1,frame.height),green);
                EditorGUI.DrawRect(aid,new Color(.08f,.16f,.15f));
                float t=Mathf.InverseLerp(min,max,value);
                Color old=Handles.color;Handles.color=new Color(.52f,.84f,.6f);
                if(diagram>=10&&diagram<=13){
                    // Representative heading change in each band; green is the
                    // actual trim distance along each leg, not a circle radius.
                    float angle=diagram==10?7.5f:diagram==11?22.5f:diagram==12?37.5f:90f;
                    float half=angle*Mathf.Deg2Rad*.5f;
                    Vector2 u=new Vector2(Mathf.Cos(half),-Mathf.Sin(half));
                    Vector2 v=new Vector2(Mathf.Cos(half),Mathf.Sin(half));
                    Vector2 corner=aid.center-Vector2.down*(Mathf.Sin(half)*9);
                    Vector2 a=corner-u*31,b=corner+v*31;
                    float distance=30*t;
                    Vector2 entry=corner-u*distance,exit=corner+v*distance;
                    Color curve=Handles.color;
                    Handles.color=new Color(.32f,.43f,.37f);
                    Handles.DrawAAPolyLine(1,new Vector3[]{a,corner,b});
                    Handles.color=curve;
                    Handles.DrawAAPolyLine(2,new Vector3[]{a,entry});
                    Handles.DrawAAPolyLine(2,new Vector3[]{exit,b});
                    if(distance>.01f){
                        var samples=new Vector3[13];
                        for(int i=0;i<samples.Length;i++){
                            float f=i/(float)(samples.Length-1);
                            samples[i]=Vector2.Lerp(Vector2.Lerp(entry,corner,f),Vector2.Lerp(corner,exit,f),f);
                        }
                        Handles.DrawAAPolyLine(2,samples);
                        EditorGUI.DrawRect(new Rect(entry.x-1.5f,entry.y-1.5f,3,3),Color.white);
                        EditorGUI.DrawRect(new Rect(exit.x-1.5f,exit.y-1.5f,3,3),Color.white);
                    }
                }else if(diagram==2){
                    float spacing=3+19*t;
                    for(int i=-1;i<=1;i++)Handles.DrawAAPolyLine(i==0?3:1,new Vector3[]{
                        new Vector3(aid.center.x+i*spacing,aid.y+10),new Vector3(aid.center.x+i*spacing,aid.yMax-10)});
                }else{
                    EditorGUI.DrawRect(new Rect(aid.x+9,aid.center.y-6,54,12),new Color(.21f,.31f,.26f));
                    EditorGUI.DrawRect(new Rect(aid.x+9,aid.center.y-6,54*t,12),green);
                }
                Handles.color=old;
            }
            return value;
        }
        void FloatCard(SerializedProperty property,string title,string hint,float min,float max,int diagram=0){
            property.floatValue=PathCard(title,hint,property.floatValue,min,max,diagram);
        }
        void MovementDurationCards(SerializedProperty movement){
            var capacity=movement.FindPropertyRelative("capacity");
            var drain=movement.FindPropertyRelative("drain");
            var recovery=movement.FindPropertyRelative("recovery");
            float cap=Mathf.Max(1,capacity.floatValue);
            float jog=drain.floatValue>0?cap/drain.floatValue:180;
            float walk=recovery.floatValue>0?cap/recovery.floatValue:90;
            float next=PathCard("Jog duration (seconds)","Full stamina to empty at 1× speed.",jog,5,180);
            if(!Mathf.Approximately(next,jog))drain.floatValue=cap/next;
            next=PathCard("Walking recovery (seconds)","Empty to full while walking at 1×.",walk,2,90);
            if(!Mathf.Approximately(next,walk))recovery.floatValue=cap/next;
        }
        void PathfindingCards(){
            using(var data=new SerializedObject(library)){
                FloatCard(data.FindProperty("curveDistance0To15"),"0–15° curve distance (m)","Distance along each leg of a shallow turn.",0,CharacterLibrary.MaxCurveDistance,10);
                FloatCard(data.FindProperty("curveDistance15To30"),"15–30° curve distance (m)","Distance along each leg of a gentle turn.",0,CharacterLibrary.MaxCurveDistance,11);
                FloatCard(data.FindProperty("curveDistance30To45"),"30–45° curve distance (m)","Distance along each leg of a medium turn.",0,CharacterLibrary.MaxCurveDistance,12);
                FloatCard(data.FindProperty("curveDistance45To180"),"45–180° curve distance (m)","Sharper turns; zero leaves the original corner.",0,CharacterLibrary.MaxCurveDistance,13);
                FloatCard(data.FindProperty("preferredObstacleClearance"),"Preferred obstacle clearance (m)","Distance from walls and fences; narrow entrances use body clearance.",CharacterLibrary.MinimumBodyClearance,CharacterLibrary.MaximumObstacleClearance,2);
                FloatCard(data.FindProperty("pathClearance"),"Path clearance (m)","Extra side probes; values above body clearance also widen the hard check.",0,.45f,2);
                if(data.ApplyModifiedProperties())EditorUtility.SetDirty(library);
            }
            var game=Object.FindFirstObjectByType<AftermathGame>(FindObjectsInactive.Include);
            var preset=game&&game.preset?game.preset:Resources.Load<SandboxSettings>("AftermathDefault");
            if(!preset){
                EditorGUILayout.HelpBox("Assign a Sandbox preset to edit shared A* search and retry settings.",MessageType.Info);
                return;
            }
            EditorGUILayout.LabelField("Sandbox preset",preset.name);
            using(var data=new SerializedObject(preset)){
                var budget=data.FindProperty("survivorRouteBudget");
                budget.intValue=(int)PathCard("A* search budget","Maximum search pops per actor update.",budget.intValue,64,2048,0,true);
                FloatCard(data.FindProperty("repathInterval"),"Repath interval (seconds)","Minimum interval for existing route retries.",.2f,5);
                EditorGUILayout.PropertyField(data.FindProperty("traceSurvivorRoutes"));
                if(data.ApplyModifiedProperties()){EditorUtility.SetDirty(preset);AssetDatabase.SaveAssetIfDirty(preset);}
            }
        }
        void SelectProfile(CharacterPoolEntry e){
            if(chosen==e)return;
            chosen=e;ReleaseHumanoid();details=pan=Vector2.zero;zoom=1;orbit=new Vector2(180,0);
            audition=null;rest=framing=false;detailPage=0;
        }
        void Roster(bool zombie){
            var jobs=library.professions;
            using(new EditorGUILayout.HorizontalScope()){
                query=EditorGUILayout.TextField(query,EditorStyles.toolbarSearchField);
                if(!zombie){
                    int index=jobs.FindIndex(j=>j.id==jobFilter)+1;
                    index=EditorGUILayout.Popup(index,new[]{"All professions"}.Concat(jobs.Select(j=>j.name)).ToArray(),GUILayout.Width(140));
                    jobFilter=index==0?"":jobs[index-1].id;
                }
                cardSize=GUILayout.HorizontalSlider(cardSize,48,130,GUILayout.Width(90));
                if(GUILayout.Button("Missing portraits"))CaptureBatch(false);
                if(GUILayout.Button("Regenerate all")&&EditorUtility.DisplayDialog("Regenerate portraits?","Replace portrait assignments for every profile, including custom portraits. Original imported images are retained.","Generate","Cancel"))CaptureBatch(true);
            }
            if(!string.IsNullOrEmpty(captureStatus))EditorGUILayout.LabelField(captureStatus,EditorStyles.wordWrappedMiniLabel);
            var rows=library.prefabs.Where(e=>e!=null&&(e.pool==CharacterPool.Zombie)==zombie&&
                (e.Label??"").IndexOf(query,System.StringComparison.OrdinalIgnoreCase)>=0&&
                (zombie||string.IsNullOrEmpty(jobFilter)||jobFilter==e.professionId)).ToList();
            if(!rows.Contains(chosen)){
                var match=rows.FirstOrDefault(e=>e.characterId==chosen?.characterId&&e.pool==chosen?.pool);
                if(match!=null)chosen=match;else SelectProfile(rows.FirstOrDefault());
            }
            using(var area=new EditorGUILayout.ScrollViewScope(cards,GUILayout.Height(cardSize+46))){
                cards=area.scrollPosition;
                using(new EditorGUILayout.HorizontalScope()){
                    foreach(var row in rows){
                        var tint=GUI.backgroundColor;
                        if(row==chosen)GUI.backgroundColor=new Color(.48f,.87f,.6f);
                        using(new EditorGUILayout.VerticalScope(EditorStyles.helpBox,GUILayout.Width(cardSize+8))){
                            Texture image=row.portrait?row.portrait:row.model?AssetPreview.GetMiniThumbnail(row.model):null;
                            if(GUILayout.Button(new GUIContent(image,row.Label),GUILayout.Width(cardSize),GUILayout.Height(cardSize)))SelectProfile(row);
                            GUILayout.Label(row.Label,EditorStyles.centeredGreyMiniLabel,GUILayout.Width(cardSize));
                        }
                        GUI.backgroundColor=tint;
                    }
                }
            }
            using(new EditorGUILayout.HorizontalScope()){
                pendingPrefab=(GameObject)EditorGUILayout.ObjectField(pendingPrefab,typeof(GameObject),false);
                autoPortrait=GUILayout.Toggle(autoPortrait,"Auto avatar");
                if(!zombie)poolTab=1+GUILayout.Toolbar(Mathf.Clamp(poolTab-1,0,1),new[]{"Male","Female"},GUILayout.Width(120));
                using(new EditorGUI.DisabledScope(!pendingPrefab)){
                    if(GUILayout.Button("+ Add",GUILayout.Width(65))){
                        AddProfile(new CharacterPoolEntry{characterId=System.Guid.NewGuid().ToString("N"),model=pendingPrefab,
                            displayName=pendingPrefab.name,pool=zombie?CharacterPool.Zombie:(CharacterPool)poolTab});
                    }
                }
                using(new EditorGUI.DisabledScope(chosen==null)){
                    if(GUILayout.Button("Duplicate")){
                        var copy=JsonUtility.FromJson<CharacterPoolEntry>(JsonUtility.ToJson(chosen));
                        copy.characterId=System.Guid.NewGuid().ToString("N");copy.displayName=chosen.Label+" copy";copy.disabled=true;
                        AddProfile(copy);
                    }
                    if(GUILayout.Button("Remove")&&EditorUtility.DisplayDialog("Remove profile?","Existing saves will use a fallback. Disable spawning to preserve the character instead.","Remove","Cancel")){
                        Undo.RecordObject(library,"Remove profile");library.prefabs.Remove(chosen);SaveLibrary();SelectProfile(null);GUIUtility.ExitGUI();
                    }
                }
            }
            if(chosen==null){if(humanoidPreview!=null)ReleaseHumanoid();return;}
            using(new EditorGUILayout.HorizontalScope()){
                float available=Mathf.Max(480,(host?host.position.width:position.width)-170);
                float width=Mathf.Clamp(available*split,300,Mathf.Max(300,available-180));
                using(var area=new EditorGUILayout.ScrollViewScope(details,GUILayout.Width(width))){
                    details=area.scrollPosition;Properties(zombie);
                }
                var divider=GUILayoutUtility.GetRect(5,5,GUILayout.Width(5),GUILayout.ExpandHeight(true));
                EditorGUI.DrawRect(divider,new Color(.4f,.4f,.4f,.4f));
                EditorGUIUtility.AddCursorRect(divider,MouseCursor.ResizeHorizontal);
                int handle=GUIUtility.GetControlID(FocusType.Passive);
                var ev=Event.current;
                if(ev.type==EventType.MouseDown&&divider.Contains(ev.mousePosition)){GUIUtility.hotControl=handle;ev.Use();}
                if(GUIUtility.hotControl==handle){
                    if(ev.type==EventType.MouseDrag){split=Mathf.Clamp((width+ev.delta.x)/available,.25f,.8f);ev.Use();RefreshPreview();}
                    if(ev.rawType==EventType.MouseUp){GUIUtility.hotControl=0;ev.Use();}
                }
                using(new EditorGUILayout.VerticalScope()){ModelPanel();}
            }
        }
        void AddProfile(CharacterPoolEntry entry){
            Undo.RecordObject(library,"Add character");library.prefabs.Add(entry);SaveLibrary();
            pendingPrefab=null;query=jobFilter="";SelectProfile(entry);if(autoPortrait&&!entry.portrait&&entry.model)CaptureBatch(false,entry);GUIUtility.ExitGUI();
        }
        void Properties(bool zombie){
            detailPage=GUILayout.Toolbar(detailPage,zombie?new[]{"Identity","Behaviour","Spawn"}:new[]{"Identity","Movement","Stamina","Stats","Spawn"});
            using(var data=new SerializedObject(library)){
                var row=data.FindProperty("prefabs").GetArrayElementAtIndex(library.prefabs.IndexOf(chosen));
                void Fields(params string[] names){foreach(var name in names)EditorGUILayout.PropertyField(row.FindPropertyRelative(name),true);}
                if(detailPage==0){
                    Fields("displayName","model","controller","idleClip");
                    if(!zombie){
                        Fields("fixedName","age");
                        var gender=row.FindPropertyRelative("pool");
                        gender.enumValueIndex=1+EditorGUILayout.Popup("Naming pool",Mathf.Clamp(gender.enumValueIndex-1,0,1),new[]{"Male","Female"});
                        var jobs=library.professions;
                        var key=row.FindPropertyRelative("professionId");
                        int index=jobs.FindIndex(j=>j.id==key.stringValue)+1;
                        index=EditorGUILayout.Popup("Profession",index,new[]{"Unassigned"}.Concat(jobs.Select(j=>j.name)).ToArray());
                        key.stringValue=index==0?"":jobs[index-1].id;
                    }
                    Fields("scale","yaw","footOffset","nativeSpeed","portrait","portraitZoom","portraitOffset","portraitYaw","portraitBackground");
                    framing=GUILayout.Toggle(framing,"Preview portrait framing");
                    if(GUILayout.Button("Generate avatar")){data.ApplyModifiedProperties();CaptureBatch(true,chosen);}
                }else if(detailPage==(zombie?2:4))Fields("disabled","unique","spawnWeight");
                else if(zombie){
                    GUILayout.Label("Zero inherits the Sandbox setting.",EditorStyles.miniLabel);
                    Fields("zombieWalk","zombieRun","sight","damage","cooldown");
                }else if(detailPage==3){
                    Fields("modifiers");
                    var job=library.Profession(chosen.professionId);
                    var stats=library.baseStats.Values();var bonus=job?.bonuses?.Values();var extra=chosen.modifiers.Values();
                    string[] names={"Strength","Dexterity","Constitution","Intelligence","Wisdom","Charisma"};
                    for(int i=0;i<6;i++)EditorGUILayout.LabelField(names[i],$"{stats[i]} + ({bonus?[i]??0}) + ({extra[i]})");
                }else{
                    Fields("overrideMovement");
                    var motion=chosen.overrideMovement?row.FindPropertyRelative("movement"):data.FindProperty("defaults");
                    using(new EditorGUI.DisabledScope(!chosen.overrideMovement))
                        foreach(var field in detailPage==1?new[]{"walk","jog","sprint"}:new[]{"capacity","drain","recovery","resume"})
                            EditorGUILayout.PropertyField(motion.FindPropertyRelative(field));
                }
                if(data.ApplyModifiedProperties())RefreshPreview();
            }
        }
        AnimationClip Idle(CharacterPoolEntry e){
            if(e.idleClip)return e.idleClip;
            var controller=e.controller;
            if(!controller){
                var game=Object.FindFirstObjectByType<AftermathGame>(FindObjectsInactive.Include);
                if(game)controller=e.pool==CharacterPool.Zombie?game.zombieController:game.humanoidController;
            }
            return controller?controller.animationClips.FirstOrDefault(c=>c&&c.name.ToLowerInvariant().Contains("idle")):null;
        }
        bool Prepare(CharacterPoolEntry e,AnimationClip clip){
            if(e.model!=humanoidModel||clip!=humanoidClip||modelScale!=e.scale||modelYaw!=e.yaw){
                ReleaseHumanoid();humanoidModel=e.model;humanoidClip=clip;modelScale=e.scale;modelYaw=e.yaw;humanoidTime=0;
            }
            bool fresh=humanoidPreview==null;
            if(!EnsureHumanoid(true))return false;
            if(fresh){humanoidTick=EditorApplication.timeSinceStartup;humanoidPlaying=clip!=null;}
            return true;
        }
        void FrameCamera(CharacterPoolEntry e,bool portrait,float aspect){
            var cam=humanoidPreview.camera;
            float h=Mathf.Max(.1f,modelBounds.size.y);
            var target=modelBounds.center;
            var rotation=Quaternion.Euler(orbit.y,orbit.x,0);
            float radius=Mathf.Max(h,Mathf.Max(modelBounds.size.x,modelBounds.size.z)/aspect)*.57f/zoom;
            target+=rotation*new Vector3(pan.x,pan.y,0)*h;
            if(portrait){
                var head=Foot(HumanBodyBones.Head);
                var left=Foot(HumanBodyBones.LeftUpperArm);var right=Foot(HumanBodyBones.RightUpperArm);
                if(head)target=head.position;
                else target+=Vector3.up*h*.39f;
                if(left&&right)target=Vector3.Lerp(target,(left.position+right.position)*.5f,.32f);
                rotation=Quaternion.Euler(0,180+e.portraitYaw,0);
                target+=rotation*new Vector3(e.portraitOffset.x,e.portraitOffset.y,0);
                radius=Mathf.Max(h*.16f,left&&right?Vector3.Distance(left.position,right.position)*.72f:0)/Mathf.Max(.4f,e.portraitZoom);
            }
            cam.transform.SetPositionAndRotation(target-rotation*Vector3.forward*h*4,rotation);
            cam.orthographicSize=radius;cam.nearClipPlane=.001f;cam.farClipPlane=h*10+10;
            cam.backgroundColor=portrait?e.portraitBackground:new Color(.15f,.17f,.19f);
        }
        void ModelPanel(){
            if(!chosen.model){ReleaseHumanoid();EditorGUILayout.HelpBox("Assign a model in Identity.",MessageType.Info);return;}
            using(new EditorGUILayout.HorizontalScope()){
                audition=(AnimationClip)EditorGUILayout.ObjectField(audition,typeof(AnimationClip),false);
                rest=GUILayout.Toggle(rest,"Rest pose",EditorStyles.miniButton);
                if(GUILayout.Button("Reset")){pan=Vector2.zero;zoom=1;orbit=new Vector2(180,0);framing=false;audition=null;rest=false;}
            }
            if(!Prepare(chosen,rest?null:audition?audition:Idle(chosen))){EditorGUILayout.HelpBox(analysisMessage,MessageType.Warning);return;}
            var rect=GUILayoutUtility.GetRect(100,200,GUILayout.ExpandHeight(true),GUILayout.ExpandWidth(true));
            bool portrait=framing&&detailPage==0;
            if(portrait){float edge=Mathf.Min(rect.width,rect.height);rect=new Rect(rect.center-Vector2.one*edge*.5f,Vector2.one*edge);}
            var ev=Event.current;
            if(rect.Contains(ev.mousePosition)&&!portrait){
                if(ev.type==EventType.MouseDrag){
                    if(ev.button==0){orbit.x+=ev.delta.x;orbit.y=Mathf.Clamp(orbit.y-ev.delta.y,-80,80);}
                    else pan+=new Vector2(-ev.delta.x,ev.delta.y)/Mathf.Max(1,rect.height)/zoom;
                    ev.Use();RefreshPreview();
                }else if(ev.type==EventType.ScrollWheel){zoom=Mathf.Clamp(zoom*Mathf.Pow(.93f,ev.delta.y),.25f,6);ev.Use();RefreshPreview();}
            }
            if(ev.type==EventType.Repaint&&rect.width>2&&rect.height>2){
                SampleHumanoid(portrait?0:humanoidTime);FrameCamera(chosen,portrait,rect.width/rect.height);
                humanoidPreview.BeginPreview(rect,GUIStyle.none);humanoidPreview.Render(true,false);
                GUI.DrawTexture(rect,humanoidPreview.EndPreview(),ScaleMode.StretchToFill,false);
                var meshes=previewModel.GetComponentsInChildren<SkinnedMeshRenderer>().Select(r=>r.sharedMesh)
                    .Concat(previewModel.GetComponentsInChildren<MeshFilter>().Select(m=>m.sharedMesh));
                long triangles=meshes.Where(m=>m).Sum(m=>Enumerable.Range(0,m.subMeshCount).Sum(i=>(long)m.GetIndexCount(i)/3));
                int materials=previewModel.GetComponentsInChildren<Renderer>().SelectMany(r=>r.sharedMaterials).Distinct().Count();
                GUI.Label(rect,$"  {triangles:N0} triangles   ·   {materials} materials",EditorStyles.whiteMiniLabel);
            }
        }
        void CaptureBatch(bool replace,CharacterPoolEntry only=null){
            int count=0,failed=0;
            string folder=Path.GetDirectoryName(AssetDatabase.GetAssetPath(library)).Replace('\\','/');
            string target=folder+"/Portraits";
            if(!AssetDatabase.IsValidFolder(target))AssetDatabase.CreateFolder(folder,"Portraits");
            Undo.RecordObject(library,"Generate portraits");
            try{
                foreach(var e in library.prefabs){
                    if(e==null||!e.model||only!=null&&e!=only||!replace&&e.portrait)continue;
                    Texture2D texture=null;
                    try{
                        if(!Prepare(e,Idle(e))){Debug.LogWarning(e.Label+": "+analysisMessage);failed++;continue;}
                        SampleHumanoid(0);FrameCamera(e,true,1);
                        humanoidPreview.BeginStaticPreview(new Rect(0,0,256,256));
                        try{humanoidPreview.Render(true,false);}finally{texture=humanoidPreview.EndStaticPreview();}
                        string path=target+"/"+Hash128.Compute(AssetDatabase.AssetPathToGUID(AssetDatabase.GetAssetPath(library))+"_"+e.pool+"_"+e.characterId)+".png";
                        File.WriteAllBytes(path,texture.EncodeToPNG());
                        AssetDatabase.ImportAsset(path,ImportAssetOptions.ForceSynchronousImport);
                        var importer=(TextureImporter)AssetImporter.GetAtPath(path);
                        importer.textureType=TextureImporterType.Sprite;importer.spriteImportMode=SpriteImportMode.Single;
                        importer.mipmapEnabled=false;importer.maxTextureSize=256;importer.SaveAndReimport();
                        e.portrait=AssetDatabase.LoadAssetAtPath<Texture2D>(path);count++;
                    }catch(System.Exception error){Debug.LogException(error);failed++;}
                    finally{if(texture)DestroyImmediate(texture);ReleaseHumanoid();}
                }
            }finally{captureStatus=$"{count} portraits generated, {failed} failed.";SaveLibrary();RefreshPreview();}
            GUIUtility.ExitGUI();
        }
    }
}
