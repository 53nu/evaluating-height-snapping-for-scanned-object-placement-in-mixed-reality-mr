using System;
using System.Collections.Generic;
using UnityEngine;

namespace RoomScan
{
    public enum ScanPlacement { OriginalLocation, InFront }

    public static class ScanCoordinates
    {
        public static Quaternion Heading(Quaternion rotation)
        {
            Vector3 forward=rotation*Vector3.forward;forward.y=0;
            return forward.sqrMagnitude>.0001f?Quaternion.LookRotation(forward.normalized,Vector3.up):Quaternion.Euler(0,rotation.eulerAngles.y,0);
        }
        public static Matrix4x4 Matrix(Pose pose)=>Matrix4x4.TRS(pose.position,pose.rotation,Vector3.one);
        public static Pose Reference(Pose viewer)=>new Pose(viewer.position,Heading(viewer.rotation));
        public static Bounds BoundsOf(IReadOnlyList<SurfacePoint> points)
        {
            if(points==null||points.Count==0) return new Bounds(Vector3.zero,Vector3.zero);
            var result=new Bounds(points[0].position,Vector3.zero);
            for(int i=1;i<points.Count;i++) result.Encapsulate(points[i].position);
            return result;
        }
        public static SurfacePoint[] TransformCopy(IReadOnlyList<SurfacePoint> points,Matrix4x4 frame)
        {
            var copy=new SurfacePoint[points.Count];
            for(int i=0;i<copy.Length;i++)
            {
                var p=points[i];p.position=frame.MultiplyPoint3x4(p.position);
                p.normal=frame.MultiplyVector(p.normal).normalized;copy[i]=p;
            }
            return copy;
        }
        public static Pose InFront(IReadOnlyList<SurfacePoint> localPoints,Pose viewer,float floorY,float nearDistance=1.5f)
        {
            Bounds bounds=BoundsOf(localPoints);Quaternion yaw=Heading(viewer.rotation);
            // Keep metres and upright floors. Put the nearest side in front, rather than putting the user inside a room.
            Vector3 localOffset=new Vector3(-bounds.center.x,-bounds.min.y,Mathf.Max(.5f,nearDistance)-bounds.min.z);
            return new Pose(new Vector3(viewer.position.x,floorY,viewer.position.z)+yaw*localOffset,yaw);
        }
        public static Bounds TransformBounds(Bounds b,Matrix4x4 frame)
        {
            Vector3 x=frame.MultiplyVector(new Vector3(b.extents.x,0,0));
            Vector3 y=frame.MultiplyVector(new Vector3(0,b.extents.y,0));
            Vector3 z=frame.MultiplyVector(new Vector3(0,0,b.extents.z));
            Vector3 e=new Vector3(Mathf.Abs(x.x)+Mathf.Abs(y.x)+Mathf.Abs(z.x),
                Mathf.Abs(x.y)+Mathf.Abs(y.y)+Mathf.Abs(z.y),Mathf.Abs(x.z)+Mathf.Abs(y.z)+Mathf.Abs(z.z));
            return new Bounds(frame.MultiplyPoint3x4(b.center),e*2);
        }
    }
}
