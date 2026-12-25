// MIT License - Copyright (c) 2025 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Tests
{
#if UNITY_EDITOR
    using System;
    using NUnit.Framework;
    using UnityEngine;
    using WallstopStudios.UnityHelpers.Editor;
    using WallstopStudios.UnityHelpers.Tests.Core;

    [TestFixture]
    [NUnit.Framework.Category("Slow")]
    [NUnit.Framework.Category("Integration")]
    public sealed class PersistentDirectorySettingsTests : CommonTestBase
    {
        [Test]
        public void GetPathsSortsByCountThenLastUsed()
        {
            PersistentDirectorySettings settings = Track(
                ScriptableObject.CreateInstance<PersistentDirectorySettings>()
            );

            string tool = "TestTool";
            string ctx = "Context";

            settings.RecordPath(tool, ctx, "Assets/A");
            settings.RecordPath(tool, ctx, "Assets/A");
            settings.RecordPath(tool, ctx, "Assets/A");

            settings.RecordPath(tool, ctx, "Assets/C");
            settings.RecordPath(tool, ctx, "Assets/C");

            settings.RecordPath(tool, ctx, "Assets/B");

            DirectoryUsageData[] paths = settings.GetPaths(tool, ctx);
            Assert.IsTrue(paths != null);
            Assert.GreaterOrEqual(paths.Length, 3);
            Assert.AreEqual("Assets/A", paths[0].path);
            Assert.AreEqual("Assets/C", paths[1].path);
            Assert.AreEqual("Assets/B", paths[2].path);
        }

        [Test]
        public void GetPathsTopOnlyRespectsLimit()
        {
            PersistentDirectorySettings settings = Track(
                ScriptableObject.CreateInstance<PersistentDirectorySettings>()
            );

            string tool = "TopOnlyTool";
            string ctx = "Context";

            settings.RecordPath(tool, ctx, "Assets/One");
            settings.RecordPath(tool, ctx, "Assets/One");
            settings.RecordPath(tool, ctx, "Assets/Two");
            settings.RecordPath(tool, ctx, "Assets/Three");

            DirectoryUsageData[] top2 = settings.GetPaths(tool, ctx, topOnly: true, topN: 2);
            Assert.IsTrue(top2 != null);
            Assert.AreEqual(2, top2.Length);
            Assert.AreEqual("Assets/One", top2[0].path);
        }

        [Test]
        public void GetOrAddDirectoryReturnsFirstMatchAndAddsOnMiss()
        {
            ContextHistory context = new("Context");
            DirectoryUsageData firstDirectory = new("Assets/Shared");
            DirectoryUsageData secondDirectory = new("Assets/Shared");
            context.directories.Add(firstDirectory);
            context.directories.Add(secondDirectory);

            DirectoryUsageData foundDirectory = context.GetOrAddDirectory("Assets/Shared");

            Assert.AreSame(firstDirectory, foundDirectory);
            Assert.AreEqual(2, context.directories.Count);

            DirectoryUsageData addedDirectory = context.GetOrAddDirectory("Assets/New");

            Assert.AreEqual(3, context.directories.Count);
            Assert.AreSame(addedDirectory, context.directories[2]);
            Assert.AreEqual("Assets/New", addedDirectory.path);
        }

        [Test]
        public void GetOrAddDirectoryTreatsCaseDifferingPathAsOrdinalMiss()
        {
            ContextHistory context = new("Context");
            DirectoryUsageData existingDirectory = context.GetOrAddDirectory("Assets/Shared");

            DirectoryUsageData caseDifferingDirectory = context.GetOrAddDirectory("assets/shared");

            Assert.AreNotSame(existingDirectory, caseDifferingDirectory);
            Assert.AreEqual(2, context.directories.Count);
            Assert.AreEqual("assets/shared", caseDifferingDirectory.path);
        }

        [Test]
        public void GetOrAddContextReturnsFirstMatchAndAddsOnMiss()
        {
            ToolHistory tool = new("Tool");
            ContextHistory firstContext = new("Context");
            ContextHistory secondContext = new("Context");
            tool.contexts.Add(firstContext);
            tool.contexts.Add(secondContext);

            ContextHistory foundContext = tool.GetOrAddContext("Context");

            Assert.AreSame(firstContext, foundContext);
            Assert.AreEqual(2, tool.contexts.Count);

            ContextHistory addedContext = tool.GetOrAddContext("NewContext");

            Assert.AreEqual(3, tool.contexts.Count);
            Assert.AreSame(addedContext, tool.contexts[2]);
            Assert.AreEqual("NewContext", addedContext.contextKey);
        }

        [Test]
        public void GetOrAddContextTreatsCaseDifferingKeyAsOrdinalMiss()
        {
            ToolHistory tool = new("Tool");
            ContextHistory existingContext = tool.GetOrAddContext("Context");

            ContextHistory caseDifferingContext = tool.GetOrAddContext("context");

            Assert.AreNotSame(existingContext, caseDifferingContext);
            Assert.AreEqual(2, tool.contexts.Count);
            Assert.AreEqual("context", caseDifferingContext.contextKey);
        }

        [Test]
        public void GetPathsReturnsEmptyForUnknownOrCaseDifferingToolOrContext()
        {
            PersistentDirectorySettings settings = Track(
                ScriptableObject.CreateInstance<PersistentDirectorySettings>()
            );
            settings.RecordPath("KnownTool", "KnownContext", "Assets/Known");

            DirectoryUsageData[] unknownToolPaths = settings.GetPaths(
                "UnknownTool",
                "KnownContext"
            );
            Assert.IsTrue(unknownToolPaths != null);
            Assert.AreEqual(0, unknownToolPaths.Length);

            DirectoryUsageData[] unknownContextPaths = settings.GetPaths(
                "KnownTool",
                "UnknownContext"
            );
            Assert.AreEqual(0, unknownContextPaths.Length);

            DirectoryUsageData[] caseDifferingToolPaths = settings.GetPaths(
                "knowntool",
                "KnownContext"
            );
            Assert.AreEqual(0, caseDifferingToolPaths.Length);

            DirectoryUsageData[] caseDifferingContextPaths = settings.GetPaths(
                "KnownTool",
                "knowncontext"
            );
            Assert.AreEqual(0, caseDifferingContextPaths.Length);
        }

        [Test]
        public void RecordPathTreatsCaseDifferingToolAndContextAsDistinct()
        {
            PersistentDirectorySettings settings = Track(
                ScriptableObject.CreateInstance<PersistentDirectorySettings>()
            );

            settings.RecordPath("CaseTool", "CaseContext", "Assets/Shared");
            settings.RecordPath("casetool", "CaseContext", "Assets/Shared");
            settings.RecordPath("CaseTool", "casecontext", "Assets/Shared");
            settings.RecordPath("CaseTool", "CaseContext", "Assets/Shared");

            DirectoryUsageData[] exactPaths = settings.GetPaths("CaseTool", "CaseContext");
            Assert.AreEqual(1, exactPaths.Length);
            Assert.AreEqual(2, exactPaths[0].count);

            DirectoryUsageData[] caseDifferingToolPaths = settings.GetPaths(
                "casetool",
                "CaseContext"
            );
            Assert.AreEqual(1, caseDifferingToolPaths.Length);
            Assert.AreEqual(1, caseDifferingToolPaths[0].count);

            DirectoryUsageData[] caseDifferingContextPaths = settings.GetPaths(
                "CaseTool",
                "casecontext"
            );
            Assert.AreEqual(1, caseDifferingContextPaths.Length);
            Assert.AreEqual(1, caseDifferingContextPaths[0].count);
        }

        [Test]
        public void MergeSettingsAddsNewToolContextAndDirectoryForOrdinalMisses()
        {
            PersistentDirectorySettings target = Track(
                ScriptableObject.CreateInstance<PersistentDirectorySettings>()
            );
            target.RecordPath("Tool", "ExistingContext", "Assets/Existing");

            PersistentDirectorySettings other = Track(
                ScriptableObject.CreateInstance<PersistentDirectorySettings>()
            );
            other.RecordPath("Tool", "NewContext", "Assets/New");
            other.RecordPath("tool", "ExistingContext", "Assets/CaseToolPath");
            other.RecordPath("Tool", "existingcontext", "Assets/CaseContextPath");
            other.RecordPath("Tool", "ExistingContext", "Assets/existing");

            PersistentDirectorySettings.MergeSettings(target, other, "other", null);

            DirectoryUsageData[] newContextPaths = target.GetPaths("Tool", "NewContext");
            Assert.AreEqual(1, newContextPaths.Length);
            Assert.AreEqual("Assets/New", newContextPaths[0].path);

            DirectoryUsageData[] caseDifferingToolPaths = target.GetPaths(
                "tool",
                "ExistingContext"
            );
            Assert.AreEqual(1, caseDifferingToolPaths.Length);
            Assert.AreEqual("Assets/CaseToolPath", caseDifferingToolPaths[0].path);

            DirectoryUsageData[] caseDifferingContextPaths = target.GetPaths(
                "Tool",
                "existingcontext"
            );
            Assert.AreEqual(1, caseDifferingContextPaths.Length);
            Assert.AreEqual("Assets/CaseContextPath", caseDifferingContextPaths[0].path);

            DirectoryUsageData[] mergedPaths = target.GetPaths("Tool", "ExistingContext");
            Assert.AreEqual(2, mergedPaths.Length);
            bool foundExactPath = false;
            bool foundCaseDifferingPath = false;
            foreach (DirectoryUsageData mergedPath in mergedPaths)
            {
                if (string.Equals(mergedPath.path, "Assets/Existing", StringComparison.Ordinal))
                {
                    foundExactPath = true;
                    Assert.AreEqual(1, mergedPath.count);
                }
                else if (
                    string.Equals(mergedPath.path, "Assets/existing", StringComparison.Ordinal)
                )
                {
                    foundCaseDifferingPath = true;
                    Assert.AreEqual(1, mergedPath.count);
                }
            }
            Assert.IsTrue(foundExactPath);
            Assert.IsTrue(foundCaseDifferingPath);
        }
    }
#endif
}
