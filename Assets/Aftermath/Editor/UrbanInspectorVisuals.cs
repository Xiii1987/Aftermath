using System;
using UnityEditor;
using UnityEngine;
namespace Aftermath.Prototype.Editor
{
    internal static class UrbanInspectorVisuals
    {
        static readonly Color Background=new Color(.17f,.19f,.20f),Grass=new Color(.32f,.43f,.28f),Road=new Color(.34f,.36f,.38f),Paving=new Color(.65f,.64f,.58f);
        static readonly Color[] Zones={new Color(.38f,.65f,.43f),new Color(.36f,.58f,.83f),new Color(.78f,.57f,.32f),new Color(.23f,.43f,.29f)};
        const float PreviewSize=250;
        static Rect Canvas(string caption,float height=PreviewSize){
            // Map diagrams use the same aspect ratio as the square chunk.
            // Weight distributions remain horizontal bars.
            var r=GUILayoutUtility.GetRect(PreviewSize,height,GUILayout.Width(PreviewSize),GUILayout.Height(height));if(Event.current.type==EventType.Repaint)EditorGUI.DrawRect(r,Background);EditorGUILayout.LabelField(caption,EditorStyles.wordWrappedMiniLabel);return r;}
        static void Box(Rect r,float x,float y,float w,float h,Color c){if(Event.current.type==EventType.Repaint&&w>0&&h>0)EditorGUI.DrawRect(new Rect(r.x+x*r.width,r.y+y*r.height,w*r.width,h*r.height),c);}
        static Vector3 P(Rect r,float x,float y)=>new Vector3(r.x+x*r.width,r.y+y*r.height,0);
        static void Line(Rect r,Color c,float width,params Vector2[] points){
            if(Event.current.type!=EventType.Repaint)return;var old=Handles.color;Handles.color=c;var p=new Vector3[points.Length];for(int i=0;i<p.Length;i++)p[i]=P(r,points[i].x,points[i].y);Handles.BeginGUI();Handles.DrawAAPolyLine(width,p);Handles.EndGUI();Handles.color=old;
        }
        static float R(int i,int salt){unchecked{uint h=(uint)(i*73856093+salt*19349663);h^=h>>16;h*=0x7feb352du;h^=h>>15;return (h&0xffffff)/16777216f;}}
        internal static void RoadNetwork(UrbanWorldProfile p){
            int h=UrbanChunkGenerator.RoadCount(p,true),v=UrbanChunkGenerator.RoadCount(p,false);
            var r=Canvas($"Schematic: {h} horizontal / {v} vertical routes. Spacing variation and edge jitter shift the lanes.");
            Box(r,0,0,1,1,Grass);
            for(int i=0;i<h;i++){float y=(i+.5f)/h+(R(i,1)-.5f)*p.roadSpacingVariation/100f/h;float j=p.edgeJitter/250f;Line(r,Road,5,new Vector2(0,y+j*(R(i,2)-.5f)),new Vector2(1,y+j*(R(i,3)-.5f)));}
            for(int i=0;i<v;i++){float x=(i+.5f)/v+(R(i,4)-.5f)*p.roadSpacingVariation/100f/v;float j=p.edgeJitter/250f;Line(r,Road,5,new Vector2(x+j*(R(i,5)-.5f),0),new Vector2(x+j*(R(i,6)-.5f),1));}
        }
        internal static void RoadConnections(UrbanWorldProfile p){
            var r=Canvas("Access streets connect through roads; cul-de-sacs end inside blocks. Alley width controls rear access.");
            Box(r,0,0,1,1,Grass);Box(r,0,.04f,1,.10f,Road);Box(r,0,.86f,1,.10f,Road);
            for(int i=0;i<8;i++){float x=(i+.5f)/8;if(R(i,8)<p.accessStreetChance/100f){Box(r,x-.012f,.14f,.024f,.72f,Road);}else if(R(i,9)<p.culDeSacChance/100f){Box(r,x-.012f,.14f,.024f,.36f,Road);Box(r,x-.025f,.48f,.05f,.06f,Road);}}
            Box(r,0,.68f,1,p.rearAlleyWidth*.025f,Paving);
        }
        internal static void RoadShape(UrbanWorldProfile p){
            var r=Canvas("Road bend shifts the centreline. Smoothing rounds bends; junction rounding softens the intersection. Illustrative, not exact mesh geometry.");
            Box(r,0,0,1,1,Grass);float bend=p.roadBend/12f*.22f;float smooth=p.curveSmoothing/15f;var pts=new Vector2[31];
            for(int i=0;i<pts.Length;i++){float x=i/30f;float y=.5f+bend*Mathf.Lerp(1-4*Mathf.Abs(x-.5f),Mathf.Sin(x*Mathf.PI*2),smooth);pts[i]=new Vector2(x,y);}
            Line(r,Road,14,pts);float j=p.junctionRounding/4f*.05f;Box(r,.72f-j,0,.07f+2*j,.52f+j,Road);Box(r,.72f,0,.07f,.58f,Road);
        }
        internal static void RoadWidths(UrbanWorldProfile p){
            var r=Canvas($"Cross-section comparison (metres): main {p.mainRoadWidth:0.0}, minor {p.minorRoadWidth:0.0}, pavement {p.roadPavementWidth:0.0} on each side.");
            void Section(float y,float width){float w=width/14f,pav=p.roadPavementWidth/14f;Box(r,.5f-w/2-pav,y,pav,.27f,Paving);Box(r,.5f-w/2,y,w,.27f,Road);Box(r,.5f+w/2,y,pav,.27f,Paving);Box(r,.498f,y,.004f,.27f,new Color(.9f,.88f,.78f));}
            Section(.12f,p.mainRoadWidth);Section(.60f,p.minorRoadWidth);
        }
        static int Zone(UrbanWorldProfile p,float v){float[] weights={p.residentialZoneWeight,p.commercialZoneWeight,p.industrialZoneWeight,p.greenZoneWeight};float total=0;foreach(var w in weights)total+=w;if(total<=0)return 0;float t=v*total;for(int i=0;i<weights.Length;i++){t-=weights[i];if(t<0)return i;}return 3;}
        internal static void ZoneWeights(UrbanWorldProfile p){
            var r=Canvas(p.enableZoning?"Relative weights, not guaranteed land percentages: green residential, blue commercial, ochre industrial, dark green open space.":"Zoning disabled; blocks are not assigned these categories.",52);
            float[] w={p.residentialZoneWeight,p.commercialZoneWeight,p.industrialZoneWeight,p.greenZoneWeight};float total=0;foreach(var x in w)total+=x;float at=0;if(!p.enableZoning||total<=0)return;for(int i=0;i<4;i++){float f=w[i]/total;Box(r,at,.16f,f,.68f,Zones[i]);at+=f;}
        }
        internal static void ZoneLayout(UrbanWorldProfile p){
            var r=Canvas("Example blocks: industrial clustering groups industrial areas; blue corner squares represent shops; small separated houses represent low-density residential.");
            if(!p.enableZoning)return;
            for(int y=0;y<8;y++)for(int x=0;x<8;x++){int i=y*8+x;float sample=Mathf.Lerp(R(i,14),R((x/2)+(y/2)*4,14),p.industrialClustering/100f);int z=Zone(p,sample);float a=x*.125f+.006f,b=y*.125f+.006f;Box(r,a,b,.113f,.113f,Zones[z]);if(z==0){if(R(i,15)<p.lowDensityResidentialChance/100f){Box(r,a+.015f,b+.032f,.018f,.048f,Paving);Box(r,a+.052f,b+.032f,.018f,.048f,Paving);}else Box(r,a+.012f,b+.035f,.078f,.048f,Paving);if(R(i,16)<p.residentialCornerShopChance/100f)Box(r,a,b,.025f,.035f,Zones[1]);}}
        }
        internal static void Plots(UrbanWorldProfile p){
            var r=Canvas("Road frontage examples: depth controls how far plots extend; fill controls occupied frontage; terrace chance groups neighbouring houses.");
            Box(r,0,0,1,1,Grass);Box(r,0,.05f,1,.15f,Road);float depth=p.maximumPlotDepth/40f*.74f;
            for(int i=0;i<12;i++){if(R(i,21)>=p.plotFillPercent/100f)continue;float x=i/12f;Box(r,x+.004f,.21f,.075f,depth,new Color(.43f,.51f,.34f));float gap=R(i/3,22)<p.terraceRowChance/100f?.004f:.018f;Box(r,x+gap,.23f,.0833f-2*gap,Mathf.Min(depth*.65f,.27f),Paving);}
        }
        internal static void Vegetation(UrbanDecorationLibrary cfg){
            var r=Canvas("Illustrative scatter: attempts and coverage increase density; clustering groups plants; clearance and overlap control spacing.");
            Box(r,0,0,1,1,Grass);if(!cfg.enableDecorations)return;
            int n=cfg.denseGrass?Mathf.Clamp(cfg.grassAttempts*18,12,216):45;
            float cluster=cfg.denseGrass?cfg.grassClusterStrength:cfg.clustering;
            float scale=Mathf.Max(.5f,cfg.clusterSize);
            for(int i=0;i<n;i++){float x=R(i,30),y=R(i,31);float spread=cfg.denseGrass?cfg.grassScatterSpread:1;float noise=Mathf.PerlinNoise(x*30/scale,y*30/scale);if(R(i,32)>Mathf.Clamp01(Mathf.Lerp(.65f,noise,cluster)+(cfg.denseGrass?cfg.grassCoverageFloor*.4f:0)))continue;float size=.008f+cfg.plantClearance*.015f;if(cfg.denseGrass){x=Mathf.Clamp01(x+(R(i,34)-.5f)*spread*.08f);if(R(i,35)>Mathf.Lerp(.65f,1,cfg.grassOverlap))continue;}Box(r,x*.96f,y*.94f,size,size*3,new Color(.61f,.72f,.39f));}
        }
        internal static void TextureGrid(Texture2D[] textures,ref int selected){
            if(textures==null||textures.Length==0){selected=0;EditorGUILayout.HelpBox("No textures assigned.",MessageType.Info);return;}
            selected=Mathf.Clamp(selected,0,textures.Length-1);int columns=Mathf.Max(1,Mathf.FloorToInt((EditorGUIUtility.currentViewWidth-145)/82));
            for(int i=0;i<textures.Length;){EditorGUILayout.BeginHorizontal();for(int j=0;j<columns&&i<textures.Length;j++,i++){
                var t=textures[i];var old=GUI.backgroundColor;if(i==selected)GUI.backgroundColor=new Color(.45f,.8f,.65f);
                EditorGUILayout.BeginVertical(GUILayout.Width(76));if(GUILayout.Button(t==null?new GUIContent("Empty"):new GUIContent(t,t.name),GUILayout.Width(72),GUILayout.Height(62)))selected=i;
                GUILayout.Label(t==null?"Empty":t.name,EditorStyles.wordWrappedMiniLabel,GUILayout.Width(72));EditorGUILayout.EndVertical();GUI.backgroundColor=old;
            }GUILayout.FlexibleSpace();EditorGUILayout.EndHorizontal();}
        }
        internal static void TexturePreview(Texture2D tex){if(tex==null)return;var rect=GUILayoutUtility.GetRect(PreviewSize,PreviewSize,GUILayout.Width(PreviewSize),GUILayout.Height(PreviewSize));if(Event.current.type==EventType.Repaint){EditorGUI.DrawRect(rect,Background);GUI.DrawTexture(rect,tex,ScaleMode.ScaleToFit,true);}}
        internal static string[] Tabs(string[] labels,int columns,ref int selected){
            selected=Mathf.Clamp(selected,0,labels.Length-1);
            for(int i=0;i<labels.Length;){EditorGUILayout.BeginHorizontal();for(int j=0;j<columns&&i<labels.Length;j++,i++){var color=GUI.backgroundColor;if(selected==i)GUI.backgroundColor=new Color(.48f,.72f,.52f);if(GUILayout.Button(labels[i],EditorStyles.miniButton,GUILayout.Height(24)))selected=i;GUI.backgroundColor=color;}EditorGUILayout.EndHorizontal();}return labels;
        }
        internal static void TextureList(SerializedProperty list,ref int selected,ref Texture2D pending){
            var textures=new Texture2D[list.arraySize];for(int i=0;i<textures.Length;i++)textures[i]=list.GetArrayElementAtIndex(i).objectReferenceValue as Texture2D;
            TextureGrid(textures,ref selected);
            EditorGUILayout.BeginHorizontal();pending=(Texture2D)EditorGUILayout.ObjectField(pending,typeof(Texture2D),false);
            using(new EditorGUI.DisabledScope(pending==null||Array.IndexOf(textures,pending)>=0)){if(GUILayout.Button("Add New",GUILayout.Width(85))){int i=list.arraySize;list.InsertArrayElementAtIndex(i);list.GetArrayElementAtIndex(i).objectReferenceValue=pending;selected=i;pending=null;}}
            EditorGUILayout.EndHorizontal();
            if(selected<list.arraySize){var p=list.GetArrayElementAtIndex(selected);EditorGUILayout.PropertyField(p,new GUIContent("Selected texture"));TexturePreview(p.objectReferenceValue as Texture2D);if(GUILayout.Button("Remove selected from list")){int before=list.arraySize;list.DeleteArrayElementAtIndex(selected);if(list.arraySize==before)list.DeleteArrayElementAtIndex(selected);selected=Mathf.Max(0,selected-1);}}
        }
    }
}
