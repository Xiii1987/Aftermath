using System;
using UnityEditor;
using UnityEngine;
using Object=UnityEngine.Object;
namespace Aftermath.BuildingWorkshop.Editor
{
    internal static class WorkshopTests
    {
        static void Check(bool ok,string name){if(!ok)throw new InvalidOperationException("Workshop: "+name);}
        static void Near(float a,float b,string name)=>Check(Mathf.Abs(a-b)<.002f,name);
        static void MeshCheck(Mesh mesh){var v=mesh.vertices;var n=mesh.normals;var uv=mesh.uv;Check(v.Length>0&&n.Length==v.Length&&uv.Length==v.Length,"Missing vertex data");for(int sub=0;sub<mesh.subMeshCount;sub++){var t=mesh.GetTriangles(sub);for(int i=0;i<t.Length;i+=3){var cross=Vector3.Cross(v[t[i+1]]-v[t[i]],v[t[i+2]]-v[t[i]]);Check(cross.sqrMagnitude>1e-12f,"Degenerate triangle");Check(Vector3.Dot(cross,n[t[i]])>0,"Incorrect triangle normal");}}}
        static void OpenStoreyRegression(Material material){
            var d=ScriptableObject.CreateInstance<WorkshopDesign>();
            try{
                d.width=d.depth=6;
                for(int x=1;x<5;x++)for(int y=1;y<5;y++)d.floors.Add(new WorkshopFloor{x=x,y=y});
                var upper=d.AddStorey();d.activeStorey=1;
                upper.walls.Add(new WorkshopWall{x=1,y=1});
                var tile=d.FindFloor(2,2);tile.material=material;
                d.SetUpperPanel(tile,true);
                Check(!d.HasFloorPanel(d.FindFloor(3,3)),"Legacy hidden floor restored extra panels");
                d.SetUpperPanels(false);
                Check(WorkshopRoof.ValidSection(d,1,new RectInt(1,1,4,4),null,out _),"Void blocked upper roof");
                using(var g=WorkshopGeometry.Build(d,material))
                    Check(!g.picks.Exists(t=>t.pick.floor!=null)&&g.picks.Exists(t=>t.pick.wall!=null),"Open storey lost wall or retained floor");
                d.SetUpperPanel(tile,true);
                using(var g=WorkshopGeometry.Build(d,material))
                    Check(g.picks.FindAll(t=>t.pick.floor!=null).Count==2&&tile.material==material,"Partial floor restoration failed");
                Check(d.FloorsAt(0).Count==16&&upper.floors.Count==16,"Floor edits changed footprint");
            }finally{Object.DestroyImmediate(d);}
        }
        static void IndustrialRegression(Material brick,Material trim){
            var d=ScriptableObject.CreateInstance<WorkshopDesign>();
            try{
                d.width=10;d.depth=6;d.wallHeight=2.5f;d.exteriorThickness=.2f;
                d.brick=d.plaster=d.cap=d.floor=d.frame=d.door=brick;
                for(int x=1;x<=7;x++){
                    d.walls.Add(new WorkshopWall{x=x,y=1});
                    d.floors.Add(new WorkshopFloor{x=x,y=1});
                }
                var upper=d.AddStorey();upper.renderFloor=true;
                foreach(var w in d.walls)upper.walls.Add(new WorkshopWall{x=w.x,y=w.y});
                var detail=upper.wallDetail;
                detail.overrideThickness=true;detail.exteriorThickness=.3f;detail.outwardProjection=.12f;
                detail.topBand.enabled=true;detail.topBand.material=trim;detail.topBand.height=.2f;
                detail.bottomBand.enabled=true;detail.bottomBand.material=trim;
                var preset=WorkshopOpenings.Doors[WorkshopOpenings.Doors.Length-1];
                var lead=d.FindWall(2,1,false);
                upper.walls[3].partyWall=true;
                Check(WorkshopOpenings.CanPlace(d,lead,5,preset.width,0,preset.height)!=null,"Tall shutter crossed party wall");
                Check(d.activeStorey==0,"Validation changed storey");
                upper.walls[3].partyWall=false;
                WorkshopOpenings.Apply(d,lead,WallKind.Door,preset);
                Near(d.Thickness(lead),.2f,"Ground wall thickness changed");
                using(var g=WorkshopGeometry.Build(d,brick)){
                    Check(g.inserts.Count==1,"Expected one shutter");
                    Check(g.inserts[0].mesh.bounds.size.y>4,"Shutter clamped to ground floor");
                }
                d.activeStorey=1;
                Check(WorkshopOpenings.CanPlace(d,upper.walls[3],1,.8f)!=null,"Upper opening overlapped shutter");
                using(var g=WorkshopGeometry.Build(d,brick)){
                    MeshCheck(g.shell.mesh);
                    Check(g.inserts.Count==0,"Duplicate upper shutter");
                    Check(!g.Raycast(new Ray(new Vector3(4.3f,0,-1),Vector3.up),out _),"Upper wall blocks shutter");
                    Check(g.Raycast(new Ray(new Vector3(4.3f,0,-2.1f),Vector3.up),out _,out float hit),"Missing shutter header");
                    Near(hit,.73f,"Upper projection incorrect");
                    Check(!g.Raycast(new Ray(new Vector3(4.3f,1.03f,-1),Vector3.forward),out _),"Floor crosses opening");
                    Check(g.Raycast(new Ray(new Vector3(4.3f,1.5f,-1),Vector3.forward),out var p)&&p.floor!=null,"Floor beyond opening removed");
                    Check(Array.IndexOf(g.shell.materials,trim)>=0,"Wall trim missing");
                }
                d.activeStorey=0;WorkshopOpenings.Clear(d,lead);d.activeStorey=1;
                using(var g=WorkshopGeometry.Build(d,brick))
                    Check(g.Raycast(new Ray(new Vector3(4.3f,0,-1),Vector3.up),out _),"Wall failed to restore");
            }finally{Object.DestroyImmediate(d);}
        }
        static void FacadeRegression(Material brick,Material cladding){
            var d=ScriptableObject.CreateInstance<WorkshopDesign>();
            try{
                d.width=8;d.depth=6;d.exteriorThickness=.2f;
                d.brick=d.plaster=d.cap=d.floor=d.frame=d.glass=brick;
                for(int x=1;x<=3;x++){
                    d.walls.Add(new WorkshopWall{x=x,y=1,faceA=brick,faceB=brick});
                    d.floors.Add(new WorkshopFloor{x=x,y=1,material=brick});
                }
                var first=d.walls[0];var window=d.walls[1];window.kind=WallKind.Window;
                var settings=new WorkshopFacade{enabled=true,recess=.05f,material=cladding,leftBorder=.15f,rightBorder=.15f};
                var topology=new WorkshopGeometry.ExteriorTopology(d,0);
                var run=WorkshopGeometry.FacadeRun(d,first,topology);
                Check(run.Count==3,"Facade straight run not found");
                foreach(var wall in run)WorkshopGeometry.AssignFacade(d,wall,settings);
                using(var geo=WorkshopGeometry.Build(d,brick)){
                    MeshCheck(geo.shell.mesh);
                    Check(geo.Raycast(new Ray(new Vector3(1.5f,0,-.5f),Vector3.up),out var panel,out float depth)&&panel.surface==WorkshopGeometry.Surface.Facade,"Facade panel not pickable");
                    Near(depth,.95f,"Facade did not physically recess");
                    Check(geo.Raycast(new Ray(new Vector3(1.05f,0,-.5f),Vector3.up),out var border,out depth)&&border.surface==WorkshopGeometry.Surface.Shell,"Facade border not preserved");
                    Near(depth,.9f,"Facade border moved");
                    Check(geo.Raycast(new Ray(new Vector3(1.5f,2,-.5f),Vector3.down),out _,out depth),"Interior wall missing");
                    Near(depth,.9f,"Interior wall moved");
                    Check(geo.Raycast(new Ray(new Vector3(2.5f,0,-1.4f),Vector3.up),out var hit)&&hit.surface==WorkshopGeometry.Surface.Insert,"Facade obscured window opening");
                    Check(geo.shell.materials.Length==2,"Facade material not baked separately");
                }
                var before=WorkshopGeometry.FacadeFor(d,first,topology);
                var after=WorkshopGeometry.FacadeFor(d,window,topology);
                Near(before.right,after.right,"Continuous facade seam");
                foreach(var wall in run){wall.facade.courses=true;wall.facade.courseLip=.012f;}
                using(var geo=WorkshopGeometry.Build(d,brick)){
                    MeshCheck(geo.shell.mesh);
                    Check(geo.Raycast(new Ray(new Vector3(1.5f,0,-.31f),Vector3.up),out _,out float lip)&&lip<.95f,"Tile lip missing");
                    Check(geo.Raycast(new Ray(new Vector3(2.5f,0,-1.4f),Vector3.up),out var hit)&&hit.surface==WorkshopGeometry.Surface.Insert,"Tile courses blocked glazing");
                }
                foreach(var wall in run){
                    wall.facade.leftBorder=wall.facade.rightBorder=0;
                    wall.facade.style=WorkshopFacadeStyle.TileHanging;
                }
                var flush=WorkshopGeometry.FacadeFor(d,first,topology);
                Check(flush.left==1&&flush.right==4,"Unexpected inset on zero border");
                d.walls.Add(new WorkshopWall{x=2,y=1,vertical=true,exterior=false});
                using(var geo=WorkshopGeometry.Build(d,brick)){
                    MeshCheck(geo.shell.mesh);
                    Check(Array.Exists(geo.shell.mesh.colors32,c=>c.a==57&&c.r<128),"Missing facade contact shading");
                    foreach(float x in new[]{1.001f,1.96f,2.04f,3.999f})
                        Check(geo.Raycast(new Ray(new Vector3(x,0,-.53f),Vector3.up),out var p)&&
                            p.surface==WorkshopGeometry.Surface.Facade,"Exposed masonry at flush panel or divider");
                }
                first.partyWall=true;
                Check(WorkshopGeometry.FacadeFor(d,first,topology)==null,"Party wall received facade");
            }finally{Object.DestroyImmediate(d);}
        }
        static void HighStreetRegression(Material material){
            var d=ScriptableObject.CreateInstance<WorkshopDesign>();
            try{
                d.width=8;d.depth=5;
                d.brick=d.plaster=d.cap=d.floor=d.frame=d.glass=d.door=material;
                for(int i=1;i<=5;i++){
                    d.walls.Add(new WorkshopWall{x=i,y=1});
                    d.floors.Add(new WorkshopFloor{x=i,y=1,material=material});
                }
                var first=d.walls[0];
                var settings=new ShopFront{recess=.03f,shutters=true,closed=true};
                WorkshopShopfront.Apply(d,first,settings);
                Check(WorkshopShopfront.Intact(d,first,settings)&&d.walls[2].kind==WallKind.Door,"Frontage lost logical door");
                Check(WorkshopShopfront.Validate(d,first,settings)!=null,"Frontage overlap permitted");
                using(var result=WorkshopGeometry.Build(d,material))MeshCheck(result.shell.mesh);
                first.shop.sharedFrontUV=true;
                var template=WorkshopGeometry.ShopFrontUVs(d,first);
                Check(template.Count>=8&&template.Count%4==0,"No shopfront UV panels");
                Check(template.TrueForAll(p=>p.x>=-.0001f&&p.x<=1.0001f&&p.y>=-.0001f&&p.y<=1.0001f),
                    "Shopfront UV outside image");
                Check(template.Exists(p=>p.x>.05f&&p.x<.95f),"Shopfront panels still repeat");
                var covered=WorkshopShopfront.CoveredWalls(d);
                Check(covered.Count==settings.span&&covered.Contains(first),"Shop plinth suppression must cover the complete frontage");
                int before;
                using(var result=WorkshopGeometry.Build(d,material))before=result.shell.mesh.vertexCount;
                d.WallDetail=new WorkshopWallDetail{plinth=true};
                using(var result=WorkshopGeometry.Build(d,material)){
                    MeshCheck(result.shell.mesh);
                    Check(result.shell.mesh.vertexCount==before,"Masonry plinth overlaps shop base panels");
                }
                d.walls.Add(new WorkshopWall{x=0,y=2,vertical=true,partyWall=true});
                Check(WorkshopWorldLibrary.PartyEdge(d,-1,2)&&!WorkshopWorldLibrary.PartyEdge(d,-1,1),"Party edge masking");
            }finally{Object.DestroyImmediate(d);}
        }
        static void ShopfrontUpdateRegression(Material frame,Material fascia){
            var rng=new System.Random(37);
            var used=new System.Collections.Generic.HashSet<string>(StringComparer.OrdinalIgnoreCase);
            const string rich="<size=35%>EST. 1978</size>\n<size=100%>{BusinessName}</size>\n<size=50%>FOOD</size>";
            Check(ShopSign.FormatName(rich,"Big T's")==rich.Replace("{BusinessName}","Big T's"),"Name substitution lost rich text");
            Check(ShopSign.FormatName(rich,null)==""&&ShopSign.FormatName("OPEN",null)=="OPEN","Static or exhausted sign incorrect");
            var names=new ShopFront{fixedName="Pillar Box News"};
            names.fixedNames.Add("The Corner Paper & Post");
            names.fixedNames.Add(" pillar box news ");
            var copy=names.Copy();
            Check(copy.fixedNames.Count==2&&string.IsNullOrEmpty(copy.fixedName),"Legacy full name migration failed");
            Check(ShopSign.Choose(copy,rng,used)!=null&&ShopSign.Choose(copy,rng,used)!=null,"Complete names missing");
            Check(ShopSign.Choose(copy,rng,used)==null&&used.Count==2,"Duplicate complete name returned");
            copy.endings.Add("Newsagents");
            for(int i=0;i<32;i++)Check(ShopSign.Choose(copy,rng,used).EndsWith("Newsagents"),"Procedural fallback missing");
            Check(ShopSign.Choose(copy,rng,used)==null,"Exhausted name pool repeated a name");
            bool complete=false,generated=false;
            for(int seed=0;seed<30;seed++){
                var name=ShopSign.Choose(copy,new System.Random(seed),new System.Collections.Generic.HashSet<string>(StringComparer.OrdinalIgnoreCase));
                if(name.EndsWith("Newsagents"))generated=true;else complete=true;
            }
            Check(complete&&generated,"Mixed name pools not both eligible");
            foreach(bool vertical in new[]{false,true})foreach(bool highSide in new[]{false,true})foreach(bool perimeter in new[]{false,true}){
                var d=ScriptableObject.CreateInstance<WorkshopDesign>();
                var root=new GameObject("Shopfront regression");
                try{
                    d.width=d.depth=8;
                    d.brick=d.plaster=d.cap=d.floor=d.frame=d.glass=d.door=frame;
                    int line=highSide?(perimeter?8:7):(perimeter?0:1);
                    for(int i=1;i<=5;i++){
                        int x=vertical?line:i,y=vertical?i:line;
                        d.walls.Add(new WorkshopWall{x=x,y=y,vertical=vertical});
                        d.floors.Add(new WorkshopFloor{x=x-(vertical&&highSide?1:0),y=y-(!vertical&&highSide?1:0)});
                    }
                    var proposal=new ShopFront{lettering=true,projection=.18f};
                    var lead=WorkshopShopfront.FindRun(d,d.walls[4],proposal,out var fitted);
                    Check(lead==d.walls[0]&&fitted.span==5,"Create shopfront from last wall did not find the run");
                    WorkshopShopfront.Apply(d,lead,fitted);
                    Check(WorkshopShopfront.Leader(d,d.walls[2])==lead,"Selecting a shop bay did not find its lead");
                    WorkshopShopfront.PaintSection(d,lead,WorkshopGeometry.Surface.ShopFascia,fascia);
                    Check(lead.shop.sign==fascia&&lead.shop.trim==proposal.trim,"Fascia paint changed trim");
                    foreach(float projection in new[]{.03f,.09f,.18f}){
                        lead.shop.projection=projection;
                        WorkshopGeometry.BakeSigns(d,root.transform);
                        var sign=root.GetComponentInChildren<ShopSign>();
                        using(var geo=WorkshopGeometry.Build(d,frame)){
                            var normal=-sign.transform.forward;
                            var ray=new Ray(sign.transform.position+normal*.5f,-normal);
                            Check(geo.Raycast(ray,out var hit,out float distance)&&hit.surface==WorkshopGeometry.Surface.ShopFascia,"Sign does not face the fascia");
                            Near(distance,.5015f,"Sign anchor not outside fitted fascia");
                            Check(Array.IndexOf(geo.shell.materials,fascia)>=0,"Fascia paint missing from baked material buckets");
                        }
                        Object.DestroyImmediate(sign.gameObject);
                    }
                }finally{Object.DestroyImmediate(root);Object.DestroyImmediate(d);}
            }
        }
        static void BoundaryRegression(Material material){
            var d=ScriptableObject.CreateInstance<WorkshopDesign>();
            try{
                d.width=4;d.depth=6;d.brick=d.plaster=d.cap=d.floor=d.frame=d.door=d.glass=material;
                for(int x=0;x<d.width;x++){
                    d.walls.Add(new WorkshopWall{x=x,y=0,kind=x==1?WallKind.Door:x==2?WallKind.Window:WallKind.Solid});
                    d.walls.Add(new WorkshopWall{x=x,y=d.depth});
                }
                for(int y=0;y<d.depth;y++){
                    d.walls.Add(new WorkshopWall{x=0,y=y,vertical=true,partyWall=true});
                    d.walls.Add(new WorkshopWall{x=d.width,y=y,vertical=true,partyWall=true});
                }
                for(int y=0;y<d.depth;y++)for(int x=0;x<d.width;x++)d.floors.Add(new WorkshopFloor{x=x,y=y});
                Check(WorkshopAssets.Validate(d)==null,"Party wall design rejected");
                using(var geo=WorkshopGeometry.Build(d,material)){
                    MeshCheck(geo.shell.mesh);
                    var bounds=geo.shell.mesh.bounds;float gap=WorkshopGeometry.BoundaryClearance;
                    Check(bounds.min.x>=gap-.0001f&&bounds.min.y>=gap-.0001f&&bounds.max.x<=d.width-gap+.0001f&&bounds.max.y<=d.depth-gap+.0001f,"Boundary shell protrudes from plot");
                    Check(d.width+bounds.min.x-bounds.max.x>=2*gap-.0002f,"Adjacent shells overlap");
                    Check(geo.inserts.Count==2,"Door/window lost after boundary fit");
                    foreach(var insert in geo.inserts){
                        MeshCheck(insert.mesh);
                        foreach(var v in insert.mesh.vertices){
                            var p=insert.matrix.MultiplyPoint3x4(v);
                            Check(p.x>=gap-.0001f&&p.y>=gap-.0001f&&p.x<=d.width-gap+.0001f&&p.y<=d.depth-gap+.0001f,"Default insert protrudes from plot");
                        }
                    }
                    Check(!geo.Raycast(new Ray(new Vector3(1.5f,-1,-1),Vector3.up),out var hit)||hit.surface==WorkshopGeometry.Surface.Insert||hit.wall!=null&&hit.wall.y>0,"Front door opening blocked after fitting");
                }
                d.walls[d.walls.Count-1].kind=WallKind.Window;
                Check(WorkshopAssets.Validate(d)!=null,"Window accepted on a party wall");
            }finally{Object.DestroyImmediate(d);}
        }
        static void OpeningRegression(Material material){
            var d=ScriptableObject.CreateInstance<WorkshopDesign>();var piece=ScriptableObject.CreateInstance<Aftermath.Buildings.BuildingPiece>();
            try{
                d.width=8;d.depth=6;d.brick=d.plaster=d.cap=d.floor=d.frame=d.door=d.glass=material;
                for(int i=1;i<7;i++)d.walls.Add(new WorkshopWall{x=i,y=2});
                var w=d.FindWall(2,2,false);var preset=WorkshopOpenings.Windows[3];
                Check(WorkshopOpenings.CanPlace(d,w,preset.span)==null,"Wide shopfront rejected");
                WorkshopOpenings.Apply(d,w,WallKind.Window,preset);
                Check(WorkshopAssets.Validate(d)==null,"Wide shopfront invalid");
                Check(WorkshopOpenings.CanPlace(d,w,1)!=null,"Door accepted on existing window leader");
                Check(WorkshopOpenings.CanPlace(d,d.FindWall(3,2,false),1)!=null,"Door accepted on existing window continuation");
                Check(WorkshopOpenings.CanPlace(d,d.FindWall(1,2,false),2)!=null,"Overlapping opening accepted");
                bool rejected=false;try{WorkshopOpenings.Apply(d,w,WallKind.Door,WorkshopOpenings.Doors[0]);}catch(InvalidOperationException){rejected=true;}
                Check(rejected&&w.kind==WallKind.Window&&d.FindWall(4,2,false).kind==WallKind.Window,"Rejected placement mutated shopfront");
                piece.layer=Aftermath.Buildings.BuildingLayer.Ground;
                var ground=new WorkshopPlotItem{x=1,y=0,piece=piece,material=material};d.plotItems.Add(ground);
                using(var geo=WorkshopGeometry.Build(d,material)){
                    MeshCheck(geo.shell.mesh);MeshCheck(geo.ground.mesh);
                    Check(geo.inserts.Count==1,"Shopfront should have one continuous panel");
                    Check(geo.Raycast(new Ray(new Vector3(3.5f,0,-1),Vector3.up),out var hit)&&hit.surface==WorkshopGeometry.Surface.Insert,"Internal junction obstructs shopfront");
                    Check(geo.Raycast(new Ray(new Vector3(1.5f,.5f,-4),Vector3.forward),out var land)&&land.ground==ground,"Ground material not independently pickable");
                }
                WorkshopOpenings.Clear(d,w);Check(d.FindWall(4,2,false).kind==WallKind.Solid,"Clearing group left an orphan");
                WorkshopOpenings.Apply(d,w,WallKind.Door,WorkshopOpenings.Doors[1]);
                using(var geo=WorkshopGeometry.Build(d,material)){Check(geo.inserts.Count==2,"Double door should have two leaves");foreach(var part in geo.inserts)MeshCheck(part.mesh);}
                d.walls.Add(new WorkshopWall{x=3,y=2,vertical=true,exterior=false});
                Check(WorkshopAssets.Validate(d)!=null,"Opening across junction accepted");
            }finally{Object.DestroyImmediate(piece);Object.DestroyImmediate(d);}
        }
        static void CustomOpeningRegression(Material material){
            var d=ScriptableObject.CreateInstance<WorkshopDesign>();
            try{
                d.width=8;d.depth=6;d.brick=d.plaster=d.cap=d.floor=d.frame=d.door=d.glass=material;
                for(int i=1;i<7;i++)d.walls.Add(new WorkshopWall{x=i,y=2});
                var preset=new WorkshopOpenings.Preset("Full width",2,2.2f,0,2){rotation=new Vector3(90,0,0)};
                var a=WorkshopOpenings.Apply(d,d.FindWall(2,2,false),WallKind.Window,preset);
                var b=WorkshopOpenings.Apply(d,d.FindWall(4,2,false),WallKind.Window,preset);
                WorkshopGeometry.Opening(d,a,0,2,out float l,out float r,out float low,out float high);
                Check(Mathf.Abs(l)<.0001f&&Mathf.Abs(r-2)<.0001f&&Mathf.Abs(low)<.0001f&&Mathf.Abs(high-2.2f)<.0001f,"Full-width zero sill opening changed");
                Check(a.openingRotation==preset.rotation&&b.openingRotation==preset.rotation,"Rotation correction lost");
                using(var geo=WorkshopGeometry.Build(d,material)){
                    MeshCheck(geo.shell.mesh);
                    Check(!geo.Raycast(new Ray(new Vector3(3.99f,0,-1),Vector3.up),out var hit)||hit.surface==WorkshopGeometry.Surface.Frame||hit.surface==WorkshopGeometry.Surface.Insert,"Brick pillar remained at adjoining shopfront");
                }
                WorkshopOpenings.Clear(d,a);WorkshopOpenings.Clear(d,b);
                d.walls.Add(new WorkshopWall{x=2,y=2,vertical=true});
                Check(WorkshopOpenings.CanPlace(d,d.FindWall(2,2,false),2,2)!=null,"Full-width opening accepted at perpendicular junction");
                Check(WorkshopOpenings.CanPlace(d,d.FindWall(2,2,false),2,1.4f)==null,"Partial-width opening rejected at endpoint junction");
            }finally{Object.DestroyImmediate(d);}
        }
        static void AlignmentRegression(Material material){
            var d=ScriptableObject.CreateInstance<WorkshopDesign>();
            try{
                d.width=10;d.depth=6;d.brick=d.plaster=d.cap=d.floor=d.frame=d.door=d.glass=material;
                for(int i=0;i<9;i++)d.walls.Add(new WorkshopWall{x=i,y=2});
                d.walls.Add(new WorkshopWall{x=0,y=2,vertical=true});
                d.walls.Add(new WorkshopWall{x=9,y=2,vertical=true});
                var p=new WorkshopOpenings.Preset("Aligned shopfront",2,2.2f,0,2){alignment=-.5f};
                for(int i=1;i<9;i+=2)WorkshopOpenings.Apply(d,d.FindWall(i,2,false),WallKind.Window,p);
                var first=d.FindWall(1,2,false);var last=d.FindWall(7,2,false);
                WorkshopGeometry.Opening(d,first,0,2,out float l,out float r,out _,out _);
                Check(Mathf.Abs(l+.5f)<.0001f&&Mathf.Abs(r-1.5f)<.0001f,"Alignment changed width rather than translating the opening");
                Check(WorkshopOpenings.CanPosition(d,last,2,2,0)!=null,"Alignment allowed a corner overlap");
                Check(WorkshopOpenings.CanPosition(d,first,2,2,0)!=null,"Alignment allowed neighbouring overlap");
                Check(WorkshopAssets.Validate(d)==null,"Aligned openings invalid");
                using(var geo=WorkshopGeometry.Build(d,material)){
                    MeshCheck(geo.shell.mesh);
                    foreach(float x in new[]{.75f,2.75f,4.75f,6.75f,8.25f})
                        Check(geo.Raycast(new Ray(new Vector3(x,0,-1),Vector3.up),out var hit)&&hit.surface==WorkshopGeometry.Surface.Insert,"Shifted opening has brick obstruction at "+x);
                }
            }finally{Object.DestroyImmediate(d);}
        }
        static void StoreyRegression(Material material){
            var d=ScriptableObject.CreateInstance<WorkshopDesign>();
            try{
                d.width=5;d.depth=6;d.brick=d.plaster=d.cap=d.floor=material;
                for(int x=0;x<4;x++)for(int y=0;y<5;y++)d.floors.Add(new WorkshopFloor{x=x,y=y});
                var upper=d.AddStorey();upper.floors.RemoveAll(f=>f.x>=2);upper.roofType=WorkshopRoofType.Hipped;
                d.activeStorey=1;d.walls.Add(new WorkshopWall{x=0,y=0,vertical=true});
                Check(WorkshopAssets.Validate(d)==null,"Supported upper storey rejected");
                using(var geo=WorkshopGeometry.Build(d,material)){Check(geo.shell.mesh.vertexCount>0,"Upper wall missing");Check(!geo.picks.Exists(t=>t.pick.floor!=null),"Invisible upper floor emitted geometry");}
                upper.renderFloor=true;
                using(var geo=WorkshopGeometry.Build(d,material)){Check(geo.picks.Exists(t=>t.pick.floor!=null),"Enabled upper floor not rendered or pickable");}
                upper.renderFloor=false;

                using(var roof=WorkshopRoof.Build(d,1)){MeshCheck(roof.mesh);Check(roof.mesh.bounds.min.z<-d.wallHeight,"Hipped roof has no rise");}
                foreach(var type in new[]{WorkshopRoofType.Flat,WorkshopRoofType.GabledTerrace,WorkshopRoofType.MonoPitch}){upper.roofType=type;using(var roof=WorkshopRoof.Build(d,1)){MeshCheck(roof.mesh);Check(roof.mesh.bounds.min.z<-d.wallHeight,"Roof is below wall top");}}
                upper.roofType=WorkshopRoofType.None;Check(WorkshopRoof.Build(d,1)==null,"None roof generated geometry");upper.roofType=WorkshopRoofType.Hipped;
                using(var roof=WorkshopRoof.Build(d,0)){MeshCheck(roof.mesh);Check(roof.mesh.bounds.min.x>=2-.001f,"Roof covers area occupied by storey above");}
                d.floors.Add(new WorkshopFloor{x=4,y=5});Check(WorkshopAssets.Validate(d)!=null,"Unsupported upper footprint accepted");d.floors.RemoveAt(d.floors.Count-1);
                d.activeStorey=0;Check(d.walls.Count==0,"Upper walls leaked into ground layout");
            }finally{Object.DestroyImmediate(d);}
        }
        static void WorkshopV31Regression(Material material){
            var d=ScriptableObject.CreateInstance<WorkshopDesign>();
            var piece=ScriptableObject.CreateInstance<Aftermath.Buildings.BuildingPiece>();
            try{
                d.brick=d.plaster=d.cap=d.floor=material;
                var wall=new WorkshopWall{x=1,y=1};d.walls.Add(wall);
                d.floors.Add(new WorkshopFloor{x=2,y=2});
                Check(d.ExteriorFace(0,2,2,false,WallFace.A)==WallFace.B,"South wall faces inward");
                Check(d.ExteriorFace(0,2,3,false,WallFace.B)==WallFace.A,"North wall faces inward");
                Check(d.ExteriorFace(0,2,2,true,WallFace.B)==WallFace.A,"West wall faces inward");
                Check(d.ExteriorFace(0,3,2,true,WallFace.A)==WallFace.B,"East wall faces inward");
                piece.layer=Aftermath.Buildings.BuildingLayer.Props;
                var prop=new WorkshopPlotItem{x=2,y=2,piece=piece};d.plotItems.Add(prop);
                using(var geo=WorkshopGeometry.Build(d,material)){
                    var mesh=geo.shell.mesh;var v=mesh.vertices;var uv=mesh.uv;
                    bool bottom=false,top=false;
                    for(int i=0;i<v.Length;i++){
                        if(Mathf.Abs(mesh.normals[i].y)<.9f||v[i].x<.9f||v[i].x>2.1f)continue;
                        if(Mathf.Abs(v[i].z)<.001f&&Mathf.Abs(uv[i].y)<.001f)bottom=true;
                        if(Mathf.Abs(v[i].z+2.5f)<.001f&&Mathf.Abs(uv[i].y-1)<.001f)top=true;
                    }
                    Check(bottom&&top,"Wall UV is not normalized to storey height");
                    Check(geo.Raycast(new Ray(new Vector3(2.5f,2.5f,-4),Vector3.forward),out var picked)&&picked.prop==prop,"Furniture cannot be picked above floor");
                }
                var upper=d.AddStorey();upper.walls.Add(new WorkshopWall{x=2,y=2});
                upper.anchors.Add(new WorkshopAnchor{x=2,y=2,height=WorkshopDesign.StandardStoreyHeight/3});
                Check(WorkshopAssets.Validate(d)==null,"Upper wall attachment invalid");
            }finally{Object.DestroyImmediate(piece);Object.DestroyImmediate(d);}
        }
        static void RoofFitRegression(Material material){
            var d=ScriptableObject.CreateInstance<WorkshopDesign>();
            try{
                d.width=6;d.depth=6;d.brick=d.plaster=d.cap=d.floor=material;
                for(int x=0;x<4;x++)for(int y=1;y<5;y++)d.floors.Add(new WorkshopFloor{x=x,y=y});
                for(int i=0;i<4;i++){d.walls.Add(new WorkshopWall{x=i,y=1});d.walls.Add(new WorkshopWall{x=i,y=5});d.walls.Add(new WorkshopWall{x=0,y=i+1,vertical=true});d.walls.Add(new WorkshopWall{x=4,y=i+1,vertical=true});}
                foreach(var type in new[]{WorkshopRoofType.Flat,WorkshopRoofType.Hipped,WorkshopRoofType.GabledTerrace,WorkshopRoofType.MonoPitch}){
                    d.RoofType=type;using(var roof=WorkshopRoof.Build(d,0)){
                        MeshCheck(roof.mesh);var bounds=roof.mesh.bounds;
                        var v=roof.mesh.vertices;var uv=roof.mesh.uv;var tris=roof.mesh.GetTriangles(0);
                        for(int k=0;k<tris.Length;k+=3)for(int e=0;e<3;e++){
                            int a=tris[k+e],b=tris[k+(e+1)%3];
                            Near(Vector3.Distance(v[a],v[b]),Vector2.Distance(uv[a],uv[b]),"Roof UV surface distance");
                        }
                        d.RoofUVScale=new Vector2(2,3);d.RoofUVOffset=new Vector2(.25f,.5f);
                        using(var adjusted=WorkshopRoof.Build(d,0)){
                            var changed=adjusted.mesh.uv;
                            foreach(int a in tris){Near(changed[a].x,uv[a].x*2+.25f,"Roof UV scale X");Near(changed[a].y,uv[a].y*3+.5f,"Roof UV scale Y");}
                            foreach(int a in roof.mesh.GetTriangles(1))Near(Vector2.Distance(changed[a],uv[a]),0,"Gable UV changed");
                        }
                        d.RoofUVScale=Vector2.one;d.RoofUVOffset=Vector2.zero;
                        Near(bounds.min.x,WorkshopGeometry.BoundaryClearance,"Roof exceeds plot boundary");Near(bounds.max.x,4+d.exteriorThickness*.5f,"Roof east fascia inset");Near(bounds.min.y,1-d.exteriorThickness*.5f,"Roof south fascia inset");Near(bounds.max.y,5+d.exteriorThickness*.5f,"Roof north fascia inset");
                    }
                }
            }finally{Object.DestroyImmediate(d);}
        }
        static void ExternalPlotRoofRegression(Material tiles,Material fascia){
            var d=ScriptableObject.CreateInstance<WorkshopDesign>();
            try{
                d.width=6;d.depth=6;d.brick=d.plaster=d.cap=d.floor=tiles;
                for(int x=0;x<6;x++)for(int y=1;y<5;y++)d.floors.Add(new WorkshopFloor{x=x,y=y});
                for(int x=0;x<6;x++){d.walls.Add(new WorkshopWall{x=x,y=1});d.walls.Add(new WorkshopWall{x=x,y=5});}
                for(int y=1;y<5;y++){
                    d.walls.Add(new WorkshopWall{x=0,y=y,vertical=true});
                    d.walls.Add(new WorkshopWall{x=6,y=y,vertical=true,partyWall=true});
                }
                d.RoofType=WorkshopRoofType.GabledTerrace;d.RoofDirection=WorkshopRoofDirection.North;
                d.RoofDetail=new WorkshopRoofDetail{edgeStyle=WorkshopRoofEdgeStyle.Fascia,edgeMaterial=fascia,
                    overhang=.12f,fasciaProjection=.05f};
                using(var result=WorkshopRoof.Build(d,0)){
                    MeshCheck(result.mesh);
                    Near(result.mesh.bounds.min.x,WorkshopGeometry.BoundaryClearance-.17f,"Exterior plot edge clamped roof trim");
                    Check(result.mesh.bounds.max.x<=6.001f,"Party wall roof crossed plot");
                }
            }finally{Object.DestroyImmediate(d);}
        }
        static void RoofDetailRegression(Material material,Material trim){
            var d=ScriptableObject.CreateInstance<WorkshopDesign>();
            try{
                d.width=6;d.depth=6;d.brick=d.plaster=d.cap=d.floor=material;
                for(int x=0;x<4;x++)for(int y=1;y<5;y++)d.floors.Add(new WorkshopFloor{x=x,y=y});
                for(int i=0;i<4;i++){
                    d.walls.Add(new WorkshopWall{x=i,y=1});d.walls.Add(new WorkshopWall{x=i,y=5});
                    d.walls.Add(new WorkshopWall{x=0,y=i+1,vertical=true,partyWall=true});d.walls.Add(new WorkshopWall{x=4,y=i+1,vertical=true,partyWall=true});
                }
                d.roadFrontage=Aftermath.Buildings.Frontage.South;
                d.RoofType=WorkshopRoofType.GabledTerrace;
                int original;using(var bare=WorkshopRoof.Build(d,0))original=bare.mesh.vertexCount;
                d.RoofDetail=new WorkshopRoofDetail{edgeStyle=WorkshopRoofEdgeStyle.Flashing,ridge=true,gutter=true,overhang=.15f,edgeMaterial=trim,ridgeMaterial=trim,gutterMaterial=trim};
                using(var roof=WorkshopRoof.Build(d,0)){
                    MeshCheck(roof.mesh);Check(roof.mesh.vertexCount>original,"Roof details missing");
                    Check(roof.mesh.subMeshCount==3&&roof.materials[2]==trim,"Shared trim material not grouped");
                    Near(roof.mesh.bounds.max.x,4+d.exteriorThickness*.5f,"Party wall overhang");
                    Near(roof.mesh.bounds.min.x,WorkshopGeometry.BoundaryClearance,"Plot clearance");
                    Check(roof.mesh.bounds.min.y<.9f,"Eave overhang missing");
                    Check(roof.mesh.GetTriangles(2).Length>0,"Detail material empty");
                }
                d.RoofDetail.tileCourses=true;
                using(var tiled=WorkshopRoof.Build(d,0)){
                    MeshCheck(tiled.mesh);Check(tiled.mesh.vertexCount>original,"Roof courses missing");
                    Check(Array.Exists(tiled.mesh.colors32,c=>c.a==57&&c.r<128),"Missing roof contact shading");
                }
                foreach(var type in new[]{WorkshopRoofType.Hipped,WorkshopRoofType.MonoPitch,WorkshopRoofType.Flat}){
                    d.RoofType=type;using(var roof=WorkshopRoof.Build(d,0))MeshCheck(roof.mesh);
                }
                var upper=d.AddStorey();d.activeStorey=1;Check(!d.RoofDetail.ridge,"Roof detail leaked into another storey");
                d.RoofDetail=new WorkshopRoofDetail{edgeStyle=WorkshopRoofEdgeStyle.Parapet,edgeMaterial=trim};Check(upper.roofDetail.edgeStyle==WorkshopRoofEdgeStyle.Parapet,"Upper detail not saved");
                d.activeStorey=0;Check(d.RoofDetail.ridge,"Ground detail lost");
            }finally{Object.DestroyImmediate(d);}
        }
        static void WallDetailRegression(Material material,Material trim){
            var d=ScriptableObject.CreateInstance<WorkshopDesign>();
            try{
                d.width=6;d.depth=6;d.brick=d.plaster=d.cap=d.floor=d.frame=d.door=d.glass=material;
                for(int x=1;x<5;x++)for(int y=1;y<5;y++)d.floors.Add(new WorkshopFloor{x=x,y=y});
                for(int i=1;i<5;i++){
                    d.walls.Add(new WorkshopWall{x=i,y=1,kind=i==2?WallKind.Door:WallKind.Solid});
                    d.walls.Add(new WorkshopWall{x=i,y=5});
                    d.walls.Add(new WorkshopWall{x=1,y=i,vertical=true,partyWall=true});
                    d.walls.Add(new WorkshopWall{x=5,y=i,vertical=true});
                }
                int original,picks;using(var g=WorkshopGeometry.Build(d,material)){original=g.shell.mesh.vertexCount;picks=g.picks.Count;}
                d.WallDetail=new WorkshopWallDetail{corners=true,plinth=true,cornerMaterial=trim,plinthMaterial=trim};
                using(var g=WorkshopGeometry.Build(d,material)){
                    MeshCheck(g.shell.mesh);Check(g.shell.mesh.vertexCount>original,"Wall detail absent");Check(g.picks.Count==picks,"Wall details changed logical picks");
                    int sub=Array.IndexOf(g.shell.materials,trim);Check(sub>=0,"Trim material absent");
                    foreach(int i in g.shell.mesh.GetTriangles(sub)){
                        var p=g.shell.mesh.vertices[i];Check(p.x>0&&p.x<d.width&&p.y>0&&p.y<d.depth,"Trim exceeds plot");
                        Check(p.x>1.09f||p.y<1.11f||p.y>4.89f,"Party wall trim emitted");
                    }
                    Check(!g.Raycast(new Ray(new Vector3(2.5f,0,-.08f),Vector3.up),out var hit)||hit.wall==null||hit.surface!=WorkshopGeometry.Surface.Shell||hit.wall.y>1,"Plinth blocks doorway");
                }
                var detail=d.WallDetail;
                detail.projection=.046f;
                Near(detail.PlinthFor(null).projection,.046f,"Legacy projection lost");
                detail.plinthProjection=.08f;
                detail.plinthOffset=.04f;
                detail.plinthHeight=.42f;
                var wall=d.walls[d.walls.Count-1];
                wall.localPlinth=detail.PlinthFor(wall).Copy();
                wall.overridePlinth=true;
                wall.localPlinth.enabled=false;
                Check(!detail.PlinthFor(wall).enabled&&detail.plinth,"Local plinth override leaked");
                foreach(PlinthProfile profile in Enum.GetValues(typeof(PlinthProfile))){
                    detail.plinthProfile=profile;
                    using(var result=WorkshopGeometry.Build(d,material)){
                        MeshCheck(result.shell.mesh);
                        Check(result.picks.Count==picks,"Plinth changed logical picks");
                    }
                }
                Near(detail.projection,.046f,"Corner projection changed");
                d.AddStorey();d.activeStorey=1;Check(!d.WallDetail.corners,"Wall detail leaked between storeys");
                d.activeStorey=0;Check(d.WallDetail.corners,"Ground wall detail lost");
            }finally{Object.DestroyImmediate(d);}
        }
        static void MonoPitchCornerRegression(Material material,Material trim){
            var d=ScriptableObject.CreateInstance<WorkshopDesign>();
            try{
                d.width=8;d.depth=8;d.brick=d.plaster=d.cap=d.floor=material;
                for(int x=1;x<5;x++)for(int y=1;y<5;y++)d.floors.Add(new WorkshopFloor{x=x,y=y});
                for(int i=1;i<5;i++){
                    d.walls.Add(new WorkshopWall{x=i,y=1});
                    d.walls.Add(new WorkshopWall{x=i,y=5});
                    d.walls.Add(new WorkshopWall{x=1,y=i,vertical=true,partyWall=true});
                    d.walls.Add(new WorkshopWall{x=5,y=i,vertical=true});
                }
                d.RoofType=WorkshopRoofType.MonoPitch;d.roadFrontage=Aftermath.Buildings.Frontage.South;
                d.WallDetail=new WorkshopWallDetail{corners=true,cornerWidth=.15f,cornerMaterial=trim};
                using(var roof=WorkshopRoof.Build(d,0)){
                    MeshCheck(roof.mesh);
                    int sub=Array.IndexOf(roof.materials,trim);Check(sub>=0,"Mono pitch corner extension missing");
                    var vertices=roof.mesh.vertices;float highest=d.wallHeight;
                    foreach(int index in roof.mesh.GetTriangles(sub)){
                        var p=vertices[index];Check(p.x>4.7f&&p.x<d.width&&p.y>0&&p.y<d.depth,"Party wall or out-of-bounds corner extension");
                        highest=Mathf.Max(highest,-p.z);
                    }
                    Check(highest>d.wallHeight+.5f,"Corner extension did not reach high roof edge");
                }
                d.RoofType=WorkshopRoofType.Flat;
                using(var roof=WorkshopRoof.Build(d,0))Check(Array.IndexOf(roof.materials,trim)<0,"Flat roof has mono pitch extension");
            }finally{Object.DestroyImmediate(d);}
        }
        static void FasciaProfileRegression(Material material,Material trim){
            var d=ScriptableObject.CreateInstance<WorkshopDesign>();var soffit=new Material(material);
            try{
                d.width=8;d.depth=8;d.brick=d.plaster=d.cap=d.floor=material;
                for(int x=1;x<5;x++)for(int y=1;y<5;y++)d.floors.Add(new WorkshopFloor{x=x,y=y});
                for(int i=1;i<5;i++){
                    d.walls.Add(new WorkshopWall{x=i,y=1});d.walls.Add(new WorkshopWall{x=i,y=5});
                    d.walls.Add(new WorkshopWall{x=1,y=i,vertical=true});d.walls.Add(new WorkshopWall{x=5,y=i,vertical=true});
                }
                d.roadFrontage=Aftermath.Buildings.Frontage.South;
                var originalDirection=d.RoofDirection;
                d.RoofType=WorkshopRoofType.MonoPitch;d.RoofPitch=7;
                d.RoofDetail=new WorkshopRoofDetail{edgeStyle=WorkshopRoofEdgeStyle.Parapet,edgeMaterial=trim,overhang=0};
                foreach(var direction in new[]{WorkshopRoofDirection.North,WorkshopRoofDirection.East,WorkshopRoofDirection.South,WorkshopRoofDirection.West}){
                    d.RoofDirection=direction;
                    using(var rim=WorkshopRoof.Build(d,0)){
                        var vertices=rim.mesh.vertices;
                        var indices=rim.mesh.GetTriangles(Array.IndexOf(rim.materials,trim));
                        int sides=0;
                        for(int k=0;k<indices.Length;k+=3){
                            var centre=(vertices[indices[k]]+vertices[indices[k+1]]+vertices[indices[k+2]])/3f;
                            if(centre.y<1.5f)sides|=1;
                            if(centre.x>4.5f)sides|=2;
                            if(centre.y>4.5f)sides|=4;
                            if(centre.x<1.5f)sides|=8;
                        }
                        Check(sides==15,"Incomplete mono parapet "+direction);
                    }
                }
                d.RoofDirection=originalDirection;
                var styles=new[]{WorkshopRoofEdgeStyle.Fascia,WorkshopRoofEdgeStyle.SteppedFascia,WorkshopRoofEdgeStyle.BevelledFascia,WorkshopRoofEdgeStyle.MouldedFascia,WorkshopRoofEdgeStyle.FasciaAndSoffit,WorkshopRoofEdgeStyle.Flashing,WorkshopRoofEdgeStyle.Parapet};
                float l=1-d.exteriorThickness*.5f,r=5+d.exteriorThickness*.5f;
                foreach(var type in new[]{WorkshopRoofType.Flat,WorkshopRoofType.MonoPitch,WorkshopRoofType.GabledTerrace,WorkshopRoofType.Hipped}){
                    d.RoofType=type;
                    foreach(float pitch in new[]{5f,35f,60f}){
                        d.RoofPitch=pitch;
                        float Surface(Vector3 p){
                            float z=0;
                            if(type==WorkshopRoofType.MonoPitch)z=p.y-l;
                            if(type==WorkshopRoofType.GabledTerrace)z=Mathf.Min(p.y-l,r-p.y);
                            if(type==WorkshopRoofType.Hipped)z=Mathf.Min(Mathf.Min(p.x-l,r-p.x),Mathf.Min(p.y-l,r-p.y));
                            return d.wallHeight+.025f+z*Mathf.Tan(pitch*Mathf.Deg2Rad);
                        }
                        foreach(var style in styles){
                            d.RoofDetail=new WorkshopRoofDetail{edgeStyle=style,edgeWidth=.05f,edgeHeight=.15f,overhang=.24f,edgeMaterial=trim,soffitMaterial=soffit};
                            using(var roof=WorkshopRoof.Build(d,0)){
                                MeshCheck(roof.mesh);
                                int sub=Array.IndexOf(roof.materials,trim);Check(sub>=0,"Fascia profile absent");
                                var verts=roof.mesh.vertices;bool above=false,below=false;
                                var triangles=roof.mesh.GetTriangles(sub);
                                foreach(int i in triangles){
                                    var p=verts[i];float offset=-p.z-Surface(p);
                                    above|=offset>.0005f;below|=offset<-.0005f;
                                    Check(p.x>0&&p.x<d.width&&p.y>0&&p.y<d.depth,"Profile escaped plot");
                                    if(style!=WorkshopRoofEdgeStyle.Flashing&&style!=WorkshopRoofEdgeStyle.Parapet)
                                        Check(offset<=-.001f,"Fascia vertex crosses roof");
                                }
                                if(style==WorkshopRoofEdgeStyle.Flashing||style==WorkshopRoofEdgeStyle.Parapet)Check(above&&below,"Flashing/parapet lip not formed");
                                else {
                                    Check(below&&!above,"Fascia lies above roof");
                                    // Sample triangle centroids too: the plane split must
                                    // not permit a face to cross the roof between vertices.
                                    for(int k=0;k<triangles.Length;k+=3){
                                        var p=(verts[triangles[k]]+verts[triangles[k+1]]+verts[triangles[k+2]])/3;
                                        Check(-p.z-Surface(p)<=-.0005f,"Fascia face crosses roof");
                                    }
                                }
                                if(style==WorkshopRoofEdgeStyle.FasciaAndSoffit)Check(Array.IndexOf(roof.materials,soffit)>=0,"Separate soffit material missing");
                            }
                        }
                    }
                }
                // Inward width must remain unchanged when the outer fascia
                // face is thickened. Roof tiles and the fitted walls stay put.
                d.RoofType=WorkshopRoofType.GabledTerrace;
                d.RoofDirection=WorkshopRoofDirection.North;d.RoofPitch=35;
                var projected=new WorkshopRoofDetail{edgeStyle=WorkshopRoofEdgeStyle.Fascia,edgeWidth=.15f,edgeHeight=.25f,
                    overhang=.06f,edgeMaterial=trim,gutter=true,gutterMaterial=soffit,gutterWidth=.12f};
                d.RoofDetail=projected;
                Bounds MaterialBounds(WorkshopGeometry.Part part,Material m){
                    int sub=Array.IndexOf(part.materials,m);Check(sub>=0,"Projection test material missing");
                    var points=part.mesh.vertices;var ids=part.mesh.GetTriangles(sub);Check(ids.Length>0,"Projection test mesh empty");
                    var bounds=new Bounds(points[ids[0]],Vector3.zero);
                    foreach(int index in ids)bounds.Encapsulate(points[index]);
                    return bounds;
                }
                Bounds originalTiles,originalFascia,originalGutter;
                using(var roof=WorkshopRoof.Build(d,0)){
                    originalTiles=MaterialBounds(roof,material);originalFascia=MaterialBounds(roof,trim);originalGutter=MaterialBounds(roof,soffit);
                }
                projected.fasciaProjection=.10f;
                using(var roof=WorkshopRoof.Build(d,0)){
                    MeshCheck(roof.mesh);
                    var tiles=MaterialBounds(roof,material);var fascia=MaterialBounds(roof,trim);var gutter=MaterialBounds(roof,soffit);
                    Check((tiles.min-originalTiles.min).sqrMagnitude<1e-8f&&(tiles.max-originalTiles.max).sqrMagnitude<1e-8f,"Fascia thickness moved roof tiles");
                    Near(fascia.min.x,originalFascia.min.x-.10f,"West fascia projection");
                    Near(fascia.max.x,originalFascia.max.x+.10f,"East fascia projection");
                    Near(fascia.min.y,originalFascia.min.y-.10f,"South fascia projection");
                    Near(fascia.max.y,originalFascia.max.y+.10f,"North fascia projection");
                    Near(gutter.min.y,originalGutter.min.y-.10f,"South gutter follows fascia");
                    Near(gutter.max.y,originalGutter.max.y+.10f,"North gutter follows fascia");
                    // Clear even the largest supported corner projection (.12 m).
                    Check(fascia.min.x<l-.123f&&fascia.min.y<l-.123f,"Fascia still intersects projecting corner masonry");
                }
                // A party wall must not receive its own length of fascia.
                foreach(var wall in d.walls)if(wall.vertical&&wall.x==5)wall.partyWall=true;
                d.RoofType=WorkshopRoofType.GabledTerrace;
                d.RoofDetail=new WorkshopRoofDetail{edgeStyle=WorkshopRoofEdgeStyle.MouldedFascia,edgeWidth=.08f,edgeHeight=.2f,edgeMaterial=trim,fasciaProjection=.10f};
                using(var roof=WorkshopRoof.Build(d,0)){
                    MeshCheck(roof.mesh);var vertices=roof.mesh.vertices;
                    foreach(int i in roof.mesh.GetTriangles(Array.IndexOf(roof.materials,trim))){
                        var p=vertices[i];Check(p.x<=r+.0005f,"Party wall trim exceeds boundary");
                        Check(p.x<r-.09f||p.y<l+.2f||p.y>r-.2f,"Fascia on party wall run");
                    }
                }
            }finally{Object.DestroyImmediate(soffit);Object.DestroyImmediate(d);}
        }
        static void CornerWindowRegression(Material material,Material trim){
            var d=ScriptableObject.CreateInstance<WorkshopDesign>();
            try{
                d.width=8;d.depth=8;d.brick=d.plaster=d.cap=d.floor=d.frame=d.door=d.glass=material;
                for(int x=1;x<5;x++)for(int y=1;y<5;y++)d.floors.Add(new WorkshopFloor{x=x,y=y});
                for(int i=1;i<5;i++){
                    d.walls.Add(new WorkshopWall{x=i,y=1});d.walls.Add(new WorkshopWall{x=i,y=5});
                    d.walls.Add(new WorkshopWall{x=1,y=i,vertical=true});d.walls.Add(new WorkshopWall{x=5,y=i,vertical=true});
                }
                var window=d.FindWall(1,5,false);
                window.kind=WallKind.Window;window.openingWidth=.7f;window.openingHeight=1.2f;window.openingSill=.8f;window.openingAlignment=-.04f;
                float width=WorkshopGeometry.CornerWingWidth(d,0,window,true,.35f,0,d.wallHeight);
                Near(width,.105f,"Corner wing should shorten to window clearance");
                d.WallDetail=new WorkshopWallDetail{corners=true,cornerWidth=.35f,cornerMaterial=trim};
                void Inspect(WorkshopGeometry.Part part){
                    MeshCheck(part.mesh);int sub=Array.IndexOf(part.materials,trim);Check(sub>=0,"Corner trim disappeared");
                    var verts=part.mesh.vertices;bool smallWing=false;
                    foreach(int i in part.mesh.GetTriangles(sub)){
                        var p=verts[i];
                        if(p.y>5.1f&&p.x<2){Check(p.x<=1.108f,"Corner trim intersects nearby window");if(p.x>1.10f)smallWing=true;}
                    }
                    Check(smallWing,"Shortened corner wing was not generated");
                }
                using(var geo=WorkshopGeometry.Build(d,material))Inspect(geo.shell);
                d.RoofType=WorkshopRoofType.MonoPitch;d.roadFrontage=Aftermath.Buildings.Frontage.South;
                using(var roof=WorkshopRoof.Build(d,0))Inspect(roof);
                Check(d.activeStorey==0,"Corner helper changed selected storey");
            }finally{Object.DestroyImmediate(d);}
        }
        static void UVCheckerRegression(Material painted){
            var d=ScriptableObject.CreateInstance<WorkshopDesign>();
            try{
                var checker=WorkshopAssets.WallUVChecker();
                Check(checker!=null&&AssetDatabase.Contains(checker),"UV checker is not persistent");
                Check(WorkshopAssets.WallUVChecker()==checker,"UV checker duplicated");
                var tex=checker.GetTexture(checker.HasProperty("_BaseMap")?"_BaseMap":"_MainTex") as Texture2D;
                Check(tex!=null&&tex.width==256&&tex.height==640&&tex.wrapMode==TextureWrapMode.Repeat,"UV checker texture mapping");
                Check(tex.GetPixel(0,0)!=tex.GetPixel(64,0)&&tex.GetPixel(0,0)==tex.GetPixel(64,64),"UV checker pattern");
                var a=new WorkshopWall{x=1,y=1,faceA=painted,cap=painted};d.walls.Add(a);
                var upper=d.AddStorey();var b=new WorkshopWall{x=1,y=1,faceA=checker,faceB=painted};upper.walls.Add(b);
                Check(WorkshopAssets.ReplaceLegacyWallPlaceholders(d,checker)==1,"Incorrect legacy wall replacement count");
                Check(a.faceA==painted&&a.faceB==checker&&a.cap==painted&&b.faceA==checker&&b.faceB==painted,"Legacy reset overwrites painted material");
                Check(d.activeStorey==0,"Legacy reset changed selected storey");
            }finally{Object.DestroyImmediate(d);}
        }
        static void Sitrep07Regression(Material material,Material trim){
            var d=ScriptableObject.CreateInstance<WorkshopDesign>();
            try{
                d.width=8;d.depth=8;d.brick=d.plaster=d.cap=d.floor=material;
                for(int x=1;x<5;x++)for(int y=1;y<5;y++)d.floors.Add(new WorkshopFloor{x=x,y=y});
                // Only one side has its external wall clearance. Opposite equal
                // pitch sections must still use the shared logical ridge datum.
                for(int y=1;y<5;y++)d.walls.Add(new WorkshopWall{x=1,y=y,vertical=true});
                d.ManualRoofs=true;
                var left=new WorkshopRoofSection{rect=new RectInt(1,1,2,4),type=WorkshopRoofType.MonoPitch,direction=WorkshopRoofDirection.East,pitch=20,material=material};
                var right=new WorkshopRoofSection{rect=new RectInt(3,1,2,4),type=WorkshopRoofType.MonoPitch,direction=WorkshopRoofDirection.West,pitch=20,material=material};
                d.RoofSections.Add(left);d.RoofSections.Add(right);
                using(var a=WorkshopRoof.BuildSingle(d,0,left))
                using(var b=WorkshopRoof.BuildSingle(d,0,right)){
                    Check(a!=null&&b!=null,"Mono roof missing");MeshCheck(a.mesh);MeshCheck(b.mesh);
                    Near(a.mesh.bounds.min.z,b.mesh.bounds.min.z,"Equal mono roof ridge heights");
                }
                var wall=new WorkshopWall();
                wall.openingPaint.Add(new WorkshopOpeningPaint{renderer=0,slot=1,material=trim});
                Check(WorkshopGeometry.OpeningPaintMaterial(wall,0,1,material)==trim,"Imported slot paint not retained");
                Check(WorkshopGeometry.OpeningPaintMaterial(wall,0,0,material)==material,"Paint leaked into another material slot");
            }finally{Object.DestroyImmediate(d);}
        }
        static void ManualRoofAndCornerRegression(Material material,Material trim){
            var d=ScriptableObject.CreateInstance<WorkshopDesign>();
            try{
                d.width=8;d.depth=8;d.brick=d.plaster=d.cap=d.floor=d.frame=d.door=d.glass=material;
                // Ground extension is present in the copied upper footprint, but
                // the upper shell encloses only the main building.
                for(int x=1;x<7;x++)for(int y=1;y<5;y++)d.floors.Add(new WorkshopFloor{x=x,y=y});
                d.upperStoreys.Add(new WorkshopStorey());
                d.activeStorey=1;
                for(int x=1;x<7;x++)for(int y=1;y<5;y++)d.floors.Add(new WorkshopFloor{x=x,y=y});
                for(int x=1;x<5;x++){d.walls.Add(new WorkshopWall{x=x,y=1});d.walls.Add(new WorkshopWall{x=x,y=5});}
                for(int y=1;y<5;y++){d.walls.Add(new WorkshopWall{x=1,y=y,vertical=true});d.walls.Add(new WorkshopWall{x=5,y=y,vertical=true});}
                var topology=new WorkshopGeometry.ExteriorTopology(d,1);
                Check(topology.Corner(new Vector2Int(5,5),out _,out _),"Copied floor hid the actual upper wall corner");
                d.CornerOverrides.Add(new WorkshopCornerDetail{point=new Vector2Int(5,5),profile=WorkshopCornerProfile.StoneQuoins,material=trim});
                var c=d.CornerSettings(1,new Vector2Int(5,5));Check(c.enabled&&c.profile==WorkshopCornerProfile.StoneQuoins,"Corner override lost");
                var window=d.FindWall(2,5,false);window.kind=WallKind.Window;
                window.architecturalDetail=new WorkshopOpeningDetail{sill=new WorkshopOpeningTrim{profile=WorkshopOpeningTrimProfile.Square,material=trim},lintel=new WorkshopOpeningTrim{profile=WorkshopOpeningTrimProfile.SegmentalArch,material=trim}};
                using(var geo=WorkshopGeometry.Build(d,material)){MeshCheck(geo.shell.mesh);Check(Array.IndexOf(geo.shell.materials,trim)>=0,"Opening and corner trim missing");}
                var lintel=window.architecturalDetail.lintel;
                var original=lintel.MapUV(new Vector2(.2f,.4f));
                Near(original.x,.2f,"Default lintel U");Near(original.y,.4f,"Default lintel V");
                lintel.uvScale=new Vector2(2,3);lintel.uvAngle=90;lintel.uvOffset=new Vector2(.25f,.5f);
                var transformed=lintel.MapUV(new Vector2(.2f,.4f));
                Near(transformed.x,-.95f,"Lintel U scale/rotation/offset");Near(transformed.y,.9f,"Lintel V scale/rotation/offset");
                using(var geo=WorkshopGeometry.Build(d,material)){MeshCheck(geo.shell.mesh);}
                var retained=d.floors.Find(f=>f.x==1&&f.y==1);retained.material=trim;
                Check(WorkshopRoof.BlockedCells(d,0).Count==24,"Copied footprint not blocking ground roof");
                Check(WorkshopRoof.TryFootprintTrim(d,1,out var removed,out _)&&removed.Count==8,"Fit upper shell did not find copied extension cells");
                d.ManualRoofs=true;
                d.RoofSections.Add(new WorkshopRoofSection{rect=new RectInt(1,1,6,4),type=WorkshopRoofType.Hipped,material=trim});
                WorkshopRoof.TrimFootprint(d,1,removed);
                Check(d.RoofSections.Count==1&&d.RoofSections[0].rect.Equals(new RectInt(1,1,4,4))&&d.RoofSections[0].material==trim,"Upper roof trim lost section settings");
                d.RoofSections.Clear();d.ManualRoofs=false;
                Check(d.floors.Count==16&&retained.material==trim&&d.floors.Contains(retained),"Footprint fit lost retained floor or paint");
                Check(!WorkshopRoof.TryFootprintTrim(d,1,out _,out _),"Repeated fit should do nothing");
                d.activeStorey=0;d.ManualRoofs=true;
                var extension=new RectInt(5,1,2,4);
                Check(WorkshopRoof.ValidSection(d,0,extension,null,out _),"Lower extension roof rejected");
                Check(!WorkshopRoof.ValidSection(d,0,new RectInt(4,1,2,4),null,out _),"Lower roof accepted upper footprint");
                var s=new WorkshopRoofSection{rect=extension,type=WorkshopRoofType.MonoPitch,direction=WorkshopRoofDirection.West,material=trim,pitch=22};
                s.detail.edgeStyle=WorkshopRoofEdgeStyle.Flashing;d.RoofSections.Add(s);
                Check(!WorkshopRoof.ValidSection(d,0,extension,null,out _),"Overlapping manual roof accepted");
                using(var roof=WorkshopRoof.Build(d,0)){Check(roof!=null,"Authored extension roof missing");MeshCheck(roof.mesh);Check(Array.IndexOf(roof.materials,trim)>=0,"Section material lost");}
                var pieces=WorkshopRoof.Cut(d.RoofSections,new RectInt(5,2,1,2));
                int area=0;foreach(var part in pieces){area+=part.rect.width*part.rect.height;Check(part.pitch==22&&part.material==trim&&part.detail.edgeStyle==WorkshopRoofEdgeStyle.Flashing&&part.detail!=s.detail,"Cut lost authored settings");}
                Check(area==6,"Roof cut did not preserve remaining area");
                d.RoofSections.Clear();d.RoofSections.AddRange(pieces);
                d.activeStorey=1;d.ManualRoofs=true;
                d.RoofSections.Add(new WorkshopRoofSection{rect=new RectInt(1,1,4,4),type=WorkshopRoofType.Hipped,material=material});
                Check(WorkshopAssets.Validate(d)==null,"Independent storey roof settings invalid");
                using(var roof=WorkshopRoof.Build(d,1)){MeshCheck(roof.mesh);}
            }finally{Object.DestroyImmediate(d);}
        }
        static void RoofOrientationAndCheckerRegression(Material painted){
            var d=ScriptableObject.CreateInstance<WorkshopDesign>();
            try{
                d.width=8;d.depth=8;d.brick=d.plaster=d.cap=d.floor=painted;
                for(int x=1;x<5;x++)for(int y=1;y<3;y++)d.floors.Add(new WorkshopFloor{x=x,y=y});
                d.RoofType=WorkshopRoofType.GabledTerrace;d.RoofDirection=WorkshopRoofDirection.North;d.RoofPitch=35;
                var checker=WorkshopAssets.WallUVChecker();
                float firstHeight;
                using(var roof=WorkshopRoof.Build(d,0)){
                    MeshCheck(roof.mesh);Check(roof.materials[1]==checker,"Unset gable wall did not use UV checker");
                    firstHeight=-roof.mesh.bounds.min.z;
                    var verts=roof.mesh.vertices;var uv=roof.mesh.uv;var normals=roof.mesh.normals;
                    foreach(int i in roof.mesh.GetTriangles(1)){
                        bool vertical=Mathf.Abs(normals[i].x)>.5f;
                        Near(Vector2.Distance(uv[i],WorkshopRoof.RoofWallUV(verts[i],vertical)),0,"Roof wall UV frame");
                    }
                }
                d.RoofDirection=WorkshopRoof.RotateDirection(d.RoofDirection,d.roadFrontage);
                Check(WorkshopRoof.RidgeRunsNorthSouth(d.RoofDirection,d.roadFrontage),"Gable ridge did not rotate");
                using(var roof=WorkshopRoof.Build(d,0)){
                    MeshCheck(roof.mesh);Check(-roof.mesh.bounds.min.z>firstHeight+.4f,"Gable ridge geometry did not rotate");
                }
                d.RoofType=WorkshopRoofType.MonoPitch;d.RoofWallMaterial=painted;
                using(var roof=WorkshopRoof.Build(d,0))Check(roof.materials[1]==painted,"Explicit roof wall material overwritten");
                d.RoofWallMaterial=null;
                using(var roof=WorkshopRoof.Build(d,0))Check(roof.materials[1]==checker,"Unset mono-pitch wall did not use checker");
                var part=WorkshopRoof.FromLegacy(d.Snapshot(0),new RectInt(1,1,4,2));
                Check(part.direction==d.RoofDirection,"New section lost storey direction default");
                d.ManualRoofs=true;d.RoofSections.Add(part);
                using(var roof=WorkshopRoof.Build(d,0))Check(Array.IndexOf(roof.materials,checker)>=0,"Manual roof did not use checker");
                var upper=d.AddStorey();Check(WorkshopRoof.BlockedCells(d,0).Count==8,"Copied upper footprint not highlighted");
                upper.floors.RemoveAll(f=>f.x>=3);
                var blocked=WorkshopRoof.BlockedCells(d,0);Check(blocked.Count==4&&blocked.Contains(new Vector2Int(1,1))&&!blocked.Contains(new Vector2Int(4,1)),"Erased footprint still blocks roof");
                Check(WorkshopRoof.AvailableCells(d,0,false).Count==4,"Available cells disagree with roof plan");
                Check(WorkshopRoof.RotateDirection(WorkshopRoofDirection.North,d.roadFrontage)==WorkshopRoofDirection.East&&WorkshopRoof.RotateDirection(WorkshopRoofDirection.East,d.roadFrontage)==WorkshopRoofDirection.South&&WorkshopRoof.RotateDirection(WorkshopRoofDirection.South,d.roadFrontage)==WorkshopRoofDirection.West&&WorkshopRoof.RotateDirection(WorkshopRoofDirection.West,d.roadFrontage)==WorkshopRoofDirection.North,"Mono-pitch rotation cycle wrong");
            }finally{Object.DestroyImmediate(d);}
        }
        static void ExternalGutterRegression(Material material,Material gutter){
            var d=ScriptableObject.CreateInstance<WorkshopDesign>();
            try{
                d.width=8;d.depth=8;d.brick=d.plaster=d.cap=d.floor=material;
                for(int x=2;x<6;x++)for(int y=2;y<6;y++)d.floors.Add(new WorkshopFloor{x=x,y=y});
                for(int i=2;i<6;i++){
                    d.walls.Add(new WorkshopWall{x=i,y=2});d.walls.Add(new WorkshopWall{x=i,y=6});
                    d.walls.Add(new WorkshopWall{x=2,y=i,vertical=true});d.walls.Add(new WorkshopWall{x=6,y=i,vertical=true});
                }
                d.RoofType=WorkshopRoofType.GabledTerrace;
                foreach(var direction in new[]{WorkshopRoofDirection.North,WorkshopRoofDirection.East}){
                    d.RoofDirection=direction;
                    var detail=new WorkshopRoofDetail{edgeStyle=WorkshopRoofEdgeStyle.Fascia,overhang=.2f,gutterWidth=.15f,gutterDepth=.10f,gutterMaterial=gutter};
                    d.RoofDetail=detail;
                    Bounds roofBounds;using(var bare=WorkshopRoof.Build(d,0))roofBounds=bare.mesh.bounds;
                    detail.gutter=true;d.RoofDetail=detail;
                    using(var roof=WorkshopRoof.Build(d,0)){
                        MeshCheck(roof.mesh);
                        int slot=Array.IndexOf(roof.materials,gutter);Check(slot>=0,"External gutter missing");
                        var verts=roof.mesh.vertices;bool outsideA=false,outsideB=false;
                        foreach(int i in roof.mesh.GetTriangles(slot)){
                            var p=verts[i];bool alongY=direction==WorkshopRoofDirection.North;
                            float coord=alongY?p.y:p.x,min=alongY?roofBounds.min.y:roofBounds.min.x,max=alongY?roofBounds.max.y:roofBounds.max.x;
                            Check(coord<=min+.001f||coord>=max-.001f,"Gutter lies inside roof perimeter");
                            Check(coord>=min-.151f&&coord<=max+.151f,"Gutter width exceeds authored width");
                            if(coord<min-.10f)outsideA=true;if(coord>max+.10f)outsideB=true;
                            Check(p.x>=WorkshopGeometry.BoundaryClearance*.5f-.001f&&p.y>=WorkshopGeometry.BoundaryClearance*.5f-.001f&&p.x<=d.width&&p.y<=d.depth,"Gutter exceeds plot");
                        }
                        Check(outsideA&&outsideB,"Gutter not on both draining eaves");
                    }
                }
            }finally{Object.DestroyImmediate(d);}
        }
        static void IndependentFrontRegression(Material material){
            var d=ScriptableObject.CreateInstance<WorkshopDesign>();
            try{
                d.width=8;d.depth=6;d.plaster=d.brick=d.cap=d.floor=d.door=d.frame=d.glass=material;
                for(int i=1;i<=5;i++){d.walls.Add(new WorkshopWall{x=i,y=1});d.floors.Add(new WorkshopFloor{x=i,y=1});}
                var first=d.walls[0];
                var door=d.walls[2];door.kind=WallKind.Door;
                var window=d.walls[3];window.kind=WallKind.Window;window.openingWidth=.7f;window.openingHeight=1.1f;
                var settings=new ShopFront{span=5,surroundOnly=true,lettering=true,previewText="Example"};
                WorkshopShopfront.Apply(d,first,settings);
                Check(door.kind==WallKind.Door&&window.kind==WallKind.Window&&window.openingWidth==.7f,"Independent shopfront modified an opening");
                Check(first.kind==WallKind.Solid&&WorkshopShopfront.Intact(d,first,settings),"Independent frame reserved opening cells");
                window.openingSill=.65f;
                first.shop.sharedFrontUV=true;first.shop.style=1;
                var before=WorkshopGeometry.ShopFrontUVs(d,first);
                Check(before.Count>8,"Independent surround missing lower trim");
                var originalFrame=window.openingFrameMaterial;
                WorkshopShopfront.PaintSection(d,first,WorkshopGeometry.Surface.ShopFrame,material);
                Check(window.openingFrameMaterial==originalFrame,"Painting surround changed independent window frame");
                void VerifySurround(){
                    using(var result=WorkshopGeometry.Build(d,material)){
                        MeshCheck(result.shell.mesh);
                        foreach(var surface in new[]{WorkshopGeometry.Surface.ShopPilaster,WorkshopGeometry.Surface.ShopStallriser,WorkshopGeometry.Surface.ShopFrame})
                            Check(result.picks.Exists(t=>t.pick.surface==surface),"Missing independent "+surface);
                        foreach(var opening in new[]{door,window}){
                            WorkshopGeometry.Opening(d,opening,0,d.Span(opening),out float l,out float r,out float low,out float high);
                            foreach(float t in new[]{.15f,.5f,.85f}){
                                float x=opening.x+Mathf.Lerp(l,r,t);
                                Check(result.Raycast(new Ray(new Vector3(x,0,-(low+high)*.5f),Vector3.up),out var hit)&&
                                    (hit.surface==WorkshopGeometry.Surface.Insert||hit.surface==WorkshopGeometry.Surface.Frame),"Independent surround obstructed opening");
                            }
                        }
                    }
                }
                VerifySurround();
                // Six independent depths are measured from the same outer wall plane.
                var shop=first.shop;
                shop.independentProjections=true;shop.panelProjection=.03f;shop.pillarProjection=.30f;
                shop.frameProjection=.12f;shop.fasciaProjection=.18f;shop.corniceProjection=.24f;shop.stallriserProjection=.07f;
                shop.style=0;
                var sections=new[]{WorkshopGeometry.Surface.ShopPanel,WorkshopGeometry.Surface.ShopPilaster,WorkshopGeometry.Surface.ShopFrame,
                    WorkshopGeometry.Surface.ShopFascia,WorkshopGeometry.Surface.ShopCornice,WorkshopGeometry.Surface.ShopStallriser};
                var depths=new[]{.03f,.30f,.12f,.18f,.24f,.07f};
                foreach(ShopTrimProfile profile in System.Enum.GetValues(typeof(ShopTrimProfile))){
                    shop.pillarProfile=shop.frameProfile=profile;
                    var shape=WorkshopGeometry.ShopProfile(profile,1);
                    Check(shape.Length>=2&&shape[0].x==0&&shape[shape.Length-1].x==1,"Invalid profile endpoints");
                    using(var result=WorkshopGeometry.Build(d,material)){
                        MeshCheck(result.shell.mesh);
                        for(int i=0;i<sections.Length;i++){
                            float y=float.PositiveInfinity;
                            foreach(var t in result.picks)if(t.pick.surface==sections[i])y=Mathf.Min(y,t.a.y,t.b.y,t.c.y);
                            Near(1-d.Thickness(first)*.5f-depths[i],y,"Independent shopfront depth "+sections[i]);
                        }
                    }
                    VerifySurround();
                }
                var root=new GameObject("Shopfront projection test");
                try{
                    WorkshopGeometry.BakeSigns(d,root.transform,true);
                    var sign=root.GetComponentInChildren<ShopSign>();
                    Check(sign!=null,"Missing independent storefront sign");
                    Near(1-d.Thickness(first)*.5f-shop.fasciaProjection-.0015f,sign.transform.localPosition.y,"Sign did not follow independent fascia");
                }finally{Object.DestroyImmediate(root);}
                before=WorkshopGeometry.ShopFrontUVs(d,first);
                window.openingWidth=.4f;window.openingAlignment=.15f;window.openingSill=.9f;
                var after=WorkshopGeometry.ShopFrontUVs(d,first);
                Check(before.Count!=after.Count||!before.TrueForAll(v=>after.Contains(v)),"Surround UVs did not follow moved window");
                VerifySurround();
                shop.signWidth=2;shop.signOffset=.5f;shop.linkCornice=true;shop.framed=true;
                shop.borderWidth=.02f;shop.borderDepth=.012f;
                shop.signMode=ShopSignMode.RichText;
                var fitted=WorkshopGeometry.EditableFront(d,first);
                var face=fitted.Find(p=>p.part==FrontPart.Fascia);
                var cornice=fitted.Find(p=>p.part==FrontPart.Cornice);
                Near(face.width,2,"Sign width");Near(face.x,2,"Sign offset");
                Near(cornice.width,2.04f,"Linked cornice follows outer frame");
                Near(cornice.x,1.98f,"Linked cornice offset");
                float height=face.height;
                foreach(ShopTrimProfile profile in Enum.GetValues(typeof(ShopTrimProfile))){
                    shop.borderProfile=profile;
                    foreach(float width in new[]{2f,.2f})foreach(float border in new[]{.02f,.12f}){
                        shop.signWidth=width;shop.borderWidth=border;
                        using(var framed=WorkshopGeometry.Build(d,material)){
                            MeshCheck(framed.shell.mesh);
                            Bounds BoundsOf(WorkshopGeometry.Surface surface){
                                var selected=framed.picks.FindAll(t=>t.pick.surface==surface);
                                Check(selected.Count>0,"Missing "+surface);
                                var bounds=new Bounds(selected[0].a,Vector3.zero);
                                foreach(var t in selected){bounds.Encapsulate(t.a);bounds.Encapsulate(t.b);bounds.Encapsulate(t.c);}
                                return bounds;
                            }
                            var signFace=BoundsOf(WorkshopGeometry.Surface.ShopFascia);
                            var frame=BoundsOf(WorkshopGeometry.Surface.ShopBorder);
                            Near(signFace.size.x,width,"Face width");Near(signFace.size.z,height,"Width changed face height");
                            Near(frame.size.x,width+2*border,"Border outside face width");
                            Near(frame.size.z,height+2*border,"Border outside face height");
                            Near(frame.center.x,signFace.center.x,"Frame centre X");Near(frame.center.z,signFace.center.z,"Frame centre Z");
                        }
                        var signRoot=new GameObject("Framed sign test");
                        try{
                            WorkshopGeometry.BakeSigns(d,signRoot.transform,true);
                            var insetSign=signRoot.GetComponentInChildren<ShopSign>();
                            Check(insetSign!=null,"Missing sign");
                            Near(insetSign.size.x,width,"Border changed lettering width");
                            Near(insetSign.size.y,height,"Border changed lettering height");
                            Near(insetSign.transform.localPosition.x,4,"Offset sign centre");
                            Near(insetSign.transform.localPosition.y,1-d.Thickness(first)*.5f-shop.fasciaProjection+.012f-.0015f,"Recess mismatch");
                        }finally{Object.DestroyImmediate(signRoot);}
                    }
                }
                shop.signWidth=2;shop.borderWidth=.02f;
                shop.framed=false;
                shop.raiseTop=.75f;
                shop.horizontalBars=2;shop.verticalBars=3;
                var parts=WorkshopGeometry.EditableFront(d,first);
                Check(parts.Exists(p=>p.part==FrontPart.Fascia&&p.bottom+p.height>d.wallHeight),"Fascia clipped at storey");
                var generated=WorkshopGeometry.ShopFrontUVs(d,first);
                shop.pieces=parts;shop.manual=true;
                var manual=WorkshopGeometry.ShopFrontUVs(d,first);
                Check(generated.Count==manual.Count,"Converting generated trim lost surfaces");
                var fasciaPiece=parts.Find(p=>p.part==FrontPart.Fascia);
                fasciaPiece.faces.Add(new FrontUV{part=FrontPart.Fascia,offset=Vector2.right});
                var edited=WorkshopGeometry.ShopFrontUVs(d,first);
                Near(edited[0].x,manual[0].x+1,"Piece UV offset ignored");
                Near(edited[edited.Count-1].x,manual[manual.Count-1].x,"Piece UV leaked to other parts");
                var snapshot=shop.Copy();snapshot.pieces[0].faces[0].offset=Vector2.zero;
                Check(fasciaPiece.faces[0].offset==Vector2.right,"Shared mutable preset UVs");
                shop.hiddenParts=1<<(int)FrontPart.Fascia;
                using(var result=WorkshopGeometry.Build(d,material)){
                    MeshCheck(result.shell.mesh);
                    Check(!result.picks.Exists(t=>t.pick.surface==WorkshopGeometry.Surface.ShopFascia),"Hidden fascia still emitted");
                }
            }finally{Object.DestroyImmediate(d);}
        }
        static void CrossGableRegression(Material tiles,Material metal){
            var d=ScriptableObject.CreateInstance<WorkshopDesign>();
            try{
                d.width=10;d.depth=10;d.ManualRoofs=true;d.cap=d.brick=d.plaster=tiles;
                var main=new WorkshopRoofSection{rect=new RectInt(1,4,8,4),direction=WorkshopRoofDirection.North,material=tiles,valleyMaterial=metal};
                var wing=new WorkshopRoofSection{rect=new RectInt(3,1,4,5),direction=WorkshopRoofDirection.East,material=tiles,valleyMaterial=metal};
                for(int x=1;x<9;x++)for(int y=1;y<8;y++)
                    if(main.rect.Contains(new Vector2Int(x,y))||wing.rect.Contains(new Vector2Int(x,y)))d.floors.Add(new WorkshopFloor{x=x,y=y});
                d.RoofSections.Add(main);d.RoofSections.Add(wing);
                Check(WorkshopRoof.ValidSection(d,0,wing.rect,wing,out _),"Cross gable rejected");
                wing.direction=main.direction;
                Check(!WorkshopRoof.ValidSection(d,0,wing.rect,wing,out _),"Parallel overlap accepted");
                wing.direction=WorkshopRoofDirection.East;
                float area=0;
                foreach(var part in d.RoofSections)using(var result=WorkshopRoof.BuildSingle(d,0,part)){
                    MeshCheck(result.mesh);
                    Check(Array.IndexOf(result.materials,metal)>=0,"Valley flashing missing");
                    var points=result.mesh.vertices;var indices=result.mesh.GetTriangles(0);
                    for(int i=0;i<indices.Length;i+=3){
                        var a=points[indices[i]];var b=points[indices[i+1]];var c=points[indices[i+2]];
                        area+=Mathf.Abs(Vector3.Cross(b-a,c-a).z)*.5f;
                    }
                }
                Near(area,44,"Cross gable holes or duplicate surfaces");
                wing.pitch=25;main.detail.tileCourses=wing.detail.tileCourses=true;
                main.valleyFlashing=wing.valleyFlashing=false;
                using(var result=WorkshopRoof.Build(d,0)){
                    MeshCheck(result.mesh);Check(Array.IndexOf(result.materials,metal)<0,"Disabled valley emitted");
                }
            }finally{Object.DestroyImmediate(d);}
        }
        static void IntersectingEaveRegression(Material tiles,Material metal){
            // Rotate the T footprint through all road-facing directions. Every
            // exposed segment receives its own trim, with no gutter across the wing.
            var d=ScriptableObject.CreateInstance<WorkshopDesign>();var fascia=new Material(tiles);
            try{
                d.width=12;d.depth=12;d.ManualRoofs=true;d.cap=d.brick=d.plaster=tiles;
                for(int rotation=0;rotation<4;rotation++){
                    d.floors.Clear();d.walls.Clear();d.RoofSections.Clear();
                    Vector2Int RotateCell(int x,int y){
                        for(int i=0;i<rotation;i++){int old=x;x=11-y;y=old;}
                        return new Vector2Int(x,y);
                    }
                    Vector2 Unrotate(Vector3 p){
                        float x=p.x,y=p.y;
                        for(int i=0;i<rotation;i++){float old=x;x=y;y=12-old;}
                        return new Vector2(x,y);
                    }
                    RectInt RotateRect(RectInt rect){
                        var a=RotateCell(rect.xMin,rect.yMin);var b=RotateCell(rect.xMax-1,rect.yMax-1);
                        return new RectInt(Mathf.Min(a.x,b.x),Mathf.Min(a.y,b.y),Mathf.Abs(a.x-b.x)+1,Mathf.Abs(a.y-b.y)+1);
                    }
                    var main=new WorkshopRoofSection{rect=RotateRect(new RectInt(2,5,8,4)),mergeId="main",
                        direction=rotation%2==0?WorkshopRoofDirection.North:WorkshopRoofDirection.East,material=tiles};
                    var wing=new WorkshopRoofSection{rect=RotateRect(new RectInt(4,2,4,3)),mergeInto="main",
                        direction=rotation%2==0?WorkshopRoofDirection.East:WorkshopRoofDirection.North,material=tiles};
                    foreach(var section in new[]{main,wing}){
                        section.valleyFlashing=false;
                        section.detail=new WorkshopRoofDetail{edgeStyle=WorkshopRoofEdgeStyle.Fascia,overhang=.2f,edgeMaterial=fascia,gutter=true,gutterMaterial=metal};
                        d.RoofSections.Add(section);
                    }
                    bool Has(int x,int y)=>main.rect.Contains(new Vector2Int(x,y))||wing.rect.Contains(new Vector2Int(x,y));
                    for(int x=0;x<12;x++)for(int y=0;y<12;y++)if(Has(x,y)){
                        d.floors.Add(new WorkshopFloor{x=x,y=y});
                        if(!Has(x,y-1))d.walls.Add(new WorkshopWall{x=x,y=y});
                        if(!Has(x,y+1))d.walls.Add(new WorkshopWall{x=x,y=y+1});
                        if(!Has(x-1,y))d.walls.Add(new WorkshopWall{x=x,y=y,vertical=true});
                        if(!Has(x+1,y))d.walls.Add(new WorkshopWall{x=x+1,y=y,vertical=true});
                    }
                    Check(WorkshopRoof.EffectiveSectionRect(d,0,wing).Equals(RotateRect(new RectInt(4,2,4,5))),"Merge did not extend wing to ridge");
                    Check(wing.rect.Equals(RotateRect(new RectInt(4,2,4,3))),"Merge changed authored bounds");
                    wing.mergeInto=null;Check(WorkshopRoof.EffectiveSectionRect(d,0,wing).Equals(wing.rect),"Unmerge lost authored bounds");wing.mergeInto="main";
                    float extension=d.exteriorThickness*.5f+.2f;
                    float eave=5-extension,area=0;
                    foreach(var section in new[]{main,wing})using(var roof=WorkshopRoof.BuildSingle(d,0,section)){
                        MeshCheck(roof.mesh);
                        var points=roof.mesh.vertices;var tile=roof.mesh.GetTriangles(0);
                        for(int i=0;i<tile.Length;i+=3)
                            area+=Mathf.Abs(Vector3.Cross(points[tile[i+1]]-points[tile[i]],points[tile[i+2]]-points[tile[i]]).z)*.5f;
                        if(section!=main)continue;
                        foreach(var material in new[]{fascia,metal}){
                            int slot=Array.IndexOf(roof.materials,material);Check(slot>=0,"Missing gable edge material");
                            bool left=false,right=false,back=false;
                            var trim=roof.mesh.GetTriangles(slot);
                            for(int i=0;i<trim.Length;i+=3){
                                var xy=Unrotate((points[trim[i]]+points[trim[i+1]]+points[trim[i+2]])/3);
                                if(xy.y<eave+.06f){left|=xy.x<4-extension;right|=xy.x>8+extension;
                                    if(material==metal)Check(xy.x<4+extension||xy.x>8-extension,"Gutter crosses the front wing");}
                                back|=xy.y>9;
                            }
                            Check(left&&right&&back,"Partial front trim or rear trim missing");
                        }
                    }
                    float expected=(8+2*extension)*(4+2*extension)+(4+2*extension)*3;
                    Near(area,expected,"Expanded roofs overlap or leave holes");
                }
            }finally{Object.DestroyImmediate(d);Object.DestroyImmediate(fascia);}
        }
        static void MonoOverhangRegression(Material material){
            var d=ScriptableObject.CreateInstance<WorkshopDesign>();
            try{
                d.width=10;d.depth=10;d.ManualRoofs=true;d.brick=d.plaster=d.cap=material;
                for(int x=2;x<8;x++)for(int y=2;y<8;y++)d.floors.Add(new WorkshopFloor{x=x,y=y});
                for(int i=2;i<8;i++){
                    d.walls.Add(new WorkshopWall{x=i,y=2});d.walls.Add(new WorkshopWall{x=i,y=8});
                    d.walls.Add(new WorkshopWall{x=2,y=i,vertical=true});d.walls.Add(new WorkshopWall{x=8,y=i,vertical=true});
                }
                var section=new WorkshopRoofSection{rect=new RectInt(2,2,6,6),type=WorkshopRoofType.MonoPitch,material=material};
                d.RoofSections.Add(section);section.detail.tileCourses=true;
                float edge=2-d.exteriorThickness*.5f;
                foreach(var direction in new[]{WorkshopRoofDirection.North,WorkshopRoofDirection.East,WorkshopRoofDirection.South,WorkshopRoofDirection.West})
                foreach(float pitch in new[]{20f,60f}){
                    section.direction=direction;section.pitch=pitch;
                    Vector2 Point(float distance){
                        float at=edge+distance;
                        switch(direction){
                            case WorkshopRoofDirection.North:return new Vector2(4.317f,at);
                            case WorkshopRoofDirection.South:return new Vector2(4.317f,10-at);
                            case WorkshopRoofDirection.East:return new Vector2(at,4.317f);
                            default:return new Vector2(10-at,4.317f);
                        }
                    }
                    float Sample(WorkshopGeometry.Part roof,Vector2 pt){
                        var vertices=roof.mesh.vertices;var indices=roof.mesh.GetTriangles(0);
                        float high=float.NegativeInfinity;
                        for(int i=0;i<indices.Length;i+=3){
                            var a=vertices[indices[i]];var b=vertices[indices[i+1]];var c=vertices[indices[i+2]];
                            Vector2 p0=a,p1=b,p2=c;
                            float Cross(Vector2 lhs,Vector2 rhs)=>lhs.x*rhs.y-lhs.y*rhs.x;
                            float denom=Cross(p1-p0,p2-p0);if(Mathf.Abs(denom)<1e-9f)continue;
                            float u=Cross(pt-p0,p2-p0)/denom,v=Cross(p1-p0,pt-p0)/denom;
                            if(u>=-1e-5f&&v>=-1e-5f&&u+v<=1.00001f)high=Mathf.Max(high,-(a.z+(b.z-a.z)*u+(c.z-a.z)*v));
                        }
                        return high;
                    }
                    section.detail.overhang=0;
                    float before;
                    using(var roof=WorkshopRoof.BuildSingle(d,0,section)){
                        MeshCheck(roof.mesh);before=Sample(roof,Point(.173f));
                        Check(before>d.wallHeight,"Mono-pitch clips wall face");
                    }
                    section.detail.overhang=.35f;
                    using(var roof=WorkshopRoof.BuildSingle(d,0,section)){
                        MeshCheck(roof.mesh);Near(Sample(roof,Point(.173f)),before,"Overhang moved existing tile courses");
                        Check(Sample(roof,Point(.001f))>=d.wallHeight+.02f,"Overhang penetrates outer wall");
                        Check(!float.IsInfinity(Sample(roof,Point(-.30f))),"Overhang tiles stop short");
                    }
                }
                section.detail.tileCourses=false;section.detail.separateOverhang=true;
                section.detail.sideOverhang=new Vector4(.1f,.2f,.3f,.4f);
                using(var roof=WorkshopRoof.BuildSingle(d,0,section)){
                    MeshCheck(roof.mesh);var bounds=roof.mesh.bounds;
                    Near(bounds.min.x,edge-.4f,"West overhang");Near(bounds.max.x,10-edge+.2f,"East overhang");
                    Near(bounds.min.y,edge-.1f,"South overhang");Near(bounds.max.y,10-edge+.3f,"North overhang");
                }
            }finally{Object.DestroyImmediate(d);}
        }
        static void GableAndPipeRegression(Material material,Material gutter){
            var d=ScriptableObject.CreateInstance<WorkshopDesign>();
            try{
                d.width=8;d.depth=8;d.brick=d.plaster=d.cap=d.floor=material;
                for(int x=2;x<6;x++)for(int y=2;y<6;y++)d.floors.Add(new WorkshopFloor{x=x,y=y});
                for(int i=2;i<6;i++){
                    d.walls.Add(new WorkshopWall{x=i,y=2});d.walls.Add(new WorkshopWall{x=i,y=6});
                    d.walls.Add(new WorkshopWall{x=2,y=i,vertical=true});d.walls.Add(new WorkshopWall{x=6,y=i,vertical=true});
                }
                d.ManualRoofs=true;
                var section=new WorkshopRoofSection{rect=new RectInt(2,2,4,4),type=WorkshopRoofType.GabledTerrace,pitch=35,material=material};
                d.RoofSections.Add(section);
                foreach(var direction in new[]{WorkshopRoofDirection.North,WorkshopRoofDirection.East}){
                    section.direction=direction;
                    using(var roof=WorkshopRoof.BuildSingle(d,0,section)){
                        MeshCheck(roof.mesh);var points=roof.mesh.vertices;
                        foreach(var point in points)Check(point.z<=.001f,"Roof below origin");
                        bool eave=false;
                        foreach(int index in roof.mesh.GetTriangles(0)){
                            var point=points[index];float coordinate=direction==WorkshopRoofDirection.North?point.y:point.x;
                            if(coordinate<2-.01f){eave=true;Check(point.z<=-d.wallHeight+.001f,"Gable clips upper wall edge");}
                        }
                        Check(eave,"Roof eave did not extend over shell");
                    }
                }
                d.AddStorey();d.activeStorey=1;
                // Explicit upper footprint and exterior walls so the gutter has clearance.
                d.floors.Clear();d.walls.Clear();
                for(int x=2;x<6;x++)for(int y=2;y<6;y++)d.floors.Add(new WorkshopFloor{x=x,y=y});
                for(int i=2;i<6;i++){
                    d.walls.Add(new WorkshopWall{x=i,y=2});d.walls.Add(new WorkshopWall{x=i,y=6});
                    d.walls.Add(new WorkshopWall{x=2,y=i,vertical=true});d.walls.Add(new WorkshopWall{x=6,y=i,vertical=true});
                }
                var upper=new WorkshopRoofSection{rect=new RectInt(2,2,4,4),type=WorkshopRoofType.GabledTerrace,direction=WorkshopRoofDirection.North,material=material};
                upper.detail.gutter=true;upper.detail.downpipes=true;upper.detail.gutterMaterial=gutter;upper.detail.overhang=.15f;upper.detail.downpipeStoreys=0;
                using(var roof=WorkshopRoof.BuildSingle(d,1,upper)){
                    MeshCheck(roof.mesh);
                    Check(roof.mesh.bounds.max.z>d.wallHeight-.1f,"Upper downpipe does not reach ground");
                }
            }finally{Object.DestroyImmediate(d);}
        }
        [MenuItem("Aftermath/Checks/Procedural windows")]
        static void ProceduralWindows(){
            var material=new Material(Shader.Find("Universal Render Pipeline/Unlit")??Shader.Find("Unlit/Color"));
            try{ProceduralWindowRegression(material);Debug.Log("Procedural window regression passed.");}
            finally{Object.DestroyImmediate(material);}
        }
        static void StyleRegression(Material material){
            var design=ScriptableObject.CreateInstance<WorkshopDesign>();
            var style=ScriptableObject.CreateInstance<OpeningStyleAsset>();
            try{
                design.width=design.depth=8;design.wallHeight=WorkshopDesign.StandardStoreyHeight;
                style.width=1.8f;style.span=2;style.height=1.2f;style.sill=.9f;
                style.detail.windowFrame.verticalBars=3;
                style.frame=material;style.insert=material;
                var a=new WorkshopWall{kind=WallKind.Window};
                var b=new WorkshopWall{kind=WallKind.Window};
                Check(WorkshopWindow.StyleFit(design,style.Preset())==null,"Ordinary opening should fit");
                style.CopyTo(a);style.CopyTo(b);
                a.architecturalDetail.windowFrame.verticalBars=1;
                a.architecturalDetail.extension.bay=true;
                Check(b.architecturalDetail.windowFrame.verticalBars==3&&!b.architecturalDetail.extension.bay&&
                    style.detail.windowFrame.verticalBars==3&&!style.detail.extension.bay,"Opening instances share mutable data");
                Check(b.openingFrameMaterial==material&&b.openingInsertMaterial==material,"Lost style material references");
                style.door=true;style.sill=0;style.height=4.4f;style.width=4.6f;style.span=5;
                style.profile=WorkshopOpeningStyle.Shutter;
                Check(WorkshopWindow.StyleFit(design,style.Preset())!=null,"Too-tall shutter should be rejected");
                Near(style.height,4.4f,"Rejected style changed height");
                Check(style.Preset().style==WorkshopOpeningStyle.Shutter,"Lost shutter profile");
                design.AddStorey();
                design.activeStorey=0;
                Check(WorkshopWindow.StyleFit(design,style.Preset())==null,"Two-storey headroom should fit");
                design.activeStorey=1;
                Check(WorkshopWindow.StyleFit(design,style.Preset())!=null&&design.activeStorey==1,"Fit changed storey");
                style.width=float.NaN;
                Check(WorkshopWindow.StyleFit(design,style.Preset())!=null,"Non-finite style width");
            }finally{Object.DestroyImmediate(style);Object.DestroyImmediate(design);}
        }
        static void ProceduralWindowRegression(Material material){
            StyleRegression(material);
            var d=ScriptableObject.CreateInstance<WorkshopDesign>();
            GameObject imported=null;
            try{
                d.width=d.depth=4;d.brick=d.plaster=d.cap=d.frame=d.floor=d.glass=material;
                for(int x=0;x<4;x++){
                    d.walls.Add(new WorkshopWall{x=x,y=0});
                    d.walls.Add(new WorkshopWall{x=x,y=4});
                    for(int y=0;y<4;y++)d.floors.Add(new WorkshopFloor{x=x,y=y});
                }
                for(int y=0;y<4;y++){
                    d.walls.Add(new WorkshopWall{x=0,y=y,vertical=true});
                    d.walls.Add(new WorkshopWall{x=4,y=y,vertical=true});
                }
                // All four exterior directions, including the exact plain-wall
                // Legacy/zero-bars configuration that used to throw.
                foreach(var w in new[]{d.FindWall(1,0,false),d.FindWall(1,4,false),d.FindWall(0,1,true),d.FindWall(4,1,true)}){
                    var preset=new WorkshopOpenings.Preset("Regression window",.8f,1.2f,.8f,1);
                    WorkshopOpenings.Apply(d,w,WallKind.Window,preset);
                    w.architecturalDetail=new WorkshopOpeningDetail();
                    var f=w.architecturalDetail.windowFrame;
                    foreach(bool recessed in new[]{false,true}){
                        if(recessed)WorkshopGeometry.AssignFacade(d,w,new WorkshopFacade{enabled=true,recess=.05f,material=material});
                        else w.facade=null;
                        var topology=new WorkshopGeometry.ExteriorTopology(d,0);
                        Check(topology.Outside(w,out _),"Window fixture has no exterior normal");
                        Check((WorkshopGeometry.FacadeFor(d,w,topology)!=null)==recessed,"Recessed window fixture did not change facade state");
                        foreach(WindowFrameProfile profile in Enum.GetValues(typeof(WindowFrameProfile))){
                            f.profile=profile;
                            int baseFrames=0;
                            foreach(var bars in new[]{(0,0),(1,0),(0,2),(1,3)}){
                                f.verticalBars=bars.Item1;f.horizontalBars=bars.Item2;
                                using(var g=WorkshopGeometry.Build(d,material)){
                                    MeshCheck(g.shell.mesh);
                                    Check(g.inserts.Count==1&&g.customs.Count==0,"Procedural window lost its single glazing insert");
                                    MeshCheck(g.inserts[0].mesh);
                                    int count=g.picks.FindAll(t=>t.pick.wall==w&&t.pick.surface==WorkshopGeometry.Surface.Frame).Count;
                                    if(bars.Item1+bars.Item2==0){baseFrames=count;Check(baseFrames>0,"Missing outer frame");}
                                    else Check(count>baseFrames,"Glazing bars missing from shell");
                                }
                            }
                        }
                    }
                    w.facade=null;
                    // Imported windows bypass profile and glazing-bar generation.
                    if(imported==null)imported=GameObject.CreatePrimitive(PrimitiveType.Cube);
                    w.insertPrefab=imported;
                    using(var g=WorkshopGeometry.Build(d,material)){
                        Check(g.customs.Count==1&&g.customs[0].prefab==imported&&g.inserts.Count==0,"Imported window was replaced by a procedural insert");
                        Check(!g.picks.Exists(t=>t.pick.wall==w&&t.pick.surface==WorkshopGeometry.Surface.Frame&&!t.pick.imported),"Procedural frame added to imported window");
                    }
                    w.insertPrefab=null;
                    WorkshopOpenings.Clear(d,w);
                }
                // An unfinished interior wall does not have an exterior side.
                // Both orientations must safely fall back to the ordinary wall normal.
                foreach(bool vertical in new[]{false,true}){
                    var w=new WorkshopWall{x=2,y=2,vertical=vertical,exterior=false};
                    d.walls.Add(w);
                    var preset=new WorkshopOpenings.Preset("Interior window",.7f,1f,.8f,1);
                    WorkshopOpenings.Apply(d,w,WallKind.Window,preset);
                    w.architecturalDetail=new WorkshopOpeningDetail();
                    w.architecturalDetail.windowFrame.profile=WindowFrameProfile.BevelledTimber;
                    w.architecturalDetail.windowFrame.verticalBars=1;
                    Check(!new WorkshopGeometry.ExteriorTopology(d,0).Outside(w,out _),"Fallback fixture unexpectedly exterior");
                    using(var g=WorkshopGeometry.Build(d,material)){
                        MeshCheck(g.shell.mesh);Check(g.inserts.Count==1,"Fallback window lost glazing");
                    }
                    d.walls.Remove(w);
                }
            }finally{if(imported!=null)Object.DestroyImmediate(imported);Object.DestroyImmediate(d);}
        }
        [MenuItem("Aftermath/Checks/Catalogue hotfixes")]
        internal static void CatalogueHotfixes(){
            var fresh=new WorkshopFacade();
            Check(fresh.leftBorder==0&&fresh.rightBorder==0&&fresh.bottomBorder==0&&fresh.topBorder==0,"New borders");
            var saved=new WorkshopFacade{enabled=true,leftBorder=.1f,rightBorder=.2f};
            Check(saved.Copy().leftBorder==.1f&&saved.Copy().rightBorder==.2f,"Saved borders");
            foreach(float pitch in new[]{5f,22f,45f,60f})foreach(float lip in new[]{0f,.005f,.06f}){
                float slope=Mathf.Tan(pitch*Mathf.Deg2Rad),step=.32f*slope/Mathf.Sqrt(1+slope*slope);
                Near(WorkshopRoof.CourseLift(0,step,lip),0,"Course start");
                Near(WorkshopRoof.CourseLift(step*.07f,step,lip),lip,"Course peak");
                var plane=new WorkshopRoof.Plane2(slope,0,0);
                foreach(float t in WorkshopRoof.HipStations(Vector2.zero,Vector2.right,plane,step))
                    Check(t>=0&&t<=1,"Hip station");
            }
            foreach(string name in new[]{"Terraced House Standard","Terraced House Thin","Interwar bay-front semi"}){
                var source=AssetDatabase.LoadAssetAtPath<WorkshopDesign>(WorkshopAssets.Root+"/Designs/"+name+".asset");
                Check(source,"Missing "+name);
                var d=Object.Instantiate(source);
                try{
                    for(int level=0;level<d.StoreyCount;level++){
                        d.activeStorey=level;
                        var topology=new WorkshopGeometry.ExteriorTopology(d,level);
                        foreach(var w in d.walls)if(w.partyWall&&topology.FinishOutside(w,out var normal)){
                            var run=WorkshopGeometry.FacadeRun(d,w,topology);
                            Check(run.Contains(w),"Exposed party run");
                            foreach(var edge in run)WorkshopGeometry.AssignFacade(d,edge,new WorkshopFacade{enabled=true});
                            Check(w.partyWall,"Structural party flag changed");
                        }
                        using(var geo=WorkshopGeometry.Build(d,d.brick))MeshCheck(geo.shell.mesh);
                    }
                }finally{Object.DestroyImmediate(d);}
            }
            var pair=ScriptableObject.CreateInstance<WorkshopDesign>();
            try{
                pair.width=pair.depth=6;
                for(int i=1;i<5;i++){
                    pair.walls.Add(new WorkshopWall{x=i,y=1});
                    pair.walls.Add(new WorkshopWall{x=i,y=5});
                    pair.walls.Add(new WorkshopWall{x=1,y=i,vertical=true,partyWall=true});
                    pair.walls.Add(new WorkshopWall{x=5,y=i,vertical=true,partyWall=true});
                }
                var shared=new WorkshopWall{x=3,y=2,vertical=true,partyWall=true};
                pair.walls.Add(shared);
                var topology=new WorkshopGeometry.ExteriorTopology(pair,0);
                var end=pair.FindWall(1,2,true);
                Check(topology.FinishOutside(end,out var n)&&n==Vector3.left,"End terrace face");
                Check(!topology.FinishOutside(shared,out _),"Connected party face must remain hidden");
                // Both handed corners, with either leg classified as a party wall.
                foreach(bool partyOnSide in new[]{false,true}){
                    foreach(var w in pair.walls){
                        if(w==shared)continue;
                        w.partyWall=w.vertical==partyOnSide;
                        w.facade=new WorkshopFacade{enabled=true,recess=w.partyWall?.035f:.05f,
                            material=pair.plaster};
                    }
                    using(var geo=WorkshopGeometry.Build(pair,pair.brick)){
                        foreach(float x in new[]{.98f,5.02f}){
                            Check(geo.Raycast(new Ray(new Vector3(x,0,-1.2f),Vector3.up),out var hit)&&
                                hit.surface==WorkshopGeometry.Surface.Facade,"Mixed corner has exposed masonry");
                            Check(geo.Raycast(new Ray(new Vector3(x,6,-1.2f),Vector3.down),out hit)&&
                                hit.surface==WorkshopGeometry.Surface.Facade,"Reverse mixed corner has exposed masonry");
                        }
                        MeshCheck(geo.shell.mesh);
                    }
                    Check(shared.partyWall,"Shared structure changed");
                }

            }finally{Object.DestroyImmediate(pair);}
            Debug.Log("Catalogue hotfix checks passed.");
        }
        [MenuItem("Aftermath/Checks/Catalogue polish")]
        internal static void CataloguePolish(){
            var extent=WorkshopWindow.PaintExtent(5,7,3,4);
            Check(extent.width==3&&extent.height==4&&extent.Contains(new Vector2Int(5,7)),"Reverse rectangle");
            var fresh=new WorkshopFacade();
            Check(fresh.leftBorder==0&&fresh.rightBorder==0&&fresh.topBorder==0&&fresh.bottomBorder==0,"New façade borders");
            foreach(float degrees in new[]{25f,53.8f,85f,90f}){
                var a=Vector2.right;var b=(Vector2)(Quaternion.Euler(0,0,degrees)*Vector3.right);
                foreach(float distance in new[]{0f,.012f,.108f,.12f}){
                    var v=WorkshopRoof.GutterOffset(a,b,.09f+distance,distance);
                    Near(Vector2.Dot(v,a),.09f+distance,"Main gutter mitre");
                    Near(Vector2.Dot(v,b),distance,"Bay gutter mitre");
                }
            }
            foreach(string name in new[]{"Terraced House Standard","Terraced House Thin","Interwar bay-front semi"}){
                var source=AssetDatabase.LoadAssetAtPath<WorkshopDesign>(WorkshopAssets.Root+"/Designs/"+name+".asset");
                Check(source,"Missing catalogue fixture "+name);
                var d=Object.Instantiate(source);
                try{
                    d.activeStorey=0;
                    if(name.StartsWith("Interwar")){
                        var bays=WorkshopGeometry.BayRuns(d,out var issue);
                        Check(issue==null&&bays.Count>0,issue??"R03 missing bay");
                        var leader=bays[0].wall;
                        var run=WorkshopGeometry.FacadeRun(d,leader,new WorkshopGeometry.ExteriorTopology(d,0));
                        Check(run.Contains(leader),"Bay excluded from façade run");
                        var treatment=new WorkshopFacade{enabled=true,recess=.05f,material=d.plaster};
                        foreach(var piece in run)WorkshopGeometry.AssignFacade(d,piece,treatment);
                        var retained=WorkshopGeometry.BayRuns(d,out var problem);
                        Check(problem==null&&retained.Count==bays.Count&&retained[0].wall==leader,"Façade removed bay");
                        Near(retained[0].l,bays[0].l,"Moved left cut");Near(retained[0].r,bays[0].r,"Moved right cut");
                        var detail=leader.architecturalDetail;
                        var opt=detail.extension;
                        opt.sideBars=0;opt.hangingTiles=true;opt.sillThickness=.09f;opt.sillProjection=.15f;
                        detail.windowFrame.verticalBars=2;detail.windowFrame.horizontalBars=1;
                        var copy=detail.Copy();copy.extension.sideBars=3;
                        Check(opt.sideBars==0&&copy.extension.hangingTiles,"Bay style alias");
                    }
                    for(int level=0;level<d.StoreyCount;level++){
                        d.activeStorey=level;
                        using(var geo=WorkshopGeometry.Build(d,d.brick)){
                            MeshCheck(geo.shell.mesh);
                            if(name.StartsWith("Interwar"))Check(Array.Exists(geo.shell.mesh.colors32,c=>c.a==57),"Hanging tile shading");
                        }
                        using(var part=WorkshopRoof.Build(d,level))if(part?.mesh&&part.mesh.vertexCount>0)MeshCheck(part.mesh);
                    }
                }finally{Object.DestroyImmediate(d);}
            }
            BritishArchitecture();
            Debug.Log("Catalogue polish checks passed.");
        }
        [MenuItem("Aftermath/Checks/Catalogue V1.3 bay coverage")]
        static void CatalogueBayCoverage(){
            var source=AssetDatabase.LoadAssetAtPath<WorkshopDesign>(WorkshopAssets.Root+"/Designs/Interwar bay-front semi.asset");
            Check(source,"Missing R03 semi");
            var d=Object.Instantiate(source);
            try{
                d.activeStorey=0;
                var bays=WorkshopGeometry.BayRuns(d,out var issue);
                Check(issue==null&&bays.Count>0,issue??"R03 bay missing");
                var opt=bays[0].wall.architecturalDetail.extension;
                opt.twoStoreys=true;opt.integratedRoof=false;
                bool Hit(Vector3[] verts,int[] tris,Vector2 p,out float distance){
                    var ray=new Ray(new Vector3(p.x,p.y,-30),Vector3.forward);
                    distance=float.PositiveInfinity;
                    for(int i=0;i<tris.Length;i+=3){
                        var tri=new WorkshopGeometry.Triangle{a=verts[tris[i]],b=verts[tris[i+1]],c=verts[tris[i+2]]};
                        if(tri.Hit(ray,out float t))distance=Mathf.Min(distance,t);
                    }
                    return !float.IsInfinity(distance);
                }
                using(var original=WorkshopRoof.Build(d,1)){
                    var originalVerts=original.mesh.vertices;var originalTris=original.mesh.triangles;
                    opt.integratedRoof=true;
                    foreach(BayRoofProfile profile in System.Enum.GetValues(typeof(BayRoofProfile)))
                    foreach(bool follow in new[]{false,true})
                    foreach(BayValleyTreatment treatment in System.Enum.GetValues(typeof(BayValleyTreatment))){
                        opt.roofProfile=profile;opt.followMainRoofCourses=follow;opt.valleyTreatment=treatment;
                        bays=WorkshopGeometry.BayRuns(d,out issue);
                        Check(issue==null&&bays.Count>0&&bays[0].roofJoin!=null,issue??"R03 join missing");
                        var box=bays[0].roofJoin.patchBounds;
                        box=Rect.MinMaxRect(box.xMin-.1f,box.yMin-.1f,box.xMax+.1f,box.yMax+.1f);
                        using(var roof=WorkshopRoof.Build(d,1)){
                            MeshCheck(roof.mesh);
                            var verts=roof.mesh.vertices;var tris=roof.mesh.triangles;
                            int checkedPoints=0;
                            for(float x=.137f;x<d.width;x+=.25f)for(float y=.137f;y<d.depth;y+=.25f){
                                var p=new Vector2(x,y);
                                bool before=Hit(originalVerts,originalTris,p,out float a),after=Hit(verts,tris,p,out float c);
                                if(box.Contains(p)){
                                    if(!before)continue;
                                    var join=bays[0].roofJoin;
                                    float mainHeight=30-a-d.wallHeight-.025f;
                                    bool nearBay=join.Height(p)>=-.0001f&&(!join.front.HasValue||join.front.Value.At(p)>=0)&&
                                        join.Height(p)+.36f>=mainHeight;
                                    if(nearBay)continue;
                                }
                                Check(before==after,"Main roof coverage changed away from bay");
                                if(before){Near(a,c,"Main roof height changed away from bay");checkedPoints++;}
                            }
                            Check(checkedPoints>0,"No unaffected roof samples");
                        }
                    }
                }
                Debug.Log("Catalogue V1.3 bay coverage passed.");
            }finally{Object.DestroyImmediate(d);}
        }
        [MenuItem("Aftermath/Checks/Catalogue V1.2 publish and mirror")]
        static void CataloguePublishMirror(){
            var source=AssetDatabase.LoadAssetAtPath<WorkshopDesign>(WorkshopAssets.Root+"/Designs/Interwar bay-front semi.asset");
            Check(source,"Missing semi-detached fixture");
            string name="__Catalogue12_"+Guid.NewGuid().ToString("N");
            string folder=WorkshopAssets.Root+"/"+name;
            string guid=AssetDatabase.CreateFolder(WorkshopAssets.Root,name);
            Check(!string.IsNullOrEmpty(guid),"Could not create temporary test folder");
            GameObject left=null,right=null;
            try{
                var d=Object.Instantiate(source);
                d.hideFlags=HideFlags.None;d.worldTemplate=null;d.lastBakedPrefab=null;
                string designPath=folder+"/Design.asset";
                AssetDatabase.CreateAsset(d,designPath);
                var template=ScriptableObject.CreateInstance<Aftermath.Buildings.BuildingTemplate>();
                AssetDatabase.CreateAsset(template,folder+"/Template.asset");
                d.worldTemplate=template;d.activeStorey=0;
                var topology=new WorkshopGeometry.ExteriorTopology(d,0);
                foreach(var w in d.walls)if(topology.FinishOutside(w,out _))
                    w.facade=new WorkshopFacade{enabled=true,recess=w.partyWall?.035f:.05f,material=d.plaster};
                var bays=WorkshopGeometry.BayRuns(d,out var issue);
                if(bays.Count>0){
                    var opt=bays[0].wall.architecturalDetail.extension;
                    opt.followMainRoofCourses=true;opt.roofProfile=BayRoofProfile.Gabled;opt.valleyTreatment=BayValleyTreatment.Valley;
                }
                EditorUtility.SetDirty(d);AssetDatabase.SaveAssets();
                AssetDatabase.ImportAsset(designPath,ImportAssetOptions.ForceUpdate|ImportAssetOptions.ForceSynchronousImport);
                d=AssetDatabase.LoadAssetAtPath<WorkshopDesign>(designPath);
                var prefab=WorkshopAssets.Bake(d,false,folder,p=>WorkshopWorldLibrary.Publish(d,p));
                Check(prefab&&d.worldTemplate&&d.worldTemplate.visualPrefab==prefab,"Published prefab binding missing");
                left=PrefabUtility.InstantiatePrefab(prefab) as GameObject;
                right=PrefabUtility.InstantiatePrefab(prefab) as GameObject;
                Check(left&&right,"Published prefab could not be instantiated");
                right.transform.localScale=new Vector3(-1,1,1);
                right.transform.position=new Vector3(2*d.width,0,0);
                foreach(var filter in left.GetComponentsInChildren<MeshFilter>(true))if(filter.sharedMesh)MeshCheck(filter.sharedMesh);
                foreach(var filter in right.GetComponentsInChildren<MeshFilter>(true))if(filter.sharedMesh)MeshCheck(filter.sharedMesh);
                var join=new Vector3(d.width,0,0);
                Near(right.transform.TransformPoint(join).x,join.x,"Mirrored plot join");
                Debug.Log("Catalogue V1.2 temporary publish and mirror check passed.");
            }finally{
                if(left)Object.DestroyImmediate(left);
                if(right)Object.DestroyImmediate(right);
                AssetDatabase.DeleteAsset(folder);
            }
        }
        [MenuItem("Aftermath/Checks/British architecture")]
        static void BritishArchitecture(){
            var d=ScriptableObject.CreateInstance<WorkshopDesign>();
            var wall=new Material(Shader.Find("Universal Render Pipeline/Unlit")??Shader.Find("Unlit/Color"));
            var trim=new Material(wall);
            try{
                d.width=9;d.depth=8;d.brick=d.plaster=d.floor=d.frame=d.cap=d.glass=d.door=d.roofMaterial=wall;
                d.RoofWallMaterial=wall;
                for(int x=0;x<9;x++){
                    d.walls.Add(new WorkshopWall{x=x,y=1});d.walls.Add(new WorkshopWall{x=x,y=7});
                    for(int y=1;y<7;y++)d.floors.Add(new WorkshopFloor{x=x,y=y});
                }
                for(int y=1;y<7;y++){
                    d.walls.Add(new WorkshopWall{x=0,y=y,vertical=true});
                    d.walls.Add(new WorkshopWall{x=9,y=y,vertical=true,partyWall=true});
                }
                var upper=d.AddStorey();
                foreach(var w in d.walls)upper.walls.Add(new WorkshopWall{x=w.x,y=w.y,vertical=w.vertical,partyWall=w.partyWall});
                WorkshopWall Bay(int x){
                    var w=d.FindWall(x,1,false);var preset=WorkshopOpenings.Windows[0];
                    preset.width=1.8f;preset.span=2;preset.sill=.8f;preset.height=1.3f;preset.alignment=0;
                    WorkshopOpenings.Apply(d,w,WallKind.Window,preset);
                    w.architecturalDetail=new WorkshopOpeningDetail{extension=new OpeningExtension{bay=true,glass=trim}};
                    return w;
                }
                var first=Bay(1);first.architecturalDetail.extension.twoStoreys=true;
                var opt=first.architecturalDetail.extension;
                Check(WorkshopGeometry.BayEligibility(d,first,opt)==null,"Valid bay toggle rejected");
                // Probe must not mutate the persisted settings or remove the insert.
                var model=new GameObject("Imported window test");
                try{
                    first.insertPrefab=model;
                    Check(WorkshopGeometry.BayEligibility(d,first,opt)?.Contains("Imported")==true&&first.insertPrefab==model,"Imported window silently converted");
                }finally{first.insertPrefab=null;Object.DestroyImmediate(model);}
                float originalDepth=opt.depth;opt.depth=2;
                Check(WorkshopGeometry.BayEligibility(d,first,opt)!=null,"Excess projection accepted");
                Check(WorkshopOpenings.Validate(d)!=null&&WorkshopOpenings.Validate(d,true)==null,"Preview-only bay fallback bypasses wrong validation");
                using(var fallback=WorkshopGeometry.Build(d,wall)){
                    MeshCheck(fallback.shell.mesh);
                    Check(fallback.inserts.Count==1,"Invalid bay did not restore ordinary window");
                }
                opt.depth=originalDepth;
                var frameSettings=first.architecturalDetail.windowFrame;
                foreach(WindowFrameProfile profile in System.Enum.GetValues(typeof(WindowFrameProfile)))
                foreach(float angle in new[]{30f,55f,75f})
                foreach(int count in new[]{0,1,3}){
                    frameSettings.profile=profile;frameSettings.width=count==1?.025f:.05f;
                    frameSettings.barWidth=count==3?.012f:.025f;
                    frameSettings.horizontalBars=count;frameSettings.verticalBars=count;
                    opt.angle=angle;opt.sideBars=count==1?0:count;
                    using(var sample=WorkshopGeometry.Build(d,wall))MeshCheck(sample.shell.mesh);
                }
                opt.angle=55;opt.sideBars=-1;
                first.architecturalDetail.windowFrame=new WindowFrameSettings();
                var upperEdge=upper.walls.Find(w=>w.x==first.x&&w.y==first.y&&!w.vertical);
                upperEdge.exterior=false;
                Check(WorkshopGeometry.BayEligibility(d,first,opt)!=null,"Unsupported two-storey bay accepted");
                upperEdge.exterior=true;
                var occupied=new WorkshopFloor{x=first.x,y=0};
                d.floors.Add(occupied);
                Check(WorkshopGeometry.BayEligibility(d,first,opt)!=null,"Occupied exterior cell accepted");
                d.floors.Remove(occupied);
                // Actual supported roof intersection, with exact changing
                // rear cuts as the host roof pitch changes.
                upper.roofType=WorkshopRoofType.GabledTerrace;
                upper.roofDirection=WorkshopRoofDirection.North;
                upper.roofEnabled=true;
                opt.integratedRoof=true;opt.pitch=16;opt.tileCourses=true;
                float lastReach=float.PositiveInfinity;
                foreach(float pitch in new[]{35f,45f,55f}){
                    upper.roofPitch=pitch;
                    var runs=WorkshopGeometry.BayRuns(d,out var issue);
                    Check(issue==null&&runs.Count==1&&runs[0].roofJoin!=null,issue??"Integrated bay join missing");
                    var join=runs[0].roofJoin;
                    float reach=0;
                    foreach(var point in join.domain){
                        Check(join.Height(point)>=join.main.At(point)-.0002f,"Bay cut below main slope");
                        reach=Mathf.Max(reach,point.y);
                    }
                    Check(reach<lastReach,"Bay join failed to adjust to host pitch");
                    lastReach=reach;
                    using(var roof=WorkshopRoof.Build(d,1)){
                        MeshCheck(roof.mesh);
                        Check(roof.mesh.bounds.min.y<.65f,"Integrated bay roof not emitted");
                    }
                }
                foreach(float pitch in new[]{35f,45f,55f})
                foreach(float angle in new[]{30f,55f,75f})
                foreach(float depth in new[]{.4f,.65f,.8f})
                foreach(float lip in new[]{0f,.012f,.06f}){
                    upper.roofPitch=pitch;opt.angle=angle;opt.courseLip=lip;opt.depth=depth;
                    using(var sample=WorkshopRoof.Build(d,1))MeshCheck(sample.mesh);
                }
                // Compare the actual raised surfaces, including the seam on both
                // sides of the inheritance switch. Exercise different opening widths.
                float originalWidth=first.openingWidth;
                upper.roofDetail.tileCourses=true;
                upper.roofDetail.courseLip=.045f;
                foreach(float width in new[]{1.4f,1.8f})
                foreach(float pitch in new[]{35f,50f})
                foreach(float angle in new[]{30f,55f,75f})
                foreach(float lip in new[]{0f,.012f,.06f})
                foreach(bool follow in new[]{false,true}){
                    first.openingWidth=width;upper.roofPitch=pitch;
                    opt.angle=angle;opt.courseLip=lip;opt.followMainRoofCourses=follow;
                    var runs=WorkshopGeometry.BayRuns(d,out var issue);
                    Check(issue==null&&runs.Count==1&&runs[0].roofJoin!=null,issue??"Course join missing");
                    var join=runs[0].roofJoin;bool seam=false;
                    Check(join.patches.Count>0&&join.flashing.Count>0,"Missing bay or lead surface");
                    foreach(var patch in join.patches)foreach(var p in patch.polygon){
                        float difference=patch.surface.At(p)-patch.mainSurface.At(p);
                        Check(difference>=-.0003f,"Bay surface below main");
                        if(Mathf.Abs(difference)<.0003f)seam=true;
                    }
                    Check(seam,"Raised roof seam missing");
                }
                foreach(BayRoofProfile profile in System.Enum.GetValues(typeof(BayRoofProfile)))
                foreach(BayValleyTreatment treatment in System.Enum.GetValues(typeof(BayValleyTreatment)))
                foreach(bool follow in new[]{false,true})
                foreach(float lip in new[]{0f,.06f}){
                    opt.roofProfile=profile;opt.valleyTreatment=treatment;opt.followMainRoofCourses=follow;
                    opt.angle=55;opt.depth=originalDepth;opt.courseLip=lip;opt.pitch=16;
                    upper.roofPitch=45;upper.roofDetail.tileCourses=true;upper.roofDetail.courseLip=lip;
                    var runs=WorkshopGeometry.BayRuns(d,out var issue);
                    Check(issue==null&&runs.Count==1&&runs[0].roofJoin!=null,issue??"Bay profile join missing");
                    var join=runs[0].roofJoin;
                    Check(join.planes.Length==(profile==BayRoofProfile.Gabled?2:3),"Bay slope count");
                    Check(join.patches.Count>0,"Bay roof has no surface");
                    Check((join.flashing.Count>0)==(treatment!=BayValleyTreatment.None),"Junction treatment");
                    // A distant point on the main slope must never be removed.
                    for(int x=0;x<=d.width;x++)for(int y=0;y<=d.depth;y++){
                        var p=new Vector2(x,y);float height=join.main.At(p);
                        foreach(var cut in join.cuts){
                            bool inside=true;foreach(var edge in cut.limits)if(edge.At(p)<0){inside=false;break;}
                            if(inside&&cut.surface.At(p)+cut.clearance>=height)
                                Check(join.Height(p)+lip+.3f>=height,"Cut outside bay intersection");
                        }
                    }
                    using(var roof=WorkshopRoof.Build(d,1))MeshCheck(roof.mesh);
                }
                opt.roofProfile=BayRoofProfile.Hipped;opt.valleyTreatment=BayValleyTreatment.Flashing;
                opt.followMainRoofCourses=false;
                first.openingWidth=originalWidth;
                opt.angle=55;opt.courseLip=.012f;opt.depth=originalDepth;
                // Serialize a temporary copy and regenerate both meshes.
                var reopened=Object.Instantiate(d);
                try{
                    EditorJsonUtility.FromJsonOverwrite(EditorJsonUtility.ToJson(d),reopened);
                    using(var roof=WorkshopRoof.Build(reopened,1))MeshCheck(roof.mesh);
                    reopened.activeStorey=0;
                    using(var shell=WorkshopGeometry.Build(reopened,wall))MeshCheck(shell.shell.mesh);
                }finally{Object.DestroyImmediate(reopened);}
                opt.followMainRoofCourses=false;
                upper.roofPitch=10;
                Check(WorkshopOpenings.Validate(d)!=null&&WorkshopOpenings.Validate(d,true)==null,"Unsupported join was not reported");
                d.activeStorey=1;
                using(var fallback=WorkshopGeometry.Build(d,wall))MeshCheck(fallback.shell.mesh);
                d.activeStorey=0;opt.integratedRoof=false;opt.tileCourses=false;upper.roofPitch=35;
                // Four physical hip ends in clockwise order, including road alignment.
                var orientation=WorkshopRoofDirection.North;bool high=false;
                var expectedEnds=new[]{3,0,1,2,3};
                for(int i=0;i<expectedEnds.Length;i++){
                    bool ns=WorkshopRoof.RidgeRunsNorthSouth(orientation,d.roadFrontage);
                    Check((ns?(high?0:2):(high?1:3))==expectedEnds[i],"Single hip orientation did not rotate");
                    orientation=WorkshopRoof.RotateSingleHip(orientation,d.roadFrontage,ref high);
                }
                foreach(int level in new[]{0,1}){
                    d.activeStorey=level;
                    var bays=WorkshopGeometry.BayRuns(d,out string error);
                    Check(error==null&&bays.Count==1&&bays[0].cells.Count==2,error??"Incorrect bay footprint");
                    using(var result=WorkshopGeometry.Build(d,wall)){
                        MeshCheck(result.shell.mesh);
                        Check(Array.IndexOf(result.shell.materials,trim)>=0,"Bay glazing missing");
                        Check(result.shell.mesh.bounds.min.y>=0,"Bay extends beyond plot");
                    }
                }
                d.RoofType=WorkshopRoofType.SingleHip;d.RoofDirection=WorkshopRoofDirection.North;
                d.RoofWallMaterial=wall;d.roofMaterial=wall;
                d.RoofDetail=new WorkshopRoofDetail{ridge=true,gutter=true,downpipes=true,tileCourses=true};
                d.RoofDetail.stacks.Add(new RoofStack{center=new Vector2(5,4),clay=trim});
                foreach(var tile in new[]{RidgeTileProfile.Angled,RidgeTileProfile.HalfRound})foreach(bool overlap in new[]{false,true}){
                    d.RoofDetail.ridgeProfile=tile;d.RoofDetail.ridgeTiles=overlap;
                    using(var test=WorkshopRoof.Build(d,1)){
                        MeshCheck(test.mesh);
                        Near(test.mesh.bounds.max.x,d.width,"Ridge profile crosses mirrored party wall");
                    }
                }
                using(var roof=WorkshopRoof.Build(d,1)){
                    MeshCheck(roof.mesh);Check(Array.IndexOf(roof.materials,trim)>=0,"Ridge pots missing");
                    Near(roof.mesh.bounds.max.x,d.width,"Party end misses mirrored join");
                }
                var copy=d.RoofDetail.Copy();copy.stacks[0].center=new Vector2(4,3);copy.pipeOffsets.Add(.65f);
                Check(d.RoofDetail.stacks[0].center.x==5&&d.RoofDetail.pipeOffsets.Count==0,"Roof copy aliases source");
                d.RoofDetail=copy;
                using(var roof=WorkshopRoof.Build(d,1))MeshCheck(roof.mesh);
                d.activeStorey=0;first.architecturalDetail.extension.twoStoreys=false;
                var second=Bay(6);second.architecturalDetail.extension.flat=true;
                var door=d.FindWall(4,1,false);door.kind=WallKind.Door;
                door.architecturalDetail=new WorkshopOpeningDetail();
                foreach(CanopyBrace brace in Enum.GetValues(typeof(CanopyBrace)))
                foreach(var profile in new[]{PorchProfile.Gabled,PorchProfile.Slab,PorchProfile.Bracketed,PorchProfile.MonoPitch})foreach(bool courses in new[]{false,true}){
                    door.architecturalDetail.extension.brace=brace;
                    door.architecturalDetail.extension.tileCourses=courses;
                    door.architecturalDetail.extension.brackets=true;
                    door.architecturalDetail.extension.flashing=trim;
                    door.architecturalDetail.extension.porch=profile;
                    using(var result=WorkshopGeometry.Build(d,wall)){
                        MeshCheck(result.shell.mesh);
                        Check(result.inserts.Count==1,"Door leaf lost or flat bay insert retained");
                    }
                }
                var sillMaterial=new Material(wall);
                try{
                    opt.sill=sillMaterial;
                    foreach(float angle in new[]{25f,55f,85f})foreach(float projection in new[]{.18f,.65f}){
                        opt.angle=angle;opt.depth=projection;
                        using(var result=WorkshopGeometry.Build(d,wall)){
                            MeshCheck(result.shell.mesh);
                            int sub=Array.IndexOf(result.shell.materials,sillMaterial);
                            Check(sub>=0&&result.shell.mesh.GetTriangles(sub).Length==84,"Sill contour has missing faces or internal caps");
                        }
                    }
                }finally{opt.sill=null;Object.DestroyImmediate(sillMaterial);}
                // Ordinary glazing keeps a single insert as the pane count changes.
                var original=first.architecturalDetail.windowFrame;
                opt.bay=false;
                foreach(var profile in new[]{WindowFrameProfile.BevelledTimber,WindowFrameProfile.SteppedUPVC,WindowFrameProfile.Minimal}){
                    original.profile=profile;original.verticalBars=1;
                    foreach(int horizontal in new[]{1,2,3}){
                        original.horizontalBars=horizontal;original.horizontalOffset=.2f;original.horizontalBarIndex=horizontal-1;
                        using(var result=WorkshopGeometry.Build(d,wall)){
                            MeshCheck(result.shell.mesh);
                            Check(result.inserts.Count==2,"Procedural glazing bars created extra inserts or removed window");
                        }
                    }
                }
                opt.bay=true;opt.masonryUVScale=new Vector2(2,3);opt.bandUVOffset=new Vector2(.2f,.4f);
                using(var result=WorkshopGeometry.Build(d,wall))MeshCheck(result.shell.mesh);
                var clone=Object.Instantiate(d);
                try{
                    var clonedWall=clone.FindWall(1,1,false);
                    Check(clonedWall.architecturalDetail.windowFrame.horizontalBars==3&&
                        clonedWall.architecturalDetail.windowFrame.profile==WindowFrameProfile.Minimal,"Window frame settings lost in clone");
                    var saved=clonedWall.architecturalDetail.extension;
                    Check(saved.masonryUVScale==new Vector2(2,3)&&saved.bandUVOffset==new Vector2(.2f,.4f),"Local bay UV settings lost");
                    Check(saved.bay&&saved.glass==trim&&clone.upperStoreys[0].roofDetail.stacks[0].clay==trim,"Architecture settings lost in clone");
                }finally{Object.DestroyImmediate(clone);}
                WorkshopOpenings.Clear(d,second);
                Check(second.kind==WallKind.Solid&&second.architecturalDetail==null,"Bay survived erase");
                SuitePolishProjectionRegression(wall,trim);
                ProceduralWindowRegression(wall);
                Debug.Log("British architecture mesh checks passed.");
            }finally{Object.DestroyImmediate(d);Object.DestroyImmediate(wall);Object.DestroyImmediate(trim);}
        }
        static void SuitePolishProjectionRegression(Material wallMaterial,Material trim){
            var d=ScriptableObject.CreateInstance<WorkshopDesign>();
            try{
                d.width=4;d.depth=4;d.brick=d.plaster=d.cap=d.floor=d.frame=d.door=d.glass=wallMaterial;
                for(int x=0;x<4;x++)for(int y=0;y<4;y++)d.floors.Add(new WorkshopFloor{x=x,y=y});
                for(int x=0;x<4;x++){d.walls.Add(new WorkshopWall{x=x,y=0});d.walls.Add(new WorkshopWall{x=x,y=4});}
                for(int y=0;y<4;y++){
                    d.walls.Add(new WorkshopWall{x=0,y=y,vertical=true,partyWall=true});
                    d.walls.Add(new WorkshopWall{x=4,y=y,vertical=true,partyWall=true});
                }
                var opening=d.FindWall(1,0,false);opening.kind=WallKind.Window;
                int floors=d.floors.Count,walls=d.walls.Count;
                using(var baseline=WorkshopGeometry.Build(d,wallMaterial)){
                    var structural=baseline.shell.mesh.vertices;
                    var baseUV=baseline.shell.mesh.uv;
                    float face=baseline.shell.mesh.bounds.min.y;
                    Near(face,WorkshopGeometry.BoundaryClearance,"Structural face not fitted");
                    void Verify(float projection,string label){
                        using(var result=WorkshopGeometry.Build(d,wallMaterial)){
                            MeshCheck(result.shell.mesh);
                            int slot=Array.IndexOf(result.shell.materials,trim);
                            Check(slot>=0,label+" missing");
                            var vertices=result.shell.mesh.vertices;var uv=result.shell.mesh.uv;
                            float outer=float.PositiveInfinity,inner=float.NegativeInfinity;
                            foreach(int i in result.shell.mesh.GetTriangles(slot))if(vertices[i].y<.5f){
                                outer=Mathf.Min(outer,vertices[i].y);inner=Mathf.Max(inner,vertices[i].y);
                            }
                            Near(face-outer,projection,label+" projection from fitted face");
                            Near(inner,face,label+" detached from fitted wall");
                            for(int i=0;i<structural.Length;i++){
                                Check(vertices[i]==structural[i],label+" changed structural mesh");
                                Check(uv[i]==baseUV[i],label+" changed structural UV");
                            }
                            Check(result.picks.Count==baseline.picks.Count,label+" changed logical picking");
                            Check(d.floors.Count==floors&&d.walls.Count==walls,label+" changed ownership inputs");
                        }
                    }
                    foreach(float projection in new[]{.03f,.15f}){
                        foreach(string type in new[]{"sill","lintel","surround"}){
                            opening.architecturalDetail=new WorkshopOpeningDetail();
                            var detail=type=="sill"?opening.architecturalDetail.sill:type=="lintel"?opening.architecturalDetail.lintel:opening.architecturalDetail.surround;
                            detail.profile=WorkshopOpeningTrimProfile.Square;detail.projection=projection;detail.material=trim;
                            Verify(projection,type);
                            if(type=="sill"){
                                using(var before=WorkshopGeometry.Build(d,wallMaterial)){
                                    detail.verticalOffset=.075f;
                                    using(var raised=WorkshopGeometry.Build(d,wallMaterial)){
                                        var v=before.shell.mesh.vertices;var r=raised.shell.mesh.vertices;
                                        int slot=Array.IndexOf(raised.shell.materials,trim);
                                        foreach(int i in raised.shell.mesh.GetTriangles(slot)){
                                            Near(r[i].z,v[i].z-.075f,"Sill offset");Near(r[i].y,v[i].y,"Sill projection");
                                        }
                                    }
                                }
                            }
                        }
                        opening.architecturalDetail=null;
                        foreach(WallBandProfile profile in Enum.GetValues(typeof(WallBandProfile))){
                            d.WallDetail=new WorkshopWallDetail{topBand=new WorkshopWallBand{enabled=true,projection=projection,material=trim,profile=profile}};
                            Verify(projection,"Storey edge band "+profile);
                        }
                        d.WallDetail=new WorkshopWallDetail();
                    }
                    d.WallDetail=new WorkshopWallDetail{plinth=true,plinthProjection=.08f,plinthMaterial=trim};
                    Verify(.08f,"Plinth");
                }
                d.WallDetail=new WorkshopWallDetail();
                d.AddStorey();d.activeStorey=0;
                foreach(WorkshopWallDetail.CourseProfile profile in Enum.GetValues(typeof(WorkshopWallDetail.CourseProfile))){
                    d.WallDetail=new WorkshopWallDetail{stringCourse=true,courseProfile=profile,courseMaterial=trim,projection=.12f,courseStart=.10f,courseEnd=.10f};
                    using(var result=WorkshopGeometry.Build(d,wallMaterial)){
                        MeshCheck(result.shell.mesh);
                        int slot=Array.IndexOf(result.shell.materials,trim);
                        Check(slot>=0,"Storey band profile missing");
                        float outer=float.PositiveInfinity;var vertices=result.shell.mesh.vertices;
                        foreach(int i in result.shell.mesh.GetTriangles(slot))outer=Mathf.Min(outer,vertices[i].y);
                        Near(WorkshopGeometry.BoundaryClearance-outer,.12f,"Storey band profile projection");
                    }
                }
                // Convex mitre: both perpendicular exterior faces must still
                // meet at the same projected corner after fitting.
                foreach(var wall in d.walls)wall.partyWall=false;
                d.WallDetail=new WorkshopWallDetail{topBand=new WorkshopWallBand{enabled=true,projection=.15f,material=trim}};
                using(var result=WorkshopGeometry.Build(d,wallMaterial)){
                    MeshCheck(result.shell.mesh);
                    int slot=Array.IndexOf(result.shell.materials,trim);
                    float corner=WorkshopGeometry.BoundaryClearance-.15f;
                    int matches=0;var vertices=result.shell.mesh.vertices;
                    foreach(int i in result.shell.mesh.GetTriangles(slot))
                        if(Mathf.Abs(vertices[i].x-corner)<.0001f&&Mathf.Abs(vertices[i].y-corner)<.0001f)matches++;
                    Check(matches>=4,"Projected band mitre no longer joins");
                }
            }finally{Object.DestroyImmediate(d);}
        }
        static void SuitePolishTintRegression(Material material){
            var go=new GameObject("Door tint regression");
            try{
                var r=go.AddComponent<MeshRenderer>();
                r.sharedMaterials=new[]{material,material};
                var building=go.AddComponent<WorkshopBuilding>();
                var tint=new Color(.3f,.6f,.9f,1);
                building.paletteBindings.Add(new WorkshopBuilding.PaletteBinding{target=r,slot=1,
                    choices=new[]{material,material},tints=new[]{Color.white,tint}});
                building.Dress(1);
                string property=material.HasProperty("_BaseColor")?"_BaseColor":"_Color";
                var block=new MaterialPropertyBlock();
                r.GetPropertyBlock(block,1);
                Near(block.GetColor(property).r,material.GetColor(property).r*tint.r,"Door tint missing");
                r.GetPropertyBlock(block,0);Check(block.isEmpty,"Frame slot was tinted");
                Check(r.sharedMaterials[0]==material&&r.sharedMaterials[1]==material,"Tint changed source material");
                building.Dress(0);r.GetPropertyBlock(block,1);
                Near(block.GetColor(property).r,material.GetColor(property).r,"Pooled door retained tint");
            }finally{Object.DestroyImmediate(go);}
        }
        public static void Run(){var d=ScriptableObject.CreateInstance<WorkshopDesign>();Material a=null,b=null;try{
            var shader=Shader.Find("Universal Render Pipeline/Unlit")??Shader.Find("Unlit/Color");Check(shader!=null,"Default shader unavailable");a=new Material(shader);b=new Material(shader);d.brick=a;d.plaster=b;d.cap=b;d.floor=a;d.frame=b;d.door=a;d.glass=a;
            var w=new WorkshopWall{x=1,y=1,faceA=a,faceB=b};d.walls.Add(w);Check(WorkshopAssets.Validate(d)==null,"Valid design rejected");
            using(var geo=WorkshopGeometry.Build(d,b)){var mesh=geo.shell.mesh;MeshCheck(mesh);Near(mesh.bounds.size.y,.20f,"Exterior thickness");Near(mesh.bounds.size.z,2.5f,"Wall height");Check(mesh.subMeshCount==2,"Material buckets not grouped");Check(geo.Raycast(new Ray(new Vector3(1.5f,2,-1),Vector3.down),out var hit)&&hit.wall==w&&hit.face==WallFace.A,"Face A picking");Check(geo.Raycast(new Ray(new Vector3(1.5f,0,-1),Vector3.up),out hit)&&hit.face==WallFace.B,"Face B picking");}
            using(var before=WorkshopGeometry.Build(d,b)){
                var uv=before.shell.mesh.uv[0];w.uvScale=new Vector2(2,3);w.uvOffset=new Vector2(.25f,.5f);
                using(var after=WorkshopGeometry.Build(d,b)){var changed=after.shell.mesh.uv[0];Near(changed.x,uv.x*2+.25f,"Per-wall UV X");Near(changed.y,uv.y*3+.5f,"Per-wall UV Y");}
                w.uvScale=Vector2.one;w.uvOffset=Vector2.zero;
            }
            w.kind=WallKind.Door;using(var geo=WorkshopGeometry.Build(d,b)){MeshCheck(geo.shell.mesh);Check(geo.inserts.Count==1,"Missing door leaf");MeshCheck(geo.inserts[0].mesh);Check(geo.Raycast(new Ray(new Vector3(1.5f,0,-1),Vector3.up),out var doorHit)&&doorHit.surface==WorkshopGeometry.Surface.Insert,"Door panel not independently pickable");Check(geo.Raycast(new Ray(new Vector3(1.5f,0,-2.3f),Vector3.up),out _),"Missing lintel");}
            w.kind=WallKind.Window;using(var geo=WorkshopGeometry.Build(d,b)){Check(geo.inserts.Count==1,"Missing window glass");Check(geo.Raycast(new Ray(new Vector3(1.5f,0,-1.4f),Vector3.up),out var glassHit)&&glassHit.surface==WorkshopGeometry.Surface.Insert,"Window panel not independently pickable");Check(geo.Raycast(new Ray(new Vector3(1.5f,0,-.4f),Vector3.up),out _),"Missing window sill");}
            w.kind=WallKind.Solid;d.walls.Add(new WorkshopWall{x=2,y=1,vertical=true,exterior=false,faceA=b,faceB=b});d.walls.Add(new WorkshopWall{x=2,y=1,faceA=a,faceB=b});d.floors.Add(new WorkshopFloor{x=1,y=1,material=a});
            using(var geo=WorkshopGeometry.Build(d,b)){MeshCheck(geo.shell.mesh);Check(geo.Raycast(new Ray(new Vector3(2,1,-4),Vector3.forward),out _),"T-junction has no cap");Check(geo.Raycast(new Ray(new Vector3(1.5f,1.5f,-4),Vector3.forward),out var hit)&&hit.floor!=null,"Floor picking");}
            var anchor=WorkshopGeometry.AnchorPosition(d,w,WallFace.A,.5f,1.2f);Near(anchor.x,1.5f,"Anchor along wall");Near(anchor.z,-1.2f,"Anchor height axis");Check(anchor.y>1.1f,"Anchor outside wall face");
            d.walls.Add(new WorkshopWall{x=1,y=1});Check(WorkshopAssets.Validate(d)!=null,"Duplicate edge not rejected");
            OpenStoreyRegression(a);SuitePolishProjectionRegression(a,b);SuitePolishTintRegression(a);
            IndustrialRegression(a,b);FacadeRegression(a,b);HighStreetRegression(a);ShopfrontUpdateRegression(a,b);BoundaryRegression(a);OpeningRegression(a);CustomOpeningRegression(a);AlignmentRegression(a);StoreyRegression(a);WorkshopV31Regression(a);RoofFitRegression(a);ExternalPlotRoofRegression(a,b);RoofDetailRegression(a,b);WallDetailRegression(a,b);WorkshopBrickLab.CheckGenerator();MonoPitchCornerRegression(a,b);FasciaProfileRegression(a,b);CornerWindowRegression(a,b);UVCheckerRegression(a);ManualRoofAndCornerRegression(a,b);RoofOrientationAndCheckerRegression(a);ExternalGutterRegression(a,b);Sitrep07Regression(a,b);IndependentFrontRegression(a);CrossGableRegression(a,b);IntersectingEaveRegression(a,b);MonoOverhangRegression(a);GableAndPipeRegression(a,b);
            const string msg="Geometry checks passed: multi-segment openings, double leaves, paint picking, adjacent plot clearance, party-wall rules, fitted door/window inserts, thin walls, normals/UVs, material buckets, face picking, open doors/windows, separate inserts, T-junction, floors, anchor orientation, duplicate-edge validation, roof profiles, corner-window clearance and UV checker defaults. Inspect the example and bake in Unity for visual/asset verification.";Debug.Log(msg);EditorUtility.DisplayDialog("Building Workshop checks",msg,"OK");
        }catch(Exception ex){Debug.LogException(ex);EditorUtility.DisplayDialog("Building Workshop checks",ex.Message,"OK");}finally{Object.DestroyImmediate(d);if(a!=null)Object.DestroyImmediate(a);if(b!=null)Object.DestroyImmediate(b);}}
    }
}
