using System;
using System.Collections;
using System.IO;
using UnityEngine;
using UnityEngine.UI;

namespace RoomScan
{
    public sealed class InteractionPreview : MonoBehaviour
    {
        string output;
        void Awake()
        {
            string[] args=Environment.GetCommandLineArgs();int i=Array.IndexOf(args,"--roomscan-interaction-preview");
            if(i<0||i+1>=args.Length) return;
            output=args[i+1];GetComponent<ScanSession>().AutomatedPreview=true;
        }
        void Check(bool value,string message)
        {
            if(value) return;
            File.WriteAllText(Path.Combine(output,"FAILED.txt"),message);
            Debug.LogError("ROOMSCAN_INTERACTION_PREVIEW_FAILED "+message);Application.Quit(9);throw new Exception(message);
        }
        IEnumerator Start()
        {
            if(output==null) yield break;
            Directory.CreateDirectory(output);yield return new WaitForSeconds(1);
            var s=GetComponent<ScanSession>();s.Simulator.AutoTour=false;s.Clear();s.Scanning=false;s.SetDisplayMode(1);
            for(int i=0;i<4;i++)
            { s.Simulator.SetView(new Vector3(0,1.4f,-.5f),new Vector3(5,i*28-28,0));s.Simulator.CaptureNow(); }
            s.Simulator.SetView(new Vector3(0,1.4f,-.5f),new Vector3(5,0,0));
            var hud=gameObject.AddComponent<QuestHud>();hud.Session=s;hud.Build();
            s.Controls.Acknowledge("A 스캔 일시정지");
            yield return new WaitForSeconds(.3f);Canvas.ForceUpdateCanvases();
            var label=hud.Panel.GetComponentInChildren<Text>();
            Check(label.font!=null,"HUD font missing");
            foreach(char c in hud.Content()) if(c>=0xAC00&&c<=0xD7A3) Check(label.font.HasCharacter(c),"Missing Korean HUD glyph: "+c);
            float height=label.preferredHeight;
            Check(height<=label.rectTransform.rect.height,"HUD text overflows background: "+height+" > "+label.rectTransform.rect.height);
            int count=s.Map.Points.Count;Check(count>100,"No synthetic surface samples");
            var snapshot=s.Map.Points.ToArray();Vector3 hudOffset=hud.Panel.localPosition;
            yield return new WaitForEndOfFrame();Screenshot("controller-hud.png");
            s.Simulator.SetView(new Vector3(.1f,1.4f,-.4f),new Vector3(5,35,0));
            yield return new WaitForSeconds(.2f);yield return new WaitForEndOfFrame();Screenshot("head-turned.png");
            Check(hud.Panel.parent==s.Viewer.transform&&hud.Panel.localPosition==hudOffset,"HUD must remain in the lower-left eye space");
            Check(s.Display.transform.parent!=s.Viewer.transform,"Scan geometry parented to head");
            Check(s.Map.Points.Count==count,"Paused scan changed when head moved");
            for(int i=0;i<count;i++) Check(s.Map.Points[i].position==snapshot[i].position,"World point moved with head");
            s.Save();Check(s.Saving,"Save must start without blocking the caller");
            s.Clear();s.Map.Integrate(Vector3.one,Vector3.up,Color.red,.01f);
            int responsiveFrames=0;
            while(s.Saving) { s.TogglePassthrough();responsiveFrames++;yield return null; }
            Check(s.LastSavedStem!=null,"Asynchronous save failed");
            s.Clear();s.LoadLatest();while(s.Loading) yield return null;
            Check(s.Map.Points.Count==count,"Save must use its snapshot even if live map was cleared: "+s.Notice);
            for(int i=0;i<count;i++) Check(Vector3.Distance(s.Map.Points[i].position,snapshot[i].position)<.00001f,"Saved world positions changed");
            // The requested save flow must preserve data on Cancel and reset only after a committed save.
            s.Menu.Visible=true;s.Menu.OpenSavePrompt();
            yield return new WaitForSeconds(.2f);Canvas.ForceUpdateCanvases();
            Check(hud.Fits,"Save confirmation text overflows");
            yield return new WaitForEndOfFrame();Screenshot("save-confirmation.png");
            s.Menu.CancelSave();Check(s.Map.Points.Count==count&&!s.Menu.SavePrompt,"Cancel must keep current scan");
            s.Menu.OpenSavePrompt();s.Menu.ConfirmSave();
            s.InvalidatePendingObservations(); // A harmless sensor generation change must not skip the reset.
            while(s.Menu.SavingAndResetting) yield return null;
            Check(s.Map.Points.Count==0&&!s.Scanning&&!s.Menu.SavePrompt&&s.Menu.Visible,"Confirmed save must reset and show ready state even if sensor generation changes");
            s.Scanning=false;s.Menu.Refresh();Check(s.Menu.SavedScans.Length>0,"Saved scans missing from load menu");
            string savedPath=s.Menu.SavedScans[0];
            s.LoadScan(savedPath);while(s.Loading) yield return null;
            Check(s.Map.Points.Count==count,"Save-and-reset entry must load the original scan");
            s.Menu.Visible=false;s.Menu.HandleInput(new QuestControls.State{Y=true},default);
            bool opened=s.Menu.Visible;s.Menu.HandleInput(new QuestControls.State{Y=true},default);
            Check(opened&&!s.Menu.Visible,"Y must toggle the combined guide/load menu");
            s.Menu.Visible=true;yield return new WaitForSeconds(.2f);Canvas.ForceUpdateCanvases();
            Check(hud.Fits,"Enlarged guide/load text overflows");
            yield return new WaitForEndOfFrame();Screenshot("load-menu.png");
            s.Menu.HandleInput(default,new QuestControls.State{LeftAxis=Vector2.left});
            Check(s.Menu.PreferredPlacement==ScanPlacement.OriginalLocation,"Left stick must select original location");
            yield return new WaitForSeconds(.31f);
            s.Menu.HandleInput(default,new QuestControls.State{LeftAxis=Vector2.right});
            Check(s.Menu.PreferredPlacement==ScanPlacement.InFront,"Right stick must select in-front placement");
            var retainedBeforeCancel=s.Map;
            s.LoadScan(savedPath,ScanPlacement.InFront);s.CancelLoading();while(s.Loading) yield return null;
            Check(ReferenceEquals(s.Map,retainedBeforeCancel),"Cancelled load must preserve the current map");
            // Exercise the same procedural renderer used on Quest, rather than only the simulator mesh fallback.
            s.Display.gameObject.SetActive(false);
            var procedural=new GameObject("Procedural placement validation");procedural.SetActive(false);
            s.Display=procedural.AddComponent<PointCloudDisplay>();s.Display.UseProcedural=true;
            s.Display.AnalysisCamera=s.Viewer;s.Display.StereoRule=s.StereoRule;procedural.SetActive(true);
            Check(s.Display.ProceduralActive,"Procedural renderer unavailable during placement validation");
            // A new head pose changes initial placement only; loaded geometry must never follow subsequent head movement.
            s.Simulator.SetView(new Vector3(3,1.65f,-2),new Vector3(25,70,0));
            s.LoadScan(savedPath,ScanPlacement.InFront);while(s.Loading) yield return null;
            Check(s.ViewingSaved&&s.LoadedPlacement==ScanPlacement.InFront,"In-front load failed: "+s.Notice);
            var baseline=s.Map.Points.ToArray();var originalFrame=s.MapToWorld;
            Vector3 selected=baseline[0].position;s.Stereo.Select(selected);
            s.Simulator.SetView(new Vector3(3.2f,1.65f,-1.9f),new Vector3(-10,110,0));
            yield return null;
            Check(s.MapToWorld==originalFrame&&s.Map.Points[0].position==selected,"Loaded map followed head motion");
            s.Menu.Visible=false;
            for(int i=0;i<40;i++) s.AdjustLoadedPlacement(new Vector2(.6f,.4f),new Vector2(.5f,.3f),.025f);
            yield return null;
            Vector3 moved=s.MapToWorld.MultiplyPoint3x4(selected);
            Check(Vector3.Distance(moved,selected)>.05f,"Manual placement did not move the asset");
            Check(Vector3.Distance(s.Stereo.Selected,moved)<.00001f,"Surface selection failed to follow placement");
            float beforeDistance=Vector3.Distance(baseline[0].position,baseline[count-1].position);
            float afterDistance=Vector3.Distance(moved,s.MapToWorld.MultiplyPoint3x4(baseline[count-1].position));
            Check(Mathf.Abs(beforeDistance-afterDistance)<.00001f,"Manual placement changed real-world scale");
            for(int i=0;i<count;i++) Check(s.Map.Points[i].position==baseline[i].position,"Placement must not rewrite map samples");
            Vector3 normal=s.MapToWorld.MultiplyVector(baseline[0].normal).normalized;
            Check(s.Stereo.Pick(new Ray(moved+normal*.15f,-normal)),"Picking failed after a rigid placement transform");
            s.Menu.Visible=true;yield return new WaitForSeconds(.2f);Canvas.ForceUpdateCanvases();
            Check(hud.Fits,"Placement guide/load text overflows");
            yield return new WaitForEndOfFrame();Screenshot("front-placement-menu.png");
            // A v1 entry has no recoverable cross-session reference. Reject Original without losing the current map.
            string legacy=Path.Combine(Path.GetDirectoryName(savedPath),"coordinate-test-legacy.json");
            File.WriteAllText(legacy,File.ReadAllText(savedPath).Replace("roomscan-points-v2","roomscan-points-v1"));
            var retained=s.Map;
            s.LoadScan(legacy,ScanPlacement.OriginalLocation);while(s.Loading) yield return null;
            Check(ReferenceEquals(retained,s.Map)&&s.Notice.Contains("기준점"),"Legacy original load must fail without replacing the current map");
            s.LoadScan(legacy,ScanPlacement.InFront);while(s.Loading) yield return null;
            Check(s.ViewingSaved&&s.Map.Points.Count==count&&s.Notice.Contains("이전 저장본"),"Legacy front load must remain available");
            File.Delete(legacy);
            string expired=Path.Combine(Path.GetDirectoryName(savedPath),"coordinate-test-expired.json");
            string json=File.ReadAllText(savedPath);
            string space=JsonUtility.FromJson<CoordinateHeader>(json).spaceId;
            File.WriteAllText(expired,json.Replace(space,"another-session"));retained=s.Map;
            s.LoadScan(expired,ScanPlacement.OriginalLocation);while(s.Loading) yield return null;
            Check(ReferenceEquals(retained,s.Map)&&s.Notice.Contains("기준점"),"A different session must not reuse an unanchored world pose");
            File.Delete(expired);
            s.Save();while(s.Saving) yield return null;
            string placedSave=s.LastSavedStem+".json";
            var savedPlaced=ScanCoordinates.TransformCopy(s.Map.Points,s.MapToWorld);
            s.LoadScan(placedSave,ScanPlacement.OriginalLocation);while(s.Loading) yield return null;
            Check(s.Map.Points.Count==count,"Placed scan resave failed");
            for(int i=0;i<count;i++) Check(Vector3.Distance(savedPlaced[i].position,s.Map.Points[i].position)<.00001f,"Resaved placement lost its world pose");
            s.ToggleScanning();Check(s.Menu.NewScanPrompt,"A in saved view must show a new-scan action rather than silently do nothing");
            s.Menu.HandleInput(new QuestControls.State{B=true},default);
            Check(s.ViewingSaved&&s.Map.Points.Count==count,"Cancel new scan must keep the loaded map");
            s.ToggleScanning();s.Menu.HandleInput(new QuestControls.State{A=true},default);
            Check(!s.ViewingSaved&&s.Scanning&&s.Map.Points.Count==0,"Confirmed new scan must leave saved-view state");
            s.Scanning=false;
            string kernelResult;
            try { kernelResult=GpuCaptureValidation.Run(); }
            catch(Exception e) { Check(false,"GPU validation: "+e.Message);yield break; }
            File.WriteAllText(Path.Combine(output,"gpu-capture-checks.txt"),kernelResult);
            File.WriteAllText(Path.Combine(output,"result.json"),
                "{\"version\":\""+Application.version+"\",\"syntheticOnly\":true,\"points\":"+count+",\"hudFits\":true,\"koreanGlyphs\":true,"+
                "\"headMotionPreservesWorldPoints\":true,\"asyncSnapshotSaveLoad\":true,\"coordinateModes\":true,\"manualPlacement\":true,"+
                "\"legacyFrontLoad\":true,\"expiredOriginalRejected\":true,\"responsiveSaveFrames\":"+responsiveFrames+",\"questTested\":false}");
            Debug.Log("ROOMSCAN_INTERACTION_PREVIEW_OK "+output);yield return null;Application.Quit(0);
        }
        [Serializable] sealed class CoordinateHeader { public string spaceId; }
        void Screenshot(string name)
        {
            var image=ScreenCapture.CaptureScreenshotAsTexture();File.WriteAllBytes(Path.Combine(output,name),image.EncodeToPNG());Destroy(image);
        }
    }
}
