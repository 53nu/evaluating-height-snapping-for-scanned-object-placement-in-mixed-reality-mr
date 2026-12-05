using System;
using System.IO;
using UnityEngine;

namespace RoomScan.Editor
{
    public static class ScanCoordinateValidation
    {
        static void Check(bool value,string message) { if(!value) throw new Exception(message); }
        public static void Run()
        {
            var points=new[] {
                new SurfacePoint {position=new Vector3(-2,-1,3),normal=Vector3.up,color=Color.red,radius=.012f,observations=7},
                new SurfacePoint {position=new Vector3(4,2,8),normal=Vector3.right,color=Color.blue,radius=.023f,observations=3}
            };
            var reference=new Pose(new Vector3(5,1,-3),Quaternion.Euler(12,71,-7));
            var world=ScanCoordinates.TransformCopy(points,ScanCoordinates.Matrix(reference));
            var roundtrip=ScanCoordinates.TransformCopy(world,ScanCoordinates.Matrix(reference).inverse);
            for(int i=0;i<points.Length;i++)
            {
                Check(Vector3.Distance(points[i].position,roundtrip[i].position)<.00001f,"Rigid scan roundtrip changed positions");
                Check(Vector3.Distance(points[i].normal,roundtrip[i].normal)<.00001f,"Rigid scan roundtrip changed normals");
                Check(points[i].radius==roundtrip[i].radius&&points[i].color==roundtrip[i].color&&points[i].observations==roundtrip[i].observations,
                    "Coordinate conversion changed surface appearance or observations");
            }
            var relocated=new Pose(new Vector3(-4,0,2),Quaternion.Euler(0,-35,0));
            Matrix4x4 delta=ScanCoordinates.Matrix(relocated)*ScanCoordinates.Matrix(reference).inverse;
            var relocatedWorld=ScanCoordinates.TransformCopy(world,delta);
            for(int i=0;i<points.Length;i++)
                Check(Vector3.Distance(relocatedWorld[i].position,ScanCoordinates.Matrix(relocated).MultiplyPoint3x4(points[i].position))<.00001f,
                    "Resolved anchor pose must remap a different tracking origin correctly");
            var viewer=new Pose(new Vector3(9,1.7f,-4),Quaternion.Euler(35,123,19));
            Pose front=ScanCoordinates.InFront(points,viewer,.3f);
            var frontPoints=ScanCoordinates.TransformCopy(points,ScanCoordinates.Matrix(front));
            var yaw=ScanCoordinates.Heading(viewer.rotation);
            float minForward=float.PositiveInfinity,minY=float.PositiveInfinity,minX=float.PositiveInfinity,maxX=float.NegativeInfinity;
            foreach(var p in frontPoints)
            {
                Vector3 v=Quaternion.Inverse(yaw)*(p.position-viewer.position);
                minForward=Mathf.Min(minForward,v.z);minY=Mathf.Min(minY,p.position.y);minX=Mathf.Min(minX,v.x);maxX=Mathf.Max(maxX,v.x);
            }
            Check(Mathf.Abs(minForward-1.5f)<.00001f&&Mathf.Abs(minY-.3f)<.00001f&&Mathf.Abs(minX+maxX)<.00001f,
                "In-front placement must align nearest surface, centre and current floor");
            Check(Vector3.Distance(front.rotation*Vector3.up,Vector3.up)<.00001f,"Looking down must not tilt the loaded floor");
            Check(Mathf.Abs(Vector3.Distance(frontPoints[0].position,frontPoints[1].position)-Vector3.Distance(points[0].position,points[1].position))<.00001f,
                "Placement must retain real-world scale");
            Bounds source=ScanCoordinates.BoundsOf(points),bound=ScanCoordinates.TransformBounds(source,ScanCoordinates.Matrix(reference));
            bound.Expand(.0001f);
            for(int i=0;i<8;i++)
            {
                Vector3 corner=source.center+Vector3.Scale(source.extents,new Vector3((i&1)==0?-1:1,(i&2)==0?-1:1,(i&4)==0?-1:1));
                Check(bound.Contains(ScanCoordinates.Matrix(reference).MultiplyPoint3x4(corner)),"Draw culling bounds omit a transformed corner");
            }
            Check(points[0].position==new Vector3(-2,-1,3)&&points[0].normal==Vector3.up,"Conversion mutated input points");
            Directory.CreateDirectory("../Validation");
            File.WriteAllText("../Validation/coordinate-checks.txt","PASS: rigid roundtrip; normals/appearance preserved; relocated anchor frame; upright in-front placement, floor, centring and real scale; transformed culling bounds; immutable source. Native persistent-anchor localization requires Quest testing.\n");
            Debug.Log("ROOMSCAN_COORDINATE_CHECKS_OK");
        }
    }
}
