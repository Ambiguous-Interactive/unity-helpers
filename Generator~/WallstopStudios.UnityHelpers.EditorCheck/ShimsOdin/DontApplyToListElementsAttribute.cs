// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace Sirenix.OdinInspector
{
    using System;

    /// <summary>
    /// Compile-only signature of the Odin marker that keeps a condition on its collection.
    /// </summary>
    [AttributeUsage(AttributeTargets.Class)]
    public sealed class DontApplyToListElementsAttribute : Attribute { }
}
