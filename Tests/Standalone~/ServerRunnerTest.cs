using System;
using System.Diagnostics;
using System.IO;
using System.Numerics;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using BundleFixture;
using Fomoxa.Net.Transports;
using Fomoxa.Networking.Sessions;
using Fomoxa.Networking.Transports;
using NUnit.Framework;

namespace Fomoxa.Networking.Standalone.Tests
{
    public sealed class ServerRunnerTest
    {
        private const uint MoverPrefabId = 0x0000_0801;
        private const uint MoverFingerprint = 0x0000_F801;
        private const int TickRate = 50;
        private const int Sigterm = 15;

        private string folder;
        private string logFile;

        [SetUp]
        public void SetUp()
        {
            folder = Path.Combine(Path.GetTempPath(), "fomoxa-runner-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(folder);
            logFile = Path.Combine(folder, "server.log");
        }

        [TearDown]
        public void TearDown()
        {
            Directory.Delete(folder, true);
        }

        [Test]
        public void ParseReadsThePortAndTheLogFileAndKeepsTheRestInOrder()
        {
            ServerRunnerOptions defaults = ServerRunnerOptions.Parse(new string[0]);
            Assert.AreEqual(7777, defaults.Port);
            Assert.IsNull(defaults.LogFile);
            Assert.IsEmpty(defaults.Remaining);
            Assert.IsNull(defaults.Registry);
            Assert.IsNotNull(defaults.Settings);
            Assert.IsInstanceOf<UdpTransportFactory>(defaults.Transport);
            Assert.IsNull(defaults.Physics);
            Assert.AreEqual(Path.Combine(AppContext.BaseDirectory, "Scenes"), defaults.SceneFolder);
            Assert.IsEmpty(defaults.BootScenes);
            Assert.IsTrue(defaults.Listen);
            Assert.IsTrue(defaults.StopOnSignal);

            ServerRunnerOptions parsed = ServerRunnerOptions.Parse(new[] { "-map", "yard", "-port", "0", "-PORT", "-logFile", "server.log", "-v" });
            Assert.AreEqual(0, parsed.Port);
            Assert.AreEqual("server.log", parsed.LogFile);
            CollectionAssert.AreEqual(new[] { "-map", "yard", "-PORT", "-v" }, parsed.Remaining);

            Assert.AreEqual(65535, ServerRunnerOptions.Parse(new[] { "-port", "65535" }).Port);
        }

        [Test]
        public void ParseRejectsAMissingRepeatedOrInvalidValue()
        {
            Assert.Throws<ArgumentNullException>(() => ServerRunnerOptions.Parse(null));
            foreach (string[] args in new[]
            {
                new[] { "-port" },
                new[] { "-port", "65536" },
                new[] { "-port", "-1" },
                new[] { "-port", "77a" },
                new[] { "-port", " 7777" },
                new[] { "-port", "1", "-port", "2" },
                new[] { "-logFile" },
                new[] { "-logFile", "a.log", "-logFile", "b.log" },
            })
            {
                var error = Assert.Throws<ArgumentException>(() => ServerRunnerOptions.Parse(args), string.Join(" ", args));
                StringAssert.Contains(args[0], error.Message);
            }
        }

        [Test]
        public void TheRunnerNeedsOptionsARegistryAndTickTiming()
        {
            Assert.Throws<ArgumentNullException>(() => new ServerRunner(null));
            Assert.Throws<ArgumentNullException>(() => new ServerRunner(ServerRunnerOptions.Parse(new string[0])));

            ServerRunnerOptions variable = Options();
            variable.Settings = new NetworkSettings { TimingMode = TimingMode.Variable };
            Assert.Throws<ArgumentException>(() => new ServerRunner(variable));
        }

        [Test]
        public void RunServesAClientAtTheTickRateAndStopReturnsZero()
        {
            ServerRunnerOptions options = Options();
            var runner = new ServerRunner(options);
            runner.NetworkManager.Prefabs.Register(MoverPrefabId, MoverFingerprint, () => new NetworkBehaviour[0]);
            ServerManager server = runner.NetworkManager.ServerManager;
            server.OnRemoteConnectionState += args =>
            {
                if (args.State == ConnectionState.Started)
                {
                    server.Spawn(runner.NetworkManager.Prefabs.Take(MoverPrefabId, Vector3.Zero, Quaternion.Identity), args.PeerId);
                }
            };
            var clientPrefabs = new StandalonePrefabs();
            clientPrefabs.Register(MoverPrefabId, MoverFingerprint, () => new StandaloneEntity(MoverPrefabId, new EntityBehaviour[0]));
            var clientClock = Stopwatch.StartNew();
            NetworkRuntime client = StandaloneRuntime.Create(TestObjects.Registry(), new NetworkSettings { TickRate = TickRate }, options.Transport, clientPrefabs, new StandaloneBehaviours(), new StandaloneBackendTest.MemorySceneFiles(), () => clientClock.Elapsed, new NetworkLog(error => throw error, warning => { }));
            TimeManager time = runner.NetworkManager.TimeManager;
            uint firstTick = 0;
            var wall = new Stopwatch();
            time.OnPostTick += () =>
            {
                if (firstTick == 0)
                {
                    firstTick = time.Tick;
                    wall.Start();
                    client.ClientManager.StartConnection("127.0.0.1", options.Port);
                }

                TimeSpan now = clientClock.Elapsed;
                client.BeginFrame(now, time.TickDelta);
                client.EndFrame();
                if (client.ClientManager.Spawned.Count == 1 && time.Tick - firstTick >= TickRate / 2)
                {
                    runner.Stop();
                }
            };

            int exitCode = runner.Run();
            wall.Stop();

            Assert.AreEqual(0, exitCode);
            Assert.AreEqual(1, client.ClientManager.Spawned.Count);
            double ticks = time.Tick - firstTick;
            Assert.GreaterOrEqual(wall.Elapsed.TotalSeconds, (ticks - 2) / TickRate);
            Assert.LessOrEqual(wall.Elapsed.TotalSeconds, (ticks + 10) / TickRate);
            Assert.AreEqual(0, server.Port);
            CollectionAssert.AreEqual(new[] { "server listening on port 7777", "server stopped" }, File.ReadAllLines(logFile));
            Assert.Throws<InvalidOperationException>(() => runner.Run());
        }

        [Test]
        public void StopFromAnotherThreadWakesTheSleepingLoop()
        {
            ServerRunnerOptions options = Options();
            options.Settings = new NetworkSettings { TickRate = 1 };
            var runner = new ServerRunner(options);
            var listening = new ManualResetEventSlim(false);
            runner.NetworkManager.TimeManager.OnPostTick += listening.Set;
            var wall = Stopwatch.StartNew();
            Task<int> run = Task.Run(runner.Run);
            Assert.IsTrue(listening.Wait(TimeSpan.FromSeconds(5)));
            Thread.Sleep(100);
            runner.Stop();
            runner.Stop();

            Assert.IsTrue(run.Wait(TimeSpan.FromSeconds(5)));
            Assert.AreEqual(0, run.Result);
            Assert.Less(wall.Elapsed.TotalSeconds, 1.9);
        }

        [Test]
        public void StopBeforeRunOpensAndClosesTheServer()
        {
            var runner = new ServerRunner(Options());
            runner.Stop();

            Assert.AreEqual(0, runner.Run());
            CollectionAssert.AreEqual(new[] { "server listening on port 7777", "server stopped" }, File.ReadAllLines(logFile));
        }

        [Test]
        public void AFailingTickIsLoggedAndRunReturnsOne()
        {
            var runner = new ServerRunner(Options());
            runner.NetworkManager.TimeManager.OnTick += () => throw new InvalidOperationException("tick failed");

            Assert.AreEqual(1, runner.Run());
            Assert.AreEqual(0, runner.NetworkManager.ServerManager.Port);
            string[] lines = File.ReadAllLines(logFile);
            Assert.AreEqual("server listening on port 7777", lines[0]);
            StringAssert.StartsWith("Exception: System.InvalidOperationException: tick failed", lines[1]);
        }

        [Test]
        public void AServerThatCannotOpenIsLoggedAndRunReturnsOne()
        {
            ServerRunnerOptions options = Options();
            options.Transport = new ClosedPortFactory();
            var runner = new ServerRunner(options);

            Assert.AreEqual(1, runner.Run());
            StringAssert.StartsWith("Exception: System.Net.Sockets.SocketException", File.ReadAllLines(logFile)[0]);
        }

        [Test]
        public void LogLinesCarryTheirLevelAndTheFileIsReplaced()
        {
            File.WriteAllText(logFile, "old\n");
            var runner = new ServerRunner(Options());
            NetworkLog log = runner.NetworkManager.Log;
            log.Info("ready");
            log.Warning("slow");
            log.Error("lost");
            runner.Stop();
            runner.Run();

            CollectionAssert.AreEqual(new[] { "ready", "Warning: slow", "Error: lost", "server listening on port 7777", "server stopped" }, File.ReadAllLines(logFile));
        }

        [Test]
        public void WithoutListenTheLoopTicksAndUserCodeOpensTheServer()
        {
            ServerRunnerOptions options = Options();
            options.Listen = false;
            var runner = new ServerRunner(options);
            ServerManager server = runner.NetworkManager.ServerManager;
            TimeManager time = runner.NetworkManager.TimeManager;
            ServerState firstState = ServerState.Started;
            ServerState lastState = ServerState.Stopped;
            int ticks = 0;
            time.OnPostTick += () =>
            {
                ticks++;
                if (ticks == 1)
                {
                    firstState = server.State;
                }
                else if (ticks == 3)
                {
                    server.StartConnection(options.Port);
                }
                else if (ticks == 5)
                {
                    lastState = server.State;
                    runner.Stop();
                }
            };

            Assert.AreEqual(0, runner.Run());
            Assert.AreEqual(ServerState.Stopped, firstState);
            Assert.AreEqual(ServerState.Started, lastState);
            Assert.AreEqual(ServerState.Stopped, server.State);
            Assert.AreEqual(0, server.Port);
            CollectionAssert.AreEqual(new[] { "server stopped" }, File.ReadAllLines(logFile));
        }

        [Test]
        public void WithoutListenAServerThatWasNeverOpenedStopsCleanly()
        {
            ServerRunnerOptions options = Options();
            options.Listen = false;
            var runner = new ServerRunner(options);
            runner.Stop();

            Assert.AreEqual(0, runner.Run());
            Assert.AreEqual(ServerState.Stopped, runner.NetworkManager.ServerManager.State);
            CollectionAssert.AreEqual(new[] { "server stopped" }, File.ReadAllLines(logFile));
        }

        [Test]
        public void SigtermStopsTheRunnerByDefault()
        {
            Assume.That(OperatingSystem.IsLinux() || OperatingSystem.IsMacOS(), "POSIX signals");
            var runner = new ServerRunner(Options());
            using (PosixSignalRegistration.Create(PosixSignal.SIGTERM, context => context.Cancel = true))
            {
                Task<int> run = RunUntilTicking(runner);
                Assert.AreEqual(0, Kill(Environment.ProcessId, Sigterm));

                Assert.IsTrue(run.Wait(TimeSpan.FromSeconds(5)));
                Assert.AreEqual(0, run.Result);
            }
        }

        [Test]
        public void WithoutStopOnSignalSigtermIsLeftToUserCode()
        {
            Assume.That(OperatingSystem.IsLinux() || OperatingSystem.IsMacOS(), "POSIX signals");
            ServerRunnerOptions options = Options();
            options.StopOnSignal = false;
            var runner = new ServerRunner(options);
            var received = new ManualResetEventSlim(false);
            using (PosixSignalRegistration.Create(PosixSignal.SIGTERM, context =>
            {
                context.Cancel = true;
                received.Set();
            }))
            {
                Task<int> run = RunUntilTicking(runner);
                Assert.AreEqual(0, Kill(Environment.ProcessId, Sigterm));

                Assert.IsTrue(received.Wait(TimeSpan.FromSeconds(5)));
                Assert.IsFalse(run.Wait(TimeSpan.FromMilliseconds(300)));
                runner.Stop();
                Assert.IsTrue(run.Wait(TimeSpan.FromSeconds(5)));
                Assert.AreEqual(0, run.Result);
            }
        }

        private static Task<int> RunUntilTicking(ServerRunner runner)
        {
            var ticking = new ManualResetEventSlim(false);
            runner.NetworkManager.TimeManager.OnPostTick += ticking.Set;
            Task<int> run = Task.Run(runner.Run);
            Assert.IsTrue(ticking.Wait(TimeSpan.FromSeconds(5)));
            return run;
        }

        [DllImport("libc", EntryPoint = "kill", SetLastError = true)]
        private static extern int Kill(int processId, int signal);

        private ServerRunnerOptions Options()
        {
            ServerRunnerOptions options = ServerRunnerOptions.Parse(new[] { "-logFile", logFile });
            options.Registry = TestObjects.Registry();
            options.Settings = new NetworkSettings { TickRate = TickRate };
            options.Transport = new StandaloneBackendTest.LoopbackFactory();
            options.SceneFolder = folder;
            return options;
        }

        private sealed class ClosedPortFactory : ITransportFactory
        {
            public int FrameBudget => 1200;

            public IListenerTransport CreateListener(ushort port, out ushort boundPort) =>
                throw new System.Net.Sockets.SocketException((int)System.Net.Sockets.SocketError.AddressAlreadyInUse);

            public ITransportConnector CreateConnector(string address, ushort port) => throw new NotSupportedException();
        }
    }
}
