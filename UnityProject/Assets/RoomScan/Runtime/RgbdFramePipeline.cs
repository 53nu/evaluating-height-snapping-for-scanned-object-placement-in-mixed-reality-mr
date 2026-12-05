using System;
using System.IO;
using UnityEngine;

namespace RoomScan
{
    public sealed class RgbdFramePipeline : MonoBehaviour
    {
        public ScanSession Session;
        public TexturedMeshDisplay Surface;
        public float KeyframeInterval=1;
        public bool Replaying { get; private set; }
        public bool ReplayFinished=>Replaying && replayIndex>=manifest.frames.Count;
        public bool Recording=>writer!=null && writer.Active;
        public int RecordedFrames=>writer!=null?writer.Manifest.frames.Count:0;
        public string LastRecordingFolder { get; private set; }
        public string ReplaySource=>manifest!=null?manifest.source:"";
        public string Status { get; private set; }="Photo surface ready";
        public int AcceptedFrames { get; private set; }
        public int Revision { get; private set; }
        public bool WantsFrame=>!Replaying && Session.Scanning && Time.realtimeSinceStartup>=nextFrame;
        float nextFrame,nextReplay;
        RgbdRecording writer;
        RecordingManifest manifest;
        string replayFolder;
        int replayIndex;
        string Root=>Path.Combine(Application.persistentDataPath,"Recordings");
        public bool ReserveFrame()
        {
            if(!WantsFrame) return false;
            nextFrame=Time.realtimeSinceStartup+Mathf.Max(.5f,KeyframeInterval);return true;
        }
        public void RequestNextFrame() { nextFrame=0; }
        void Start()
        {
            string[] args=Environment.GetCommandLineArgs();
            int i=Array.IndexOf(args,"--roomscan-replay");
            if(i>=0 && i+1<args.Length) { if(args[i+1]=="latest") ReplayLatest();else BeginReplay(args[i+1]); }
        }
        public void Accept(RgbdFrame frame)
        {
            try
            {
                if(Recording)
                {
                    if(!writer.Append(frame)) Session.Notice="Recording limit reached; live scan continues";
                }
                Surface.Add(frame);AcceptedFrames++;Revision++;
                Status=$"Photo surface: {Surface.PatchCount} views / {Surface.TriangleCount:N0} triangles";
                if(Recording) Status+=$" / recording {RecordedFrames}/{RgbdRecording.FrameLimit}";
            }
            catch(Exception e)
            {
                frame.ReleaseImage();StopRecording();Status="Photo frame failed: "+e.Message;Debug.LogException(e);
            }
        }
        public void ToggleRecording()
        {
            if(Recording) { StopRecording();Session.Notice="Recording saved: "+Path.GetFileName(LastRecordingFolder); }
            else StartRecording();
        }
        public void StartRecording(string folder=null)
        {
            if(Session.Mode==InputMode.QuestCamera&&Session.Quest!=null&&!Session.Quest.UseRgbCamera)
            { Session.Notice="RGB 기록은 색상 카메라 모드에서 사용할 수 있습니다";return; }
            if(Replaying) { Session.Notice="Stop replay before recording a new scan";return; }
            try
            {
                StopRecording();
                folder=folder??Path.Combine(Root,DateTime.UtcNow.ToString("yyyyMMdd_HHmmss_fff")+"_"+Guid.NewGuid().ToString("N").Substring(0,6));
                writer=RgbdRecording.Create(folder,Session.SourceLabel);LastRecordingFolder=folder;
                nextFrame=0;Session.Notice="Recording RGB + sampled depth + camera pose";
            }
            catch(Exception e) { Session.Notice="Recording failed: "+e.Message;Debug.LogException(e); }
        }
        public void StopRecording()
        {
            try
            {
                bool wasRecording=Recording;writer?.Finish();
                if(wasRecording) { Status=$"Saved {RecordedFrames} RGB/depth frames";Session.Notice=Status; }
            }
            catch(Exception e) { Debug.LogException(e);Session.Notice="Recording finalization failed: "+e.Message; }
        }
        public void ClearSurface() { Surface.Clear();AcceptedFrames=0;Revision++;nextFrame=0; }
        public void StopReplay()
        {
            Replaying=false;manifest=null;replayIndex=0;Status="Photo surface ready";
        }
        public void BeginReplay(string folder)
        {
            try
            {
                var loaded=RgbdRecording.Open(folder);
                // Validate the first complete frame before replacing the current scan.
                var first=RgbdRecording.ReadFrame(folder,loaded.frames[0]);first.ReleaseImage();
                StopRecording();Session.Clear();
                manifest=loaded;replayFolder=folder;replayIndex=0;Replaying=true;
                Session.Scanning=true;nextReplay=0;
                if(Session.Simulator!=null) Session.Simulator.AutoTour=false;
                Session.Notice="Replay uses stored local coordinates; no new sensor frames";
            }
            catch(Exception e) { Session.Notice="Replay failed: "+e.Message;Debug.LogException(e); }
        }
        public void ReplayLatest()
        {
            try
            {
                if(!Directory.Exists(Root)) { Session.Notice="No RGB/depth recordings yet";return; }
                string[] folders=Directory.GetDirectories(Root);Array.Sort(folders,StringComparer.Ordinal);
                for(int i=folders.Length-1;i>=0;i--)
                {
                    try { RgbdRecording.Open(folders[i]); }
                    catch { continue; }
                    BeginReplay(folders[i]);return;
                }
                Session.Notice="No complete RGB/depth frames found";
            }
            catch(Exception e) { Session.Notice="Replay failed: "+e.Message; }
        }
        public void RestartReplay() { if(Replaying) BeginReplay(replayFolder); }
        void Update()
        {
            if(!Replaying || !Session.Scanning || Time.realtimeSinceStartup<nextReplay) return;
            if(ReplayFinished) { Session.Scanning=false;Status="Replay finished; Space restarts";return; }
            try
            {
                var frame=RgbdRecording.ReadFrame(replayFolder,manifest.frames[replayIndex]);
                Session.BeginObservation(new Pose(frame.info.cameraPosition,frame.info.cameraRotation));
                foreach(var p in frame.samples) if(p.position.w>.5f)
                    Session.Map.Integrate(p.position,p.normalRadius,p.color,p.normalRadius.w);
                Session.CapturedFrames++;Accept(frame);replayIndex++;
                double interval=KeyframeInterval;
                if(replayIndex<manifest.frames.Count)
                {
                    // Read only the next small metadata file to preserve recorded capture spacing.
                    var next=JsonUtility.FromJson<RgbdFrameInfo>(File.ReadAllText(Path.Combine(replayFolder,manifest.frames[replayIndex]+".json")));
                    interval=next.captureSeconds-frame.info.captureSeconds;
                }
                nextReplay=Time.realtimeSinceStartup+Mathf.Clamp((float)interval,.05f,5);
                Status=$"Replay {replayIndex}/{manifest.frames.Count}: {Surface.TriangleCount:N0} triangles";
            }
            catch(Exception e)
            {
                Session.Scanning=false;Status="Replay stopped: "+e.Message;Session.Notice=Status;Debug.LogException(e);
            }
        }
        void OnApplicationPause(bool pause) { if(pause) StopRecording(); }
        void OnDestroy() { StopRecording(); }
    }
}
