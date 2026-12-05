using System;
using System.Collections;
using System.IO;
using System.Threading.Tasks;
using UnityEngine;

namespace RoomScan
{
    public enum InputMode { Simulator, QuestCamera }

    [DefaultExecutionOrder(-40)]
    public sealed class ScanSession : MonoBehaviour
    {
        public InputMode Mode;
        public float CellSize=.045f;
        public int MaximumPoints=60000;
        public bool Scanning=true;
        [NonSerialized] public bool AutomatedPreview;
        public PointCloudDisplay Display;
        public Camera Viewer;
        public SimulatedRoomSource Simulator;
        public QuestRgbdSource Quest;
        public StereoInspector Stereo;
        public RgbdFramePipeline Frames;
        public QuestMenu Menu;
        public ScanAnchorService Anchors;
        public TabletopStudy Tabletop;
        public int PresentationMode=4;
        public StereoFusionRule StereoRule { get; private set; }
        public ScanMap Map { get; private set; }
        public int Generation { get; private set; }
        public int CapturedFrames;
        public string LastSavedStem { get; private set; }
        public string Notice="";
        public float MeshMilliseconds { get; private set; }
        public QuestControls Controls { get; }=new QuestControls();
        readonly QuestStickGestures stickGestures=new QuestStickGestures();
        public bool PassthroughVisible=>passthroughVisible;
        public bool Saving { get; private set; }
        public bool ViewingSaved=>loadedSource!=null;
        public bool Loading { get; private set; }
        public ScanPlacement LoadedPlacement { get; private set; }
        public Matrix4x4 MapToWorld { get; private set; }=Matrix4x4.identity;
        public string CoordinateStatus { get; private set; }="실시간 공간 좌표";
        public string LoadedFile { get; private set; }
        OVRSpatialAnchor loadedAnchor;
        Matrix4x4 loadedAnchorFrameInverse;
        Vector3 basePivot,currentPivot;
        Quaternion placementRotation=Quaternion.identity;
        Pose liveReference;
        string liveSpaceId;
        bool hasLiveReference,cancelLoad,loadWasScanning;
        int loadRequest;
        int drawnRevision=-1;
        float nextMesh, smoothedFrame;
        float nextSizeChange,nextRateChange,clearStarted=-1;
        bool clearHandled;
        OVRPassthroughLayer passthrough;
        bool passthroughVisible=true;
        string loadedSource;

        public string SourceLabel => Frames!=null && Frames.Replaying ? "REPLAY: "+Frames.ReplaySource : loadedSource!=null ? "SAVED: "+loadedSource : Mode==InputMode.Simulator ? "SIMULATED ROOM / NOT A REAL SCAN" : Quest!=null&&!Quest.UseRgbCamera?"QUEST ENVIRONMENT DEPTH / DIAGNOSTIC COLOUR":"QUEST CAMERA + ENVIRONMENT DEPTH";
        public string SourceStatus => Frames!=null && Frames.Replaying ? Frames.Status : Mode==InputMode.Simulator ? "Synthetic RGB + raycast depth" : Quest!=null ? Quest.Status : "Quest source missing";

        void Awake()
        {
            StereoRule=new StereoFusionRule();
            Map=new ScanMap(CellSize,MaximumPoints) { StereoRule=StereoRule };
        }

        void Start()
        {
            Display.AnalysisCamera=Viewer; Display.StereoRule=StereoRule;
            SetDisplayMode(PresentationMode);
            if(Mode==InputMode.QuestCamera)
            {
                passthrough=FindFirstObjectByType<OVRPassthroughLayer>();
                // Every sample already contains world coordinates. Do not apply the viewer pose again.
                ResetWorldTransform(Display.transform);
                if(Frames!=null && Frames.Surface!=null) ResetWorldTransform(Frames.Surface.transform);
                if(!Application.isEditor)
                {
                    var hud=gameObject.AddComponent<QuestHud>();hud.Session=this;
                    Tabletop?.Open();
                }
            }
        }

        public static void ResetWorldTransform(Transform geometry)
        {
            geometry.SetParent(null,false);
            geometry.SetPositionAndRotation(Vector3.zero,Quaternion.identity);
            geometry.localScale=Vector3.one;
        }

        void Update()
        {
            smoothedFrame=Mathf.Lerp(smoothedFrame,Time.unscaledDeltaTime,.05f);
            bool desktop=Mode==InputMode.Simulator || Application.isEditor;
            if(desktop && !AutomatedPreview)
            {
                if(Input.GetKeyDown(KeyCode.Space)) ToggleScanning();
                if(Input.GetKeyDown(KeyCode.R)) Clear();
                if(Input.GetKeyDown(KeyCode.P)) Save();
                if(Input.GetKeyDown(KeyCode.L)) LoadLatest();
                if(Input.GetKeyDown(KeyCode.G) && Simulator!=null) Simulator.ToggleGroundTruth();
                if(Input.GetKeyDown(KeyCode.T) && Simulator!=null) Simulator.AutoTour=!Simulator.AutoTour;
                if(Input.GetKeyDown(KeyCode.Alpha1)) SetDisplayMode(0);
                if(Input.GetKeyDown(KeyCode.Alpha2)) SetDisplayMode(1);
                if(Input.GetKeyDown(KeyCode.Alpha3)) SetDisplayMode(2);
                if(Input.GetKeyDown(KeyCode.Alpha4)) SetDisplayMode(3);
                if(Input.GetKeyDown(KeyCode.Alpha5)) SetDisplayMode(4);
                if(Input.GetKeyDown(KeyCode.V)) Frames.ToggleRecording();
                if(Input.GetKeyDown(KeyCode.O)) Frames.ReplayLatest();
                if(Input.GetKeyDown(KeyCode.I)) { Clear();Scanning=true;Notice="Live scan resumed"; }
            }
            else if(!desktop)
            {
                Controls.Poll();HandleQuestInput();
            }
            if(PresentationMode!=4 && Map.Revision!=drawnRevision && Time.realtimeSinceStartup>=nextMesh && Display!=null)
            {
                float started=Time.realtimeSinceStartup;
                Display.Rebuild(Map); drawnRevision=Map.Revision;
                MeshMilliseconds=(Time.realtimeSinceStartup-started)*1000;
                nextMesh=Time.realtimeSinceStartup+(Mode==InputMode.QuestCamera?.1f:.2f);
            }
        }

        void HandleQuestInput()
        {
            var down=Controls.Pressed;var held=Controls.Current;
            if(Tabletop!=null) { if(Tabletop.Active) Tabletop.HandleInput(down,held);return; }
            if(Loading) { if(down.B) CancelLoading();return; }
            var sticks=stickGestures.Step(held.LeftStick,held.RightStick,Time.unscaledTime);
            if((sticks&StickAction.Save)!=0&&Menu!=null) Menu.OpenSavePrompt();
            if(Menu!=null&&Menu.HandleInput(down,held)) { clearStarted=-1;clearHandled=false;return; }
            if(down.A) { ToggleScanning();Controls.Acknowledge("A 스캔 정지·재개"); }
            if(down.X) { TogglePassthrough();Controls.Acknowledge("X 실제 배경 전환"); }
            if(down.LeftGrip&&Quest!=null) { Quest.ToggleRgbCamera();Controls.Acknowledge("왼 그립 · 색상 모드 전환"); }
            if((sticks&StickAction.Right)!=0) { SetDisplayMode((PresentationMode+1)%5);Controls.Acknowledge("오른 스틱 표시 전환"); }
            if((sticks&StickAction.Left)!=0 && Frames!=null) { Frames.ToggleRecording();Controls.Acknowledge("왼 스틱 기록 전환"); }
            if(down.RightTrigger && Stereo!=null && Viewer!=null)
            { Stereo.Pick(new Ray(Viewer.transform.position,Viewer.transform.forward));Controls.Acknowledge("오른 트리거 표면 선택"); }
            if(held.B)
            {
                if(clearStarted<0) { clearStarted=Time.unscaledTime;clearHandled=false;Controls.Acknowledge("B 길게 누르면 초기화"); }
                if(!clearHandled && Time.unscaledTime-clearStarted>=1)
                { Clear();clearHandled=true;Controls.Acknowledge("B 스캔 초기화 완료"); }
            }
            else { clearStarted=-1;clearHandled=false; }
            if(ViewingSaved&&LoadedPlacement==ScanPlacement.InFront&&(Menu==null||!Menu.Visible))
            {
                AdjustLoadedPlacement(held.LeftAxis,held.RightAxis,Time.unscaledDeltaTime);return;
            }
            float sizeAxis=held.RightAxis.x;
            if(Mathf.Abs(sizeAxis)>.7f && Time.unscaledTime>=nextSizeChange)
            {
                Display.RadiusMultiplier=Mathf.Clamp(Display.RadiusMultiplier+Mathf.Sign(sizeAxis)*.1f,.35f,1.3f);
                drawnRevision=-1;nextSizeChange=Time.unscaledTime+.2f;Controls.Acknowledge("오른 스틱 점 크기 조절");
            }
            float speedAxis=held.LeftAxis.y;
            if(Quest!=null && (Menu==null||!Menu.Visible) && Mathf.Abs(speedAxis)>.7f && Time.unscaledTime>=nextRateChange)
            {
                Quest.UpdatesPerSecond=Mathf.Clamp(Quest.UpdatesPerSecond+Mathf.Sign(speedAxis)*4,4,12);
                nextRateChange=Time.unscaledTime+.5f;Controls.Acknowledge("왼 스틱 스캔 속도 조절");
            }
        }

        public void BeginObservation(Pose pose)
        {
            if(!hasLiveReference&&!ViewingSaved)
            { liveReference=ScanCoordinates.Reference(pose);liveSpaceId=Anchors!=null?Anchors.SpaceId:"";hasLiveReference=true; }
            Map.CapturePose=pose; StereoRule.Observe(pose);
        }
        public void InvalidatePendingObservations() { Generation++; }

        public void SetDisplayMode(int mode)
        {
            if(mode==4&&Mode==InputMode.QuestCamera&&Quest!=null&&!Quest.UseRgbCamera&&(Frames==null||!Frames.Replaying))
                mode=0; // There is no photo surface in the depth-only diagnostic mode.
            PresentationMode=Mathf.Clamp(mode,0,4);
            Display.gameObject.SetActive(PresentationMode!=4);
            Display.SetMode(Mathf.Min(PresentationMode,3)); drawnRevision=-1;
            if(Frames!=null && Frames.Surface!=null) Frames.Surface.SetVisible(PresentationMode==4);
            if(PresentationMode==4 && Frames!=null) Frames.RequestNextFrame();
        }

        public void NewScanWithStereoProtection(bool enabled)
        {
            Clear(); StereoRule.Enabled=enabled; Scanning=true;
            Notice=enabled?"New scan: disparity-aware fusion":"New scan: basic colour + geometry fusion";
        }

        public void ToggleScanning()
        {
            if(Loading) { Notice="불러오기 중 · B로 취소";return; }
            if(Frames!=null && Frames.ReplayFinished) { Frames.RestartReplay();return; }
            if(loadedSource!=null)
            { if(Menu!=null) Menu.OpenNewScanPrompt();else Notice="저장본 보기 상태 · B로 초기화한 뒤 새 스캔";return; }
            if(!Scanning&&Map.Points.Count>=Map.Capacity&&Menu!=null) { Menu.OpenSavePrompt();return; }
            if(!Scanning&&hasLiveReference&&Anchors!=null&&liveSpaceId!=Anchors.SpaceId&&Menu!=null)
            { Menu.OpenNewScanPrompt();return; }
            Scanning=!Scanning; Generation++;
        }
        public void Clear()
        {
            Generation++; loadedSource=null; Map.Clear(); StereoRule.Clear();
            loadedAnchor=null;LoadedFile=null;MapToWorld=Matrix4x4.identity;hasLiveReference=false;liveSpaceId=null;
            placementRotation=Quaternion.identity;CoordinateStatus="실시간 공간 좌표";
            if(Display!=null) Display.MapToWorld=Matrix4x4.identity;
            if(Frames!=null) { Frames.StopReplay();Frames.ClearSurface(); }
            if(Stereo!=null) Stereo.ClearSelection();
            CapturedFrames=0; drawnRevision=-1; Notice="Cleared current map";
        }
        public void TogglePassthrough()
        {
            passthroughVisible=!passthroughVisible;
            if(passthrough!=null) passthrough.enabled=passthroughVisible;
        }

        [Serializable] sealed class StoredScan
        {
            public string format="roomscan-points-v2", source, createdUtc;
            public string coordinates="Unity left-handed metres; scan-local positions and normals; rigid reference frame; optional local persistent spatial anchor";
            public string representation="Oriented opaque surface elements (surfel patches), not trained 3D Gaussian Splatting";
            public string spaceId,anchorUuid,referenceStatus;
            public Vector3 referencePosition;
            public Quaternion referenceRotation=Quaternion.identity;
            public bool anchorPersisted;
            public float cellSize;
            public bool stereoProtection;
            public float analysisBaseline,disparityThreshold;
            public SurfacePoint[] points;
        }
        string ScanFolder => Path.Combine(Application.persistentDataPath,"Scans");

        public void Save()
        {
            if(Loading) { Notice="불러오기 완료 후 저장해 주세요";return; }
            if(Saving) { Notice="점 저장 중";return; }
            if(Map.Points.Count==0) { Notice="No points to save"; return; }
            // Copy on the main thread, then serialize and write only the immutable snapshot.
            RefreshMapFrame();
            var reference=!ViewingSaved&&hasLiveReference?liveReference:ScanCoordinates.Reference(Viewer!=null?new Pose(Viewer.transform.position,Viewer.transform.rotation):Pose.identity);
            var data=new StoredScan { source=SourceLabel,createdUtc=DateTime.UtcNow.ToString("O"),
                cellSize=CellSize,points=ScanCoordinates.TransformCopy(Map.Points,MapToWorld),stereoProtection=StereoRule.Enabled,
                spaceId=!ViewingSaved&&hasLiveReference?liveSpaceId:Anchors!=null?Anchors.SpaceId:"",
                referencePosition=reference.position,referenceRotation=reference.rotation,
                analysisBaseline=StereoRule.Baseline,disparityThreshold=StereoRule.PixelThreshold };
            string stem=Path.Combine(ScanFolder,DateTime.UtcNow.ToString("yyyyMMdd_HHmmss_fff"));
            Saving=true;Notice="점 저장 중 · 조작 가능";
            StartCoroutine(SaveSnapshot(data,stem));
        }

        IEnumerator SaveSnapshot(StoredScan data,string stem)
        {
            if(Anchors!=null&&data.spaceId==Anchors.SpaceId)
            {
                Notice="공간 기준점을 저장하는 중 · 주변을 천천히 둘러봐 주세요";
                var prepare=Anchors.SaveReferenceAsync(new Pose(data.referencePosition,data.referenceRotation));
                while(!prepare.IsCompleted) yield return null;
                if(prepare.IsCompletedSuccessfully)
                {
                    var reference=prepare.Result;
                    data.referencePosition=reference.Pose.position;data.referenceRotation=reference.Pose.rotation;
                    data.anchorUuid=reference.Uuid;data.anchorPersisted=reference.Persisted;data.referenceStatus=reference.Status;
                }
                else data.referenceStatus="기준점 저장 실패 · 눈앞 배치 사용 가능";
            }
            else data.referenceStatus="이전 실행 좌표 · 눈앞 배치 사용 가능";
            Matrix4x4 toLocal=ScanCoordinates.Matrix(new Pose(data.referencePosition,data.referenceRotation)).inverse;
            Notice="스캔 파일을 저장하는 중";
            var task=Task.Run(()=>{ data.points=ScanCoordinates.TransformCopy(data.points,toLocal);WriteSnapshot(data,stem); });
            while(!task.IsCompleted) yield return null;
            Saving=false;
            if(task.IsFaulted)
            { Notice="Save failed: "+task.Exception.GetBaseException().Message;Debug.LogException(task.Exception);yield break; }
            LastSavedStem=stem;Notice="저장 완료 · "+data.referenceStatus;
            Debug.Log("ROOMSCAN_SAVED "+stem);
        }

        static void WriteSnapshot(StoredScan data,string stem)
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(stem));
                File.WriteAllText(stem+".json.part",JsonUtility.ToJson(data));
                ScanMap.WritePly(stem+".ply.part",data.points);
                File.Move(stem+".ply.part",stem+".ply");
                File.Move(stem+".json.part",stem+".json"); // Publish the loadable entry last.
            }
            finally
            {
                if(File.Exists(stem+".json.part")) File.Delete(stem+".json.part");
                if(File.Exists(stem+".ply.part")) File.Delete(stem+".ply.part");
            }
        }

        public void LoadLatest()
        {
            string[] files=GetSavedScans();
            if(files.Length==0) { Notice="저장된 스캔이 없습니다";return; }
            LoadScan(files[0]);
        }

        public string[] GetSavedScans()
        {
            if(!Directory.Exists(ScanFolder)) return Array.Empty<string>();
            string[] files=Directory.GetFiles(ScanFolder,"*.json");Array.Sort(files,StringComparer.Ordinal);Array.Reverse(files);return files;
        }

        public void LoadScan(string path)
            =>LoadScan(path,ScanPlacement.OriginalLocation);

        public void LoadScan(string path,ScanPlacement placement)
        {
            if(Saving) { Notice="저장이 끝나면 다시 불러와 주세요";return; }
            if(Loading) { Notice="불러오기 중 · B로 취소";return; }
            Loading=true;cancelLoad=false;loadWasScanning=Scanning;Scanning=false;Generation++;loadRequest++;
            StartCoroutine(LoadSnapshot(path,placement));
        }
        public void CancelLoading() { if(Loading) cancelLoad=true; }

        IEnumerator LoadSnapshot(string path,ScanPlacement placement)
        {
            var task=PrepareLoadAsync(path,placement,loadRequest);
            while(!task.IsCompleted&&!cancelLoad) yield return null;
            if(cancelLoad)
            {
                ObserveCancelledLoad(task);Loading=false;Scanning=loadWasScanning&&!ViewingSaved;
                if(Menu!=null) Menu.Visible=true;Notice="불러오기 취소 · 현재 스캔 유지";yield break;
            }
            if(task.IsFaulted)
            {
                Loading=false;Scanning=loadWasScanning&&!ViewingSaved;if(Menu!=null) Menu.Visible=true;
                Notice="불러오기 실패: "+task.Exception.GetBaseException().Message;yield break;
            }
            try
            {
                var prepared=task.Result;var data=prepared.Data;
                Scanning=false; Generation++; CellSize=data.cellSize;
                if(Frames!=null) { Frames.StopRecording();Frames.StopReplay();Frames.ClearSurface(); }
                SetDisplayMode(1);
                StereoRule.Clear(); if(Stereo!=null) Stereo.ClearSelection();
                if(data.analysisBaseline>.001f && data.analysisBaseline<.2f && data.disparityThreshold>0 && float.IsFinite(data.disparityThreshold))
                {
                    StereoRule.Enabled=data.stereoProtection; StereoRule.Baseline=data.analysisBaseline;
                    StereoRule.PixelThreshold=data.disparityThreshold;
                }
                Map=new ScanMap(CellSize,MaximumPoints) { StereoRule=StereoRule }; Map.Restore(prepared.WorldPoints); loadedSource=data.source??"Saved scan";
                LoadedFile=Path.GetFileName(path);LoadedPlacement=placement;loadedAnchor=prepared.Reference?.Anchor;
                loadedAnchorFrameInverse=ScanCoordinates.Matrix(prepared.Pose).inverse;
                MapToWorld=Matrix4x4.identity;placementRotation=Quaternion.identity;
                basePivot=currentPivot=ScanCoordinates.BoundsOf(Map.Points).center;
                CoordinateStatus=prepared.Status;
                drawnRevision=-1;
                Notice=CoordinateStatus;
            }
            catch(Exception e) { Notice="Load failed: "+e.Message; Debug.LogException(e); }
            Loading=false;if(Menu!=null) Menu.Visible=true;
        }
        static async void ObserveCancelledLoad(Task<PreparedLoad> task)
        { try { await task; } catch(Exception e) { Debug.Log("ROOMSCAN_CANCELLED_LOAD "+e.Message); } }

        sealed class PreparedLoad
        {
            public StoredScan Data;public SurfacePoint[] WorldPoints;public Pose Pose;
            public ScanAnchorService.ReferenceResult Reference;public string Status;
        }
        async Task<PreparedLoad> PrepareLoadAsync(string path,ScanPlacement placement,int request)
        {
            if(Path.GetDirectoryName(Path.GetFullPath(path))!=Path.GetFullPath(ScanFolder)||Path.GetExtension(path)!=".json")
                throw new InvalidDataException("앱 저장 폴더의 스캔 파일이 아닙니다");
            Notice="스캔 파일을 읽는 중";
            var data=await Task.Run(()=>JsonUtility.FromJson<StoredScan>(File.ReadAllText(path)));
            bool v2=data!=null&&data.format=="roomscan-points-v2";
            if(data==null||(!v2&&data.format!="roomscan-points-v1")||data.points==null||data.points.Length==0)
                throw new InvalidDataException("스캔 형식을 확인할 수 없습니다");
            if(!float.IsFinite(data.cellSize)||data.cellSize<=0) throw new InvalidDataException("스캔 크기 정보가 잘못되었습니다");
            if(v2&&(!Finite(data.referencePosition)||!Finite(new Vector3(data.referenceRotation.x,data.referenceRotation.y,data.referenceRotation.z))||
                !float.IsFinite(data.referenceRotation.w)||Mathf.Abs(Quaternion.Dot(data.referenceRotation,data.referenceRotation)-1)>.01f))
                throw new InvalidDataException("스캔 기준 좌표가 잘못되었습니다");
            var prepared=new PreparedLoad {Data=data};
            if(placement==ScanPlacement.InFront)
            {
                var viewer=Viewer!=null?new Pose(Viewer.transform.position,Viewer.transform.rotation):Pose.identity;
                float floor=Quest!=null&&Quest.TrackingSpace!=null?Quest.TrackingSpace.position.y:0;
                prepared.Pose=ScanCoordinates.InFront(data.points,viewer,floor);
                prepared.Status=v2?"눈앞 배치 · 메뉴를 닫고 스틱으로 이동·회전":"이전 저장본 눈앞 배치 · 원래 위치 기준점 없음";
            }
            else
            {
                if(!v2) throw new InvalidDataException("이전 저장본에는 기준점이 없습니다 · 눈앞 배치를 선택해 주세요");
                if(request==loadRequest&&!cancelLoad) Notice="촬영했던 공간의 기준점을 찾는 중 · B로 취소";
                if(data.anchorPersisted&&Anchors!=null)
                {
                    try { prepared.Reference=await Anchors.LoadReferenceAsync(data.anchorUuid); }
                    catch(Exception e) { Debug.LogWarning("ROOMSCAN_ANCHOR_LOAD "+e.Message); }
                }
                if(prepared.Reference!=null)
                { prepared.Pose=prepared.Reference.Pose;prepared.Status="공간 기준점으로 실제 위치 복원"; }
                else if(Anchors!=null&&!string.IsNullOrEmpty(data.spaceId)&&data.spaceId==Anchors.SpaceId)
                { prepared.Pose=new Pose(data.referencePosition,data.referenceRotation);prepared.Status="현재 실행의 원래 위치 복원"; }
                else throw new InvalidDataException("공간 기준점을 찾지 못했습니다 · 주변을 살피거나 눈앞 배치를 선택해 주세요");
            }
            prepared.WorldPoints=await Task.Run(()=>ScanCoordinates.TransformCopy(data.points,ScanCoordinates.Matrix(prepared.Pose)));
            return prepared;
        }
        static bool Finite(Vector3 p)=>float.IsFinite(p.x)&&float.IsFinite(p.y)&&float.IsFinite(p.z);

        void LateUpdate() { RefreshMapFrame();if(Display!=null) Display.MapToWorld=MapToWorld; }
        void RefreshMapFrame()
        {
            if(!ViewingSaved) MapToWorld=Matrix4x4.identity;
            else if(LoadedPlacement==ScanPlacement.OriginalLocation&&loadedAnchor!=null&&loadedAnchor.Localized)
                MapToWorld=loadedAnchor.transform.localToWorldMatrix*loadedAnchorFrameInverse;
            else if(LoadedPlacement==ScanPlacement.InFront)
                MapToWorld=Matrix4x4.TRS(currentPivot,placementRotation,Vector3.one)*Matrix4x4.Translate(-basePivot);
        }
        public void AdjustLoadedPlacement(Vector2 move,Vector2 turnAndHeight,float dt)
        {
            if(!ViewingSaved||LoadedPlacement!=ScanPlacement.InFront||Viewer==null) return;
            Vector2 Deadzone(Vector2 value)=>value.magnitude<.2f?Vector2.zero:value;
            move=Deadzone(move);turnAndHeight=Deadzone(turnAndHeight);dt=Mathf.Clamp(dt,0,.05f);
            var heading=ScanCoordinates.Heading(Viewer.transform.rotation);
            currentPivot+=(heading*new Vector3(move.x,0,move.y)*.7f+Vector3.up*turnAndHeight.y*.5f)*dt;
            placementRotation=Quaternion.AngleAxis(turnAndHeight.x*55*dt,Vector3.up)*placementRotation;
            RefreshMapFrame();
        }
        public void OnTrackingOriginChanged()
        {
            Tabletop?.TrackingOriginChanged();
            if(!ViewingSaved&&Map.Points.Count>0)
            { Scanning=false;InvalidatePendingObservations();Notice="기준 위치가 변경되었습니다 · 새 스캔을 시작해 주세요"; }
        }

        void OnGUI()
        {
            if(!Application.isEditor && Mode==InputMode.QuestCamera) return;
            float scale=Mathf.Clamp(Screen.width/1440f,.7f,1.2f);
            GUI.matrix=Matrix4x4.Scale(new Vector3(scale,scale,1));
            var title=new GUIStyle(GUI.skin.label) { fontSize=25,fontStyle=FontStyle.Bold };
            var text=new GUIStyle(GUI.skin.label) { fontSize=14,wordWrap=true };
            var small=new GUIStyle(GUI.skin.label) { fontSize=12,wordWrap=true };
            GUI.color=new Color(.035f,.055f,.085f,.96f); GUI.DrawTexture(new Rect(20,20,390,740),Texture2D.whiteTexture);
            GUI.color=new Color(.4f,1,.76f); GUI.Label(new Rect(38,30,355,40),"STEREO ROOM / "+Application.version,title);
            GUI.color=new Color(.75f,.83f,.92f);
            GUI.Label(new Rect(38,72,355,35),SourceLabel,small);
            GUI.Label(new Rect(38,112,355,30),$"{(Scanning?"SCANNING":"PAUSED")}    {Map.Points.Count:N0} / {Map.Capacity:N0} points",text);
            GUI.Label(new Rect(38,145,355,42),$"Frames captured  {CapturedFrames}     Repeated samples merged  {Map.Merged:N0}\nDisplay frame  {smoothedFrame*1000:F1} ms     Mesh update  {MeshMilliseconds:F1} ms",small);
            GUI.Label(new Rect(38,193,355,34),SourceStatus,small);
            if(GUI.Button(new Rect(38,235,168,32),Scanning?"Pause [Space]":"Resume [Space]")) ToggleScanning();
            if(GUI.Button(new Rect(218,235,168,32),"Clear [R]")) Clear();
            if(GUI.Button(new Rect(38,277,168,32),"Save JSON + PLY [P]")) Save();
            if(GUI.Button(new Rect(218,277,168,32),"Load latest [L]")) LoadLatest();
            if(GUI.Button(new Rect(38,322,82,30),"Dots [1]")) SetDisplayMode(0);
            if(GUI.Button(new Rect(126,322,82,30),"Surface [2]")) SetDisplayMode(1);
            if(GUI.Button(new Rect(214,322,82,30),"Depth [3]")) SetDisplayMode(2);
            if(GUI.Button(new Rect(302,322,82,30),"Disparity [4]")) SetDisplayMode(3);
            GUI.Label(new Rect(38,362,355,22),$"Point fusion protection: {(StereoRule.Enabled?"ON":"OFF")} / blocked {StereoRule.Rejected:N0}",small);
            GUI.Label(new Rect(38,389,355,38),$"Virtual 64 mm rig / limit {StereoRule.PixelThreshold:F2} px at 1024x640\nOrange: near / large d   Teal: mid   Blue: far / small d",small);
            if(GUI.Button(new Rect(38,434,168,30),"New scan: basic")) NewScanWithStereoProtection(false);
            if(GUI.Button(new Rect(218,434,168,30),"New scan: protect depth")) NewScanWithStereoProtection(true);
            GUI.Label(new Rect(38,477,355,48),"Drag to look / WASD move / Q,E height\nRight-click surface / C stereo panel / T tour\nPhoto surface: depth-edge filter / no 3DGS training.",small);
            GUI.color=Map.DroppedAtCapacity>0 ? new Color(1,.65f,.3f) : Color.white;
            GUI.Label(new Rect(38,537,355,35),Map.DroppedAtCapacity>0?"Point limit reached: new surfaces are skipped.":Notice,small);
            if(GUI.Button(new Rect(38,580,348,30),"Photo surface [5]")) SetDisplayMode(4);
            if(GUI.Button(new Rect(38,620,168,30),Frames.Recording?"Stop recording [V]":"Record RGB + depth [V]")) Frames.ToggleRecording();
            if(GUI.Button(new Rect(218,620,168,30),"Replay latest [O]")) Frames.ReplayLatest();
            GUI.Label(new Rect(38,660,348,43),Frames.Status,small);
            if(Frames.Replaying && GUI.Button(new Rect(38,711,348,30),"Leave replay / new live scan [I]")) { Clear();Scanning=true; }
            GUI.color=Color.white;
        }
    }
}
