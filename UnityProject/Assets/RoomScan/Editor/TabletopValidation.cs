using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using UnityEngine;
using UnityEngine.UI;

namespace RoomScan.Editor
{
    public static class TabletopValidation
    {
        static void Check(bool pass,string label)
        {
            if(!pass) throw new InvalidOperationException("Tabletop validation: "+label);
        }

        public static void Run()
        {
            var hudFont=Resources.Load<Font>("RoomScanKorean");
            foreach(char glyph in "ⒶⒷⓍⓎ⊙◉◒◐✓○0123456789%")
                Check(hudFont!=null&&hudFont.HasCharacter(glyph),"Controller glyph is available: "+glyph);
            CheckHeightReadout(hudFont);
            Check(TabletopGeometry.ObservationDirection(Vector3.forward,Vector3.forward)==1&&
                TabletopGeometry.ObservationDirection(Vector3.forward,Vector3.right)==2&&
                TabletopGeometry.ObservationDirection(Vector3.forward,Vector3.back)==4,
                "Report observed directions relative to the first view");
            var footprint=TabletopGeometry.BaseOutline(new[]{
                new SurfacePoint {position=new Vector3(-.1f,.02f,-.1f)},
                new SurfacePoint {position=new Vector3(.1f,.02f,-.1f)},
                new SurfacePoint {position=new Vector3(.1f,.02f,.1f)},
                new SurfacePoint {position=new Vector3(-.1f,.02f,.1f)},
                new SurfacePoint {position=new Vector3(.3f,.3f,0)}
            },new Bounds(new Vector3(.1f,.16f,0),new Vector3(.4f,.28f,.2f)));
            Check(footprint.Length==4&&Array.TrueForAll(footprint,p=>Mathf.Abs(p.x)<=.1f),
                "Preview footprint follows the lower surface rather than the grab box");
            var placementZone=new TabletopGeometry.PlacementFootprint(footprint);
            var floorGuide=new Vector3(1,0,2);
            Check(placementZone.Fits(floorGuide+Vector3.up*.15f,floorGuide,0)&&
                placementZone.Fits(floorGuide+new Vector3(.06f,.15f,0),floorGuide,0)&&
                !placementZone.Fits(floorGuide+new Vector3(.09f,.15f,0),floorGuide,0)&&
                !placementZone.Fits(floorGuide+Vector3.right*.4f,floorGuide,0),
                "Floor snap uses the overlap with the fixed outline, independent of height");
            Vector3 axisInput=floorGuide+new Vector3(.04f,.056f,-.01f);
            Vector3 axisPose=placementZone.SnapToFloorAxis(axisInput,floorGuide,0,out bool axisSnapped);
            Check(axisSnapped&&axisPose.x==floorGuide.x&&axisPose.z==floorGuide.z&&Mathf.Abs(axisPose.y-.06f)<1e-6f,
                "Live floor snap centres both horizontal axes while rounding the height to 1 cm");
            Vector3 outsideGuide=floorGuide+new Vector3(.4f,.056f,0);
            Check(placementZone.SnapToFloorAxis(outsideGuide,floorGuide,0,out bool outsideSnap)==outsideGuide&&!outsideSnap,
                "Moving past the outline unlocks the horizontal and vertical axes");
            Vector3 widerEntry=floorGuide+new Vector3(.09f,.056f,0);
            placementZone.SnapToFloorAxis(widerEntry,floorGuide,0,out bool entered);
            Vector3 outwardDrift=floorGuide+new Vector3(.12f,.056f,0);
            placementZone.SnapToFloorAxis(outwardDrift,floorGuide,0,out bool wouldEnter);
            Vector3 heldPose=placementZone.SnapToFloorAxis(outwardDrift,floorGuide,0,out bool stillLocked,true);
            placementZone.SnapToFloorAxis(floorGuide+Vector3.right*.17f,floorGuide,0,out bool unlocked,true);
            Check(entered&&!wouldEnter&&stillLocked&&heldPose.x==floorGuide.x&&!unlocked,
                "Wider floor entry and a separate exit threshold prevent snap flicker during small drifts");
            var longFootprint=new TabletopGeometry.PlacementFootprint(new[]{
                new Vector2(-.15f,-.05f),new Vector2(.15f,-.05f),new Vector2(.15f,.05f),new Vector2(-.15f,.05f)
            });
            Vector3 longDrift=floorGuide+Vector3.forward*.14f;
            longFootprint.SnapToFloorAxis(longDrift,floorGuide,0,out bool straightOverlap);
            longFootprint.SnapToFloorAxis(longDrift,floorGuide,90,out bool turnedOverlap);
            Check(!straightOverlap&&turnedOverlap,"The floor snap area rotates with a non-square model");
            Check(TabletopGeometry.CrossedHeightMark(9,10)&&TabletopGeometry.CrossedHeightMark(21,20)&&
                TabletopGeometry.CrossedHeightMark(17,32)&&!TabletopGeometry.CrossedHeightMark(20,19)&&
                !TabletopGeometry.CrossedHeightMark(2,0)&&!TabletopGeometry.CrossedHeightMark(12,12),
                "Highlight every positive 10 cm mark once when moving through it in either direction");
            Check(TabletopGeometry.VisibleHeightMarks(.50f)==5&&TabletopGeometry.VisibleHeightMarks(.49f)==4&&
                TabletopGeometry.VisibleHeightMarks(.10f)==1&&TabletopGeometry.VisibleHeightMarks(.09f)==0&&
                TabletopGeometry.VisibleHeightMarks(-.01f)==0,
                "Only show ruler ticks at or below the current model base, including exact 10 cm steps");
            Check(placementZone.SnapToFloorAxis(floorGuide-Vector3.up*.03f,floorGuide,0,out _)==floorGuide,
                "The live axis starts at the floor and clamps below the floor");

            Vector3 target=new Vector3(.1f,.75f,.4f);
            var samples=new List<CaptureSample>();
            for(int z=-5;z<=5;z++)
            for(int x=-5;x<=5;x++)
            {
                var p=target+new Vector3(x*.016f,x%2*.002f,z*.016f);
                samples.Add(new CaptureSample {position=new Vector4(p.x,p.y,p.z,1),normalRadius=Vector3.up});
            }
            Vector3 origin=new Vector3(.1f,1.35f,-.16f);
            var ray=new Ray(origin,target-origin);
            var heights=new List<float>();
            Check(TabletopGeometry.FindTarget(samples.ToArray(),samples.Count,ray,heights,out Vector3 hit)&&
                Vector3.Distance(hit,target)<.01f,"Find the aimed horizontal surface");
            Check(!TabletopGeometry.FindTarget(samples.ToArray(),4,ray,heights,out _),"Reject sparse depth");
            var floorTarget=new Vector3(.1f,0,.7f);
            var floorRay=new Ray(new Vector3(.1f,1.4f,-1.65f),new Vector3(0,-1.4f,2.35f));
            for(int z=-3;z<=3;z++)
            for(int x=-3;x<=3;x++)
            {
                Vector3 p=floorTarget+new Vector3(x*.035f,0,z*.035f);
                samples.Add(new CaptureSample {position=new Vector4(p.x,p.y,p.z,1),normalRadius=new Vector4(.56f,.83f,0,0)});
            }
            Check(TabletopGeometry.FindTarget(samples.ToArray(),samples.Count,floorRay,heights,out var floorHit,0)&&
                Vector3.Distance(floorHit,floorTarget)<.01f,"Floor mode accepts a distant noisier floor with a known height");
            Check(!TabletopGeometry.ProjectToHeight(floorRay,0,out _)&&
                TabletopGeometry.ProjectToHeight(floorRay,0,out var fallback,3.2f)&&Vector3.Distance(fallback,floorHit)<.01f,
                "Explicit tracking-floor fallback uses the same ray at floor range");
            CheckPlacementSupports();
            Vector3 firstEdgePoint=new Vector3(0,.75f,1);
            Vector3 secondEdgePoint=firstEdgePoint+new Vector3(.45f,.02f,0);
            Check(TabletopGeometry.PlacementEdge.TryCreate(firstEdgePoint,secondEdgePoint,out var placementEdge)&&
                Mathf.Abs(placementEdge.Start.y-.76f)<1e-5f&&placementEdge.Start.y==placementEdge.End.y,
                "Two sampled points define a level edge and absorb small depth noise");
            Check(!TabletopGeometry.PlacementEdge.TryCreate(firstEdgePoint,firstEdgePoint+Vector3.right*.07f,out _)&&
                !TabletopGeometry.PlacementEdge.TryCreate(firstEdgePoint,secondEdgePoint+Vector3.up*.10f,out _),
                "Reject edges with points too close together or at noticeably different heights");
            Vector3 airborne=placementEdge.End+new Vector3(.25f,.06f,.09f);
            Check(placementEdge.TrySnap(airborne,true,out var onLine)&&
                Vector3.Distance(onLine,placementEdge.End+Vector3.right*.25f)<1e-5f&&
                placementEdge.TrySnap(airborne,false,out var atHeight)&&
                atHeight.x==airborne.x&&atHeight.z==airborne.z&&atHeight.y==placementEdge.End.y,
                "The extension supports both full line snapping and height-only snapping");
            Check(!placementEdge.TrySnap(placementEdge.End+Vector3.right*.80f,true,out _)&&
                !placementEdge.TrySnap(airborne+Vector3.up*.14f,true,out var unchanged)&&
                unchanged==airborne+Vector3.up*.14f&&
                !placementEdge.TrySnap(airborne+Vector3.forward*.1f,true,out _)&&
                placementEdge.TrySnap(airborne+Vector3.forward*.1f,false,out _),
                "Edge snap stays inside the visible extension and respects both capture ranges");
            var shelfRay=new Ray(Vector3.up*.5f,firstEdgePoint-Vector3.up*.5f);
            var edgeSamples=new[]{
                new CaptureSample {position=new Vector4(0,.75f,1,0)},
                new CaptureSample {position=new Vector4(.15f,.75f,1,1)},
                new CaptureSample {position=new Vector4(.01f,.75f,1,1)}
            };
            Check(TabletopGeometry.FindEdgePoint(edgeSamples,edgeSamples.Length,shelfRay,out Vector3 pickedPoint)&&
                Vector3.Distance(pickedPoint,firstEdgePoint+Vector3.right*.01f)<1e-5f&&
                !TabletopGeometry.FindEdgePoint(edgeSamples,2,shelfRay,out _),
                "Point only at reliable depth near the controller ray, including shelves above the controller");
            Vector3 floorAnchor=floorTarget+Vector3.up*.03f;
            Vector3 aboveFloor=floorAnchor+Vector3.right*.6f+Vector3.up*.147f;
            var floorSnapped=TabletopGeometry.Release(aboveFloor,floorAnchor,true,true);
            Check(TabletopGeometry.Release(aboveFloor,floorAnchor,false,true)==aboveFloor&&
                Mathf.Abs(floorSnapped.y-(floorAnchor.y+.15f))<1e-6f&&
                floorSnapped.x==aboveFloor.x&&floorSnapped.z==aboveFloor.z&&
                TabletopGeometry.Release(floorAnchor+Vector3.up*.004f,floorAnchor,true,true)==floorAnchor&&
                TabletopGeometry.Release(floorAnchor-Vector3.up*.02f,floorAnchor,true,true)==floorAnchor&&
                Mathf.Abs(TabletopGeometry.Release(floorAnchor+Vector3.up*.497f,floorAnchor,true,true).y-(floorAnchor.y+.5f))<1e-6f&&
                Mathf.Abs(TabletopGeometry.Release(floorAnchor+Vector3.up*.603f,floorAnchor,true,true).y-(floorAnchor.y+.6f))<1e-6f,
                "Floor snap uses nearest centimetre relative to the selected floor, including 0 cm and heights above the tabletop snap range");
            Check(!TabletopGeometry.IncludesObjectPoint(new Vector3(.04f,.018f,0),.11f,.38f,Vector3.up)&&
                !TabletopGeometry.IncludesObjectPoint(new Vector3(.12f,.18f,0),.11f,.38f,Vector3.right)&&
                !TabletopGeometry.IncludesObjectPoint(new Vector3(0,.39f,0),.11f,.38f,Vector3.up)&&
                TabletopGeometry.IncludesObjectPoint(new Vector3(.04f,.12f,.02f),.11f,.38f,Vector3.right),
                "Reject desk/outside returns while keeping object surfaces");
            Check(TabletopGeometry.IncludesObjectPoint(new Vector3(.15f,.019f,.05f),.19f,.12f,Vector3.up)&&
                !TabletopGeometry.IncludesObjectPoint(new Vector3(.05f,.006f,0),.19f,.12f,Vector3.up),
                "Keep the top of a low object while dropping points on the support");
            Check(TabletopGeometry.IncludesObjectPoint(new Vector3(.46f,1.16f,.34f),.58f,1.20f,Vector3.right)&&
                !TabletopGeometry.IncludesObjectPoint(new Vector3(.46f,1.26f,.34f),.58f,1.20f,Vector3.right),
                "Larger crop includes a tall object and excludes points above the box");

            var profile=new SurfacePoint[20];
            for(int i=0;i<profile.Length;i++)
                profile[i].position=new Vector3(.04f+(i%2==0?-.025f:.025f),.04f,-.03f);
            TabletopGeometry.CenterObjectBase(profile);
            Check(Vector3.Distance(profile[0].position,new Vector3(-.025f,.04f,0))<1e-6f,
                "Object base centring preserves its support height and size");

            Vector3 bottom=target+new Vector3(.04f,.06f,-.07f);
            Vector3 free=TabletopGeometry.Release(bottom,target,false);
            Vector3 assisted=TabletopGeometry.Release(bottom,target,true);
            Check(free==bottom&&assisted==new Vector3(bottom.x,target.y,bottom.z),"B changes only Y; A preserves XYZ");
            Vector3 high=bottom+Vector3.up*.16f, edge=bottom+Vector3.right*.20f;
            Check(TabletopGeometry.Release(high,target,true)==high&&TabletopGeometry.Release(edge,target,true)==edge,
                "Reject high or off-table releases");
            Vector3 start=target+Vector3.up*TabletopGeometry.StartingHeight;
            Check(TabletopGeometry.Release(start,target,true)==target&&TabletopGeometry.Release(start,target,false)==start,
                "The practice starting height produces a visible A/B difference");
            Quaternion view=Quaternion.Euler(30,90,0);
            Vector3 motion=TabletopGeometry.StickMove(Vector2.up,view,.5f);
            Vector3 lateral=TabletopGeometry.StickMove(Vector2.right,view,.5f);
            Check(Vector3.Distance(motion,Vector3.up*.19f)<1e-5f&&
                Vector3.Distance(lateral,Vector3.back*.24f)<1e-5f&&
                TabletopGeometry.StickMove(Vector2.one*.05f,Quaternion.identity,.5f)==Vector3.zero&&
                Mathf.Abs(TabletopGeometry.StickTurn(-1,.5f)+47.5f)<1e-5f,
                "Left stick changes world height and moves sideways, right stick turns");
            Check(TabletopGeometry.HeightFeedback("바닥",.06f,false,false)=="+6cm"&&
                TabletopGeometry.HeightFeedback("바닥",-.06f,false,false)=="-6cm"&&
                TabletopGeometry.HeightFeedback("바닥",.12f,true,true)=="+12cm"&&
                TabletopGeometry.HeightFeedback("바닥",0,true,true)=="0cm",
                "Floor labels use compact signed centimetres above, on, and below the floor");
            Check(TabletopGeometry.TrialHeightOrder=="ABAB"&&TabletopGeometry.TrialConditionOrder=="AABB"&&
                !TabletopGeometry.Assisted(1)&&!TabletopGeometry.Assisted(2)&&
                TabletopGeometry.Assisted(3)&&TabletopGeometry.Assisted(4)&&
                TabletopGeometry.FloorTrialHeightCm(1)==0&&TabletopGeometry.FloorTrialHeightCm(2)==50&&
                TabletopGeometry.FloorTrialHeightCm(3)==0&&TabletopGeometry.FloorTrialHeightCm(4)==50,
                "ABAB heights repeat once in each condition, starting unassisted");
            Vector3 nearContact=floorGuide+new Vector3(.02f,.025f,0);
            Vector3 floorPlacement=placementZone.SnapToFloorAxis(nearContact,floorGuide,0,out bool floorLocked,
                floorContactRange:TabletopGeometry.TrialFloorContactRange);
            Vector3 awayFromFloor=floorGuide+new Vector3(.02f,.497f,0);
            Vector3 raisedPlacement=placementZone.SnapToFloorAxis(awayFromFloor,floorGuide,0,out bool raisedLocked);
            Check(floorLocked&&floorPlacement==floorGuide&&raisedLocked&&
                Vector3.Distance(raisedPlacement,floorGuide+Vector3.up*.50f)<1e-5f&&
                TabletopGeometry.Release(nearContact,floorGuide,false,true)==nearContact,
                "Assisted movement captures near-floor contact and uses 1 cm steps in air; unassisted stays unchanged");
            var trial=new PlacementTrial();
            Check(!trial.Started,"Idle time does not begin the trial");
            trial.ObserveSticks(7,true,false,false);
            trial.ObserveSticks(7.125,true,false,false);
            trial.ObserveSticks(7.25,false,true,false);
            trial.ObserveSticks(7.375,false,false,true);
            trial.Release(7.5,false);
            trial.Grab(8);
            trial.Release(8.25,true);
            Check(trial.Confirm(9.125)==2.125&&trial.Confirm(10)==2.125&&trial.FirstReleaseSeconds==.5&&
                trial.Adjustments==4&&trial.Moves==1&&trial.Turns==1&&trial.Resets==1&&
                trial.Grabs==1&&trial.Regrabs==1&&trial.Releases==2&&trial.Snaps==1,
                "Held controls count once and completion retries preserve the original timestamp");
            trial.ObserveSticks(11,true,false,false);
            Check(trial.Moves==2&&trial.Confirm(12)==5,"Further movement restarts a held interval and updates confirmation");

            Check(TabletopGeometry.SampleRegion(Vector3.zero,.1f,.2f)!=
                TabletopGeometry.SampleRegion(new Vector3(-.09f,.09f,.09f),.1f,.2f)&&
                TabletopGeometry.ViewSector(Vector3.forward,.2f)!=TabletopGeometry.ViewSector(Vector3.back,.2f),
                "Spatial quotas and camera sectors separate observations");
            CheckBoundaryRepair();
            CheckSurfaceSmoothing();
            CheckPlanarSurface();
            CheckCurvedSurface();
            CheckScanCleanup();
            CheckDepthCrackRepair();
            CheckTemporalDepthFusion();
            CheckScanSupportPlane();
            CheckFaceCoverage();
            CheckCloseLayerCarving();
            CheckOrbitCoverage();
            ObjectMeshData result=CheckFusion();
            string folder=Path.Combine(Path.GetTempPath(),Guid.NewGuid().ToString("N"));
            try
            {
                string history=Path.Combine(folder,"Trials");
                TabletopFiles.WriteAtomic(Path.Combine(history,"older.csv"),
                    "participant,order,trial,condition,elapsed_s,vertical_signed_m,horizontal_error_m,regrabs,snaps\n"+
                    "P01,AABB,1,A,2.321,-0.02,0.04,1,0\ninvalid\n");
                TabletopFiles.WriteAtomic(Path.Combine(history,"new.csv"),
                    "participant,order,trial,condition,elapsed_s,vertical_signed_m,horizontal_error_m,target_height_cm,grabs,move_actions,turn_actions,rotation_resets,first_release_s,height_order\n"+
                    "P02,AABB,2,A,1.234567,0.001,0.008,50,1,3,2,1,0.123456,ABAB\n"+
                    "P02,AABB,1,A,2.5,-0.02,0.01,0,1,2,0,0,2.0,ABAB\n");
                File.SetLastWriteTimeUtc(Path.Combine(history,"older.csv"),DateTime.UtcNow.AddDays(-1));
                var historyRuns=TabletopFiles.ReadTestRuns(history);
                Check(historyRuns.Length==2&&historyRuns[0].Order=="AABB"&&historyRuns[0].HeightOrder=="ABAB"&&historyRuns[0].Rows.Length==2&&
                    historyRuns[0].Rows[0].Number==1&&!historyRuns[0].Rows[1].Assisted&&
                    historyRuns[0].Rows[1].TargetCm==50&&historyRuns[0].Rows[1].Seconds==1.234567&&
                    historyRuns[0].Rows[1].FirstReleaseSeconds==.123456&&historyRuns[0].Rows[1].Adjustments==7&&
                    historyRuns[1].Rows.Length==1&&!historyRuns[1].Rows[0].HasInputCounts&&historyRuns[1].Rows[0].Regrabs==1,
                    "History reads current and older records, sorted by run recency and trial order");
                var scan=new TabletopFiles.ObjectScan {
                    id=Guid.NewGuid().ToString("N"),rgb=true,points=new[] {
                        new SurfacePoint {position=bottom,normal=Vector3.up,radius=.007f,color=Color.red,observations=1}
                    }
                };
                TabletopFiles.SaveObject(folder,scan);
                var loaded=TabletopFiles.LoadObject(folder,scan.id);
                Check(loaded.rgb&&loaded.points[0].position==bottom&&File.Exists(Path.Combine(folder,scan.id+".ply")),
                    "Preserve metric point coordinates and colour across export/reload");
                Check(loaded.mesh==null,"Read legacy point-only object");
                string pointId=scan.id;
                File.SetLastWriteTimeUtc(Path.Combine(folder,pointId+".json"),DateTime.UtcNow.AddHours(-1));
                Color32[] preview=ScanThumbnail.Build(loaded.points);
                Check(Array.Exists(preview,pixel=>pixel.a>0&&pixel.r>200),"Build a color preview from a legacy model");
                var thumbnailMesh=new ObjectMeshData {
                    Vertices=new[]{new Vector3(-.1f,0,0),new Vector3(.1f,0,0),new Vector3(0,.2f,0)},
                    Colors=new Color32[]{Color.red,Color.red,Color.red},
                    Indices=new[]{0,1,2},
                    Texture=new ObjectColorTexture {
                        Width=1,Height=1,Pixels=new Color32[]{Color.blue},Uv=new[]{Vector2.one*.5f,Vector2.one*.5f,Vector2.one*.5f}
                    }
                };
                var image=ScanThumbnail.Build(loaded.points,thumbnailMesh);
                Check(Array.FindAll(image,pixel=>pixel.a>0&&pixel.b>215&&pixel.r==0).Length>500,
                    "A saved mesh's photographic texture fills a visible thumbnail silhouette");
                scan.id=Guid.NewGuid().ToString("N");
                scan.mesh=result;
                TabletopFiles.SaveObject(folder,scan);
                var loadedMesh=TabletopFiles.LoadObject(folder,scan.id).mesh;
                Check(loadedMesh.Indices.Length==result.Indices.Length&&loadedMesh.Vertices[0]==result.Vertices[0]&&
                    loadedMesh.Colors[0].Equals(result.Colors[0])&&File.Exists(Path.Combine(folder,scan.id+".mesh.ply")),
                    "Reopen fused mesh PLY with identical geometry and color");
                Check(loadedMesh.Texture!=null&&loadedMesh.Texture.Width==result.Texture.Width&&
                    loadedMesh.Texture.Uv[0]==result.Texture.Uv[0]&&Array.Exists(loadedMesh.Texture.Pixels,p=>p.r==240),
                    "Preserve projected photograph colours and UVs in a saved texture");
                File.WriteAllText(Path.Combine(folder,"notes.json"),"{}");
                var items=TabletopFiles.ReadCatalog(folder);
                Check(items.Length==2&&items[0].Id==scan.id&&items[0].HasMesh&&
                    items[1].Id==pointId&&!items[1].HasMesh,
                    "Inventory lists mesh and legacy objects newest first");
                Check(TabletopFiles.LoadObject(folder,items[1].Id).id==pointId&&
                    TabletopFiles.ReadCatalog(Path.Combine(folder,"empty")).Length==0,
                    "Inventory can load an older selection and identify an empty folder");
                TabletopFiles.RenameObjects(folder,new[]{scan.id,pointId},"실험 샘플");
                items=TabletopFiles.ReadCatalog(folder);
                Check(items[0].Name=="실험 샘플 01"&&items[1].Name=="실험 샘플 02","Rename multiple saved objects atomically");
                foreach(var item in items) TabletopFiles.TrashObject(folder,item.Id);
                Check(TabletopFiles.ReadCatalog(folder).Length==0&&
                    File.Exists(Path.Combine(folder,".Deleted",scan.id,scan.id+".mesh.ply"))&&
                    File.Exists(Path.Combine(folder,".Deleted",scan.id,scan.id+".mesh.rgb"))&&
                    File.Exists(Path.Combine(folder,".Deleted",pointId,pointId+".json")),
                    "Batch deletion removes objects from the catalog and preserves their recovery files");
                string csv=Path.Combine(folder,"run.csv");
                TabletopFiles.WriteAtomic(csv,"header\nrow1\n");
                TabletopFiles.WriteAtomic(csv,"header\nrow1\nrow2\n");
                Check(File.ReadAllLines(csv).Length==3&&!File.Exists(csv+".part"),"Publish updated trial CSV");
            }
            finally { if(Directory.Exists(folder)) Directory.Delete(folder,true); }

            Directory.CreateDirectory("../Validation");
            File.WriteAllText("../Validation/tabletop-checks.txt",
                "PASS: floor fitting, crop and table exclusion, placement input and A/B measurements, full-orbit view validation, TSDF fusion, false-surface and fragment removal, camera texture projection and reopening, point/mesh PLY, inventory and CSV operations.\n");
            Debug.Log("ROOMSCAN_TABLETOP_CHECKS_OK");
        }

        static void CheckOrbitCoverage()
        {
            var frontAndSides=new ObjectDepthView[7];
            for(int i=0;i<7;i++) frontAndSides[i]=new ObjectDepthView{Azimuth=(i+9)%12,SideSamples=450};
            int mask=TabletopGeometry.SideCoverage(frontAndSides);
            Check(!TabletopGeometry.CompleteOrbit(mask)&&!TabletopGeometry.CoveredSide(mask,6),
                "Front and side observations leave the back incomplete");
            var orbit=new ObjectDepthView[6];
            for(int i=0;i<6;i++) orbit[i]=new ObjectDepthView{Azimuth=i*2,SideSamples=450};
            Check(TabletopGeometry.CompleteOrbit(TabletopGeometry.SideCoverage(orbit)),"Distributed side observations cover all directions");
            orbit[3].SideSamples=12;
            Check(!TabletopGeometry.CompleteOrbit(TabletopGeometry.SideCoverage(orbit)),
                "A handful of pixels in the opposite view cannot mark the back as complete");

            var box=new Bounds(new Vector3(0,.125f,0),new Vector3(.20f,.19f,.18f));
            for(int i=0;i<orbit.Length;i++)
            {
                float angle=i*60*Mathf.Deg2Rad;
                var camera=new Vector3(Mathf.Sin(angle)*.55f,.125f,-Mathf.Cos(angle)*.55f);
                orbit[i]=BoxView(box,new Vector3(.24f,.8f,1.1f),camera,Color.gray);
                orbit[i].Azimuth=i*2;
            }
            var mesh=ObjectMeshFusion.Build(orbit,box);
            Check(mesh!=null&&Array.Exists(mesh.Vertices,p=>Mathf.Abs(p.x)<.04f&&
                Mathf.Abs(p.y-box.center.y)<.04f&&Mathf.Abs(p.z-box.max.z)<.008f),
                "An observed back surface survives the cleanup and reconstruction");
        }
        static void CheckBoundaryRepair()
        {
            Vector3 P(float x,float y,float z)=>new Vector3(x,y,z);
            var box=new ObjectMeshData {
                Vertices=new[]{P(0,.018f,0),P(.16f,.018f,0),P(.16f,.018f,.12f),P(0,.018f,.12f),
                    P(0,.15f,0),P(.16f,.15f,0),P(.16f,.15f,.12f),P(0,.15f,.12f)},
                Colors=new Color32[8],
                Indices=new[]{0,4,5,0,5,1,1,5,6,1,6,2,2,6,7,2,7,3,3,7,4,3,4,0}
            };
            int count=box.Indices.Length;
            Check(MeshBoundaryRepair.Complete(box,.006f)==2,"Close a supported bottom, leave a large unobserved top open");
            for(int i=count;i<box.Indices.Length;i++)
                Check(box.Vertices[box.Indices[i]].y<.021f,"Only fill the low perimeter");

            ObjectMeshData Ring()
            {
                var vertices=new Vector3[8];
                for(int i=0;i<4;i++)
                {
                    float x=i==0||i==3?-1:1,y=i<2?-1:1;
                    vertices[i]=new Vector3(x*.05f,.15f+y*.05f,0);
                    vertices[i+4]=new Vector3(x*.020f,.15f+y*.020f,i%2*.003f);
                }
                var indices=new List<int>();
                for(int i=0;i<4;i++)
                {
                    int next=(i+1)%4;
                    indices.AddRange(new[]{i,next,i+4,next,next+4,i+4});
                }
                return new ObjectMeshData {Vertices=vertices,Colors=new Color32[8],Indices=indices.ToArray()};
            }
            Check(MeshBoundaryRepair.Complete(Ring(),.005f,_=>true)==2,
                "Repair a moderately sized side hole bounded by a continuous surface");
            Check(MeshBoundaryRepair.Complete(Ring(),.005f,p=>Mathf.Abs(p.x)>.01f)==0,
                "Keep a hole open when cameras saw free space through its middle");
        }

        static void CheckPlacementSupports()
        {
            var ray=new Ray(new Vector3(0,1.45f,0),new Vector3(0,-1,1));
            var tabletop=new Vector3(0,.75f,.70f);
            var floor=new Vector3(0,.02f,1.43f);
            var samples=new List<CaptureSample>();
            foreach(Vector3 centre in new[]{tabletop,floor})
                for(int z=-2;z<=2;z++)
                for(int x=-2;x<=2;x++)
                    samples.Add(new CaptureSample {
                        position=new Vector4(x*.02f,centre.y,centre.z+z*.02f,1),normalRadius=Vector3.up
                    });
            var frame=samples.ToArray();
            var heights=new List<float>();
            Check(TabletopGeometry.FindPlacementSupport(frame,frame.Length,ray,heights,0,
                    TabletopGeometry.PlacementSurfaceMode.Automatic,out Vector3 selected,out bool isFloor)&&
                !isFloor&&Vector3.Distance(selected,tabletop)<.001f,"Automatically select the first horizontal plane on the ray");
            Check(TabletopGeometry.FindPlacementSupport(frame,frame.Length,ray,heights,0,
                    TabletopGeometry.PlacementSurfaceMode.Floor,out selected,out isFloor)&&
                isFloor&&Vector3.Distance(selected,floor)<.001f,"Explicit floor selection ignores the table above it");
            Check(!TabletopGeometry.FindPlacementSupport(samples.GetRange(25,25).ToArray(),25,ray,heights,0,
                    TabletopGeometry.PlacementSurfaceMode.Table,out _,out _),"Explicit table selection ignores the floor");

            var bottom=new Vector3(.16f,.96f,.83f);
            var tableToObject=TabletopGeometry.TableHeightSpan(TabletopGeometry.TableHeightMode.TableToObject,floor.y,tabletop,bottom);
            var floorToObject=TabletopGeometry.TableHeightSpan(TabletopGeometry.TableHeightMode.FloorToObject,floor.y,tabletop,bottom);
            var floorToTable=TabletopGeometry.TableHeightSpan(TabletopGeometry.TableHeightMode.FloorToTable,floor.y,tabletop,bottom);
            Check(tableToObject.projection==new Vector3(bottom.x,tabletop.y,bottom.z)&&tableToObject.end==bottom&&
                TabletopGeometry.SignedHeight(tableToObject.end.y-tableToObject.projection.y)=="+21cm",
                "Table-to-object projects onto the table directly below the model");
            Check(floorToObject.projection==new Vector3(bottom.x,floor.y,bottom.z)&&floorToObject.end==bottom&&
                TabletopGeometry.SignedHeight(floorToObject.end.y-floorToObject.projection.y)=="+94cm",
                "Floor-to-object projects onto the floor directly below the model");
            Check(floorToTable.projection==new Vector3(tabletop.x,floor.y,tabletop.z)&&floorToTable.end==tabletop&&
                TabletopGeometry.SignedHeight(floorToTable.end.y-floorToTable.projection.y)=="+73cm",
                "Floor-to-table measures directly below the selected tabletop point independently of the model");
        }

        static void CheckHeightReadout(Font font)
        {
            var root=new GameObject("Height readout validation",typeof(RectTransform),typeof(Canvas));
            try
            {
                var canvas=root.GetComponent<Canvas>();
                canvas.renderMode=RenderMode.WorldSpace;
                canvas.scaleFactor=3;
                var label=new GameObject("Height value",typeof(RectTransform),typeof(Text)).GetComponent<Text>();
                label.transform.SetParent(root.transform,false);
                label.font=font;
                var configureLabel=typeof(QuestHud).GetMethod("ConfigureRulerLabel",BindingFlags.Static|BindingFlags.NonPublic);
                configureLabel.Invoke(null,new object[]{label,30});
                var settings=label.GetGenerationSettings(label.rectTransform.rect.size);
                var oldSettings=settings;
                oldSettings.generationExtents=new Vector2(140,40);
                oldSettings.verticalOverflow=VerticalWrapMode.Truncate;
                using var generator=new TextGenerator();
                generator.Populate("+27cm",oldSettings);
                int oldVertices=generator.vertexCount;
                foreach(float height in new[]{.27f,0,-.06f})
                {
                    string value=TabletopGeometry.SignedHeight(height);
                    Check(generator.Populate(value,settings)&&generator.vertexCount>=4*value.Length,
                        "Height label generates every glyph on the world-space canvas: "+value);
                }
                generator.Populate("+27cm",settings);
                Debug.Log($"TABLETOP_HEIGHT_LABEL_CHECK +27cm vertices {oldVertices} -> {generator.vertexCount}");
            }
            finally { UnityEngine.Object.DestroyImmediate(root); }
        }

        static void CheckSurfaceSmoothing()
        {
            const int side=7;
            const float step=.006f,ripple=.00085f;
            var points=new Vector3[side*side];
            var triangles=new List<int>();
            for(int y=0;y<side;y++)
            for(int x=0;x<side;x++)
            {
                int i=y*side+x;
                points[i]=new Vector3(x*step,y*step,((x+y)%2==0?1:-1)*ripple);
                if(x==0||y==0) continue;
                triangles.AddRange(new[]{i-side-1,i-side,i,i-side-1,i,i-1});
            }
            var mesh=new ObjectMeshData {Vertices=(Vector3[])points.Clone(),Indices=triangles.ToArray()};
            MeshBoundaryRepair.Complete(mesh,step);
            float error=0;
            int samples=0;
            for(int y=0;y<side;y++)
            for(int x=0;x<side;x++)
            {
                int i=y*side+x;
                if(x==0||x==side-1||y<=1||y==side-1)
                    Check(mesh.Vertices[i]==points[i],"Preserve the open boundary and placement base");
                else
                {
                    error+=Mathf.Abs(mesh.Vertices[i].z);
                    samples++;
                }
                Check(Vector3.Distance(mesh.Vertices[i],points[i])<=step*.501f,
                    "Bound the total motion of each smoothed vertex to half a voxel");
            }
            float smoothedError=error/samples;
            Check(smoothedError<ripple*.72f&&mesh.Indices.Length==triangles.Count,
                $"Reduce measured surface ripple without changing the open mesh connectivity ({smoothedError*1000:F3} mm)");
            Debug.Log($"TABLETOP_SMOOTHING_CHECK {ripple*1000:F3} -> {smoothedError*1000:F3} mm synthetic ripple");
        }

        static ObjectMeshData CheckFusion()
        {
            var box=new Bounds(new Vector3(0,.125f,0),new Vector3(.20f,.19f,.18f));
            var origin=new Vector3(.24f,.8f,1.1f);
            var views=new[]{
                BoxView(box,origin,new Vector3(0,.125f,-.51f),Color.red),
                BoxView(box,origin,new Vector3(.54f,.125f,0),Color.blue)
            };
            Check(views[0].Valid>100&&views[1].Valid>100,"Valid synthetic RGB-D views");
            Check(ObjectMeshFusion.Build(new[]{views[0]},box)==null,"Do not treat one view as multi-view fusion");
            Check(ObjectMeshFusion.ObservationWeight(.45f,1,1)>
                ObjectMeshFusion.ObservationWeight(1.1f,.4f,1)&&
                ObjectMeshFusion.ObservationWeight(.45f,1,.7f)<ObjectMeshFusion.ObservationWeight(.45f,1,1),
                "Near, face-on measurements have more weight, and silhouette samples have less");
            foreach(var view in views)
                for(int i=0;i<view.Colors.Length;i++) view.Colors[i].a=0;
            var withoutColor=ObjectMeshFusion.Build(views,box);
            Check(withoutColor!=null&&withoutColor.Indices.Length>100&&withoutColor.Colors[0].r>0,
                "Valid depth produces geometry even without RGB");
            for(int v=0;v<views.Length;v++)
                for(int i=0;i<views[v].Colors.Length;i++)
                    if(views[v].Depth[i]>0) views[v].Colors[i]=v==0?(Color32)Color.red:(Color32)Color.blue;
            var mesh=ObjectMeshFusion.Build(views,box);
            Check(mesh!=null&&mesh.Indices.Length>100&&mesh.Vertices.Length<mesh.Indices.Length&&
                mesh.Colors.Length==mesh.Vertices.Length,"Extract a single indexed mesh");
            int front=0,side=0,back=0;
            foreach(Vector3 p in mesh.Vertices)
            {
                if(Mathf.Abs(p.x)<.05f&&Mathf.Abs(p.z-box.min.z)<.008f) front++;
                if(Mathf.Abs(p.z)<.05f&&Mathf.Abs(p.x-box.max.x)<.008f) side++;
                if(Mathf.Abs(p.x)<.05f&&Mathf.Abs(p.z-box.max.z)<.008f) back++;
            }
            Check(front>20&&side>20&&back==0,"Both observed sides contribute; no invented occluded back");
            int oldVertexCount=mesh.Vertices.Length,oldIndexCount=mesh.Indices.Length;
            Array.Resize(ref mesh.Vertices,oldVertexCount+3);Array.Resize(ref mesh.Colors,oldVertexCount+3);
            Array.Resize(ref mesh.Indices,oldIndexCount+3);
            mesh.Vertices[oldVertexCount]=Vector3.one;
            mesh.Vertices[oldVertexCount+1]=Vector3.one+Vector3.right*.003f;
            mesh.Vertices[oldVertexCount+2]=Vector3.one+Vector3.up*.003f;
            for(int i=0;i<3;i++) mesh.Indices[oldIndexCount+i]=oldVertexCount+i;
            mesh=ObjectMeshFusion.RemoveFragments(mesh);
            Check(mesh.Indices.Length==oldIndexCount&&mesh.Vertices.Length<=oldVertexCount,
                "Remove isolated fragments while retaining the reconstructed surface");
            var angle=new Vector3(0,.125f,-.51f);
            var worldToColor=Matrix4x4.Translate(-(origin+angle));
            var frame=ObjectColorFrame.Create(worldToColor,origin+angle,new Vector4(.5f,.5f,.86f,.86f),false,origin,.16f,.30f,128,128);
            frame.Pixels=new Color32[frame.Width*frame.Height];
            for(int i=0;i<frame.Pixels.Length;i++) frame.Pixels[i]=new Color32((byte)(i%2==0?240:20),40,80,255);
            views[0].ColorFrame=frame;
            var textured=ObjectColorTexture.Apply(mesh,views);
            int projected=textured.Texture==null?0:Array.FindAll(textured.Texture.Uv,uv=>uv.x>=0).Length;
            int fallback=textured.Texture==null?0:Array.FindAll(textured.Texture.Uv,uv=>uv.x<0).Length;
            Check(textured.Texture!=null&&textured.Texture.Uv.Length==textured.Vertices.Length&&
                projected>0&&fallback>0&&
                textured.Indices.Length==mesh.Indices.Length,
                $"Use photograph UVs on visible geometry and keep fallback ({projected} projected, {fallback} fallback)");
            var matching=BoxView(box,origin,angle,Color.red);
            matching.ColorFrame=frame;
            var blended=ObjectColorTexture.Apply(mesh,new[]{views[0],matching});
            Check(blended.Texture!=null&&blended.Texture.BlendedTexels>100&&blended.Indices.Length==mesh.Indices.Length,
                "Bake overlapping photos into the texture while preserving all faces");
            var mismatchedFrame=ObjectColorFrame.Create(worldToColor,origin+angle,new Vector4(.5f,.5f,.86f,.86f),
                false,origin,.16f,.30f,128,128,50);
            mismatchedFrame.Pixels=new Color32[frame.Pixels.Length];
            Array.Fill(mismatchedFrame.Pixels,new Color32(0,255,0,255));
            matching.ColorFrame=mismatchedFrame;
            var mismatched=ObjectColorTexture.Apply(mesh,new[]{views[0],matching});
            Check(mismatched.Texture!=null&&mismatched.Texture.BlendedTexels==0,
                "Reject competing colors that disagree even after exposure and position correction");
            var steadierView=ObjectColorTexture.Apply(mesh,new[]{matching,views[0]});
            Check(steadierView.Texture!=null&&Array.Exists(steadierView.Texture.Uv,uv=>uv.x>.5f)&&
                !Array.Exists(steadierView.Texture.Uv,uv=>uv.x>=0&&uv.x<.5f),
                "Steady photos win over a fast-moving view of the same face regardless of capture order");
            matching.Depth=new float[matching.Depth.Length];
            var occluded=ObjectColorTexture.Apply(mesh,new[]{views[0],matching});
            Check(occluded.Texture!=null&&occluded.Texture.BlendedTexels==0,
                "Depth rejection prevents a hidden photo from entering the blend");
            return textured;
        }

        static void CheckScanCleanup()
        {
            var box=new Bounds(new Vector3(0,.125f,0),new Vector3(.20f,.19f,.18f));
            var origin=new Vector3(.24f,.8f,1.1f);
            Vector3 falseHit=new Vector3(0,.125f,-.151f);
            var ghost=new Bounds(falseHit,new Vector3(.034f,.058f,.004f));
            var first=BoxView(box,origin,new Vector3(0,.125f,-.55f),Color.red,ghost);
            var left=BoxView(box,origin,new Vector3(-.37f,.125f,-.48f),Color.blue);
            var right=BoxView(box,origin,new Vector3(.37f,.125f,-.48f),Color.green);
            first.Azimuth=0;left.Azimuth=10;right.Azimuth=2;
            var views=new[]{first,left,right};
            var cleanup=new ObjectScanCleanup(views);
            var samples=new[]{
                new SurfacePoint {position=falseHit},
                new SurfacePoint {position=new Vector3(0,.125f,box.min.z)},
                new SurfacePoint {position=new Vector3(0,.125f,box.max.z)}
            };
            var kept=cleanup.FilterPoints(samples);
            Check(kept.Length==2&&kept[0].position==samples[1].position&&kept[1].position==samples[2].position,
                "Independent clear views remove a false layer but keep the real and occluded surfaces");
            Check(new ObjectScanCleanup(new[]{first,left}).FilterPoints(samples).Length==3,
                "One view that sees through a candidate cannot reject it by itself");
            var bounds=box;bounds.Encapsulate(ghost.min);
            int center=(first.Height/2)*first.Width+first.Width/2;
            var clean=cleanup.FilterViews(ref bounds);
            Check(first.Depth[center]>0&&clean[0].Depth[center]==0&&clean[0].Valid>100&&bounds.min.z>ghost.max.z,
                $"Remove contaminated keyframe pixels and tighten the scan bounds without changing the input ({first.Depth[center]:F3}, {clean[0].Depth[center]:F3}, {clean[0].Valid}, {bounds.min.z:F3})");
            var mesh=ObjectMeshFusion.Build(views,box);
            Check(mesh!=null&&Array.Exists(mesh.Vertices,p=>Mathf.Abs(p.z-box.min.z)<.01f)&&
                !Array.Exists(mesh.Vertices,p=>p.z<ghost.max.z),
                "The fused mesh excludes the false layer");

            var cluster=new SurfacePoint[102];
            for(int i=0;i<100;i++) cluster[i].position=new Vector3(i%10*.008f,.12f,i/10*.008f);
            cluster[100].position=new Vector3(-.12f,.25f,-.12f);
            cluster[101].position=cluster[100].position+Vector3.right*.007f;
            Check(new ObjectScanCleanup(Array.Empty<ObjectDepthView>()).FilterPoints(cluster).Length==100,
                "Drop a small disconnected speck cluster while keeping the main surface");
        }

        static void CheckTemporalDepthFusion()
        {
            var box=new Bounds(new Vector3(0,.125f,0),new Vector3(.20f,.19f,.18f));
            var origin=new Vector3(.24f,.8f,1.1f);
            var anchor=BoxView(box,origin,new Vector3(0,.125f,-.55f),Color.red);
            var left=BoxView(box,origin,new Vector3(-.018f,.125f,-.55f),Color.red);
            var right=BoxView(box,origin,new Vector3(.018f,.125f,-.55f),Color.red);
            int center=anchor.Height/2*anchor.Width+anchor.Width/2;
            float actual=anchor.Depth[center];
            Check(TemporalDepthFusion.FrameCount(null)==0&&TemporalDepthFusion.FrameCount(anchor)==1,
                "Capture guidance starts at the number of retained frames");
            anchor.Depth[center]+=.018f;
            anchor.Depth[center+1]=0;
            TemporalDepthFusion.Keep(anchor,left,false);
            var oneRepeat=TemporalDepthFusion.Refine(anchor);
            Check(oneRepeat.Depth[center]==anchor.Depth[center]&&TemporalDepthFusion.FrameCount(anchor)==2,
                "A single conflicting frame cannot move the anchor surface and only advances guidance to two");
            TemporalDepthFusion.Keep(anchor,right,false);
            Check(TemporalDepthFusion.FrameCount(anchor)==3,"An anchor retains depth from more than one repeat");
            var third=BoxView(box,origin,new Vector3(-.026f,.125f,-.55f),Color.red);
            var dissent=BoxView(box,origin,new Vector3(.026f,.125f,-.55f),Color.red);
            for(int i=0;i<dissent.Depth.Length;i++)
                if(dissent.Depth[i]>0) dissent.Depth[i]+=.024f;
            TemporalDepthFusion.Keep(anchor,third,false);
            TemporalDepthFusion.Keep(anchor,dissent,false);
            var combined=TemporalDepthFusion.Refine(anchor);
            Check(Mathf.Abs(combined.Depth[center]-actual)<.002f&&Mathf.Abs(anchor.Depth[center]-actual)>.017f&&
                combined.Depth[center+1]==0&&TemporalDepthFusion.FrameCount(anchor)==TemporalDepthFusion.FramesPerView,
                "A majority of the four reprojected repeats rejects both a dissenting view and an 18 mm spike");
            var replacement=BoxView(box,origin,new Vector3(0,.125f,-.55f),Color.red);
            TemporalDepthFusion.Keep(replacement,anchor,true);
            Check(TemporalDepthFusion.FrameCount(replacement)==TemporalDepthFusion.FramesPerView,
                "Compatible repeats survive keyframe replacement within the cap");
            Debug.Log($"TABLETOP_TEMPORAL_CHECK {Mathf.Abs(anchor.Depth[center]-actual)*1000:F3} -> {Mathf.Abs(combined.Depth[center]-actual)*1000:F3} mm synthetic depth spike");
        }

        static void CheckScanSupportPlane()
        {
            const int side=56;
            var frame=new CaptureSample[side*side];
            var crop=new Vector3(.2f,.3f,1.1f);
            for(int y=0;y<side;y++)
            for(int x=0;x<side;x++)
            {
                float dx=(x-27.5f)*.012f,dz=(y-27.5f)*.012f;
                float noise=((x+y)%5-2)*.0015f;
                float h=.038f+.07f*dx-.05f*dz;
                // A thin object can fill the entire crop without contributing to the plane fit.
                if(Mathf.Max(Mathf.Abs(dx),Mathf.Abs(dz))<.13f) h+=.024f;
                Vector3 point=crop+new Vector3(dx,h+noise,dz);
                frame[y*side+x]=new CaptureSample {
                    position=new Vector4(point.x,point.y,point.z,-1)
                };
            }
            var scratch=new List<Vector3>();
            var plane=ScanSupportPlane.Fit(frame,side,side,crop,.13f,true,scratch);
            var floorGhost=new Vector3(.08f,.038f+.07f*.08f+.015f,0);
            var leg=new Vector3(.065f,.038f+.07f*.065f+.012f,0);
            var book=new Vector3(0,.057f,0);
            Check(plane.Inliers>100&&TabletopGeometry.IncludesObjectPoint(floorGhost,.13f,.30f,Vector3.up)&&
                !TabletopGeometry.IncludesObjectPoint(floorGhost,.13f,.30f,Vector3.up,plane),
                "Fit the tilted floor outside the object and reject the horizontal floor ghost above the old cutoff");
            Check(TabletopGeometry.IncludesObjectPoint(leg,.13f,.30f,Vector3.right,plane)&&
                TabletopGeometry.IncludesObjectPoint(book,.13f,.12f,Vector3.up,plane),
                "Preserve a vertical leg and the top of a thin object above the support");
            var points=new[]{
                new SurfacePoint {position=floorGhost,normal=Vector3.up},
                new SurfacePoint {position=leg,normal=Vector3.right}
            };
            var filtered=new ObjectScanCleanup(Array.Empty<ObjectDepthView>()).FilterPoints(points,plane,.30f);
            Check(filtered.Length==1&&filtered[0].position==leg,
                "Remove floor points added before the plane became available");
            Debug.Log($"TABLETOP_SCAN_SUPPORT_CHECK {plane.Inliers} synthetic floor observations, floor rejected and object retained");
        }

        static void CheckPlanarSurface()
        {
            const int side=17;
            const float step=.005f;
            var positions=new Vector3[side*side];
            var triangles=new List<int>();
            for(int y=0;y<side;y++)
            for(int x=0;x<side;x++)
            {
                int index=y*side+x;
                float ripple=.0022f*Mathf.Sin(x*.42f)*Mathf.Sin(y*.44f);
                positions[index]=new Vector3(x*step,y*step,.17f*x*step+ripple);
                if(x==0||y==0) continue;
                int previous=index-side;
                triangles.AddRange(new[]{previous-1,previous,index,previous-1,index,index-1});
            }
            var plain=new ObjectMeshData {Vertices=(Vector3[])positions.Clone(),Indices=triangles.ToArray()};
            var refined=new ObjectMeshData {Vertices=(Vector3[])positions.Clone(),Indices=triangles.ToArray()};
            MeshBoundaryRepair.Complete(plain,step);
            MeshBoundaryRepair.Complete(refined,step,refinePlanes:true);
            float plainError=0,refinedError=0;
            int count=0;
            for(int y=0;y<side;y++)
            for(int x=0;x<side;x++)
            {
                int index=y*side+x;
                if(x==0||y<=1||x==side-1||y==side-1)
                    Check(refined.Vertices[index]==positions[index],"Planar fit keeps open edges and the placement base fixed");
                if(x<=2||y<=2||x>=side-3||y>=side-3) continue;
                plainError+=Mathf.Abs(plain.Vertices[index].z-.17f*plain.Vertices[index].x);
                refinedError+=Mathf.Abs(refined.Vertices[index].z-.17f*refined.Vertices[index].x);
                count++;
            }
            Check(refinedError<plainError*.55f&&refined.Indices.Length==plain.Indices.Length,
                $"Flatten a tilted, observed planar patch before texture baking ({plainError/count*1000:F3} -> {refinedError/count*1000:F3} mm)");
            Debug.Log($"TABLETOP_PLANAR_CHECK {plainError/count*1000:F3} -> {refinedError/count*1000:F3} mm mean error on a synthetic tilted plane");
        }

        static void CheckCurvedSurface()
        {
            const int sides=40,rings=16;
            const float radius=.031f,step=.005f;
            var positions=new Vector3[sides*rings];
            var triangles=new List<int>();
            for(int y=0;y<rings;y++)
            for(int x=0;x<sides;x++)
            {
                float angle=x*2*Mathf.PI/sides;
                int index=y*sides+x;
                positions[index]=new Vector3(radius*Mathf.Cos(angle),y*step,radius*Mathf.Sin(angle));
                if(y==0) continue;
                int next=y*sides+(x+1)%sides;
                triangles.AddRange(new[]{index-sides,index,next,next-sides,index-sides,next});
            }
            var plain=new ObjectMeshData {Vertices=(Vector3[])positions.Clone(),Indices=triangles.ToArray()};
            var refined=new ObjectMeshData {Vertices=(Vector3[])positions.Clone(),Indices=triangles.ToArray()};
            MeshBoundaryRepair.Complete(plain,step);
            MeshBoundaryRepair.Complete(refined,step,refinePlanes:true);
            float maximumMove=0;
            for(int i=0;i<positions.Length;i++)
                maximumMove=Mathf.Max(maximumMove,Vector3.Distance(plain.Vertices[i],refined.Vertices[i]));
            Check(maximumMove<.0005f,"Do not turn a small cylinder into a set of flat faces");
            int spike=8*sides+14;
            Vector3 normal=new Vector3(positions[spike].x,0,positions[spike].z).normalized;
            refined.Vertices=(Vector3[])positions.Clone();
            refined.Indices=triangles.ToArray();
            refined.Vertices[spike]+=normal*.007f;
            MeshBoundaryRepair.Complete(refined,step,refinePlanes:true);
            float remaining=Vector3.Dot(refined.Vertices[spike]-positions[spike],normal);
            Check(remaining<.004f&&refined.Vertices[0]==positions[0],
                $"Suppress a local bump on a cylinder while keeping its lower rim ({remaining*1000:F2} mm)");
            Debug.Log($"TABLETOP_CURVE_DETAIL_CHECK 7.000 -> {remaining*1000:F3} mm synthetic curved-surface bump");
        }

        static void CheckFaceCoverage()
        {
            var coverage=new ScanFaceCoverage();
            Vector3[] sides={Vector3.right,Vector3.forward,Vector3.left,Vector3.back};
            int retained=TemporalDepthFusion.FramesPerView;
            float interval=ScanFaceCoverage.MinimumObservationInterval+.03f;
            foreach(Vector3 side in sides)
            {
                coverage.Observe(side,100,0,retained,1);
                coverage.Observe(side,100,0,retained,1.04f);
            }
            Check(!coverage.Complete&&coverage.CompletedFaces==0&&coverage.Percent==10,
                "Closely spaced observations cannot immediately fill a face");
            foreach(Vector3 side in sides)
                for(int i=1;i<ScanFaceCoverage.ObservationsPerFace;i++)
                    coverage.Observe(side,100,0,retained,1+i*interval);
            Check(!coverage.Complete&&coverage.CompletedFaces==4&&coverage.Percent==80,
                "All four side regions account for 80 percent and cannot finish the scan");
            coverage.Observe(Vector3.up,12,12,retained,10);
            coverage.Observe(Vector3.down,100,100,retained,10);
            coverage.Observe(Vector3.up,100,100,0,10);
            Check(coverage.Percent==80,"Sparse data and bottom views cannot mark the top complete");
            for(int i=0;i<12;i++)
                coverage.Observe(Vector3.up,100,100,retained-1,10+i*interval);
            Check(!coverage.Complete&&coverage[ScanFaceCoverage.Top]==.875f,
                "Even many observations cannot complete a face without a stable retained group");
            coverage.Observe(Vector3.up,100,100,retained,20);
            Check(coverage.Complete&&coverage.CompletedFaces==5&&coverage.Percent==100,
                "Finish after the top and four side regions have enough observations");
            Check(TabletopGeometry.ViewSector(Vector3.up*.6f,.15f)>=TabletopGeometry.ViewSectors,
                "Overhead depth frames enter the upper fusion band");
            coverage.Reset();
            Check(!coverage.Complete&&coverage.Percent==0,"A new object resets every face");
            coverage.Observe(Vector3.up,100,100,retained,1);
            Check(coverage[ScanFaceCoverage.Top]==.125f,"A new object resets the observation timing");
        }

        static void CheckDepthCrackRepair()
        {
            var box=new Bounds(new Vector3(0,.125f,0),new Vector3(.20f,.19f,.18f));
            var origin=new Vector3(.24f,.8f,1.1f);
            var first=BoxView(box,origin,new Vector3(0,.125f,-.55f),Color.red);
            var second=BoxView(box,origin,new Vector3(.35f,.125f,-.45f),Color.blue);
            first.Azimuth=0;second.Azimuth=2;
            int crack=first.Height/2*first.Width+first.Width/2;
            int opening=crack+8;
            first.Depth[crack]=first.SceneDepth[crack]=0;
            first.Depth[crack+1]=first.SceneDepth[crack+1]=0;
            first.SceneDepth[opening]=first.Depth[opening]+.10f;
            first.Depth[opening]=0;
            var bounds=box;
            var cleaned=new ObjectScanCleanup(new[]{first,second}).FilterViews(ref bounds,true);
            Check(first.Depth[crack]==0&&cleaned[0].Depth[crack]>0&&cleaned[0].Depth[crack+1]>0&&cleaned[0].Depth[opening]==0,
                "Interpolate a two-pixel crack while preserving a ray through a real opening");
        }

        static void CheckCloseLayerCarving()
        {
            var box=new Bounds(new Vector3(0,.125f,0),new Vector3(.20f,.19f,.18f));
            var origin=new Vector3(.24f,.8f,1.1f);
            var duplicate=new Bounds(new Vector3(0,.125f,-.104f),new Vector3(.045f,.066f,.002f));
            var views=new[]{
                BoxView(box,origin,new Vector3(0,.125f,-.55f),Color.red,duplicate),
                BoxView(box,origin,new Vector3(-.28f,.125f,-.49f),Color.blue),
                BoxView(box,origin,new Vector3(.28f,.125f,-.49f),Color.green)
            };
            var bounds=box;bounds.Encapsulate(duplicate);
            var baseline=ObjectMeshFusion.Build(views,bounds);
            views[0].Azimuth=0;views[1].Azimuth=11;views[2].Azimuth=1;
            var filteredBounds=bounds;
            var filtered=new ObjectScanCleanup(views).FilterViews(ref filteredBounds);
            int center=views[0].Height/2*views[0].Width+views[0].Width/2;
            Check(filtered[0].Depth[center]>0,"The close layer survives initial point filtering");
            var carved=ObjectMeshFusion.Build(views,bounds);
            Check(baseline!=null&&carved!=null,"Reconstruct both synthetic scan variants");
            int oldLayer=Array.FindAll(baseline.Vertices,OnDuplicate).Length;
            int newLayer=Array.FindAll(carved.Vertices,OnDuplicate).Length;
            Check(oldLayer>8&&newLayer<oldLayer/2&&
                Array.Exists(carved.Vertices,p=>Mathf.Abs(p.x)<.03f&&Mathf.Abs(p.z-box.min.z)<.008f),
                $"Depth refinement and fusion remove a close duplicate without losing the true face ({oldLayer} → {newLayer} vertices)");
            bool OnDuplicate(Vector3 p)=>Mathf.Abs(p.x)<.017f&&Mathf.Abs(p.y-.125f)<.025f&&p.z<-.101f;
        }

        static ObjectDepthView BoxView(Bounds local,Vector3 origin,Vector3 camera,Color color,Bounds? ghost=null)
        {
            const int size=80;
            var points=new CaptureSample[size*size];
            Quaternion rotation=Quaternion.LookRotation(local.center-camera);
            Matrix4x4 projection=Matrix4x4.Perspective(60,1,.1f,4)*
                Matrix4x4.TRS(camera+origin,rotation,new Vector3(1,1,-1)).inverse;
            float tangent=Mathf.Tan(30*Mathf.Deg2Rad);
            for(int y=0;y<size;y++)
            for(int x=0;x<size;x++)
            {
                var forward=new Vector3(((x+.5f)/size*2-1)*tangent,((y+.5f)/size*2-1)*tangent,1);
                var ray=new Ray(camera,rotation*forward);
                bool hits=local.IntersectRay(ray,out float distance);
                if(ghost.HasValue&&ghost.Value.IntersectRay(ray,out float falseDistance)&&(!hits||falseDistance<distance))
                {
                    distance=falseDistance;hits=true;
                }
                if(!hits) continue;
                Vector3 p=ray.GetPoint(distance)+origin;
                points[y*size+x]=new CaptureSample {
                    position=new Vector4(p.x,p.y,p.z,1),normalRadius=Vector3.forward,color=color
                };
            }
            return ObjectDepthView.Capture(points,size,size,projection,origin,.16f,.30f);
        }
    }
}
