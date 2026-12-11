using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using Fomoxa.Networking.Simulation;
using Fomoxa.Networking.Transports;

namespace Fomoxa.Networking
{
    public sealed class ServerRunnerOptions
    {
        private const ushort DefaultPort = 7777;
        private const string PortArgument = "-port";
        private const string LogFileArgument = "-logFile";

        private ServerRunnerOptions(ushort port, string logFile, IReadOnlyList<string> remaining)
        {
            Port = port;
            LogFile = logFile;
            Remaining = remaining;
        }

        public ushort Port { get; }

        public string LogFile { get; }

        public IReadOnlyList<string> Remaining { get; }

        public FomoxaRegistry Registry { get; set; }

        public NetworkSettings Settings { get; set; } = new NetworkSettings();

        public ITransportFactory Transport { get; set; } = new UdpTransportFactory();

        public IPhysicsScenes Physics { get; set; }

        public string SceneFolder { get; set; } = Path.Combine(AppContext.BaseDirectory, "Scenes");

        public IReadOnlyList<uint> BootScenes { get; set; } = Array.Empty<uint>();

        public bool Listen { get; set; } = true;

        public bool StopOnSignal { get; set; } = true;

        public static ServerRunnerOptions Parse(string[] args)
        {
            if (args == null)
            {
                throw new ArgumentNullException(nameof(args));
            }

            string port = null;
            string logFile = null;
            var remaining = new List<string>();
            for (int index = 0; index < args.Length; index++)
            {
                string argument = args[index];
                if (argument == PortArgument)
                {
                    port = ValueOf(args, ref index, port);
                }
                else if (argument == LogFileArgument)
                {
                    logFile = ValueOf(args, ref index, logFile);
                }
                else
                {
                    remaining.Add(argument);
                }
            }

            return new ServerRunnerOptions(port == null ? DefaultPort : PortOf(port), logFile, remaining);
        }

        private static string ValueOf(string[] args, ref int index, string earlier)
        {
            string name = args[index];
            if (earlier != null)
            {
                throw new ArgumentException($"{name} is given more than once", nameof(args));
            }

            if (index + 1 >= args.Length || args[index + 1] == null)
            {
                throw new ArgumentException($"{name} needs a value", nameof(args));
            }

            index++;
            return args[index];
        }

        private static ushort PortOf(string value)
        {
            if (!ushort.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out ushort port))
            {
                throw new ArgumentException($"{PortArgument} needs a whole number from 0 to 65535, not '{value}'", "args");
            }

            return port;
        }
    }
}
