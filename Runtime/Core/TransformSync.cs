using System;
using System.Collections.Generic;
using System.Numerics;
using Fomoxa.Networking.Objects;
using Fomoxa.Networking.Simulation;

namespace Fomoxa.Networking
{
    public sealed class TransformSync
    {
        private const float SameRotationDot = 1f - 0.000001f;
        private const float RadiansToDegrees = 360f / ((float)Math.PI * 2f);
        private const uint PositionHoldTicks = 2;

        private EntityBehaviour behaviour;
        private Vector3 sentPosition;
        private Quaternion sentRotation;
        private Vector3 sentScale;
        private Vector3 sampledPosition;
        private Quaternion sampledRotation;
        private Vector3 sampledScale;
        private bool moving;
        private byte heldPositionAxes;
        private uint changedTickX;
        private uint changedTickY;
        private uint changedTickZ;
        private TransformSyncSettings syncSettings;
        private bool ownerAuthority;
        private int ownerInterpolationTicks = 1;
        private int interpolationTicks = 2;

        public TransformSync(TransformSyncSettings settings)
        {
            syncSettings = settings;
        }

        public TransformSyncSettings Settings
        {
            get => syncSettings;
            set
            {
                syncSettings = value;
                behaviour?.TransformSlot?.Signal();
            }
        }

        public byte Generation { get; private set; }

        public bool OwnerAuthority
        {
            get => ownerAuthority;
            set
            {
                EntityRecord record = behaviour?.TransformSlot?.Record;
                if (record?.Server == null && behaviour != null && behaviour.SpawnedOnClient)
                {
                    throw new InvalidOperationException("OwnerAuthority is set on the server");
                }

                if (value == ownerAuthority)
                {
                    return;
                }

                if (record?.Server != null)
                {
                    record.Server.SetOwnerAuthority(record, behaviour.TransformSlot, value);
                    return;
                }

                ownerAuthority = value;
            }
        }

        public int InterpolationTicks
        {
            get => interpolationTicks;
            set
            {
                if (value < 0)
                {
                    throw new ArgumentOutOfRangeException(nameof(value), value, "InterpolationTicks cannot be negative");
                }

                interpolationTicks = value;
            }
        }

        public int OwnerInterpolationTicks
        {
            get => ownerInterpolationTicks;
            set
            {
                if (value < 0)
                {
                    throw new ArgumentOutOfRangeException(nameof(value), value, "OwnerInterpolationTicks cannot be negative");
                }

                ownerInterpolationTicks = value;
            }
        }

        public OwnerSampleFilter OwnerSampleFilter { get; set; }

        public bool IsOwnerSending => OwnerSending;

        internal bool SettlePending { get; set; }

        internal bool SettleToOwner { get; set; }

        internal bool OwnerDriven { get; set; }

        internal bool AuthorityPending { get; set; }

        internal byte UpstreamGeneration { get; set; }

        internal bool AwaitingBreak { get; set; }

        internal bool HasAccepted { get; set; }

        internal TransformSample Accepted { get; set; }

        internal OwnerTransformBuffer Buffer { get; } = new OwnerTransformBuffer();

        internal bool HasWritten { get; set; }

        internal TransformSample Written { get; set; }

        internal List<PhysicsBody> KinematicBodies { get; } = new List<PhysicsBody>();

        internal List<BodyKind> KinematicKinds { get; } = new List<BodyKind>();

        internal List<PhysicsBody2D> KinematicBodies2D { get; } = new List<PhysicsBody2D>();

        internal List<BodyKind> KinematicKinds2D { get; } = new List<BodyKind>();

        internal bool OwnerSending { get; set; }

        internal byte OwnerGeneration { get; set; }

        internal bool OwnerSettlePending { get; set; }

        internal bool HasDownstream { get; set; }

        internal byte DownstreamGeneration { get; set; }

        internal bool HasDownstreamPosition { get; set; }

        internal uint DownstreamPositionTick { get; set; }

        internal byte DownstreamPositionGeneration { get; set; }

        internal Vector3 DownstreamPosition { get; set; }

        internal bool Moving => moving;

        internal byte SelectedMask =>
            (byte)((Settings.SyncPosition ? SpawnTransform.PositionBit : 0)
                | (Settings.SyncRotation ? SpawnTransform.RotationBit : 0)
                | (Settings.SyncScale ? SpawnTransform.ScaleBit : 0));

        public void Teleport()
        {
            if (behaviour == null)
            {
                return;
            }

            if (behaviour.SpawnedOnServer)
            {
                if (OwnerDriven)
                {
                    AwaitingBreak = true;
                    Buffer.Reset();
                    HasAccepted = false;
                }

                NextGeneration(true);
                return;
            }

            if (OwnerSending)
            {
                OwnerGeneration++;
                OwnerSettlePending = true;
            }
        }

        internal void NextGeneration(bool toOwner)
        {
            Generation++;
            SettlePending = true;
            SettleToOwner |= toOwner;
            behaviour.TransformSlot?.Signal();
        }

        internal void SetOwnerAuthority(bool value) => ownerAuthority = value;

        internal void StopOwnerStream()
        {
            OwnerDriven = false;
            AuthorityPending = false;
            AwaitingBreak = false;
            HasAccepted = false;
            HasWritten = false;
            Buffer.Reset();
        }

        internal void StopSending()
        {
            OwnerSending = false;
            OwnerSettlePending = false;
        }

        internal void Bind(EntityBehaviour owner)
        {
            if (behaviour != null && behaviour != owner)
            {
                throw new InvalidOperationException("this TransformSync already belongs to another behaviour");
            }

            behaviour = owner;
        }

        internal void CaptureSpawn(in Vector3 localPosition, in Quaternion localRotation, in Vector3 localScale)
        {
            MarkSettled(localPosition, localRotation, localScale);
            SettlePending = true;
            SettleToOwner = true;
        }

        internal void MarkSettled(in Vector3 localPosition, in Quaternion localRotation, in Vector3 localScale)
        {
            sentPosition = sampledPosition = localPosition;
            sentRotation = sampledRotation = localRotation;
            sentScale = sampledScale = localScale;
            moving = false;
            heldPositionAxes = 0;
        }

        internal TransformSend Sample(uint tick, in Vector3 localPosition, in Quaternion localRotation, in Vector3 localScale, out byte mask, out byte positionAxes)
        {
            TransformSyncSettings settings = Settings;
            bool changed = (settings.SyncPosition && !Same(localPosition, sampledPosition))
                || (settings.SyncRotation && !Same(localRotation, sampledRotation))
                || (settings.SyncScale && !Same(localScale, sampledScale));
            sampledPosition = localPosition;
            sampledRotation = localRotation;
            sampledScale = localScale;
            mask = 0;
            positionAxes = 0;
            if (changed)
            {
                moving = true;
                if (settings.SyncPosition && Distance(localPosition, sentPosition) > settings.PositionThreshold)
                {
                    positionAxes = SendPositionAxes(tick, localPosition);
                    if (positionAxes != 0)
                    {
                        mask |= SpawnTransform.PositionBit;
                    }
                }

                if (settings.SyncRotation && Angle(localRotation, sentRotation) > settings.RotationThreshold)
                {
                    mask |= SpawnTransform.RotationBit;
                    sentRotation = localRotation;
                }

                if (settings.SyncScale && Distance(localScale, sentScale) > settings.ScaleThreshold)
                {
                    mask |= SpawnTransform.ScaleBit;
                    sentScale = localScale;
                }

                return mask == 0 ? TransformSend.None : TransformSend.Update;
            }

            if (!moving)
            {
                return TransformSend.None;
            }

            MarkSettled(localPosition, localRotation, localScale);
            mask = SelectedMask;
            positionAxes = TransformItems.AllAxes;
            return TransformSend.Settle;
        }

        private byte SendPositionAxes(uint tick, in Vector3 localPosition)
        {
            byte changedAxes = 0;
            if (!TransformItems.SameOnWire(localPosition.X, sentPosition.X))
            {
                changedAxes |= 1;
                changedTickX = tick;
            }

            if (!TransformItems.SameOnWire(localPosition.Y, sentPosition.Y))
            {
                changedAxes |= 2;
                changedTickY = tick;
            }

            if (!TransformItems.SameOnWire(localPosition.Z, sentPosition.Z))
            {
                changedAxes |= 4;
                changedTickZ = tick;
            }

            if (changedAxes == 0)
            {
                return 0;
            }

            heldPositionAxes |= changedAxes;
            byte axes = changedAxes;
            axes |= Held(1, changedTickX, tick);
            axes |= Held(2, changedTickY, tick);
            axes |= Held(4, changedTickZ, tick);
            sentPosition = TransformItems.WithAxes(axes, localPosition, sentPosition);
            return axes;
        }

        private byte Held(byte axis, uint changedTick, uint tick)
        {
            if ((heldPositionAxes & axis) == 0)
            {
                return 0;
            }

            if (unchecked(tick - changedTick) <= PositionHoldTicks)
            {
                return axis;
            }

            heldPositionAxes &= (byte)~axis;
            return 0;
        }

        internal static float Distance(in Vector3 a, in Vector3 b)
        {
            float x = a.X - b.X;
            float y = a.Y - b.Y;
            float z = a.Z - b.Z;
            return (float)Math.Sqrt((x * x) + (y * y) + (z * z));
        }

        internal static float Angle(in Quaternion a, in Quaternion b)
        {
            float dot = Math.Min(Math.Abs((a.X * b.X) + (a.Y * b.Y) + (a.Z * b.Z) + (a.W * b.W)), 1f);
            return dot > SameRotationDot ? 0f : (float)Math.Acos(dot) * 2f * RadiansToDegrees;
        }

        private static bool Same(in Vector3 a, in Vector3 b) =>
            a.X.Equals(b.X) && a.Y.Equals(b.Y) && a.Z.Equals(b.Z);

        private static bool Same(in Quaternion a, in Quaternion b) =>
            a.X.Equals(b.X) && a.Y.Equals(b.Y) && a.Z.Equals(b.Z) && a.W.Equals(b.W);
    }
}
