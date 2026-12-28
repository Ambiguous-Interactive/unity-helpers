// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Tests.Extensions
{
#if UNITY_EDITOR
    using System.Text.RegularExpressions;
    using NUnit.Framework;
    using UnityEngine;
    using WallstopStudios.UnityHelpers.Core.Helper.Logging;
    using WallstopStudios.UnityHelpers.Tests.Core;

    [TestFixture]
    [NUnit.Framework.Category("Fast")]
    public sealed class UnityLogTagFormatterEditorTests : CommonTestBase
    {
        [Test]
        public void EnumTagsAreDecoratedInEditMode()
        {
            UnityLogTagFormatter formatter = new();
            const string bold = "Level <b>Warning</b>";
            const string italic = "Level <i>Warning</i>";
            ExpectError(LogType.Warning, new Regex($"^{bold}$"));
            ExpectError(LogType.Error, new Regex($"^{italic}$"));

            Assert.AreEqual(bold, formatter.LogWarn($"Level {LogType.Warning:b}", pretty: false));
            Assert.AreEqual(
                italic,
                formatter.LogError($"Level {LogType.Warning:italic}", pretty: false)
            );
        }
    }
#endif
}
