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
        public static void Build(UrbanChunk chunk,Transform grid){
            if(chunk.trees.Count==0)return;
            var group=new GameObject("Green Zone trees");group.transform.SetParent(grid,false);
            foreach(var tree in chunk.trees){
                if(tree==null||!tree.prefab)continue;
                var go=Object.Instantiate(tree.prefab,group.transform,false);
                go.name=tree.prefab.name;
                go.transform.localPosition=new Vector3(tree.cell.x+.5f,tree.cell.y+.5f,WorldPlane.TerrainLocalZ);
                go.transform.localRotation=Quaternion.Inverse(WorldPlane.GridRotation)*Quaternion.Euler(0,tree.yaw,0);
                go.transform.localScale=tree.prefab.transform.localScale*tree.scale;
                foreach(var collider in go.GetComponentsInChildren<Collider>(true))collider.enabled=false;
                foreach(var body in go.GetComponentsInChildren<Rigidbody>(true)){body.isKinematic=true;body.useGravity=false;}
            }
        }
    }
}
