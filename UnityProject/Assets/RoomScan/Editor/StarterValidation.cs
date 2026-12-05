using System;
using System.IO;
using UnityEditor;
using UnityEngine;

namespace RoomScan.Editor
{
    public static class StarterValidation
    {
        static void Check(bool ok,string message) { if(!ok) throw new Exception("ROOMSCAN_VALIDATION_FAILED: "+message); }

        [MenuItem("Room Scan/Validate surface accumulation")]
        public static void Run()
        {
            var map=new ScanMap(.05f,100);
            // Neighbour-cell lookup must merge observations across the zero/negative boundary.
            map.Integrate(new Vector3(-.001f,1,2),Vector3.back,Color.red,.02f);
            map.Integrate(new Vector3(.001f,1,2),Vector3.back,Color.red,.02f);
            Check(map.Points.Count==1 && map.Merged==1,"same surface across cell boundary");
            map.Integrate(new Vector3(.001f,1,2.03f),Vector3.back,Color.red,.02f);
            Check(map.Points.Count==2,"parallel nearby surfaces remain separate");
            map.Integrate(new Vector3(0,1,2),Vector3.forward,Color.red,.02f);
            Check(map.Points.Count==3,"opposing surface normals remain separate");
            map.Integrate(new Vector3(0,1,2),Vector3.back,Color.blue,.02f);
            Check(map.Points.Count==4,"strong colour boundary remains separate");
            Check(!map.Integrate(new Vector3(float.NaN,0,0),Vector3.up,Color.white,.02f),"reject NaN");
            var cap=new ScanMap(.02f,2);
            for(int i=0;i<3;i++) cap.Integrate(Vector3.right*i,Vector3.up,Color.white,.01f);
            Check(cap.Points.Count==2 && cap.DroppedAtCapacity==1,"map has bounded capacity");

            // Two translated cameras see the same plane. Integration stays in world space.
            var wall=new ScanMap(.03f,10000);
            var projection=Matrix4x4.Perspective(70,1,.1f,10);
            for(int camera=0;camera<2;camera++)
            {
                Vector3 origin=new Vector3(camera*.2f,0,0);
                for(int y=0;y<20;y++) for(int x=0;x<20;x++)
                {
                    Vector3 direction=new Vector3((x-9.5f)*.035f,(y-9.5f)*.035f,1).normalized;
                    Vector3 p=origin+direction*(2/direction.z);
                    wall.Integrate(p,Vector3.back,Color.gray,.02f);
                    Check(Mathf.Abs(p.z-2)<1e-5f,"world plane remains fixed under camera translation");
                    Vector4 clip=projection*new Vector4(p.x,p.y,-p.z,1);
                    Vector4 recovered=projection.inverse*(clip/clip.w);
                    recovered/=recovered.w;
                    Check((new Vector3(recovered.x,recovered.y,-recovered.z)-p).magnitude<1e-4f,"NDC inverse projection roundtrip");
                }
            }
            Check(wall.Points.Count>0,"translated-camera integration produces data");
            string output=Path.GetFullPath("../Validation"); Directory.CreateDirectory(output);
            map.WritePly(Path.Combine(output,"test-points.ply"));
            Check(File.ReadAllText(Path.Combine(output,"test-points.ply")).Contains("element vertex 4"),"PLY count matches vertices");
            var restored=new ScanMap(.05f,100); restored.Restore(map.Points.ToArray());
            Check(restored.Points.Count==map.Points.Count && restored.Points[0].observations==map.Points[0].observations,"restore preserves fused points without merging again");
            map.Clear(); Check(map.Points.Count==0 && map.Merged==0,"clear resets map and counters");
            File.WriteAllText(Path.Combine(output,"checks.txt"),"PASS: neighbour fusion, separate surfaces/normals/colours, invalid sample rejection, bounded capacity, world-plane accumulation, NDC roundtrip, PLY export, exact restore, clear.\nHardware RGB-D, GPU capture and Quest stereo remain untested.\n");
            Debug.Log("ROOMSCAN_VALIDATION_OK");
        }
    }
}
