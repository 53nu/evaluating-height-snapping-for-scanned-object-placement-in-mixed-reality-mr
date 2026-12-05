using System;
using System.Collections;
using System.IO;
using UnityEngine;

namespace RoomScan
{
    // Opt-in local preview runner. Never enabled without an explicit command-line flag.
    public sealed class PreviewRun : MonoBehaviour
    {
        void Awake()
        {
            if(Array.IndexOf(Environment.GetCommandLineArgs(),"--roomscan-preview")>=0)
                GetComponent<ScanSession>().AutomatedPreview=true;
        }
        IEnumerator Start()
        {
            string[] args=Environment.GetCommandLineArgs();
            int flag=Array.IndexOf(args,"--roomscan-preview");
            if(flag<0 || flag+1>=args.Length) yield break;
            string output=args[flag+1];
            Directory.CreateDirectory(output);
            try { File.WriteAllText(Path.Combine(output,"gpu-capture-checks.txt"),GpuCaptureValidation.Run()); }
            catch(Exception e) { Debug.LogException(e); Application.Quit(3); yield break; }
            var s=GetComponent<ScanSession>();
            yield return new WaitForSeconds(28);
            s.ToggleScanning();
            // Save a broad view of accumulated surfaces, while keeping the source hidden.
            s.Simulator.SetView(new Vector3(0,1.35f,-.15f),new Vector3(7,0,0));
            s.SetDisplayMode(1);
            yield return null;
            Vector3 target=new Vector3(.9f,1.15f,.85f);
            s.Stereo.Pick(new Ray(s.Viewer.transform.position,(target-s.Viewer.transform.position).normalized));
            s.Save();
            while(s.Saving) yield return null;
            if(s.LastSavedStem==null) { Debug.LogError("ROOMSCAN_SAVE_FAILED");Application.Quit(4);yield break; }
            yield return new WaitForEndOfFrame();
            var image=ScreenCapture.CaptureScreenshotAsTexture();
            File.WriteAllBytes(Path.Combine(output,"simulator-preview.png"),image.EncodeToPNG());
            Destroy(image);
            s.Stereo.RenderPair();
            WriteEye(s.Stereo.LeftImage,Path.Combine(output,"left-eye.png"));
            WriteEye(s.Stereo.RightImage,Path.Combine(output,"right-eye.png"));
            s.SetDisplayMode(2); yield return new WaitForSeconds(.25f); yield return new WaitForEndOfFrame();
            image=ScreenCapture.CaptureScreenshotAsTexture();
            File.WriteAllBytes(Path.Combine(output,"depth-preview.png"),image.EncodeToPNG()); Destroy(image);
            s.SetDisplayMode(3); yield return new WaitForSeconds(.25f); yield return new WaitForEndOfFrame();
            image=ScreenCapture.CaptureScreenshotAsTexture();
            File.WriteAllBytes(Path.Combine(output,"disparity-preview.png"),image.EncodeToPNG()); Destroy(image);
            s.SetDisplayMode(1);
            if(!s.Stereo.HasSelection) { Debug.LogError("ROOMSCAN_STEREO_SELECTION_FAILED"); Application.Quit(5); yield break; }
            float projected=(s.Stereo.LeftViewport.x-s.Stereo.RightViewport.x)*StereoInspector.ImageWidth;
            if(Mathf.Abs(projected-s.Stereo.PredictedPixels)>.01f || Mathf.Abs(s.Stereo.LeftViewport.y-s.Stereo.RightViewport.y)>.0001f)
            { Debug.LogError("ROOMSCAN_STEREO_RENDER_GEOMETRY_FAILED"); Application.Quit(6); yield break; }
            File.WriteAllText(Path.Combine(output,"stereo-runtime-checks.txt"),
                $"PASS: runtime eye cameras, selection and projected disparity agree. Z={s.Stereo.AxialDepth:F4}m; projected={projected:F4}px; predicted={s.Stereo.PredictedPixels:F4}px. Virtual rig only; not RGB-camera disparity.\n");
            File.WriteAllText(Path.Combine(output,"preview-result.json"),
                "{\"source\":\"synthetic room\",\"points\":"+s.Map.Points.Count+",\"merged\":"+s.Map.Merged+",\"capturedFrames\":"+s.CapturedFrames+",\"stereoBlockedCandidates\":"+s.StereoRule.Rejected+"}");
            Debug.Log("ROOMSCAN_PREVIEW_OK "+output);
            int before=s.Map.Points.Count;
            s.Clear(); s.LoadLatest();
            while(s.Loading) yield return null;
            if(s.Map.Points.Count!=before || s.Scanning)
            { Debug.LogError("ROOMSCAN_SAVE_LOAD_FAILED"); Application.Quit(4); yield break; }
            File.WriteAllText(Path.Combine(output,"save-load-checks.txt"),"PASS: save, clear and restore preserve point count; loaded scan remains paused.");
            yield return new WaitForSeconds(.5f);
            Application.Quit(s.Map.Points.Count>100 ? 0:2);
        }

        static void WriteEye(RenderTexture rt,string path)
        {
            var previous=RenderTexture.active; RenderTexture.active=rt;
            var image=new Texture2D(rt.width,rt.height,TextureFormat.RGB24,false);
            image.ReadPixels(new Rect(0,0,rt.width,rt.height),0,0); image.Apply();
            File.WriteAllBytes(path,image.EncodeToPNG()); Destroy(image); RenderTexture.active=previous;
        }
    }
}
