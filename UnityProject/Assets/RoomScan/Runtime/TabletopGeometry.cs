using System.Collections.Generic;
using UnityEngine;

namespace RoomScan
{
    public static class TabletopGeometry
    {
        public const float SnapRange=.20f;
        public const float StartingHeight=.12f;
        public const float TrialFloorContactRange=.03f;
        public const string TrialHeightOrder="ABAB";
        public const string TrialConditionOrder="AABB";
        public const int RaisedTrialHeightCm=50;
        public const float SupportRadius=.18f;
        public const float ObjectCellSize=.008f;
        public const int ObjectCapacity=30000;

        public static bool ProjectToHeight(Ray ray,float y,out Vector3 point,float maxDistance=2.2f)
        {
            point=default;
            if(ray.direction.y>=-.05f) return false;
            float d=(y-ray.origin.y)/ray.direction.y;
            if(d<.15f||d>maxDistance) return false;
            point=ray.GetPoint(d);
            return true;
        }

        public static bool FindTarget(CaptureSample[] frame,int count,Ray ray,List<float> heights,out Vector3 target,
            float? floorY=null,float minHeight=float.NegativeInfinity,float maxHeight=float.PositiveInfinity)
        {
            target=default;
            Vector3 seed=default;
            bool floor=floorY.HasValue;
            float radius=floor?.10f:.045f;
            float normalLimit=floor?.72f:.90f,maxDistance=floor?3.2f:2.2f;
            float best=radius*radius;
            bool found=false;
            for(int i=0;i<count;i++)
            {
                var sample=frame[i];
                if(sample.position.w<.5f||Mathf.Abs(sample.normalRadius.y)<normalLimit) continue;
                Vector3 point=sample.position,delta=point-ray.origin;
                float distance=Vector3.Dot(delta,ray.direction);
                if(distance<.20f||distance>maxDistance||point.y<minHeight||point.y>maxHeight||
                    floorY.HasValue&&Mathf.Abs(point.y-floorY.Value)>.22f) continue;
                float error=(delta-distance*ray.direction).sqrMagnitude;
                if(error>=best) continue;
                seed=point;best=error;found=true;
            }
            if(!found) return false;
            heights.Clear();
            for(int i=0;i<count;i++)
            {
                var sample=frame[i];
                if(sample.position.w<.5f||Mathf.Abs(sample.normalRadius.y)<normalLimit) continue;
                Vector3 point=sample.position;
                if(point.y>=minHeight&&point.y<=maxHeight&&
                    Mathf.Abs(point.y-seed.y)<=.04f&&HorizontalDistance(point,seed)<=(floor?.24f:.13f)) heights.Add(point.y);
            }
            if(heights.Count<(floor?8:12)) return false;
            heights.Sort();
            int median=heights.Count/2;
            if(heights[3*heights.Count/4]-heights[heights.Count/4]>.025f) return false;
            return ProjectToHeight(ray,heights[median],out target,maxDistance)&&HorizontalDistance(seed,target)<=(floor?.18f:.10f);
        }

        public enum PlacementSurfaceMode { Automatic, Floor, Table }

        public static bool FindPlacementSupport(CaptureSample[] frame,int count,Ray ray,List<float> heights,
            float floorY,PlacementSurfaceMode mode,out Vector3 target,out bool isFloor)
        {
            float boundary=floorY+.14f;
            Vector3 floor=default,table=default;
            bool seesFloor=mode!=PlacementSurfaceMode.Table&&
                FindTarget(frame,count,ray,heights,out floor,floorY,maxHeight:boundary);
            bool seesTable=mode!=PlacementSurfaceMode.Floor&&
                FindTarget(frame,count,ray,heights,out table,minHeight:boundary+.001f);
            isFloor=seesFloor&&(!seesTable||(floor-ray.origin).sqrMagnitude<(table-ray.origin).sqrMagnitude);
            target=isFloor?floor:table;
            return seesFloor||seesTable;
        }

        public enum TableHeightMode { TableToObject, FloorToObject, FloorToTable }

        public static (Vector3 projection,Vector3 end) TableHeightSpan(TableHeightMode mode,float floorY,Vector3 table,Vector3 bottom)
        {
            Vector3 end=mode==TableHeightMode.FloorToTable?table:bottom;
            float startY=mode==TableHeightMode.TableToObject?table.y:floorY;
            return (new Vector3(end.x,startY,end.z),end);
        }

        public static bool FindEdgePoint(CaptureSample[] frame,int count,Ray ray,out Vector3 point)
        {
            point=default;
            const float searchRadius=.045f;
            float best=searchRadius*searchRadius;
            bool found=false;
            for(int i=0;i<count;i++)
            {
                var sample=frame[i];
                if(sample.position.w<.9f) continue;
                Vector3 candidate=sample.position;
                Vector3 fromRay=candidate-ray.origin;
                float depth=Vector3.Dot(fromRay,ray.direction);
                if(depth<.25f||depth>3.2f) continue;
                float error=(fromRay-depth*ray.direction).sqrMagnitude;
                if(error>=best) continue;
                point=candidate;
                best=error;
                found=true;
            }
            return found;
        }

        public readonly struct PlacementEdge
        {
            public const float Extension=.75f;
            const float MaxHeightDifference=.04f;
            const float MinLength=.12f;
            const float HeightSnapRange=.12f;
            public readonly Vector3 Start,End,Direction;
            readonly float length;

            PlacementEdge(Vector3 start,Vector3 end,float length)
            {
                Start=start;
                End=end;
                this.length=length;
                Direction=(end-start)/length;
            }

            public static bool TryCreate(Vector3 first,Vector3 second,out PlacementEdge edge)
            {
                edge=default;
                if(Mathf.Abs(first.y-second.y)>MaxHeightDifference) return false;
                first.y=second.y=(first.y+second.y)*.5f;
                float length=Vector3.Distance(first,second);
                if(length<MinLength) return false;
                edge=new PlacementEdge(first,second,length);
                return true;
            }

            public bool TrySnap(Vector3 bottom,bool toLine,out Vector3 placed)
            {
                placed=bottom;
                float along=Vector3.Dot(bottom-Start,Direction);
                if(along<-Extension||along>length+Extension||
                    Mathf.Abs(bottom.y-Start.y)>HeightSnapRange) return false;
                Vector3 nearest=Start+Direction*along;
                float sideRange=toLine?.12f:.30f;
                if(HorizontalDistance(bottom,nearest)>sideRange) return false;
                placed=toLine?nearest:new Vector3(bottom.x,nearest.y,bottom.z);
                return true;
            }
        }

        public static bool IncludesObjectPoint(Vector3 local,float halfWidth,float height,Vector3 normal,
            ScanSupportPlane support=default)
        {
            if(Mathf.Abs(local.x)>halfWidth||Mathf.Abs(local.z)>halfWidth||local.y>height) return false;
            // A lower crop keeps the top of thin objects while still excluding the support surface.
            bool horizontal=Mathf.Abs(normal.y)>.70f;
            float exclusion=height<=.18f?(horizontal?.012f:.008f):(horizontal?.025f:.013f);
            return local.y>exclusion&&!support.Excludes(local,horizontal,height);
        }

        public static Vector3 CenterObjectBase(SurfacePoint[] points)
        {
            // Use the lower profile to centre the grab pivot without moving the original support height.
            var x=new List<float>();var z=new List<float>();
            foreach(var p in points)
                if(p.position.y<.10f) { x.Add(p.position.x);z.Add(p.position.z); }
            if(x.Count<16) return Vector3.zero;
            x.Sort();z.Sort();
            int low=x.Count/20,high=x.Count-1-low;
            Vector3 offset=new Vector3((x[low]+x[high])*.5f,0,(z[low]+z[high])*.5f);
            for(int i=0;i<points.Length;i++) points[i].position-=offset;
            return offset;
        }

        public const int SampleRegions=6,ViewSectors=12,RegionCount=SampleRegions*SampleRegions*SampleRegions;

        public static int SampleRegion(Vector3 local,float halfWidth,float height)
        {
            int Bin(float unit)=>Mathf.Clamp((int)(unit*SampleRegions),0,SampleRegions-1);
            int x=Bin(local.x/(halfWidth*2)+.5f),y=Bin(local.y/height),z=Bin(local.z/(halfWidth*2)+.5f);
            return x+SampleRegions*(y+SampleRegions*z);
        }

        public static int ViewSector(Vector3 relative,float height)
        {
            float sideDistance=new Vector2(relative.x,relative.z).magnitude;
            if(sideDistance<.20f&&relative.y<Mathf.Max(.23f,height*.90f)) return -1;
            const float angle=360f/ViewSectors;
            float turn=Mathf.Repeat(Mathf.Atan2(relative.z,relative.x)*Mathf.Rad2Deg+angle*.5f,360);
            return (int)(turn/angle)+(relative.y-height*.3f>sideDistance*.55f?ViewSectors:0);
        }

        public static int ObservationDirection(Vector3 first,Vector3 current)
        {
            float alignment=Vector3.Dot(first,current);
            return alignment>=.766f?1:alignment<=-.707f?4:2;
        }

        public static int SideCoverage(IEnumerable<ObjectDepthView> views)
        {
            int strongest=0,mask=0;
            foreach(var view in views) strongest=Mathf.Max(strongest,view.SideSamples);
            int required=Mathf.Max(28,Mathf.CeilToInt(strongest*.10f));
            foreach(var view in views)
                if(view.SideSamples>=required&&view.Azimuth>=0) mask|=1<<view.Azimuth;
            return mask;
        }

        public static bool CompleteOrbit(int mask)
        {
            int count=0,empty=0;
            for(int i=0;i<ViewSectors*2;i++)
            {
                if((mask&(1<<(i%ViewSectors)))!=0)
                {
                    empty=0;
                    if(i<ViewSectors) count++;
                }
                else if(++empty>=3) return false;
            }
            return count>=6;
        }

        public static bool CoveredSide(int mask,int sector)
        {
            for(int offset=-1;offset<=1;offset++)
                if((mask&(1<<((sector+offset+ViewSectors)%ViewSectors)))!=0) return true;
            return false;
        }

        public static Vector2[] BaseOutline(IReadOnlyList<SurfacePoint> points,Bounds bounds)
        {
            // Use the lower observed surface so the preview follows the object's real footprint.
            float ceiling=bounds.min.y+Mathf.Clamp(bounds.size.y*.25f,.02f,.08f);
            var profile=new List<Vector2>();
            foreach(var sample in points)
                if(sample.position.y<=ceiling) profile.Add(new Vector2(sample.position.x,sample.position.z));
            profile.Sort((a,b)=>a.x==b.x?a.y.CompareTo(b.y):a.x.CompareTo(b.x));
            var hull=new List<Vector2>();
            void Add(Vector2 next,int start)
            {
                while(hull.Count>=start+2)
                {
                    Vector2 a=hull[hull.Count-1]-hull[hull.Count-2],b=next-hull[hull.Count-1];
                    if(a.x*b.y-a.y*b.x>1e-7f) break;
                    hull.RemoveAt(hull.Count-1);
                }
                hull.Add(next);
            }
            foreach(Vector2 point in profile) Add(point,0);
            int upperStart=hull.Count-1;
            for(int i=profile.Count-2;i>=0;i--) Add(profile[i],upperStart);
            if(hull.Count>3)
            {
                hull.RemoveAt(hull.Count-1);
                return hull.ToArray();
            }
            Vector3 min=bounds.min,max=bounds.max;
            return new[] {new Vector2(min.x,min.z),new Vector2(max.x,min.z),
                new Vector2(max.x,max.z),new Vector2(min.x,max.z)};
        }

        public static float HorizontalDistance(Vector3 a,Vector3 b)=>new Vector2(a.x-b.x,a.z-b.z).magnitude;

        public sealed class PlacementFootprint
        {
            readonly Vector2[] outline;
            readonly float area;
            readonly Vector2[] firstBuffer,secondBuffer;

            public PlacementFootprint(Vector2[] outline)
            {
                this.outline=outline;
                area=Area(outline,outline.Length);
                firstBuffer=new Vector2[outline.Length*2+2];
                secondBuffer=new Vector2[firstBuffer.Length];
            }

            public Vector3 SnapToFloorAxis(Vector3 requested,Vector3 floor,float yaw,out bool snapped,
                bool alreadySnapped=false,float floorContactRange=0)
            {
                float centreReach=alreadySnapped?.09f:.06f;
                float minOverlap=alreadySnapped?.30f:.45f;
                // The saved outline and the model turn together. Compare the offset in their local axes.
                Vector3 localOffset=Quaternion.AngleAxis(-yaw,Vector3.up)*(requested-floor);
                snapped=HorizontalDistance(requested,floor)<=centreReach||Fits(localOffset,Vector3.zero,0,minOverlap);
                if(!snapped) return requested;
                float height=requested.y-floor.y;
                int step=height<=floorContactRange?0:FloorStepCm(height);
                return new Vector3(floor.x,floor.y+step*.01f,floor.z);
            }

            public bool Fits(Vector3 bottom,Vector3 target,float yaw,float requiredOverlap=.60f)
            {
                if(area<1e-5f) return HorizontalDistance(bottom,target)<=.08f;
                Vector2 shift=new Vector2(bottom.x-target.x,bottom.z-target.z);
                Quaternion rotation=Quaternion.AngleAxis(yaw,Vector3.up);
                var input=firstBuffer;
                var output=secondBuffer;
                for(int i=0;i<outline.Length;i++)
                {
                    Vector3 position=rotation*new Vector3(outline[i].x,0,outline[i].y);
                    input[i]=new Vector2(position.x,position.z)+shift;
                }
                int count=outline.Length;
                for(int edge=0;edge<outline.Length;edge++)
                {
                    Vector2 start=outline[edge],direction=outline[(edge+1)%outline.Length]-start;
                    int written=0;
                    Vector2 previous=input[count-1];
                    float previousSide=Cross(direction,previous-start);
                    for(int i=0;i<count;i++)
                    {
                        Vector2 current=input[i];
                        float side=Cross(direction,current-start);
                        if(side>0&&previousSide<0||side<0&&previousSide>0)
                            output[written++]=Vector2.LerpUnclamped(previous,current,previousSide/(previousSide-side));
                        if(side>=0) output[written++]=current;
                        previous=current;previousSide=side;
                    }
                    if(written<3) return false;
                    count=written;
                    (input,output)=(output,input);
                }
                return Area(input,count)>=area*requiredOverlap;
            }

            static float Area(Vector2[] points,int count)
            {
                float twiceArea=0;
                for(int i=0;i<count;i++) twiceArea+=Cross(points[i],points[(i+1)%count]);
                return Mathf.Abs(twiceArea)*.5f;
            }

            static float Cross(Vector2 a,Vector2 b)=>a.x*b.y-a.y*b.x;
        }

        public static Vector3 StickMove(Vector2 axis,Quaternion view,float seconds)
        {
            const float deadzone=.18f;
            float magnitude=axis.magnitude;
            if(magnitude<=deadzone) return Vector3.zero;
            Vector2 input=axis/magnitude*Mathf.InverseLerp(deadzone,1,magnitude);
            return (ScanCoordinates.Heading(view)*Vector3.right*(input.x*.48f)+Vector3.up*(input.y*.38f))*seconds;
        }

        public static float StickTurn(float axis,float seconds)
            =>Mathf.Sign(axis)*Mathf.InverseLerp(.18f,1,Mathf.Abs(axis))*95*seconds;

        public static bool FitsTable(Vector3 bottom,Vector3 target,bool floor=false)
            =>Mathf.Abs(bottom.y-target.y)<=SnapRange&&(floor||HorizontalDistance(bottom,target)<=SupportRadius);

        public static Vector3 Release(Vector3 bottom,Vector3 target,bool assisted,bool floor=false)
        {
            if(!assisted) return bottom;
            if(floor) bottom.y=target.y+FloorStepCm(bottom.y-target.y)*.01f;
            else if(FitsTable(bottom,target)) bottom.y=target.y;
            return bottom;
        }

        public static int FloorStepCm(float aboveFloor)
            =>Mathf.Max(0,Mathf.FloorToInt(aboveFloor*100+.5f));

        public static int VisibleHeightMarks(float aboveFloor)
            =>Mathf.Clamp(Mathf.FloorToInt((aboveFloor+.0001f)/.10f),0,30);

        public static bool CrossedHeightMark(int previousCm,int currentCm)
        {
            if(currentCm>=previousCm) return currentCm/10>previousCm/10;
            return (previousCm-1)/10>Mathf.Max(0,currentCm-1)/10;
        }

        public static string SignedHeight(float metres)
            =>Mathf.RoundToInt(metres*100).ToString("+0;-0;0",System.Globalization.CultureInfo.InvariantCulture)+"cm";

        public static bool Assisted(int trial)=>TrialConditionOrder[trial-1]=='B';

        public static int FloorTrialHeightCm(int trial)=>TrialHeightOrder[trial-1]=='B'?RaisedTrialHeightCm:0;

        public static string HeightFeedback(string surface,float deltaMetres,bool assisted,bool snapped)
        {
            if(surface=="바닥") return SignedHeight(deltaMetres);
            if(assisted) return snapped?surface+"에 맞춤":"높이 맞춤 범위 밖";
            float cm=deltaMetres*100;
            return Mathf.Abs(cm)<.5f?surface+"과 같은 높이":
                $"{surface}보다 {Mathf.Abs(cm):F0} cm {(cm>0?"위":"아래")}";
        }

    }

    public sealed class PlacementTrial
    {
        double startedAt=-1,confirmedAt=-1;
        bool moving,turning;
        public int Grabs { get; private set; }
        public int Regrabs { get; private set; }
        public int Releases { get; private set; }
        public int Snaps { get; private set; }
        public int Moves { get; private set; }
        public int Turns { get; private set; }
        public int Resets { get; private set; }
        public double FirstReleaseSeconds { get; private set; }
        public bool Started=>startedAt>=0;
        public int Adjustments=>Grabs+Moves+Turns+Resets;

        void BeginAdjustment(double now)
        {
            if(!Started) startedAt=now;
            confirmedAt=-1;
        }

        public void ObserveSticks(double now,bool move,bool turn,bool reset)
        {
            if(move&&!moving) Moves++;
            if(turn&&!turning) Turns++;
            if(reset) Resets++;
            if(move||turn||reset) BeginAdjustment(now);
            moving=move;turning=turn;
        }

        public void Grab(double now)
        {
            Grabs++;
            if(Releases>0) Regrabs++;
            BeginAdjustment(now);
        }

        public void Release(double now,bool snapped)
        {
            if(Releases==0) FirstReleaseSeconds=now-startedAt;
            Releases++;
            if(snapped) Snaps++;
            confirmedAt=-1;
        }

        public double Confirm(double now)
        {
            if(confirmedAt<0) confirmedAt=now;
            return confirmedAt-startedAt;
        }
    }
}
