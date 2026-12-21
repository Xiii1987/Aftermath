using System;
using System.Collections.Generic;
using System.IO;
using Aftermath.Buildings;
using UnityEditor;
using UnityEngine;
using Object=UnityEngine.Object;

namespace Aftermath.BuildingWorkshop.Editor
{
    // One persistent prefab and mesh container per authored design. Generated meshes
    // are staged in memory first; unchanged hierarchy slots retain their local IDs.
    internal sealed class WorkshopBakeFiles : IDisposable
    {
        internal readonly string prefabPath,meshPath;
        readonly GameObject previousPrefab;
        readonly Dictionary<string,byte[]> backups=new Dictionary<string,byte[]>();
        readonly Dictionary<string,Mesh> previousMeshes=new Dictionary<string,Mesh>();
        readonly HashSet<Mesh> used=new HashSet<Mesh>();
        bool committed,changed;

        static bool OwnedPrefab(GameObject prefab,WorkshopDesign design,BuildingTemplate template){
            if(!prefab||!AssetDatabase.Contains(prefab)||PrefabUtility.GetPrefabAssetType(prefab)!=PrefabAssetType.Regular||
                !prefab.GetComponent<WorkshopBuilding>())return false;
            var path=AssetDatabase.GetAssetPath(prefab);
            if(!path.StartsWith(WorkshopAssets.Root+"/",StringComparison.Ordinal)||Path.GetExtension(path)!=".prefab")return false;
            string designPath=AssetDatabase.GetAssetPath(design);
            foreach(var guid in AssetDatabase.FindAssets("t:WorkshopDesign")){
                var other=AssetDatabase.LoadAssetAtPath<WorkshopDesign>(AssetDatabase.GUIDToAssetPath(guid));
                if(!other||other==design||AssetDatabase.GetAssetPath(other)==designPath)continue;
                if(other.lastBakedPrefab==prefab||(other.worldTemplate&&other.worldTemplate.visualPrefab==prefab))return false;
            }
            foreach(var guid in AssetDatabase.FindAssets("t:BuildingTemplate")){
                var other=AssetDatabase.LoadAssetAtPath<BuildingTemplate>(AssetDatabase.GUIDToAssetPath(guid));
                if(other&&other!=template&&other.visualPrefab==prefab)return false;
            }
            return true;
        }

        internal static void DeleteDesign(WorkshopDesign design){
            if(!design||!AssetDatabase.Contains(design))return;
            var template=WorkshopWorldLibrary.FindPublication(design);
            var targets=new HashSet<string>{AssetDatabase.GetAssetPath(design)};
            var retained=new List<string>();
            if(template){
                bool shared=false;
                foreach(var guid in AssetDatabase.FindAssets("t:WorkshopDesign")){
                    var other=AssetDatabase.LoadAssetAtPath<WorkshopDesign>(AssetDatabase.GUIDToAssetPath(guid));
                    if(other&&other!=design&&other.worldTemplate==template){shared=true;break;}
                }
                if(!shared)targets.Add(AssetDatabase.GetAssetPath(template));
                else retained.Add(template.name+" (shared template)");
            }
            foreach(var prefab in new[]{design.lastBakedPrefab,template?template.visualPrefab:null}){
                if(!prefab)continue;
                if(!OwnedPrefab(prefab,design,template)){retained.Add(prefab.name+" (shared or external prefab)");continue;}
                if(template&&!targets.Contains(AssetDatabase.GetAssetPath(template))&&template.visualPrefab==prefab)continue;
                targets.Add(AssetDatabase.GetAssetPath(prefab));
            }
            var protectedPrefabs=new HashSet<string>();
            foreach(string guid in AssetDatabase.FindAssets("t:Prefab")){
                string path=AssetDatabase.GUIDToAssetPath(guid);
                if(targets.Contains(path))continue;
                foreach(string dep in AssetDatabase.GetDependencies(path,false))
                    if(targets.Contains(dep)&&dep.EndsWith(".prefab",StringComparison.Ordinal))protectedPrefabs.Add(dep);
            }
            foreach(string path in protectedPrefabs){targets.Remove(path);retained.Add(path+" (referenced by another prefab)");}
            var meshCandidates=new HashSet<string>();
            foreach(string path in targets){
                if(!path.EndsWith(".prefab",StringComparison.Ordinal))continue;
                var prefab=AssetDatabase.LoadAssetAtPath<GameObject>(path);
                foreach(var mf in prefab.GetComponentsInChildren<MeshFilter>(true)){
                    if(!mf.sharedMesh)continue;
                    string mesh=AssetDatabase.GetAssetPath(mf.sharedMesh);
                    if(mesh.StartsWith(WorkshopAssets.Root+"/",StringComparison.Ordinal)&&
                       Path.GetDirectoryName(mesh)==Path.GetDirectoryName(path)&&AssetDatabase.LoadMainAssetAtPath(mesh) is Mesh)
                        meshCandidates.Add(mesh);
                }
            }
            foreach(var path in AssetDatabase.GetAllAssetPaths()){
                if(!path.StartsWith("Assets/",StringComparison.Ordinal)||targets.Contains(path)||AssetDatabase.IsValidFolder(path))continue;
                if(!path.EndsWith(".asset")&&!path.EndsWith(".prefab"))continue;
                foreach(string dep in AssetDatabase.GetDependencies(path,false)){
                    if(meshCandidates.Remove(dep))retained.Add(dep+" (referenced elsewhere)");
                }
            }
            targets.UnionWith(meshCandidates);
            string message="Move these assets to the trash?\n\n"+string.Join("\n",targets);
            if(retained.Count>0)message+="\n\nRetained shared assets:\n"+string.Join("\n",retained);
            if(!EditorUtility.DisplayDialog("Delete "+design.buildingName,message,"Delete building","Cancel"))return;
            string designPath=AssetDatabase.GetAssetPath(design);
            foreach(string path in targets){
                if(path==designPath)continue;
                if(!AssetDatabase.MoveAssetToTrash(path))throw new InvalidOperationException("Unable to remove "+path+". Check the design's remaining links.");
            }
            if(!AssetDatabase.MoveAssetToTrash(designPath))throw new InvalidOperationException("Unable to remove "+designPath);
            AssetDatabase.SaveAssets();AssetDatabase.Refresh();
        }

        static string Slot(Transform root,Transform child){
            if(child==root)return "";
            // Names plus same-name sibling occurrence keep unrelated insertions stable.
            int occurrence=0;
            for(int i=0;i<child.GetSiblingIndex();i++)if(child.parent.GetChild(i).name==child.name)occurrence++;
            return Slot(root,child.parent)+"/"+child.name.Length+":"+child.name+":"+occurrence;
        }

        internal WorkshopBakeFiles(WorkshopDesign d,string destination,string safeName,bool publishing){
            var template=WorkshopWorldLibrary.FindPublication(d);
            // Prefer the prefab the world already references, even if a failed/old bake
            // left lastBakedPrefab pointing at a newer numbered duplicate.
            if(AssetDatabase.Contains(d)){
                var published=template?template.visualPrefab:null;
                if(OwnedPrefab(published,d,template))previousPrefab=published;
                else if(OwnedPrefab(d.lastBakedPrefab,d,template))previousPrefab=d.lastBakedPrefab;
            }
            prefabPath=previousPrefab?AssetDatabase.GetAssetPath(previousPrefab):
                AssetDatabase.GenerateUniqueAssetPath(destination+"/"+safeName+".prefab");
            string companion=Path.ChangeExtension(prefabPath,"asset").Replace('\\','/');
            if(previousPrefab){
                var shell=previousPrefab.transform.Find("Static shell");
                var filter=shell?shell.GetComponent<MeshFilter>():null;
                var oldPath=filter&&filter.sharedMesh?AssetDatabase.GetAssetPath(filter.sharedMesh):"";
                // Never modify a model's imported mesh or an unrelated asset.
                if(oldPath.StartsWith(WorkshopAssets.Root+"/",StringComparison.Ordinal)&&
                   Path.GetExtension(oldPath)==".asset"&&AssetDatabase.LoadMainAssetAtPath(oldPath) is Mesh&&
                   Path.GetDirectoryName(oldPath)==Path.GetDirectoryName(prefabPath)){
                    bool shared=false;
                    foreach(var guid in AssetDatabase.FindAssets("t:Prefab",new[]{WorkshopAssets.Root})){
                        string p=AssetDatabase.GUIDToAssetPath(guid);
                        if(p!=prefabPath&&Array.IndexOf(AssetDatabase.GetDependencies(p,false),oldPath)>=0){shared=true;break;}
                    }
                    if(!shared){
                        meshPath=oldPath;
                        foreach(var mf in previousPrefab.GetComponentsInChildren<MeshFilter>(true))
                            if(mf.sharedMesh&&AssetDatabase.GetAssetPath(mf.sharedMesh)==meshPath)
                                previousMeshes[Slot(previousPrefab.transform,mf.transform)]=mf.sharedMesh;
                    }
                }
            }
            if(string.IsNullOrEmpty(meshPath))meshPath=AssetDatabase.GenerateUniqueAssetPath(companion);
            AssetDatabase.SaveAssets();
            Track(prefabPath);Track(meshPath);
            if(publishing){Track(AssetDatabase.GetAssetPath(d));Track(WorkshopWorldLibrary.PublicationPath(d));}
        }

        void Track(string path){
            if(string.IsNullOrEmpty(path)||backups.ContainsKey(path))return;
            backups.Add(path,File.Exists(path)?File.ReadAllBytes(path):null);
        }

        internal GameObject Save(GameObject root,List<MeshFilter> generated,Action<GameObject> publish){
            changed=true;
            bool containerExists=AssetDatabase.LoadMainAssetAtPath(meshPath)!=null;
            foreach(var filter in generated){
                var fresh=filter.sharedMesh;
                if(previousMeshes.TryGetValue(Slot(root.transform,filter.transform),out var old)&&old&&used.Add(old)){
                    EditorUtility.CopySerialized(fresh,old);EditorUtility.SetDirty(old);filter.sharedMesh=old;
                }else{
                    if(!containerExists){AssetDatabase.CreateAsset(fresh,meshPath);containerExists=true;}
                    else AssetDatabase.AddObjectToAsset(fresh,meshPath);
                }
            }
            AssetDatabase.SaveAssets();
            var prefab=PrefabUtility.SaveAsPrefabAsset(root,prefabPath,out bool ok);
            if(!ok||!prefab)throw new InvalidOperationException("Prefab save failed: "+prefabPath);
            publish?.Invoke(prefab);
            AssetDatabase.SaveAssets();committed=true;return prefab;
        }

        public void Dispose(){
            if(committed||!changed)return;
            // Restore the previous published files (including the template/design) after a
            // failed bake or publication. Never delete an existing published prefab.
            foreach(var item in backups){
                if(item.Value==null){if(File.Exists(item.Key))AssetDatabase.DeleteAsset(item.Key);}
                else File.WriteAllBytes(item.Key,item.Value);
            }
            foreach(var item in backups)if(item.Value!=null)
                AssetDatabase.ImportAsset(item.Key,ImportAssetOptions.ForceUpdate|ImportAssetOptions.ForceSynchronousImport);
        }
    }
}
