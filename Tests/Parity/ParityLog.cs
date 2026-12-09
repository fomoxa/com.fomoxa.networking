using System;
using System.Globalization;
using System.Text;

namespace Fomoxa.Networking.Parity
{
    public sealed class ParityLog
    {
        private readonly StringBuilder text = new StringBuilder();

        public int Tick { get; set; }

        public string Text => text.ToString();

        public void Write(string name, int value) => Line(name, "int", value.ToString(CultureInfo.InvariantCulture));

        public void Write(string name, long value) => Line(name, "long", value.ToString(CultureInfo.InvariantCulture));

        public void Write(string name, bool value) => Line(name, "bool", value ? "true" : "false");

        public void Write(string name, string value) => Line(name, "string", Escape(value));

        public void Write(string name, float value) => Line(name, "float", BitConverter.SingleToInt32Bits(value).ToString("X8", CultureInfo.InvariantCulture));

        public void Write(string name, double value) => Line(name, "double", BitConverter.DoubleToInt64Bits(value).ToString("X16", CultureInfo.InvariantCulture));

        private void Line(string name, string kind, string value) =>
            text.Append(Tick.ToString(CultureInfo.InvariantCulture)).Append('\t').Append(Escape(name)).Append('\t').Append(kind).Append('\t').Append(value).Append('\n');

        private static string Escape(string value) =>
            value == null ? "null" : "\"" + value.Replace("\\", "\\\\").Replace("\"", "\\\"").Replace("\t", "\\t").Replace("\r", "\\r").Replace("\n", "\\n") + "\"";
    }
}
