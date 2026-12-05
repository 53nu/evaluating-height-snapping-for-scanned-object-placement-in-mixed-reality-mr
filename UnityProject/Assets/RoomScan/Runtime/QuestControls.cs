using UnityEngine;
using UnityEngine.XR;

namespace RoomScan
{
    // Prefer the connected native controller; stale XR feature values must not keep a button held.
    public sealed class QuestControls
    {
        public struct State
        {
            public bool A, B, X, Y, LeftStick, RightStick, LeftTrigger, RightTrigger, LeftGrip, RightGrip;
            public Vector2 LeftAxis, RightAxis;
            public bool LeftConnected, RightConnected;
        }

        public State Current { get; private set; }
        public State Pressed { get; private set; }
        public int ActionCount { get; private set; }
        public string LastAction { get; private set; }="입력 대기";
        InputDevice left, right;

        public void Poll()
        {
            if(!left.isValid) left=InputDevices.GetDeviceAtXRNode(XRNode.LeftHand);
            if(!right.isValid) right=InputDevices.GetDeviceAtXRNode(XRNode.RightHand);
            bool nativeLeft=OVRInput.IsControllerConnected(OVRInput.Controller.LTouch);
            bool nativeRight=OVRInput.IsControllerConnected(OVRInput.Controller.RTouch);
            if(Application.platform==RuntimePlatform.Android&&!OVRManager.hasInputFocus) { Advance(default);return; }
            State s=new State {
                A=nativeRight?OVRInput.Get(OVRInput.RawButton.A):Button(right,CommonUsages.primaryButton),
                B=nativeRight?OVRInput.Get(OVRInput.RawButton.B):Button(right,CommonUsages.secondaryButton),
                X=nativeLeft?OVRInput.Get(OVRInput.RawButton.X):Button(left,CommonUsages.primaryButton),
                Y=nativeLeft?OVRInput.Get(OVRInput.RawButton.Y):Button(left,CommonUsages.secondaryButton),
                LeftStick=nativeLeft?OVRInput.Get(OVRInput.RawButton.LThumbstick):Button(left,CommonUsages.primary2DAxisClick),
                RightStick=nativeRight?OVRInput.Get(OVRInput.RawButton.RThumbstick):Button(right,CommonUsages.primary2DAxisClick),
                LeftTrigger=nativeLeft?OVRInput.Get(OVRInput.RawButton.LIndexTrigger):Button(left,CommonUsages.triggerButton),
                RightTrigger=nativeRight?OVRInput.Get(OVRInput.RawButton.RIndexTrigger):Button(right,CommonUsages.triggerButton),
                LeftGrip=nativeLeft?OVRInput.Get(OVRInput.RawButton.LHandTrigger):Button(left,CommonUsages.gripButton),
                RightGrip=nativeRight?OVRInput.Get(OVRInput.RawButton.RHandTrigger):Button(right,CommonUsages.gripButton),
                LeftAxis=Axis(left,OVRInput.RawAxis2D.LThumbstick,nativeLeft),
                RightAxis=Axis(right,OVRInput.RawAxis2D.RThumbstick,nativeRight),
                LeftConnected=left.isValid || nativeLeft,
                RightConnected=right.isValid || nativeRight
            };
            Advance(s);
        }

        static bool Button(InputDevice device,InputFeatureUsage<bool> usage) => device.TryGetFeatureValue(usage,out bool value) && value;
        static Vector2 Axis(InputDevice device,OVRInput.RawAxis2D fallback,bool native)
        {
            if(native) return OVRInput.Get(fallback);
            return device.TryGetFeatureValue(CommonUsages.primary2DAxis,out Vector2 value)?value:Vector2.zero;
        }

        public void Advance(State next)
        {
            var old=Current;
            Pressed=new State {
                A=next.A&&!old.A,B=next.B&&!old.B,X=next.X&&!old.X,Y=next.Y&&!old.Y,
                LeftStick=next.LeftStick&&!old.LeftStick,RightStick=next.RightStick&&!old.RightStick,
                LeftTrigger=next.LeftTrigger&&!old.LeftTrigger,RightTrigger=next.RightTrigger&&!old.RightTrigger,
                LeftGrip=next.LeftGrip&&!old.LeftGrip,RightGrip=next.RightGrip&&!old.RightGrip
            };
            Current=next;
        }

        public void Acknowledge(string action) { LastAction=action;ActionCount++; }
    }
}
