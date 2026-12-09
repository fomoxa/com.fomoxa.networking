namespace Fomoxa.Networking.Parity
{
    public static class ParityText
    {
        public static string Difference(string expected, string actual)
        {
            string[] expectedLines = expected.Replace("\r\n", "\n").TrimEnd('\n').Split('\n');
            string[] actualLines = actual.Replace("\r\n", "\n").TrimEnd('\n').Split('\n');
            int count = expectedLines.Length < actualLines.Length ? expectedLines.Length : actualLines.Length;
            for (int index = 0; index < count; index++)
            {
                if (expectedLines[index] != actualLines[index])
                {
                    return "line " + (index + 1) + ": the recording has '" + expectedLines[index] + "', this run wrote '" + actualLines[index] + "'";
                }
            }

            if (expectedLines.Length != actualLines.Length)
            {
                return "the recording has " + expectedLines.Length + " lines, this run wrote " + actualLines.Length;
            }

            return null;
        }
    }
}
