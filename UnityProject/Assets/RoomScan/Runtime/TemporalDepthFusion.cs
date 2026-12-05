using UnityEngine;

namespace RoomScan
{
    // Keep compact repeats per keyframe. TSDF receives one refined view per sector and height band.
    public static class TemporalDepthFusion
    {
        const float MaxCameraShift=.045f;
        const float MinForwardAgreement=.99f;
        const float DepthAgreement=.009f;

        public const int FramesPerView=5;
        const int RepeatCapacity=FramesPerView-1;
        public static int FrameCount(ObjectDepthView view)
        {
            if(view==null) return 0;
            int count=1;
            if(view.NearbyDepth!=null)
                foreach(var sample in view.NearbyDepth)
                    if(sample!=null) count++;
            return count;
        }

        internal sealed class Sample
        {
            public readonly Matrix4x4 Projection;
            public readonly Vector3 Camera;
            public readonly int Width,Height;
            public readonly ushort[] Millimetres;

            public Sample(ObjectDepthView view)
            {
                Projection=view.Projection;
                Camera=view.Camera;
                Width=view.Width;
                Height=view.Height;
                Millimetres=new ushort[view.Depth.Length];
                for(int i=0;i<Millimetres.Length;i++)
                    Millimetres[i]=(ushort)Mathf.Clamp(Mathf.RoundToInt(view.Depth[i]*1000),0,ushort.MaxValue);
            }
        }

        public static void Keep(ObjectDepthView anchor,ObjectDepthView repeat,bool replaceAnchor)
        {
            if(!Near(anchor,repeat.Camera,repeat.Projection)) return;
            var samples=anchor.NearbyDepth??=new Sample[RepeatCapacity];
            int used=FrameCount(anchor)-1;
            if(used==samples.Length) return;
            if(replaceAnchor&&repeat.NearbyDepth!=null)
            {
                for(int i=repeat.NearbyDepth.Length-1;i>=0&&used<samples.Length-1;i--)
                {
                    Sample sample=repeat.NearbyDepth[i];
                    if(sample!=null&&Near(anchor,sample.Camera,sample.Projection))
                        samples[used++]=sample;
                }
            }
            samples[used]=new Sample(repeat);
        }

        public static ObjectDepthView Refine(ObjectDepthView anchor)
        {
            var samples=anchor.NearbyDepth;
            if(samples==null) return anchor;
            var anchorRays=new DepthRays(anchor.Projection);
            if(!anchorRays.Valid) return anchor;
            int retained=FrameCount(anchor)-1;
            var repeatRays=new DepthRays[retained];
            for(int i=0;i<retained;i++) repeatRays[i]=new DepthRays(samples[i].Projection);
            var readings=new float[retained];
            var depth=(float[])anchor.Depth.Clone();
            for(int i=0;i<depth.Length;i++)
            {
                float measured=depth[i];
                if(measured<=0) continue;
                var uv=new Vector2((i%anchor.Width+.5f)/anchor.Width,(i/anchor.Width+.5f)/anchor.Height);
                Vector3 point=anchorRays.Unproject(uv,measured);
                int available=0;
                for(int sample=0;sample<retained;sample++)
                {
                    float read=ReadRepeat(samples[sample],repeatRays[sample],point,anchorRays,uv,anchor);
                    if(read>0) readings[available++]=read;
                }
                depth[i]=RobustDepth(measured,readings,available);
            }
            return anchor.WithDepth(depth);
        }

        static float RobustDepth(float measured,float[] readings,int available)
        {
            if(available==0) return measured;
            System.Array.Sort(readings,0,available);
            int bestStart=0,bestEnd=0,start=0;
            for(int end=1;end<available;end++)
            {
                while(readings[end]-readings[start]>DepthAgreement) start++;
                if(end-start>bestEnd-bestStart) { bestStart=start;bestEnd=end; }
            }
            int agreement=bestEnd-bestStart+1;
            if(agreement>=2&&agreement*2>available)
            {
                int lowMiddle=(bestStart+bestEnd)/2,highMiddle=(bestStart+bestEnd+1)/2;
                float median=(readings[lowMiddle]+readings[highMiddle])*.5f;
                return Mathf.Abs(median-measured)<=DepthAgreement?(median+measured)*.5f:median;
            }
            // A lone or ambiguous disagreement cannot override the anchor.
            float sum=measured;
            int count=1;
            for(int i=0;i<available;i++)
                if(Mathf.Abs(readings[i]-measured)<=DepthAgreement) { sum+=readings[i];count++; }
            return sum/count;
        }

        static bool Near(ObjectDepthView anchor,Vector3 camera,Matrix4x4 projection)
        {
            if((anchor.Camera-camera).sqrMagnitude>MaxCameraShift*MaxCameraShift) return false;
            Vector3 a=anchor.Projection.GetRow(3),b=projection.GetRow(3);
            return Vector3.Dot(a.normalized,b.normalized)>=MinForwardAgreement;
        }

        internal static bool CanCombine(ObjectDepthView anchor,ObjectDepthView repeat)
            =>Near(anchor,repeat.Camera,repeat.Projection);

        static float ReadRepeat(Sample sample,DepthRays rays,Vector3 point,DepthRays reference,Vector2 referenceUv,ObjectDepthView view)
        {
            if(sample==null||!rays.Valid||!rays.Project(point,out Vector2 uv,out float expected)) return 0;
            float x=uv.x*sample.Width-.5f,y=uv.y*sample.Height-.5f;
            int left=Mathf.FloorToInt(x),bottom=Mathf.FloorToInt(y);
            if(left<0||bottom<0||left>=sample.Width-1||bottom>=sample.Height-1) return 0;
            int index=bottom*sample.Width+left;
            int a=sample.Millimetres[index],b=sample.Millimetres[index+1];
            int c=sample.Millimetres[index+sample.Width],d=sample.Millimetres[index+sample.Width+1];
            int low=Mathf.Min(Mathf.Min(a,b),Mathf.Min(c,d)),high=Mathf.Max(Mathf.Max(a,b),Mathf.Max(c,d));
            if(low==0||high-low>20) return 0;
            float read=.001f*Mathf.Lerp(Mathf.Lerp(a,b,x-left),Mathf.Lerp(c,d,x-left),y-bottom);
            if(Mathf.Abs(read-expected)>.030f||!reference.Project(rays.Unproject(uv,read),out Vector2 back,out float depth)) return 0;
            return Mathf.Abs(back.x-referenceUv.x)*view.Width<=1.1f&&Mathf.Abs(back.y-referenceUv.y)*view.Height<=1.1f?depth:0;
        }

        internal readonly struct DepthRays
        {
            readonly Matrix4x4 inverse;
            readonly Vector4 x,y,w,clipZ;
            public bool Valid=>Mathf.Abs(inverse.m32)>1e-6f;

            public DepthRays(Matrix4x4 projection)
            {
                inverse=projection.inverse;
                x=projection.GetRow(0);y=projection.GetRow(1);w=projection.GetRow(3);
                clipZ=Mathf.Abs(inverse.m32)>1e-6f?inverse.GetColumn(2)/inverse.m32:Vector4.zero;
            }

            public Vector3 Unproject(Vector2 uv,float depth)
            {
                Vector4 basis=inverse*new Vector4((uv.x*2-1)*depth,(uv.y*2-1)*depth,0,depth);
                return basis+clipZ*(1-basis.w);
            }

            public bool Project(Vector3 point,out Vector2 uv,out float depth)
            {
                depth=w.DotPoint(point);
                uv=depth>0?new Vector2(x.DotPoint(point)/depth*.5f+.5f,y.DotPoint(point)/depth*.5f+.5f):default;
                return depth>0;
            }
        }
    }
}
