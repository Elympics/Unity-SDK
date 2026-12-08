#if ELYMPICS_UNITY_PIPELINE
#nullable enable

using System.Linq;
using NUnit.Framework;
using Unity.Pipeline.Commands;

namespace Elympics.Editor.Tests.UnityCli
{
    [Category("UnityCli")]
    public class TestDeprecatedCliAliases
    {
        [Test]
        public void EveryElympicsCommandKeepsItsGlobalAlias()
        {
            var commands = CommandRegistry.DiscoverCommands().ToArray();
            var elympicsCommands = commands.Where(command => command.Group == ElympicsCliNames.Group).Select(command => command.Name).ToArray();
            var aliases = commands.Where(command => command.Group == CommandInfo.GlobalGroup).Select(command => command.Name).ToHashSet();

            Assert.That(elympicsCommands, Is.Not.Empty);
            Assert.That(elympicsCommands.Where(name => !aliases.Contains(ElympicsCliNames.Group + "_" + name)), Is.Empty);
        }
    }
}
#endif
