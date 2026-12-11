using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;
using System.Text;

namespace Fomoxa.Networking.Tests.Surface
{
    public static class ApiSurface
    {
        public const string ConsoleOnlyMark = "console-only ";

        private const BindingFlags Declared = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly;
        private const BindingFlags WithInherited = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.FlattenHierarchy;

        public static List<string> LinesOf(Type type, ICollection<string> sharedTypes, bool includeInherited)
        {
            string name = NameOf(type);
            var lines = new List<string> { $"type {name} {KindOf(type)}" };
            if (type.BaseType != null && sharedTypes.Contains(NameOf(type.BaseType)))
            {
                lines.Add($"base {name} : {NameOf(type.BaseType)}");
            }

            lines.AddRange(type.GetInterfaces()
                .Where(contract => contract.IsPublic || contract.IsNestedPublic)
                .Select(contract => $"implements {name} : {NameOf(contract)}")
                .OrderBy(line => line, StringComparer.Ordinal));
            lines.AddRange(MembersOf(type, includeInherited ? WithInherited : Declared)
                .Select(member => $"member {name} {member}")
                .Distinct()
                .OrderBy(line => line, StringComparer.Ordinal));
            return lines;
        }

        public static string TypeNameOf(string line)
        {
            int start = line.StartsWith(ConsoleOnlyMark, StringComparison.Ordinal) ? ConsoleOnlyMark.Length : 0;
            int nameStart = line.IndexOf(' ', start) + 1;
            int nameEnd = line.IndexOf(' ', nameStart);
            return nameEnd < 0 ? line.Substring(nameStart) : line.Substring(nameStart, nameEnd - nameStart);
        }

        public static bool IsConsoleOnly(string line) => line.StartsWith(ConsoleOnlyMark, StringComparison.Ordinal);

        public static string Unmarked(string line) => IsConsoleOnly(line) ? line.Substring(ConsoleOnlyMark.Length) : line;

        private static string KindOf(Type type)
        {
            string kind = type.IsInterface ? "interface" : type.IsEnum ? "enum" : type.IsValueType ? "struct" : "class";
            if (!type.IsInterface && type.IsAbstract)
            {
                kind += " abstract";
            }

            if (!type.IsValueType && type.IsSealed)
            {
                kind += " sealed";
            }

            return kind;
        }

        private static IEnumerable<string> MembersOf(Type type, BindingFlags flags)
        {
            foreach (ConstructorInfo constructor in type.GetConstructors(flags & ~BindingFlags.FlattenHierarchy))
            {
                if (!constructor.IsStatic && IsVisible(constructor))
                {
                    yield return $"{AccessOf(constructor)} ctor({ParametersOf(constructor.GetParameters())})";
                }
            }

            foreach (MethodInfo method in type.GetMethods(flags))
            {
                if (IsVisible(method) && (!method.IsSpecialName || method.Name.StartsWith("op_", StringComparison.Ordinal)))
                {
                    yield return $"{AccessOf(method)}{StaticOf(method)}{OverridableOf(method)} method {NameOf(method.ReturnType)} {method.Name}{GenericArgumentsOf(method)}({ParametersOf(method.GetParameters())}){ConstraintsOf(method)}";
                }
            }

            foreach (PropertyInfo property in type.GetProperties(flags))
            {
                MethodInfo[] accessors = property.GetAccessors(true).Where(IsVisible).ToArray();
                if (accessors.Length == 0)
                {
                    continue;
                }

                MethodInfo widest = accessors.OrderByDescending(Rank).First();
                ParameterInfo[] indexes = property.GetIndexParameters();
                string name = indexes.Length == 0 ? property.Name : $"this[{ParametersOf(indexes)}]";
                yield return $"{AccessOf(widest)}{StaticOf(widest)}{OverridableOf(widest)} property {NameOf(property.PropertyType)} {name} {{ {AccessorsOf(property, widest)}}}";
            }

            foreach (EventInfo signal in type.GetEvents(flags))
            {
                MethodInfo add = signal.GetAddMethod(true);
                if (add != null && IsVisible(add))
                {
                    yield return $"{AccessOf(add)}{StaticOf(add)}{OverridableOf(add)} event {NameOf(signal.EventHandlerType)} {signal.Name}";
                }
            }

            foreach (FieldInfo field in type.GetFields(flags))
            {
                if (field.IsPublic || field.IsFamily || field.IsFamilyOrAssembly)
                {
                    string modifiers = field.IsLiteral ? " const" : (field.IsStatic ? " static" : "") + (field.IsInitOnly ? " readonly" : "");
                    string access = field.IsPublic ? "public" : "protected";
                    yield return $"{access}{modifiers} field {NameOf(field.FieldType)} {field.Name}";
                }
            }
        }

        private static string AccessorsOf(PropertyInfo property, MethodInfo widest)
        {
            var text = new StringBuilder();
            AppendAccessor(text, property.GetGetMethod(true), "get", widest);
            AppendAccessor(text, property.GetSetMethod(true), IsInitOnly(property) ? "init" : "set", widest);
            return text.ToString();
        }

        private static void AppendAccessor(StringBuilder text, MethodInfo accessor, string keyword, MethodInfo widest)
        {
            if (accessor == null || !IsVisible(accessor))
            {
                return;
            }

            if (Rank(accessor) != Rank(widest))
            {
                text.Append(AccessOf(accessor)).Append(' ');
            }

            text.Append(keyword).Append("; ");
        }

        private static bool IsInitOnly(PropertyInfo property)
        {
            MethodInfo setter = property.GetSetMethod(true);
            return setter != null && setter.ReturnParameter.GetRequiredCustomModifiers().Any(modifier => modifier.FullName == "System.Runtime.CompilerServices.IsExternalInit");
        }

        private static bool IsVisible(MethodBase method) => method.IsPublic || method.IsFamily || method.IsFamilyOrAssembly;

        private static int Rank(MethodBase method) => method.IsPublic ? 2 : 1;

        private static string AccessOf(MethodBase method) => method.IsPublic ? "public" : "protected";

        private static string StaticOf(MethodBase method) => method.IsStatic ? " static" : "";

        private static string OverridableOf(MethodBase method) => method.IsAbstract ? " abstract" : method.IsVirtual && !method.IsFinal ? " virtual" : "";

        private static string GenericArgumentsOf(MethodInfo method) =>
            method.IsGenericMethodDefinition ? "<" + string.Join(", ", method.GetGenericArguments().Select(argument => argument.Name)) + ">" : "";

        private static string ConstraintsOf(MethodInfo method)
        {
            if (!method.IsGenericMethodDefinition)
            {
                return "";
            }

            var text = new StringBuilder();
            foreach (Type argument in method.GetGenericArguments())
            {
                var constraints = new List<string>();
                GenericParameterAttributes attributes = argument.GenericParameterAttributes;
                bool valueType = (attributes & GenericParameterAttributes.NotNullableValueTypeConstraint) != 0;
                if ((attributes & GenericParameterAttributes.ReferenceTypeConstraint) != 0)
                {
                    constraints.Add("class");
                }

                if (valueType)
                {
                    constraints.Add("struct");
                }

                constraints.AddRange(argument.GetGenericParameterConstraints()
                    .Where(constraint => !(valueType && constraint == typeof(ValueType)))
                    .Select(NameOf)
                    .OrderBy(constraint => constraint, StringComparer.Ordinal));
                if (!valueType && (attributes & GenericParameterAttributes.DefaultConstructorConstraint) != 0)
                {
                    constraints.Add("new()");
                }

                if (constraints.Count > 0)
                {
                    text.Append(" where ").Append(argument.Name).Append(" : ").Append(string.Join(", ", constraints));
                }
            }

            return text.ToString();
        }

        private static string ParametersOf(ParameterInfo[] parameters) => string.Join(", ", parameters.Select(ParameterOf));

        private static string ParameterOf(ParameterInfo parameter)
        {
            var text = new StringBuilder();
            Type type = parameter.ParameterType;
            if (type.IsByRef)
            {
                text.Append(parameter.IsOut ? "out " : parameter.IsIn ? "in " : "ref ");
                type = type.GetElementType();
            }
            else if (parameter.IsDefined(typeof(ParamArrayAttribute), false))
            {
                text.Append("params ");
            }

            text.Append(NameOf(type)).Append(' ').Append(parameter.Name);
            if (parameter.IsOptional)
            {
                text.Append(" = ").Append(DefaultOf(parameter, type));
            }

            return text.ToString();
        }

        private static string DefaultOf(ParameterInfo parameter, Type type)
        {
            object value = parameter.DefaultValue;
            if (value == null || value is DBNull || value == Missing.Value)
            {
                return type.IsValueType && Nullable.GetUnderlyingType(type) == null ? "default" : "null";
            }

            if (type.IsEnum)
            {
                return $"({NameOf(type)}){Convert.ToInt64(value, CultureInfo.InvariantCulture).ToString(CultureInfo.InvariantCulture)}";
            }

            switch (value)
            {
                case string text:
                    return "\"" + text + "\"";
                case bool flag:
                    return flag ? "true" : "false";
                case float single:
                    return single.ToString("R", CultureInfo.InvariantCulture);
                case double number:
                    return number.ToString("R", CultureInfo.InvariantCulture);
                case IFormattable formattable:
                    return formattable.ToString(null, CultureInfo.InvariantCulture);
                default:
                    return value.ToString();
            }
        }

        private static string NameOf(Type type)
        {
            if (type.IsGenericParameter)
            {
                return type.Name;
            }

            if (type.IsByRef)
            {
                return NameOf(type.GetElementType()) + "&";
            }

            if (type.IsArray)
            {
                return NameOf(type.GetElementType()) + "[" + new string(',', type.GetArrayRank() - 1) + "]";
            }

            string name = type.Name;
            int arity = name.IndexOf('`');
            if (arity >= 0)
            {
                name = name.Substring(0, arity);
            }

            string prefix = type.IsNested ? NameOf(type.DeclaringType) + "." : string.IsNullOrEmpty(type.Namespace) ? "" : type.Namespace + ".";
            if (!type.IsGenericType)
            {
                return prefix + name;
            }

            Type[] arguments = type.GetGenericArguments();
            if (type.IsNested)
            {
                arguments = arguments.Skip(type.DeclaringType.GetGenericArguments().Length).ToArray();
            }

            return arguments.Length == 0 ? prefix + name : prefix + name + "<" + string.Join(", ", arguments.Select(NameOf)) + ">";
        }
    }
}
