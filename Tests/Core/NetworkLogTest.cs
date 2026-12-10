using System;
using System.Collections.Generic;
using NUnit.Framework;

namespace Fomoxa.Networking.Tests
{
    public sealed class NetworkLogTest
    {
        [Test]
        public void EachLevelGoesToItsOwnWriter()
        {
            var lines = new List<string>();
            var log = new NetworkLog(
                exception => lines.Add($"exception {exception.Message}"),
                message => lines.Add($"warning {message}"),
                message => lines.Add($"error {message}"),
                message => lines.Add($"info {message}"));

            log.Info("a");
            log.Warning("b");
            log.Error("c");
            log.Exception(new InvalidOperationException("d"));

            CollectionAssert.AreEqual(new[] { "info a", "warning b", "error c", "exception d" }, lines);
        }

        [Test]
        public void ALogWithoutAnInfoWriterDropsInfo()
        {
            var lines = new List<string>();
            var log = new NetworkLog(exception => { }, lines.Add, lines.Add);

            log.Info("dropped");

            CollectionAssert.IsEmpty(lines);
        }
    }
}
