using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Aftermath.Buildings;
using UnityEditor;
using UnityEngine;
using Object=UnityEngine.Object;

namespace Aftermath.BuildingWorkshop.Editor
{
    // Publish fresh visual assets, then swap the stable world template to them.
    // Old assets are untouched until publication has succeeded.
    internal sealed class WorkshopBakeFiles : IDisposable
    {
        internal readonly string prefabPath,meshPath;
        readonly HashSet<string> retiredPrefabs=new HashSet<string>();
        readonly HashSet<string> retiredMeshes=new HashSet<string>();
        readonly Dictionary<string,byte[]> backups=new Dictionary<string,byte[]>();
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
            if(publishing && AssetDatabase.Contains(d)){
                foreach(var old in new[]{template?template.visualPrefab:null,d.lastBakedPrefab}){
                    if(!OwnedPrefab(old,d,template))continue;
                    var path=AssetDatabase.GetAssetPath(old);
                    retiredPrefabs.Add(path);
                    foreach(var filter in old.GetComponentsInChildren<MeshFilter>(true)){
                        var mesh=filter.sharedMesh?AssetDatabase.GetAssetPath(filter.sharedMesh):"";
                        if(mesh.StartsWith(WorkshopAssets.Root+"/",StringComparison.Ordinal)&&
                           Path.GetExtension(mesh)==".asset"&&Path.GetDirectoryName(mesh)==Path.GetDirectoryName(path)&&
                           AssetDatabase.LoadMainAssetAtPath(mesh) is Mesh)retiredMeshes.Add(mesh);
                    }
                }
            }
            prefabPath=AssetDatabase.GenerateUniqueAssetPath(destination+"/"+safeName+".prefab");
            meshPath=AssetDatabase.GenerateUniqueAssetPath(Path.ChangeExtension(prefabPath,"asset").Replace('\\','/'));
            AssetDatabase.SaveAssets();
            Track(prefabPath);Track(meshPath);
            if(publishing){Track(AssetDatabase.GetAssetPath(d));Track(WorkshopWorldLibrary.PublicationPath(d));}
        }

        void Track(string path){
            if(string.IsNullOrEmpty(path)||backups.ContainsKey(path))return;
            backups.Add(path,File.Exists(path)?File.ReadAllBytes(path):null);
        }

        // The preview and saved mesh must agree about which triangles belong
        // to each material. Compare the actual mesh data, not just slot counts.
        internal static bool SameMesh(Mesh a,Mesh b){
            if(!a||!b||!a.isReadable||!b.isReadable)return false;
            if(a.vertexCount!=b.vertexCount||a.subMeshCount!=b.subMeshCount||a.indexFormat!=b.indexFormat||
                !a.bounds.Equals(b.bounds)||
                !a.vertices.SequenceEqual(b.vertices)||!a.normals.SequenceEqual(b.normals)||
                !a.tangents.SequenceEqual(b.tangents)||!a.colors32.SequenceEqual(b.colors32))return false;
            var u=new List<Vector4>();var v=new List<Vector4>();
            for(int channel=0;channel<8;channel++){
                a.GetUVs(channel,u);b.GetUVs(channel,v);
                if(!u.SequenceEqual(v))return false;
            }
            for(int i=0;i<a.subMeshCount;i++)
                if(a.GetTopology(i)!=b.GetTopology(i)||!a.GetIndices(i).SequenceEqual(b.GetIndices(i)))return false;
            return true;
        }

        // Unity matches names globally during overwrite. Keep meaningful names
        // (including Static shell) and disambiguate repeated authored objects.
        // Nested model internals belong to their source prefab.
        static void UniqueNames(GameObject root){
            var names=new HashSet<string>();
            foreach(var t in root.GetComponentsInChildren<Transform>(true)){
                var nested=PrefabUtility.GetOutermostPrefabInstanceRoot(t.gameObject);
                if(nested&&nested!=t.gameObject)continue;
                if(names.Add(t.name))continue;
                string original=t.name,slot=Slot(root.transform,t);
                uint hash=2166136261;
                unchecked{foreach(char c in slot){hash^=c;hash*=16777619;}}
                string name=original+" ["+hash.ToString("x8")+"]";
                int suffix=0;
                while(!names.Add(name))name=original+" ["+hash.ToString("x8")+"-"+(++suffix)+"]";
                t.name=name;
            }
        }

        sealed class Binding {
            public string slot;
            public Mesh mesh;
            public Material[] materials;
        }

        static List<Binding> Bindings(GameObject root){
            var result=new List<Binding>();
            foreach(var renderer in root.GetComponentsInChildren<MeshRenderer>(true)){
                var filter=renderer.GetComponent<MeshFilter>();
                if(!filter||!filter.sharedMesh)continue;
                result.Add(new Binding{slot=Slot(root.transform,renderer.transform),
                    mesh=filter.sharedMesh,materials=renderer.sharedMaterials});
            }
            return result;
        }

        static bool VerifyBindings(GameObject prefab,List<Binding> expected,bool repair){
            if(!prefab)return false;
            var actual=new Dictionary<string,MeshRenderer>();
            foreach(var renderer in prefab.GetComponentsInChildren<MeshRenderer>(true)){
                var filter=renderer.GetComponent<MeshFilter>();
                if(filter)actual[Slot(prefab.transform,renderer.transform)]=renderer;
            }
            foreach(var binding in expected){
                if(!actual.TryGetValue(binding.slot,out var renderer))return false;
                var filter=renderer.GetComponent<MeshFilter>();
                if(!filter)return false;
                if(filter.sharedMesh==binding.mesh&&renderer.sharedMaterials.SequenceEqual(binding.materials))continue;
                if(!repair)return false;
                filter.sharedMesh=binding.mesh;renderer.sharedMaterials=binding.materials;
                EditorUtility.SetDirty(filter);EditorUtility.SetDirty(renderer);
                if(PrefabUtility.IsPartOfPrefabInstance(renderer)){
                    PrefabUtility.RecordPrefabInstancePropertyModifications(filter);
                    PrefabUtility.RecordPrefabInstancePropertyModifications(renderer);
                }
            }
            return true;
        }

        GameObject ReloadPrefab(){
            AssetDatabase.ImportAsset(prefabPath,ImportAssetOptions.ForceUpdate|ImportAssetOptions.ForceSynchronousImport);
            return AssetDatabase.LoadAssetAtPath<GameObject>(prefabPath);
        }

        void RetireOldAssets(){
            if(retiredPrefabs.Count==0)return;
            // Direct prefab references in older chunks, scenes or other assets
            // are not replaced by the template swap. Keep those assets intact.
            var roots=AssetDatabase.GetAllAssetPaths().Where(p=>p.StartsWith("Assets/",StringComparison.Ordinal)&&
                !AssetDatabase.IsValidFolder(p)&&!retiredPrefabs.Contains(p)&&!retiredMeshes.Contains(p)).ToArray();
            var dependencies=new HashSet<string>(AssetDatabase.GetDependencies(roots,true));
            foreach(var path in retiredPrefabs){
                if(dependencies.Contains(path))continue;
                if(!AssetDatabase.MoveAssetToTrash(path))Debug.LogWarning("Could not retire old Workshop prefab: "+path);
            }
            // Retained prefabs and any other external consumers still own their meshes.
            roots=AssetDatabase.GetAllAssetPaths().Where(p=>p.StartsWith("Assets/",StringComparison.Ordinal)&&
                !AssetDatabase.IsValidFolder(p)&&!retiredMeshes.Contains(p)).ToArray();
            dependencies=new HashSet<string>(AssetDatabase.GetDependencies(roots,true));
            foreach(var path in retiredMeshes)
                if(!dependencies.Contains(path)&&!AssetDatabase.MoveAssetToTrash(path))
                    Debug.LogWarning("Could not retire old Workshop mesh: "+path);
        }

        internal GameObject Save(GameObject root,List<MeshFilter> generated,Action<GameObject> publish){
            changed=true;
            UniqueNames(root);
            var staged=new List<(MeshFilter filter,Mesh expected,Material[] materials)>();
            bool containerExists=false;
            try{
                foreach(var filter in generated){
                    var fresh=filter.sharedMesh;
                    var materials=filter.GetComponent<MeshRenderer>().sharedMaterials;
                    if(materials.Length!=fresh.subMeshCount)
                        throw new InvalidOperationException("Generated material/submesh count differs: "+filter.name);
                    foreach(var mat in materials)if(!mat||!EditorUtility.IsPersistent(mat))
                        throw new InvalidOperationException("Generated material is missing or unsaved: "+filter.name);
                    staged.Add((filter,Object.Instantiate(fresh),materials));
                    if(!containerExists){AssetDatabase.CreateAsset(fresh,meshPath);containerExists=true;}
                    else AssetDatabase.AddObjectToAsset(fresh,meshPath);
                }
                AssetDatabase.SaveAssets();
                if(containerExists)AssetDatabase.ImportAsset(meshPath,ImportAssetOptions.ForceUpdate|ImportAssetOptions.ForceSynchronousImport);
                foreach(var stage in staged)if(!SameMesh(stage.expected,stage.filter.sharedMesh))
                    throw new InvalidOperationException("Fresh mesh differs from staged mesh: "+stage.filter.name);
                var expected=Bindings(root);
                foreach(var binding in expected)if(!binding.mesh||!EditorUtility.IsPersistent(binding.mesh))
                    throw new InvalidOperationException("Mesh did not persist: "+binding.slot);
                var prefab=PrefabUtility.SaveAsPrefabAsset(root,prefabPath,out bool ok);
                if(!ok||!prefab)throw new InvalidOperationException("Prefab save failed: "+prefabPath);
                prefab=ReloadPrefab();
                if(!VerifyBindings(prefab,expected,false))
                    throw new InvalidOperationException("Fresh prefab mesh/material bindings did not survive reimport: "+prefabPath);
                publish?.Invoke(prefab);
                AssetDatabase.SaveAssets();committed=true;
                try{RetireOldAssets();}catch(Exception ex){Debug.LogWarning("Published successfully; old assets could not be cleaned up: "+ex.Message);}
                return prefab;
            }finally{
                foreach(var stage in staged)if(stage.expected)Object.DestroyImmediate(stage.expected);
            }
        }

        [MenuItem("Window/Aftermath Utilities/Repair Published Buildings",true)]
        static bool CanRepairPublished()=>!EditorApplication.isPlayingOrWillChangePlaymode;

        [MenuItem("Window/Aftermath Utilities/Repair Published Buildings")]
        static void RepairPublished(){
            var selected=Selection.activeObject as WorkshopDesign;
            var designs=new List<WorkshopDesign>();
            foreach(var guid in AssetDatabase.FindAssets("t:WorkshopDesign")){
                var d=AssetDatabase.LoadAssetAtPath<WorkshopDesign>(AssetDatabase.GUIDToAssetPath(guid));
                if(d&&d.worldTemplate&&d.worldTemplate.visualPrefab&&(!selected||d==selected))designs.Add(d);
            }
            if(designs.Count==0){Debug.LogWarning("No linked published Workshop designs to repair.");return;}
            if(!EditorUtility.DisplayDialog("Repair Published Buildings",
                "Republish "+designs.Count+" saved design(s) using fresh prefab and mesh assets. Existing world templates will be retained. Old assets still referenced elsewhere will be kept. Save any open Workshop edits first.",
                "Repair","Cancel"))return;
            int repaired=0;
            try{
                for(int i=0;i<designs.Count;i++){
                    var d=designs[i];
                    if(EditorUtility.DisplayCancelableProgressBar("Repair Published Buildings",d.buildingName,(float)i/designs.Count))break;
                    try{
                        if(!OwnedPrefab(d.worldTemplate.visualPrefab,d,d.worldTemplate))
                            throw new InvalidOperationException("Cannot replace a shared or external prefab.");
                        WorkshopAssets.Bake(d,false,publish:p=>WorkshopWorldLibrary.Publish(d,p));
                        repaired++;
                    }catch(Exception ex){Debug.LogError("Repair failed: "+d.buildingName,d);Debug.LogException(ex,d);}
                }
            }finally{EditorUtility.ClearProgressBar();}
            Debug.Log("Repaired "+repaired+"/"+designs.Count+" published buildings. See Console for any failures.");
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
