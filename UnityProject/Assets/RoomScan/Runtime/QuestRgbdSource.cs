using System;
using System.Collections;
using System.Runtime.InteropServices;
using Meta.XR;
using Unity.Collections;
using Meta.XR.EnvironmentDepth;
using UnityEngine;
using UnityEngine.Android;
using UnityEngine.Rendering;

namespace RoomScan
{
    // Reads the public depth shader globals; no SDK reflection/private descriptors.
    public sealed class QuestRgbdSource : MonoBehaviour
    {
        public ScanSession Session;
        public PassthroughCameraAccess CameraAccess;
        public EnvironmentDepthManager DepthManager;
        public Transform TrackingSpace;
        public int SampleWidth=160, SampleHeight=120;
        const int ObjectSampleLimit=320;
        public int CaptureWidth { get; private set; }
        public int CaptureHeight { get; private set; }
        public int DepthWidth { get; private set; }
        public int DepthHeight { get; private set; }
        public float PeakObjectIntegrationMs { get; private set; }
        public float UpdatesPerSecond=8, MaxDistance=6;
        public float IntegrationBudgetMilliseconds=3;
        public bool FlipRgbY;
        public bool UseRgbCamera=false;
        const string CameraPermission="horizonos.permission.HEADSET_CAMERA";
        bool requestedColorPermission;
        public string ColorStatus=>Permission.HasUserAuthorizedPermission(CameraPermission)?
            "색상 카메라가 시작되면 A로 스캔하세요.":"색상 카메라 권한을 허용하세요. 형태만 찍으려면 왼 그립.";
        public string Status { get; private set; } = "Waiting for permissions";
        public float ReadbackMilliseconds { get; private set; }
        public int ValidLastFrame { get; private set; }
        public DateTime CameraTimestamp { get; private set; }
        public bool Pending { get; private set; }
        public float LastCaptureCpuMilliseconds { get; private set; }
        public int MotionSkipped { get; private set; }
        public float ActualCaptureRate=>Time.unscaledTime-lastIntegrated<1.5f?actualCaptureRate:0;
        public int PendingPhotos { get; private set; }
        public bool SensorsActive { get; private set; }
        public int SensorRestarts { get; private set; }
        public int ReadbackTimeouts { get; private set; }
        ComputeShader capture;
        ComputeBuffer samples;
        int kernel;
        bool closing,applicationPaused;
        float pendingStarted;
        DateTime lastTimestamp;
        DateTime motionTimestamp;
        Pose motionPose;
        float stableSince,lastDepthPoseTime;
        CaptureSample[] queued;
        int queuedCount,queuedIndex,queuedGeneration,queuedWidth,queuedHeight;
        Pose queuedPose;
        Matrix4x4 queuedDepthProjection;
        ObjectColorFrame queuedObjectPhoto;
        bool objectPhotoPending;
        float rateStarted,lastIntegrated=-10,actualCaptureRate;
        int rateFrames;

        sealed class PhotoReadback
        {
            public RgbdFrameInfo info;
            public CaptureSample[] samples;
            public Texture2D image;
            public int generation;
            public bool samplesReady,imageReady,failed,finished;
        }

        TabletopStudy Study=>Session!=null&&Session.Tabletop!=null&&Session.Tabletop.Active?Session.Tabletop:null;
        bool WantsCapture=>Session!=null&&(Study!=null?Study.WantsDepth:
            Session.Scanning&&(Session.Frames==null||!Session.Frames.Replaying));
        bool CaptureRgb=>UseRgbCamera&&(Study==null||Study.ScansObject);

        void Update()
        {
            if(queuedCount==0 || Session==null) return;
            if(!WantsCapture || queuedGeneration!=Session.Generation) { queuedCount=0;queuedObjectPhoto=null;return; }
            var study=Study;
            if(study!=null&&!study.ScansObject)
            {
                int count=queuedCount;queuedCount=0;
                study.ObserveTable(queued,count);
                return;
            }
            if(queuedIndex==0)
            {
                ValidLastFrame=0;
                if(study==null) Session.BeginObservation(queuedPose);
                else study.BeginDepthFrame(queuedPose.position,queued,queuedWidth,queuedHeight);
            }
            float started=Time.realtimeSinceStartup;
            float until=started+(study!=null?1.25f:IntegrationBudgetMilliseconds)*.001f;
            while(queuedIndex<queuedCount)
            {
                int index=queuedIndex++;
                var p=queued[index];
                if(p.position.w>.5f)
                {
                    if(study!=null)
                    {
                        if(study.Contains(p))
                        {
                            ValidLastFrame++;
                            // Split preview updates over alternating samples. Every sample is kept for keyframe fusion.
                            if(((index%queuedWidth+index/queuedWidth+rateFrames)&1)==0) study.IntegratePreview(p);
                        }
                    }
                    else
                    {
                        Session.Map.Integrate(p.position,p.normalRadius,new Color(p.color.x,p.color.y,p.color.z,1),p.normalRadius.w);
                        ValidLastFrame++;
                    }
                }
                if(queuedIndex%32==0 && Time.realtimeSinceStartup>=until)
                {
                    if(study!=null) PeakObjectIntegrationMs=Mathf.Max(PeakObjectIntegrationMs,(Time.realtimeSinceStartup-started)*1000);
                    return;
                }
            }
            queuedCount=0;
            if(study!=null)
            {
                PeakObjectIntegrationMs=Mathf.Max(PeakObjectIntegrationMs,(Time.realtimeSinceStartup-started)*1000);
                study.CompletedFrame(queuedPose.position,ValidLastFrame,queued,queuedWidth,queuedHeight,queuedDepthProjection,queuedObjectPhoto);
                queuedObjectPhoto=null;
            }
            else Session.CapturedFrames++;
            rateFrames++;lastIntegrated=Time.unscaledTime;
            if(Time.unscaledTime-rateStarted>=1)
            { actualCaptureRate=rateFrames/(Time.unscaledTime-rateStarted);rateFrames=0;rateStarted=Time.unscaledTime; }
            if(study!=null) return;
            Status=ValidLastFrame>0?"Live room surface accumulating":"No valid aligned surface; inspect depth/RGB pose";
            if(Session.Map.Points.Count>=Session.Map.Capacity&&Session.Scanning)
            {
                Session.ToggleScanning();Session.Notice="점 지도가 가득 찼습니다 · 양쪽 스틱으로 저장 후 새 스캔";
                if(Session.Menu!=null) Session.Menu.Visible=true;
            }
        }

        IEnumerator Start()
        {
            if (Application.isEditor || Application.platform!=RuntimePlatform.Android)
            { Status="Quest mode requires an Android headset. Open Simulator on Mac."; yield break; }
            if (!SystemInfo.supportsComputeShaders || !SystemInfo.supportsAsyncGPUReadback)
            { Status="Compute shaders / GPU readback unavailable"; yield break; }
            const string scenePermission="com.oculus.permission.USE_SCENE";
            if(!Permission.HasUserAuthorizedPermission(scenePermission)) Permission.RequestUserPermission(scenePermission);
            while(!Permission.HasUserAuthorizedPermission(scenePermission))
            {
                Status="공간 권한을 허용해야 깊이를 스캔할 수 있어요.";
                yield return new WaitForSeconds(.5f);
            }
            if(!EnvironmentDepthManager.IsSupported)
            { Status="Depth API not supported by current headset or XR setup";yield break; }
            if(!PassthroughCameraAccess.IsSupported) UseRgbCamera=false;
            CameraAccess.enabled=true;DepthManager.enabled=true;
            capture=Instantiate(Resources.Load<ComputeShader>("CaptureSurface"));
            kernel=capture.FindKernel("Capture");
            int maxSamples=Mathf.Max(SampleWidth*SampleHeight,Study!=null?ObjectSampleLimit*ObjectSampleLimit:0);
            samples=new ComputeBuffer(maxSamples,Marshal.SizeOf<CaptureSample>());
            queued=new CaptureSample[maxSamples];
            SetSensorsActive(true);
            float next=0;
            var endOfFrame=new WaitForEndOfFrame();
            while (!closing)
            {
                yield return endOfFrame;
                bool live=WantsCapture&&!applicationPaused&&OVRManager.hasInputFocus;
                // Keep SDK depth textures alive across A/prompt/save/load. Only accumulation pauses.
                // Disabling a provider while a GPU request references its external texture is unsafe.
                if(!live) { Status="점 누적 일시정지 · 깊이 센서 유지";continue; }
                if(Pending&&Time.realtimeSinceStartup-pendingStarted>1.5f)
                {
                    ReadbackTimeouts++;
                    if(Study!=null) { Study.SensorTimeout();continue; }
                    Session.ToggleScanning();
                    Status="카메라 응답 지연 · 센서 재연결 대기";
                    Session.Notice="카메라 응답이 늦어 스캔을 멈췄습니다 · A로 다시 연결";
                    if(Session.Menu!=null) Session.Menu.Visible=true;
                    continue;
                }
                if (Pending || queuedCount>0 || Time.realtimeSinceStartup<next) continue;
                bool rgb=CaptureRgb;
                if ((rgb&&!CameraAccess.IsPlaying) || !DepthManager.IsDepthAvailable)
                { Status="Waiting for real camera + environment depth"; continue; }
                if(!OVRPlugin.GetNodePositionTracked(OVRPlugin.Node.EyeCenter))
                { Status="위치 추적 대기 · 주변을 밝게 하고 고개를 천천히 움직여주세요";continue; }
                if (rgb&&CameraAccess.Timestamp==lastTimestamp) continue;
                Pose currentPose=rgb?CameraAccess.GetCameraPose():new Pose(Session.Viewer.transform.position,Session.Viewer.transform.rotation);
                bool objectScan=Study?.ScansObject==true;
                float now=Time.realtimeSinceStartup;
                double dt=rgb&&motionTimestamp!=default?(CameraAccess.Timestamp-motionTimestamp).TotalSeconds:
                    objectScan&&lastDepthPoseTime>0?now-lastDepthPoseTime:0;
                bool hasMotionSample=dt>0&&dt<2;
                float turnSpeed=hasMotionSample?Quaternion.Angle(currentPose.rotation,motionPose.rotation)/(float)dt:0;
                float moveSpeed=hasMotionSample?Vector3.Distance(currentPose.position,motionPose.position)/(float)dt:0;
                if(turnSpeed>(objectScan?52:75)||moveSpeed>(objectScan?.55f:.8f))
                { stableSince=now;MotionSkipped++;Status="잠시 멈춰 선명한 시점을 확보하세요."; }
                if(rgb) motionTimestamp=CameraAccess.Timestamp;
                else motionTimestamp=default;
                lastDepthPoseTime=now;motionPose=currentPose;
                if(now-stableSince<(objectScan?.10f:.06f)) continue;
                next=Time.realtimeSinceStartup+1f/Mathf.Clamp(UpdatesPerSecond,1,15);
                Capture(rgb,turnSpeed);
            }
        }

        void Capture(bool useRgb,float turnSpeed)
        {
            float cpuStart=Time.realtimeSinceStartup;
            Texture depth=Shader.GetGlobalTexture("_EnvironmentDepthTexture");
            Matrix4x4[] matrices=Shader.GetGlobalMatrixArray("_EnvironmentDepthReprojectionMatrices");
            Texture rgb=useRgb?CameraAccess.GetTexture():Texture2D.whiteTexture;
            if(depth==null || depth.dimension!=TextureDimension.Tex2DArray || rgb==null || matrices.Length<1)
            { Status="Waiting for public depth texture + reprojection matrix"; return; }
            if(Mathf.Abs(matrices[0].determinant)<1e-9f)
            { Status="Invalid depth reprojection matrix"; return; }

            Pose sensorPose=useRgb?CameraAccess.GetCameraPose():new Pose(Session.Viewer.transform.position,Session.Viewer.transform.rotation);
            // SDK 85 GetCameraPose is expressed in tracking coordinates. Preserve origin transforms.
            Vector3 pos=useRgb&&TrackingSpace!=null ? TrackingSpace.TransformPoint(sensorPose.position) : sensorPose.position;
            Quaternion rot=useRgb&&TrackingSpace!=null ? TrackingSpace.rotation*sensorPose.rotation : sensorPose.rotation;
            Vector3 basis=sensorPose.position+sensorPose.rotation*Vector3.forward;
            Vector2 uv0=useRgb?CameraAccess.WorldToViewportPoint(basis,sensorPose):new Vector2(.5f,.5f);
            Vector2 ux=useRgb?CameraAccess.WorldToViewportPoint(basis+sensorPose.rotation*Vector3.right,sensorPose)-uv0:Vector2.right;
            Vector2 uy=useRgb?CameraAccess.WorldToViewportPoint(basis+sensorPose.rotation*Vector3.up,sensorPose)-uv0:Vector2.up;
            Matrix4x4 inverseDepth=matrices[0].inverse;
            Vector4 centre=inverseDepth*new Vector4(0,0,1,0);
            Vector3 depthOrigin=Mathf.Abs(centre.w)>1e-7f?(Vector3)centre/centre.w:Session.Viewer.transform.position;
            if(!useRgb) pos=depthOrigin;
            var study=Study;
            bool objectCapture=study?.ScansObject==true;
            int width=objectCapture?Mathf.Min(depth.width,ObjectSampleLimit):SampleWidth;
            int height=objectCapture?Mathf.Min(depth.height,ObjectSampleLimit):SampleHeight;
            var worldToRgb=Matrix4x4.TRS(pos,rot,Vector3.one).inverse;
            var rgbProjection=new Vector4(uv0.x,uv0.y,ux.x,uy.y);
            DepthWidth=depth.width;DepthHeight=depth.height;
            CaptureWidth=width;CaptureHeight=height;
            capture.SetMatrix("_DepthToWorld",inverseDepth);
            capture.SetMatrix("_WorldToRgb",worldToRgb);
            capture.SetVector("_RgbUv",rgbProjection);
            capture.SetVector("_CaptureOrigin",depthOrigin);
            capture.SetInt("_ObjectCapture",objectCapture?1:0);
            if(objectCapture)
            {
                capture.SetVector("_ObjectCrop",study.DepthCrop);
                capture.SetFloat("_ObjectHeight",study.DepthCropHeight);
            }
            capture.SetInt("_Width",width);capture.SetInt("_Height",height);
            capture.SetInt("_DepthWidth",depth.width); capture.SetInt("_DepthHeight",depth.height);
            capture.SetInt("_FlipRgbY",FlipRgbY?1:0);
            capture.SetInt("_UseRgb",useRgb?1:0);
            capture.SetFloat("_MinDistance",.25f); capture.SetFloat("_MaxDistance",MaxDistance);
            capture.SetTexture(kernel,"_Depth",depth); capture.SetTexture(kernel,"_Rgb",rgb);
            capture.SetBuffer(kernel,"_Samples",samples);
            RenderTexture snapshot=null;
            RgbdFrameInfo frameInfo=null;
            if(useRgb&&Study==null&&Session.Frames!=null && PendingPhotos==0 &&
                (Session.PresentationMode==4 || Session.Frames.Recording) && Session.Frames.ReserveFrame())
            {
                frameInfo=new RgbdFrameInfo {
                    source=Session.SourceLabel,rgbTimestampUtc=CameraAccess.Timestamp.ToString("O"),
                    width=SampleWidth,height=SampleHeight,rgbWidth=rgb.width,rgbHeight=rgb.height,
                    depthWidth=depth.width,depthHeight=depth.height,captureSeconds=Time.realtimeSinceStartupAsDouble,
                    cameraPosition=pos,cameraRotation=rot,rgbProjection=new Vector4(uv0.x,uv0.y,ux.x,uy.y),
                    flipRgbY=FlipRgbY,depthToWorld=matrices[0].inverse };
                snapshot=RenderTexture.GetTemporary(rgb.width,rgb.height,0,RenderTextureFormat.ARGB32,RenderTextureReadWrite.sRGB);
                bool previous=GL.sRGBWrite;
                GL.sRGBWrite=QualitySettings.activeColorSpace==ColorSpace.Linear;
                Graphics.Blit(rgb,snapshot);GL.sRGBWrite=previous;
            }
            capture.Dispatch(kernel,(width+7)/8,(height+7)/8,1);
            int generation=Session.Generation;
            ObjectColorFrame objectPhoto=null;
            if(objectCapture&&useRgb&&!objectPhotoPending&&study.ReserveColorFrame(depthOrigin))
            {
                Vector4 box=study.DepthCrop;
                objectPhoto=ObjectColorFrame.Create(worldToRgb,pos,rgbProjection,FlipRgbY,
                    new Vector3(box.x,box.z,box.y),box.w,study.DepthCropHeight,rgb.width,rgb.height,turnSpeed);
                if(objectPhoto!=null) ReadObjectColor(rgb,objectPhoto,generation);
            }
            Matrix4x4 depthProjection=matrices[0];
            PhotoReadback photo=null;
            if(snapshot!=null)
            {
                photo=new PhotoReadback { info=frameInfo,generation=generation };
                PendingPhotos++;
            }
            float started=Time.realtimeSinceStartup;
            lastTimestamp=CameraTimestamp=useRgb?CameraAccess.Timestamp:DateTime.UtcNow;
            Pending=true;
            pendingStarted=Time.realtimeSinceStartup;
            Status=useRgb?"Capturing real RGB + depth":"Capturing environment depth / RGB camera OFF";
            AsyncGPUReadback.Request(samples,width*height*Marshal.SizeOf<CaptureSample>(),0,request=>
            {
                Pending=false;
                try
                {
                    if(closing || this==null || Session==null) { if(photo!=null) photo.failed=true;return; }
                    ReadbackMilliseconds=(Time.realtimeSinceStartup-started)*1000;
                    if(request.hasError) { Status="GPU readback failed; no simulated fallback";if(photo!=null) photo.failed=true;return; }
                    if(generation!=Session.Generation || !WantsCapture)
                    { if(photo!=null) photo.failed=true;return; }
                    var data=request.GetData<CaptureSample>();
                    NativeArray<CaptureSample>.Copy(data,queued,data.Length);
                    queuedIndex=0;queuedCount=data.Length;queuedGeneration=generation;queuedPose=new Pose(objectCapture?depthOrigin:pos,rot);
                    queuedWidth=width;queuedHeight=height;
                    queuedDepthProjection=depthProjection;
                    queuedObjectPhoto=objectPhoto;
                    if(photo!=null) { photo.samples=new CaptureSample[data.Length];Array.Copy(queued,photo.samples,data.Length); }
                    Status="Integrating stable depth samples";
                }
                catch(Exception e) { if(photo!=null) photo.failed=true;Status="Sample frame failed: "+e.Message;Debug.LogException(e); }
                finally { if(photo!=null) { photo.samplesReady=true;FinishPhoto(photo); } }
            });
            if(snapshot!=null)
            {
                // ReadPixels forced a GPU/main-thread sync. Read the frozen photo independently.
                AsyncGPUReadback.Request(snapshot,0,TextureFormat.RGBA32,request=>
                {
                    try
                    {
                        if(closing || this==null || Session==null || request.hasError || generation!=Session.Generation)
                        { photo.failed=true;return; }
                        photo.image=new Texture2D(snapshot.width,snapshot.height,TextureFormat.RGBA32,false);
                        photo.image.LoadRawTextureData(request.GetData<byte>());photo.image.Apply(false);
                    }
                    catch(Exception e) { photo.failed=true;Debug.LogException(e); }
                    finally
                    {
                        RenderTexture.ReleaseTemporary(snapshot);photo.imageReady=true;FinishPhoto(photo);
                    }
                });
            }
            LastCaptureCpuMilliseconds=(Time.realtimeSinceStartup-cpuStart)*1000;
        }

        void ReadObjectColor(Texture rgb,ObjectColorFrame photo,int generation)
        {
            var target=RenderTexture.GetTemporary(photo.Width,photo.Height,0,RenderTextureFormat.ARGB32,RenderTextureReadWrite.sRGB);
            bool previous=GL.sRGBWrite;
            GL.sRGBWrite=QualitySettings.activeColorSpace==ColorSpace.Linear;
            try { Graphics.Blit(rgb,target,photo.Crop.size,photo.Crop.position); }
            finally { GL.sRGBWrite=previous; }
            objectPhotoPending=true;
            AsyncGPUReadback.Request(target,0,TextureFormat.RGBA32,request=>
            {
                try
                {
                    if(!closing&&this!=null&&Session!=null&&generation==Session.Generation&&!request.hasError)
                        photo.Pixels=request.GetData<Color32>().ToArray();
                }
                catch(Exception e) { Debug.LogException(e); }
                finally
                {
                    RenderTexture.ReleaseTemporary(target);
                    objectPhotoPending=false;
                }
            });
        }

        void FinishPhoto(PhotoReadback photo)
        {
            if(photo.finished || !photo.samplesReady || !photo.imageReady) return;
            photo.finished=true;PendingPhotos--;
            if(photo.failed || closing || this==null || Session==null || photo.generation!=Session.Generation || !Session.Scanning)
            { if(photo.image!=null) Destroy(photo.image);return; }
            Session.Frames.Accept(new RgbdFrame { info=photo.info,samples=photo.samples,image=photo.image });
        }

        void SetSensorsActive(bool active)
        {
            if(SensorsActive==active||CameraAccess==null||DepthManager==null) return;
            SensorsActive=active;
            if(!active)
            {
                // A frozen camera/native fence must not keep running while the user views a saved scan or a system menu.
                if(Session!=null) Session.InvalidatePendingObservations();
                queuedCount=0;CameraAccess.gameObject.SetActive(false);DepthManager.gameObject.SetActive(false);
            }
            else
            {
                SensorRestarts++;lastTimestamp=motionTimestamp=default;stableSince=Time.realtimeSinceStartup;
                if(Pending) pendingStarted=Time.realtimeSinceStartup;
                rateStarted=Time.unscaledTime;rateFrames=0;actualCaptureRate=0;
                DepthManager.gameObject.SetActive(true);
                CameraAccess.gameObject.SetActive(UseRgbCamera&&Permission.HasUserAuthorizedPermission(CameraPermission));
            }
        }

        public void ToggleRgbCamera()
        {
            if(Session.Map.Points.Count>0) { Session.Notice="카메라 모드 전환은 현재 스캔을 초기화한 뒤 가능합니다";return; }
            if(Session.Scanning||Pending||PendingPhotos>0) { Session.Notice="A로 누적을 정지한 뒤 색상 모드를 전환하세요";return; }
            Session.Notice=ToggleColorForCapture();
        }

        public string ToggleColorForCapture()
        {
            if(Pending||PendingPhotos>0) return "깊이 처리 완료 후 다시 눌러주세요";
            if(!UseRgbCamera&&!PassthroughCameraAccess.IsSupported) return "이 기기에서 색상 카메라를 열 수 없습니다";
            UseRgbCamera=!UseRgbCamera;
            lastTimestamp=motionTimestamp=default;
            if(!UseRgbCamera)
            {
                requestedColorPermission=false;
                CameraAccess.gameObject.SetActive(false);
                return "형태만 스캔합니다. 왼 그립으로 색상을 켤 수 있어요.";
            }
            PrepareColor();
            return ColorReady?"색상 스캔이 켜졌어요.":ColorStatus;
        }
        public bool ColorReady=>!UseRgbCamera||CameraAccess.IsPlaying;

        public void PrepareColor()
        {
            if(!UseRgbCamera||Application.platform!=RuntimePlatform.Android||!PassthroughCameraAccess.IsSupported) return;
            if(Permission.HasUserAuthorizedPermission(CameraPermission))
            {
                if(SensorsActive) CameraAccess.gameObject.SetActive(true);
                return;
            }
            if(!SensorsActive||requestedColorPermission) return;
            requestedColorPermission=true;
            var callbacks=new PermissionCallbacks();
            callbacks.PermissionGranted+=_=>{ if(this!=null&&SensorsActive&&UseRgbCamera) CameraAccess.gameObject.SetActive(true); };
            Permission.RequestUserPermission(CameraPermission,callbacks);
        }

        void CancelQueuedObservation()
        {
            if(Session!=null) Session.InvalidatePendingObservations();queuedCount=0;
            lastDepthPoseTime=0;motionTimestamp=default;
        }
        void OnApplicationPause(bool paused)
        {
            applicationPaused=paused;
            if(paused) CancelQueuedObservation();else if(Pending) pendingStarted=Time.realtimeSinceStartup;
        }
        void OnApplicationFocus(bool focused) { if(!focused) CancelQueuedObservation(); }

        void OnDestroy()
        {
            closing=true;
            if(Pending || PendingPhotos>0) AsyncGPUReadback.WaitAllRequests();
            SetSensorsActive(false);
            samples?.Dispose();
            if(capture!=null) Destroy(capture);
        }
    }
}
