using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using Fomoxa.Net;
using Fomoxa.Networking;
using Fomoxa.Networking.Messaging;
using Fomoxa.Networking.Objects;
using Fomoxa.Networking.Prediction;
using Fomoxa.Networking.Timing;

namespace BundleFixture
{
    public static class TestObjects
    {
        public const uint GreetingId = 0x2000_0001;

        public static uint LocalPeerId => LocalPeerNetAdapter.Instance.MessageId;

        public static uint SpawnId => ObjectSpawnNetAdapter.Instance.MessageId;

        public static uint SceneSpawnId => ObjectSceneSpawnNetAdapter.Instance.MessageId;

        public static uint DespawnId => ObjectDespawnNetAdapter.Instance.MessageId;

        public static uint OwnerChangeId => ObjectOwnerChangeNetAdapter.Instance.MessageId;

        public static uint SceneMoveId => ObjectSceneMoveNetAdapter.Instance.MessageId;

        public static uint ParentChangeId => ObjectParentChangeNetAdapter.Instance.MessageId;

        public static uint NestedSpawnId => ObjectNestedSpawnNetAdapter.Instance.MessageId;

        public static uint IdGrantId => ObjectIdGrantNetAdapter.Instance.MessageId;

        public static uint OwnershipRequestId => OwnershipRequestNetAdapter.Instance.MessageId;

        public static uint OwnershipAnswerId => OwnershipAnswerNetAdapter.Instance.MessageId;

        public static uint StateDeltaId => StateDeltaNetAdapter.Instance.MessageId;

        public static uint StateResyncId => StateResyncNetAdapter.Instance.MessageId;

        public static uint TransformFrameId => TransformFrameNetAdapter.Instance.MessageId;

        public static uint TransformSettleId => TransformSettleNetAdapter.Instance.MessageId;

        public static uint TransformAuthorityId => TransformAuthorityNetAdapter.Instance.MessageId;

        public static uint AnimatorStateId => AnimatorStateNetAdapter.Instance.MessageId;

        public static uint AnimatorAuthorityId => AnimatorAuthorityNetAdapter.Instance.MessageId;

        public static uint SceneLoadId => SceneLoadNetAdapter.Instance.MessageId;

        public static uint SceneUnloadId => SceneUnloadNetAdapter.Instance.MessageId;

        public static uint SceneLoadedId => SceneLoadedNetAdapter.Instance.MessageId;

        public static uint TickPingId => TickPingNetAdapter.Instance.MessageId;

        public static uint TickPongId => TickPongNetAdapter.Instance.MessageId;

        public static uint InputFramesId => InputFramesNetAdapter.Instance.MessageId;

        public static uint ReconcileStateId => ReconcileStateNetAdapter.Instance.MessageId;

        public static uint CollectionChangesId => CollectionChangesNetAdapter.Instance.MessageId;

        public static uint CollectionContentId => CollectionContentNetAdapter.Instance.MessageId;

        public static uint CollectionResyncId => CollectionResyncNetAdapter.Instance.MessageId;

        public static Schema Schema() => SchemaWith(new MessageSchema(GreetingId, 0xF00D, new ulong[] { 0xF00D }));

        public static Schema SchemaWith(params MessageSchema[] messages)
        {
            var all = new List<MessageSchema>(messages)
            {
                new MessageSchema(Handshake.LocalPeerNetMessageId, Handshake.LocalPeerNetFingerprint, Handshake.LocalPeerNetPrefixes),
                new MessageSchema(Handshake.ObjectSpawnNetMessageId, Handshake.ObjectSpawnNetFingerprint, Handshake.ObjectSpawnNetPrefixes),
                new MessageSchema(Handshake.ObjectSceneSpawnNetMessageId, Handshake.ObjectSceneSpawnNetFingerprint, Handshake.ObjectSceneSpawnNetPrefixes),
                new MessageSchema(Handshake.ObjectDespawnNetMessageId, Handshake.ObjectDespawnNetFingerprint, Handshake.ObjectDespawnNetPrefixes),
                new MessageSchema(Handshake.ObjectOwnerChangeNetMessageId, Handshake.ObjectOwnerChangeNetFingerprint, Handshake.ObjectOwnerChangeNetPrefixes),
                new MessageSchema(Handshake.ObjectSceneMoveNetMessageId, Handshake.ObjectSceneMoveNetFingerprint, Handshake.ObjectSceneMoveNetPrefixes),
                new MessageSchema(Handshake.ObjectParentChangeNetMessageId, Handshake.ObjectParentChangeNetFingerprint, Handshake.ObjectParentChangeNetPrefixes),
                new MessageSchema(Handshake.ObjectNestedSpawnNetMessageId, Handshake.ObjectNestedSpawnNetFingerprint, Handshake.ObjectNestedSpawnNetPrefixes),
                new MessageSchema(Handshake.ObjectIdGrantNetMessageId, Handshake.ObjectIdGrantNetFingerprint, Handshake.ObjectIdGrantNetPrefixes),
                new MessageSchema(Handshake.OwnershipRequestNetMessageId, Handshake.OwnershipRequestNetFingerprint, Handshake.OwnershipRequestNetPrefixes),
                new MessageSchema(Handshake.OwnershipAnswerNetMessageId, Handshake.OwnershipAnswerNetFingerprint, Handshake.OwnershipAnswerNetPrefixes),
                new MessageSchema(Handshake.StateDeltaNetMessageId, Handshake.StateDeltaNetFingerprint, Handshake.StateDeltaNetPrefixes),
                new MessageSchema(Handshake.StateResyncNetMessageId, Handshake.StateResyncNetFingerprint, Handshake.StateResyncNetPrefixes),
                new MessageSchema(Handshake.TransformFrameNetMessageId, Handshake.TransformFrameNetFingerprint, Handshake.TransformFrameNetPrefixes),
                new MessageSchema(Handshake.ObjectFrameNetMessageId, Handshake.ObjectFrameNetFingerprint, Handshake.ObjectFrameNetPrefixes),
                new MessageSchema(Handshake.TransformSettleNetMessageId, Handshake.TransformSettleNetFingerprint, Handshake.TransformSettleNetPrefixes),
                new MessageSchema(Handshake.TransformAuthorityNetMessageId, Handshake.TransformAuthorityNetFingerprint, Handshake.TransformAuthorityNetPrefixes),
                new MessageSchema(Handshake.AnimatorStateNetMessageId, Handshake.AnimatorStateNetFingerprint, Handshake.AnimatorStateNetPrefixes),
                new MessageSchema(Handshake.AnimatorAuthorityNetMessageId, Handshake.AnimatorAuthorityNetFingerprint, Handshake.AnimatorAuthorityNetPrefixes),
                new MessageSchema(Handshake.SceneLoadNetMessageId, Handshake.SceneLoadNetFingerprint, Handshake.SceneLoadNetPrefixes),
                new MessageSchema(Handshake.SceneUnloadNetMessageId, Handshake.SceneUnloadNetFingerprint, Handshake.SceneUnloadNetPrefixes),
                new MessageSchema(Handshake.SceneLoadedNetMessageId, Handshake.SceneLoadedNetFingerprint, Handshake.SceneLoadedNetPrefixes),
                new MessageSchema(Handshake.TickPingNetMessageId, Handshake.TickPingNetFingerprint, Handshake.TickPingNetPrefixes),
                new MessageSchema(Handshake.TickPongNetMessageId, Handshake.TickPongNetFingerprint, Handshake.TickPongNetPrefixes),
                new MessageSchema(Handshake.InputFramesNetMessageId, Handshake.InputFramesNetFingerprint, Handshake.InputFramesNetPrefixes),
                new MessageSchema(Handshake.ReconcileStateNetMessageId, Handshake.ReconcileStateNetFingerprint, Handshake.ReconcileStateNetPrefixes),
                new MessageSchema(Handshake.PeerLeaveNetMessageId, Handshake.PeerLeaveNetFingerprint, Handshake.PeerLeaveNetPrefixes),
                new MessageSchema(Handshake.FragmentStartNetMessageId, Handshake.FragmentStartNetFingerprint, Handshake.FragmentStartNetPrefixes),
                new MessageSchema(Handshake.FragmentPartNetMessageId, Handshake.FragmentPartNetFingerprint, Handshake.FragmentPartNetPrefixes),
                new MessageSchema(Handshake.SessionCloseNetMessageId, Handshake.SessionCloseNetFingerprint, Handshake.SessionCloseNetPrefixes),
                new MessageSchema(Handshake.PeerTransferNetMessageId, Handshake.PeerTransferNetFingerprint, Handshake.PeerTransferNetPrefixes),
                new MessageSchema(Handshake.TransferTicketNetMessageId, Handshake.TransferTicketNetFingerprint, Handshake.TransferTicketNetPrefixes),
                new MessageSchema(Handshake.SceneFileNetMessageId, Handshake.SceneFileNetFingerprint, Handshake.SceneFileNetPrefixes),
                new MessageSchema(Handshake.CollectionChangesNetMessageId, Handshake.CollectionChangesNetFingerprint, Handshake.CollectionChangesNetPrefixes),
                new MessageSchema(Handshake.CollectionContentNetMessageId, Handshake.CollectionContentNetFingerprint, Handshake.CollectionContentNetPrefixes),
                new MessageSchema(Handshake.CollectionContentsNetMessageId, Handshake.CollectionContentsNetFingerprint, Handshake.CollectionContentsNetPrefixes),
                new MessageSchema(Handshake.CollectionResyncNetMessageId, Handshake.CollectionResyncNetFingerprint, Handshake.CollectionResyncNetPrefixes),
                new MessageSchema(Handshake.BoolValueNetMessageId, Handshake.BoolValueNetFingerprint, Handshake.BoolValueNetPrefixes),
                new MessageSchema(Handshake.I8ValueNetMessageId, Handshake.I8ValueNetFingerprint, Handshake.I8ValueNetPrefixes),
                new MessageSchema(Handshake.U8ValueNetMessageId, Handshake.U8ValueNetFingerprint, Handshake.U8ValueNetPrefixes),
                new MessageSchema(Handshake.I16ValueNetMessageId, Handshake.I16ValueNetFingerprint, Handshake.I16ValueNetPrefixes),
                new MessageSchema(Handshake.U16ValueNetMessageId, Handshake.U16ValueNetFingerprint, Handshake.U16ValueNetPrefixes),
                new MessageSchema(Handshake.I32ValueNetMessageId, Handshake.I32ValueNetFingerprint, Handshake.I32ValueNetPrefixes),
                new MessageSchema(Handshake.U32ValueNetMessageId, Handshake.U32ValueNetFingerprint, Handshake.U32ValueNetPrefixes),
                new MessageSchema(Handshake.I64ValueNetMessageId, Handshake.I64ValueNetFingerprint, Handshake.I64ValueNetPrefixes),
                new MessageSchema(Handshake.U64ValueNetMessageId, Handshake.U64ValueNetFingerprint, Handshake.U64ValueNetPrefixes),
                new MessageSchema(Handshake.F32ValueNetMessageId, Handshake.F32ValueNetFingerprint, Handshake.F32ValueNetPrefixes),
                new MessageSchema(Handshake.F64ValueNetMessageId, Handshake.F64ValueNetFingerprint, Handshake.F64ValueNetPrefixes),
                new MessageSchema(Handshake.StringValueNetMessageId, Handshake.StringValueNetFingerprint, Handshake.StringValueNetPrefixes),
            };
            return new Schema(0xCAFE, all.ToArray());
        }

        public static FomoxaRegistry Registry(params MessageSchema[] messages)
        {
            var registry = new FomoxaRegistry();
            registry.SetSchema(SchemaWith(messages));
            registry.SetCodec(MessageBundleNetAdapter.Instance);
            registry.SetCodec(ReliableAckNetAdapter.Instance);
            registry.SetCodec(LocalPeerNetAdapter.Instance);
            registry.SetCodec(ObjectSpawnNetAdapter.Instance);
            registry.SetCodec(ObjectSceneSpawnNetAdapter.Instance);
            registry.SetCodec(ObjectDespawnNetAdapter.Instance);
            registry.SetCodec(ObjectOwnerChangeNetAdapter.Instance);
            registry.SetCodec(ObjectSceneMoveNetAdapter.Instance);
            registry.SetCodec(ObjectParentChangeNetAdapter.Instance);
            registry.SetCodec(ObjectNestedSpawnNetAdapter.Instance);
            registry.SetCodec(ObjectIdGrantNetAdapter.Instance);
            registry.SetCodec(OwnershipRequestNetAdapter.Instance);
            registry.SetCodec(OwnershipAnswerNetAdapter.Instance);
            registry.SetCodec(StateDeltaNetAdapter.Instance);
            registry.SetCodec(StateResyncNetAdapter.Instance);
            registry.SetCodec(TransformFrameNetAdapter.Instance);
            registry.SetCodec(ObjectFrameNetAdapter.Instance);
            registry.SetCodec(ReliableObjectFrameNetAdapter.Instance);
            registry.SetCodec(TransformSettleNetAdapter.Instance);
            registry.SetCodec(TransformAuthorityNetAdapter.Instance);
            registry.SetCodec(AnimatorStateNetAdapter.Instance);
            registry.SetCodec(AnimatorAuthorityNetAdapter.Instance);
            registry.SetCodec(SceneLoadNetAdapter.Instance);
            registry.SetCodec(SceneUnloadNetAdapter.Instance);
            registry.SetCodec(SceneLoadedNetAdapter.Instance);
            registry.SetCodec(TickPingNetAdapter.Instance);
            registry.SetCodec(TickPongNetAdapter.Instance);
            registry.SetCodec(InputFramesNetAdapter.Instance);
            registry.SetCodec(ReconcileStateNetAdapter.Instance);
            registry.SetCodec(PeerLeaveNetAdapter.Instance);
            registry.SetCodec(FragmentStartNetAdapter.Instance);
            registry.SetCodec(FragmentPartNetAdapter.Instance);
            registry.SetCodec(SessionCloseNetAdapter.Instance);
            registry.SetCodec(PeerTransferNetAdapter.Instance);
            registry.SetCodec(TransferTicketNetAdapter.Instance);
            registry.SetCodec(ConnectTokenNetAdapter.Instance);
            registry.SetCodec(ConnectTokenSecretNetAdapter.Instance);
            registry.SetCodec(ConnectionGrantNetAdapter.Instance);
            registry.SetCodec(SceneFileNetAdapter.Instance);
            registry.SetCodec(CollectionChangesNetAdapter.Instance);
            registry.SetCodec(CollectionContentNetAdapter.Instance);
            registry.SetCodec(CollectionContentsNetAdapter.Instance);
            registry.SetCodec(CollectionResyncNetAdapter.Instance);
            registry.SetCodec(BoolValueNetAdapter.Instance);
            registry.SetCodec(I8ValueNetAdapter.Instance);
            registry.SetCodec(U8ValueNetAdapter.Instance);
            registry.SetCodec(I16ValueNetAdapter.Instance);
            registry.SetCodec(U16ValueNetAdapter.Instance);
            registry.SetCodec(I32ValueNetAdapter.Instance);
            registry.SetCodec(U32ValueNetAdapter.Instance);
            registry.SetCodec(I64ValueNetAdapter.Instance);
            registry.SetCodec(U64ValueNetAdapter.Instance);
            registry.SetCodec(F32ValueNetAdapter.Instance);
            registry.SetCodec(F64ValueNetAdapter.Instance);
            registry.SetCodec(StringValueNetAdapter.Instance);
            registry.Channels.Set(LocalPeerId, Channel.ReliableOrdered);
            registry.Channels.Set(TestBundles.FragmentStartId, Channel.ReliableOrdered);
            registry.Channels.Set(TestBundles.FragmentPartId, Channel.ReliableOrdered);
            registry.Channels.Set(TestBundles.CloseId, Channel.ReliableOrdered);
            registry.Channels.Set(TestBundles.TransferId, Channel.ReliableOrdered);
            registry.Channels.Set(TestBundles.ReliableObjectFrameId, Channel.ReliableOrdered);
            registry.Channels.Set(SpawnId, Channel.ReliableOrdered);
            registry.Channels.Set(SceneSpawnId, Channel.ReliableOrdered);
            registry.Channels.Set(DespawnId, Channel.ReliableOrdered);
            registry.Channels.Set(OwnerChangeId, Channel.ReliableOrdered);
            registry.Channels.Set(SceneMoveId, Channel.ReliableOrdered);
            registry.Channels.Set(ParentChangeId, Channel.ReliableOrdered);
            registry.Channels.Set(NestedSpawnId, Channel.ReliableOrdered);
            registry.Channels.Set(IdGrantId, Channel.ReliableOrdered);
            registry.Channels.Set(OwnershipRequestId, Channel.ReliableOrdered);
            registry.Channels.Set(OwnershipAnswerId, Channel.ReliableOrdered);
            registry.Channels.Set(StateDeltaId, Channel.ReliableOrdered);
            registry.Channels.Set(StateResyncId, Channel.ReliableOrdered);
            registry.Channels.Set(TransformSettleId, Channel.ReliableOrdered);
            registry.Channels.Set(TransformAuthorityId, Channel.ReliableOrdered);
            registry.Channels.Set(AnimatorStateId, Channel.ReliableOrdered);
            registry.Channels.Set(AnimatorAuthorityId, Channel.ReliableOrdered);
            registry.Channels.Set(SceneLoadId, Channel.ReliableOrdered);
            registry.Channels.Set(SceneUnloadId, Channel.ReliableOrdered);
            registry.Channels.Set(SceneLoadedId, Channel.ReliableOrdered);
            registry.Channels.Set(CollectionChangesId, Channel.ReliableOrdered);
            registry.Channels.Set(CollectionContentId, Channel.ReliableOrdered);
            registry.Channels.Set(CollectionResyncId, Channel.ReliableOrdered);
            return registry;
        }

        public static MessageChannels Channels()
        {
            var channels = new MessageChannels();
            channels.Set(LocalPeerId, Channel.ReliableOrdered);
            channels.Set(SpawnId, Channel.ReliableOrdered);
            channels.Set(SceneSpawnId, Channel.ReliableOrdered);
            channels.Set(DespawnId, Channel.ReliableOrdered);
            channels.Set(OwnerChangeId, Channel.ReliableOrdered);
            channels.Set(SceneMoveId, Channel.ReliableOrdered);
            channels.Set(ParentChangeId, Channel.ReliableOrdered);
            channels.Set(NestedSpawnId, Channel.ReliableOrdered);
            channels.Set(IdGrantId, Channel.ReliableOrdered);
            channels.Set(OwnershipRequestId, Channel.ReliableOrdered);
            channels.Set(OwnershipAnswerId, Channel.ReliableOrdered);
            channels.Set(StateDeltaId, Channel.ReliableOrdered);
            channels.Set(StateResyncId, Channel.ReliableOrdered);
            channels.Set(TransformSettleId, Channel.ReliableOrdered);
            channels.Set(TransformAuthorityId, Channel.ReliableOrdered);
            channels.Set(AnimatorStateId, Channel.ReliableOrdered);
            channels.Set(AnimatorAuthorityId, Channel.ReliableOrdered);
            channels.Set(SceneLoadId, Channel.ReliableOrdered);
            channels.Set(SceneUnloadId, Channel.ReliableOrdered);
            channels.Set(SceneLoadedId, Channel.ReliableOrdered);
            channels.Set(CollectionChangesId, Channel.ReliableOrdered);
            channels.Set(CollectionContentId, Channel.ReliableOrdered);
            channels.Set(CollectionResyncId, Channel.ReliableOrdered);
            return channels;
        }

        internal static ObjectProtocol Protocol(MessageChannels channels) =>
            new ObjectProtocol(
                LocalPeerNetAdapter.Instance,
                ObjectSpawnNetAdapter.Instance,
                ObjectSceneSpawnNetAdapter.Instance,
                ObjectDespawnNetAdapter.Instance,
                ObjectOwnerChangeNetAdapter.Instance,
                ObjectSceneMoveNetAdapter.Instance,
                ObjectParentChangeNetAdapter.Instance,
                ObjectNestedSpawnNetAdapter.Instance,
                ObjectIdGrantNetAdapter.Instance,
                OwnershipRequestNetAdapter.Instance,
                OwnershipAnswerNetAdapter.Instance,
                channels);

        internal static StateProtocol StateProtocol(MessageChannels channels) =>
            new StateProtocol(StateDeltaNetAdapter.Instance, StateResyncNetAdapter.Instance, AnimatorStateNetAdapter.Instance, AnimatorAuthorityNetAdapter.Instance, CollectionProtocol.From(Registry()), channels);

        internal static SceneProtocol SceneProtocol(MessageChannels channels) =>
            new SceneProtocol(SceneLoadNetAdapter.Instance, SceneUnloadNetAdapter.Instance, SceneLoadedNetAdapter.Instance, channels);

        internal static TransformProtocol TransformProtocol(MessageChannels channels) =>
            new TransformProtocol(TransformFrameNetAdapter.Instance, TransformSettleNetAdapter.Instance, TransformAuthorityNetAdapter.Instance, channels);

        internal static ClockProtocol ClockProtocol() =>
            new ClockProtocol(TickPingNetAdapter.Instance, TickPongNetAdapter.Instance);

        internal static InputProtocol InputProtocol() =>
            new InputProtocol(InputFramesNetAdapter.Instance, ReconcileStateNetAdapter.Instance);

        public static byte[] Spawn(uint objectId, uint prefabId, ulong ownerId, byte mask = 0, params float[] values)
        {
            var spawn = new ObjectSpawn { ObjectId = objectId, PrefabId = prefabId, OwnerId = ownerId, Mask = mask };
            spawn.Values.AddRange(values);
            return ObjectSpawnNetAdapter.Instance.Encode(spawn).ToArray();
        }

        public static byte[] ChildSpawn(uint objectId, uint prefabId, uint parentId) =>
            ObjectSpawnNetAdapter.Instance.Encode(new ObjectSpawn { ObjectId = objectId, PrefabId = prefabId, ParentId = parentId }).ToArray();

        public static byte[] SceneSpawn(uint objectId, ulong sceneObjectId, uint fingerprint, ulong ownerId, byte mask = 0, params float[] values)
        {
            var spawn = new ObjectSceneSpawn { ObjectId = objectId, SceneObjectId = sceneObjectId, Fingerprint = fingerprint, OwnerId = ownerId, Mask = mask };
            spawn.Values.AddRange(values);
            return ObjectSceneSpawnNetAdapter.Instance.Encode(spawn).ToArray();
        }

        public static byte[] Despawn(uint objectId) =>
            ObjectDespawnNetAdapter.Instance.Encode(new ObjectDespawn { ObjectId = objectId }).ToArray();

        public static byte[] OwnerChange(uint objectId, ulong ownerId) =>
            ObjectOwnerChangeNetAdapter.Instance.Encode(new ObjectOwnerChange { ObjectId = objectId, OwnerId = ownerId }).ToArray();

        public static byte[] SceneMove(uint objectId, uint scene, uint tick) =>
            ObjectSceneMoveNetAdapter.Instance.Encode(new ObjectSceneMove { ObjectId = objectId, Scene = scene, Tick = tick }).ToArray();

        public static byte[] NestedSpawn(uint objectId, uint parentId, ushort index) =>
            ObjectNestedSpawnNetAdapter.Instance.Encode(new ObjectNestedSpawn { ObjectId = objectId, ParentId = parentId, Index = index }).ToArray();

        public static byte[] ParentChange(uint objectId, uint parentId, uint tick) =>
            ObjectParentChangeNetAdapter.Instance.Encode(new ObjectParentChange { ObjectId = objectId, ParentId = parentId, Tick = tick }).ToArray();

        public static byte[] TransformFrame(uint tick, uint objectId, byte behaviourIndex, byte generation, float x, float y, float z) =>
            TransformFrame(tick, PositionItem(objectId, behaviourIndex, generation, x, y, z));

        public static byte[] TransformFrame(uint tick, byte[] data) =>
            TransformFrameNetAdapter.Instance.Encode(new TransformFrame { Tick = tick, Items = data }).ToArray();

        public static byte[] PositionItem(uint objectId, byte behaviourIndex, byte generation, float x, float y, float z)
        {
            int optional = (behaviourIndex != 0 ? 1 : 0) + (generation != 0 ? 1 : 0);
            var item = new byte[13 + optional];
            BinaryPrimitives.WriteUInt32LittleEndian(item.AsSpan(1), objectId);
            item[5] = (byte)(SpawnTransform.PositionBit | (behaviourIndex != 0 ? 0x08 : 0) | (generation != 0 ? 0x10 : 0));
            int length = 6;
            if (behaviourIndex != 0)
            {
                item[length++] = behaviourIndex;
            }

            if (generation != 0)
            {
                item[length++] = generation;
            }

            item[length++] = 0x07;
            BinaryPrimitives.WriteInt16LittleEndian(item.AsSpan(length), checked((short)Math.Round(x * 100.0)));
            BinaryPrimitives.WriteInt16LittleEndian(item.AsSpan(length + 2), checked((short)Math.Round(y * 100.0)));
            BinaryPrimitives.WriteInt16LittleEndian(item.AsSpan(length + 4), checked((short)Math.Round(z * 100.0)));
            return item;
        }
    }
}
