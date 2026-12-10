using System;
using System.IO;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEditor.SceneManagement;
using UnityEditor.XR.Management;
using UnityEditor.XR.Management.Metadata;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.XR.Management;
using Meta.XR;
using Meta.XR.EnvironmentDepth;

namespace RoomScan.Editor
{
    public static class StarterSetup
    {
        const string ScenePath="Assets/RoomScan/Scenes/";

        public static void BuildAndValidate()
        {
            CreateExamples();
            StarterValidation.Run();
            StereoValidation.Run();
            RgbdFrameValidation.Run();
            QuestInteractionValidation.Run();
            ScanCoordinateValidation.Run();
            TabletopValidation.Run();
            BuildMac();
        }

        public static void BuildQuestAndValidate()
        {
            CreateExamples();
            StarterValidation.Run();
            StereoValidation.Run();
            RgbdFrameValidation.Run();
            QuestInteractionValidation.Run();
            ScanCoordinateValidation.Run();
            TabletopValidation.Run();
            BuildQuest();
        }

        [MenuItem("Room Scan/Create or refresh example scenes")]
        public static void CreateExamples()
        {
            Directory.CreateDirectory(ScenePath);
            PlayerSettings.companyName="CoursePrototype";
            PlayerSettings.productName="Room Scan Starter";
            PlayerSettings.bundleVersion="0.38.1";
            PlayerSettings.SetApplicationIdentifier(NamedBuildTarget.Android,"edu.prototype.roomscan");
            PlayerSettings.colorSpace=EditorUserBuildSettings.activeBuildTarget==BuildTarget.Android ? ColorSpace.Linear : ColorSpace.Gamma;
            PlayerSettings.defaultScreenWidth=1440; PlayerSettings.defaultScreenHeight=900;
            PlayerSettings.fullScreenMode=FullScreenMode.Windowed;
            PlayerSettings.runInBackground=true;
            PlayerSettings.iOS.microphoneUsageDescription="This prototype does not record audio. Meta XR includes optional audio APIs.";
            PlayerSettings.iOS.cameraUsageDescription="The Mac simulator uses a synthetic room. Headset camera access is used only on Quest.";
            PlayerSettings.Android.minSdkVersion=AndroidSdkVersions.AndroidApiLevel32;
            PlayerSettings.Android.targetArchitectures=AndroidArchitecture.ARM64;
            PlayerSettings.SetScriptingBackend(NamedBuildTarget.Android,ScriptingImplementation.IL2CPP);
            PlayerSettings.SetUseDefaultGraphicsAPIs(BuildTarget.Android,false);
            PlayerSettings.SetGraphicsAPIs(BuildTarget.Android,new[]{GraphicsDeviceType.Vulkan});
            PlayerSettings.stereoRenderingPath=StereoRenderingPath.Instancing;
            PlayerSettings.Android.applicationEntry=AndroidApplicationEntry.Activity;
            if(AssetDatabase.LoadAssetAtPath<Material>("Assets/RoomScan/Resources/SourceColor.mat")==null)
                AssetDatabase.CreateAsset(new Material(Shader.Find("Unlit/Color")),"Assets/RoomScan/Resources/SourceColor.mat");
            ConfigureXR();
            CreateSimulator();
            CreateQuest();
            EditorBuildSettings.scenes=new[]{
                new EditorBuildSettingsScene(ScenePath+"Simulator.unity",true),
                new EditorBuildSettingsScene(ScenePath+"QuestScan.unity",false)};
            EditorSceneManager.OpenScene(ScenePath+"Simulator.unity");
            AssetDatabase.SaveAssets();
            Debug.Log("ROOMSCAN_SETUP_OK: Simulator + QuestScan scenes created");
        }

        static void ConfigureXR()
        {
            const string settingsPath="Assets/XR/Settings";
            Directory.CreateDirectory(settingsPath);
            EditorBuildSettings.TryGetConfigObject(XRGeneralSettings.k_SettingsKey,out XRGeneralSettingsPerBuildTarget perTarget);
            if(perTarget==null)
            {
                perTarget=ScriptableObject.CreateInstance<XRGeneralSettingsPerBuildTarget>();
                AssetDatabase.CreateAsset(perTarget,settingsPath+"/XRGeneralSettingsPerBuildTarget.asset");
                EditorBuildSettings.AddConfigObject(XRGeneralSettings.k_SettingsKey,perTarget,true);
            }
            if(!perTarget.HasSettingsForBuildTarget(BuildTargetGroup.Android)) perTarget.CreateDefaultSettingsForBuildTarget(BuildTargetGroup.Android);
            if(!perTarget.HasManagerSettingsForBuildTarget(BuildTargetGroup.Android)) perTarget.CreateDefaultManagerSettingsForBuildTarget(BuildTargetGroup.Android);
            var general=perTarget.SettingsForBuildTarget(BuildTargetGroup.Android);
            general.InitManagerOnStart=true;
            if(!XRPackageMetadataStore.AssignLoader(general.Manager,"Unity.XR.Oculus.OculusLoader",BuildTargetGroup.Android))
                throw new Exception("Oculus XR loader assignment failed");
            EditorUtility.SetDirty(perTarget); EditorUtility.SetDirty(general); EditorUtility.SetDirty(general.Manager);
            var config=OVRProjectConfig.CachedProjectConfig;
            config.targetDeviceTypes=new System.Collections.Generic.List<OVRProjectConfig.DeviceType>{OVRProjectConfig.DeviceType.Quest3,OVRProjectConfig.DeviceType.Quest3S};
            config.insightPassthroughSupport=OVRProjectConfig.FeatureSupport.Required;
            config.sceneSupport=OVRProjectConfig.FeatureSupport.Required;
            config.anchorSupport=OVRProjectConfig.AnchorSupport.Enabled;
            config.requiresSystemKeyboard=true;
            config.systemLoadingScreenBackground=OVRProjectConfig.SystemLoadingScreenBackground.ContextualPassthrough;
            OVRProjectConfig.CommitProjectConfig(config);
            EditorBuildSettings.TryGetConfigObject("Unity.XR.Oculus.Settings",out Unity.XR.Oculus.OculusSettings oculus);
            if(oculus==null) oculus=AssetDatabase.LoadAssetAtPath<Unity.XR.Oculus.OculusSettings>(settingsPath+"/OculusSettings.asset");
            if(oculus==null)
            {
                oculus=ScriptableObject.CreateInstance<Unity.XR.Oculus.OculusSettings>();
                AssetDatabase.CreateAsset(oculus,settingsPath+"/OculusSettings.asset");
            }
            EditorBuildSettings.AddConfigObject("Unity.XR.Oculus.Settings",oculus,true);
            oculus.TargetQuest2=false; oculus.TargetQuest3=true; oculus.TargetQuest3S=true;
            oculus.m_StereoRenderingModeAndroid=Unity.XR.Oculus.OculusSettings.StereoRenderingModeAndroid.Multiview;
            EditorUtility.SetDirty(oculus);
        }

        static ScanSession Session(InputMode mode)
        {
            var go=new GameObject("Room Scan Session");
            var s=go.AddComponent<ScanSession>(); s.Mode=mode;
            s.Anchors=go.AddComponent<ScanAnchorService>();s.Anchors.Session=s;
            s.Display=new GameObject("Accumulated surface map").AddComponent<PointCloudDisplay>();
            if(mode==InputMode.QuestCamera) { s.Scanning=false;return s; }
            s.Menu=go.AddComponent<QuestMenu>();s.Menu.Session=s;
            s.Stereo=go.AddComponent<StereoInspector>(); s.Stereo.Session=s;
            s.Frames=go.AddComponent<RgbdFramePipeline>();s.Frames.Session=s;
            s.Frames.Surface=new GameObject("Recorded RGB surfaces").AddComponent<TexturedMeshDisplay>();
            return s;
        }

        static void CreateSimulator()
        {
            EditorSceneManager.NewScene(NewSceneSetup.EmptyScene,NewSceneMode.Single);
            var s=Session(InputMode.Simulator);
            var camera=new GameObject("Simulator Camera").AddComponent<Camera>(); camera.tag="MainCamera";
            camera.clearFlags=CameraClearFlags.SolidColor; camera.backgroundColor=new Color(.025f,.04f,.065f);
            camera.fieldOfView=72; camera.nearClipPlane=.05f; camera.farClipPlane=20;
            camera.transform.position=new Vector3(0,1.5f,-.6f); camera.gameObject.AddComponent<AudioListener>();
            s.Viewer=camera;
            var source=s.gameObject.AddComponent<SimulatedRoomSource>(); source.Session=s; source.Viewer=camera; s.Simulator=source;
            var boot=s.gameObject.AddComponent<SimulatorBootstrap>(); boot.Source=source;
            s.gameObject.AddComponent<PreviewRun>();
            s.gameObject.AddComponent<TextureMeshPreview>();
            s.gameObject.AddComponent<InteractionPreview>();
            EditorSceneManager.SaveScene(EditorSceneManager.GetActiveScene(),ScenePath+"Simulator.unity");
        }

        static void CreateQuest()
        {
            EditorSceneManager.NewScene(NewSceneSetup.EmptyScene,NewSceneMode.Single);
            var prefab=AssetDatabase.LoadAssetAtPath<GameObject>("Packages/com.meta.xr.sdk.core/Prefabs/OVRCameraRig.prefab");
            if(prefab==null) throw new Exception("Official OVRCameraRig prefab missing");
            var rigObject=(GameObject)PrefabUtility.InstantiatePrefab(prefab);
            var rig=rigObject.GetComponent<OVRCameraRig>();
            var manager=rigObject.GetComponent<OVRManager>();
            if(manager==null) manager=rigObject.AddComponent<OVRManager>();
            manager.trackingOriginType=OVRManager.TrackingOrigin.FloorLevel;
            manager.isInsightPassthroughEnabled=true;
            var layer=rigObject.AddComponent<OVRPassthroughLayer>();
            layer.overlayType=OVROverlay.OverlayType.Underlay;
            var viewer=rig.centerEyeAnchor.GetComponent<Camera>();
            viewer.tag="MainCamera"; viewer.clearFlags=CameraClearFlags.SolidColor; viewer.backgroundColor=new Color(0,0,0,0);
            viewer.nearClipPlane=.05f; viewer.farClipPlane=20;
            var s=Session(InputMode.QuestCamera); s.Viewer=viewer;
            s.PresentationMode=1;
            s.CellSize=.025f; s.MaximumPoints=180000;
            s.Display.UseProcedural=true; s.Display.RadiusMultiplier=.8f; s.Display.MinimumObservations=1;
            var source=s.gameObject.AddComponent<QuestRgbdSource>(); source.Session=s; source.TrackingSpace=rig.trackingSpace;
            var cameraObject=new GameObject("Left passthrough camera"); cameraObject.SetActive(false);
            var access=cameraObject.AddComponent<PassthroughCameraAccess>();
            access.enabled=false;
            access.CameraPosition=PassthroughCameraAccess.CameraPositionType.Left;
            access.RequestedResolution=new Vector2Int(1280,960);access.MaxFramerate=30;
            source.CameraAccess=access;source.UseRgbCamera=true;
            var depthObject=new GameObject("Environment Depth"); depthObject.SetActive(false);
            var depth=depthObject.AddComponent<EnvironmentDepthManager>();
            depth.enabled=false; // Set options without starting a depth provider in the editor.
            depth.CustomTrackingSpace=rig.trackingSpace;
            depth.OcclusionShadersMode=OcclusionShadersMode.None; depth.RemoveHands=true;
            source.DepthManager=depth; s.Quest=source;
            var diagnostics=s.gameObject.AddComponent<QuestDiagnostics>(); diagnostics.Session=s;
            s.Tabletop=s.gameObject.AddComponent<TabletopStudy>();
            s.Tabletop.Session=s;s.Tabletop.Rig=rig;
            var objectDisplay=new GameObject("Scanned tabletop object").AddComponent<PointCloudDisplay>();
            objectDisplay.AnalysisCamera=viewer;objectDisplay.UseProcedural=true;objectDisplay.RadiusMultiplier=.75f;objectDisplay.MaximumVisiblePoints=6500;
            objectDisplay.gameObject.SetActive(false);
            s.Tabletop.Display=objectDisplay;
            var fusedObject=new GameObject("Fused tabletop mesh",typeof(MeshFilter),typeof(MeshRenderer));
            var fusedRenderer=fusedObject.GetComponent<MeshRenderer>();
            fusedRenderer.shadowCastingMode=ShadowCastingMode.Off;fusedRenderer.receiveShadows=false;
            fusedObject.SetActive(false);
            s.Tabletop.MeshDisplay=fusedObject.GetComponent<MeshFilter>();
            EditorSceneManager.SaveScene(EditorSceneManager.GetActiveScene(),ScenePath+"QuestScan.unity");
        }

        [MenuItem("Room Scan/Build Mac simulator")]
        public static void BuildMac()
        {
            PlayerSettings.colorSpace=ColorSpace.Gamma;
            if(!File.Exists(ScenePath+"Simulator.unity")) CreateExamples();
            Directory.CreateDirectory("../Builds");
            string previousBindings="../Builds/RuntimeActionBindings.json";
            if(File.Exists(previousBindings)) File.Delete(previousBindings);
            var report=BuildPipeline.BuildPlayer(new BuildPlayerOptions {
                scenes=new[]{ScenePath+"Simulator.unity"},locationPathName="../Builds/Room Scan Simulator.app",
                target=BuildTarget.StandaloneOSX,options=BuildOptions.None });
            if(report.summary.result!=BuildResult.Succeeded) throw new Exception("Mac build failed: "+report.summary.result);
            // MRUK loads this dylib dynamically; Unity's unused-plugin filtering may omit it.
            string app=Path.GetFullPath("../Builds/Room Scan Simulator.app");
            string pluginFolder=Path.Combine(app,"Contents/Plugins/ARM64");
            Directory.CreateDirectory(pluginFolder);
            var package=UnityEditor.PackageManager.PackageInfo.FindForAssetPath("Packages/com.meta.xr.mrutilitykit");
            File.Copy(Path.Combine(package.resolvedPath,"Plugins/MacArm/libmrutilitykitshared.dylib"),
                Path.Combine(pluginFolder,"libmrutilitykitshared.dylib"),true);
            var sign=new System.Diagnostics.ProcessStartInfo("/usr/bin/codesign","--force --deep --sign - \""+app+"\"") {
                UseShellExecute=false,RedirectStandardError=true,RedirectStandardOutput=true };
            using(var process=System.Diagnostics.Process.Start(sign))
            {
                string errors=process.StandardError.ReadToEnd(); process.WaitForExit();
                if(process.ExitCode!=0) throw new Exception("Local Mac signing failed: "+errors);
            }
            Debug.Log("ROOMSCAN_MAC_BUILD_OK");
        }

        [MenuItem("Room Scan/Build Quest APK")]
        public static void BuildQuest()
        {
            if(!BuildPipeline.IsBuildTargetSupported(BuildTargetGroup.Android,BuildTarget.Android))
                throw new Exception("Install Android Build Support + SDK/NDK + OpenJDK for Unity 6000.3.3f1 in Unity Hub first.");
            if(!File.Exists(ScenePath+"QuestScan.unity")) CreateExamples();
            PlayerSettings.colorSpace=ColorSpace.Linear;
            PlayerSettings.Android.targetArchitectures=AndroidArchitecture.ARM64;
            PlayerSettings.SetScriptingBackend(NamedBuildTarget.Android,ScriptingImplementation.IL2CPP);
            PlayerSettings.SetUseDefaultGraphicsAPIs(BuildTarget.Android,false);
            PlayerSettings.SetGraphicsAPIs(BuildTarget.Android,new[]{GraphicsDeviceType.Vulkan});
            PlayerSettings.bundleVersion="0.38.1";
            PlayerSettings.Android.bundleVersionCode=48;
            Directory.CreateDirectory("../Builds");
            var report=BuildPipeline.BuildPlayer(new BuildPlayerOptions {
                scenes=new[]{ScenePath+"QuestScan.unity"},locationPathName="../Builds/RoomScanStarter-0.38.1.apk",
                target=BuildTarget.Android,options=BuildOptions.Development });
            if(report.summary.result!=BuildResult.Succeeded) throw new Exception("Quest build failed: "+report.summary.result);
            Debug.Log("ROOMSCAN_QUEST_BUILD_OK");
        }
    }
}
