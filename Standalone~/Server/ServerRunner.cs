using System;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using Fomoxa.Networking.Sessions;
using Fomoxa.Networking.Standalone;

namespace Fomoxa.Networking
{
    public sealed class ServerRunner
    {
        private const int Stopped = 0;
        private const int Failed = 1;

        private readonly object gate = new object();
        private readonly object output = new object();
        private readonly ManualResetEventSlim wake = new ManualResetEventSlim(false);
        private readonly Stopwatch clock = Stopwatch.StartNew();
        private readonly ushort port;
        private readonly bool listen;
        private readonly bool stopOnSignal;
        private readonly StreamWriter file;
        private volatile bool stopRequested;
        private bool started;

        public ServerRunner(ServerRunnerOptions options)
        {
            if (options == null)
            {
                throw new ArgumentNullException(nameof(options));
            }

            if (options.Registry == null)
            {
                throw new ArgumentNullException(nameof(options), "ServerRunnerOptions.Registry is null");
            }

            if (options.Settings != null && options.Settings.TimingMode != TimingMode.Tick)
            {
                throw new ArgumentException("the console server runner needs TimingMode.Tick", nameof(options));
            }

            port = options.Port;
            listen = options.Listen;
            stopOnSignal = options.StopOnSignal;
            file = options.LogFile == null ? null : new StreamWriter(options.LogFile, false) { AutoFlush = true };
            try
            {
                var log = new NetworkLog(
                    exception => Write("Exception: " + exception),
                    message => Write("Warning: " + message),
                    message => Write("Error: " + message),
                    Write);
                NetworkManager = new NetworkManager(options.Registry, options.Settings, options.Transport, new SceneFileDirectory(options.SceneFolder), () => clock.Elapsed, log, options.Physics, options.BootScenes);
            }
            catch
            {
                file?.Dispose();
                throw;
            }
        }

        public NetworkManager NetworkManager { get; }

        public int Run()
        {
            lock (gate)
            {
                if (started)
                {
                    throw new InvalidOperationException("Run was already called on this ServerRunner");
                }

                started = true;
            }

            PosixSignalRegistration terminate = null;
            PosixSignalRegistration interrupt = null;
            try
            {
                if (stopOnSignal)
                {
                    terminate = PosixSignalRegistration.Create(PosixSignal.SIGTERM, StopFromSignal);
                    interrupt = PosixSignalRegistration.Create(PosixSignal.SIGINT, StopFromSignal);
                }

                return Loop();
            }
            finally
            {
                interrupt?.Dispose();
                terminate?.Dispose();
                file?.Dispose();
            }
        }

        public void Stop()
        {
            stopRequested = true;
            wake.Set();
        }

        private int Loop()
        {
            ServerManager server = NetworkManager.ServerManager;
            NetworkRuntime runtime = NetworkManager.Runtime;
            try
            {
                if (listen)
                {
                    server.StartConnection(port);
                    NetworkManager.Log.Info($"server listening on port {server.Port}");
                }

                TimeSpan last = clock.Elapsed;
                while (!stopRequested)
                {
                    TimeSpan now = clock.Elapsed;
                    runtime.BeginFrame(now, (now - last).TotalSeconds);
                    runtime.EndFrame();
                    last = now;
                    wake.Wait(MillisecondsToNextTick(NetworkManager.TimeManager));
                }

                StopListening(server);
                NetworkManager.Log.Info("server stopped");
                return Stopped;
            }
            catch (Exception exception)
            {
                NetworkManager.Log.Exception(exception);
                StopListening(server);
                return Failed;
            }
        }

        private static void StopListening(ServerManager server)
        {
            if (server.State != ServerState.Stopped)
            {
                server.StopConnection();
            }
        }

        private static int MillisecondsToNextTick(TimeManager time) => (int)Math.Ceiling(time.SecondsToNextTick * 1000);

        private void StopFromSignal(PosixSignalContext context)
        {
            context.Cancel = true;
            Stop();
        }

        private void Write(string line)
        {
            lock (output)
            {
                if (file != null)
                {
                    file.WriteLine(line);
                }
                else
                {
                    Console.Out.WriteLine(line);
                }
            }
        }
    }
}
