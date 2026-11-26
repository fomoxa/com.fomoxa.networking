using System;
using System.Collections.Generic;
using Fomoxa.Net;
using Fomoxa.Networking.Messaging;
using NUnit.Framework;

namespace Fomoxa.Networking.Tests
{
    public sealed class MessageDispatcherTest
    {
        private const uint DeclaredId = 0x1000_0001;
        private const uint UndeclaredId = 0x1000_0002;
        private const uint ObjectCallId = 0x1000_0003;

        private static Schema SchemaWithOneMessage() =>
            new Schema(0xAAAA, new[]
            {
                new MessageSchema(DeclaredId, 0xBBBB, new ulong[] { 0xBBBB }),
                new MessageSchema(ObjectCallId, 0xCCCC, new ulong[] { 0xCCCC }),
            });

        private sealed class Count
        {
            public byte Value { get; set; }
        }

        private sealed class CountCodec : IMessageCodec<Count>
        {
            public CountCodec(uint messageId)
            {
                MessageId = messageId;
            }

            public uint MessageId { get; }

            public int Decodes { get; private set; }

            public ReadOnlyMemory<byte> Encode(Count value) => new[] { value.Value };

            public void Decode(ReadOnlyMemory<byte> payload, ref Count value)
            {
                Decodes++;
                value.Value = payload.Span[0];
            }
        }

        private static byte[] ObjectData(uint objectId, byte behaviourIndex, params byte[] body)
        {
            var data = new byte[ObjectHeader.UnreliableLength + body.Length];
            ObjectHeader.WriteUnreliable(data, objectId, behaviourIndex);
            body.CopyTo(data, ObjectHeader.UnreliableLength);
            return data;
        }

        [Test]
        public void RegisteredHandlerReceivesPeerAndPayload()
        {
            var dispatcher = new MessageDispatcher(SchemaWithOneMessage());
            ulong seenPeer = 0;
            byte[] seenPayload = null;
            dispatcher.Register(DeclaredId, (peerId, payload) =>
            {
                seenPeer = peerId;
                seenPayload = payload.ToArray();
            });

            Assert.IsTrue(dispatcher.Dispatch(7, DeclaredId, new byte[] { 1, 2 }));
            Assert.AreEqual(7, seenPeer);
            Assert.AreEqual(new byte[] { 1, 2 }, seenPayload);
        }

        [Test]
        public void MessageWithoutHandlerIsNotDispatched()
        {
            var dispatcher = new MessageDispatcher(SchemaWithOneMessage());

            Assert.IsFalse(dispatcher.Dispatch(1, DeclaredId, ReadOnlyMemory<byte>.Empty));
        }

        [Test]
        public void SecondHandlerForTheSameIdIsRejected()
        {
            var dispatcher = new MessageDispatcher(SchemaWithOneMessage());
            dispatcher.Register(DeclaredId, (peerId, payload) => { });

            Assert.Throws<HandlerRegistrationException>(() => dispatcher.Register(DeclaredId, (peerId, payload) => { }));
        }

        [Test]
        public void ObjectHeaderIsTheObjectIdLittleEndianThenTheBehaviourIndex()
        {
            var header = new byte[ObjectHeader.UnreliableLength];

            ObjectHeader.WriteUnreliable(header, 0x0102_0304, 7);

            Assert.AreEqual(new byte[] { 0x04, 0x03, 0x02, 0x01, 7 }, header);
        }

        [Test]
        public void ObjectHandlerReceivesTheObjectIdTheBehaviourIndexAndTheBodyAfterTheHeader()
        {
            var dispatcher = new MessageDispatcher(SchemaWithOneMessage());
            ulong seenPeer = 0;
            uint seenObject = 0;
            byte seenBehaviour = 0;
            byte[] seenBody = null;
            dispatcher.RegisterObject(ObjectCallId, (peerId, objectId, behaviourIndex, body) =>
            {
                seenPeer = peerId;
                seenObject = objectId;
                seenBehaviour = behaviourIndex;
                seenBody = body.ToArray();
            });

            Assert.IsTrue(dispatcher.Dispatch(3, ObjectCallId, ObjectData(0xABCD_0001, 2, 9, 8)));
            Assert.AreEqual(3ul, seenPeer);
            Assert.AreEqual(0xABCD_0001u, seenObject);
            Assert.AreEqual(2, seenBehaviour);
            Assert.AreEqual(new byte[] { 9, 8 }, seenBody);
            Assert.IsTrue(dispatcher.IsObjectMessage(ObjectCallId));
            Assert.IsFalse(dispatcher.IsObjectMessage(DeclaredId));
        }

        [Test]
        public void OneIdIsEitherAPlainMessageOrAnObjectMessage()
        {
            var plainFirst = new MessageDispatcher(SchemaWithOneMessage());
            plainFirst.Register(DeclaredId, (peerId, payload) => { });
            var objectFirst = new MessageDispatcher(SchemaWithOneMessage());
            objectFirst.RegisterObject(DeclaredId, (peerId, objectId, behaviourIndex, body) => { });

            Assert.Throws<HandlerRegistrationException>(() => plainFirst.RegisterObject(DeclaredId, (peerId, objectId, behaviourIndex, body) => { }));
            Assert.Throws<HandlerRegistrationException>(() => objectFirst.Register(DeclaredId, (peerId, payload) => { }));
            Assert.Throws<HandlerRegistrationException>(() => objectFirst.RegisterObject(DeclaredId, (peerId, objectId, behaviourIndex, body) => { }));
        }

        [Test]
        public void AnAuthenticationIdIsNeitherAPlainMessageNorAnObjectMessage()
        {
            var authenticationFirst = new MessageDispatcher(SchemaWithOneMessage());
            authenticationFirst.RegisterAuthentication(DeclaredId, (peerId, payload) => { });
            var plainFirst = new MessageDispatcher(SchemaWithOneMessage());
            plainFirst.Register(DeclaredId, (peerId, payload) => { });
            var objectFirst = new MessageDispatcher(SchemaWithOneMessage());
            objectFirst.RegisterObject(DeclaredId, (peerId, objectId, behaviourIndex, body) => { });

            Assert.Throws<HandlerRegistrationException>(() => authenticationFirst.Register(DeclaredId, (peerId, payload) => { }));
            Assert.Throws<HandlerRegistrationException>(() => authenticationFirst.RegisterObject(DeclaredId, (peerId, objectId, behaviourIndex, body) => { }));
            Assert.Throws<HandlerRegistrationException>(() => authenticationFirst.RegisterAuthentication(DeclaredId, (peerId, payload) => { }));
            Assert.Throws<HandlerRegistrationException>(() => plainFirst.RegisterAuthentication(DeclaredId, (peerId, payload) => { }));
            Assert.Throws<HandlerRegistrationException>(() => objectFirst.RegisterAuthentication(DeclaredId, (peerId, payload) => { }));
            Assert.Throws<HandlerRegistrationException>(() => authenticationFirst.RegisterAuthentication(UndeclaredId, (peerId, payload) => { }));
        }

        [Test]
        public void AnAuthenticationHandlerIsReachedOnlyThroughItsOwnDispatch()
        {
            var dispatcher = new MessageDispatcher(SchemaWithOneMessage());
            var seen = new System.Collections.Generic.List<(ulong PeerId, byte[] Payload)>();
            dispatcher.RegisterAuthentication(DeclaredId, (peerId, payload) => seen.Add((peerId, payload.ToArray())));

            Assert.IsTrue(dispatcher.IsAuthenticationMessage(DeclaredId));
            Assert.IsFalse(dispatcher.IsAuthenticationMessage(ObjectCallId));
            Assert.IsFalse(dispatcher.Dispatch(3, DeclaredId, new byte[] { 1 }));
            dispatcher.DispatchAuthentication(4, DeclaredId, new byte[] { 2 });

            Assert.AreEqual(1, seen.Count);
            Assert.AreEqual(4, seen[0].PeerId);
            Assert.AreEqual(new byte[] { 2 }, seen[0].Payload);
        }

        [Test]
        public void ClearingTheAuthenticationHandlersFreesTheirIds()
        {
            var dispatcher = new MessageDispatcher(SchemaWithOneMessage());
            dispatcher.RegisterAuthentication(DeclaredId, (peerId, payload) => { });

            dispatcher.ClearAuthentication();

            Assert.IsFalse(dispatcher.IsAuthenticationMessage(DeclaredId));
            Assert.DoesNotThrow(() => dispatcher.Register(DeclaredId, (peerId, payload) => { }));
        }

        [Test]
        public void ObjectHandlerForAnIdOutsideTheSchemaIsRejected()
        {
            var dispatcher = new MessageDispatcher(SchemaWithOneMessage());

            Assert.Throws<HandlerRegistrationException>(() => dispatcher.RegisterObject(UndeclaredId, (peerId, objectId, behaviourIndex, body) => { }));
        }

        [Test]
        public void HandlerForAnIdOutsideTheSchemaIsRejected()
        {
            var dispatcher = new MessageDispatcher(SchemaWithOneMessage());

            Assert.Throws<HandlerRegistrationException>(() => dispatcher.Register(UndeclaredId, (peerId, payload) => { }));
        }

        [Test]
        public void ATypedHandlerDecodesEachMessageIntoTheOneInstanceOfItsRegistration()
        {
            var dispatcher = new MessageDispatcher(SchemaWithOneMessage());
            var codec = new CountCodec(DeclaredId);
            var seen = new List<(ulong PeerId, Count Instance, byte Value)>();
            dispatcher.Register(codec, (ulong peerId, Count count) => seen.Add((peerId, count, count.Value)));

            Assert.IsTrue(dispatcher.Dispatch(3, DeclaredId, new byte[] { 5 }));
            Assert.IsTrue(dispatcher.Dispatch(4, DeclaredId, new byte[] { 6 }));

            Assert.AreEqual(2, codec.Decodes);
            Assert.AreEqual(2, seen.Count);
            Assert.AreEqual(3, seen[0].PeerId);
            Assert.AreEqual(5, seen[0].Value);
            Assert.AreEqual(4, seen[1].PeerId);
            Assert.AreEqual(6, seen[1].Value);
            Assert.AreSame(seen[0].Instance, seen[1].Instance);
        }

        [Test]
        public void ATypedHandlerIsCheckedLikeAByteHandler()
        {
            var dispatcher = new MessageDispatcher(SchemaWithOneMessage());
            dispatcher.Register(DeclaredId, (peerId, payload) => { });

            Assert.Throws<HandlerRegistrationException>(() => dispatcher.Register(new CountCodec(DeclaredId), (ulong peerId, Count count) => { }));
            Assert.Throws<HandlerRegistrationException>(() => dispatcher.Register(new CountCodec(UndeclaredId), (ulong peerId, Count count) => { }));
            Assert.Throws<ArgumentNullException>(() => dispatcher.Register((IMessageCodec<Count>)null, (ulong peerId, Count count) => { }));
            Assert.Throws<ArgumentNullException>(() => dispatcher.Register(new CountCodec(ObjectCallId), (Action<ulong, Count>)null));
            Assert.AreEqual(1, dispatcher.HandlerCount);
        }

        [Test]
        public void UnregisteringFreesTheIdSoItsMessageHasNoHandlerUntilItIsRegisteredAgain()
        {
            var dispatcher = new MessageDispatcher(SchemaWithOneMessage());
            var seen = new List<byte>();
            dispatcher.Register(new CountCodec(DeclaredId), (ulong peerId, Count count) => seen.Add(count.Value));

            dispatcher.Unregister(DeclaredId);

            Assert.AreEqual(0, dispatcher.HandlerCount);
            Assert.IsFalse(dispatcher.Dispatch(1, DeclaredId, new byte[] { 1 }));
            dispatcher.Register(new CountCodec(DeclaredId), (ulong peerId, Count count) => seen.Add((byte)(count.Value + 10)));
            Assert.IsTrue(dispatcher.Dispatch(1, DeclaredId, new byte[] { 2 }));
            Assert.AreEqual(new byte[] { 12 }, seen.ToArray());
        }

        [Test]
        public void UnregisteringAnIdWithoutAMessageHandlerDoesNothing()
        {
            var dispatcher = new MessageDispatcher(SchemaWithOneMessage());
            var objectCalls = 0;
            dispatcher.RegisterObject(ObjectCallId, (peerId, objectId, behaviourIndex, body) => objectCalls++);
            dispatcher.RegisterAuthentication(DeclaredId, (peerId, payload) => { });

            Assert.DoesNotThrow(() => dispatcher.Unregister(UndeclaredId));
            dispatcher.Unregister(ObjectCallId);
            dispatcher.Unregister(DeclaredId);

            Assert.IsTrue(dispatcher.Dispatch(1, ObjectCallId, ObjectData(9, 0)));
            Assert.AreEqual(1, objectCalls);
            Assert.IsTrue(dispatcher.IsAuthenticationMessage(DeclaredId));
            Assert.AreEqual(1, dispatcher.HandlerCount);
        }
    }
}
