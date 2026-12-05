using System.Collections.Generic;
using UnityEngine;

namespace RoomScan
{
    public readonly struct ScanSupportPlane
    {
        readonly float height,slopeX,slopeZ;
        readonly bool floor;
        public readonly int Inliers;

        ScanSupportPlane(float height,float slopeX,float slopeZ,bool floor,int inliers)
        {
            this.height=height;this.slopeX=slopeX;this.slopeZ=slopeZ;this.floor=floor;
            Inliers=inliers;
        }

        float HeightAt(Vector3 local)=>height+slopeX*local.x+slopeZ*local.z;

        public bool Excludes(Vector3 local,bool horizontal,float cropHeight)
        {
            if(Inliers==0) return false;
            float above=local.y-HeightAt(local);
            if(above<=.006f) return true;
            float band=cropHeight<=.18f?.013f:floor?.028f:.021f;
            return horizontal&&above<=band;
        }

        public static ScanSupportPlane Fit(CaptureSample[] frame,int width,int height,Vector3 origin,
            float halfWidth,bool floor,List<Vector3> points)
        {
            points.Clear();
            int stride=Mathf.Max(2,Mathf.Max(width,height)/56);
            float inner=halfWidth+.015f,outer=halfWidth+.24f;
            for(int y=stride/2;y<height;y+=stride)
            for(int x=stride/2;x<width;x+=stride)
            {
                ref CaptureSample sample=ref frame[y*width+x];
                if(Mathf.Abs(sample.position.w)<.5f) continue;
                Vector3 p=(Vector3)sample.position-origin;
                float rim=Mathf.Max(Mathf.Abs(p.x),Mathf.Abs(p.z));
                if(rim<inner||rim>outer||Mathf.Abs(p.y)>.085f) continue;
                if(sample.position.w>0&&Mathf.Abs(sample.normalRadius.y)<.72f) continue;
                points.Add(p);
            }
            if(points.Count<20) return default;

            float bestHeight=0,bestX=0,bestZ=0,bestScore=0;
            uint state=3253;
            // Fit from the visible ring around the crop so that a flat object top cannot define its own support.
            for(int attempt=0;attempt<48;attempt++)
            {
                Vector3 a=points[Next()],b=points[Next()],c=points[Next()];
                Vector3 n=Vector3.Cross(b-a,c-a);
                if(Mathf.Abs(n.y)<.004f||n.y*n.y<n.sqrMagnitude*.976f) continue;
                float sx=-n.x/n.y,sz=-n.z/n.y,offset=a.y-sx*a.x-sz*a.z;
                if(Mathf.Abs(offset)>.070f) continue;
                int votes=0;
                foreach(Vector3 p in points)
                    if(Mathf.Abs(p.y-(offset+sx*p.x+sz*p.z))<=.014f) votes++;
                float score=votes*(1-.25f*Mathf.Abs(offset)/.070f);
                if(score<=bestScore) continue;
                bestHeight=offset;bestX=sx;bestZ=sz;bestScore=score;
            }
            if(bestScore<16) return default;

            int count=0;
            Vector3 centre=Vector3.zero;
            Vector2 min=new Vector2(float.PositiveInfinity,float.PositiveInfinity),max=-min;
            foreach(Vector3 p in points)
            {
                if(!Matches(p)) continue;
                centre+=p;
                var horizontal=new Vector2(p.x,p.z);
                min=Vector2.Min(min,horizontal);max=Vector2.Max(max,horizontal);
                count++;
            }
            if(count<20||max.x-min.x<.10f||max.y-min.y<.10f) return default;
            centre/=count;
            float xx=0,zz=0,xz=0,xy=0,zy=0;
            foreach(Vector3 p in points)
            {
                if(!Matches(p)) continue;
                Vector3 d=p-centre;
                xx+=d.x*d.x;zz+=d.z*d.z;xz+=d.x*d.z;xy+=d.x*d.y;zy+=d.z*d.y;
            }
            float determinant=xx*zz-xz*xz;
            if(determinant<.00001f) return default;
            float refinedX=(xy*zz-zy*xz)/determinant,refinedZ=(zy*xx-xy*xz)/determinant;
            if(refinedX*refinedX+refinedZ*refinedZ>.026f) return default;
            float atCentre=centre.y-refinedX*centre.x-refinedZ*centre.z;
            return Mathf.Abs(atCentre)<=.070f?new ScanSupportPlane(atCentre,refinedX,refinedZ,floor,count):default;

            int Next()
            {
                state=unchecked(state*1664525u+1013904223u);
                return (int)(state%(uint)points.Count);
            }
            bool Matches(Vector3 p)=>Mathf.Abs(p.y-(bestHeight+bestX*p.x+bestZ*p.z))<=.014f;
        }
    }
}
