using System;
using System.Runtime.InteropServices;
using UnityEngine;

namespace RoomScan
{
    public static class GpuCaptureValidation
    {
        [StructLayout(LayoutKind.Sequential)]
        struct Sample { public Vector4 position, normalRadius, color; }

        // Synthetic textures test the actual capture kernel, without claiming sensor validation.
        public static string Run()
        {
            // Oblique planes at 32px exceed the production depth-edge filter's per-pixel threshold.
            // Use a fine sensor grid while keeping the independent output grid small.
            const int n=128, outputSize=8;
            var shader=UnityEngine.Object.Instantiate(Resources.Load<ComputeShader>("CaptureSurface"));
            var depth=new Texture2DArray(n,n,2,TextureFormat.RFloat,false,true);
            var rgb=new Texture2D(2,2,TextureFormat.RGBA32,false,true);
            var buffer=new ComputeBuffer(outputSize*outputSize,Marshal.SizeOf<Sample>());
            try
            {
                var projection=Matrix4x4.Perspective(60,1,.1f,10)*Matrix4x4.Scale(new Vector3(1,1,-1));
                Vector4 clip=projection*new Vector4(0,0,2,1);
                float raw=(clip.z/clip.w+1)*.5f;
                var values=new float[n*n]; for(int i=0;i<values.Length;i++) values[i]=raw;
                depth.SetPixelData(values,0,0); depth.SetPixelData(values,0,1); depth.Apply(false);
                rgb.SetPixels(new[]{new Color(.25f,.65f,.9f),new Color(.25f,.65f,.9f),new Color(.25f,.65f,.9f),new Color(.25f,.65f,.9f)}); rgb.Apply();
                int kernel=shader.FindKernel("Capture");
                Vector3 origin=new Vector3(.3f,1.5f,-.4f);
                var pose=Matrix4x4.TRS(origin,Quaternion.identity,Vector3.one);
                shader.SetMatrix("_DepthToWorld",pose*projection.inverse); shader.SetMatrix("_WorldToRgb",pose.inverse);
                shader.SetVector("_CaptureOrigin",origin);
                shader.SetVector("_RgbUv",new Vector4(.5f,.5f,.8660254f,.8660254f));
                shader.SetInt("_Width",outputSize); shader.SetInt("_Height",outputSize);
                shader.SetInt("_DepthWidth",n); shader.SetInt("_DepthHeight",n); shader.SetInt("_FlipRgbY",0);
                shader.SetInt("_UseRgb",1);
                shader.SetFloat("_MinDistance",.25f); shader.SetFloat("_MaxDistance",6);
                shader.SetTexture(kernel,"_Depth",depth); shader.SetTexture(kernel,"_Rgb",rgb);
                shader.SetBuffer(kernel,"_Samples",buffer); shader.Dispatch(kernel,1,1,1);
                var samples=new Sample[outputSize*outputSize]; buffer.GetData(samples);
                int valid=0;
                foreach(var p in samples)
                {
                    if(p.position.w<.5f) continue;
                    valid++;
                    if(Mathf.Abs(p.position.z-(origin.z+2))>.001f || p.normalRadius.z>-.99f ||
                        Mathf.Abs(p.color.x-.25f)>.01f || Mathf.Abs(p.color.z-.9f)>.01f)
                        throw new Exception("Synthetic GPU world/depth/colour alignment failed");
                }
                if(valid!=samples.Length) throw new Exception("Synthetic GPU coverage failed: "+valid);
                // Render the same fixed world plane into depth from several moving sensor poses.
                // Inversion must recover world Z=2 instead of rotating the plane with the head.
                for(int view=0;view<3;view++)
                {
                    var cameraPose=Matrix4x4.TRS(new Vector3(.2f*view,1.4f,-.1f*view),
                        Quaternion.Euler(5*view,view==1?25:-15*view,0),Vector3.one);
                    for(int y=0;y<n;y++) for(int x=0;x<n;x++)
                    {
                        Vector4 h=projection.inverse*new Vector4((x+.5f)/n*2-1,(y+.5f)/n*2-1,0,1);
                        Vector3 ray=cameraPose.MultiplyVector((Vector3)h/h.w);
                        Vector3 eye=cameraPose.GetColumn(3);
                        Vector3 world=eye+ray*((2-eye.z)/ray.z);
                        Vector4 ndc=projection*cameraPose.inverse*new Vector4(world.x,world.y,world.z,1);
                        values[y*n+x]=(ndc.z/ndc.w+1)*.5f;
                    }
                    depth.SetPixelData(values,0,0);depth.Apply(false);
                    shader.SetMatrix("_DepthToWorld",cameraPose*projection.inverse);
                    shader.SetMatrix("_WorldToRgb",cameraPose.inverse);
                    shader.SetVector("_CaptureOrigin",cameraPose.GetColumn(3));
                    shader.Dispatch(kernel,1,1,1);buffer.GetData(samples);int fixedPlane=0;
                    foreach(var p in samples) if(p.position.w>.5f)
                    {
                        fixedPlane++;
                        if(Mathf.Abs(p.position.z-2)>.002f || p.normalRadius.z>-.98f)
                            throw new Exception("World plane moved when sensor pose rotated/translated");
                    }
                    if(fixedPlane<samples.Length/2) throw new Exception("Insufficient moving-sensor plane coverage");
                }
                shader.SetInt("_UseRgb",0);shader.Dispatch(kernel,1,1,1);buffer.GetData(samples);
                int depthOnly=0;
                foreach(var p in samples) if(p.position.w>.5f)
                { depthOnly++;if(Mathf.Abs(p.position.z-2)>.002f||Mathf.Abs(p.color.y-.78f)>.01f) throw new Exception("Depth-only capture failed"); }
                if(depthOnly<samples.Length/2) throw new Exception("Depth-only plane coverage failed");
                for(int i=0;i<values.Length;i++) values[i]=1;
                depth.SetPixelData(values,0,0); depth.Apply(false);
                shader.Dispatch(kernel,1,1,1); buffer.GetData(samples);
                foreach(var p in samples) if(p.position.w>.5f) throw new Exception("Invalid far depth was accepted");
                // A native-grid sample just inside a silhouette has no matching neighbour outside it.
                using var edges=new ComputeBuffer(n*n,Marshal.SizeOf<Sample>());
                shader.SetMatrix("_DepthToWorld",projection.inverse);shader.SetMatrix("_WorldToRgb",Matrix4x4.identity);
                shader.SetVector("_CaptureOrigin",Vector3.zero);
                shader.SetInt("_Width",n);shader.SetInt("_Height",n);shader.SetInt("_ObjectCapture",1);
                shader.SetVector("_ObjectCrop",new Vector4(0,2,-2,.7f));shader.SetFloat("_ObjectHeight",4);
                // Put the RGB image outside the depth projection to verify color-only rejection.
                shader.SetInt("_UseRgb",1);shader.SetVector("_RgbUv",new Vector4(3,3,.5f,.5f));
                Vector4 back=projection*new Vector4(0,0,3,1);
                float backRaw=(back.z/back.w+1)*.5f;
                for(int y=0;y<n;y++) for(int x=0;x<n;x++) values[y*n+x]=x<n/2?raw:backRaw;
                depth.SetPixelData(values,0,0);depth.Apply(false);
                shader.SetBuffer(kernel,"_Samples",edges);shader.Dispatch(kernel,n/8,n/8,1);
                var edgeSamples=new Sample[n*n];edges.GetData(edgeSamples);
                var silhouette=edgeSamples[n/2*n+n/2-1];
                var clipped=edgeSamples[n/2*n+n/2];
                if(silhouette.position.w<=.5f||silhouette.position.w>=.9f||silhouette.color.w!=0||
                    Mathf.Abs(silhouette.position.z-2)>.005f||clipped.position.w>=-.5f||
                    Mathf.Abs(clipped.position.z-3)>.005f)
                    throw new Exception("Object silhouette retention, crop or missing RGB handling failed");
                return "PASS: actual capture compute kernel on synthetic depth/RGB, translated origin, fixed world plane under rotated/translated sensor poses, surface normal, colour, coverage, invalid-depth rejection, object silhouette, crop and independent RGB validity. Real Meta sensor timing/orientation and Quest stereo are not tested.";
            }
            finally
            {
                buffer.Dispose();
                foreach(var resource in new UnityEngine.Object[]{depth,rgb,shader})
                    if(Application.isPlaying) UnityEngine.Object.Destroy(resource);
                    else UnityEngine.Object.DestroyImmediate(resource);
            }
        }
    }
}
