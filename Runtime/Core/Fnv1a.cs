using System.Text;

namespace Fomoxa.Networking
{
    internal static class Fnv1a
    {
        private const uint OffsetBasis = 2166136261;
        private const uint Prime = 16777619;

        public static uint Of(string text)
        {
            uint hash = OffsetBasis;
            foreach (byte value in Encoding.UTF8.GetBytes(text))
            {
                hash = unchecked((hash ^ value) * Prime);
            }

            return hash;
        }
    }
}
