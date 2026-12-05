using System;
using System.IO;
using System.Runtime.InteropServices;
using UnityEngine;

namespace RoomScan
{
    [StructLayout(LayoutKind.Sequential)]
    public struct CaptureSample { public Vector4 position, normalRadius, color; }

    [Serializable]
    public sealed class RgbdFrameInfo
    {
        public string format="roomscan-rgbd-frame-v1", source, rgbTimestampUtc;
        public string coordinates="Unity left-handed world coordinates, metres, session-local origin";
        public string depthDefinition="Filtered valid depth-grid samples; stored depth is RGB-camera axial Z in metres, not raw Meta depth texture or measured binocular disparity";
        public string timing="RGB snapshot and latest available depth; hardware synchronization not guaranteed";
        public int width,height,rgbWidth,rgbHeight,depthWidth,depthHeight;
        public double captureSeconds;
        public Vector3 cameraPosition;
        public Quaternion cameraRotation=Quaternion.identity;
        public Vector4 rgbProjection; // UV centre xy and focal scales zw for +Z camera coordinates.
        public bool flipRgbY;
        public Matrix4x4 depthToWorld=Matrix4x4.identity;
    }

    public sealed class RgbdFrame
    {
        public RgbdFrameInfo info;
        public CaptureSample[] samples;
        public Texture2D image;
        Quaternion inverseRotation;
        bool poseReady;
        public Vector3 CameraPoint(Vector3 world)
        {
            if(!poseReady) { inverseRotation=Quaternion.Inverse(info.cameraRotation);poseReady=true; }
            return inverseRotation*(world-info.cameraPosition);
        }
        public Vector2 Uv(Vector3 world)
        {
            Vector3 p=CameraPoint(world);
            var uv=new Vector2(info.rgbProjection.x+p.x/p.z*info.rgbProjection.z,
                info.rgbProjection.y+p.y/p.z*info.rgbProjection.w);
            if(info.flipRgbY) uv.y=1-uv.y;
            return uv;
        }
        public void ReleaseImage() { if(image!=null) UnityEngine.Object.Destroy(image); image=null; }

        public static void Validate(RgbdFrameInfo m,CaptureSample[] samples)
        {
            if(m==null || m.format!="roomscan-rgbd-frame-v1" || m.width<2 || m.height<2 ||
                m.width>512 || m.height>512 || samples==null || samples.Length!=m.width*m.height ||
                m.rgbWidth<2 || m.rgbHeight<2 || m.rgbWidth>2048 || m.rgbHeight>2048)
                throw new InvalidDataException("Invalid frame dimensions or format");
            var rotation=new Vector4(m.cameraRotation.x,m.cameraRotation.y,m.cameraRotation.z,m.cameraRotation.w);
            if(!Finite(m.cameraPosition) || !Finite(rotation) ||
                Mathf.Abs(rotation.sqrMagnitude-1)>.01f || !Finite(m.rgbProjection) ||
                Mathf.Abs(m.rgbProjection.z)<.001f || Mathf.Abs(m.rgbProjection.w)<.001f ||
                double.IsNaN(m.captureSeconds) || double.IsInfinity(m.captureSeconds))
                throw new InvalidDataException("Invalid frame camera metadata");
            for(int i=0;i<16;i++) if(!float.IsFinite(m.depthToWorld[i])) throw new InvalidDataException("Invalid depth transform");
            foreach(var s in samples)
                if(!Finite(s.position) || !Finite(s.normalRadius) || !Finite(s.color) ||
                    (s.position.w>.5f && (((Vector3)s.normalRadius).sqrMagnitude<.1f || s.normalRadius.w<=0)))
                    throw new InvalidDataException("Invalid frame sample");
        }
        public static bool Finite(Vector4 p) => float.IsFinite(p.x)&&float.IsFinite(p.y)&&float.IsFinite(p.z)&&float.IsFinite(p.w);
        public static bool Finite(Vector3 p) => float.IsFinite(p.x)&&float.IsFinite(p.y)&&float.IsFinite(p.z);
    }
}
