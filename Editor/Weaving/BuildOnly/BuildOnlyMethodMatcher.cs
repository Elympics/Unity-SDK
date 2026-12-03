#nullable enable

using System.Collections.Generic;
using System.Text;
using Mono.Cecil;

namespace Elympics.Editor.Weaving.BuildOnly
{
    /// <summary>
    /// Signature matching for overrides and interface implementations across generic instantiations.
    /// Type generic parameters are substituted with the arguments of a base or interface level; method generic parameters match by position.
    /// </summary>
    internal static class BuildOnlyMethodMatcher
    {
        public static TypeReference Substitute(TypeReference type, IList<TypeReference>? typeArguments)
        {
            if (typeArguments == null || typeArguments.Count == 0)
                return type;
            switch (type)
            {
                case GenericParameter { Type: GenericParameterType.Type } parameter:
                    return parameter.Position < typeArguments.Count ? typeArguments[parameter.Position] : parameter;
                case GenericInstanceType instance:
                    var result = new GenericInstanceType(instance.ElementType);
                    foreach (var argument in instance.GenericArguments)
                        result.GenericArguments.Add(Substitute(argument, typeArguments));
                    return result;
                case ArrayType array:
                    return new ArrayType(Substitute(array.ElementType, typeArguments), array.Rank);
                case ByReferenceType byReference:
                    return new ByReferenceType(Substitute(byReference.ElementType, typeArguments));
                case PointerType pointer:
                    return new PointerType(Substitute(pointer.ElementType, typeArguments));
                case PinnedType pinned:
                    return new PinnedType(Substitute(pinned.ElementType, typeArguments));
                case RequiredModifierType required:
                    return new RequiredModifierType(required.ModifierType, Substitute(required.ElementType, typeArguments));
                case OptionalModifierType optional:
                    return new OptionalModifierType(optional.ModifierType, Substitute(optional.ElementType, typeArguments));
                default:
                    return type;
            }
        }

        public static string GetKey(TypeReference type)
        {
            var builder = new StringBuilder();
            AppendKey(builder, type);
            return builder.ToString();
        }

        /// <summary>Return type, parameter types and generic arity, with the declaring type's generic parameters replaced by <paramref name="typeArguments"/>.</summary>
        public static string GetSignatureKey(MethodReference method, IList<TypeReference>? typeArguments)
        {
            var builder = new StringBuilder();
            AppendKey(builder, Substitute(method.ReturnType, typeArguments));
            _ = builder.Append('(');
            foreach (var parameter in method.Parameters)
            {
                AppendKey(builder, Substitute(parameter.ParameterType, typeArguments));
                _ = builder.Append(',');
            }
            return builder.Append(")`").Append(method.GenericParameters.Count).ToString();
        }

        public static bool IsSameMethod(MethodDefinition a, MethodDefinition b) =>
            ReferenceEquals(a, b)
            || (a.Name == b.Name
                && a.DeclaringType.FullName == b.DeclaringType.FullName
                && a.Module.Assembly.Name.Name == b.Module.Assembly.Name.Name
                && GetSignatureKey(a, null) == GetSignatureKey(b, null));

        private static void AppendKey(StringBuilder builder, TypeReference type)
        {
            switch (type)
            {
                case GenericParameter parameter:
                    _ = builder.Append(parameter.Type == GenericParameterType.Method ? "!!" : "!").Append(parameter.Position);
                    break;
                case GenericInstanceType instance:
                    AppendKey(builder, instance.ElementType);
                    _ = builder.Append('<');
                    for (var i = 0; i < instance.GenericArguments.Count; i++)
                    {
                        if (i > 0)
                            _ = builder.Append(',');
                        AppendKey(builder, instance.GenericArguments[i]);
                    }
                    _ = builder.Append('>');
                    break;
                case ArrayType array:
                    AppendKey(builder, array.ElementType);
                    _ = builder.Append('[').Append(',', array.Rank - 1).Append(']');
                    break;
                case ByReferenceType byReference:
                    AppendKey(builder, byReference.ElementType);
                    _ = builder.Append('&');
                    break;
                case PointerType pointer:
                    AppendKey(builder, pointer.ElementType);
                    _ = builder.Append('*');
                    break;
                case PinnedType pinned:
                    AppendKey(builder, pinned.ElementType);
                    _ = builder.Append(" pinned");
                    break;
                case RequiredModifierType required:
                    AppendKey(builder, required.ElementType);
                    _ = builder.Append(" modreq(").Append(required.ModifierType.FullName).Append(')');
                    break;
                case OptionalModifierType optional:
                    AppendKey(builder, optional.ElementType);
                    _ = builder.Append(" modopt(").Append(optional.ModifierType.FullName).Append(')');
                    break;
                default:
                    _ = builder.Append(type.FullName);
                    break;
            }
        }
    }
}
