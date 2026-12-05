using System;
using System.IO;
using UnityEngine;

namespace RoomScan.Editor
{
    public static class StereoValidation
    {
        static void Check(bool condition,string text) { if(!condition) throw new Exception("STEREO_CHECK_FAILED "+text); }
        public static void Run()
        {
            const float baseline=.064f, width=320, height=200, zero=2;
            float focal=StereoGeometry.FocalPixels(72,width,height);
            Matrix4x4 flip=Matrix4x4.Scale(new Vector3(1,1,-1));
            Matrix4x4 lv=flip*Matrix4x4.TRS(Vector3.left*baseline*.5f,Quaternion.identity,Vector3.one).inverse;
            Matrix4x4 rv=flip*Matrix4x4.TRS(Vector3.right*baseline*.5f,Quaternion.identity,Vector3.one).inverse;
            Matrix4x4 lp=StereoGeometry.EyeProjection(72,width/height,.05f,20,-baseline*.5f,zero);
            Matrix4x4 rp=StereoGeometry.EyeProjection(72,width/height,.05f,20,baseline*.5f,zero);
            foreach(float z in new[]{.6f,1f,2f,4f})
            {
                Vector3 point=new Vector3(.15f,.12f,z);
                Vector3 l=StereoGeometry.Project(lv,lp,point), r=StereoGeometry.Project(rv,rp,point);
                float measured=(l.x-r.x)*width;
                float predicted=StereoGeometry.Disparity(z,focal,baseline,zero);
                Check(Mathf.Abs(measured-predicted)<.0001f,"off-axis projected disparity matches fB(1/z-1/z0)");
                Check(Mathf.Abs(l.y-r.y)<.00001f,"parallel eyes have no vertical disparity");
            }
            Check(StereoGeometry.Disparity(.6f,focal,baseline)>StereoGeometry.Disparity(3,focal,baseline),"closer surface has larger infinity-reference disparity");
            Check(Mathf.Abs(StereoGeometry.Disparity(zero,focal,baseline,zero))<.00001f,"zero-parallax plane");
            Check(StereoGeometry.Disparity(4,focal,baseline,zero)<0,"far side of zero plane has negative disparity");
            Check(StereoGeometry.Disparity(1,focal,0)==0,"zero baseline produces zero disparity");

            var rule=new StereoFusionRule(); var pose=new Pose(Vector3.zero,Quaternion.identity); rule.Observe(pose);
            var patch=new SurfacePoint { position=new Vector3(0,0,.6f),normal=Vector3.back,color=Color.white,radius=.02f,observations=1 };
            Check(!rule.Accept(new Vector3(.001f,0,.61f),patch,pose),"near 1cm plane error exceeds stereo threshold");
            Check(rule.Accept(new Vector3(.01f,0,.6f),patch,pose),"same-plane movement does not create false centre disparity");
            patch.position=new Vector3(0,0,3);
            Check(rule.Accept(new Vector3(.001f,0,3.01f),patch,pose),"far 1cm plane error is below same threshold");
            rule.Observe(new Pose(new Vector3(0,0,2.4f),Quaternion.identity));
            Check(!rule.Accept(new Vector3(.001f,0,3.01f),patch,pose),"another recent close view can veto a merge");

            var protectedMap=new ScanMap(.05f,100) { StereoRule=new StereoFusionRule(),CapturePose=pose };
            protectedMap.StereoRule.Observe(pose);
            var basicMap=new ScanMap(.05f,100);
            foreach(var map in new[]{basicMap,protectedMap})
            {
                map.Integrate(new Vector3(0,0,.6f),Vector3.back,Color.white,.02f);
                map.Integrate(new Vector3(.001f,0,.61f),Vector3.back,Color.white,.02f);
            }
            Check(basicMap.Points.Count==1 && protectedMap.Points.Count==2,"same geometric fusion candidates differ only by stereo gate");
            string output=Path.GetFullPath("../Validation"); Directory.CreateDirectory(output);
            File.WriteAllText(Path.Combine(output,"stereo-checks.txt"),
                "PASS: off-axis projection/formula agreement, vertical alignment, near/far disparity, zero plane/sign, zero baseline, plane-based fusion risk, multi-view veto, basic-vs-protected candidate check.\n"+
                "Engineering checks on synthetic geometry only; not proof of perceptual improvement or Quest performance.\n");
            Debug.Log("ROOMSCAN_STEREO_VALIDATION_OK");
        }
    }
}
