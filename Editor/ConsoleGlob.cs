using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace Fomoxa.Unity.Editor
{
    internal sealed class ConsoleGlob
    {
        private readonly Regex[] patterns;

        public ConsoleGlob(IEnumerable<string> patterns)
        {
            this.patterns = patterns.Where(pattern => !string.IsNullOrWhiteSpace(pattern)).Select(Compile).ToArray();
        }

        public bool Matches(string path)
        {
            string normalized = path.Replace('\\', '/');
            return patterns.Any(pattern => pattern.IsMatch(normalized));
        }

        private static Regex Compile(string pattern)
        {
            string normalized = pattern.Trim().Replace('\\', '/');
            if (normalized.EndsWith("/"))
            {
                normalized += "**";
            }

            bool literal = normalized.IndexOfAny(new[] { '*', '?' }) < 0;
            var expression = new StringBuilder("^");
            for (int index = 0; index < normalized.Length; index++)
            {
                char character = normalized[index];
                if (character == '*' && index + 1 < normalized.Length && normalized[index + 1] == '*')
                {
                    bool slashFollows = index + 2 < normalized.Length && normalized[index + 2] == '/';
                    expression.Append(slashFollows ? "(?:.*/)?" : ".*");
                    index += slashFollows ? 2 : 1;
                }
                else if (character == '*')
                {
                    expression.Append("[^/]*");
                }
                else if (character == '?')
                {
                    expression.Append("[^/]");
                }
                else
                {
                    expression.Append(Regex.Escape(character.ToString()));
                }
            }

            expression.Append(literal ? "(?:/.*)?$" : "$");
            return new Regex(expression.ToString(), RegexOptions.CultureInvariant);
        }
    }
}
