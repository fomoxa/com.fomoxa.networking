namespace Fomoxa.Unity.Editor
{
    public readonly struct RpcField
    {
        public RpcField(string name, string wireType, string typeName, string initializer)
        {
            Name = name;
            WireType = wireType;
            TypeName = typeName;
            Initializer = initializer;
        }

        public string Name { get; }

        public string WireType { get; }

        public string TypeName { get; }

        public string Initializer { get; }
    }
}
