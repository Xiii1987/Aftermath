using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

namespace Aftermath.Stylise
{
    public enum WorldSurfaceMode { Opaque, Cutout, Transparent }

    // Derive the mode from existing render states, so legacy materials and
    // generated previews do not need an asset migration just to open the UI.
    public sealed class WorldShaderGUI : ShaderGUI
    {
        public static readonly string[] SurfaceNames={"Opaque","Alpha Cutout (foliage)","Transparent (glass)"};
        public static WorldSurfaceMode Mode(Material m)
        {
            if(m.GetFloat("_DstBlend")!=(float)BlendMode.Zero) return WorldSurfaceMode.Transparent;
            return m.GetFloat("_AlphaClip")>.5f || m.IsKeywordEnabled("_ALPHATEST_ON") ? WorldSurfaceMode.Cutout : WorldSurfaceMode.Opaque;
        }

        public static void SetMode(Material m,WorldSurfaceMode mode)
        {
            bool transparent=mode==WorldSurfaceMode.Transparent,clip=mode==WorldSurfaceMode.Cutout;
            m.SetFloat("_AlphaClip",clip?1:0);
            if(clip)m.EnableKeyword("_ALPHATEST_ON");else m.DisableKeyword("_ALPHATEST_ON");
            m.SetFloat("_SrcBlend",(float)(transparent?BlendMode.SrcAlpha:BlendMode.One));
            m.SetFloat("_DstBlend",(float)(transparent?BlendMode.OneMinusSrcAlpha:BlendMode.Zero));
            m.SetFloat("_ZWrite",transparent?0:1);
            m.SetOverrideTag("RenderType",transparent?"Transparent":clip?"TransparentCutout":"Opaque");
            // Ground overlays and sprite cards already use queue 3000 with no depth write.
            // Draw glass after those layers so the ground cannot paint over it.
            m.renderQueue=transparent?(int)RenderQueue.Transparent+50:(int)(clip?RenderQueue.AlphaTest:RenderQueue.Geometry);
        }

        public override void AssignNewShaderToMaterial(Material material,Shader oldShader,Shader newShader)
        {
            bool transparent=(material.HasProperty("_Surface")&&material.GetFloat("_Surface")>.5f) ||
                (oldShader&&oldShader.name=="Standard"&&material.HasProperty("_Mode")&&material.GetFloat("_Mode")>=2) ||
                (material.HasProperty("_DstBlend")&&material.GetFloat("_DstBlend")!=(float)BlendMode.Zero);
            bool clip=(material.HasProperty("_AlphaClip")&&material.GetFloat("_AlphaClip")>.5f) ||
                (oldShader&&oldShader.name=="Standard"&&material.HasProperty("_Mode")&&material.GetFloat("_Mode")==1) ||
                material.IsKeywordEnabled("_ALPHATEST_ON");
            base.AssignNewShaderToMaterial(material,oldShader,newShader);
            SetMode(material,transparent?WorldSurfaceMode.Transparent:clip?WorldSurfaceMode.Cutout:WorldSurfaceMode.Opaque);
            if(transparent&&clip){material.SetFloat("_AlphaClip",1);material.EnableKeyword("_ALPHATEST_ON");}
        }

        public static bool IsWorld(Material material)=>material&&material.shader&&material.shader.name=="Aftermath/Stylise/World";
        public static void DrawAlbedo(Rect rect,Material material){
            var colour=material.GetColor("_BaseColor");
            var map=material.GetTexture("_BaseMap");
            if(!map){EditorGUI.DrawRect(rect,colour);return;}
            var old=GUI.color;
            try{GUI.color=colour;GUI.DrawTexture(rect,map,ScaleMode.ScaleToFit,false);}
            finally{GUI.color=old;}
        }
        public override void OnMaterialPreviewGUI(MaterialEditor editor,Rect rect,GUIStyle background){
            DrawAlbedo(rect,(Material)editor.target);
        }
        public override void OnMaterialInteractivePreviewGUI(MaterialEditor editor,Rect rect,GUIStyle background){
            DrawAlbedo(rect,(Material)editor.target);
        }
        [InitializeOnLoadMethod]
        static void RegisterProjectThumbnails(){
            EditorApplication.projectWindowItemOnGUI-=ProjectThumbnail;
            EditorApplication.projectWindowItemOnGUI+=ProjectThumbnail;
        }
        static void ProjectThumbnail(string guid,Rect rect){
            if(Event.current.type!=EventType.Repaint)return;
            string path=AssetDatabase.GUIDToAssetPath(guid);
            if(!path.EndsWith(".mat",System.StringComparison.OrdinalIgnoreCase))return;
            var material=AssetDatabase.LoadAssetAtPath<Material>(path);
            if(!IsWorld(material))return;
            float side=rect.height>25?Mathf.Min(rect.width,rect.height-16):16;
            if(side<=0)return;
            var icon=new Rect(rect.height>25?rect.center.x-side*.5f:rect.x,rect.y,side,side);
            DrawAlbedo(icon,material);
        }

        public override void OnGUI(MaterialEditor editor,MaterialProperty[] props)
        {
            var material=(Material)editor.target;
            var mode=Mode(material);
            bool mixed=false;
            foreach(var obj in editor.targets) if(Mode((Material)obj)!=mode) mixed=true;
            EditorGUI.showMixedValue=mixed;
            EditorGUI.BeginChangeCheck();
            var next=(WorldSurfaceMode)EditorGUILayout.Popup("Surface type",(int)mode,SurfaceNames);
            bool changed=EditorGUI.EndChangeCheck();
            EditorGUI.showMixedValue=false;
            if(changed){
                editor.RegisterPropertyChangeUndo("Surface type");
                foreach(var obj in editor.targets)SetMode((Material)obj,next);
                mode=next;mixed=false;
            }
            if(mode==WorldSurfaceMode.Cutout&&!mixed)
                EditorGUILayout.HelpBox("Uses the albedo alpha channel. Set Cull to Off for leaf cards.",MessageType.None);
            if(mode==WorldSurfaceMode.Transparent&&!mixed)
                EditorGUILayout.HelpBox("Albedo alpha, tint alpha and Opacity multiply together. Transparent surfaces do not write depth.",MessageType.None);
            bool showCutoff=mode==WorldSurfaceMode.Cutout||mixed;
            foreach(var obj in editor.targets)if(((Material)obj).GetFloat("_AlphaClip")>.5f)showCutoff=true;
            if(mode==WorldSurfaceMode.Transparent&&!mixed){
                var alpha=FindProperty("_AlphaClip",props);
                EditorGUI.showMixedValue=alpha.hasMixedValue;
                EditorGUI.BeginChangeCheck();
                bool enabled=EditorGUILayout.Toggle("Alpha clipping",alpha.floatValue>.5f);
                if(EditorGUI.EndChangeCheck()){
                    editor.RegisterPropertyChangeUndo("Alpha clipping");
                    alpha.floatValue=enabled?1:0;
                    foreach(var obj in editor.targets){
                        var m=(Material)obj;
                        if(enabled)m.EnableKeyword("_ALPHATEST_ON");else m.DisableKeyword("_ALPHATEST_ON");
                    }
                    showCutoff=enabled;
                }
                EditorGUI.showMixedValue=false;
            }
            foreach(var prop in props){
                if((prop.propertyFlags&ShaderPropertyFlags.HideInInspector)!=0)continue;
                if(prop.name=="_Cutoff"&&!showCutoff)continue;
                if(prop.name=="_Opacity"&&!mixed&&mode!=WorldSurfaceMode.Transparent)continue;
                editor.ShaderProperty(prop,prop.displayName);
            }
            editor.RenderQueueField();
            editor.EnableInstancingField();
        }
    }
}
