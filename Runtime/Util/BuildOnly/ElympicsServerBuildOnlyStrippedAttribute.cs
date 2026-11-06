using System;
using System.ComponentModel;
using UnityEngine.Scripting;

namespace Elympics
{
    /// <summary>Added by the Elympics weaver to every assembly whose <see cref="ElympicsServerBuildOnlyAttribute"/> code it stripped. Don't use it in code.</summary>
    [EditorBrowsable(EditorBrowsableState.Never)]
    [Preserve]
    [AttributeUsage(AttributeTargets.Assembly)]
    public sealed class ElympicsServerBuildOnlyStrippedAttribute : Attribute
    {
        [Preserve]
        public ElympicsServerBuildOnlyStrippedAttribute()
        { }
    }
}
