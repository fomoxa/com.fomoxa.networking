using System;
using System.Collections.Generic;
using BundleFixture;
using Fomoxa.Networking.Messaging;
using NUnit.Framework;

namespace Fomoxa.Networking.Tests
{
    public sealed class StateFieldsTest
    {
        [Test]
        public void CaptureCopiesTheFieldsIntoTheModelBeforeEncoding()
        {
            var behaviour = new FieldBehaviour { Points = 5 };
            StateSlot slot = Register(behaviour);

            behaviour.Points = 6;

            Assert.IsTrue(slot.Capture());
            CollectionAssert.AreEqual(Bytes(6), slot.Sent.ToArray());
        }

        [Test]
        public void InitialStateIsCopiedOutWithoutACallback()
        {
            var behaviour = new FieldBehaviour();
            StateSlot slot = Register(behaviour);

            slot.ApplyInitial(Bytes(7), shared: false);

            Assert.AreEqual(7u, behaviour.Points);
            Assert.IsEmpty(behaviour.Changes);
        }

        [Test]
        public void ReceivedStateIsCopiedOutBeforeTheCallbackSeesPreviousAndCurrent()
        {
            var behaviour = new FieldBehaviour();
            StateSlot slot = Register(behaviour);
            slot.ApplyInitial(Bytes(7), shared: false);

            slot.Receive(Bytes(9), shared: false);

            Assert.AreEqual(9u, behaviour.Points);
            CollectionAssert.AreEqual(new[] { "7 -> 9, field 9" }, behaviour.Changes);
        }

        [Test]
        public void SharedFieldsAreCopiedInNotOutSoTheCallbackSeesTheirCurrentValues()
        {
            var behaviour = new FieldBehaviour { Points = 3 };
            StateSlot slot = Register(behaviour);
            slot.ApplyInitial(Bytes(3), shared: true);
            behaviour.Points = 5;

            slot.Receive(Bytes(4), shared: true);

            Assert.AreEqual(5u, behaviour.Points);
            CollectionAssert.AreEqual(new[] { "3 -> 5, field 5" }, behaviour.Changes);
        }

        [Test]
        public void SameBytesComparesTheEncodedModels()
        {
            Assert.IsTrue(StateFields.SameBytes(U32ValueNetAdapter.Instance, new U32Value { Value = 2 }, new U32Value { Value = 2 }));
            Assert.IsFalse(StateFields.SameBytes(U32ValueNetAdapter.Instance, new U32Value { Value = 2 }, new U32Value { Value = 3 }));
        }

        private static StateSlot Register(FieldBehaviour behaviour)
        {
            MessageChannels channels = TestObjects.Channels();
            channels.Set(U32ValueNetAdapter.Instance.MessageId, Channel.ReliableOrdered);
            behaviour.Register(new RpcMessageIds(), channels, TestObjects.StateProtocol(channels), new InputRules { Allowed = true });
            return behaviour.StateSlot;
        }

        private static byte[] Bytes(uint value) => U32ValueNetAdapter.Instance.Encode(new U32Value { Value = value }).ToArray();

        private sealed class FieldBehaviour : EntityBehaviour
        {
            public readonly List<string> Changes = new List<string>();

            public uint Points { get; set; }

            protected override void OnRegisterState(NetworkState state)
            {
                state.UseFields(
                    U32ValueNetAdapter.Instance,
                    new U32Value(),
                    model => model.Value = Points,
                    model => Points = model.Value,
                    (previous, current) => Changes.Add($"{previous.Value} -> {current.Value}, field {Points}"),
                    false);
            }
        }
    }
}
