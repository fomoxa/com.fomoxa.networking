using System;
using System.Collections.Generic;
using System.Linq;

namespace Fomoxa.Unity.Editor
{
    internal static class FomoxaWireTypes
    {
        private const string NetworkAttributeName = "Fomoxa.NetworkAttribute";
        private const string NetworkDataAttributeName = "Fomoxa.Networking.NetworkDataAttribute";

        private static readonly Dictionary<Type, (string WireType, string TypeName)> Primitives = new Dictionary<Type, (string, string)>
        {
            [typeof(bool)] = ("bool", "bool"),
            [typeof(sbyte)] = ("i8", "sbyte"),
            [typeof(byte)] = ("u8", "byte"),
            [typeof(short)] = ("i16", "short"),
            [typeof(ushort)] = ("u16", "ushort"),
            [typeof(int)] = ("i32", "int"),
            [typeof(uint)] = ("u32", "uint"),
            [typeof(long)] = ("i64", "long"),
            [typeof(ulong)] = ("u64", "ulong"),
            [typeof(float)] = ("f32", "float"),
            [typeof(double)] = ("f64", "double"),
            [typeof(string)] = ("string", "string"),
        };

        public static bool TryInfer(Type type, bool declared, string declaredWireType, out string wireType, out string typeName, out string initializer)
        {
            if (type.IsEnum && !declared)
            {
                type = Enum.GetUnderlyingType(type);
            }

            bool isPrimitive = Primitives.TryGetValue(type, out (string WireType, string TypeName) primitive);
            typeName = isPrimitive ? primitive.TypeName : ModelTypeName(type);
            initializer = type == typeof(string)
                ? "string.Empty"
                : type.IsClass && !type.IsAbstract && type.GetConstructor(Type.EmptyTypes) != null ? "new " + typeName + "()" : null;

            if (declared)
            {
                wireType = declaredWireType;
                return true;
            }

            if (isPrimitive)
            {
                wireType = primitive.WireType;
                return true;
            }

            if (type.FullName != null && FomoxaUnityTypes.TryGetWireTypeName(type.FullName, out wireType))
            {
                return true;
            }

            if (IsModel(type))
            {
                wireType = type.Name;
                return true;
            }

            wireType = null;
            return false;
        }

        public static bool IsWireTypeText(string wireType) =>
            !string.IsNullOrWhiteSpace(wireType) && !wireType.Any(character => character == '"' || character == '\\' || char.IsControl(character));

        public static bool IsModel(Type type) =>
            type.GetCustomAttributesData().Any(attribute => attribute.AttributeType.FullName == NetworkAttributeName || attribute.AttributeType.FullName == NetworkDataAttributeName);

        public static bool IsData(Type type) =>
            type.GetCustomAttributesData().Any(attribute => attribute.AttributeType.FullName == NetworkDataAttributeName);

        public static string ModelTypeName(Type type) => CSharpName(type, true);

        public static string Readable(Type type) => CSharpName(type).Replace("global::", "");

        public static string CSharpName(Type type) => CSharpName(type, false);

        private static string CSharpName(Type type, bool dataModels)
        {
            if (type.IsArray)
            {
                return CSharpName(type.GetElementType(), dataModels) + "[" + new string(',', type.GetArrayRank() - 1) + "]";
            }

            if (type.IsGenericType)
            {
                string definition = type.GetGenericTypeDefinition().FullName;
                return "global::" + definition.Substring(0, definition.IndexOf('`')).Replace('+', '.')
                    + "<" + string.Join(", ", type.GetGenericArguments().Select(argument => CSharpName(argument, dataModels))) + ">";
            }

            return dataModels && IsData(type)
                ? "global::" + FomoxaDataModels.Namespace + "." + type.Name
                : "global::" + (type.FullName ?? type.Name).Replace('+', '.');
        }
    }
}
