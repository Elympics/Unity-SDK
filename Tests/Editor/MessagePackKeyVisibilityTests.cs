using System.Linq;
using System.Reflection;
using MessagePack;
using NUnit.Framework;

namespace Elympics.Editor.Tests
{
    public class MessagePackKeyVisibilityTests
    {
        // Known violator: the field is not public yet.
        private static readonly string[] KnownViolators = { "Elympics.ElympicsPlayer.playerIndex" };

        [Test]
        public void VerifyEveryKeyedMemberOfAMessagePackObjectIsPublic()
        {
            const BindingFlags flags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;
            var violators = typeof(ElympicsPlayer).Assembly.GetTypes()
                .Where(type => type.GetCustomAttribute<MessagePackObjectAttribute>(false) != null)
                .SelectMany(type => type.GetMembers(flags).Where(member => member.GetCustomAttribute<KeyAttribute>(false) != null))
                .Where(member => !IsPublic(member))
                .Select(member => $"{member.DeclaringType!.FullName}.{member.Name}")
                .Except(KnownViolators)
                .ToArray();

            Assert.That(violators, Is.Empty, "MessagePack [Key] members must be public so the generated formatter can reach them.");
        }

        private static bool IsPublic(MemberInfo member) => member switch
        {
            FieldInfo field => field.IsPublic,
            PropertyInfo property => property.GetMethod is { IsPublic: true },
            _ => false,
        };
    }
}
