using System;
using System.IO;
using UnityEngine;

namespace RoomScan.Editor
{
    public static class QuestInteractionValidation
    {
        static void Check(bool value,string message) { if(!value) throw new Exception(message); }
        public static void Run()
        {
            var controls=new QuestControls();
            var all=new QuestControls.State { A=true,B=true,X=true,Y=true,LeftStick=true,RightStick=true,LeftTrigger=true,RightTrigger=true };
            controls.Advance(all);
            Check(All(controls.Pressed),"Physical A/B/X/Y, sticks and triggers must generate independent press edges");
            controls.Advance(all);
            Check(None(controls.Pressed),"Held buttons must not repeat pause, clear, save or mode changes");
            controls.Advance(default);
            Check(None(controls.Pressed),"Release must not trigger actions");
            controls.Advance(new QuestControls.State { X=true,LeftTrigger=true });
            Check(controls.Pressed.X&&controls.Pressed.LeftTrigger&&!controls.Pressed.Y&&!controls.Pressed.A,
                "Left-hand controls must not alias right-hand actions");
            var grip=new QuestControls.State { RightGrip=true };
            controls.Advance(grip);
            Check(controls.Pressed.RightGrip&&!controls.Pressed.RightTrigger&&!controls.Pressed.LeftGrip,
                "The right grip can start surface detection without a placement trigger");
            controls.Advance(grip);
            Check(None(controls.Pressed),"Holding the grip does not restart depth detection");
            grip.RightTrigger=true;
            controls.Advance(grip);
            Check(controls.Pressed.RightTrigger&&!controls.Pressed.RightGrip,
                "The right trigger can confirm placement while the grip is held");
            var sticks=new QuestStickGestures();
            Check(sticks.Step(true,false,0)==StickAction.None,"Single stick action must wait for chord window");
            Check(sticks.Step(true,true,.1f)==StickAction.Save,"Staggered simultaneous stick press must request save");
            Check(sticks.Step(true,true,.6f)==StickAction.None,"Held chord must not trigger save repeatedly or start recording");
            sticks.Step(false,false,.7f);
            Check(sticks.Step(false,true,1)==StickAction.None&&sticks.Step(false,false,1.3f)==StickAction.Right,
                "A single right-stick click must still change display after chord window");
            sticks.Step(true,false,2);
            Check(sticks.Step(true,true,3)==StickAction.Save,"Holding one stick then pressing the other must still request save");
            Check(sticks.Step(false,false,3.2f)==StickAction.None,"Chord release must not switch mode or record");
            var viewer=new GameObject("Validation head");var geometry=new GameObject("Validation scan");
            try
            {
                geometry.transform.SetParent(viewer.transform,false);
                viewer.transform.SetPositionAndRotation(new Vector3(2,1,3),Quaternion.Euler(20,65,0));
                ScanSession.ResetWorldTransform(geometry.transform);
                Vector3 fixedPoint=geometry.transform.TransformPoint(new Vector3(.5f,1,2));
                viewer.transform.SetPositionAndRotation(new Vector3(-1,2,-1),Quaternion.Euler(-15,-80,0));
                Check(geometry.transform.parent==null&&geometry.transform.position==Vector3.zero&&
                    Vector3.Distance(fixedPoint,geometry.transform.TransformPoint(new Vector3(.5f,1,2)))<1e-6f,
                    "Accumulated world geometry must stay independent of head rotation/translation");
            }
            finally { UnityEngine.Object.DestroyImmediate(geometry);UnityEngine.Object.DestroyImmediate(viewer); }
            Directory.CreateDirectory("../Validation");
            File.WriteAllText("../Validation/interaction-checks.txt",
                "PASS: independent buttons, hold/release, left/right separation, two-stick save chord without single-stick side effects, single-click fallback and world geometry independence under rotated/translated head. Hardware sensor alignment requires Quest testing.\n");
            Debug.Log("ROOMSCAN_INTERACTION_CHECKS_OK");
        }
        static bool All(QuestControls.State s)=>s.A&&s.B&&s.X&&s.Y&&s.LeftStick&&s.RightStick&&s.LeftTrigger&&s.RightTrigger;
        static bool None(QuestControls.State s)=>!s.A&&!s.B&&!s.X&&!s.Y&&!s.LeftStick&&!s.RightStick&&
            !s.LeftTrigger&&!s.RightTrigger&&!s.LeftGrip&&!s.RightGrip;
    }
}
