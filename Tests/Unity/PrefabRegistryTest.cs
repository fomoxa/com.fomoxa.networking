using Fomoxa.Networking;
using System;
using System.Collections.Generic;
using BundleFixture;
using Fomoxa.Unity.Tests.Support;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

namespace Fomoxa.Unity.Tests
{
    public sealed class PrefabRegistryTest
    {
        private readonly List<UnityEngine.Object> created = new List<UnityEngine.Object>();

        [TearDown]
        public void DestroyCreated()
        {
            foreach (UnityEngine.Object value in created)
            {
                UnityEngine.Object.DestroyImmediate(value);
            }

            created.Clear();
            TestPrefabs.DestroyAllInScene();
        }

        [Test]
        public void Fnv1aMatchesTheReferenceValues()
        {
            Assert.AreEqual(0x811C9DC5u, PrefabHash.Fnv1a(""));
            Assert.AreEqual(0xE40C292Cu, PrefabHash.Fnv1a("a"));
            Assert.AreEqual(0xBF9CF968u, PrefabHash.Fnv1a("foobar"));
        }

        [Test]
        public void FingerprintHashesTheBehaviourTypeNamesInHierarchyOrder()
        {
            NetworkObject prefab = TestPrefabs.Create("Prefab", 0xA1);
            var child = new GameObject("Child");
            child.transform.SetParent(prefab.transform);
            child.AddComponent<SilentBehaviour>();
            var registry = new PrefabRegistry();

            registry.Register(prefab);

            Assert.AreEqual(0xD5D1EDCDu, registry.FingerprintOf(0xA1));
        }

        [Test]
        public void RegisteringTheSamePrefabAgainIsIgnored()
        {
            NetworkObject prefab = TestPrefabs.Create("Prefab", 0xA1);
            var registry = new PrefabRegistry();

            registry.Register(prefab);
            registry.Register(prefab);

            Assert.AreEqual(1, registry.Count);
        }

        [Test]
        public void AnotherPrefabWithARegisteredIdThrows()
        {
            var registry = new PrefabRegistry();
            registry.Register(TestPrefabs.Create("First", 0xA1));

            ArgumentException error = Assert.Throws<ArgumentException>(() => registry.Register(TestPrefabs.Create("Second", 0xA1)));
            StringAssert.Contains("First", error.Message);
            Assert.Throws<ArgumentException>(() => registry.Register(0xA1, 1, (position, rotation) => null));
        }

        [Test]
        public void InvalidPrefabsThrow()
        {
            var registry = new PrefabRegistry();
            NetworkObject child = TestPrefabs.Create("Child", 0xA4);
            child.transform.SetParent(new GameObject("Root").transform);
            NetworkObject crowded = TestPrefabs.Create("Crowded", 0xA5);
            for (int index = 0; index < PrefabHash.MaxBehaviours; index++)
            {
                crowded.gameObject.AddComponent<SilentBehaviour>();
            }

            Assert.Throws<ArgumentNullException>(() => registry.Register(null));
            Assert.Throws<ArgumentException>(() => registry.Register(TestPrefabs.Create("NoId", 0)));
            StringAssert.Contains("root", Assert.Throws<ArgumentException>(() => registry.Register(child)).Message);
            StringAssert.Contains("257", Assert.Throws<ArgumentException>(() => registry.Register(crowded)).Message);
            Assert.AreEqual(0, registry.Count);
        }

        [Test]
        public void ANestedPrefabRegistersWithAFingerprintOfItsWholeTree()
        {
            var registry = new PrefabRegistry();
            NetworkObject plain = TestPrefabs.Create("Plain", 0xB1);
            NetworkObject tank = TestPrefabs.Create("Tank", 0xB2);
            var mount = new GameObject("Mount");
            mount.transform.SetParent(tank.transform);
            TestPrefabs.Create("Turret", 0).transform.SetParent(mount.transform);
            NetworkObject deeper = TestPrefabs.Create("Deeper", 0xB3);
            NetworkObject deeperMount = TestPrefabs.Create("Turret", 0);
            deeperMount.transform.SetParent(deeper.transform);
            TestPrefabs.Create("Gun", 0).transform.SetParent(deeperMount.transform);
            NetworkObject crowded = TestPrefabs.Create("CrowdedTank", 0xB4);
            NetworkObject crowdedTurret = TestPrefabs.Create("Turret", 0);
            crowdedTurret.transform.SetParent(crowded.transform);
            for (int index = 0; index < PrefabHash.MaxBehaviours; index++)
            {
                crowdedTurret.gameObject.AddComponent<SilentBehaviour>();
            }

            registry.Register(plain);
            registry.Register(tank);
            registry.Register(deeper);

            string recording = typeof(RecordingBehaviour).FullName;
            Assert.AreEqual(PrefabHash.Fnv1a(recording), registry.FingerprintOf(0xB1));
            Assert.AreEqual(PrefabHash.Fnv1a(recording + "\n#1\n" + recording), registry.FingerprintOf(0xB2));
            Assert.AreEqual(PrefabHash.Fnv1a(recording + "\n#1\n" + recording + "\n#2\n" + recording), registry.FingerprintOf(0xB3));
            StringAssert.Contains("257", Assert.Throws<ArgumentException>(() => registry.Register(crowded)).Message);
        }

        [Test]
        public void FactoryRegistration()
        {
            var registry = new PrefabRegistry();
            Func<Vector3, Quaternion, NetworkObject> create = (position, rotation) => null;
            Action<NetworkObject> release = instance => { };

            registry.Register(0xB1, 0xF1, create, release);
            registry.Register(0xB1, 0xF1, create, release);

            Assert.AreEqual(1, registry.Count);
            Assert.AreEqual(0xF1u, registry.FingerprintOf(0xB1));
            Assert.Throws<ArgumentException>(() => registry.Register(0xB1, 0xF2, create, release));
            Assert.Throws<ArgumentException>(() => registry.Register(0, 0xF1, create));
            Assert.Throws<ArgumentNullException>(() => registry.Register(0xB2, 0xF1, null));
            Assert.Throws<ArgumentException>(() => registry.Register(TestPrefabs.Create("Prefab", 0xB1)));
        }

        [Test]
        public void SetFactoryOnARegisteredPrefabKeepsItsEntryAndAddsTheFactory()
        {
            NetworkObject prefab = TestPrefabs.Create("Bullet", 0xA1);
            var registry = new PrefabRegistry();
            Func<Vector3, Quaternion, NetworkObject> create = (position, rotation) => null;
            Action<NetworkObject> release = instance => { };
            registry.Register(prefab);
            uint fingerprint = registry.FingerprintOf(0xA1);

            registry.SetFactory(prefab, create, release);

            Assert.AreEqual(1, registry.Count);
            Assert.AreEqual(fingerprint, registry.FingerprintOf(0xA1));
            Assert.IsTrue(registry.TryGet(0xA1, out PrefabEntry entry));
            Assert.AreSame(prefab, entry.Prefab);
            Assert.AreSame(create, entry.Create);
            Assert.AreSame(release, entry.Release);
        }

        [Test]
        public void SetFactoryBeforeTheListRegistersThePrefabAndTheListKeepsTheFactory()
        {
            NetworkObject prefab = TestPrefabs.Create("Bullet", 0xA1);
            var registry = new PrefabRegistry();
            Func<Vector3, Quaternion, NetworkObject> create = (position, rotation) => null;

            registry.SetFactory(prefab, create);
            registry.Register(prefab);

            Assert.AreEqual(1, registry.Count);
            var reference = new PrefabRegistry();
            reference.Register(prefab);
            Assert.AreEqual(reference.FingerprintOf(0xA1), registry.FingerprintOf(0xA1));
            Assert.IsTrue(registry.TryGet(0xA1, out PrefabEntry entry));
            Assert.AreSame(create, entry.Create);
            Assert.IsNull(entry.Release);
        }

        [Test]
        public void ASecondFactoryForThePrefabThrowsAndTheSameFactoryAgainIsIgnored()
        {
            NetworkObject prefab = TestPrefabs.Create("Bullet", 0xA1);
            var registry = new PrefabRegistry();
            Func<Vector3, Quaternion, NetworkObject> create = (position, rotation) => null;
            Action<NetworkObject> release = instance => { };
            registry.SetFactory(prefab, create, release);

            registry.SetFactory(prefab, create, release);
            ArgumentException error = Assert.Throws<ArgumentException>(() => registry.SetFactory(prefab, (position, rotation) => null, release));

            StringAssert.Contains("Bullet already has a factory", error.Message);
            Assert.Throws<ArgumentException>(() => registry.SetFactory(prefab, create));
            Assert.IsTrue(registry.TryGet(0xA1, out PrefabEntry entry));
            Assert.AreSame(create, entry.Create);
            Assert.AreSame(release, entry.Release);
        }

        [Test]
        public void SetFactoryThrowsLikeRegisterAndForAMissingFactory()
        {
            var registry = new PrefabRegistry();
            Func<Vector3, Quaternion, NetworkObject> create = (position, rotation) => null;
            registry.Register(0xB1, 0xF1, create);
            registry.Register(TestPrefabs.Create("First", 0xA1));

            Assert.Throws<ArgumentNullException>(() => registry.SetFactory(null, create));
            Assert.Throws<ArgumentNullException>(() => registry.SetFactory(TestPrefabs.Create("Unregistered", 0xA2), null));
            Assert.Throws<ArgumentException>(() => registry.SetFactory(TestPrefabs.Create("NoId", 0), create));
            StringAssert.Contains("First", Assert.Throws<ArgumentException>(() => registry.SetFactory(TestPrefabs.Create("Second", 0xA1), create)).Message);
            StringAssert.Contains("a factory", Assert.Throws<ArgumentException>(() => registry.SetFactory(TestPrefabs.Create("ById", 0xB1), create)).Message);
            Assert.AreEqual(2, registry.Count);
            Assert.IsFalse(registry.Contains(0xA2));
        }

        [Test]
        public void AFactorySetBeforeInitializeKeepsTheCollectedPrefabAndItsFactory()
        {
            NetworkObject bullet = TestPrefabs.Create("Bullet", 0xA1);
            NetworkObject other = TestPrefabs.Create("Other", 0xA2);
            Func<Vector3, Quaternion, NetworkObject> create = (position, rotation) => null;

            NetworkManager manager = CreateManager(true, new[] { bullet, other }, new[] { bullet }, prefabs => prefabs.SetFactory(bullet, create));

            Assert.AreEqual(2, manager.Prefabs.Count);
            Assert.IsTrue(manager.Prefabs.TryGet(0xA1, out PrefabEntry entry));
            Assert.AreSame(create, entry.Create);
        }

        [Test]
        public void AFactorySetAfterInitializeAttachesToTheCollectedPrefab()
        {
            NetworkObject bullet = TestPrefabs.Create("Bullet", 0xA1);
            Func<Vector3, Quaternion, NetworkObject> create = (position, rotation) => null;
            NetworkManager manager = CreateManager(true, new[] { bullet }, new NetworkObject[0]);

            manager.Prefabs.SetFactory(bullet, create);

            Assert.AreEqual(1, manager.Prefabs.Count);
            Assert.IsTrue(manager.Prefabs.TryGet(0xA1, out PrefabEntry entry));
            Assert.AreSame(create, entry.Create);
        }

        [Test]
        public void NetworkManagerRegistersTheCollectedAndTheManualPrefabs()
        {
            NetworkObject first = TestPrefabs.Create("First", 0xA1);
            NetworkObject second = TestPrefabs.Create("Second", 0xA2);
            NetworkObject third = TestPrefabs.Create("Third", 0xA3);

            NetworkManager manager = CreateManager(true, new[] { first, second }, new[] { second, third, null });

            Assert.AreEqual(3, manager.Prefabs.Count);
            Assert.IsTrue(manager.Prefabs.Contains(0xA1));
            Assert.IsTrue(manager.Prefabs.Contains(0xA3));
        }

        [Test]
        public void TurningCollectionOffKeepsOnlyTheManualPrefabs()
        {
            NetworkObject first = TestPrefabs.Create("First", 0xA1);
            NetworkObject second = TestPrefabs.Create("Second", 0xA2);

            NetworkManager manager = CreateManager(false, new[] { first }, new[] { second });

            Assert.AreEqual(1, manager.Prefabs.Count);
            Assert.IsTrue(manager.Prefabs.Contains(0xA2));
        }

        [Test]
        public void ManualPrefabWithACollectedIdFailsInitialize()
        {
            NetworkObject first = TestPrefabs.Create("First", 0xA1);
            NetworkObject clash = TestPrefabs.Create("Clash", 0xA1);

            Assert.Throws<ArgumentException>(() => CreateManager(true, new[] { first }, new[] { clash }));
        }

        private NetworkManager CreateManager(bool collectPrefabs, NetworkObject[] collected, NetworkObject[] manual, Action<PrefabRegistry> beforeInitialize = null)
        {
            var list = ScriptableObject.CreateInstance<NetworkPrefabList>();
            list.Set(collected);
            created.Add(list);
            var manager = new GameObject("NetworkManager").AddComponent<NetworkManager>();
            created.Add(manager.gameObject);
            var serialized = new SerializedObject(manager);
            serialized.FindProperty("collectPrefabs").boolValue = collectPrefabs;
            serialized.FindProperty("collectedPrefabs").objectReferenceValue = list;
            SerializedProperty prefabs = serialized.FindProperty("prefabs");
            prefabs.arraySize = manual.Length;
            for (int index = 0; index < manual.Length; index++)
            {
                prefabs.GetArrayElementAtIndex(index).objectReferenceValue = manual[index];
            }

            serialized.ApplyModifiedPropertiesWithoutUndo();
            manager.Registry = TestObjects.Registry();
            beforeInitialize?.Invoke(manager.Prefabs);
            manager.Initialize();
            return manager;
        }
    }
}
