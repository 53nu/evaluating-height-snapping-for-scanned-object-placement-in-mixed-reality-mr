using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;

namespace RoomScan
{
    [Serializable] public sealed class RecordingManifest
    {
        public string format="roomscan-recording-v1",source,createdUtc;
        public string note="RGB keyframes and filtered organized depth samples. No raw stereo pair, raw Meta depth texture, persistent anchor or hardware RGB/depth synchronization.";
        public List<string> frames=new List<string>();
        public long bytes;
        public bool complete;
    }

    // A bounded local keyframe recording. A frame is committed only after all three files exist.
    public sealed class RgbdRecording
    {
        const int Magic=0x52444631, Stride=52;
        public const int FrameLimit=90;
        public const long ByteLimit=192L*1024*1024;
        public string Folder { get; private set; }
        public RecordingManifest Manifest { get; private set; }
        public bool Active { get; private set; }

        public static RgbdRecording Create(string folder,string source)
        {
            if(Directory.Exists(folder)) throw new IOException("Recording folder already exists");
            Directory.CreateDirectory(folder);
            var r=new RgbdRecording { Folder=folder,Active=true,Manifest=new RecordingManifest {
                source=source,createdUtc=DateTime.UtcNow.ToString("O") } };
            r.Commit(); return r;
        }

        public bool Append(RgbdFrame frame)
        {
            if(!Active) return false;
            RgbdFrame.Validate(frame.info,frame.samples);
            byte[] png=frame.image.EncodeToPNG();
            string json=JsonUtility.ToJson(frame.info,true);
            long expected=12L+Stride*frame.samples.Length+png.Length+System.Text.Encoding.UTF8.GetByteCount(json);
            if(Manifest.frames.Count>=FrameLimit || Manifest.bytes+expected>ByteLimit) { Finish(); return false; }
            string name=Manifest.frames.Count.ToString("D5"),stem=Path.Combine(Folder,name);
            using(var stream=File.Create(stem+".bin.tmp")) using(var w=new BinaryWriter(stream))
            {
                w.Write(Magic); w.Write(1); w.Write(frame.samples.Length);
                foreach(var p in frame.samples)
                {
                    Write(w,p.position); Write(w,p.normalRadius); Write(w,p.color);
                    w.Write(p.position.w>.5f ? frame.CameraPoint(p.position).z : 0);
                }
            }
            File.Move(stem+".bin.tmp",stem+".bin");
            AtomicBytes(stem+".png",png); AtomicText(stem+".json",json);
            Manifest.frames.Add(name); Manifest.bytes+=expected; Commit(); return true;
        }
        public void Finish() { if(!Active) return; Active=false; Manifest.complete=true; Commit(); }
        void Commit() => AtomicText(Path.Combine(Folder,"recording.json"),JsonUtility.ToJson(Manifest,true));
        static void Write(BinaryWriter w,Vector4 p) { w.Write(p.x);w.Write(p.y);w.Write(p.z);w.Write(p.w); }
        static Vector4 Read(BinaryReader r) => new Vector4(r.ReadSingle(),r.ReadSingle(),r.ReadSingle(),r.ReadSingle());
        static void AtomicText(string path,string text) => AtomicBytes(path,System.Text.Encoding.UTF8.GetBytes(text));
        static void AtomicBytes(string path,byte[] bytes)
        {
            File.WriteAllBytes(path+".tmp",bytes);
            if(File.Exists(path)) File.Replace(path+".tmp",path,null); else File.Move(path+".tmp",path);
        }
        public static RecordingManifest Open(string folder)
        {
            string path=Path.Combine(folder,"recording.json");
            if(new FileInfo(path).Length>1024*1024) throw new InvalidDataException("Recording manifest too large");
            var m=JsonUtility.FromJson<RecordingManifest>(File.ReadAllText(path));
            if(m==null || m.format!="roomscan-recording-v1" || m.frames==null || m.frames.Count==0 || m.frames.Count>FrameLimit)
                throw new InvalidDataException("Empty or unsupported recording");
            var unique=new HashSet<string>();
            foreach(string name in m.frames)
                if(name==null || name.Length!=5 || !int.TryParse(name,out int n) || n<0 || name!=n.ToString("D5") || !unique.Add(name))
                    throw new InvalidDataException("Invalid recording frame name");
            return m;
        }
        public static RgbdFrame ReadFrame(string folder,string name)
        {
            // Callers obtain names from the validated manifest.
            if(name==null || name.Length!=5 || !int.TryParse(name,out int index) || index<0 || name!=index.ToString("D5"))
                throw new InvalidDataException("Invalid frame name");
            string stem=Path.Combine(folder,name);
            if(new FileInfo(stem+".json").Length>128*1024) throw new InvalidDataException("Frame metadata too large");
            var m=JsonUtility.FromJson<RgbdFrameInfo>(File.ReadAllText(stem+".json"));
            if(m==null || m.width<2 || m.height<2 || m.width>512 || m.height>512)
                throw new InvalidDataException("Invalid sample grid");
            int count=m.width*m.height;
            if(new FileInfo(stem+".bin").Length!=12L+Stride*count) throw new InvalidDataException("Truncated or oversized frame samples");
            var samples=new CaptureSample[count];
            var frame=new RgbdFrame { info=m,samples=samples };
            using(var stream=File.OpenRead(stem+".bin")) using(var reader=new BinaryReader(stream))
            {
                if(reader.ReadInt32()!=Magic || reader.ReadInt32()!=1 || reader.ReadInt32()!=count)
                    throw new InvalidDataException("Invalid sample header");
                for(int i=0;i<count;i++)
                {
                    samples[i]=new CaptureSample { position=Read(reader),normalRadius=Read(reader),color=Read(reader) };
                    float depth=reader.ReadSingle();
                    float expected=samples[i].position.w>.5f?frame.CameraPoint(samples[i].position).z:0;
                    if(!float.IsFinite(depth) || Mathf.Abs(expected-depth)>.001f) throw new InvalidDataException("Depth/pose mismatch");
                }
            }
            RgbdFrame.Validate(m,samples);
            if(new FileInfo(stem+".png").Length>24*1024*1024) throw new InvalidDataException("Frame image too large");
            var image=new Texture2D(2,2,TextureFormat.RGBA32,false);
            try
            {
                if(!image.LoadImage(File.ReadAllBytes(stem+".png"),false)) throw new InvalidDataException("Invalid RGB image");
                if(image.width!=m.rgbWidth || image.height!=m.rgbHeight) throw new InvalidDataException("Image dimensions disagree");
                frame.image=image; return frame;
            }
            catch { UnityEngine.Object.Destroy(image); throw; }
        }
    }
}
