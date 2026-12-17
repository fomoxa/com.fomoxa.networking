using Fomoxa.Networking;
using Fomoxa.Unity;
using UnityEngine;

namespace MyGame.Network
{
    [NetworkStateModel("PlayerStats")]
    public sealed partial class Player : NetworkBehaviour
    {
        private const float Speed = 4f;

        [NetworkState(OnChanged = nameof(OnJumpsChanged))]
        private uint jumps;

        [NetworkInput]
        private float x;

        [NetworkInput]
        private float z;

        public override void OnStartClient()
        {
            Debug.Log($"player {NetworkObject.ObjectId} spawned, owner {NetworkObject.OwnerId}, mine: {NetworkObject.IsOwner}, jumps: {jumps}");
        }

        private void OnGUI()
        {
            if (NetworkObject == null || !NetworkObject.IsOwner)
            {
                return;
            }

            GUILayout.BeginArea(new Rect(10, 70, 160, 30));
            if (GUILayout.Button("Jump"))
            {
                SendJumpServerRpc();
            }

            GUILayout.EndArea();
        }

        protected override void OnGatherInput()
        {
            x = Input.GetAxisRaw("Horizontal");
            z = Input.GetAxisRaw("Vertical");
        }

        protected override void OnApplyInput(InputContext context)
        {
            Vector3 direction = Vector3.ClampMagnitude(new Vector3(x, 0f, z), 1f);
            transform.position += direction * (Speed * (float)NetworkManager.TimeManager.TickDelta);
        }

        [ServerRpc]
        private void Jump()
        {
            transform.position += Vector3.up;
            jumps++;
        }

        private void OnJumpsChanged(uint previous, uint current)
        {
            Debug.Log($"player {NetworkObject.ObjectId} jumps: {previous} -> {current}");
        }
    }
}
