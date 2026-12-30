using System;
using System.Collections.Generic;
using System.Linq;

namespace Fomoxa.Unity.Editor
{
    internal sealed class DataSourceParser
    {
        private const string Explicit = "; declare it as a [Network] model instead";

        private static readonly HashSet<string> Modifiers = new HashSet<string>(StringComparer.Ordinal)
        {
            "public", "private", "protected", "internal", "static", "readonly", "sealed", "abstract", "virtual", "override",
            "new", "extern", "unsafe", "volatile", "const", "async", "partial", "required", "file",
        };

        private readonly DataSourceFile file;
        private readonly IReadOnlyList<CSharpToken> tokens;
        private int index;
        private int conditionals;
        private int nesting;

        private DataSourceParser(string path, string text)
        {
            file = new DataSourceFile(path);
            tokens = CSharpTokens.Read(text);
        }

        public static DataSourceFile Parse(string path, string text)
        {
            var parser = new DataSourceParser(path, text);
            parser.ReadNamespaceBody("", false);
            return parser.file;
        }

        private CSharpToken Current => tokens[index];

        private bool AtEnd => Current.Kind == CSharpTokenKind.End;

        private void ReadNamespaceBody(string namespaceName, bool nested)
        {
            while (true)
            {
                PassDirectives(null);
                if (AtEnd)
                {
                    if (nested)
                    {
                        throw Unexpected("a closing }");
                    }

                    return;
                }

                if (nested && Current.Is("}"))
                {
                    Next();
                    return;
                }

                if (Current.IsWord("namespace"))
                {
                    Next();
                    string name = Join(namespaceName, ReadDottedName());
                    if (Current.Is(";"))
                    {
                        Next();
                        namespaceName = name;
                    }
                    else
                    {
                        Expect("{");
                        ReadNamespaceBody(name, true);
                    }
                }
                else if (Current.IsWord("using") || Current.IsWord("extern") || Current.IsWord("global"))
                {
                    ReadUsing();
                }
                else
                {
                    ReadMember(namespaceName, null, true);
                }
            }
        }

        private void ReadUsing()
        {
            if (Current.IsWord("global"))
            {
                Next();
            }

            Next();
            if (Current.Kind == CSharpTokenKind.Name && tokens[index + 1].Is("="))
            {
                file.Aliases.Add(Current.Text);
            }

            SkipStatement();
        }

        private void ReadMember(string scope, DataSourceClass owner, bool visible)
        {
            List<Attribute> attributes = ReadAttributes(owner);
            if (AtEnd && nesting == 0)
            {
                return;
            }

            int line = Current.Line;
            var modifiers = new HashSet<string>(StringComparer.Ordinal);
            while (Current.Kind == CSharpTokenKind.Name && Modifiers.Contains(Current.Text))
            {
                modifiers.Add(Current.Text);
                Next();
            }

            string keyword = Current.Kind == CSharpTokenKind.Name ? Current.Text : null;
            if (keyword == "enum")
            {
                ReadEnum(scope, visible && modifiers.Contains("public"));
            }
            else if (keyword == "class" || keyword == "struct" || keyword == "interface" || (keyword == "record" && tokens[index + 1].Kind == CSharpTokenKind.Name))
            {
                ReadType(scope, owner != null || nesting > 0, visible && modifiers.Contains("public"), attributes, modifiers, line);
            }
            else if (keyword == "delegate")
            {
                SkipStatement();
            }
            else if (owner == null)
            {
                SkipMember();
            }
            else
            {
                ReadField(owner, attributes, modifiers);
            }
        }

        private void ReadEnum(string scope, bool isPublic)
        {
            Next();
            int line = Current.Line;
            string name = ReadName();
            string underlying = "int";
            if (Current.Is(":"))
            {
                Next();
                underlying = ReadDottedName();
            }

            file.Enums.Add(new DataSourceEnum(file, Join(scope, name), name, underlying, isPublic, line));
            SkipBlock();
            SkipSemicolon();
        }

        private void ReadType(string scope, bool isNested, bool isPublic, List<Attribute> attributes, HashSet<string> modifiers, int line)
        {
            string kind = Current.Text;
            Next();
            if (kind == "record" && (Current.IsWord("class") || Current.IsWord("struct")))
            {
                kind += " " + Current.Text;
                Next();
            }

            string name = ReadName();
            bool generic = Current.Is("<");
            bool derived = false;
            int depth = 0;
            while (depth > 0 || (!Current.Is("{") && !Current.Is(";")))
            {
                if (AtEnd)
                {
                    throw Unexpected("the body of " + name);
                }

                derived |= depth == 0 && Current.Is(":");
                depth += Opens(Current) ? 1 : Closes(Current) ? -1 : 0;
                Next();
            }

            bool isData = Has(attributes, "NetworkData");
            bool isModel = Has(attributes, "Network");
            DataSourceClass type = null;
            if (isData || isModel)
            {
                type = new DataSourceClass(file, scope, name, line) { IsData = isData, IsModel = isModel };
                file.Classes.Add(type);
                if (isData)
                {
                    type.Problem = TypeProblem(kind, isNested, isPublic, generic, derived, isModel, modifiers);
                }
            }

            if (Current.Is(";"))
            {
                Next();
                return;
            }

            Next();
            nesting++;
            ReadTypeBody(Join(scope, name), isData ? type : null, isPublic);
            nesting--;
            SkipSemicolon();
        }

        private string TypeProblem(string kind, bool isNested, bool isPublic, bool generic, bool derived, bool isModel, HashSet<string> modifiers)
        {
            if (isModel)
            {
                return "the class carries [Network] too; keep one of them";
            }

            if (kind != "class")
            {
                return $"a {kind} cannot be network data; use a class";
            }

            if (isNested)
            {
                return "the class is inside another type; move it out";
            }

            if (!isPublic)
            {
                return "the class must be public, because the generated code reads and writes it";
            }

            if (generic || derived)
            {
                return (generic ? "the class is generic" : "the class has a base class or an interface") + Explicit;
            }

            string modifier = new[] { "partial", "abstract", "static" }.FirstOrDefault(modifiers.Contains);
            if (modifier != null)
            {
                return $"the class is {modifier}" + Explicit;
            }

            return conditionals > 0 ? "the class is inside #if" + Explicit : null;
        }

        private void ReadTypeBody(string scope, DataSourceClass data, bool visible)
        {
            while (true)
            {
                PassDirectives(data);
                if (AtEnd)
                {
                    throw Unexpected("a closing } for " + scope);
                }
                else if (Current.Is("}"))
                {
                    Next();
                    return;
                }
                else
                {
                    ReadMember(scope, data, visible);
                }
            }
        }

        private void ReadField(DataSourceClass owner, List<Attribute> attributes, HashSet<string> modifiers)
        {
            int start = index;
            bool sent = modifiers.Contains("public") && !modifiers.Contains("static") && !modifiers.Contains("readonly") && !modifiers.Contains("const")
                && !Has(attributes, "NetworkIgnore") && !Current.IsWord("event");
            int depth = 0;
            while (depth > 0 || !(Current.Is(";") || Current.Is("=") || Current.Is("{") || Current.Is("=>") || Current.Is(",") || (Current.Is("(") && index > start)))
            {
                if (AtEnd || Current.Is("}"))
                {
                    throw Unexpected("a member of " + owner.Name);
                }

                if (Current.IsWord("operator"))
                {
                    SkipMember();
                    return;
                }

                if (Current.Kind == CSharpTokenKind.Directive)
                {
                    RefuseConditional(owner, Current);
                }

                depth += Opens(Current) || Current.Is("<") ? 1 : Closes(Current) || Current.Is(">") ? -1 : 0;
                Next();
            }

            if (Current.Is("("))
            {
                bool constructor = index == start + 1 && tokens[start].IsWord(owner.Name) && !modifiers.Contains("static");
                if (constructor)
                {
                    owner.HasParameterlessConstructor |= tokens[index + 1].Is(")");
                    owner.HasOtherConstructor |= !tokens[index + 1].Is(")");
                }

                SkipMember();
                return;
            }

            List<CSharpToken> declaration = Range(start, index);
            if (!sent || declaration.Count < 2 || declaration[declaration.Count - 1].Kind != CSharpTokenKind.Name || declaration.Any(token => token.IsWord("operator") || token.IsWord("this")))
            {
                SkipMember();
                return;
            }

            if (Current.Is("{"))
            {
                bool automatic = IsAutomaticProperty();
                SkipMember();
                if (!automatic)
                {
                    return;
                }
            }
            else if (Current.Is("=>"))
            {
                SkipMember();
                return;
            }

            List<CSharpToken> type = declaration.Take(declaration.Count - 1).ToList();
            string wireType = DeclaredWireType(attributes, out string problem);
            AddField(owner, declaration[declaration.Count - 1], type, wireType, problem);
            if (tokens[index - 1].Is("}") || tokens[index - 1].Is(";"))
            {
                return;
            }

            while (!Current.Is(";"))
            {
                if (Current.Is("="))
                {
                    if (SkipInitializer())
                    {
                        AddField(owner, declaration[declaration.Count - 1], type, null, "several fields share one declaration with a value; declare each one on its own");
                        SkipStatement();
                        return;
                    }
                }
                else
                {
                    Expect(",");
                    CSharpToken name = Current;
                    ReadName();
                    AddField(owner, name, type, wireType, problem);
                }
            }

            Next();
        }

        private static void AddField(DataSourceClass owner, CSharpToken name, IReadOnlyList<CSharpToken> type, string wireType, string problem)
        {
            owner.Fields.RemoveAll(field => problem != null && field.Name == name.Text);
            owner.Fields.Add(new DataSourceField(name.Text, type, name.Line, wireType, problem));
        }

        private bool SkipInitializer()
        {
            int depth = 0;
            while (depth > 0 || !Current.Is(";"))
            {
                if (AtEnd)
                {
                    throw Unexpected("a ;");
                }

                if (depth == 0 && Current.Is(","))
                {
                    return true;
                }

                if (Current.IsWord("new"))
                {
                    SkipCreatedType();
                    continue;
                }

                depth += Opens(Current) ? 1 : Closes(Current) ? -1 : 0;
                Next();
            }

            return false;
        }

        private void SkipCreatedType()
        {
            Next();
            while (Current.Kind == CSharpTokenKind.Name || Current.Is(".") || Current.Is("::"))
            {
                Next();
            }

            int depth = 0;
            while (Current.Is("<") || depth > 0)
            {
                if (AtEnd)
                {
                    throw Unexpected("a >");
                }

                depth += Current.Is("<") ? 1 : Current.Is(">") ? -1 : 0;
                Next();
            }
        }

        private bool IsAutomaticProperty()
        {
            var accessors = new HashSet<string>(StringComparer.Ordinal);
            for (int at = index + 1; !tokens[at].Is("}"); at += 2)
            {
                if (tokens[at].Kind != CSharpTokenKind.Name || !tokens[at + 1].Is(";"))
                {
                    return false;
                }

                accessors.Add(tokens[at].Text);
            }

            return accessors.SetEquals(new[] { "get", "set" });
        }

        private static string DeclaredWireType(List<Attribute> attributes, out string problem)
        {
            problem = null;
            Attribute declared = attributes.FirstOrDefault(attribute => attribute.Is("NetworkType"));
            if (declared == null)
            {
                return null;
            }

            if (declared.Arguments.Count == 1 && FomoxaWireTypes.IsWireTypeText(declared.Arguments[0].Value))
            {
                return declared.Arguments[0].Value;
            }

            problem = "[NetworkType] takes one plain string, such as [NetworkType(\"u16\")]";
            return null;
        }

        private List<Attribute> ReadAttributes(DataSourceClass owner)
        {
            var attributes = new List<Attribute>();
            PassDirectives(owner);
            while (Current.Is("["))
            {
                Next();
                if (Current.Kind == CSharpTokenKind.Name && tokens[index + 1].Is(":"))
                {
                    Next();
                    Next();
                }

                while (!Current.Is("]"))
                {
                    string name = ReadDottedName();
                    var arguments = new List<CSharpToken>();
                    if (Current.Is("("))
                    {
                        int start = index + 1;
                        SkipGroup();
                        arguments = Range(start, index - 1);
                    }

                    attributes.Add(new Attribute(name, arguments));
                    if (Current.Is(","))
                    {
                        Next();
                    }
                    else if (!Current.Is("]"))
                    {
                        throw Unexpected("a ]");
                    }
                }

                Next();
                PassDirectives(owner);
            }

            return attributes;
        }

        private void SkipMember()
        {
            bool value = false;
            while (true)
            {
                if (AtEnd)
                {
                    throw Unexpected("the end of a member");
                }

                if (Current.Is(";"))
                {
                    Next();
                    return;
                }

                if (Current.Is("}"))
                {
                    throw Unexpected("a member");
                }

                value |= Current.Is("=") || Current.Is("=>");
                if (Current.Is("{"))
                {
                    SkipGroup();
                    if (!value && !Current.Is("="))
                    {
                        return;
                    }
                }
                else if (Opens(Current))
                {
                    SkipGroup();
                }
                else
                {
                    Next();
                }
            }
        }

        private void SkipStatement()
        {
            while (!Current.Is(";"))
            {
                if (AtEnd)
                {
                    throw Unexpected("a ;");
                }

                Next();
            }

            Next();
        }

        private void SkipBlock()
        {
            if (!Current.Is("{"))
            {
                throw Unexpected("a {");
            }

            SkipGroup();
        }

        private void SkipGroup()
        {
            int depth = 0;
            do
            {
                if (AtEnd)
                {
                    throw Unexpected("a closing bracket");
                }

                depth += Opens(Current) ? 1 : Closes(Current) ? -1 : 0;
                Next();
            }
            while (depth > 0);
        }

        private void SkipSemicolon()
        {
            if (Current.Is(";"))
            {
                Next();
            }
        }

        private void PassDirectives(DataSourceClass owner)
        {
            while (Current.Kind == CSharpTokenKind.Directive)
            {
                RefuseConditional(owner, Current);
                string directive = Current.Text.Substring(1).TrimStart();
                if (directive.StartsWith("if", StringComparison.Ordinal))
                {
                    conditionals++;
                }
                else if (directive.StartsWith("endif", StringComparison.Ordinal))
                {
                    conditionals = Math.Max(0, conditionals - 1);
                }

                Next();
            }
        }

        private static void RefuseConditional(DataSourceClass owner, CSharpToken directive)
        {
            if (owner != null && owner.Problem == null && IsConditional(directive.Text))
            {
                owner.Problem = $"the body contains {directive.Text.Trim()} (line {directive.Line})" + Explicit;
            }
        }

        private static bool IsConditional(string directive)
        {
            string name = directive.Substring(1).TrimStart();
            return name.StartsWith("if", StringComparison.Ordinal) || name.StartsWith("el", StringComparison.Ordinal) || name.StartsWith("endif", StringComparison.Ordinal);
        }

        private string ReadDottedName()
        {
            string name = ReadName();
            while (Current.Is(".") || Current.Is("::"))
            {
                string separator = Current.Text;
                Next();
                name = separator == "::" && name == "global" ? ReadName() : name + separator + ReadName();
            }

            return name;
        }

        private string ReadName()
        {
            if (Current.Kind != CSharpTokenKind.Name)
            {
                throw Unexpected("a name");
            }

            string name = Current.Text;
            Next();
            return name;
        }

        private void Expect(string symbol)
        {
            if (!Current.Is(symbol))
            {
                throw Unexpected("a " + symbol);
            }

            Next();
        }

        private void Next() => index++;

        private List<CSharpToken> Range(int start, int end) =>
            tokens.Skip(start).Take(end - start).Where(token => token.Kind != CSharpTokenKind.Directive).ToList();

        private FormatException Unexpected(string expected) =>
            new FormatException($"line {Current.Line}: expected {expected}, found {Current.Text}");

        private static bool Opens(CSharpToken token) => token.Is("(") || token.Is("[") || token.Is("{");

        private static bool Closes(CSharpToken token) => token.Is(")") || token.Is("]") || token.Is("}");

        private static bool Has(List<Attribute> attributes, string name) => attributes.Any(attribute => attribute.Is(name));

        private static string Join(string scope, string name) => scope.Length == 0 ? name : scope + "." + name;

        private sealed class Attribute
        {
            private readonly string name;

            public Attribute(string name, List<CSharpToken> arguments)
            {
                string simple = name.Substring(name.LastIndexOf('.') + 1);
                this.name = simple.EndsWith("Attribute", StringComparison.Ordinal) ? simple.Substring(0, simple.Length - "Attribute".Length) : simple;
                Arguments = arguments;
            }

            public List<CSharpToken> Arguments { get; }

            public bool Is(string wanted) => name == wanted;
        }
    }
}
