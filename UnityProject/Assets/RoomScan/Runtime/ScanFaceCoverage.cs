using System;
using UnityEngine;

namespace RoomScan
{
    public sealed class ScanFaceCoverage
    {
        public const int FaceCount=5,Top=4;
        public const int ObservationsPerFace=8;
        public const float MinimumObservationInterval=.32f;
        const int MinimumValidSamples=24;
        // Clockwise from +X, matching both the box faces and the cylinder's four bands.
        readonly int[] observations=new int[FaceCount];
        readonly float[] nextObservationAt=new float[FaceCount];
        public float this[int face]=>observations[face]/(float)ObservationsPerFace;
        public int CompletedFaces
        {
            get
            {
                int count=0;
                foreach(int countForFace in observations) if(countForFace==ObservationsPerFace) count++;
                return count;
            }
        }
        public int Percent
        {
            get
            {
                int total=0;
                foreach(int count in observations) total+=count;
                return total*100/(FaceCount*ObservationsPerFace);
            }
        }
        public bool Complete=>CompletedFaces==FaceCount;
        public void Reset()
        {
            Array.Clear(observations,0,observations.Length);
            Array.Clear(nextObservationAt,0,nextObservationAt.Length);
        }

        public void Observe(Vector3 fromCentre,int valid,int topSamples,int retainedFrames,float now)
        {
            if(valid<MinimumValidSamples||retainedFrames==0) return;
            float horizontal=new Vector2(fromCentre.x,fromCentre.z).magnitude;
            if(horizontal>=.20f&&fromCentre.y<horizontal*2.1f)
            {
                float angle=Mathf.Atan2(fromCentre.z,fromCentre.x)*Mathf.Rad2Deg;
                int side=(int)(Mathf.Repeat(angle+45,360)/90);
                Credit(side,retainedFrames,now);
            }
            if(fromCentre.y>=.045f&&
                (topSamples>=Mathf.Clamp(valid/20,8,30)||topSamples>=4&&fromCentre.y>=horizontal*.75f))
                Credit(Top,retainedFrames,now);
        }

        void Credit(int face,int retainedFrames,float now)
        {
            int limit=retainedFrames>=TemporalDepthFusion.FramesPerView?ObservationsPerFace:ObservationsPerFace-1;
            if(observations[face]>=limit||now<nextObservationAt[face]) return;
            observations[face]++;
            nextObservationAt[face]=now+MinimumObservationInterval;
        }
    }
}
