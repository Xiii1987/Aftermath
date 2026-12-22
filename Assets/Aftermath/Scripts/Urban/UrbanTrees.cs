using System;
using UnityEngine;
using Object=UnityEngine.Object;

namespace Aftermath.Prototype
{
    [Serializable] public sealed class UrbanTreePlacement
    {
        public Vector2Int cell;
        public GameObject prefab;
        public float yaw,scale,height;
    }
    public static class UrbanTrees
    {
        public static void Plan(UrbanChunk chunk,UrbanSurfaceLibrary library){
            var cfg=library?library.decorations:null;
            if(!cfg||!cfg.enableDecorations||!cfg.enableTrees||cfg.trees==null||chunk.blockIds==null)return;
            double total=0;
            foreach(var v in cfg.trees)if(v!=null&&v.prefab&&v.weight>0)total+=v.weight;
            if(total<=0)return;
            var random=new System.Random(unchecked(chunk.seed*16777619^chunk.coordinate.x*73856093^chunk.coordinate.y*19349663^19319));
            int n=UrbanChunk.Size,clear=Mathf.Clamp(cfg.treeClearance,0,20);
            float spacing=Mathf.Max(1,cfg.treeSpacing);
            bool Eligible(Vector2Int cell){
                if(!UrbanChunk.In(cell)||!chunk.Free(cell))return false;
                int id=chunk.blockIds[UrbanChunk.I(cell)];
                return id>=0&&id<chunk.blocks.Count&&chunk.blocks[id].zone==UrbanZone.Green;
            }
            for(int y=0;y<n;y++)for(int x=0;x<n;x++){
                var cell=new Vector2Int(x,y);
                if(!Eligible(cell)||random.NextDouble()>=cfg.treeDensity)continue;
                bool fit=true;
                for(int dy=-clear;dy<=clear&&fit;dy++)for(int dx=-clear;dx<=clear;dx++)
                    if(!Eligible(cell+new Vector2Int(dx,dy))){fit=false;break;}
                if(!fit)continue;
                foreach(var tree in chunk.trees)if((tree.cell-cell).sqrMagnitude<spacing*spacing){fit=false;break;}
                if(!fit)continue;
                double roll=random.NextDouble()*total;
                UrbanDecorationLibrary.TreeVariant selected=null;
                foreach(var v in cfg.trees){
                    if(v==null||!v.prefab||v.weight<=0)continue;
                    selected=v;roll-=v.weight;if(roll<0)break;
                }
                if(selected==null)continue;
                float scale=Mathf.Lerp(Mathf.Max(.1f,cfg.treeMinScale),Mathf.Max(.1f,cfg.treeMaxScale),(float)random.NextDouble());
                chunk.trees.Add(new UrbanTreePlacement{cell=cell,prefab=selected.prefab,scale=scale,height=selected.height*scale,yaw=(float)random.NextDouble()*360});
                // Only the trunk tile blocks logical traversal.
                chunk.navigation[UrbanChunk.I(cell)]=Tile.Divider;
            }
        }
        // Respect imported native LODGroups. For ungrouped models recognise LOD0/1/2
        // renderer or ancestor names, keeping trunk/canopy meshes in the same level.
        public static bool ConfigureLods(GameObject tree){
            if(!tree||tree.GetComponentInChildren<LODGroup>(true))return false;
            var levels=new System.Collections.Generic.SortedDictionary<int,System.Collections.Generic.List<Renderer>>();
            var shared=new System.Collections.Generic.List<Renderer>();
            foreach(var renderer in tree.GetComponentsInChildren<Renderer>(true)){
                int level=-1;
                for(var node=renderer.transform;node!=null;node=node.parent){
                    var name=node.name.ToUpperInvariant();int index=name.LastIndexOf("LOD",StringComparison.Ordinal);
                    if(index>=0){int j=index+3;while(j<name.Length&&(name[j]=='_'||name[j]==' '||name[j]=='-'))j++;
                        if(j<name.Length&&char.IsDigit(name[j])){level=name[j]-'0';break;}}
                    if(node==tree.transform)break;
                }
                if(level<0){shared.Add(renderer);continue;}
                if(!levels.TryGetValue(level,out var group))levels.Add(level,group=new System.Collections.Generic.List<Renderer>());
                group.Add(renderer);
            }
            if(levels.Count<2)return false;
            var lods=new System.Collections.Generic.List<LOD>();int i=0;
            foreach(var kv in levels){
                kv.Value.AddRange(shared);
                // Last LOD never disappears while the camera zooms out.
                float threshold=i==levels.Count-1?0:i==0?.15f:i==1?.05f:.05f/Mathf.Pow(2,i-1);
                lods.Add(new LOD(threshold,kv.Value.ToArray()));i++;
            }
            var lodGroup=tree.AddComponent<LODGroup>();lodGroup.SetLODs(lods.ToArray());lodGroup.RecalculateBounds();
            return true;
        }
        public static void Build(UrbanChunk chunk,Transform grid){
            if(chunk.trees.Count==0)return;
            var group=new GameObject("Green Zone trees");group.transform.SetParent(grid,false);
            foreach(var tree in chunk.trees){
                if(tree==null||!tree.prefab)continue;
                var go=Object.Instantiate(tree.prefab,group.transform,false);
                go.name=tree.prefab.name;ConfigureLods(go);
                go.transform.localPosition=new Vector3(tree.cell.x+.5f,tree.cell.y+.5f,WorldPlane.TerrainLocalZ);
                go.transform.localRotation=Quaternion.Inverse(WorldPlane.GridRotation)*Quaternion.Euler(0,tree.yaw,0);
                go.transform.localScale=tree.prefab.transform.localScale*tree.scale;
                foreach(var collider in go.GetComponentsInChildren<Collider>(true))collider.enabled=false;
                foreach(var body in go.GetComponentsInChildren<Rigidbody>(true)){body.isKinematic=true;body.useGravity=false;}
            }
        }
    }
}
