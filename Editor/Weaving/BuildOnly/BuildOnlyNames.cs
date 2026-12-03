using Mono.Cecil;

namespace Elympics.Editor.Weaving.BuildOnly
{
    internal static class BuildOnlyNames
    {
        public static string GetTypeName(TypeReference type) => type.FullName.Replace('/', '.');

        public static string GetMethodName(MethodDefinition method)
        {
            var typeName = GetTypeName(method.DeclaringType);
            if (method.IsConstructor)
                return typeName + (method.IsStatic ? " (static constructor)" : " (constructor)");
            if (method.SemanticsAttributes != MethodSemanticsAttributes.None)
            {
                foreach (var property in method.DeclaringType.Properties)
                {
                    if (property.GetMethod == method)
                        return typeName + "." + property.Name + " (get)";
                    if (property.SetMethod == method)
                        return typeName + "." + property.Name + " (set)";
                }
                foreach (var @event in method.DeclaringType.Events)
                {
                    if (@event.AddMethod == method)
                        return typeName + "." + @event.Name + " (add)";
                    if (@event.RemoveMethod == method)
                        return typeName + "." + @event.Name + " (remove)";
                }
            }
            return typeName + "." + method.Name;
        }
    }
}
