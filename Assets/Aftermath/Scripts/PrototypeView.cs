using System.Collections.Generic;
using UnityEngine;
namespace Aftermath.Prototype
{
    // Existing actor rendering API; terrain now consists of actual Unity Tilemaps.
    public sealed class PrototypeView
    {
        readonly Transform root;readonly UrbanTilePalette palette;readonly UrbanTileView urban;
        readonly List<Object> owned=new List<Object>();
        public PrototypeView(Town town,Transform root,UrbanWorldProfile profile=null,float viewYaw=AftermathCamera.DefaultYaw,float viewPitch=AftermathCamera.DefaultPitch){this.root=root;palette=profile!=null&&profile.palette!=null&&profile.palette.Complete?profile.palette:UrbanTilePalette.Runtime(owned);urban=new UrbanTileView(town,root,palette,false,false,profile==null?null:profile.surfaceLibrary,owned,viewYaw,viewPitch);
            foreach(var b in town.buildings){if(urban.HasModel(b.id))continue;var p=Town.Center(b.Interior);MakeDecor(b.colony?"Colony store":"Furniture / loot point",p+new Vector2(.2f,.2f),b.colony?new Color(.3f,.86f,.87f):new Color(.70f,.55f,.32f),new Vector2(.60f,.60f));
                if((profile==null||profile.templates==null||profile.templates.Length==0)&&(b.kind==BuildingKind.House||b.colony)){Vector2Int bed=b.Interior;float far=-1;for(int y=b.y;y<b.y+b.h;y++)for(int x=b.x;x<b.x+b.w;x++){var q=new Vector2Int(x,y);if(town.BuildingAt(q)!=b||town.tiles[Town.Index(x,y)]!=Tile.Floor)continue;float distance=(q-b.Interior).sqrMagnitude;if(distance>far){far=distance;bed=q;}}MakeDecor("Bed (placeholder)",Town.Center(bed),new Color(.38f,.55f,.68f),new Vector2(.7f,.92f));}}}
        public PrototypeView(Transform root,UrbanTilePalette palette)
        {
            this.root=root;
            this.palette=palette && palette.Complete?palette:UrbanTilePalette.Runtime(owned);
        }
        // Bind to persisted tilemaps and models; never construct terrain in Play mode.
        public PrototypeView(Town town,Transform root,UrbanTilePalette palette,UrbanSurfaceLibrary library,Transform baked){
            this.root=root;this.palette=palette;
            if(palette==null||!palette.Complete)throw new System.InvalidOperationException("Baked palette is missing.");
            urban=new UrbanTileView(town,baked,palette,library,owned);
        }
        public GameObject Marker(string name,Vector2 position,Color color,float size){var g=new GameObject(name);g.transform.SetParent(root,false);g.transform.position=WorldPlane.ToWorld(position,WorldPlane.MarkerHeight);g.transform.rotation=WorldPlane.GridRotation;g.transform.localScale=new Vector3(size,size,1);var s=g.AddComponent<SpriteRenderer>();s.sprite=palette.marker;s.sharedMaterial=palette.material;s.color=color;s.sortingOrder=10;return g;}
        public GameObject ZombieView(Vector2 position,CharacterVisualProfile profile,Camera camera)
        {
            return CharacterView("Zombie",position,new Color(.83f,.24f,.22f),.55f,profile,camera);
        }
        public GameObject SurvivorView(SurvivorState state,CharacterVisualProfile profile,Camera camera)
        {
            return CharacterView(state.name,state.position,new Color(.24f,.79f,.97f),.64f,profile,camera);
        }
        // All runtime actors use the same 3D visual pipeline. Missing/invalid assets
        // leave a debug marker rather than silently spawning the old 2D character.
        public GameObject SurvivorHumanoidView(SurvivorState state,GameObject model,RuntimeAnimatorController controller,
            float modelScale,float yawOffset,float footOffset,float jogReferenceSpeed)
        {
            return HumanoidView(state.name,state.position,new Color(.24f,.79f,.97f),.64f,model,controller,
                modelScale,yawOffset,footOffset,jogReferenceSpeed);
        }
        public GameObject ZombieHumanoidView(Vector2 position,GameObject model,RuntimeAnimatorController controller,
            float modelScale,float yawOffset,float footOffset,float referenceSpeed)
        {
            return HumanoidView("Zombie",position,new Color(.83f,.24f,.22f),.55f,model,controller,
                modelScale,yawOffset,footOffset,referenceSpeed);
        }
        Mesh contactMesh;
        Material contactMaterial;
        void Contact(GameObject marker)
        {
            if(!contactMesh)
            {
                contactMesh=new Mesh { name="Actor contact",
                    vertices=new[]{Vector3.zero,Vector3.right,Vector3.right+Vector3.forward,Vector3.forward},
                    uv=new[]{Vector2.zero,Vector2.right,Vector2.one,Vector2.up},
                    triangles=new[]{0,1,2,0,2,3} };
                contactMesh.bounds=new Bounds(Vector3.zero,Vector3.one*3);
                contactMaterial=new Material(Resources.Load<Shader>("AftermathAtmosphere")) { enableInstancing=true };
                contactMaterial.SetFloat("_Mode",2);
                owned.Add(contactMaterial);
                owned.Add(contactMesh);
            }
            var go=new GameObject("Foot shadow");
            go.transform.SetParent(marker.transform,false);
            go.AddComponent<MeshFilter>().sharedMesh=contactMesh;
            var renderer=go.AddComponent<MeshRenderer>();
            renderer.sharedMaterial=contactMaterial;
            renderer.shadowCastingMode=UnityEngine.Rendering.ShadowCastingMode.Off;
            renderer.receiveShadows=false;
            renderer.sortingOrder=7;
        }
        GameObject HumanoidView(string name,Vector2 position,Color markerColor,float markerSize,GameObject model,
            RuntimeAnimatorController controller,float modelScale,float yawOffset,float footOffset,float jogReferenceSpeed)
        {
            var marker=Marker(name,position,markerColor,markerSize);
            Contact(marker);
            if(model==null||controller==null)return marker;
            var actor=new GameObject(name);actor.transform.SetParent(root,false);
            actor.transform.position=WorldPlane.ToWorld(position,WorldPlane.MarkerHeight);
            marker.transform.SetParent(actor.transform,true);
            var humanoid=actor.AddComponent<CharacterHumanoidAnimator>();
            humanoid.Configure(model,controller,marker.GetComponent<SpriteRenderer>(),modelScale,yawOffset,footOffset,jogReferenceSpeed);
            return actor;
        }
        GameObject CharacterView(string name,Vector2 position,Color markerColor,float markerSize,CharacterVisualProfile profile,Camera camera)
        {
            var marker=Marker(name,position,markerColor,markerSize);
            Contact(marker);
            if(profile==null||!profile.IsComplete||camera==null)return marker;
            var actor=new GameObject(name);actor.transform.SetParent(root,false);
            actor.transform.position=WorldPlane.ToWorld(position,WorldPlane.MarkerHeight);
            marker.transform.SetParent(actor.transform,true);
            var child=new GameObject("Character Visual");child.transform.SetParent(actor.transform,false);
            var renderer=child.AddComponent<SpriteRenderer>();
            // Default SpriteRenderer material (or profile override), not the flat tilemap material.
            renderer.sortingOrder=10;
            var animator=actor.AddComponent<CharacterSpriteAnimator>();
            animator.Configure(profile,camera,renderer,marker.GetComponent<SpriteRenderer>());
            return actor;
        }
        void MakeDecor(string name,Vector2 position,Color color,Vector2 size){var g=Marker(name,position,color,1);g.transform.localScale=new Vector3(size.x,size.y,1);g.GetComponent<SpriteRenderer>().sortingOrder=6;}
        public void Paint()=>urban?.Paint();public void SetRoofs(bool show)=>urban?.SetRoofs(show);public void SetPlots(bool show)=>urban?.SetPlots(show);public void SetLogical(bool show)=>urban?.SetLogical(show);
        public static Color KindColor(BuildingKind k){switch(k){case BuildingKind.House:return new Color(.64f,.57f,.46f);case BuildingKind.Shop:return new Color(.72f,.57f,.32f);case BuildingKind.Pharmacy:return new Color(.58f,.67f,.51f);case BuildingKind.Workshop:return new Color(.56f,.47f,.40f);case BuildingKind.Warehouse:return new Color(.44f,.50f,.52f);default:return new Color(.47f,.57f,.32f);}}
        public void Dispose(){for(int i=owned.Count-1;i>=0;i--)if(owned[i]!=null)Object.Destroy(owned[i]);owned.Clear();}
    }
}
