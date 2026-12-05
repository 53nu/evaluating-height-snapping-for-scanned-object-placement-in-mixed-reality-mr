using System;
using System.IO;
using UnityEditor;
using UnityEngine;

namespace RoomScan.Editor
{
    public static class RgbdFrameValidation
    {
        static void Check(bool ok,string message) { if(!ok) throw new Exception("RGBD_VALIDATION_FAILED: "+message); }
        [MenuItem("Room Scan/Validate textured depth and recording")]
        public static void Run()
        {
            const int w=12,h=10;
            var image=new Texture2D(w,h,TextureFormat.RGBA32,false);
            var colors=new Color[w*h];
            for(int y=0;y<h;y++) for(int x=0;x<w;x++) colors[y*w+x]=new Color(x/(float)(w-1),y/(float)(h-1),.3f,1);
            image.SetPixels(colors);image.Apply();
            var pose=new Pose(new Vector3(.4f,1.2f,-.3f),Quaternion.Euler(5,20,0));
            var frame=new RgbdFrame {image=image,samples=new CaptureSample[w*h],info=new RgbdFrameInfo {
                source="SYNTHETIC VALIDATION",rgbTimestampUtc=DateTime.UtcNow.ToString("O"),
                width=w,height=h,rgbWidth=w,rgbHeight=h,cameraPosition=pose.position,cameraRotation=pose.rotation,
                rgbProjection=new Vector4(.5f,.5f,.8f,.8f) }};
            for(int y=0;y<h;y++) for(int x=0;x<w;x++)
            {
                Vector3 p=pose.position+pose.rotation*new Vector3((x-5.5f)*.04f,(y-4.5f)*.04f,2);
                Vector3 n=pose.rotation*Vector3.back;
                frame.samples[y*w+x]=new CaptureSample {position=new Vector4(p.x,p.y,p.z,1),
                    normalRadius=new Vector4(n.x,n.y,n.z,.02f),color=colors[y*w+x]};
            }
            Mesh mesh=null,edge=null;RgbdFrame restored=null;
            string folder=Path.Combine(Path.GetTempPath(),"roomscan-rgbd-check-"+Guid.NewGuid().ToString("N"));
            try
            {
                mesh=TexturedDepthMesh.Build(frame,1,out int rejected);
                Check(mesh.triangles.Length/3==(w-1)*(h-1)*2 && rejected==0,"complete plane coverage");
                Vector3[] v=mesh.vertices;Vector2[] uv=mesh.uv;int[] t=mesh.triangles;
                for(int i=0;i<v.Length;i++) Check((uv[i]-frame.Uv(v[i])).magnitude<1e-6f,"RGB projection UV");
                for(int i=0;i<t.Length;i+=3)
                    Check(Vector3.Dot(Vector3.Cross(v[t[i+1]]-v[t[i]],v[t[i+2]]-v[t[i]]),pose.position-v[t[i]])>0,"camera-facing triangle winding");
                var writer=RgbdRecording.Create(folder,frame.info.source);Check(writer.Append(frame),"append keyframe");writer.Finish();
                var manifest=RgbdRecording.Open(folder);Check(manifest.frames.Count==1 && manifest.complete,"committed recording manifest");
                restored=RgbdRecording.ReadFrame(folder,manifest.frames[0]);
                Check(restored.samples.Length==frame.samples.Length &&
                    restored.samples[23].position==frame.samples[23].position &&
                    restored.samples[23].normalRadius==frame.samples[23].normalRadius,"exact world samples roundtrip");
                Color top=restored.image.GetPixel(w-1,h-1),bottom=restored.image.GetPixel(0,0);
                Check(top.r>.98f && top.g>.98f && bottom.r<.02f && bottom.g<.02f,"PNG orientation and colour roundtrip");
                for(int y=0;y<h;y++) for(int x=w/2;x<w;x++)
                { var p=frame.samples[y*w+x];p.position+=(Vector4)(pose.rotation*Vector3.forward);frame.samples[y*w+x]=p; }
                edge=TexturedDepthMesh.Build(frame,1,out int boundaryRejected);
                Check(boundaryRejected>0,"depth discontinuity rejected");
                var vertices=edge.vertices;var triangles=edge.triangles;
                for(int i=0;i<triangles.Length;i+=3)
                {
                    float a=frame.CameraPoint(vertices[triangles[i]]).z,b=frame.CameraPoint(vertices[triangles[i+1]]).z,c=frame.CameraPoint(vertices[triangles[i+2]]).z;
                    Check(Mathf.Max(a,Mathf.Max(b,c))-Mathf.Min(a,Mathf.Min(b,c))<.01f,"no triangles bridge depth layers");
                }
                var sample=frame.samples[0];sample.position.x=float.NaN;frame.samples[0]=sample;
                bool bad=false;try { RgbdFrame.Validate(frame.info,frame.samples); }catch(InvalidDataException){bad=true;}
                Check(bad,"reject nonfinite frame data");
                using(var f=File.OpenWrite(Path.Combine(folder,"00000.bin"))) f.SetLength(20);
                bad=false;try { RgbdRecording.ReadFrame(folder,"00000"); }catch(InvalidDataException){bad=true;}
                Check(bad,"reject truncated depth samples");
                bad=false;try { RgbdRecording.ReadFrame(folder,"../x"); }catch(InvalidDataException){bad=true;}
                Check(bad,"reject invalid frame path");
                Directory.CreateDirectory("../Validation");
                File.WriteAllText("../Validation/rgbd-checks.txt","PASS: translated/rotated camera, complete plane triangulation, RGB UVs, winding, depth-edge rejection, RGB PNG orientation/colour, binary world/depth/pose roundtrip, committed manifest, invalid samples and truncated files rejected. Synthetic CPU validation; no Quest 0.5 sensor or stereo validation.\n");
                Debug.Log("ROOMSCAN_RGBD_VALIDATION_OK");
            }
            finally
            {
                if(mesh!=null) UnityEngine.Object.DestroyImmediate(mesh);if(edge!=null) UnityEngine.Object.DestroyImmediate(edge);
                if(restored?.image!=null) UnityEngine.Object.DestroyImmediate(restored.image);
                UnityEngine.Object.DestroyImmediate(image);if(Directory.Exists(folder)) Directory.Delete(folder,true);
            }
        }
    }
}
