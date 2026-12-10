using System.Text;

namespace Fomoxa.Networking
{
    internal static class AnimatorLayoutHash
    {
        public static void Append(StringBuilder description, string name, AnimatorParameterKind kind) =>
            description.Append(name).Append(':').Append((int)kind).Append(';');

        public static uint Finish(StringBuilder description, int layerCount) => Fnv1a.Of(description.Append(layerCount).ToString());
    }
}
