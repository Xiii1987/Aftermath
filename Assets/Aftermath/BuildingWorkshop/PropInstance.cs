using System.Collections.Generic;
using UnityEngine;

namespace Aftermath.BuildingWorkshop
{
    // The wrapper is a normal catalogue prefab. Only the world bake resolves its sockets.
    public sealed class PropInstance : MonoBehaviour
    {
        public PropDefinition definition;
        public GameObject visual;

        public static GameObject Model(PropDefinition d,Transform parent,GameObject source=null){
            if(!source)source=d.model;
            var go=Instantiate(source,parent,false);
            go.transform.localPosition=d.offset;
            go.transform.localRotation=Quaternion.Euler(d.rotation);
            go.transform.localScale=Vector3.Scale(source.transform.localScale,d.scale);
            return go;
        }
        public static PropDefinition Pick(PropDefinition.Socket socket,System.Random random){
            if(random.NextDouble()>=Mathf.Clamp01(socket.probability))return null;
            double total=0;
            foreach(var o in socket.choices)if(o!=null&&o.prop&&o.weight>0)total+=o.weight;
            double roll=random.NextDouble()*total;
            foreach(var o in socket.choices)if(o!=null&&o.prop&&o.weight>0){
                roll-=o.weight;if(roll<0)return o.prop;
            }
            return null;
        }
        public void Populate(int seed){
            int remaining=128;
            Resolve(new System.Random(seed),new HashSet<PropDefinition>(),ref remaining);
        }
        void Resolve(System.Random random,HashSet<PropDefinition> path,ref int remaining){
            if(!definition||!visual||path.Count>6||!path.Add(definition))return;
            if(definition.familyModels.Count>0){
                int choice=random.Next(definition.familyModels.Count+1);
                var variant=choice==0?null:definition.familyModels[choice-1];
                if(variant&&!variant.GetComponentInChildren<PropInstance>(true)){
                    var previous=visual;
                    visual=Model(definition,transform,variant);
                    previous.SetActive(false);
                    if(Application.isPlaying)Destroy(previous);else DestroyImmediate(previous);
                }
            }
            foreach(var finish in definition.finishes){
                if(finish==null||!finish.original||finish.variants.Count==0)continue;
                var material=finish.variants[random.Next(finish.variants.Count)];
                if(!material)continue;
                foreach(var r in visual.GetComponentsInChildren<Renderer>(true)){
                    var slots=r.sharedMaterials;
                    for(int i=0;i<slots.Length;i++)if(slots[i]==finish.original)slots[i]=material;
                    r.sharedMaterials=slots;
                }
            }
            foreach(var socket in definition.sockets){
                if(remaining<=0||path.Count>=7)break;
                if(socket==null)continue;
                var d=Pick(socket,random);
                if(!d||!d.model||path.Contains(d)||d.model.GetComponentInChildren<PropInstance>(true))continue;
                remaining--;
                var child=new GameObject(d.name);
                child.transform.SetParent(transform,false);
                child.transform.localPosition=socket.position;
                float yaw=((float)random.NextDouble()*2-1)*socket.yawJitter;
                child.transform.localRotation=Quaternion.Euler(socket.rotation)*Quaternion.Euler(0,yaw,0);
                var item=child.AddComponent<PropInstance>();
                item.definition=d;item.visual=Model(d,child.transform);
                item.Resolve(random,path,ref remaining);
            }
            path.Remove(definition);
        }
    }
}
