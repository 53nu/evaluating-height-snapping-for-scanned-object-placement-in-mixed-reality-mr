using System;
using System.Collections.Generic;
using UnityEngine;

namespace RoomScan
{
    // A nearer hit occludes a candidate. Only a reliable ray that reaches past it is negative evidence.
    public sealed class ObjectScanCleanup
    {
        readonly IReadOnlyList<ObjectDepthView> views;
        readonly Witness[] witnesses;

        readonly struct Witness
        {
            readonly ObjectDepthView view;
            readonly Vector4 x,y,w;
            public readonly int sector;

            public Witness(ObjectDepthView view)
            {
                this.view=view;
                x=view.Projection.GetRow(0);y=view.Projection.GetRow(1);w=view.Projection.GetRow(3);
                sector=view.Azimuth;
            }

            public int Vote(Vector3 point,bool refineDepth)
            {
                float depth=w.DotPoint(point);
                if(depth<=0) return 0;
                float u=(x.DotPoint(point)/depth*.5f+.5f)*view.Width;
                float v=(y.DotPoint(point)/depth*.5f+.5f)*view.Height;
                if(u<1||v<1||u>=view.Width-1||v>=view.Height-1) return 0;
                int i=(int)v*view.Width+(int)u;
                float measured=view.Depth[i];
                float agreement=Mathf.Max(.011f,depth*.013f);
                if(measured>0&&Mathf.Abs(measured-depth)<=agreement) return 1;
                float clearance=refineDepth?Mathf.Max(.0125f,depth*.016f):Mathf.Max(.018f,depth*.02f);
                return ClearDepthAt(view.SceneDepth,i,view.Width,refineDepth)>depth+clearance?-1:0;
            }
        }

        public ObjectScanCleanup(IReadOnlyList<ObjectDepthView> views)
        {
            this.views=views;
            var valid=new List<Witness>(views.Count);
            foreach(var view in views)
                if(view.Azimuth>=0&&view.SceneDepth!=null) valid.Add(new Witness(view));
            witnesses=valid.ToArray();
        }

        bool CheckPoint(Vector3 point,int source,out bool corroborated,bool refineDepth=false)
        {
            int free=0,agree=0;
            foreach(var witness in witnesses)
            {
                if(witness.sector==source) continue;
                int bit=1<<witness.sector;
                int vote=witness.Vote(point,refineDepth);
                if(vote==1) agree|=bit;
                else if(vote==-1) free|=bit;
            }
            free&=~agree;
            corroborated=HasSeparatedDirections(agree);
            return !corroborated&&HasSeparatedDirections(free);
        }

        internal static bool HasSeparatedDirections(int sectors)
        {
            if(sectors==0) return false;
            const int count=TabletopGeometry.ViewSectors;
            for(int i=0;i<count;i++)
            {
                if((sectors&(1<<i))==0) continue;
                int neighbors=(1<<i)|(1<<((i+1)%count))|(1<<((i+count-1)%count));
                return (sectors&~neighbors)!=0;
            }
            return false;
        }

        internal static float ClearDepthAt(float[] sceneDepth,int pixel,int width,bool refineDepth=false)
        {
            float a=sceneDepth[pixel],b=sceneDepth[pixel-1],c=sceneDepth[pixel+1];
            float d=sceneDepth[pixel-width],e=sceneDepth[pixel+width];
            float nearest=Mathf.Min(a,Mathf.Min(Mathf.Min(b,c),Mathf.Min(d,e)));
            float farthest=Mathf.Max(a,Mathf.Max(Mathf.Max(b,c),Mathf.Max(d,e)));
            float variation=refineDepth?Mathf.Max(.014f,nearest*.018f):Mathf.Max(.028f,nearest*.025f);
            return farthest-nearest<variation?nearest:0;
        }

        public bool AllowsHoleRepair(Vector3 point)
        {
            int free=0;
            foreach(var witness in witnesses)
                if(witness.Vote(point,false)<0) free|=1<<witness.sector;
            return !HasSeparatedDirections(free);
        }

        public SurfacePoint[] FilterPoints(SurfacePoint[] points,ScanSupportPlane support=default,float cropHeight=.30f)
        {
            var kept=new List<SurfacePoint>(points.Length);
            var corroboration=new List<bool>(points.Length);
            foreach(var point in points)
            {
                if(support.Excludes(point.position,Mathf.Abs(point.normal.y)>.70f,cropHeight)) continue;
                if(CheckPoint(point.position,-1,out bool corroborated)) continue;
                kept.Add(point);corroboration.Add(corroborated);
            }
            return RemoveSpecks(kept,corroboration);
        }

        public List<ObjectDepthView> FilterViews(ref Bounds bounds,bool refineDepth=false)
        {
            var filtered=new List<ObjectDepthView>(views.Count);
            if(witnesses.Length<2)
            {
                filtered.AddRange(views);
                return filtered;
            }
            bool hasBounds=false,canAdjustBounds=true;
            Bounds cleanBounds=default;
            foreach(var view in views)
            {
                var rays=new TemporalDepthFusion.DepthRays(view.Projection);
                if(!rays.Valid)
                {
                    filtered.Add(view);
                    canAdjustBounds=false;
                    continue;
                }
                var depth=(float[])view.Depth.Clone();
                int count=0;
                for(int i=0;i<depth.Length;i++)
                {
                    if(depth[i]<=0) continue;
                    var uv=new Vector2((i%view.Width+.5f)/view.Width,(i/view.Width+.5f)/view.Height);
                    Vector3 point=rays.Unproject(uv,depth[i]);
                    bool rejected=CheckPoint(point,view.Azimuth,out bool corroborated,refineDepth);
                    if(rejected||(!corroborated&&!HasLocalSurface(view,i)))
                    {
                        depth[i]=0;
                        continue;
                    }
                    if(!hasBounds) { cleanBounds=new Bounds(point,Vector3.zero);hasBounds=true; }
                    else cleanBounds.Encapsulate(point);
                    count++;
                }
                if(count>=12)
                {
                    var confidence=view.Confidence;
                    if(refineDepth)
                    {
                        confidence=(float[])confidence.Clone();
                        FillSmallDepthGaps(view,depth,confidence,rays);
                    }
                    filtered.Add(new ObjectDepthView {
                        Projection=view.Projection,Width=view.Width,Height=view.Height,Azimuth=view.Azimuth,
                        Depth=depth,SceneDepth=view.SceneDepth,Confidence=confidence,Colors=view.Colors,Valid=count
                    });
                }
            }
            if(hasBounds&&canAdjustBounds) bounds=cleanBounds;
            return filtered;
        }

        void FillSmallDepthGaps(ObjectDepthView view,float[] depth,float[] confidence,TemporalDepthFusion.DepthRays rays)
        {
            var observed=(float[])depth.Clone();
            int width=view.Width;
            for(int y=1;y<view.Height-1;y++)
            for(int x=1;x<width-1;x++)
            {
                int i=y*width+x;
                if(observed[i]>0||view.Depth[i]>0) continue;
                float measured=view.SceneDepth?[i]??0;
                float sum=0,min=float.PositiveInfinity,max=0,weight=0;
                int pairs=0;
                Include(1,0);Include(0,1);Include(-1,1);Include(1,1);
                if(pairs<2||max-min>.010f) continue;
                float filled=sum/pairs;
                if(measured>0&&Mathf.Abs(measured-filled)>.012f) continue;
                var uv=new Vector2((x+.5f)/width,(y+.5f)/view.Height);
                if(!AllowsHoleRepair(rays.Unproject(uv,filled))) continue;
                depth[i]=filled;
                confidence[i]=weight/pairs*.45f;

                void Include(int dx,int dy)
                {
                    int offset=dx+dy*width;
                    int before=1,after=1;
                    if(observed[i-offset]<=0)
                    {
                        if(!InBounds(x-2*dx,y-2*dy)) return;
                        before=2;
                    }
                    if(observed[i+offset]<=0)
                    {
                        if(before==2||!InBounds(x+2*dx,y+2*dy)) return;
                        after=2;
                    }
                    int aIndex=i-offset*before,bIndex=i+offset*after;
                    float a=observed[aIndex],b=observed[bIndex];
                    if(a<=0||b<=0||Mathf.Abs(a-b)>.010f*(before+after)) return;
                    float estimate=Mathf.Lerp(a,b,before/(float)(before+after));
                    sum+=estimate;
                    min=Mathf.Min(min,estimate);
                    max=Mathf.Max(max,estimate);
                    weight+=Mathf.Min(confidence[aIndex],confidence[bIndex])*(before+after==2?1:.75f);
                    pairs++;
                }
            }

            bool InBounds(int x,int y)=>x>=0&&x<width&&y>=0&&y<view.Height;
        }

        static bool HasLocalSurface(ObjectDepthView view,int index)
        {
            int x=index%view.Width,y=index/view.Width;
            float depth=view.Depth[index];
            float distance=Mathf.Max(.011f,depth*.014f);
            int count=0;
            for(int dy=Mathf.Max(-1,-y);dy<=Mathf.Min(1,view.Height-1-y);dy++)
            for(int dx=Mathf.Max(-1,-x);dx<=Mathf.Min(1,view.Width-1-x);dx++)
            {
                float adjacent=view.Depth[index+dx+dy*view.Width];
                if(adjacent>0&&Mathf.Abs(adjacent-depth)<=distance) count++;
            }
            return count>=4;
        }

        static SurfacePoint[] RemoveSpecks(List<SurfacePoint> points,List<bool> support)
        {
            if(points.Count<70) return points.ToArray();
            const float cell=.013f;
            var cells=new Dictionary<Vector3Int,List<int>>();
            for(int i=0;i<points.Count;i++)
            {
                Vector3 p=points[i].position/cell;
                var key=new Vector3Int(Mathf.FloorToInt(p.x),Mathf.FloorToInt(p.y),Mathf.FloorToInt(p.z));
                if(!cells.TryGetValue(key,out var entries)) cells.Add(key,entries=new List<int>());
                entries.Add(i);
            }
            var seen=new HashSet<Vector3Int>();
            var pending=new Queue<Vector3Int>();
            var groups=new List<List<int>>();
            int largest=0;
            foreach(var key in cells.Keys)
            {
                if(!seen.Add(key)) continue;
                var group=new List<int>();
                pending.Enqueue(key);
                while(pending.Count>0)
                {
                    var current=pending.Dequeue();
                    group.AddRange(cells[current]);
                    for(int z=-1;z<=1;z++)
                    for(int y=-1;y<=1;y++)
                    for(int x=-1;x<=1;x++)
                    {
                        var neighbor=current+new Vector3Int(x,y,z);
                        if(cells.ContainsKey(neighbor)&&seen.Add(neighbor)) pending.Enqueue(neighbor);
                    }
                }
                groups.Add(group);
                largest=Math.Max(largest,group.Count);
            }
            if(largest<18) return points.ToArray();
            int minimum=Math.Max(10,Math.Min(28,largest/180));
            var result=new List<SurfacePoint>(points.Count);
            foreach(var group in groups)
            {
                bool keep=group.Count>=minimum||group.Exists(i=>support[i]);
                if(keep) foreach(int i in group) result.Add(points[i]);
            }
            return result.ToArray();
        }
    }
}
