using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Linq;
using System.Threading.Tasks;
using UnityEngine;

namespace RoomScan
{
    [DefaultExecutionOrder(-20)]
    public sealed class TabletopStudy : MonoBehaviour
    {
        public ScanSession Session;
        public OVRCameraRig Rig;
        public PointCloudDisplay Display;
        public MeshFilter MeshDisplay;
        Mesh fusedMesh;
        Material meshMaterial;
        Texture2D meshTexture;
        readonly Dictionary<int,ObjectDepthView> depthViews=new Dictionary<int,ObjectDepthView>();
        readonly Dictionary<int,ObjectDepthView> colorViews=new Dictionary<int,ObjectDepthView>();

        enum Stage { Home, TestHistory, TestResults, Inventory, Rename, DeleteConfirm, ScanPoint, PlacementSurface, Crop, Capture, Review, ScanComplete, Ready, Practice, EdgeSelection, EdgePractice, Measure, Trial, Busy }
        public enum HomeMode { Scan, Placement, Test }
        Stage stage;
        public bool Active { get; private set; }
        public bool ScansObject=>stage==Stage.Capture;
        public bool OnHome=>stage==Stage.Home;
        public bool OnInventory=>stage==Stage.Inventory;
        public const int InventoryColumns=3,InventoryPageSize=6;
        public IReadOnlyList<TabletopFiles.CatalogItem> Inventory=>inventory;
        public int SelectedObject { get; private set; }
        public int InventoryPage=>SelectedObject/InventoryPageSize;
        public int TotalInventoryPages=>(inventory.Length+InventoryPageSize-1)/InventoryPageSize;
        public Color32[][] InventoryThumbnails { get; private set; }
        TabletopFiles.CatalogItem[] inventory=Array.Empty<TabletopFiles.CatalogItem>();
        bool inventoryStickLatched,pageStickLatched;
        public bool ManagingInventory { get; private set; }
        public int MarkedCount=>markedObjects.Count;
        public bool IsMarked(string id)=>markedObjects.Contains(id);
        readonly HashSet<string> markedObjects=new HashSet<string>();
        TouchScreenKeyboard nameKeyboard;
        string[] pendingObjectIds;
        int thumbnailRequest;
        readonly Dictionary<string,Color32[]> thumbnailCache=new Dictionary<string,Color32[]>();
        public HomeMode SelectedHomeMode { get; private set; }
        public bool TestFlow=>SelectedHomeMode==HomeMode.Test;
        bool homeStickLatched;
        public string HomeFeedback=>feedback;
        public string SpatialCue { get; private set; }
        public Vector3 SpatialCuePosition { get; private set; }
        public int RulerLabelCount { get; private set; }
        public Vector3 RulerLabelOrigin { get; private set; }
        public bool ShowsCurrentHeight { get; private set; }
        public float CurrentHeight { get; private set; }
        public Color HeightGuideColor { get; private set; }
        bool SelectingSurface=>stage==Stage.ScanPoint||stage==Stage.PlacementSurface;
        bool SelectingTestFloor=>stage==Stage.PlacementSurface&&TestFlow;
        bool PlacementSurfacePicker=>stage==Stage.PlacementSurface&&!TestFlow;
        public string StageName=>stage.ToString();
        const int PreviewPointLimit=14000;
        const int TestHistoryPageSize=4;
        public int PointCount=>(IsScanPreview?cleanPreview??objectMap:objectMap)?.Points.Count??0;
        public int VisiblePointCount=>Display!=null?Display.VisiblePoints:0;
        public int ScanViewCount=>depthViews.Count;
        public Vector4 DepthCrop=>new Vector4(cropBottom.x,cropBottom.z,cropBottom.y,cropHalfWidth);
        public float DepthCropHeight=>cropHeight;
        public int MeshTriangleCount=>asset?.mesh?.Indices.Length/3??0;
        public bool WantsDepth=>ScansObject||(SelectingSurface&&!SelectingTestFloor||stage==Stage.EdgeSelection)&&!tableDepthPaused;
        bool CanSavePartial=>objectMap?.Points.Count>=12&&depthViews.Count>0;
        bool ScanReady=>CanSavePartial&&scanCoverage.Complete;

        ScanMap objectMap;
        ScanMap cleanPreview;
        Task previewWork;
        int cleanedRevision=-1,viewRevision,cleanedViewRevision=-1;
        float nextCleanup,nextSupportCheck;
        ScanSupportPlane scanSupport;
        readonly List<Vector3> supportSamples=new List<Vector3>();
        bool IsScanPreview=>stage==Stage.Capture||stage==Stage.Review||stage==Stage.ScanComplete;
        readonly ScanFaceCoverage scanCoverage=new ScanFaceCoverage();
        ScanCoverageGuide coverageGuide;
        bool cylinderGuide;
        float scanCompletedAt;
        TabletopFiles.ObjectScan asset;
        Bounds objectBounds;
        Vector2[] baseOutline;
        TabletopGeometry.PlacementFootprint placementFootprint;
        Vector3 surfaceInput,grabStartSurfaceInput;
        bool surfaceAxisLocked,grabStartAxisLocked;
        float heightRulerUntil,nextHeightPulse;
        static readonly float[] HeightPulse={0,.24f,.17f,0};
        static readonly float[] MajorHeightPulse={0,.58f,.43f,.15f,0};
        int previewSector;
        readonly int[] regionPreviewCounts=new int[TabletopGeometry.RegionCount];
        readonly int[] sectorPreviewCounts=new int[TabletopGeometry.ViewSectors];
        readonly float[] nextViewCheck=new float[TabletopGeometry.ViewSectors*2];
        readonly float[] nextColorCheck=new float[TabletopGeometry.ViewSectors];
        Ray tableRay,previewRay;
        Vector3 tablePreview;
        float tablePreviewAt=-10;
        bool tablePreviewIsFloor;
        bool tableDepthPaused,controllerTracked,aimsAtObject,floorMode,supportIsFloor,reselectingSurface,resumeForAssist;
        TabletopGeometry.PlacementSurfaceMode surfaceMode;
        TabletopGeometry.TableHeightMode tableHeightMode;
        float? chosenFloorY;
        float FloorY=>Rig.trackingSpace.position.y;
        float SupportReach=>supportIsFloor?3.2f:2.2f;
        float ScanReach=>scanOnFloor?3.2f:2.2f;
        bool scanOnFloor;
        Vector3 scanPoint;
        string SupportName=>supportIsFloor?"바닥":"상판";
        readonly List<float> tableHeights=new List<float>();
        bool lookingForTable,tableSet,cropSet,grabbing,releaseUsed,surfaceMissed;
        string timedCue;
        Vector3 timedCuePosition;
        float timedCueEnd;
        bool inputArmed,axisLatched,grabWasPlaced;
        int participant=1,trialNumber;
        float cropHalfWidth,cropHeight,nextAxis,nextRefresh,tableDeadline;
        int sizePreset;
        static readonly (string name,float halfWidth,float height)[] CropSizes={
            ("소형",.13f,.36f),("납작한 물체",.19f,.12f),("중형",.30f,.60f),("대형",.58f,1.20f)
        };
        Vector3 tableTarget,cropBottom,bottom,startBottom,grabOffset,grabStartBottom;
        float grabDistance,grabStartYaw,yaw;
        float referenceY;
        bool assisted;
        Vector3? firstEdgePoint;
        TabletopGeometry.PlacementEdge placementEdge;
        bool snapToEdgeLine;
        Stage edgeMenu;
        int drawnRevision=-1;
        string feedback="",runId,trialCsv;
        PlacementTrial trial;
        TabletopFiles.TestRun[] testRuns=Array.Empty<TabletopFiles.TestRun>();
        int historyIndex,resultIndex;
        bool resultStickLatched;
        ScanAnchorService.ReferenceResult placementAnchor;
        string anchorSpace;
        LineRenderer aim,reticle,box,target,snapGuide,footprint,heightRuler,heightTrail,centreGuide;
        LineRenderer edgeSegment,edgeBefore,edgeAfter,edgeMarker;
        Vector3 relocatedPreview;
        static readonly Color AimColor=new Color(.82f,.83f,.85f,.85f);
        static readonly Color ReadyColor=new Color(.38f,1,.72f,.96f);
        static readonly Color TargetColor=new Color(1,.78f,.21f,.95f);
        Material lines;
        Material dashedLines;
        Texture2D dashTexture;
        readonly Vector3[] corners=new Vector3[8];
        static readonly int[] BoxPath={0,1,2,3,0,4,5,1,5,6,2,6,7,3,7,4};
        const string CsvHeader="run,participant,order,trial,condition,object_id,rgb,elapsed_s,regrabs,snaps,horizontal_error_m,vertical_error_m,vertical_signed_m,final_x_m,final_y_m,final_z_m,final_yaw_deg,target_x_m,target_z_m,detected_table_y_m,measured_table_y_m,manual_height_cm,support,target_height_cm,target_y_m,first_release_s,grabs,move_actions,turn_actions,rotation_resets,releases,adjustments,height_order";

        string Root=>Path.Combine(Application.persistentDataPath,"Tabletop");
        string Objects=>Path.Combine(Root,"Objects");
        string Trials=>Path.Combine(Root,"Trials");
        string LayoutPath=>Path.Combine(Root,"Placement.json");

        public void Open()
        {
            Active=true;
            Session.Display.gameObject.SetActive(false);
            if(aim==null) CreateGuides();
            Go(Stage.Home);
        }

        void Go(Stage next,string message="")
        {
            stage=next;feedback=message;lookingForTable=false;grabbing=false;
            if(next!=Stage.Inventory) thumbnailRequest++;
            surfaceMissed=false;timedCueEnd=0;heightRulerUntil=0;SpatialCue=null;
            if(next==Stage.Home) homeStickLatched=true;
            if(next==Stage.TestHistory||next==Stage.TestResults) resultStickLatched=true;
            if(next!=Stage.PlacementSurface) reselectingSurface=resumeForAssist=false;
            tableDepthPaused=false;tablePreviewAt=-10;
            Session.InvalidatePendingObservations();
            bool showingObject=next==Stage.Practice||next==Stage.EdgePractice||next==Stage.Trial||
                next==Stage.PlacementSurface&&reselectingSurface;
            bool meshed=showingObject&&fusedMesh!=null;
            Display.gameObject.SetActive(IsScanPreview||showingObject&&!meshed);
            MeshDisplay.gameObject.SetActive(meshed);
            drawnRevision=-1;
            Debug.Log("TABLETOP_UI_STEP "+next);
        }

        public void HandleInput(QuestControls.State down,QuestControls.State held)
        {
            if(stage==Stage.Rename) { PollNameKeyboard();return; }
            bool hasRay=TryAim(out Ray ray);
            controllerTracked=hasRay;
            if(Application.platform==RuntimePlatform.Android&&!OVRManager.hasInputFocus)
            {
                if(stage==Stage.Trial&&trial.Started) ResetTrial("앱 입력이 끊겨 이번 시도를 다시 시작합니다");
                if(grabbing) CancelGrab();
                inputArmed=false;
                return;
            }
            if(!held.RightTrigger) inputArmed=true;
            bool select=down.RightTrigger&&inputArmed&&hasRay;
            switch(stage)
            {
                case Stage.Home:
                    float homeAxis=held.LeftAxis.x;
                    if(Mathf.Abs(homeAxis)<.35f) homeStickLatched=false;
                    if(!homeStickLatched&&Mathf.Abs(homeAxis)>.55f)
                    {
                        homeStickLatched=true;
                        SelectedHomeMode=(HomeMode)Mathf.Clamp((int)SelectedHomeMode+(homeAxis>0?1:-1),0,(int)HomeMode.Test);
                        feedback="";
                    }
                    if(down.A)
                    {
                        if(SelectedHomeMode==HomeMode.Scan) StartScan();
                        else if(TestFlow) _=OpenTestHistory();
                        else _=OpenInventory();
                    }
                    break;
                case Stage.TestHistory:
                    MoveResultSelection(held.LeftAxis.y,testRuns.Length,ref historyIndex);
                    if(down.B) Go(Stage.Home);
                    else if(down.X) _=OpenInventory();
                    else if(down.A&&testRuns.Length>0) ShowTestResults();
                    break;
                case Stage.TestResults:
                    MoveResultSelection(held.LeftAxis.x,testRuns[historyIndex].Rows.Length+1,ref resultIndex);
                    if(down.B||down.A) Go(Stage.TestHistory);
                    break;
                case Stage.Inventory:
                    if(down.B)
                    {
                        if(ManagingInventory) { ManagingInventory=false;markedObjects.Clear();feedback=""; }
                        else if(TestFlow) _=OpenTestHistory();
                        else Go(Stage.Home);
                        break;
                    }
                    if(down.LeftGrip&&!TestFlow)
                    {
                        ManagingInventory=!ManagingInventory;
                        if(!ManagingInventory) markedObjects.Clear();
                        feedback="";
                    }
                    MoveInventory(held.LeftAxis);
                    if(ManagingInventory) ManageInventory(down,held.RightAxis.x);
                    else if(down.X) ChangeInventoryPage(-1);
                    else if(down.Y) ChangeInventoryPage(1);
                    else if(down.A) _=ChooseSavedObject();
                    break;
                case Stage.DeleteConfirm:
                    if(down.B) ReturnToInventory();
                    else if(down.A) _=DeleteObjects();
                    break;
                case Stage.ScanPoint:
                case Stage.PlacementSurface:
                    if(down.B)
                    {
                        if(reselectingSurface) Go(Stage.Practice);
                        else if(stage==Stage.PlacementSurface) _=OpenInventory(asset?.id);
                        else Go(Stage.Home);
                        break;
                    }
                    if(SelectingTestFloor)
                    {
                        if(select||down.A)
                        {
                            if(hasRay&&TabletopGeometry.ProjectToHeight(ray,FloorY,out Vector3 floorPoint,3.2f))
                                SetSupport(floorPoint,true,true);
                            else feedback="오른쪽 컨트롤러로 바닥을 가리키세요.";
                        }
                        break;
                    }
                    if(PlacementSurfacePicker&&!reselectingSurface&&down.Y) { _=RestorePlacement();break; }
                    if(PlacementSurfacePicker&&!reselectingSurface&&down.LeftGrip) { OpenEdgePlacement();break; }
                    if(down.X)
                    {
                        if(PlacementSurfacePicker) surfaceMode=(TabletopGeometry.PlacementSurfaceMode)(((int)surfaceMode+1)%3);
                        else floorMode=!floorMode;
                        lookingForTable=false;tableDepthPaused=false;tablePreviewAt=-10;feedback="";surfaceMissed=false;
                        Session.InvalidatePendingObservations();
                    }
                    if(down.A&&CanUseTrackingFloor)
                    {
                        if(hasRay&&TabletopGeometry.ProjectToHeight(ray,FloorY,out Vector3 point,3.2f))
                            SetSupport(point,true,true);
                        else feedback="오른쪽 컨트롤러를 바닥 쪽으로 기울여 다시 누르세요.";
                        break;
                    }
                    if(reselectingSurface)
                    {
                        if(down.RightGrip&&tableDepthPaused)
                        {
                            tableDepthPaused=false;
                            tablePreviewAt=-10;
                            feedback="";
                        }
                        if(select)
                        {
                            if(HasSupportPreview(ray))
                                SetSupport(tablePreview,tablePreviewIsFloor,false);
                            else if(!tableDepthPaused)
                                feedback="초록색 고리가 보이면 ◒로 확정하세요.";
                        }
                        break;
                    }
                    if(select) RequestSupport(ray);
                    if(lookingForTable&&Time.unscaledTime>=tableDeadline)
                    {
                        lookingForTable=false;surfaceMissed=true;
                    }
                    break;
                case Stage.Crop:
                    if(down.B) { BeginScanPoint();break; }
                    if(down.LeftGrip) feedback=Session.Quest.ToggleColorForCapture();
                    if(down.X) SetCropSize((sizePreset+1)%CropSizes.Length);
                    AdjustCrop(held.LeftAxis);
                    if(select)
                    {
                        if(TabletopGeometry.ProjectToHeight(ray,scanPoint.y,out Vector3 point,ScanReach))
                        { cropBottom=point;cropSet=true;feedback=""; }
                        else feedback="물체 밑면 가운데를 내려다보고 다시 조준하세요";
                    }
                    if(down.A&&cropSet)
                    {
                        Session.Quest.PrepareColor();
                        if(Session.Quest.ColorReady)
                        {
                            objectMap=new ScanMap(TabletopGeometry.ObjectCellSize,PreviewPointLimit);
                            cleanPreview=null;cleanedRevision=-1;viewRevision=0;cleanedViewRevision=-1;nextCleanup=Time.unscaledTime;
                            scanCoverage.Reset();coverageGuide.ResetFill();depthViews.Clear();
                            scanSupport=default;nextSupportCheck=0;
                            colorViews.Clear();
                            Array.Clear(regionPreviewCounts,0,regionPreviewCounts.Length);
                            Array.Clear(sectorPreviewCounts,0,sectorPreviewCounts.Length);
                            Array.Clear(nextViewCheck,0,nextViewCheck.Length);
                            Array.Clear(nextColorCheck,0,nextColorCheck.Length);
                            Go(Stage.Capture);
                        }
                        else feedback=Session.Quest.ColorStatus;
                    }
                    break;
                case Stage.Capture:
                case Stage.Review:
                    if(down.B) { if(cropSet) Go(Stage.Crop);else BeginScanPoint(); }
                    else if(down.A&&cropSet) Go(stage==Stage.Capture?Stage.Review:Stage.Capture);
                    else if(down.X) cylinderGuide=!cylinderGuide;
                    else if(down.RightTrigger&&inputArmed&&CanSavePartial) _=SaveScan(true);
                    break;
                case Stage.ScanComplete:
                    if(down.X) cylinderGuide=!cylinderGuide;
                    if(Time.unscaledTime-scanCompletedAt>=.8f) _=SaveScan();
                    break;
                case Stage.Ready:
                    if(down.B) Go(Stage.Home);
                    else if(down.A) StartPractice();
                    else if(down.Y) OpenEdgePlacement();
                    break;
                case Stage.EdgeSelection:
                    if(down.B) Go(edgeMenu);
                    else if(down.X) BeginEdgeSelection();
                    else if(select) SelectEdgePoint(ray);
                    break;
                case Stage.Measure:
                    SelectParticipant(held.LeftAxis.x);
                    if(down.B) BeginPlacementSurface("",supportIsFloor);
                    else if(down.A)
                    {
                        StartStudy();
                    }
                    break;
                case Stage.Trial:
                case Stage.Practice:
                case Stage.EdgePractice:
                    MoveObject(down,held,hasRay,select,ray);
                    break;
            }
        }

        void StartScan(string message="")
        {
            SelectedHomeMode=HomeMode.Scan;
            asset=null;floorMode=false;SetCropSize(0);
            BeginScanPoint(message);
            Session.Quest.PrepareColor();
        }

        void BeginScanPoint(string message="")
        {
            tableSet=cropSet=false;
            Go(Stage.ScanPoint,message);
        }

        void BeginPlacementSurface(string message="",bool startOnFloor=false)
        {
            reselectingSurface=resumeForAssist=false;
            tableSet=cropSet=false;floorMode=TestFlow||startOnFloor;
            surfaceMode=TabletopGeometry.PlacementSurfaceMode.Automatic;
            if(SelectedHomeMode==HomeMode.Scan) SelectedHomeMode=HomeMode.Placement;
            Go(Stage.PlacementSurface,message);
        }

        bool CanUseTrackingFloor=>PlacementSurfacePicker?
            surfaceMode!=TabletopGeometry.PlacementSurfaceMode.Table:floorMode;
        string SurfaceChoice=>PlacementSurfacePicker?surfaceMode switch {
            TabletopGeometry.PlacementSurfaceMode.Floor=>"바닥",
            TabletopGeometry.PlacementSurfaceMode.Table=>"상판",
            _=>"바닥 또는 상판"
        }:floorMode?"바닥":"상판";
        string TableHeightName=>tableHeightMode switch {
            TabletopGeometry.TableHeightMode.FloorToTable=>"바닥 → 상판",
            TabletopGeometry.TableHeightMode.FloorToObject=>"바닥 → 물체",
            _=>"상판 → 물체"
        };

        void RequestSupport(Ray ray)
        {
            tableDepthPaused=false;surfaceMissed=false;
            tableRay=ray;lookingForTable=true;tableDeadline=Time.unscaledTime+2.5f;
            feedback="";
        }

        bool HasSupportPreview(Ray ray)=>!tableDepthPaused&&Time.unscaledTime-tablePreviewAt<.35f&&
            Vector3.Dot(ray.direction,previewRay.direction)>.989f&&Vector3.Distance(ray.origin,previewRay.origin)<.10f;

        void ReselectPlacementSurface()
        {
            reselectingSurface=true;
            surfaceMode=TabletopGeometry.PlacementSurfaceMode.Automatic;
            Go(Stage.PlacementSurface);
        }

        void SetCropSize(int preset)
        {
            sizePreset=preset;
            cropHalfWidth=CropSizes[preset].halfWidth;
            cropHeight=CropSizes[preset].height;
            feedback="";
        }

        void AdjustCrop(Vector2 axis)
        {
            if(Mathf.Max(Mathf.Abs(axis.x),Mathf.Abs(axis.y))<.55f||Time.unscaledTime<nextAxis) return;
            if(Mathf.Abs(axis.x)>=Mathf.Abs(axis.y))
                cropHalfWidth=Mathf.Clamp(cropHalfWidth+Mathf.Sign(axis.x)*.01f,.05f,.90f);
            else
                cropHeight=Mathf.Clamp(cropHeight+Mathf.Sign(axis.y)*.02f,.06f,1.50f);
            nextAxis=Time.unscaledTime+.11f;
        }

        void SelectParticipant(float axis)
        {
            if(Mathf.Abs(axis)<.35f) axisLatched=false;
            if(axisLatched||Mathf.Abs(axis)<.65f) return;
            participant=Mathf.Clamp(participant+(axis>0?1:-1),1,4);
            axisLatched=true;
        }

        public void ObserveTable(CaptureSample[] frame,int count)
        {
            Ray ray=tableRay;
            if(!lookingForTable&&!TryAim(out ray)) return;
            if(stage==Stage.EdgeSelection)
            {
                if(!TabletopGeometry.FindEdgePoint(frame,count,ray,out Vector3 edgePoint))
                {
                    tablePreviewAt=-10;
                    return;
                }
                tablePreviewAt=Time.unscaledTime;tablePreview=edgePoint;previewRay=ray;
                return;
            }
            Vector3 point;
            bool isFloor;
            if(PlacementSurfacePicker)
            {
                if(!TabletopGeometry.FindPlacementSupport(frame,count,ray,tableHeights,FloorY,surfaceMode,out point,out isFloor))
                {
                    tablePreviewAt=-10;
                    return;
                }
            }
            else
            {
                if(!TabletopGeometry.FindTarget(frame,count,ray,tableHeights,out point,floorMode?(float?)FloorY:null)) return;
                isFloor=floorMode||Mathf.Abs(point.y-FloorY)<=.14f;
            }
            tablePreviewAt=Time.unscaledTime;tablePreview=point;previewRay=ray;tablePreviewIsFloor=isFloor;
            if(lookingForTable) SetSupport(point,isFloor,false);
        }

        void OpenEdgePlacement()
        {
            edgeMenu=stage;
            snapToEdgeLine=true;
            BeginEdgeSelection();
        }

        void BeginEdgeSelection(string message="")
        {
            firstEdgePoint=null;
            Go(Stage.EdgeSelection,message);
        }

        bool HasEdgePreview(Ray ray)=>Time.unscaledTime-tablePreviewAt<.35f&&
            Vector3.Dot(ray.direction,previewRay.direction)>.9995f&&
            Vector3.Distance(ray.origin,previewRay.origin)<.035f;

        void SelectEdgePoint(Ray ray)
        {
            if(tableDepthPaused||!HasEdgePreview(ray))
            {
                tableDepthPaused=false;
                feedback="모서리에 고리가 보이면 다시 누르세요.";
                return;
            }
            if(!firstEdgePoint.HasValue)
            {
                firstEdgePoint=tablePreview;
                feedback="";
                tablePreviewAt=-10;
                return;
            }
            if(!TabletopGeometry.PlacementEdge.TryCreate(firstEdgePoint.Value,tablePreview,out placementEdge))
            {
                feedback="같은 높이에서 12 cm 이상 떨어진 점을 찍으세요.";
                return;
            }
            bottom=placementEdge.End+placementEdge.Direction*.25f+Vector3.up*.08f;
            yaw=0;releaseUsed=false;
            Go(Stage.EdgePractice);
            Debug.Log("TABLETOP_EDGE_READY");
        }

        void SetSupport(Vector3 point,bool floor,bool trackingFloor)
        {
            string surface=floor?"바닥":"상판";
            Debug.Log($"TABLETOP_SUPPORT {stage} {surface} {(trackingFloor?"tracking-floor":"depth")} height={point.y:F3}");
            if(stage==Stage.ScanPoint)
            {
                scanPoint=cropBottom=point;cropSet=true;scanOnFloor=floor;
                Go(Stage.Crop);
                SetTimedCue(point,trackingFloor?"Quest 기준 바닥":surface+" 선택됨");
                return;
            }
            tableSet=true;tableTarget=point;supportIsFloor=floor;
            if(TestFlow)
            {
                Go(Stage.Measure);
                return;
            }
            if(floor) chosenFloorY=point.y;
            tableHeightMode=TabletopGeometry.TableHeightMode.TableToObject;
            if(reselectingSurface)
            {
                assisted|=resumeForAssist;
                surfaceInput=bottom=tableTarget;
                surfaceAxisLocked=assisted;
                releaseUsed=false;
                Go(Stage.Practice);
            }
            else StartPractice();
            if(!floor) SetTimedCue(point,surface+" 선택됨");
        }

        public bool Contains(CaptureSample sample)
            =>TabletopGeometry.IncludesObjectPoint((Vector3)sample.position-cropBottom,cropHalfWidth,cropHeight,sample.normalRadius,scanSupport);

        public void BeginDepthFrame(Vector3 camera,CaptureSample[] frame,int width,int height)
        {
            int sector=TabletopGeometry.ViewSector(camera-cropBottom,cropHeight);
            previewSector=sector<0?-1:sector%TabletopGeometry.ViewSectors;
            if(Time.unscaledTime<nextSupportCheck) return;
            nextSupportCheck=Time.unscaledTime+.65f;
            var candidate=ScanSupportPlane.Fit(frame,width,height,cropBottom,cropHalfWidth,scanOnFloor,supportSamples);
            if(candidate.Inliers<=scanSupport.Inliers*1.15f) return;
            scanSupport=candidate;
            viewRevision++;
        }

        public void IntegratePreview(CaptureSample sample)
        {
            const int perSector=PreviewPointLimit/TabletopGeometry.ViewSectors;
            if(previewSector<0||objectMap.Points.Count>=objectMap.Capacity||sectorPreviewCounts[previewSector]>=perSector) return;
            Vector3 local=(Vector3)sample.position-cropBottom;
            int region=TabletopGeometry.SampleRegion(local,cropHalfWidth,cropHeight);
            if(regionPreviewCounts[region]>=150) return;

            int before=objectMap.Points.Count;
            objectMap.Integrate(local,sample.normalRadius,new Color(sample.color.x,sample.color.y,sample.color.z),sample.normalRadius.w);
            if(objectMap.Points.Count>before)
            {
                regionPreviewCounts[region]++;
                sectorPreviewCounts[previewSector]++;
            }
        }

        public bool ReserveColorFrame(Vector3 camera)
        {
            int sector=TabletopGeometry.ViewSector(camera-cropBottom,cropHeight);
            if(sector<0) return false;
            int azimuth=sector%TabletopGeometry.ViewSectors;
            if(Time.unscaledTime<nextColorCheck[azimuth]) return false;
            nextColorCheck[azimuth]=Time.unscaledTime+(HasSharpPhoto(azimuth)?2f:.65f);
            return true;
        }

        bool HasSharpPhoto(int azimuth)=>colorViews.TryGetValue(azimuth,out var view)&&
            view.ColorFrame.Pixels!=null&&view.ColorFrame.SharpnessWeight>=.72f;

        public void CompletedFrame(Vector3 camera,int samples,CaptureSample[] frame,int width,int height,Matrix4x4 projection,ObjectColorFrame photo)
        {
            if(samples<12) return;
            Vector3 direction=camera-cropBottom;
            int sector=TabletopGeometry.ViewSector(direction,cropHeight);
            if(sector<0||(photo==null&&Time.unscaledTime<nextViewCheck[sector])) return;
            nextViewCheck[sector]=Time.unscaledTime+.35f;
            var view=ObjectDepthView.Capture(frame,width,height,projection,cropBottom,cropHalfWidth,cropHeight,camera,scanSupport);
            if(view.Valid<12) return;
            view.Azimuth=sector%TabletopGeometry.ViewSectors;
            if(photo!=null&&(!colorViews.TryGetValue(view.Azimuth,out var oldColor)||
                oldColor.ColorFrame.Pixels==null||view.CoverageScore*photo.SharpnessWeight>
                oldColor.CoverageScore*oldColor.ColorFrame.SharpnessWeight*1.05f))
            {
                view.ColorFrame=photo;
                colorViews[view.Azimuth]=view;
            }
            if(!depthViews.TryGetValue(sector,out var old)||view.CoverageScore>old.CoverageScore*1.05f||
                view.SideSamples>old.SideSamples*1.20f&&view.CoverageScore>=old.CoverageScore*.8f||
                TemporalDepthFusion.FrameCount(old)<TemporalDepthFusion.FramesPerView&&
                view.CoverageScore>=old.CoverageScore*.90f&&!TemporalDepthFusion.CanCombine(old,view))
            {
                if(old!=null) TemporalDepthFusion.Keep(view,old,true);
                depthViews[sector]=view;
                viewRevision++;
            }
            else if(view.Valid>=old.Valid*.65f) TemporalDepthFusion.Keep(old,view,false);
            var selected=depthViews[sector];
            int retainedFrames=view.Valid>=selected.Valid*.65f&&TemporalDepthFusion.CanCombine(selected,view)?
                TemporalDepthFusion.FrameCount(selected):0;
            scanCoverage.Observe(direction-Vector3.up*(cropHeight*.5f),view.Valid,view.TopSamples,
                retainedFrames,Time.unscaledTime);
            if(ScanReady)
            {
                scanCompletedAt=Time.unscaledTime;
                Go(Stage.ScanComplete);
            }
        }

        public void SensorTimeout()
        {
            if(stage==Stage.Capture) Go(Stage.Review,"센서 응답이 늦습니다. Ⓐ로 재개하세요.");
            else if(stage==Stage.EdgeSelection)
            {
                tableDepthPaused=true;tablePreviewAt=-10;
                feedback="깊이 센서 응답이 늦어요. ◒로 다시 감지하세요.";
            }
            else if(SelectingSurface)
            {
                tableDepthPaused=true;lookingForTable=false;
                feedback=reselectingSurface?"깊이 센서 응답이 늦어요. 오른쪽 그립을 다시 누르세요.":
                    "깊이 센서 응답이 늦어요. ◒를 다시 눌러요.";
            }
        }

        async Task RefreshCleanPreview()
        {
            var source=objectMap;
            int revision=source.Revision,snapshotViewRevision=viewRevision;
            var points=source.Points.ToArray();
            var views=depthViews.Values.ToArray();
            var support=scanSupport;
            float height=cropHeight;
            nextCleanup=Time.unscaledTime+.7f;
            try
            {
                var preview=await Task.Run(()=>
                {
                    var result=new ScanMap(TabletopGeometry.ObjectCellSize,PreviewPointLimit);
                    result.Restore(new ObjectScanCleanup(views).FilterPoints(points,support,height),false);
                    return result;
                });
                if(this==null||source!=objectMap||(stage!=Stage.Capture&&stage!=Stage.Review)) return;
                cleanPreview=preview;
                cleanedRevision=revision;
                cleanedViewRevision=snapshotViewRevision;
                drawnRevision=-1;
            }
            catch(Exception e) { Debug.LogException(e); }
        }

        async Task SaveScan(bool partial=false)
        {
            Go(Stage.Busy,"여러 방향의 깊이를 합쳐 메시를 만드는 중이에요.");
            try
            {
                if(previewWork!=null) await previewWork;
                if(this==null) return;
                var scan=new TabletopFiles.ObjectScan {
                    id=Guid.NewGuid().ToString("N"),rgb=Session.Quest.UseRgbCamera,points=objectMap.Points.ToArray()
                };
                string folder=Objects;
                var views=depthViews.Values.ToArray();
                int depthFrames=views.Length;
                foreach(var view in views)
                    if(view.NearbyDepth!=null)
                        foreach(var repeat in view.NearbyDepth)
                            if(repeat!=null) depthFrames++;
                var photos=colorViews.Values.ToArray();
                var support=scanSupport;
                float height=cropHeight;
                var bounds=ScanCoordinates.BoundsOf(scan.points);
                foreach(var view in views) { bounds.Encapsulate(view.ObservedBounds.min);bounds.Encapsulate(view.ObservedBounds.max); }
                var elapsed=System.Diagnostics.Stopwatch.StartNew();
                int originalCount=scan.points.Length;
                bool saved=await Task.Run(()=>
                {
                    scan.points=new ObjectScanCleanup(views).FilterPoints(scan.points,support,height);
                    if(scan.points.Length<12) return false;
                    scan.mesh=ObjectMeshFusion.Build(views,bounds,support,height,allowSingleView:partial);
                    if(scan.mesh!=null&&scan.rgb) scan.mesh=ObjectColorTexture.Apply(scan.mesh,photos);
                    Vector3 pivot=TabletopGeometry.CenterObjectBase(scan.points);
                    if(scan.mesh!=null)
                        for(int i=0;i<scan.mesh.Vertices.Length;i++) scan.mesh.Vertices[i]-=pivot;
                    TabletopFiles.SaveObject(folder,scan);
                    return true;
                });
                if(this==null) return;
                if(!saved)
                {
                    Go(Stage.Review,"남은 점이 적어요. Ⓐ로 촬영을 이어가세요.");
                    return;
                }
                cleanPreview=null;
                depthViews.Clear();
                colorViews.Clear();
                Debug.Log($"TABLETOP_OBJECT_SAVED {scan.id} points={scan.points.Length} removed={originalCount-scan.points.Length} triangles={scan.mesh?.Indices.Length/3??0} views={views.Length} depthFrames={depthFrames} supportInliers={support.Inliers} rgb={scan.rgb} textured={scan.mesh?.Texture!=null} blendedTexels={scan.mesh?.Texture?.BlendedTexels??0} saveMs={elapsed.ElapsedMilliseconds}");
                SelectedHomeMode=HomeMode.Placement;
                await OpenInventory(scan.id,message:"스캔을 저장했어요. 배치할 물체를 고르세요.");
            }
            catch(Exception e)
            {
                if(this!=null) Go(Stage.Review,"저장 실패: "+e.Message);
                Debug.LogException(e);
            }
        }

        async Task OpenTestHistory(string showRun=null)
        {
            Go(Stage.Busy,"실험 기록을 여는 중");
            try
            {
                string folder=Trials;
                var runs=await Task.Run(()=>TabletopFiles.ReadTestRuns(folder));
                if(this==null) return;
                testRuns=runs;
                historyIndex=showRun==null?0:Mathf.Max(0,Array.FindIndex(runs,run=>run.Id==showRun));
                Go(Stage.TestHistory);
                if(showRun!=null&&runs.Length>0&&runs[historyIndex].Id==showRun) ShowTestResults();
            }
            catch(Exception e)
            {
                if(this!=null) Go(Stage.TestHistory,"기록 조회 실패: "+e.Message);
            }
        }

        void ShowTestResults()
        {
            resultIndex=0;
            Go(Stage.TestResults);
        }

        void MoveResultSelection(float axis,int count,ref int index)
        {
            if(Mathf.Abs(axis)<.35f) resultStickLatched=false;
            if(resultStickLatched||Mathf.Abs(axis)<.60f||count==0) return;
            resultStickLatched=true;
            bool forward=stage==Stage.TestHistory?axis<0:axis>0;
            index=Mathf.Clamp(index+(forward?1:-1),0,count-1);
        }

        async Task OpenInventory(string selectedId=null,bool edited=false,string message="")
        {
            Go(Stage.Busy,"저장본 조회");
            try
            {
                string folder=Objects;
                var items=await Task.Run(()=>TabletopFiles.ReadCatalog(folder));
                if(this==null) return;
                if(items.Length==0)
                {
                    if(TestFlow) Go(Stage.TestHistory,"테스트에 사용할 저장본이 없어요. 홈에서 먼저 스캔하세요.");
                    else if(edited) Go(Stage.Home,message+" 저장본이 없습니다.");
                    else StartScan("저장된 물체가 없어요. 먼저 스캔하세요.");
                    return;
                }
                inventory=items;
                if(!edited) ManagingInventory=false;
                markedObjects.Clear();
                int selection=Mathf.Max(0,Array.FindIndex(inventory,item=>item.Id==selectedId));
                inventoryStickLatched=true;
                await ReadThumbnails(selection);
                if(this==null) return;
                Go(Stage.Inventory,message);
            }
            catch(Exception e) { if(this!=null) Go(TestFlow?Stage.TestHistory:Stage.Home,"저장본 조회 실패: "+e.Message); }
        }

        void ReturnToInventory(string message="")
        {
            inventoryStickLatched=true;pageStickLatched=true;
            Go(Stage.Inventory,message);
        }

        void ManageInventory(QuestControls.State down,float pageAxis)
        {
            if(Mathf.Abs(pageAxis)<.35f) pageStickLatched=false;
            if(!pageStickLatched&&Mathf.Abs(pageAxis)>.65f)
            {
                pageStickLatched=true;
                ChangeInventoryPage(pageAxis>0?1:-1);
            }
            if(down.A)
            {
                string id=inventory[SelectedObject].Id;
                if(!markedObjects.Add(id)) markedObjects.Remove(id);
                feedback="";
            }
            if(!down.X&&!down.Y) return;
            if(markedObjects.Count==0) { feedback="Ⓐ로 수정할 물체를 선택하세요.";return; }
            pendingObjectIds=inventory.Where(item=>markedObjects.Contains(item.Id)).Select(item=>item.Id).ToArray();
            if(down.Y) { Go(Stage.DeleteConfirm);return; }
            Go(Stage.Rename);
            nameKeyboard=TouchScreenKeyboard.Open(pendingObjectIds.Length==1?
                inventory.First(item=>item.Id==pendingObjectIds[0]).Name:"",
                TouchScreenKeyboardType.Default,false,false,false,false,
                pendingObjectIds.Length==1?"물체 이름":"공통 이름");
            if(nameKeyboard==null) ReturnToInventory("키보드를 열 수 없습니다.");
        }

        void PollNameKeyboard()
        {
            if(nameKeyboard==null||nameKeyboard.status==TouchScreenKeyboard.Status.Visible) return;
            string value=nameKeyboard.text;
            bool complete=nameKeyboard.status==TouchScreenKeyboard.Status.Done;
            nameKeyboard=null;
            if(complete) _=RenameObjects(value);
            else ReturnToInventory();
        }

        async Task RenameObjects(string name)
        {
            Go(Stage.Busy,"이름을 저장하는 중");
            try
            {
                string folder=Objects;
                var ids=pendingObjectIds;
                await Task.Run(()=>TabletopFiles.RenameObjects(folder,ids,name));
                if(this!=null) await OpenInventory(ids[0],true,$"{ids.Length}개 이름 수정 완료.");
            }
            catch(Exception e) { if(this!=null) ReturnToInventory(e.Message); }
        }

        async Task DeleteObjects()
        {
            Go(Stage.Busy,"선택한 물체를 삭제하는 중");
            string folder=Objects,deletedAsset=asset?.id;
            var ids=pendingObjectIds;
            var deleted=await Task.Run(()=>
            {
                var success=new HashSet<string>();
                foreach(string id in ids)
                    try { TabletopFiles.TrashObject(folder,id);success.Add(id); }
                    catch(Exception e) when(e is IOException||e is UnauthorizedAccessException) { Debug.LogWarning(e.Message); }
                return success;
            });
            if(this==null) return;
            if(deletedAsset!=null&&deleted.Contains(deletedAsset)) asset=null;
            string message=$"{deleted.Count}개 삭제 완료.";
            if(deleted.Count<ids.Length) message+=$" {ids.Length-deleted.Count}개는 삭제하지 못했어요.";
            await OpenInventory(null,true,message);
        }

        void MoveInventory(Vector2 axis)
        {
            if(axis.magnitude<.35f) inventoryStickLatched=false;
            if(inventoryStickLatched||axis.magnitude<.65f) return;
            inventoryStickLatched=true;
            int first=InventoryPage*InventoryPageSize;
            int last=Mathf.Min(first+InventoryPageSize,inventory.Length)-1;
            int column=(SelectedObject-first)%InventoryColumns;
            int rowFirst=SelectedObject-column;
            if(Mathf.Abs(axis.x)>Mathf.Abs(axis.y))
                SelectedObject=Mathf.Clamp(SelectedObject+(axis.x>0?1:-1),rowFirst,Mathf.Min(rowFirst+InventoryColumns-1,last));
            else if(axis.y>0&&rowFirst>first) SelectedObject-=InventoryColumns;
            else if(axis.y<0&&rowFirst+InventoryColumns<=last)
                SelectedObject=Mathf.Min(SelectedObject+InventoryColumns,last);
        }

        void ChangeInventoryPage(int step)
        {
            int page=Mathf.Clamp(InventoryPage+step,0,TotalInventoryPages-1);
            if(page==InventoryPage) return;
            _=ReadThumbnails(page*InventoryPageSize);
        }

        async Task ReadThumbnails(int selection)
        {
            int request=++thumbnailRequest;
            int start=selection/InventoryPageSize*InventoryPageSize;
            var entries=inventory.Skip(start).Take(InventoryPageSize).ToArray();
            string folder=Objects;
            var previews=await Task.Run(()=>
            {
                var images=new Color32[entries.Length][];
                lock(thumbnailCache)
                {
                    for(int i=0;i<entries.Length;i++)
                    {
                        if(System.Threading.Volatile.Read(ref thumbnailRequest)!=request) break;
                        string id=entries[i].Id;
                        if(thumbnailCache.TryGetValue(id,out images[i])) continue;
                        try
                        {
                            TabletopFiles.ObjectScan scan;
                            try { scan=TabletopFiles.LoadObject(folder,id,entries[i].HasMesh); }
                            catch(IOException) when(entries[i].HasMesh) { scan=TabletopFiles.LoadObject(folder,id,false); }
                            catch(InvalidDataException) when(entries[i].HasMesh) { scan=TabletopFiles.LoadObject(folder,id,false); }
                            images[i]=ScanThumbnail.Build(scan.points,scan.mesh);
                            if(thumbnailCache.Count>=InventoryPageSize*4) thumbnailCache.Clear();
                            thumbnailCache[id]=images[i];
                        }
                        catch(Exception e) when(e is IOException||e is ArgumentException||e is UnauthorizedAccessException||e is InvalidDataException)
                        {
                            // A preview failure leaves the item selectable so the loader can show the error.
                        }
                    }
                }
                return images;
            });
            if(this!=null&&request==thumbnailRequest)
            {
                SelectedObject=selection;
                InventoryThumbnails=previews;
            }
        }

        async Task ChooseSavedObject()
        {
            string id=inventory[SelectedObject].Id;
            Go(Stage.Busy,"물체를 여는 중");
            try
            {
                string folder=Objects;
                var scan=await Task.Run(()=>TabletopFiles.LoadObject(folder,id));
                if(this==null) return;
                SetAsset(scan);
                BeginPlacementSurface("",true);
                Debug.Log("TABLETOP_OBJECT_OPENED "+id);
            }
            catch(Exception e)
            {
                if(this==null) return;
                ReturnToInventory("물체 열기 실패: "+e.Message);
            }
        }

        void SetAsset(TabletopFiles.ObjectScan scan)
        {
            asset=scan;
            objectMap=new ScanMap(TabletopGeometry.ObjectCellSize,TabletopGeometry.ObjectCapacity);
            objectMap.Restore(scan.points,false);
            objectBounds=ScanCoordinates.BoundsOf(objectMap.Points);
            baseOutline=TabletopGeometry.BaseOutline(objectMap.Points,objectBounds);
            placementFootprint=new TabletopGeometry.PlacementFootprint(baseOutline);
            objectBounds.Expand(.08f);
            if(fusedMesh!=null) Destroy(fusedMesh);
            if(meshTexture!=null) Destroy(meshTexture);
            fusedMesh=null;
            meshTexture=null;
            MeshDisplay.sharedMesh=null;
            if(scan.mesh==null) return;
            fusedMesh=CreateMesh(scan.mesh,"Fused object");
            MeshDisplay.sharedMesh=fusedMesh;
            if(meshMaterial==null)
            {
                meshMaterial=new Material(Resources.Load<Shader>("ObjectMesh"));
                MeshDisplay.GetComponent<MeshRenderer>().sharedMaterial=meshMaterial;
            }
            if(scan.mesh.Texture!=null)
            {
                var texture=scan.mesh.Texture;
                meshTexture=new Texture2D(texture.Width,texture.Height,TextureFormat.RGBA32,true);
                meshTexture.wrapMode=TextureWrapMode.Clamp;
                meshTexture.SetPixelData(texture.Pixels,0);
                meshTexture.Apply(true,true);
                fusedMesh.uv=texture.Uv;
            }
            meshMaterial.SetTexture("_CameraTexture",meshTexture);
            meshMaterial.SetFloat("_UseCameraTexture",meshTexture!=null?1:0);
            meshMaterial.SetFloat("_Shading",scan.rgb?0:1);
        }

        static Mesh CreateMesh(ObjectMeshData data,string name)
        {
            var mesh=new Mesh {name=name,indexFormat=UnityEngine.Rendering.IndexFormat.UInt32};
            mesh.vertices=data.Vertices;
            mesh.colors32=data.Colors;
            mesh.triangles=data.Indices;
            mesh.RecalculateNormals();
            return mesh;
        }

        void StartPractice(string message="")
        {
            assisted=tableSet;
            bottom=assisted?tableTarget:StartPosition();
            surfaceInput=bottom;yaw=0;releaseUsed=false;surfaceAxisLocked=assisted;
            Go(Stage.Practice,message);
        }

        void StartStudy()
        {
            if(!tableSet) { BeginPlacementSurface("",true);return; }
            referenceY=tableTarget.y;
            runId=Guid.NewGuid().ToString("N");trialCsv=null;
            trialNumber=1;startBottom=StartPosition();
            ResetTrial();
        }

        Vector3 StartPosition()
        {
            Vector3 direction=Session.Viewer.transform.position-tableTarget;direction.y=0;
            if(direction.sqrMagnitude<.01f) direction=Vector3.back;
            return tableTarget+direction.normalized*.32f+Vector3.up*TabletopGeometry.StartingHeight;
        }

        void ResetTrial(string message="")
        {
            assisted=TabletopGeometry.Assisted(trialNumber);
            trial=new PlacementTrial();
            releaseUsed=false;bottom=surfaceInput=startBottom;yaw=0;inputArmed=false;
            surfaceAxisLocked=false;nextHeightPulse=0;
            Go(Stage.Trial,message);
        }

        bool TryAim(out Ray ray)
        {
            ray=default;
            var controller=Rig.rightControllerAnchor;
            if(controller==null||!OVRInput.GetControllerPositionTracked(OVRInput.Controller.RTouch)||
                !OVRInput.GetControllerOrientationTracked(OVRInput.Controller.RTouch)) return false;
            ray=new Ray(controller.position,controller.forward);
            return true;
        }

        bool AimHitsObject(Ray ray,out float distance)
        {
            var inverse=Quaternion.Inverse(Quaternion.AngleAxis(yaw,Vector3.up));
            var localRay=new Ray(inverse*(ray.origin-bottom),inverse*ray.direction);
            return objectBounds.IntersectRay(localRay,out distance)&&distance<=2.5f;
        }

        void CommitPlacement(bool experiment,double now)
        {
            if(stage==Stage.EdgePractice)
            {
                bool edgeSnapped=placementEdge.TrySnap(bottom,snapToEdgeLine,out Vector3 placed);
                bottom=placed;
                grabbing=false;releaseUsed=true;feedback="";
                SetTimedCue(bottom,edgeSnapped?(snapToEdgeLine?"선에 맞춤":"선 높이에 맞춤"):"기준선 가까이에서 놓아 보세요");
                Debug.Log($"TABLETOP_EDGE_PLACED snapped={edgeSnapped} toLine={snapToEdgeLine}");
                return;
            }
            float originalY=bottom.y;
            bool snapped=CanSnapHeight();
            bottom=TabletopGeometry.Release(bottom,tableTarget,snapped,supportIsFloor||LiveSurfaceSnap);
            if(LiveSurfaceSnap) surfaceInput=bottom;
            heightRulerUntil=0;
            grabbing=false;releaseUsed=true;
            if(experiment)
            {
                trial.Release(now,snapped);
                if(assisted) feedback=snapped?"보정 높이 "+TabletopGeometry.SignedHeight(bottom.y-tableTarget.y):
                    "자동 맞춤을 적용하려면 다시 잡아 바닥 원 가까이 옮기세요.";
                Debug.Log(FormattableString.Invariant($"TABLETOP_TRIAL_RELEASE trial={trialNumber} assisted={assisted} snapped={snapped} heightCm={(bottom.y-tableTarget.y)*100:F2}"));
            }
            else if(tableSet)
            {
                float delta=(bottom.y-originalY)*100;
                string status=TabletopGeometry.HeightFeedback(SupportName,bottom.y-tableTarget.y,assisted,snapped);
                feedback=assisted&&supportIsFloor&&!snapped?"밑면을 바닥 윤곽 가까이 옮겨 보세요.":"";
                if(!supportIsFloor&&!LiveSurfaceSnap) SetTimedCue(BesideModel(bottom),status);
                Debug.Log(FormattableString.Invariant($"TABLETOP_PLACEMENT assisted={assisted} snap={snapped} deltaCm={delta:F1} yaw={yaw:F1}"));
            }
        }

        bool ShowsFloorFootprint=>stage==Stage.Practice&&tableSet&&supportIsFloor&&placementFootprint!=null;
        bool LiveTrialSnap=>stage==Stage.Trial&&assisted&&tableSet&&supportIsFloor&&placementFootprint!=null;
        bool LiveSurfaceSnap=>LiveTrialSnap||stage==Stage.Practice&&tableSet&&placementFootprint!=null&&assisted;

        bool CanSnapHeight()
        {
            if(!assisted||!tableSet) return false;
            if(LiveSurfaceSnap) return surfaceAxisLocked;
            return supportIsFloor||TabletopGeometry.FitsTable(bottom,tableTarget);
        }

        void UpdateSurfaceAxis(Vector3 requested,bool allowTicks,bool leftHand)
        {
            float floorContactRange=LiveTrialSnap&&TrialTargetHeightCm==0?TabletopGeometry.TrialFloorContactRange:0;
            Vector3 placed=placementFootprint.SnapToFloorAxis(requested,tableTarget,yaw,out bool snapped,
                surfaceAxisLocked,floorContactRange);
            surfaceAxisLocked=snapped;
            bool movingUpOrDown=Mathf.Abs(requested.y-surfaceInput.y)>.0001f;
            int previousCm=TabletopGeometry.FloorStepCm(bottom.y-tableTarget.y);
            int currentCm=TabletopGeometry.FloorStepCm(placed.y-tableTarget.y);
            surfaceInput=requested;
            if(snapped) surfaceInput.y=Mathf.Max(surfaceInput.y,tableTarget.y);
            bottom=placed;
            if(!allowTicks||!snapped||!movingUpOrDown) return;
            float now=Time.unscaledTime;
            heightRulerUntil=now+.24f;
            if(previousCm==currentCm) return;
            bool major=TabletopGeometry.CrossedHeightMark(previousCm,currentCm);
            if(Application.platform!=RuntimePlatform.Android||!major&&now<nextHeightPulse) return;
            var controller=leftHand?OVRInput.Controller.LTouch:OVRInput.Controller.RTouch;
            if(!OVRInput.IsControllerConnected(controller)) return;
            float duration=major?.046f:.028f;
            var pulse=major?MajorHeightPulse:HeightPulse;
            nextHeightPulse=now+duration+.004f;
            OVRInput.SetControllerHapticsAmplitudeEnvelope(new OVRInput.HapticsAmplitudeEnvelopeVibration {
                SamplesCount=pulse.Length,Samples=pulse,Duration=duration
            },controller);
        }

        Vector3 BesideModel(Vector3 anchor)
        {
            var viewer=Session.Viewer.transform;
            Vector3 right=viewer.right;
            Quaternion rotation=Quaternion.AngleAxis(yaw,Vector3.up);
            Vector3 localRight=Quaternion.Inverse(rotation)*right;
            Vector3 extents=objectBounds.extents;
            float reach=Mathf.Abs(localRight.x)*extents.x+Mathf.Abs(localRight.y)*extents.y+
                Mathf.Abs(localRight.z)*extents.z;
            Vector3 centre=anchor+rotation*objectBounds.center;
            float side=Vector3.Dot(centre-viewer.position,right)>.20f?-1:1;
            return centre+side*right*(reach+.24f);
        }

        void MoveObject(QuestControls.State down,QuestControls.State held,bool hasRay,bool select,Ray ray)
        {
            bool experiment=stage==Stage.Trial;
            double now=Time.realtimeSinceStartupAsDouble;
            bool edgePractice=stage==Stage.EdgePractice;
            bool surfaceAxis=LiveSurfaceSnap;
            if(down.B)
            {
                if(experiment)
                {
                    if(trial.Started) ResetTrial("이번 시도를 처음부터 다시 시작합니다");
                    else Go(Stage.Measure);
                }
                else if(edgePractice) Go(edgeMenu);
                else Go(tableSet?Stage.Ready:Stage.Home);
                return;
            }

            if(grabbing&&!hasRay)
            {
                if(experiment) ResetTrial("컨트롤러 추적이 끊겨 이번 시도를 다시 시작합니다");
                else CancelGrab();
                return;
            }
            if(stage==Stage.Practice&&!grabbing&&down.RightGrip&&hasRay&&!AimHitsObject(ray,out _))
            {
                ReselectPlacementSurface();
                return;
            }
            if(!grabbing&&select)
            {
                if(AimHitsObject(ray,out float distance))
                {
                    grabbing=true;grabDistance=distance;grabOffset=(surfaceAxis?surfaceInput:bottom)-ray.GetPoint(distance);
                    grabStartSurfaceInput=surfaceInput;
                    grabStartAxisLocked=surfaceAxisLocked;
                    grabStartBottom=bottom;grabStartYaw=yaw;grabWasPlaced=releaseUsed;releaseUsed=false;feedback="";timedCueEnd=0;
                    if(experiment) trial.Grab(now);
                }
                else feedback=stage==Stage.Practice?"바닥 다시 설정은 오른쪽 그립을 누르세요.":
                    "물체를 조준한 상태에서 오른 트리거를 누르세요";
            }
            if(!grabbing&&down.Y&&!experiment)
            {
                if(edgePractice)
                {
                    snapToEdgeLine=!snapToEdgeLine;
                    releaseUsed=false;timedCueEnd=0;feedback="";
                    return;
                }
                if(!tableSet)
                {
                    ReselectPlacementSurface();
                    resumeForAssist=true;
                    return;
                }
                assisted=!assisted;releaseUsed=false;timedCueEnd=0;heightRulerUntil=0;
                surfaceInput=bottom;surfaceAxisLocked=false;
                if(LiveSurfaceSnap) UpdateSurfaceAxis(bottom,false,false);
                feedback=assisted?"선택한 지점 가까이에서 높이가 1 cm씩 움직여요.":"";
                return;
            }
            if(!grabbing&&down.X&&edgePractice)
            {
                BeginEdgeSelection();
                return;
            }
            if(!grabbing&&down.X&&stage==Stage.Practice&&tableSet&&!supportIsFloor)
            {
                tableHeightMode=(TabletopGeometry.TableHeightMode)(((int)tableHeightMode+1)%3);
                timedCueEnd=0;
                return;
            }
            if(!grabbing&&down.X&&!experiment&&assisted&&tableSet&&supportIsFloor)
            {
                if(!CanSnapHeight())
                {
                    feedback="밑면을 바닥 윤곽 가까이 옮겨 보세요.";
                    return;
                }
                bottom.y=tableTarget.y;
                surfaceInput=bottom;
                CommitPlacement(false,now);
                return;
            }
            float seconds=Mathf.Min(Time.unscaledDeltaTime,.05f);
            Vector3 move=TabletopGeometry.StickMove(held.LeftAxis,Session.Viewer.transform.rotation,seconds);
            Vector3 requested=surfaceAxis?surfaceInput:bottom;
            float turn=down.RightStick?0:TabletopGeometry.StickTurn(held.RightAxis.x,seconds);
            if(experiment) trial.ObserveSticks(now,move!=Vector3.zero,turn!=0,down.RightStick);
            if(down.RightStick)
            {
                if(Mathf.Abs(Mathf.DeltaAngle(yaw,0))>.01f) releaseUsed=false;
                yaw=0;feedback="회전 각도를 0°로 초기화했어요.";
            }
            if(move!=Vector3.zero||turn!=0)
            {
                releaseUsed=false;feedback="";timedCueEnd=0;
                if(grabbing) grabOffset+=move;
                else requested+=move;
                yaw=Mathf.Repeat(yaw+turn,360);
            }
            if(grabbing) requested=ray.GetPoint(grabDistance)+grabOffset;
            if(surfaceAxis) UpdateSurfaceAxis(requested,!grabbing||held.RightTrigger,Mathf.Abs(move.y)>.0001f);
            else bottom=requested;
            if(grabbing)
            {
                if(!held.RightTrigger) CommitPlacement(experiment,now);
                return;
            }
            if(!down.A) return;
            if(!releaseUsed)
            {
                if(experiment&&!trial.Started)
                {
                    feedback="왼 스틱으로 옮기거나 오른쪽 검지로 잡아 보세요.";
                    return;
                }
                CommitPlacement(experiment,now);
                return;
            }
            if(experiment) CompleteTrial(now);
            else if(!edgePractice) _=SavePlacement();
        }

        void OnApplicationPause(bool paused)
        {
            if(!paused||!Active) return;
            if(stage==Stage.Trial&&trial.Started) ResetTrial("앱이 일시 중지되어 이번 시도를 다시 시작합니다");
            if(grabbing) CancelGrab();
            inputArmed=false;
        }

        void CancelGrab()
        {
            bottom=grabStartBottom;yaw=grabStartYaw;releaseUsed=grabWasPlaced;grabbing=false;inputArmed=false;
            surfaceInput=grabStartSurfaceInput;surfaceAxisLocked=grabStartAxisLocked;heightRulerUntil=0;
            feedback="추적이 돌아오면 트리거를 놓고 다시 잡으세요";
        }

        void CompleteTrial(double now)
        {
            float targetY=TrialTargetY;
            float vertical=bottom.y-targetY;
            string condition=assisted?"B":"A",order=TabletopGeometry.TrialConditionOrder;
            string line=FormattableString.Invariant($"{runId},P{participant:00},{order},{trialNumber},{condition},{asset.id},{(asset.rgb?1:0)},{trial.Confirm(now):F6},{trial.Regrabs},{trial.Snaps},{TabletopGeometry.HorizontalDistance(bottom,tableTarget):F4},{Mathf.Abs(vertical):F4},{vertical:F4},{bottom.x:F4},{bottom.y:F4},{bottom.z:F4},{yaw:F2},{tableTarget.x:F4},{tableTarget.z:F4},{tableTarget.y:F4},{referenceY:F4},0,floor,{TrialTargetHeightCm},{targetY:F4},{trial.FirstReleaseSeconds:F6},{trial.Grabs},{trial.Moves},{trial.Turns},{trial.Resets},{trial.Releases},{trial.Adjustments},{TabletopGeometry.TrialHeightOrder}");
            string next=(trialCsv??CsvHeader+"\n")+line+"\n";
            try { TabletopFiles.WriteAtomic(Path.Combine(Trials,runId+".csv"),next); }
            catch(Exception e) { feedback="기록 저장 실패. A로 다시 시도하세요: "+e.Message;return; }
            trialCsv=next;
            Debug.Log($"TABLETOP_TRIAL_SAVED P{participant:00} {trialNumber} {condition}");
            if(trialNumber==TabletopGeometry.TrialHeightOrder.Length) _=OpenTestHistory(runId);
            else { trialNumber++;ResetTrial("기록했습니다. 다음 시도를 시작하세요"); }
        }

        int TrialTargetHeightCm=>TabletopGeometry.FloorTrialHeightCm(trialNumber);
        float TrialTargetY=>referenceY+TrialTargetHeightCm*.01f;

        async Task SavePlacement()
        {
            Go(Stage.Busy,"배치의 공간 기준점을 저장하는 중입니다");
            string space=Session.Anchors.SpaceId;
            try
            {
                if(placementAnchor?.Anchor==null||!placementAnchor.Anchor.Localized||anchorSpace!=space)
                {
                    placementAnchor=await Session.Anchors.SaveReferenceAsync(new Pose(bottom,Quaternion.identity));
                    anchorSpace=space;
                }
                if(this==null) return;
                if(!placementAnchor.Persisted||placementAnchor.Anchor==null||space!=Session.Anchors.SpaceId)
                    throw new InvalidOperationException("공간 기준점을 저장하지 못했습니다. 주변을 살펴보고 다시 시도하세요");
                Transform frame=placementAnchor.Anchor.transform;
                var layout=new TabletopFiles.Layout {
                    objectId=asset.id,anchorUuid=placementAnchor.Uuid,localBottom=frame.InverseTransformPoint(bottom),
                    localRotation=Quaternion.Inverse(frame.rotation)*Quaternion.AngleAxis(yaw,Vector3.up)
                };
                TabletopFiles.WriteAtomic(LayoutPath,JsonUtility.ToJson(layout));
                Go(Stage.Practice,"배치 저장 완료 · 놓을 면 화면에서 Ⓨ로 다시 열 수 있어요");
                Debug.Log("TABLETOP_LAYOUT_SAVED "+layout.objectId);
            }
            catch(Exception e)
            {
                if(this!=null) Go(space==Session.Anchors.SpaceId?Stage.Practice:Stage.PlacementSurface,"배치 저장 실패: "+e.Message);
            }
        }

        async Task RestorePlacement()
        {
            if(!File.Exists(LayoutPath)) { feedback="저장한 배치가 없습니다";return; }
            Go(Stage.Busy,"저장한 공간 기준점을 찾는 중입니다");
            try
            {
                var layout=JsonUtility.FromJson<TabletopFiles.Layout>(File.ReadAllText(LayoutPath));
                if(layout==null||layout.format!="tabletop-placement-v1"||!TabletopFiles.Finite(layout.localBottom)||
                    !float.IsFinite(Quaternion.Dot(layout.localRotation,layout.localRotation))||
                    Mathf.Abs(Quaternion.Dot(layout.localRotation,layout.localRotation)-1)>.01f)
                    throw new InvalidDataException("배치 파일을 읽을 수 없습니다");
                string folder=Objects,space=Session.Anchors.SpaceId;
                var scan=await Task.Run(()=>TabletopFiles.LoadObject(folder,layout.objectId));
                if(this==null) return;
                var anchor=await Session.Anchors.LoadReferenceAsync(layout.anchorUuid);
                if(this==null) return;
                if(anchor?.Anchor==null||space!=Session.Anchors.SpaceId)
                    throw new InvalidOperationException("같은 공간에서 주변을 둘러보고 다시 열어 보세요");
                SetAsset(scan);
                placementAnchor=anchor;anchorSpace=space;
                Transform frame=anchor.Anchor.transform;
                bottom=frame.TransformPoint(layout.localBottom);
                yaw=ScanCoordinates.Heading(frame.rotation*layout.localRotation).eulerAngles.y;
                assisted=false;tableSet=false;releaseUsed=false;
                Go(Stage.Practice,"저장한 위치와 회전을 복원했습니다");
                Debug.Log("TABLETOP_LAYOUT_RESTORED "+layout.objectId);
            }
            catch(Exception e) { if(this!=null) BeginPlacementSurface("배치 열기 실패: "+e.Message); }
        }

        public void TrackingOriginChanged()
        {
            if(!Active) return;
            tableSet=cropSet=false;chosenFloorY=null;
            placementAnchor=null;anchorSpace=null;
            if(stage==Stage.Busy||stage==Stage.Home||stage==Stage.Inventory||stage==Stage.Rename||
                stage==Stage.DeleteConfirm||stage==Stage.TestHistory||stage==Stage.TestResults) return;
            if(IsScanPreview&&CanSavePartial)
            {
                Transform viewer=Session.Viewer.transform;
                relocatedPreview=viewer.position+ScanCoordinates.Heading(viewer.rotation)*Vector3.forward*.8f-Vector3.up*.35f;
                Go(Stage.Review,"시야 기준이 바뀌었어요. 지금까지 찍은 스캔을 저장할 수 있어요.");
                return;
            }
            if(asset==null) BeginScanPoint("공간 기준이 바뀌었어요. 스캔할 지점을 다시 선택하세요.");
            else BeginPlacementSurface("공간 기준이 바뀌었어요. 놓을 면을 다시 선택하세요.",TestFlow||supportIsFloor);
        }

        void CreateGuides()
        {
            lines=new Material(Resources.Load<Shader>("HudOverlay"));
            aim=Guide("Controller ray",AimColor,.004f,2);
            reticle=Guide("Controller reticle",AimColor,.004f,24);
            box=Guide("Object bounds",AimColor,.004f,BoxPath.Length);
            var progress=new GameObject("Scan guide coverage");
            progress.transform.SetParent(transform,false);
            coverageGuide=progress.AddComponent<ScanCoverageGuide>();
            target=Guide("Placement target",TargetColor,.005f,40);
            snapGuide=Guide("Height adjustment preview",ReadyColor,.003f,2);
            footprint=Guide("Expected object footprint",new Color(.38f,1,.72f,.64f),.004f,4);
            heightRuler=Guide("Height ruler above the floor outline",AimColor,.0012f,2);
            heightTrail=Guide("Passed height marks",AimColor,.0010f,2);
            centreGuide=Guide("Floor projection centre to model base",new Color(.65f,1,.84f,1),.0012f,2);
            edgeSegment=Guide("Physical edge reference",TargetColor,.005f,2);
            edgeBefore=Guide("Edge extension before",TargetColor,.004f,2);
            edgeAfter=Guide("Edge extension after",TargetColor,.004f,2);
            edgeMarker=Guide("First edge point",TargetColor,.004f,24);
            dashTexture=new Texture2D(64,1,TextureFormat.RGBA32,false) {
                filterMode=FilterMode.Point,wrapMode=TextureWrapMode.Clamp
            };
            for(int i=0;i<64;i++) dashTexture.SetPixel(i,0,i%8<5?Color.white:Color.clear);
            dashTexture.Apply(false,true);
            dashedLines=new Material(lines) {mainTexture=dashTexture};
            edgeBefore.sharedMaterial=edgeAfter.sharedMaterial=dashedLines;
            edgeBefore.textureMode=edgeAfter.textureMode=LineTextureMode.Stretch;
            reticle.loop=target.loop=footprint.loop=edgeMarker.loop=true;
        }

        LineRenderer Guide(string label,Color color,float width,int count)
        {
            var go=new GameObject(label);go.transform.SetParent(transform,false);
            var line=go.AddComponent<LineRenderer>();
            line.sharedMaterial=lines;line.startColor=line.endColor=color;
            line.startWidth=line.endWidth=width;line.positionCount=count;
            line.useWorldSpace=true;line.enabled=false;
            return line;
        }

        void SetTimedCue(Vector3 point,string text)
        {
            timedCuePosition=point;timedCue=text;timedCueEnd=Time.unscaledTime+2.4f;
        }

        void SetSpatialCue(Vector3 point,string text)
        {
            SpatialCuePosition=point;SpatialCue=text;
        }

        void LateUpdate()
        {
            if(!Active) return;
            SpatialCue=null;
            RulerLabelCount=0;ShowsCurrentHeight=false;
            bool edgePractice=stage==Stage.EdgePractice,edgeSelection=stage==Stage.EdgeSelection;
            bool placement=stage==Stage.Practice||stage==Stage.Trial||edgePractice;
            bool selection=SelectingSurface||edgeSelection||stage==Stage.Crop||placement;
            Ray ray=default;
            bool tracked=selection&&TryAim(out ray);
            aim.enabled=reticle.enabled=tracked;
            Vector3 cropPreview=default;
            bool previewCrop=stage==Stage.Crop&&tracked&&TabletopGeometry.ProjectToHeight(ray,scanPoint.y,out cropPreview,ScanReach);
            bool previewTable=SelectingSurface&&tracked&&HasSupportPreview(ray);
            bool previewEdge=edgeSelection&&tracked&&HasEdgePreview(ray);
            float objectDistance=0;
            aimsAtObject=placement&&tracked&&AimHitsObject(ray,out objectDistance);

            if(tracked)
            {
                Vector3 tip=ray.GetPoint(1.4f);
                if(grabbing) tip=ray.GetPoint(grabDistance);
                else if(aimsAtObject) tip=ray.GetPoint(objectDistance);
                else if(previewTable||previewEdge) tip=tablePreview;
                else if(previewCrop) tip=cropPreview;
                else if(SelectingSurface&&CanUseTrackingFloor&&TabletopGeometry.ProjectToHeight(ray,FloorY,out Vector3 floorHit,3.2f)) tip=floorHit;
                else if(placement&&!edgePractice&&tableSet&&TabletopGeometry.ProjectToHeight(ray,tableTarget.y,out Vector3 hit,SupportReach)) tip=hit;

                Color color=previewTable||previewEdge||previewCrop||aimsAtObject||grabbing?ReadyColor:AimColor;
                aim.startColor=aim.endColor=reticle.startColor=reticle.endColor=color;
                aim.SetPosition(0,ray.origin);aim.SetPosition(1,tip);
                Transform viewer=Session.Viewer.transform;
                if(SelectingSurface&&previewTable)
                {
                    if(reticle.positionCount!=24) { reticle.loop=true;reticle.positionCount=24; }
                    DrawRing(reticle,tip+Vector3.up*.004f,Vector3.right,Vector3.forward,.032f);
                    string surface=tablePreviewIsFloor?"바닥":"상판";
                    SetSpatialCue(tip,surface+(reselectingSurface?" · ◒ 확정":" · 선택 가능"));
                }
                else if(SelectingSurface)
                {
                    if(reticle.positionCount!=5) { reticle.loop=false;reticle.positionCount=5; }
                    reticle.SetPosition(0,tip-viewer.right*.014f);reticle.SetPosition(1,tip+viewer.right*.014f);
                    reticle.SetPosition(2,tip);reticle.SetPosition(3,tip+viewer.up*.014f);reticle.SetPosition(4,tip-viewer.up*.014f);
                    if(lookingForTable||reselectingSurface&&!tableDepthPaused) SetSpatialCue(tip,"깊이 감지 중");
                    else if(surfaceMissed) SetSpatialCue(tip,CanUseTrackingFloor?"감지 실패 · Ⓐ Quest 바닥":"감지 실패 · 빈 면 재조준");
                }
                else
                {
                    if(reticle.positionCount!=24) { reticle.loop=true;reticle.positionCount=24; }
                    DrawRing(reticle,tip,viewer.right,viewer.up,.012f);
                }
            }

            bool showCoverage=cropSet&&IsScanPreview;
            coverageGuide.gameObject.SetActive(showCoverage);
            if(showCoverage)
            {
                float pulse=stage==Stage.ScanComplete?
                    Mathf.Sin(Mathf.Clamp01((Time.unscaledTime-scanCompletedAt)/.8f)*Mathf.PI):0;
                coverageGuide.Draw(scanCoverage,cropBottom,cropHalfWidth,cropHeight,cylinderGuide,pulse,Session.Viewer);
            }
            bool scanBox=cropSet&&(stage==Stage.Crop||IsScanPreview&&!cylinderGuide)||previewCrop;
            box.enabled=scanBox||placement&&(aimsAtObject||(stage==Stage.Practice||edgePractice)&&!releaseUsed);
            if(scanBox)
            {
                var bounds=new Bounds(Vector3.up*cropHeight*.5f,
                    new Vector3(cropHalfWidth*2,cropHeight,cropHalfWidth*2));
                DrawBox(bounds,cropSet?cropBottom:cropPreview,Quaternion.identity,cropSet?ReadyColor:AimColor);
            }
            else if(box.enabled)
                DrawBox(objectBounds,bottom,Quaternion.AngleAxis(yaw,Vector3.up),aimsAtObject?ReadyColor:AimColor);

            bool floorOutline=ShowsFloorFootprint;
            bool tableOutline=stage==Stage.Practice&&tableSet&&!supportIsFloor&&baseOutline!=null;
            Quaternion rotation=Quaternion.AngleAxis(yaw,Vector3.up);
            target.enabled=tableSet&&(stage==Stage.Ready||placement&&!edgePractice&&!floorOutline);
            bool snapPreview=stage==Stage.Practice&&!releaseUsed&&CanSnapHeight();
            Vector3 prospective=TabletopGeometry.Release(bottom,tableTarget,snapPreview,supportIsFloor||LiveSurfaceSnap);
            if(edgePractice&&!releaseUsed) snapPreview=placementEdge.TrySnap(bottom,snapToEdgeLine,out prospective);
            DrawEdgeReference(edgeSelection,edgePractice,snapPreview);
            if(target.enabled)
            {
                target.startColor=target.endColor=snapPreview||LiveTrialSnap&&surfaceAxisLocked?ReadyColor:TargetColor;
                DrawRing(target,tableTarget+Vector3.up*.004f,Vector3.right,Vector3.forward,.055f);
            }
            snapGuide.enabled=snapPreview&&(edgePractice?(bottom-prospective).sqrMagnitude>.000025f:
                Mathf.Abs(bottom.y-prospective.y)>.01f);
            Vector3 contact=prospective+Vector3.up*.004f;
            if(snapGuide.enabled)
            {
                snapGuide.SetPosition(0,bottom);
                snapGuide.SetPosition(1,contact);
            }
            var (projection,heightEnd)=tableOutline?
                TabletopGeometry.TableHeightSpan(tableHeightMode,chosenFloorY??FloorY,tableTarget,bottom):
                (new Vector3(bottom.x,tableSet?tableTarget.y:FloorY,bottom.z),bottom);
            footprint.enabled=floorOutline||tableOutline||snapPreview&&baseOutline!=null;
            heightRuler.enabled=LiveSurfaceSnap&&surfaceAxisLocked&&Time.unscaledTime<heightRulerUntil&&
                heightEnd.y>projection.y&&(!tableOutline||tableHeightMode!=TabletopGeometry.TableHeightMode.FloorToTable);
            centreGuide.enabled=(tableOutline||(floorOutline||LiveTrialSnap)&&LiveSurfaceSnap&&surfaceAxisLocked)&&
                Mathf.Abs(heightEnd.y-projection.y)>.001f;
            heightTrail.enabled=false;
            if(centreGuide.enabled)
            {
                centreGuide.SetPosition(0,floorOutline?tableTarget:projection);
                centreGuide.SetPosition(1,heightEnd);
            }
            Color outlineColor=(snapPreview||centreGuide.enabled)?ReadyColor:TargetColor;
            if(footprint.enabled)
            {
                footprint.positionCount=baseOutline.Length;
                Vector3 outlineOrigin=floorOutline?tableTarget+Vector3.up*.004f:
                    tableOutline?projection+Vector3.up*.004f:contact;
                footprint.startColor=footprint.endColor=outlineColor;
                for(int i=0;i<baseOutline.Length;i++)
                    footprint.SetPosition(i,outlineOrigin+rotation*new Vector3(baseOutline[i].x,0,baseOutline[i].y));
            }
            if(stage==Stage.Practice||LiveTrialSnap&&surfaceAxisLocked) DrawPlacementHeight(rotation,outlineColor,projection,heightEnd);
            if(!floorOutline&&!tableOutline&&snapPreview)
            {
                string cue=edgePractice?(snapToEdgeLine?"선에 맞춤":"선 높이에 맞춤"):
                    supportIsFloor?TabletopGeometry.SignedHeight(prospective.y-tableTarget.y):"예상 배치";
                SetSpatialCue(BesideModel(prospective),cue);
            }
            if(Time.unscaledTime<timedCueEnd) SetSpatialCue(timedCuePosition,timedCue);

            if(MeshDisplay.gameObject.activeSelf)
                MeshDisplay.transform.SetPositionAndRotation(bottom,rotation);
            if(objectMap==null) return;
            bool capture=IsScanPreview;
            if(capture&&depthViews.Count>0&&(previewWork==null||previewWork.IsCompleted)&&Time.unscaledTime>=nextCleanup&&
                (objectMap.Revision!=cleanedRevision||viewRevision!=cleanedViewRevision))
                previewWork=RefreshCleanPreview();
            if(!Display.gameObject.activeSelf) return;
            var map=capture?cleanPreview??objectMap:objectMap;
            Display.MapToWorld=Matrix4x4.TRS(capture?(cropSet?cropBottom:relocatedPreview):bottom,
                capture?Quaternion.identity:rotation,Vector3.one);
            if(drawnRevision!=map.Revision&&Time.unscaledTime>=nextRefresh)
            {
                Display.Rebuild(map);
                drawnRevision=map.Revision;nextRefresh=Time.unscaledTime+.20f;
            }
        }

        void DrawPlacementHeight(Quaternion rotation,Color color,Vector3 projection,Vector3 end)
        {
            Vector3 outward=ScanCoordinates.Heading(Session.Viewer.transform.rotation)*Vector3.right;
            Vector3 local=Quaternion.Inverse(rotation)*outward;
            float rim=Vector3.Dot(objectBounds.center,local)+
                Mathf.Abs(local.x)*objectBounds.extents.x+Mathf.Abs(local.z)*objectBounds.extents.z;
            Vector3 origin=projection+outward*(rim+.036f);
            ShowsCurrentHeight=true;
            CurrentHeight=end.y-projection.y;
            HeightGuideColor=new Color(color.r,color.g,color.b,1);
            if(centreGuide.enabled) centreGuide.startColor=centreGuide.endColor=HeightGuideColor;
            RulerLabelOrigin=origin;
            if(heightRuler.enabled) DrawRuler(heightRuler,origin,outward,CurrentHeight,.05f,HeightGuideColor);
            if(!LiveSurfaceSnap||!surfaceAxisLocked) return;
            RulerLabelCount=TabletopGeometry.VisibleHeightMarks(CurrentHeight);
            heightTrail.enabled=RulerLabelCount>0;
            if(heightTrail.enabled)
                DrawRuler(heightTrail,origin,outward,CurrentHeight,.10f,
                    new Color(color.r,color.g,color.b,.36f));
        }

        static void DrawRuler(LineRenderer line,Vector3 origin,Vector3 outward,float height,float spacing,Color color)
        {
            int marks=spacing>=.10f?TabletopGeometry.VisibleHeightMarks(height):
                Mathf.Min(60,Mathf.FloorToInt((height+.0001f)/spacing));
            line.startColor=line.endColor=color;
            line.positionCount=(marks+1)*3+1;
            for(int i=0;i<=marks;i++)
            {
                Vector3 tick=origin+Vector3.up*Mathf.Min(i==0?.002f:i*spacing,height);
                float length=spacing>=.10f||i%2==0?.020f:.011f;
                line.SetPosition(i*3,tick);
                line.SetPosition(i*3+1,tick+outward*length);
                line.SetPosition(i*3+2,tick);
            }
            line.SetPosition(line.positionCount-1,origin+Vector3.up*height);
        }

        void DrawEdgeReference(bool selecting,bool placing,bool inRange)
        {
            edgeMarker.enabled=selecting&&firstEdgePoint.HasValue;
            if(edgeMarker.enabled)
                DrawRing(edgeMarker,firstEdgePoint.Value,Vector3.right,Vector3.forward,.024f);
            edgeSegment.enabled=edgeBefore.enabled=edgeAfter.enabled=placing;
            if(!placing) return;

            Vector3 start=placementEdge.Start,end=placementEdge.End;
            Vector3 extension=placementEdge.Direction*TabletopGeometry.PlacementEdge.Extension;
            edgeSegment.SetPosition(0,start);edgeSegment.SetPosition(1,end);
            edgeBefore.SetPosition(0,start-extension);edgeBefore.SetPosition(1,start);
            edgeAfter.SetPosition(0,end);edgeAfter.SetPosition(1,end+extension);
            edgeBefore.startColor=edgeBefore.endColor=edgeAfter.startColor=edgeAfter.endColor=inRange?ReadyColor:TargetColor;
        }

        void DrawBox(Bounds bounds,Vector3 pivot,Quaternion rotation,Color color)
        {
            box.startColor=box.endColor=color;
            Vector3 e=bounds.extents;
            for(int i=0;i<corners.Length;i++)
            {
                var corner=new Vector3((i==1||i==2||i==5||i==6)?e.x:-e.x,i>=4?e.y:-e.y,(i==2||i==3||i==6||i==7)?e.z:-e.z);
                corners[i]=pivot+rotation*(bounds.center+corner);
            }
            for(int i=0;i<BoxPath.Length;i++) box.SetPosition(i,corners[BoxPath[i]]);
        }

        static void DrawRing(LineRenderer line,Vector3 center,Vector3 u,Vector3 v,float radius)
        {
            for(int i=0;i<line.positionCount;i++)
            {
                float angle=i*2*Mathf.PI/line.positionCount;
                line.SetPosition(i,center+(u*Mathf.Cos(angle)+v*Mathf.Sin(angle))*radius);
            }
        }

        public string Content()
        {
            switch(stage)
            {
                case Stage.Home:
                    return "<b><size=32>모드 선택</size></b>";
                case Stage.Inventory:
                    return $"<b><size=32>{(TestFlow?"테스트용 물체 선택":ManagingInventory?$"저장본 관리 · {MarkedCount}개 선택":"저장한 물체")}</size></b>   <size=21>{InventoryPage+1} / {TotalInventoryPages}</size>";
                case Stage.TestHistory:
                    return TestHistoryGuide();
                case Stage.TestResults:
                    return TestResultsGuide();
                case Stage.Rename:
                    return GuideText("저장본 관리",pendingObjectIds.Length==1?"이름 수정":"공통 이름 수정","","",
                        pendingObjectIds.Length>1?"목록 순서대로 번호를 붙여요.":"");
                case Stage.DeleteConfirm:
                    return GuideText("저장본 관리",$"{pendingObjectIds.Length}개 삭제","Ⓐ  삭제","","Ⓑ  취소");
                case Stage.ScanPoint:
                case Stage.PlacementSurface:
                    bool scan=stage==Stage.ScanPoint;
                    string surface=SurfaceChoice;
                    return GuideText((scan?"스캔 / 지점":TestFlow?"테스트 / 놓을 면":"배치 / 놓을 면")+"  ·  "+surface,
                        scan?"물체 밑면 중앙":reselectingSurface?"바닥 다시 설정":surface+" 지정",
                        SelectingTestFloor?"◒  목표 지점 선택":lookingForTable?"":scan?"◒  지점 선택":reselectingSurface?"◒  감지한 면 확정":"◒  면 선택",
                        !controllerTracked?"오른쪽 컨트롤러 추적 대기":CanUseTrackingFloor&&surfaceMissed?"Ⓐ  Quest 바닥 높이 사용":"",
                        scan?"Ⓧ 면 전환   Ⓑ 홈":TestFlow?"Ⓑ  물체 목록":reselectingSurface?
                        "Ⓧ  면 전환   Ⓑ  취소":"Ⓧ 면 전환   Ⓨ 복원   ◐ 왼쪽 모서리   Ⓑ 목록");
                case Stage.Crop:
                    return GuideText("스캔 / 영역", $"{cropHalfWidth*200:F0} × {cropHeight*100:F0} cm  ·  {CropSizes[sizePreset].name}",
                        cropSet?"Ⓐ  스캔 시작":"◒  상자 고정",
                        "⊙ 왼쪽  너비·높이      ◒  위치 변경",
                        $"Ⓧ  크기      ◐ 왼쪽  색상 {(Session.Quest.UseRgbCamera?"켜짐":"꺼짐")}      Ⓑ  지점");
                case Stage.Capture:
                case Stage.Review:
                    bool capturing=stage==Stage.Capture;
                    return GuideText(capturing?"스캔 / 촬영":"스캔 / 일시정지",$"{scanCoverage.Percent}%   ·   {scanCoverage.CompletedFaces}/5면",
                        capturing?"Ⓐ  일시정지":"Ⓐ  재개",CanSavePartial?"◒  부분 생성":"",
                        (cylinderGuide?"Ⓧ  박스 보기":"Ⓧ  원기둥 보기")+"   Ⓑ  영역");
                case Stage.ScanComplete:
                    return GuideText("스캔","촬영 완료 · 100%","","","");
                case Stage.Ready:
                    return GuideText("배치 / 메뉴","배치 연습","Ⓐ  연습","Ⓨ  모서리 맞춤","Ⓑ  홈");
                case Stage.EdgeSelection:
                    return GuideText("배치 / 모서리 맞춤",firstEdgePoint.HasValue?"같은 모서리의 두 번째 점":"수평 모서리의 첫 점",
                        "◒  점 선택",controllerTracked?"고리가 모서리에 보일 때 누르세요.":"오른쪽 컨트롤러 추적 대기","Ⓧ  다시 지정      Ⓑ  메뉴");
                case Stage.EdgePractice:
                    return GuideText("배치 / 모서리 맞춤",snapToEdgeLine?"선 위에 맞춤":"선 높이에 맞춤",
                        grabbing?"◒ 떼기  배치":releaseUsed?"":"Ⓐ  놓기",
                        "⊙ 왼쪽  높이·좌우      ⊙ 오른쪽  회전      ◉  초기화",
                        "Ⓨ  맞춤 전환      Ⓧ  선 다시 지정      Ⓑ  메뉴");
                case Stage.Measure:
                    return GuideText($"테스트 / P{participant:00}  ·  A B A B","Ⓐ  실험 시작","",
                        $"A  0 cm  ·  B  {TabletopGeometry.RaisedTrialHeightCm} cm\n비보조 배치 2회 → 자동 높이 맞춤 2회",
                        "⊙ 왼쪽  참가자 ↔   Ⓑ  바닥 다시 지정");
                case Stage.Trial:
                case Stage.Practice:
                    return PlacementGuide();
                default:
                    return GuideText("","처리 중","","","");
            }
        }

        string TestHistoryGuide()
        {
            if(testRuns.Length==0)
                return GuideText("테스트","이전 실험 결과","Ⓧ  새 실험","저장된 결과가 없습니다.","Ⓑ  홈");

            int start=historyIndex/TestHistoryPageSize*TestHistoryPageSize;
            int end=Mathf.Min(start+TestHistoryPageSize,testRuns.Length);
            var rows=new StringBuilder();
            for(int i=start;i<end;i++)
            {
                var run=testRuns[i];
                int total=Mathf.Max(TabletopGeometry.TrialHeightOrder.Length,run.Order.Length);
                if(i>start) rows.AppendLine();
                if(i==historyIndex) rows.Append("<b>");
                rows.Append($"{(i==historyIndex?"▶":"　")}  {run.UpdatedAt:MM.dd HH:mm}  ·  {run.Participant}  ·  {RunOrder(run)}  ·  {run.Rows.Length}/{total}회");
                if(i==historyIndex) rows.Append("</b>");
            }
            return GuideText($"테스트 / {historyIndex+1} / {testRuns.Length}","이전 실험 결과","",rows.ToString(),
                "⊙ 왼쪽  목록 ↕   Ⓐ  결과 열기   Ⓧ  새 실험   Ⓑ  홈");
        }

        static string RunOrder(TabletopFiles.TestRun run)=>string.IsNullOrEmpty(run.HeightOrder)?run.Order:run.HeightOrder;

        string TestResultsGuide()
        {
            var run=testRuns[historyIndex];
            string label=$"테스트 / {run.Participant}  ·  {RunOrder(run)}  ·  {run.UpdatedAt:MM.dd HH:mm}";
            string controls="⊙ 왼쪽  요약·시도 ↔   Ⓐ  ·  Ⓑ  목록";
            if(resultIndex==0)
            {
                var rows=new StringBuilder("시도     완료 시간     높이 오차     조작");
                foreach(var row in run.Rows)
                {
                    string adjustments=row.HasInputCounts?$"{row.Adjustments}회":"—";
                    string mode=row.Assisted?"자동":"비보조";
                    string targetHeight=row.TargetCm.HasValue?$" {row.TargetCm.Value}cm":"";
                    rows.Append(FormattableString.Invariant(
                        $"\n{row.Number} {mode}{targetHeight}   ·   {row.Seconds:F3} s   ·   {Math.Abs(row.VerticalMetres)*100:F2} cm   ·   {adjustments}"));
                }
                return GuideText(label,$"{run.Rows.Length}회 배치 결과","",rows.ToString(),controls);
            }

            var selected=run.Rows[resultIndex-1];
            string height=selected.TargetCm.HasValue?$"  ·  목표 {selected.TargetCm.Value} cm":"";
            string title=$"{selected.Number}회  {(selected.Assisted?"자동 높이 맞춤":"비보조 배치")}{height}";
            string first=selected.FirstReleaseSeconds is double seconds?
                FormattableString.Invariant($"  ·  첫 놓기 {seconds:F3} s"):"";
            string detail=FormattableString.Invariant($"완료 {selected.Seconds:F3} s{first}\n높이 오차 {selected.VerticalMetres*100:+0.00;-0.00;0.00} cm  ·  수평 오차 {selected.HorizontalMetres*100:F2} cm");
            if(selected.HasInputCounts)
            {
                detail+=$"\n조작 {selected.Adjustments}회  ·  이동 {selected.Moves} · 회전 {selected.Turns} · 초기화 {selected.Resets}";
                detail+=$"\n잡기 {selected.Grabs} · 다시 잡기 {selected.Regrabs} · 놓기 {selected.Releases} · 맞춤 {selected.Snaps}";
            }
            else detail+=$"\n다시 잡기 {selected.Regrabs}회  ·  맞춤 {selected.Snaps}회";
            return GuideText(label,title,"",detail,controls);
        }

        string PlacementGuide()
        {
            bool experiment=stage==Stage.Trial;
            string label=experiment?$"테스트 / {trialNumber} / {TabletopGeometry.TrialHeightOrder.Length}  ·  {Condition()}":$"배치 / {(assisted?"자동 높이 맞춤":"자유 배치")}";
            string secondary=experiment?"Ⓑ  다시 시작":"◐ 오른쪽  바닥 다시 설정   Ⓨ 모드 전환   Ⓑ 메뉴";
            if(!experiment&&assisted&&tableSet&&supportIsFloor) secondary="Ⓧ 바닥      "+secondary;
            if(!experiment&&tableSet&&!supportIsFloor) secondary="Ⓧ "+TableHeightName+"\n"+secondary;
            string title=releaseUsed?"배치 완료":"물체 위치 조정";
            if(experiment&&supportIsFloor) title=$"목표 높이 {TrialTargetHeightCm} cm";
            string action=grabbing?"◒ 떼기  배치":releaseUsed?(experiment?"Ⓐ  완료":"Ⓐ  위치 저장"):"Ⓐ  놓기";
            string controls=releaseUsed?"": "⊙ 왼쪽  높이·좌우      ⊙ 오른쪽  회전      ◉  초기화";
            if(LiveTrialSnap&&!releaseUsed)
                controls+="\n"+(surfaceAxisLocked?"축 맞춤 · 높이 1 cm 단위":"물체를 바닥 원 가까이 옮기세요.");
            return GuideText(label,title,action,controls,secondary);
        }

        string GuideText(string step,string title,string action,string detail,string secondary)
        {
            string text=step.Length==0?"":$"<size=21>{step}</size>\n";
            text+=$"<b><size=30>{title}</size></b>";
            if(action.Length>0) text+=$"\n<b><size=26>{action}</size></b>";
            if(detail.Length>0) text+=$"\n<size=22>{detail}</size>";
            if(secondary.Length>0) text+=$"\n<size=21>{secondary}</size>";
            if(feedback.Length>0) text+=$"\n<size=22>{feedback}</size>";
            return text;
        }

        string Condition()=>assisted?"자동 높이 맞춤":"비보조 배치";

        void OnDestroy()
        {
            if(lines!=null) Destroy(lines);
            if(dashedLines!=null) Destroy(dashedLines);
            if(dashTexture!=null) Destroy(dashTexture);
            if(fusedMesh!=null) Destroy(fusedMesh);
            if(meshTexture!=null) Destroy(meshTexture);
            if(meshMaterial!=null) Destroy(meshMaterial);
        }
    }
}
