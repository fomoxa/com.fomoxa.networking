using System;
using System.Collections.Generic;

namespace Fomoxa.Unity.Editor
{
    internal enum CSharpTokenKind
    {
        Name,
        Number,
        Literal,
        Symbol,
        Directive,
        End,
    }

    internal readonly struct CSharpToken
    {
        public CSharpToken(CSharpTokenKind kind, string text, string value, int line)
        {
            Kind = kind;
            Text = text;
            Value = value;
            Line = line;
        }

        public CSharpTokenKind Kind { get; }

        public string Text { get; }

        public string Value { get; }

        public int Line { get; }

        public bool Is(string symbol) => Kind == CSharpTokenKind.Symbol && Text == symbol;

        public bool IsWord(string word) => Kind == CSharpTokenKind.Name && Text == word;
    }

    internal sealed class CSharpTokens
    {
        private readonly string text;
        private readonly List<CSharpToken> tokens = new List<CSharpToken>();
        private int position;
        private int line = 1;
        private bool lineHasToken;

        private CSharpTokens(string text)
        {
            this.text = text;
        }

        public static IReadOnlyList<CSharpToken> Read(string text)
        {
            var reader = new CSharpTokens(text.Replace("\r\n", "\n").TrimStart('\uFEFF'));
            reader.ReadAll();
            return reader.tokens;
        }

        private char Current => At(0);

        private char At(int offset) => position + offset < text.Length ? text[position + offset] : '\0';

        private void ReadAll()
        {
            while (position < text.Length)
            {
                if (Current == '\n')
                {
                    Step();
                    lineHasToken = false;
                }
                else if (char.IsWhiteSpace(Current))
                {
                    Step();
                }
                else if (Current == '/' && At(1) == '/')
                {
                    SkipLine();
                }
                else if (Current == '/' && At(1) == '*')
                {
                    SkipBlockComment();
                }
                else
                {
                    ReadToken();
                    lineHasToken = true;
                }
            }

            tokens.Add(new CSharpToken(CSharpTokenKind.End, "the end of the file", null, line));
        }

        private void ReadToken()
        {
            int start = position;
            int startLine = line;
            if (Current == '#' && !lineHasToken)
            {
                SkipLine();
                Add(CSharpTokenKind.Directive, start, null, startLine);
            }
            else if (IsLiteralStart())
            {
                string value = SkipLiteral();
                Add(CSharpTokenKind.Literal, start, value, startLine);
            }
            else if (IsNameStart(Current) || (Current == '@' && IsNameStart(At(1))))
            {
                start += Current == '@' ? 1 : 0;
                Step();
                while (IsNamePart(Current))
                {
                    Step();
                }

                Add(CSharpTokenKind.Name, start, null, startLine);
            }
            else if (char.IsDigit(Current))
            {
                while (IsNamePart(Current) || (Current == '.' && char.IsDigit(At(1))))
                {
                    Step();
                }

                Add(CSharpTokenKind.Number, start, null, startLine);
            }
            else
            {
                Step();
                if ((text[start] == ':' && Current == ':') || (text[start] == '=' && Current == '>'))
                {
                    Step();
                }

                Add(CSharpTokenKind.Symbol, start, null, startLine);
            }
        }

        private void Add(CSharpTokenKind kind, int start, string value, int startLine) =>
            tokens.Add(new CSharpToken(kind, text.Substring(start, position - start), value, startLine));

        private static bool IsNameStart(char character) => character == '_' || char.IsLetter(character);

        private static bool IsNamePart(char character) => character == '_' || char.IsLetterOrDigit(character);

        private bool IsLiteralStart()
        {
            int offset = 0;
            while (At(offset) == '$' || At(offset) == '@')
            {
                offset++;
            }

            return At(offset) == '"' || Current == '\'';
        }

        private string SkipLiteral()
        {
            int startLine = line;
            if (Current == '\'')
            {
                Step();
                while (Current != '\'')
                {
                    Step(Current == '\\' ? 2 : 1, startLine);
                }

                Step();
                return null;
            }

            bool interpolated = false;
            bool verbatim = false;
            while (Current != '"')
            {
                interpolated |= Current == '$';
                verbatim |= Current == '@';
                Step();
            }

            int quotes = 0;
            while (At(quotes) == '"')
            {
                quotes++;
            }

            if (quotes >= 3 && !verbatim)
            {
                SkipRaw(quotes, startLine);
                return null;
            }

            Step();
            int content = position;
            bool plain = !interpolated;
            while (true)
            {
                if (Current == '"' && verbatim && At(1) == '"')
                {
                    plain = false;
                    Step(2, startLine);
                }
                else if (Current == '"')
                {
                    string value = plain ? text.Substring(content, position - content) : null;
                    Step();
                    return value;
                }
                else if (Current == '\\' && !verbatim)
                {
                    plain = false;
                    Step(2, startLine);
                }
                else if (Current == '{' && interpolated && At(1) == '{')
                {
                    Step(2, startLine);
                }
                else if (Current == '{' && interpolated)
                {
                    SkipHole(startLine);
                }
                else if (Current == '\n' && !verbatim)
                {
                    throw new FormatException($"line {startLine}: the string does not end on its line");
                }
                else
                {
                    Step(1, startLine);
                }
            }
        }

        private void SkipRaw(int quotes, int startLine)
        {
            Step(quotes, startLine);
            int run = 0;
            while (run < quotes || Current == '"')
            {
                run = Current == '"' ? run + 1 : 0;
                Step(1, startLine);
            }
        }

        private void SkipHole(int startLine)
        {
            int depth = 0;
            do
            {
                if (IsLiteralStart())
                {
                    SkipLiteral();
                    continue;
                }

                depth += Current == '{' ? 1 : Current == '}' ? -1 : 0;
                Step(1, startLine);
            }
            while (depth > 0);
        }

        private void SkipLine()
        {
            while (position < text.Length && Current != '\n')
            {
                position++;
            }
        }

        private void SkipBlockComment()
        {
            int startLine = line;
            Step(2, startLine);
            while (Current != '*' || At(1) != '/')
            {
                Step(1, startLine);
            }

            Step(2, startLine);
        }

        private void Step(int count, int startLine)
        {
            for (int index = 0; index < count; index++)
            {
                if (position >= text.Length)
                {
                    throw new FormatException($"line {startLine}: a string, character or comment that starts here does not end");
                }

                Step();
            }
        }

        private void Step()
        {
            if (Current == '\n')
            {
                line++;
            }

            position++;
        }
    }
}
