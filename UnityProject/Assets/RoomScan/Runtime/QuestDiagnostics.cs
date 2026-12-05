using System;
using System.IO;
using UnityEngine;
using UnityEngine.Android;
using UnityEngine.SceneManagement;

namespace RoomScan
{
    // Local diagnostics for this app only. Capture-test mode is explicitly enabled by an adb intent extra.
    public sealed class QuestDiagnostics : MonoBehaviour
    {
        public ScanSession Session;
        float started,nextWrite;
        bool testMode,autoSaved,saveRequested;
        string folder;
        string kernelCheck="not run";

        [Serializable] sealed class Report
        {
            public string version,device,scene,graphicsApi,colorSpace,status,utc,savedStem;
            public bool cameraPermission,scenePermission,cameraPlaying,depthAvailable,computeSupported,readbackSupported;
            public bool realInputScene,testMode,autoSaved,scanning,proceduralRenderer,mapAtCapacity;
            public int captureFrames,validLastFrame,surfacePoints,cameraWidth,cameraHeight;
            public int visiblePoints,motionSkipped,sampleWidth,sampleHeight;
            public float pointScale;
            public string gpuKernelCheck;
            public int texturedPatches,texturedTriangles,rgbdKeyframes;
            public bool rgbdRecording;
            public bool saving,leftController,rightController,inputFocus;
            public int controllerActions,pendingPhotos;
            public string lastControllerAction;
            public float targetCaptureRate,actualCaptureRate;
            public bool positionTracked,hudVisible,hudFits,hudKoreanGlyphs,geometryUsesWorldCoordinates;
            public bool sensorsActive,menuVisible,savePrompt;
            public bool rgbCameraEnabled;
            public bool viewingSaved,newScanPrompt;
            public bool hmdPresent,applicationFocused;
            public string sessionNotice,coordinateStatus,loadedPlacement,loadedFile;
            public bool loading,userPresent,tabletopActive;
            public string tabletopStage;
            public int tabletopVisiblePoints,tabletopViews,captureWidth,captureHeight,depthWidth,depthHeight;
            public float peakObjectIntegrationMs;
            public int tabletopPoints,tabletopMeshTriangles;
            public int sensorRestarts,readbackTimeouts;
            public float hudRequiredHeight,hudAvailableHeight;
            public int mapRevision;
            public Vector3 headPosition,headEuler,firstPointPosition,firstDisplayedPointPosition;
            public string recordingFolder;
            public float elapsedSeconds,readbackMilliseconds,frameIntervalMilliseconds,meshMilliseconds;
            public string interpretation="Sensor/sample availability only. Does not certify colour alignment, geometric accuracy, headset comfort or frame-rate performance.";
        }

        void Start()
        {
            if(Application.platform!=RuntimePlatform.Android || Application.isEditor) { enabled=false; return; }
            started=Time.realtimeSinceStartup;
            folder=Path.Combine(Application.persistentDataPath,"Diagnostics"); Directory.CreateDirectory(folder);
            try
            {
                using(var unity=new AndroidJavaClass("com.unity3d.player.UnityPlayer"))
                using(var activity=unity.GetStatic<AndroidJavaObject>("currentActivity"))
                using(var intent=activity.Call<AndroidJavaObject>("getIntent"))
                    testMode=intent.Call<bool>("getBooleanExtra","roomscan_test",false);
            }
            catch(Exception e) { Debug.LogWarning("ROOMSCAN_TEST_INTENT "+e.Message); }
            if(testMode)
            {
                try { kernelCheck=GpuCaptureValidation.Run(); }
                catch(Exception e) { kernelCheck="FAIL: "+e.Message; Debug.LogError("ROOMSCAN_GPU_CHECK "+kernelCheck); }
                Session.Frames?.StartRecording();
            }
            Debug.Log("ROOMSCAN_DEVICE_START realInput="+(Session.Mode==InputMode.QuestCamera)+" testMode="+testMode);
        }

        void Update()
        {
            float elapsed=Time.realtimeSinceStartup-started;
            var source=Session.Quest;
            if(testMode && Session.Tabletop==null && !saveRequested && elapsed>=20 && Session.CapturedFrames>=8 && Session.Map.Points.Count>=100 &&
                source!=null && source.CameraAccess.IsPlaying && source.DepthManager.IsDepthAvailable)
            {
                Session.Save();
                Session.Frames.StopRecording();
                saveRequested=true;
            }
            if(saveRequested && !autoSaved && !Session.Saving && !string.IsNullOrEmpty(Session.LastSavedStem))
            { autoSaved=true;Debug.Log("ROOMSCAN_DEVICE_TEST_SAVED "+Session.LastSavedStem); }
            if(Time.realtimeSinceStartup<nextWrite) return;
            nextWrite=Time.realtimeSinceStartup+5;
            var hud=GetComponent<QuestHud>();
            var report=new Report {
                version=Application.version,device=SystemInfo.deviceModel,scene=SceneManager.GetActiveScene().name,
                graphicsApi=SystemInfo.graphicsDeviceType.ToString(),colorSpace=QualitySettings.activeColorSpace.ToString(),
                status=source!=null ? source.Status : "Quest source missing",utc=DateTime.UtcNow.ToString("O"),
                cameraPermission=Permission.HasUserAuthorizedPermission("horizonos.permission.HEADSET_CAMERA"),
                scenePermission=Permission.HasUserAuthorizedPermission("com.oculus.permission.USE_SCENE"),
                cameraPlaying=source!=null && source.CameraAccess.IsPlaying,
                depthAvailable=source!=null && source.DepthManager.IsDepthAvailable,
                computeSupported=SystemInfo.supportsComputeShaders,readbackSupported=SystemInfo.supportsAsyncGPUReadback,
                realInputScene=Session.Mode==InputMode.QuestCamera && FindFirstObjectByType<SimulatedRoomSource>()==null,
                scanning=Session.Tabletop?.ScansObject??Session.Scanning,proceduralRenderer=Session.Display.ProceduralActive,
                mapAtCapacity=Session.Map.Points.Count>=Session.Map.Capacity,
                visiblePoints=Session.Display.VisiblePoints,pointScale=Session.Display.RadiusMultiplier,
                motionSkipped=source!=null?source.MotionSkipped:0,sampleWidth=source!=null?source.SampleWidth:0,
                sampleHeight=source!=null?source.SampleHeight:0,gpuKernelCheck=kernelCheck,
                texturedPatches=Session.Frames?.Surface.PatchCount??0,texturedTriangles=Session.Frames?.Surface.TriangleCount??0,
                rgbdKeyframes=Session.Frames?.RecordedFrames??0,rgbdRecording=Session.Frames?.Recording??false,
                recordingFolder=Session.Frames?.LastRecordingFolder,
                saving=Session.Saving,leftController=Session.Controls.Current.LeftConnected,
                rightController=Session.Controls.Current.RightConnected,inputFocus=OVRManager.hasInputFocus,
                controllerActions=Session.Controls.ActionCount,lastControllerAction=Session.Controls.LastAction,
                targetCaptureRate=source!=null?source.UpdatesPerSecond:0,actualCaptureRate=source!=null?source.ActualCaptureRate:0,
                pendingPhotos=source!=null?source.PendingPhotos:0,
                positionTracked=OVRPlugin.GetNodePositionTracked(OVRPlugin.Node.EyeCenter),
                sensorsActive=source!=null&&source.SensorsActive,sensorRestarts=source!=null?source.SensorRestarts:0,
                rgbCameraEnabled=source!=null&&source.UseRgbCamera,
                viewingSaved=Session.ViewingSaved,newScanPrompt=Session.Menu!=null&&Session.Menu.NewScanPrompt,
                tabletopActive=Session.Tabletop!=null&&Session.Tabletop.Active,tabletopStage=Session.Tabletop?.StageName,
                tabletopVisiblePoints=Session.Tabletop?.VisiblePointCount??0,tabletopViews=Session.Tabletop?.ScanViewCount??0,
                captureWidth=source?.CaptureWidth??0,captureHeight=source?.CaptureHeight??0,
                depthWidth=source?.DepthWidth??0,depthHeight=source?.DepthHeight??0,
                peakObjectIntegrationMs=source?.PeakObjectIntegrationMs??0,
                tabletopPoints=Session.Tabletop?.PointCount??0,tabletopMeshTriangles=Session.Tabletop?.MeshTriangleCount??0,
                hmdPresent=OVRManager.isHmdPresent,applicationFocused=Application.isFocused,
                sessionNotice=Session.Notice,
                coordinateStatus=Session.CoordinateStatus,loadedPlacement=Session.LoadedPlacement.ToString(),loadedFile=Session.LoadedFile,
                loading=Session.Loading,userPresent=OVRManager.instance!=null&&OVRManager.instance.isUserPresent,
                readbackTimeouts=source!=null?source.ReadbackTimeouts:0,
                menuVisible=Session.Menu!=null&&Session.Menu.Visible,savePrompt=Session.Menu!=null&&Session.Menu.SavePrompt,
                hudVisible=hud!=null&&hud.Panel!=null&&hud.Panel.gameObject.activeInHierarchy,
                hudFits=hud!=null&&hud.Fits,hudKoreanGlyphs=hud!=null&&hud.KoreanGlyphsPresent,
                hudRequiredHeight=hud!=null?hud.RequiredHeight:0,hudAvailableHeight=hud!=null?hud.AvailableHeight:0,
                geometryUsesWorldCoordinates=Session.Display.transform.parent==null&&Session.Display.transform.position==Vector3.zero,
                mapRevision=Session.Map.Revision,headPosition=Session.Viewer.transform.position,headEuler=Session.Viewer.transform.eulerAngles,
                firstPointPosition=Session.Map.Points.Count>0?Session.Map.Points[0].position:Vector3.zero,
                firstDisplayedPointPosition=Session.Map.Points.Count>0?Session.MapToWorld.MultiplyPoint3x4(Session.Map.Points[0].position):Vector3.zero,
                testMode=testMode,autoSaved=autoSaved,captureFrames=Session.CapturedFrames,
                validLastFrame=source!=null?source.ValidLastFrame:0,surfacePoints=Session.Map.Points.Count,
                cameraWidth=source!=null?source.CameraAccess.CurrentResolution.x:0,
                cameraHeight=source!=null?source.CameraAccess.CurrentResolution.y:0,
                elapsedSeconds=elapsed,readbackMilliseconds=source!=null?source.ReadbackMilliseconds:0,
                frameIntervalMilliseconds=Time.smoothDeltaTime*1000,meshMilliseconds=Session.MeshMilliseconds,
                savedStem=Session.LastSavedStem };
            string json=JsonUtility.ToJson(report,true);
            try { File.WriteAllText(Path.Combine(folder,"latest.json"),json); }
            catch(Exception e) { Debug.LogWarning("ROOMSCAN_DIAGNOSTIC_WRITE "+e.Message); }
            Debug.Log("ROOMSCAN_DEVICE_STATUS "+JsonUtility.ToJson(report));
        }
    }
}
