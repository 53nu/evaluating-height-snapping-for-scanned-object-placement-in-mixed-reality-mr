using UnityEngine;

namespace RoomScan
{
    public sealed class SimulatorBootstrap : MonoBehaviour
    {
        public SimulatedRoomSource Source;
        void Awake() { Source.Geometry=SimulatedRoomSource.CreateRoom(); }
    }
}
