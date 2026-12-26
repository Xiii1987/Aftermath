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

        internal GameObject Save(GameObject root,List<MeshFilter> generated,Action<GameObject> publish){
            changed=true;
            bool containerExists=AssetDatabase.LoadMainAssetAtPath(meshPath)!=null;
            var originalSlots=generated.ToDictionary(f=>f,f=>Slot(root.transform,f.transform));
            UniqueNames(root);
            var staged=new List<(MeshFilter filter,Mesh expected,Material[] materials,Mesh old,Mesh backup)>();
            var snapshots=new List<Mesh>();
            Mesh Snapshot(Mesh mesh){
                var copy=Object.Instantiate(mesh);copy.name=mesh.name;snapshots.Add(copy);return copy;
            }
            try{
            void Persist(Mesh fresh){
                if(!containerExists){AssetDatabase.CreateAsset(fresh,meshPath);containerExists=true;}
                else AssetDatabase.AddObjectToAsset(fresh,meshPath);
            }
            foreach(var filter in generated){
                var fresh=filter.sharedMesh;
                var materials=filter.GetComponent<MeshRenderer>().sharedMaterials;
                if(materials.Length!=fresh.subMeshCount)
                    throw new InvalidOperationException("Generated material/submesh count differs: "+filter.name);
                foreach(var mat in materials)if(!mat||!EditorUtility.IsPersistent(mat))
                    throw new InvalidOperationException("Generated material is missing or unsaved: "+filter.name);
                var expectedMesh=Snapshot(fresh);
                Mesh backup=null,reused=null;
                if(!previousMeshes.TryGetValue(Slot(root.transform,filter.transform),out var old))
                    previousMeshes.TryGetValue(originalSlots[filter],out old);
                if(old&&used.Add(old)){
                    // Preserve existing mesh identity when possible, but clear its
                    // native layout first so obsolete submeshes cannot linger.
                    if(!SameMesh(fresh,old)){
                        backup=Snapshot(old);
                        old.Clear(false);
                        EditorUtility.CopySerialized(fresh,old);
                        EditorUtility.SetDirty(old);
                    }
                    if(SameMesh(fresh,old)){filter.sharedMesh=old;reused=old;}
                    else{
                        if(backup){
                            EditorUtility.CopySerialized(backup,old);EditorUtility.SetDirty(old);
                            if(!SameMesh(backup,old))throw new InvalidOperationException("Could not restore the previous mesh.");
                        }
                        Persist(fresh);
                    }
                }else Persist(fresh);
                staged.Add((filter,expectedMesh,materials,reused,backup));
            }
            AssetDatabase.SaveAssets();
            AssetDatabase.ImportAsset(meshPath,ImportAssetOptions.ForceUpdate|ImportAssetOptions.ForceSynchronousImport);
            foreach(var stage in staged){
                if(!SameMesh(stage.expected,stage.filter.sharedMesh)){
                    // Keep the old sub-asset for any external references. Publish
                    // a fresh mesh within the same container if reuse failed.
                    if(stage.old&&stage.backup){
                        EditorUtility.CopySerialized(stage.backup,stage.old);
                        EditorUtility.SetDirty(stage.old);
                        if(!SameMesh(stage.backup,stage.old))throw new InvalidOperationException("Could not restore the previous mesh.");
                    }
                    var fresh=Object.Instantiate(stage.expected);fresh.name=stage.expected.name;
                    snapshots.Add(fresh);Persist(fresh);
                    stage.filter.sharedMesh=fresh;
                }
                stage.filter.GetComponent<MeshRenderer>().sharedMaterials=stage.materials;
            }
            AssetDatabase.SaveAssets();
            var expected=Bindings(root);
            foreach(var binding in expected)if(!binding.mesh||!EditorUtility.IsPersistent(binding.mesh))
                throw new InvalidOperationException("Mesh did not persist: "+binding.slot);
            var prefab=PrefabUtility.SaveAsPrefabAsset(root,prefabPath,out bool ok);
            if(!ok||!prefab)throw new InvalidOperationException("Prefab save failed: "+prefabPath);
            prefab=ReloadPrefab();
            if(!VerifyBindings(prefab,expected,false)){
                // Fix an ambiguous overwrite in the existing asset, without
                // deleting the prefab or changing the publication's identity.
                var contents=PrefabUtility.LoadPrefabContents(prefabPath);
                try{
                    if(!VerifyBindings(contents,expected,true))
                        throw new InvalidOperationException("Published renderer hierarchy differs: "+prefabPath);
                    PrefabUtility.SaveAsPrefabAsset(contents,prefabPath,out ok);
                    if(!ok)throw new InvalidOperationException("Unable to repair published material bindings: "+prefabPath);
                }finally{PrefabUtility.UnloadPrefabContents(contents);}
                prefab=ReloadPrefab();
            }
            if(!VerifyBindings(prefab,expected,false))
                throw new InvalidOperationException("Published mesh/material bindings did not survive reimport: "+prefabPath);
            foreach(var stage in staged)if(!SameMesh(stage.expected,stage.filter.sharedMesh))
                throw new InvalidOperationException("Published mesh differs from staged mesh: "+stage.filter.name);
            publish?.Invoke(prefab);
            AssetDatabase.SaveAssets();committed=true;return prefab;
            }finally{
                foreach(var mesh in snapshots)if(mesh&&!EditorUtility.IsPersistent(mesh))Object.DestroyImmediate(mesh);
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
                "Republish "+designs.Count+" saved design(s) in place. Existing template and prefab references will be retained. Save any open Workshop edits first.",
                "Repair","Cancel"))return;
            int repaired=0;
            try{
                for(int i=0;i<designs.Count;i++){
                    var d=designs[i];
                    if(EditorUtility.DisplayCancelableProgressBar("Repair Published Buildings",d.buildingName,(float)i/designs.Count))break;
                    try{
                        if(!OwnedPrefab(d.worldTemplate.visualPrefab,d,d.worldTemplate))
                            throw new InvalidOperationException("Cannot repair a shared or external prefab in place.");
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
