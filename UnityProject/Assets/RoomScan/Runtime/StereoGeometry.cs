using System.Collections.Generic;
using UnityEngine;

namespace RoomScan
{
    public static class StereoGeometry
    {
        public static float FocalPixels(float verticalFov,float width,float height)
            => .5f*height/Mathf.Tan(.5f*verticalFov*Mathf.Deg2Rad);

        public static Matrix4x4 EyeProjection(float verticalFov,float aspect,float near,float far,float eyeOffset,float zeroPlane)
        {
            float h=near*Mathf.Tan(.5f*verticalFov*Mathf.Deg2Rad), w=h*aspect;
            float shift=-eyeOffset*near/zeroPlane;
            return Matrix4x4.Frustum(-w+shift,w+shift,-h,h,near,far);
        }

        public static Vector3 Project(Matrix4x4 worldToEye,Matrix4x4 projection,Vector3 world)
        {
            Vector4 view=worldToEye*new Vector4(world.x,world.y,world.z,1);
            Vector4 c=projection*view;
            if(c.w<=0) return new Vector3(float.NaN,float.NaN,-1);
            return new Vector3(.5f*(c.x/c.w+1),.5f*(c.y/c.w+1),-view.z);
        }

        public static float Disparity(float z,float focal,float baseline,float zeroPlane=float.PositiveInfinity)
            => focal*baseline*(1/z-(float.IsInfinity(zeroPlane)?0:1/zeroPlane));
    }

    // A geometric fusion heuristic, not a guarantee about rendered stereo perception.
    // This virtual assessment rig is independent of capture-camera spacing and headset IPD.
    public sealed class StereoFusionRule
    {
        public bool Enabled=true;
        public float Baseline=.064f, VerticalFov=72, PixelThreshold=.25f;
        public const int ReferenceWidth=1024, ReferenceHeight=640;
        public int Rejected { get; private set; }
        readonly List<Pose> views=new List<Pose>();
        readonly List<Quaternion> inverseRotations=new List<Quaternion>();
        public int ViewCount=>views.Count;

        public void Observe(Pose pose)
        {
            if(views.Count>0)
            {
                var last=views[views.Count-1];
                if(Vector3.Distance(last.position,pose.position)<.2f && Quaternion.Angle(last.rotation,pose.rotation)<15) return;
            }
            if(views.Count==6) { views.RemoveAt(0); inverseRotations.RemoveAt(0); }
            views.Add(pose); inverseRotations.Add(Quaternion.Inverse(pose.rotation));
        }

        public void Clear() { views.Clear(); inverseRotations.Clear(); Rejected=0; }

        public bool Accept(Vector3 incoming,SurfacePoint existing,Pose capturePose)
        {
            if(!Enabled) return true;
            Vector3 ray=incoming-capturePose.position;
            float denominator=Vector3.Dot(existing.normal,ray);
            if(Mathf.Abs(denominator)<1e-5f) { Rejected++; return false; }
            float t=Vector3.Dot(existing.normal,existing.position-capturePose.position)/denominator;
            if(t<=0 || !float.IsFinite(t)) { Rejected++; return false; }
            Vector3 approximate=capturePose.position+ray*t;
            float fb=StereoGeometry.FocalPixels(VerticalFov,ReferenceWidth,ReferenceHeight)*Baseline;
            float tanY=Mathf.Tan(.5f*VerticalFov*Mathf.Deg2Rad), tanX=tanY*ReferenceWidth/ReferenceHeight;
            for(int i=0;i<views.Count;i++)
            {
                Vector3 p=inverseRotations[i]*(incoming-views[i].position);
                Vector3 q=inverseRotations[i]*(approximate-views[i].position);
                // Ignore poses from which either point lies behind/too close to the rig.
                if(p.z<.2f || q.z<.2f) continue;
                if(Mathf.Abs(p.x/p.z)>tanX || Mathf.Abs(p.y/p.z)>tanY ||
                    Mathf.Abs(q.x/q.z)>tanX || Mathf.Abs(q.y/q.z)>tanY) continue;
                if(Mathf.Abs(fb/p.z-fb/q.z)>PixelThreshold) { Rejected++; return false; }
            }
            return true;
        }
    }
}
