using UnityEngine;
namespace Aftermath.Stylise {
 [ExecuteAlways, DisallowMultipleComponent]
 public sealed class StyliseController : MonoBehaviour {
 public Color globalTint=Color.white;
 public Color shadowTint=new Color(.48f,.53f,.60f,1);
 public Vector3 lightDirection=new Vector3(-.5f,1,-.4f);
 [Range(0,1)] public float ambient=.35f;
 [Range(0,2)] public float saturation=.85f;
 [Range(.5f,2)] public float contrast=1.1f;
 [Range(2,12)] public int bands=4;
 void OnEnable()=>Apply();
 void Update()=>Apply();
 void OnDisable()=>Shader.SetGlobalFloat("_AM_Enabled",0);
 public void Apply(){
 Shader.SetGlobalColor("_AM_GlobalTint",globalTint); Shader.SetGlobalColor("_AM_ShadowTint",shadowTint);
 Shader.SetGlobalVector("_AM_LightDirection",new Vector4(lightDirection.x,lightDirection.y,lightDirection.z,0));
 Shader.SetGlobalFloat("_AM_Ambient",ambient); Shader.SetGlobalFloat("_AM_Saturation",saturation); Shader.SetGlobalFloat("_AM_Contrast",contrast); Shader.SetGlobalFloat("_AM_Bands",bands); Shader.SetGlobalFloat("_AM_Enabled",1);
 }
 }
}
