using System;
using System.Collections;
using System.IO;
using UnityEngine;

namespace RoomScan
{
    public sealed class TextureMeshPreview : MonoBehaviour
    {
        string output;
        void Awake()
        {
            string[] args=Environment.GetCommandLineArgs();int i=Array.IndexOf(args,"--roomscan-texture-preview");
            if(i<0 || i+1>=args.Length) return;
            output=args[i+1];GetComponent<ScanSession>().AutomatedPreview=true;
        }
        void Check(bool value,string message)
        {
            if(value) return;
            File.WriteAllText(Path.Combine(output,"FAILED.txt"),message);Debug.LogError("ROOMSCAN_TEXTURE_PREVIEW_FAILED "+message);
            Application.Quit(9);throw new Exception(message);
        }
        IEnumerator Start()
        {
            if(output==null) yield break;
            Directory.CreateDirectory(output);
            var s=GetComponent<ScanSession>();
            yield return new WaitForSeconds(1);
            s.Clear();s.Frames.StartRecording(Path.Combine(output,"recording"));
            yield return new WaitForSeconds(10);
            s.Frames.StopRecording();s.Scanning=false;
            var manifest=RgbdRecording.Open(s.Frames.LastRecordingFolder);
            Check(manifest.frames.Count>=7,"not enough recorded RGB/depth frames");
            Check(manifest.source.Contains("SIMULATED"),"synthetic provenance missing");
            var first=RgbdRecording.ReadFrame(s.Frames.LastRecordingFolder,manifest.frames[0]);
            int pink=0;foreach(var color in first.image.GetPixels32()) if(color.r>240 && color.g<20 && color.b>240) pink++;
            Check(pink<10,"source texture shader missing or magenta error material");first.ReleaseImage();
            Check(s.Frames.Surface.TriangleCount>500 && s.Frames.Surface.PatchCount<=s.Frames.Surface.MaximumPatches,"bounded textured mesh generation");
            int triangles=s.Frames.Surface.TriangleCount;
            s.Simulator.SetView(new Vector3(0,1.35f,-.15f),new Vector3(7,35,0));s.SetDisplayMode(4);
            yield return new WaitForSeconds(.3f);yield return new WaitForEndOfFrame();
            Screenshot("textured-mesh.png");s.Stereo.RenderPair();
            Eye(s.Stereo.LeftImage,"left-eye.png");Eye(s.Stereo.RightImage,"right-eye.png");
            s.SetDisplayMode(1);yield return new WaitForSeconds(.3f);yield return new WaitForEndOfFrame();Screenshot("surfel-comparison.png");
            // Independently accumulate the committed frames for an exact replay result check.
            var rule=new StereoFusionRule();var expected=new ScanMap(s.CellSize,s.MaximumPoints) {StereoRule=rule};
            foreach(string name in manifest.frames)
            {
                var frame=RgbdRecording.ReadFrame(s.Frames.LastRecordingFolder,name);
                expected.CapturePose=new Pose(frame.info.cameraPosition,frame.info.cameraRotation);rule.Observe(expected.CapturePose);
                foreach(var p in frame.samples) if(p.position.w>.5f) expected.Integrate(p.position,p.normalRadius,p.color,p.normalRadius.w);
                frame.ReleaseImage();
            }
            string recording=s.Frames.LastRecordingFolder;s.SetDisplayMode(4);s.Frames.BeginReplay(recording);
            float until=Time.realtimeSinceStartup+25;
            while(!s.Frames.ReplayFinished && Time.realtimeSinceStartup<until) yield return null;
            Check(s.Frames.ReplayFinished,"replay did not complete");
            s.Scanning=false;
            Check(s.Map.Points.Count==expected.Points.Count,"replay point count differs from recorded input");
            for(int i=0;i<expected.Points.Count;i++)
                Check((s.Map.Points[i].position-expected.Points[i].position).sqrMagnitude<1e-10f,"replay world coordinates changed");
            Check(s.Frames.Surface.TriangleCount==triangles,"replay mesh differs from original keyframes");
            yield return new WaitForEndOfFrame();Screenshot("replayed-mesh.png");
            File.Copy(Path.Combine(recording,manifest.frames[0]+".png"),Path.Combine(output,"recorded-rgb.png"),true);
            File.WriteAllText(Path.Combine(output,"result.json"),
                "{\"version\":\"0.5.0\",\"source\":\"synthetic room, not Quest\",\"recordedFrames\":"+manifest.frames.Count+
                ",\"replayPoints\":"+s.Map.Points.Count+",\"triangles\":"+triangles+",\"patches\":"+s.Frames.Surface.PatchCount+
                ",\"exactReplayWorldPositions\":true,\"questTested\":false,\"gaussianTraining\":false}");
            Debug.Log("ROOMSCAN_TEXTURE_PREVIEW_OK "+output);yield return null;Application.Quit(0);
        }
        void Screenshot(string name)
        {
            var image=ScreenCapture.CaptureScreenshotAsTexture();
            File.WriteAllBytes(Path.Combine(output,name),image.EncodeToPNG());Destroy(image);
        }
        void Eye(RenderTexture rt,string name)
        {
            var previous=RenderTexture.active;RenderTexture.active=rt;
            var image=new Texture2D(rt.width,rt.height,TextureFormat.RGBA32,false);
            image.ReadPixels(new Rect(0,0,rt.width,rt.height),0,0);image.Apply(false);
            File.WriteAllBytes(Path.Combine(output,name),image.EncodeToPNG());Destroy(image);RenderTexture.active=previous;
        }
    }
}
