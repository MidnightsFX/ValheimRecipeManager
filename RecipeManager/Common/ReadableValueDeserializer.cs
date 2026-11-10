using System;
using YamlDotNet.Core;
using YamlDotNet.Core.Events;
using YamlDotNet.Serialization;

namespace RecipeManager.Common
{
    /// <summary>
    /// Wraps the parser's scalar reading so a value it cannot convert says what was wrong. Left alone, the parser
    /// reports every such value as "Exception during deserialization", which names neither the value nor what the
    /// field takes, and people then fix the wrong thing. A value that converts is not touched.
    /// </summary>
    internal sealed class ReadableValueDeserializer : INodeDeserializer
    {
        private readonly INodeDeserializer inner;

        public ReadableValueDeserializer(INodeDeserializer inner)
        {
            this.inner = inner;
        }

        public bool Deserialize(IParser parser, Type expectedType, Func<IParser, Type, object> nestedObjectDeserializer, out object value, ObjectDeserializer rootDeserializer)
        {
            // Taken first, reading the value moves the parser past it
            Scalar scalar = parser.Current as Scalar;
            try
            {
                return inner.Deserialize(parser, expectedType, nestedObjectDeserializer, out value, rootDeserializer);
            }
            catch (Exception ex) when (scalar != null && !(ex is YamlException))
            {
                throw new YamlException(scalar.Start, scalar.End, Describe(scalar.Value, expectedType, ex));
            }
        }

        private static string Describe(string value, Type expectedType, Exception ex)
        {
            Type type = Nullable.GetUnderlyingType(expectedType) ?? expectedType;
            return $"'{value}' is not a valid value. {WhatItTakes(type) ?? ex.Message}";
        }

        private static string WhatItTakes(Type type)
        {
            if (type.IsEnum)
            {
                string several = type.IsDefined(typeof(FlagsAttribute), false) ? " Several can be given, separated by commas." : "";
                return $"Use one of: {string.Join(", ", Enum.GetNames(type))}.{several}";
            }
            switch (Type.GetTypeCode(type))
            {
                case TypeCode.Boolean:
                    return "Use true or false.";
                case TypeCode.Byte:
                case TypeCode.SByte:
                case TypeCode.Int16:
                case TypeCode.UInt16:
                case TypeCode.Int32:
                case TypeCode.UInt32:
                case TypeCode.Int64:
                case TypeCode.UInt64:
                    return "Use a whole number.";
                case TypeCode.Single:
                case TypeCode.Double:
                case TypeCode.Decimal:
                    return "Use a number, with a dot for any decimals.";
                case TypeCode.Object:
                    return "This takes a list or a group of settings, not a single value.";
                default:
                    return null;
            }
        }
    }
}
