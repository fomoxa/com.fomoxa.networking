using System;

namespace Fomoxa.Networking
{
    public sealed class NetworkTransform : NetworkBehaviour
    {
        private readonly TransformSync sync;

        public NetworkTransform(bool syncPosition = true, bool syncRotation = true, bool syncScale = false, float positionThreshold = 0.01f, float rotationThreshold = 0.1f, float scaleThreshold = 0.01f, bool ownerAuthority = false)
        {
            sync = new TransformSync(new TransformSyncSettings(syncPosition, syncRotation, syncScale, positionThreshold, rotationThreshold, scaleThreshold))
            {
                OwnerAuthority = ownerAuthority,
            };
        }

        public bool SyncPosition => sync.Settings.SyncPosition;

        public bool SyncRotation => sync.Settings.SyncRotation;

        public bool SyncScale => sync.Settings.SyncScale;

        public bool OwnerAuthority
        {
            get => sync.OwnerAuthority;
            set => sync.OwnerAuthority = value;
        }

        public void Teleport() => sync.Teleport();

        internal override void OnAttached()
        {
            if (Core.TransformSlot != null)
            {
                return;
            }

            if (!Site.TryGetBody(out ChildBody body))
            {
                Core.SetTransform(sync, new EntityPoseSource(Core), IgnoredSamples.Instance, TransformTarget.EntityPose);
                return;
            }

            if (sync.Settings.SyncScale)
            {
                throw new InvalidOperationException($"{body} has no scale to synchronize; construct its NetworkTransform with syncScale false");
            }

            Core.SetTransform(sync, new ChildBodySource(Core, body), IgnoredSamples.Instance, TransformTarget.BodyRoot);
        }

        private sealed class IgnoredSamples : ITransformReceiver
        {
            public static readonly IgnoredSamples Instance = new IgnoredSamples();

            public void ResetReceive()
            {
            }

            public void Receive(in TransformSample sample)
            {
            }
        }
    }
}
