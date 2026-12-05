using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using UnityEngine;

namespace RoomScan
{
    // Uses local persistent anchors only. It does not share or upload room point data.
    public sealed class ScanAnchorService : MonoBehaviour
    {
        public sealed class ReferenceResult
        {
            public Pose Pose;
            public OVRSpatialAnchor Anchor;
            public string Uuid="",Status="";
            public bool Persisted;
        }
        public ScanSession Session;
        readonly string runId=Guid.NewGuid().ToString("N");
        readonly Dictionary<Guid,OVRSpatialAnchor> anchors=new Dictionary<Guid,OVRSpatialAnchor>();
        int originRevision;
        OVRDisplay display;
        public string SpaceId=>runId+":"+originRevision;
        bool Native=>Application.platform==RuntimePlatform.Android&&!Application.isEditor&&Session!=null&&Session.Mode==InputMode.QuestCamera;

        void Start()
        {
            if(!Native) return;
            display=OVRManager.display;if(display!=null) display.RecenteredPose+=OnRecenter;
        }
        void OnRecenter() { originRevision++;if(Session!=null) Session.OnTrackingOriginChanged(); }
        static async Task WaitUntil(Func<bool> ready,float seconds)
        {
            double until=Time.realtimeSinceStartupAsDouble+seconds;
            while(!ready())
            {
                if(Time.realtimeSinceStartupAsDouble>=until) throw new TimeoutException("Spatial anchor localization timeout");
                await Task.Delay(25);
            }
        }
        static async Task<T> WithTimeout<T>(Task<T> task,float seconds)
        {
            if(await Task.WhenAny(task,Task.Delay(TimeSpan.FromSeconds(seconds)))!=task)
                throw new TimeoutException("Spatial anchor operation timeout");
            return await task;
        }

        public async Task<ReferenceResult> SaveReferenceAsync(Pose reference)
        {
            var fallback=new ReferenceResult {Pose=reference,Status="현재 실행 좌표 기준"};
            if(!Native) return fallback;
            string originalSpace=SpaceId;
            GameObject go=null;Task<OVRResult<OVRAnchor.SaveResult>> persist=null;
            try
            {
                go=new GameObject("Saved scan spatial reference");go.transform.SetPositionAndRotation(reference.position,reference.rotation);
                var anchor=go.AddComponent<OVRSpatialAnchor>();
                await WaitUntil(()=>anchor!=null&&anchor.Created&&anchor.Localized,7);
                persist=anchor.SaveAnchorAsync().ToValueTask().AsTask();
                var result=await WithTimeout(persist,7);
                if(!result.Success) throw new InvalidOperationException("Anchor save: "+result.Status);
                if(originalSpace!=SpaceId)
                {
                    await anchor.EraseAnchorAsync();
                    throw new InvalidOperationException("Tracking origin changed while saving anchor");
                }
                anchors[anchor.Uuid]=anchor;
                return new ReferenceResult {Pose=new Pose(anchor.transform.position,anchor.transform.rotation),Anchor=anchor,
                    Uuid=anchor.Uuid.ToString(),Persisted=true,Status="실제 위치 기준점 저장됨"};
            }
            catch(Exception e)
            {
                Debug.LogWarning("ROOMSCAN_ANCHOR_SAVE "+e.Message);
                fallback.Status="기준점 저장 불가 · 눈앞 배치는 사용 가능";
                if(go!=null)
                {
                    if(persist!=null&&!persist.IsCompleted) CleanupLateSave(persist,go.GetComponent<OVRSpatialAnchor>());
                    else Destroy(go);
                }
                return fallback;
            }
        }

        async void CleanupLateSave(Task<OVRResult<OVRAnchor.SaveResult>> task,OVRSpatialAnchor anchor)
        {
            // A timed-out save must not leave a persisted anchor that no file refers to.
            try { var result=await task;if(result.Success&&anchor!=null) await anchor.EraseAnchorAsync(); }
            catch(Exception e) { Debug.LogWarning("ROOMSCAN_ANCHOR_CLEANUP "+e.Message); }
            finally { if(anchor!=null) Destroy(anchor.gameObject); }
        }

        public async Task<ReferenceResult> LoadReferenceAsync(string uuid)
        {
            if(!Native||!Guid.TryParse(uuid,out Guid id)) return null;
            if(anchors.TryGetValue(id,out var existing)&&existing!=null)
            {
                await WaitUntil(()=>existing!=null&&existing.Localized,7);
                return new ReferenceResult {Pose=new Pose(existing.transform.position,existing.transform.rotation),Anchor=existing,
                    Uuid=uuid,Persisted=true,Status="실제 위치 복원됨"};
            }
            var unbound=new List<OVRSpatialAnchor.UnboundAnchor>();
            var query=await WithTimeout(OVRSpatialAnchor.LoadUnboundAnchorsAsync(new[]{id},unbound).ToValueTask().AsTask(),10);
            if(!query.Success||unbound.Count==0) return null;
            var found=unbound[0];
            if(!found.Localized&&!await WithTimeout(found.LocalizeAsync(8).ToValueTask().AsTask(),9)) return null;
            Pose pose=Pose.identity;
            await WaitUntil(()=>found.Localized&&found.TryGetPose(out pose),3);
            // A cancelled request can finish while a retry of the same UUID is pending.
            if(anchors.TryGetValue(id,out existing)&&existing!=null)
            {
                await WaitUntil(()=>existing!=null&&existing.Localized,7);
                return new ReferenceResult {Pose=new Pose(existing.transform.position,existing.transform.rotation),Anchor=existing,
                    Uuid=uuid,Persisted=true,Status="실제 위치 복원됨"};
            }
            var go=new GameObject("Restored scan spatial reference");go.transform.SetPositionAndRotation(pose.position,pose.rotation);
            var loaded=go.AddComponent<OVRSpatialAnchor>();
            try { found.BindTo(loaded); }
            catch { Destroy(go);throw; }
            anchors[id]=loaded;
            return new ReferenceResult {Pose=pose,Anchor=loaded,Uuid=uuid,Persisted=true,Status="실제 위치 복원됨"};
        }

        void OnDestroy()
        {
            if(display!=null) display.RecenteredPose-=OnRecenter;
            foreach(var anchor in anchors.Values) if(anchor!=null) Destroy(anchor.gameObject);
            anchors.Clear();
        }
    }
}
