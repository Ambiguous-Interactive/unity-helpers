// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

/*
    This real implicit hierarchy requires committed inherited-subtype field numbers, just as a consumer’s
    hierarchy does.
*/
[assembly: WallstopStudios.UnityHelpers.Core.Serialization.WallstopProto.WProtoSubtypeTag(
    "WallstopStudios.UnityHelpers.Tests.Editor.Tools.ClassificationLeaf",
    typeof(WallstopStudios.UnityHelpers.Tests.Editor.Tools.ClassificationRoot),
    100
)]
[assembly: WallstopStudios.UnityHelpers.Core.Serialization.WallstopProto.WProtoSubtypeTag(
    "WallstopStudios.UnityHelpers.Tests.Editor.Tools.ClassificationGrandchild",
    typeof(WallstopStudios.UnityHelpers.Tests.Editor.Tools.ClassificationLeaf),
    101
)]

namespace WallstopStudios.UnityHelpers.Tests.Editor.Tools
{
    using System;
    using System.Collections.Generic;
    using System.IO;
    using NUnit.Framework;
    using UnityEditor.Build;
    using UnityEngine;
    using WallstopStudios.UnityHelpers.Core.DataStructure.Adapters;
    using WallstopStudios.UnityHelpers.Core.Serialization.WallstopProto;
    using WallstopStudios.UnityHelpers.Editor.Tools;
    using WallstopStudios.UnityHelpers.Tests.Core;

    /// <summary>
    /// Pins the assigner's classification against the generator's, because they have drifted three
    /// times and a comment saying they must agree has not been enough.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The two answer one question -- "is this type serialized, and can this base hold it" -- from
    /// two worlds: the generator from Roslyn symbols at compile time, this from reflection in the
    /// editor. The generator's answer decides which types DEMAND a field number; this one decides
    /// which types GET one. A disagreement is therefore never cosmetic. In one direction a type
    /// sits at <c>WPROTO041</c> with nothing able to clear it; in the other the assigner writes a
    /// manifest entry for a pair the generator refuses.
    /// </para>
    /// <para>
    /// The closed-generic case is the one review caught and is worth stating plainly: a constructed
    /// <c>Cache&lt;List&lt;float&gt;&gt;</c> is neither an open definition nor does it contain
    /// generic parameters, so the obvious reflection predicates let it through. The manifest writes
    /// its base as <c>typeof(...)</c> from a CLR <c>FullName</c>, and a constructed generic's full
    /// name carries backticks and <c>[[...]]</c> -- so an automatic pass would have written a file
    /// that does not compile.
    /// </para>
    /// </remarks>
    [TestFixture]
    public sealed class WProtoSubtypeTagAssignerClassificationTests : CommonTestBase
    {
        private const string OwnerTokenVariable = "WALLSTOP_PROTO_OWNER_CONFLICT_TOKEN";
        private const string OwnerProjectVariable = "WALLSTOP_PROTO_OWNER_CONFLICT_PROJECT";
        private const string OwnerMarkerFile = ".proto-owner-acceptance";
        private const string FirstOwnerAssembly =
            "WallstopStudios.UnityHelpers.Acceptance.Consumer";
        private const string SecondOwnerAssembly =
            "WallstopStudios.UnityHelpers.Acceptance.Sibling";

        private static Dictionary<string, string> ReadAcceptanceSources(string directory)
        {
            Dictionary<string, string> files = new Dictionary<string, string>(
                StringComparer.Ordinal
            );
            foreach (
                string path in Directory.EnumerateFiles(
                    directory,
                    "*.cs",
                    SearchOption.AllDirectories
                )
            )
            {
                files.Add(path, File.ReadAllText(path));
            }
            return files;
        }

        [TestCase(null, null, TestName = "ManifestOwner.Directory.Null.ReturnsNone")]
        [TestCase("", null, TestName = "ManifestOwner.Directory.Empty.ReturnsNone")]
        [TestCase(" ", null, TestName = "ManifestOwner.Directory.Space.ReturnsNone")]
        [TestCase(
            "\t\r\n",
            null,
            TestName = "ManifestOwner.Directory.ControlWhitespace.ReturnsNone"
        )]
        [TestCase(
            "\u2003",
            null,
            TestName = "ManifestOwner.Directory.UnicodeWhitespace.ReturnsNone"
        )]
        [TestCase(
            "Assets/ Game",
            "Assets/ Game/Game.asmdef",
            TestName = "ManifestOwner.Directory.LeadingSpace.RemainsLiteral"
        )]
        [TestCase(
            "Assets/Game ",
            "Assets/Game /Game.asmdef",
            TestName = "ManifestOwner.Directory.TrailingSpace.RemainsLiteral"
        )]
        public void ManifestOwnershipRejectsBlankDirectoriesAndPreservesLiteralSpaces(
            string directory,
            string expected
        )
        {
            string claimant = WProtoSubtypeTagManifestFile.AssemblyDefinitionClaiming(
                directory,
                new[] { directory + "/Game.asmdef" }
            );
            Assert.AreEqual(expected, claimant);
        }

        [Test]
        public void AnOccupiedManifestPathIsUnreadableWithoutThrowing()
        {
            string root = Path.Combine(
                Path.GetTempPath(),
                nameof(WProtoSubtypeTagAssignerClassificationTests),
                Guid.NewGuid().ToString("N")
            );
            string path = Path.Combine(root, WProtoSubtypeTagAssigner.ManifestFileName);
            Assert.IsTrue(WProtoSubtypeTagAssigner.ReadIfPresent(path, out string failure) == null);
            Assert.IsTrue(failure == null);

            Directory.CreateDirectory(path);
            try
            {
                Assert.IsTrue(WProtoSubtypeTagAssigner.ReadIfPresent(path, out failure) == null);
                StringAssert.Contains(path, failure);
            }
            finally
            {
                Directory.Delete(root, true);
            }
        }

        [Test]
        public void NativeSiblingOwnersRefuseAssignmentAndThePlayerBuildGate()
        {
            string token = Environment.GetEnvironmentVariable(OwnerTokenVariable);
            if (string.IsNullOrEmpty(token))
            {
                Assert.Ignore("Requires the owned native serialization acceptance project.");
            }
            Assert.IsTrue(Guid.TryParseExact(token, "N", out Guid _));
            string project = Path.GetFullPath(Path.Combine(Application.dataPath, ".."));
            Assert.AreEqual(
                Path.GetFullPath(Environment.GetEnvironmentVariable(OwnerProjectVariable)),
                project
            );
            string marker = Path.Combine(project, OwnerMarkerFile);
            Assert.IsTrue(File.Exists(marker));
            Assert.AreEqual(token, File.ReadAllText(marker));
            string subjects = Path.Combine(Application.dataPath, "SerializationAcceptance");
            Dictionary<string, string> before = ReadAcceptanceSources(subjects);
            Assert.IsTrue(3 <= before.Count);

            WProtoSubtypeTagAssigner.Report report = WProtoSubtypeTagAssigner.Run(true);
            Assert.IsTrue(report.Failed);
            Assert.IsEmpty(report.Written);
            string failure = string.Join("\n", report.Failures);
            StringAssert.Contains(FirstOwnerAssembly, failure);
            StringAssert.Contains(SecondOwnerAssembly, failure);
            Dictionary<string, string> after = ReadAcceptanceSources(subjects);
            CollectionAssert.AreEquivalent(before.Keys, after.Keys);
            foreach (KeyValuePair<string, string> pair in before)
            {
                Assert.IsTrue(after.TryGetValue(pair.Key, out string actual));
                Assert.AreEqual(pair.Value, actual);
            }

            WProtoSubtypeTagBuildGate gate = new WProtoSubtypeTagBuildGate();
            BuildFailedException refusal = Assert.Throws<BuildFailedException>(() =>
                gate.OnPreprocessBuild(null)
            );
            StringAssert.Contains(FirstOwnerAssembly, refusal.Message);
            StringAssert.Contains(SecondOwnerAssembly, refusal.Message);
        }

        /// <summary>
        /// A closed generic base is refused, so no manifest entry can name one.
        /// </summary>
        /// <remarks>
        /// <c>SerializableDictionary.Cache&lt;T&gt;</c> is the shape every consumer of a cache-boxed
        /// dictionary writes, so this is the common case rather than a corner.
        /// </remarks>
        [Test]
        public void AClosedGenericBaseCannotCarryASubtype()
        {
            Assert.IsFalse(
                WProtoSubtypeTagAssigner.CanCarrySubtype(
                    typeof(SerializableDictionary.Cache<List<float>>),
                    typeof(ClassificationCacheBox)
                ),
                "a constructed generic is as many types as it has closures; one field number cannot identify it"
            );
        }

        [Test]
        public void AnOpenGenericBaseCannotCarryASubtype()
        {
            Assert.IsFalse(
                WProtoSubtypeTagAssigner.CanCarrySubtype(
                    typeof(SerializableDictionary.Cache<>),
                    typeof(ClassificationCacheBox)
                )
            );
        }

        [Test]
        public void AGenericSubtypeCannotBeCarried()
        {
            Assert.IsFalse(
                WProtoSubtypeTagAssigner.CanCarrySubtype(
                    typeof(ClassificationRoot),
                    typeof(ClassificationGenericLeaf<int>)
                )
            );
        }

        [Test]
        public void ANonGenericPairInOneAssemblyCanBeCarried()
        {
            Assert.IsTrue(
                WProtoSubtypeTagAssigner.CanCarrySubtype(
                    typeof(ClassificationRoot),
                    typeof(ClassificationLeaf)
                )
            );
        }

        /// <summary>
        /// A generated extension body does not make an unrelated type a subtype.
        /// </summary>
        [Test]
        public void AnUnrelatedTypeCannotBeCarried()
        {
            Assert.IsFalse(
                WProtoSubtypeTagAssigner.CanCarrySubtype(typeof(ClassificationRoot), typeof(string))
            );
        }

        [Test]
        public void AGeneratedExternalBaseCarriesAConsumerSubtype()
        {
            Assert.AreNotEqual(
                typeof(WProtoClassificationBase).Assembly,
                typeof(ClassificationExternalLeaf).Assembly
            );
            Assert.IsTrue(
                WProtoSubtypeTagAssigner.CanCarrySubtype(
                    typeof(WProtoClassificationBase),
                    typeof(ClassificationExternalLeaf)
                )
            );
            Assert.IsTrue(
                WProtoSubtypeTagAssigner.IsSerializedContract(typeof(ClassificationExternalLeaf))
            );
        }

        [Test]
        public void ADeclaredContractIsSerialized()
        {
            Assert.IsTrue(
                WProtoSubtypeTagAssigner.IsSerializedContract(typeof(ClassificationRoot))
            );
        }

        /// <summary>
        /// Deriving from a contract IS the declaration, transitively.
        /// </summary>
        [Test]
        public void AnInheritedContractIsSerializedThroughAnImplicitMiddle()
        {
            Assert.IsTrue(
                WProtoSubtypeTagAssigner.IsSerializedContract(typeof(ClassificationLeaf))
            );
            Assert.IsTrue(
                WProtoSubtypeTagAssigner.IsSerializedContract(typeof(ClassificationGrandchild))
            );
        }

        /// <summary>
        /// The opt-out stops the walk rather than excluding one type.
        /// </summary>
        [Test]
        public void TheOptOutStopsTheWalkForDescendantsToo()
        {
            Assert.IsFalse(
                WProtoSubtypeTagAssigner.IsSerializedContract(typeof(ClassificationOptedOut))
            );
            Assert.IsFalse(
                WProtoSubtypeTagAssigner.IsSerializedContract(typeof(ClassificationBelowOptOut)),
                "a subclass of an opted-out type has no serialized ancestor between it and the contract"
            );
        }

        /// <summary>
        /// A cache box is not serialized: its only path to a contract runs through a generic.
        /// </summary>
        /// <remarks>
        /// The other half of the closed-generic fix. Were this true, every consumer's cache box
        /// would be inventoried and asked for <c>partial</c>.
        /// </remarks>
        [Test]
        public void ACacheBoxIsNotSerialized()
        {
            Assert.IsFalse(
                WProtoSubtypeTagAssigner.IsSerializedContract(typeof(ClassificationCacheBox))
            );
        }

        [Test]
        public void APlainTypeIsNotSerialized()
        {
            Assert.IsFalse(
                WProtoSubtypeTagAssigner.IsSerializedContract(typeof(ClassificationUnrelated))
            );
        }
    }

    /// <summary>A declared contract, the root of the fixture hierarchy.</summary>
    /// <remarks>
    /// At namespace scope rather than nested in the fixture, because the generated formatter is a
    /// nested type and <c>WPROTO001</c> requires <c>partial</c> on <b>every</b> enclosing type. A
    /// `[TestFixture]` is not partial, so a contract inside one cannot be generated for.
    /// </remarks>
    [WProtoContract]
    internal partial class ClassificationRoot { }

    /// <summary>An implicit subtype: it inherits its contract by deriving from one.</summary>
    internal partial class ClassificationLeaf : ClassificationRoot { }

    /// <summary>A subclass of an implicit subtype, which inherits it too.</summary>
    internal partial class ClassificationGrandchild : ClassificationLeaf { }

    /// <summary>A generic subtype, which no single field number can identify.</summary>
    internal sealed partial class ClassificationGenericLeaf<T> : ClassificationRoot { }

    /// <summary>An opted-out subclass.</summary>
    [WProtoNotSerialized]
    internal partial class ClassificationOptedOut : ClassificationRoot { }

    /// <summary>A subclass below the opt-out, which is not serialized either.</summary>
    internal sealed partial class ClassificationBelowOptOut : ClassificationOptedOut { }

    /// <summary>A cache box of the shape the documentation tells every consumer to write.</summary>
    internal sealed class ClassificationCacheBox : SerializableDictionary.Cache<List<float>> { }

    /// <summary>A type with no relationship to any contract.</summary>
    internal sealed class ClassificationUnrelated { }

    [WProtoSubtype(typeof(WProtoClassificationBase), 200)]
    internal sealed partial class ClassificationExternalLeaf : WProtoClassificationBase { }
}
