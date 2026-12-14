#nullable enable

using System;
using System.Linq;
using System.Linq.Expressions;
using System.Reflection;
using Unity.Pipeline.Commands;
using UnityEditor;
using UnityEngine;

namespace Elympics.Editor.UnityCli
{
    /// <summary>
    /// Keeps the old global names (<c>elympics_launch</c>) of the commands in the <c>elympics</c> group (<c>elympics launch</c>), for clients that
    /// still call them. Remove once the elympics-unity plugin's SDK floor is at least the first release with the <c>elympics</c> group.
    /// </summary>
    internal static class ElympicsDeprecatedCliAliases
    {
        private const string AliasGroup = CommandInfo.GlobalGroup;
        private const string AliasPrefix = ElympicsCliNames.Group + "_";

        // Dynamic registrations last until the domain reloads.
        [InitializeOnLoadMethod]
        private static void RegisterAliases()
        {
            foreach (var method in TypeCache.GetMethodsWithAttribute<CliCommandAttribute>())
            {
                if (method.DeclaringType?.Assembly != typeof(ElympicsDeprecatedCliAliases).Assembly)
                    continue;
                var command = method.GetCustomAttribute<CliCommandAttribute>();
                if (command?.Group != ElympicsCliNames.Group)
                    continue;
                try
                {
                    RegisterAlias(method, command);
                }
                catch (Exception exception)
                {
                    Debug.LogException(exception);
                }
            }
        }

        private static void RegisterAlias(MethodInfo method, CliCommandAttribute command)
        {
            var name = AliasPrefix + command.Name;
            var delegateType = Expression.GetDelegateType(method.GetParameters().Select(parameter => parameter.ParameterType).Append(method.ReturnType).ToArray());
            _ = CommandRegistry.UnregisterCommand(AliasGroup, name);
            CommandRegistry.RegisterCommand(AliasGroup, name, $"Deprecated: use `{ElympicsCliNames.Group} {command.Name}` instead. {command.Description}",
                Delegate.CreateDelegate(delegateType, method), command.MainThreadRequired, command.Tags, command.Effect);
        }
    }
}
