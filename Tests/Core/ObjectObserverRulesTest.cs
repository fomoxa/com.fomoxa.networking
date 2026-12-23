using System;
using NUnit.Framework;

namespace Fomoxa.Networking.Tests
{
    public sealed class ObjectObserverRulesTest
    {
        [Test]
        public void RulesOfTheObjectReplaceTheRuleOfTheManager()
        {
            var world = new ClientEntitiesTest.World();
            ulong peerId = world.ClientObjects.LocalPeerId;
            var managerRule = new CountingRule(true) { Observes = false };
            world.Server.ObserverRule = managerRule;
            ClientEntitiesTest.FakeEntity own = world.Served();
            own.ObserverRules = new IObserverRule[] { new CountingRule(true) };
            ClientEntitiesTest.FakeEntity plain = world.Served();
            plain.ObserverRules = Array.Empty<IObserverRule>();

            world.Server.Spawn(own, 0);
            world.Server.Spawn(plain, 0);

            Assert.IsTrue(world.Server.IsObserver(own, peerId));
            Assert.IsFalse(world.Server.IsObserver(plain, peerId));
            Assert.AreEqual(1, managerRule.Calls);
        }

        [Test]
        public void EveryRuleMustObserveAndTheFirstRefusalEndsTheCheck()
        {
            var world = new ClientEntitiesTest.World();
            ulong peerId = world.ClientObjects.LocalPeerId;
            var first = new CountingRule(true) { Observes = false };
            var second = new CountingRule(true);
            ClientEntitiesTest.FakeEntity entity = world.Served();
            entity.ObserverRules = new IObserverRule[] { first, second };

            world.Server.Spawn(entity, 0);

            Assert.IsFalse(world.Server.IsObserver(entity, peerId));
            Assert.AreEqual(1, first.Calls);
            Assert.AreEqual(0, second.Calls);

            first.Observes = true;
            world.Server.RebuildObservers(entity);

            Assert.IsTrue(world.Server.IsObserver(entity, peerId));
            Assert.AreEqual(1, second.Calls);

            second.Observes = false;
            world.Server.RebuildObservers(entity);

            Assert.IsFalse(world.Server.IsObserver(entity, peerId));
        }

        [Test]
        public void ANullRuleIsSkipped()
        {
            var world = new ClientEntitiesTest.World();
            ulong peerId = world.ClientObjects.LocalPeerId;
            ClientEntitiesTest.FakeEntity skipped = world.Served();
            skipped.ObserverRules = new IObserverRule[] { null, new CountingRule(false) };

            world.Server.Spawn(skipped, 0);

            Assert.IsTrue(world.Server.IsObserver(skipped, peerId));
        }

        [Test]
        public void TheRoundAsksOnlyObjectsWithAPeriodicRule()
        {
            var world = new ClientEntitiesTest.World();
            ulong peerId = world.ClientObjects.LocalPeerId;
            var periodic = new CountingRule(true) { Observes = false };
            var onEvents = new CountingRule(false) { Observes = false };
            ClientEntitiesTest.FakeEntity moving = world.Served();
            moving.ObserverRules = new IObserverRule[] { onEvents, periodic };
            ClientEntitiesTest.FakeEntity team = world.Served();
            team.ObserverRules = new IObserverRule[] { onEvents };
            onEvents.Observes = true;
            world.Server.Spawn(moving, 0);
            world.Server.Spawn(team, 0);
            onEvents.Observes = false;
            periodic.Observes = true;
            int teamCalls = onEvents.Calls;

            for (int tick = 0; tick < 15; tick++)
            {
                world.Server.RebuildObserversRound();
            }

            Assert.IsTrue(world.Server.IsObserver(team, peerId));
            Assert.IsFalse(world.Server.IsObserver(moving, peerId));
            Assert.AreEqual(teamCalls + 1, onEvents.Calls);
        }

        [Test]
        public void TheRoundRunsForAnObjectRuleWithoutAManagerRule()
        {
            var world = new ClientEntitiesTest.World();
            ulong peerId = world.ClientObjects.LocalPeerId;
            var periodic = new CountingRule(true) { Observes = false };
            ClientEntitiesTest.FakeEntity entity = world.Served();
            entity.ObserverRules = new IObserverRule[] { periodic };
            world.Server.Spawn(entity, 0);
            periodic.Observes = true;

            for (int tick = 0; tick < 15; tick++)
            {
                world.Server.RebuildObserversRound();
            }

            Assert.IsTrue(world.Server.IsObserver(entity, peerId));
        }

        [Test]
        public void AnObjectWithAnEventRuleIsLeftAloneByTheRoundOfAPeriodicManagerRule()
        {
            var world = new ClientEntitiesTest.World();
            ulong peerId = world.ClientObjects.LocalPeerId;
            var managerRule = new CountingRule(true) { Observes = false };
            world.Server.ObserverRule = managerRule;
            var onEvents = new CountingRule(false) { Observes = false };
            ClientEntitiesTest.FakeEntity own = world.Served();
            own.ObserverRules = new IObserverRule[] { onEvents };
            ClientEntitiesTest.FakeEntity plain = world.Served();
            world.Server.Spawn(own, 0);
            world.Server.Spawn(plain, 0);
            onEvents.Observes = true;
            managerRule.Observes = true;

            for (int tick = 0; tick < 15; tick++)
            {
                world.Server.RebuildObserversRound();
            }

            Assert.IsFalse(world.Server.IsObserver(own, peerId));
            Assert.IsTrue(world.Server.IsObserver(plain, peerId));
        }

        [Test]
        public void TheFirstAnchorOfAPeerRebuildsItWhenAnObjectRuleAsksForIt()
        {
            var world = new ClientEntitiesTest.World();
            ulong peerId = world.ClientObjects.LocalPeerId;
            var anchored = new CountingRule(false, true) { Observes = false };
            ClientEntitiesTest.FakeEntity entity = world.Served();
            entity.ObserverRules = new IObserverRule[] { anchored };
            world.Server.Spawn(entity, 0);
            Assert.IsFalse(world.Server.IsObserver(entity, peerId));
            anchored.Observes = true;

            world.Server.Spawn(world.Served(), peerId);

            Assert.IsTrue(world.Server.IsObserver(entity, peerId));
        }

        private sealed class CountingRule : IObserverRule
        {
            public CountingRule(bool periodic, bool firstAnchor = false)
            {
                RebuildsPeriodically = periodic;
                RebuildsOnFirstAnchor = firstAnchor;
            }

            public bool Observes { get; set; } = true;

            public int Calls { get; private set; }

            public bool RebuildsOnFirstAnchor { get; }

            public bool RebuildsPeriodically { get; }

            bool IObserverRule.Observes(ObserverContext context, INetworkEntity entity, ulong peerId)
            {
                Calls++;
                return Observes;
            }
        }
    }
}
