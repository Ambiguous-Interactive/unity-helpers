// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Tests.Editor.Validation
{
    using System;
    using System.Collections.Generic;
    using NUnit.Framework;
    using WallstopStudios.UnityHelpers.Editor.Validation;

    [TestFixture]
    public sealed class AuthoredAssetYamlFieldTests
    {
        private static AuthoredAssetDocument Document(params string[] fields)
        {
            List<string> lines = new List<string> { "--- !u!114 &7", "MonoBehaviour:" };
            lines.AddRange(fields);
            IReadOnlyList<AuthoredAssetDocument> documents = AuthoredAssetYaml.ReadDocuments(lines);
            Assert.That(documents.Count, Is.EqualTo(1));
            return documents[0];
        }

        private static void AssertOnlyTheDirectFields(AuthoredAssetDocument document)
        {
            foreach (
                (string field, string expected) in new[]
                {
                    ("near clip plane", "0.3"),
                    ("nearClip", "7"),
                }
            )
            {
                Assert.That(
                    AuthoredAssetYaml.TryGetField(document, field, out string value),
                    Is.True
                );
                Assert.That(value, Is.EqualTo(expected));
                Assert.That(
                    AuthoredAssetYaml.TryGetOnlyField(document, field, out value),
                    Is.True,
                    $"Scalar text was read as {field}."
                );
                Assert.That(value, Is.EqualTo(expected));
            }
        }

        [TestCase("value", TestName = "DirectField.ExactName.ReadsValue")]
        [TestCase("value:", TestName = "DirectField.TrailingColon.ReadsValue")]
        public void DirectFieldDoesNotReadNestedNames(string field)
        {
            AuthoredAssetDocument document = Document(
                "  nested:",
                "    value: child",
                "  value: root"
            );
            Assert.That(AuthoredAssetYaml.TryGetField(document, field, out string value), Is.True);
            Assert.That(value, Is.EqualTo("root"));
            Assert.That(AuthoredAssetYaml.Field(document, field), Is.EqualTo("root"));
        }

        [TestCase("near clip plane", "0.3")]
        [TestCase("near clip plane:", "0.3")]
        [TestCase("near_clip_plane", "5")]
        [TestCase("near_clip_plane:", "5")]
        [TestCase("far clip plane", "1000")]
        [TestCase("far clip plane:", "1000")]
        [TestCase("m_Depth:", "-1")]
        public void KeysThatContainSpacesAreReadExactly(string field, string expected)
        {
            AuthoredAssetDocument document = AuthoredAssetYaml.ReadDocuments(
                new[]
                {
                    "--- !u!20 &24",
                    "Camera:",
                    "  near clip plane: 0.3",
                    "  near_clip_plane: 5",
                    "  far clip plane: 1000",
                    "  m_Depth: -1",
                }
            )[0];

            Assert.That(document.Entries, Has.Count.EqualTo(4));
            Assert.That(AuthoredAssetYaml.TryGetField(document, field, out string value), Is.True);
            Assert.That(value, Is.EqualTo(expected));
            Assert.That(AuthoredAssetYaml.TryGetOnlyField(document, field, out value), Is.True);
            Assert.That(value, Is.EqualTo(expected));
            Assert.That(
                AuthoredAssetYaml.TryGetOnlyDirectEntry(
                    document,
                    field,
                    out AuthoredAssetEntry entry
                ),
                Is.True
            );
            Assert.That(entry.InlineValue, Is.EqualTo(expected));
        }

        [TestCase("near_clip_plane")]
        [TestCase("nearclipplane")]
        [TestCase("near  clip plane")]
        [TestCase(" near clip plane")]
        [TestCase("near clip plane ")]
        [TestCase("Near clip plane")]
        [TestCase("near clip")]
        [TestCase("clip plane")]
        public void ASpacedKeyMatchesNoOtherSpelling(string field)
        {
            AuthoredAssetDocument document = Document("  near clip plane: 0.3");

            Assert.That(document.Entries, Has.Count.EqualTo(1));
            Assert.That(AuthoredAssetYaml.TryGetField(document, field, out string value), Is.False);
            Assert.That(value, Is.Empty);
            Assert.That(AuthoredAssetYaml.TryGetOnlyField(document, field, out value), Is.False);
            Assert.That(value, Is.Empty);
        }

        [Test]
        public void ARepeatedSpacedKeyFollowsTheDirectAndUniqueRules()
        {
            AuthoredAssetDocument repeated = Document(
                "  overrides:",
                "  - near clip plane: 1",
                "    far clip plane: 2",
                "  nested:",
                "    near clip plane: 3",
                "  near clip plane: 0.3"
            );
            Assert.That(
                AuthoredAssetYaml.TryGetField(repeated, "near clip plane", out string value),
                Is.True
            );
            Assert.That(value, Is.EqualTo("0.3"));
            Assert.That(
                AuthoredAssetYaml.TryGetOnlyDirectEntry(
                    repeated,
                    "near clip plane",
                    out AuthoredAssetEntry entry
                ),
                Is.True
            );
            Assert.That(entry.LineNumber, Is.EqualTo(8));
            Assert.That(
                AuthoredAssetYaml.TryGetOnlyField(repeated, "near clip plane", out value),
                Is.False
            );
            Assert.That(value, Is.Empty);
            Assert.That(
                AuthoredAssetYaml.TryGetField(repeated, "far clip plane", out value),
                Is.False
            );
            Assert.That(value, Is.Empty);
            Assert.That(
                AuthoredAssetYaml.TryGetOnlyField(repeated, "far clip plane", out value),
                Is.True
            );
            Assert.That(value, Is.EqualTo("2"));

            AuthoredAssetDocument direct = Document(
                "  near clip plane: first",
                "  near clip plane: second"
            );
            Assert.That(AuthoredAssetYaml.Field(direct, "near clip plane:"), Is.EqualTo("first"));
            Assert.That(
                AuthoredAssetYaml.TryGetOnlyField(direct, "near clip plane", out value),
                Is.False
            );
        }

        [Test]
        public void TextInsideABlockScalarIsNeverAField(
            [Values(
                "  caption: ",
                "  caption text: ",
                "  'caption': ",
                "  'caption text': ",
                "  'caption: text': ",
                "  \"caption text\": ",
                "  caption (text): ",
                "  captions:\n  - ",
                "  captions:\n  - caption text: ",
                "  captions:\n  - 'caption text': ",
                "  captions:\n  - - ",
                "  captions:\n  - - caption text: "
            )]
                string opening,
            [Values("|", "|-", "|+", "|2", "|2-", "|-2", ">", ">-", ">+", ">2", "| # note")]
                string indicator
        )
        {
            List<string> lines = new List<string>((opening + indicator).Split('\n'))
            {
                "        near clip plane: 9",
                "",
                "         nearClip: 9",
                "        - near clip plane: 9",
                "  near clip plane: 0.3",
                "  nearClip: 7",
            };

            AssertOnlyTheDirectFields(Document(lines.ToArray()));
        }

        [Test]
        public void ANestedItemAfterABlockScalarItemIsStillRead()
        {
            AuthoredAssetDocument document = Document(
                "  captions:",
                "  - - |",
                "      near clip plane: 9",
                "    - near clip plane: 0.3"
            );

            Assert.That(
                AuthoredAssetYaml.TryGetOnlyField(document, "near clip plane", out string value),
                Is.True
            );
            Assert.That(value, Is.EqualTo("0.3"));
        }

        [Test]
        public void TextThatContinuesAQuotedScalarIsNeverAField(
            [Values(
                "  caption: ",
                "  caption text: ",
                "  'caption text': ",
                "  captions:\n  - ",
                "  captions:\n  - caption text: "
            )]
                string opening,
            [Values("\"The \\\"camera\\\"|with", "\"The path \\\\ and\\", "'It''s with", "'", "\"")]
                string firstLine
        )
        {
            string quote = firstLine.Substring(0, 1);
            List<string> lines = new List<string>((opening + firstLine).Split('\n'))
            {
                "        near clip plane: 9",
                "",
                "        nearClip: 9" + quote,
                "  near clip plane: 0.3",
                "  nearClip: 7",
            };

            AssertOnlyTheDirectFields(Document(lines.ToArray()));
        }

        [TestCase("  caption text: \"closed\"")]
        [TestCase("  caption text: 'It''s closed'")]
        [TestCase("  caption text: \"a \\\"quote\\\"\"")]
        [TestCase("  caption text: ''")]
        [TestCase("  caption text: not | a block")]
        [TestCase("  caption text: don't")]
        public void AFinishedScalarDoesNotHideTheKeysBelowIt(string caption)
        {
            AuthoredAssetDocument document = Document(caption, "    deeper key: 9");

            Assert.That(document.Entries, Has.Count.EqualTo(2));
            Assert.That(
                AuthoredAssetYaml.TryGetOnlyField(document, "deeper key", out string value),
                Is.True
            );
            Assert.That(value, Is.EqualTo("9"));
        }

        [Test]
        public void AQuotedKeyThatContainsASpaceIsNotRead()
        {
            AuthoredAssetDocument document = Document(
                "  'near clip plane': 1",
                "  \"far clip plane\": 2",
                "  'depth': 3"
            );

            Assert.That(document.Entries, Has.Count.EqualTo(1));
            Assert.That(AuthoredAssetYaml.Field(document, "depth"), Is.EqualTo("3"));
            foreach (string field in new[] { "near clip plane", "'near clip plane'" })
            {
                Assert.That(
                    AuthoredAssetYaml.TryGetField(document, field, out string value),
                    Is.False
                );
                Assert.That(value, Is.Empty);
            }
        }

        [Test]
        public void SpacedKeysWorkWithDescentAndBlockReads()
        {
            string[] lines =
            {
                "--- !u!114 &7",
                "MonoBehaviour:",
                "  view rect:",
                "    min size: 1",
                "    max size: 2",
                "  layer names:",
                "  - first",
                "  - note text: |",
                "      - hidden",
                "  - 'note text': >-",
                "      - hidden",
            };
            AuthoredAssetDocument document = AuthoredAssetYaml.ReadDocuments(lines)[0];

            Assert.That(document.TryGetEntry("view rect", out AuthoredAssetEntry parent), Is.True);
            Assert.That(
                AuthoredAssetYaml.TryDescend(
                    document,
                    parent,
                    "max size:",
                    out AuthoredAssetEntry child
                ),
                Is.True
            );
            Assert.That(child.InlineValue, Is.EqualTo("2"));
            Assert.That(
                AuthoredAssetYaml.ValueWithDirectChildren(document, "view rect"),
                Is.EqualTo("1 2")
            );
            Assert.That(
                AuthoredAssetYaml.ReadBlockItems(lines, document, "layer names"),
                Has.Count.EqualTo(3)
            );
            Assert.That(
                AuthoredAssetYaml.CountBlockItems(lines, document, "layer names"),
                Is.EqualTo(3)
            );
        }

        [TestCase(null, TestName = "Field.NullName.FailsSoft")]
        [TestCase("", TestName = "Field.EmptyName.FailsSoft")]
        [TestCase(":", TestName = "Field.BareColon.FailsSoft")]
        [TestCase("absent", TestName = "Field.MissingName.FailsSoft")]
        public void MissingFieldReturnsEmpty(string field)
        {
            AuthoredAssetDocument document = Document("  nested:", "    value: child");
            Assert.That(AuthoredAssetYaml.TryGetField(document, field, out string value), Is.False);
            Assert.That(value, Is.EqualTo(string.Empty));
            Assert.That(AuthoredAssetYaml.TryGetOnlyField(document, field, out value), Is.False);
            Assert.That(value, Is.EqualTo(string.Empty));
            Assert.That(AuthoredAssetYaml.Field(document, field), Is.EqualTo(string.Empty));
            Assert.That(
                AuthoredAssetYaml.TryGetOnlyDirectEntry(
                    document,
                    field,
                    out AuthoredAssetEntry entry
                ),
                Is.False
            );
            Assert.That(entry, Is.EqualTo(default(AuthoredAssetEntry)));
        }

        [Test]
        public void DirectFieldDoesNotFallBackToNestedOrLegacyName()
        {
            AuthoredAssetDocument document = Document(
                "  nested:",
                "    value: child",
                "  renamed: legacy"
            );
            Assert.That(
                AuthoredAssetYaml.TryGetField(document, "value", out string value),
                Is.False
            );
            Assert.That(value, Is.Empty);
            Assert.That(
                AuthoredAssetYaml.TryGetOnlyDirectEntry(
                    document,
                    "value",
                    out AuthoredAssetEntry entry
                ),
                Is.False
            );
            Assert.That(entry, Is.EqualTo(default(AuthoredAssetEntry)));
            Assert.That(AuthoredAssetYaml.TryGetField(document, "_renamed", out value), Is.False);
            Assert.That(value, Is.Empty);
        }

        [Test]
        public void DuplicateDirectFieldKeepsFirstButUniqueReadRefusesIt()
        {
            AuthoredAssetDocument document = Document("  value: first", "  value: second");
            Assert.That(AuthoredAssetYaml.Field(document, "value"), Is.EqualTo("first"));
            Assert.That(
                AuthoredAssetYaml.TryGetOnlyField(document, "value:", out string value),
                Is.False
            );
            Assert.That(value, Is.Empty);
            Assert.That(
                AuthoredAssetYaml.TryGetOnlyDirectEntry(
                    document,
                    "value:",
                    out AuthoredAssetEntry entry
                ),
                Is.False
            );
            Assert.That(entry, Is.EqualTo(default(AuthoredAssetEntry)));
        }

        [Test]
        public void UniqueReadSearchesAllDepthsAndRefusesAmbiguity()
        {
            AuthoredAssetDocument unique = Document("  nested:", "    value: child");
            Assert.That(
                AuthoredAssetYaml.TryGetOnlyField(unique, "value", out string value),
                Is.True
            );
            Assert.That(value, Is.EqualTo("child"));
            AuthoredAssetDocument duplicate = Document(
                "  value: root",
                "  nested:",
                "    value: child"
            );
            Assert.That(AuthoredAssetYaml.TryGetOnlyField(duplicate, "value", out value), Is.False);
            Assert.That(value, Is.Empty);
        }

        [Test]
        public void EmptyInlineValueIsPresent()
        {
            AuthoredAssetDocument document = Document("  empty:", "  sequence: []");
            Assert.That(
                AuthoredAssetYaml.TryGetField(document, "empty", out string empty),
                Is.True
            );
            Assert.That(empty, Is.Empty);
            Assert.That(AuthoredAssetYaml.TryGetOnlyField(document, "empty", out empty), Is.True);
            Assert.That(empty, Is.Empty);
            Assert.That(AuthoredAssetYaml.Field(document, "sequence"), Is.EqualTo("[]"));
        }

        [Test]
        public void BlockScalarTextIsNotParsedAsAField()
        {
            AuthoredAssetDocument document = Document(
                "  text: |",
                "    fake: not a field",
                "  actual: yes"
            );
            Assert.That(
                AuthoredAssetYaml.TryGetOnlyField(document, "fake", out string value),
                Is.False
            );
            Assert.That(value, Is.Empty);
            Assert.That(AuthoredAssetYaml.Field(document, "actual"), Is.EqualTo("yes"));
        }

        [Test]
        public void NullDocumentFailsSoft()
        {
            Assert.That(AuthoredAssetYaml.TryGetField(null, "value", out string value), Is.False);
            Assert.That(value, Is.Empty);
            Assert.That(AuthoredAssetYaml.TryGetOnlyField(null, "value", out value), Is.False);
            Assert.That(value, Is.Empty);
            Assert.That(AuthoredAssetYaml.Field(null, "value"), Is.Empty);
            Assert.That(AuthoredAssetYaml.ValueWithDirectChildren(null, "value"), Is.Empty);
            Assert.That(
                AuthoredAssetYaml.TryGetOnlyDirectEntry(
                    null,
                    "value",
                    out AuthoredAssetEntry entry
                ),
                Is.False
            );
            Assert.That(entry, Is.EqualTo(default(AuthoredAssetEntry)));
            Assert.That(
                AuthoredAssetYaml.TryDescend(null, default, "value", out AuthoredAssetEntry child),
                Is.False
            );
            Assert.That(child, Is.EqualTo(default(AuthoredAssetEntry)));
        }

        [Test]
        public void DescendReadsOnlyTheRequestedParentsDirectChild()
        {
            AuthoredAssetDocument document = Document(
                "  parent:",
                "    value: direct",
                "    nested:",
                "      value: deep",
                "  sibling:",
                "    value: other"
            );
            Assert.That(document.TryGetEntry("parent", out AuthoredAssetEntry parent), Is.True);
            Assert.That(
                AuthoredAssetYaml.TryDescend(
                    document,
                    parent,
                    "value:",
                    out AuthoredAssetEntry child
                ),
                Is.True
            );
            Assert.That(child.InlineValue, Is.EqualTo("direct"));
            Assert.That(
                AuthoredAssetYaml.TryDescend(
                    document,
                    parent,
                    "nested",
                    out AuthoredAssetEntry nested
                ),
                Is.True
            );
            Assert.That(
                AuthoredAssetYaml.TryDescend(document, nested, "value", out child),
                Is.True
            );
            Assert.That(child.InlineValue, Is.EqualTo("deep"));
        }

        [Test]
        public void DescendRefusesDuplicateChildNames()
        {
            AuthoredAssetDocument document = Document(
                "  parent:",
                "    value: first",
                "    value: second"
            );
            Assert.That(document.TryGetEntry("parent", out AuthoredAssetEntry parent), Is.True);
            Assert.That(
                AuthoredAssetYaml.TryDescend(
                    document,
                    parent,
                    "value",
                    out AuthoredAssetEntry child
                ),
                Is.False
            );
            Assert.That(child, Is.EqualTo(default(AuthoredAssetEntry)));
        }

        [Test]
        public void DescendRefusesAnEntryThatTheDocumentDoesNotOwn()
        {
            AuthoredAssetDocument document = Document("  parent:", "    value: direct");
            AuthoredAssetEntry fabricated = new AuthoredAssetEntry("other", "", 2, 3, 5);
            Assert.That(
                AuthoredAssetYaml.TryDescend(
                    document,
                    fabricated,
                    "value",
                    out AuthoredAssetEntry child
                ),
                Is.False
            );
            Assert.That(child, Is.EqualTo(default(AuthoredAssetEntry)));
        }

        [TestCase(null, TestName = "Descend.NullName.FailsSoft")]
        [TestCase("", TestName = "Descend.EmptyName.FailsSoft")]
        [TestCase("missing", TestName = "Descend.MissingChild.FailsSoft")]
        public void DescendMissingChildReturnsDefault(string field)
        {
            AuthoredAssetDocument document = Document("  parent:", "    value: direct");
            Assert.That(document.TryGetEntry("parent", out AuthoredAssetEntry parent), Is.True);
            Assert.That(
                AuthoredAssetYaml.TryDescend(document, parent, field, out AuthoredAssetEntry child),
                Is.False
            );
            Assert.That(child, Is.EqualTo(default(AuthoredAssetEntry)));
        }

        [Test]
        public void DirectChildrenIgnoreVersionAndDeeperValues()
        {
            AuthoredAssetDocument document = Document(
                "  vector:",
                "    serializedVersion: 2",
                "    x: 1",
                "    nested:",
                "      x: 99",
                "    y: 2",
                "  other: 9"
            );
            Assert.That(
                AuthoredAssetYaml.ValueWithDirectChildren(document, "vector:"),
                Is.EqualTo("1 2")
            );
            Assert.That(
                AuthoredAssetYaml.ValueWithDirectChildren(document, "other"),
                Is.EqualTo("9")
            );
            Assert.That(AuthoredAssetYaml.ValueWithDirectChildren(document, "missing"), Is.Empty);
            Assert.That(AuthoredAssetYaml.ValueWithDirectChildren(document, null), Is.Empty);
        }

        [TestCase(false, TestName = "DirectChildren.SequenceMapping.ExcludesElementKeys")]
        [TestCase(true, TestName = "DirectChildren.BareSequence.ExcludesElementKeys")]
        public void SequenceElementKeysAreNotDirectMappingChildren(bool bareMarker)
        {
            AuthoredAssetDocument document = bareMarker
                ? Document(
                    "  parent:",
                    "  -",
                    "    value: element",
                    "# comment does not end the sequence",
                    "    other: secondary",
                    "  sibling: root"
                )
                : Document(
                    "  parent:",
                    "  - value: element",
                    "# comment does not end the sequence",
                    "    other: secondary",
                    "  sibling: root"
                );
            Assert.That(document.TryGetEntry("parent", out AuthoredAssetEntry parent), Is.True);
            foreach (string field in new[] { "value", "other" })
            {
                Assert.That(
                    AuthoredAssetYaml.TryDescend(
                        document,
                        parent,
                        field,
                        out AuthoredAssetEntry child
                    ),
                    Is.False
                );
                Assert.That(child, Is.EqualTo(default(AuthoredAssetEntry)));
            }
            Assert.That(AuthoredAssetYaml.ValueWithDirectChildren(document, "parent"), Is.Empty);
        }

        [Test]
        public void MappingChildrenAfterNestedSequenceRemainDirectChildren()
        {
            AuthoredAssetDocument document = Document(
                "  parent:",
                "    items:",
                "    - value: element",
                "      other: secondary",
                "    direct: kept"
            );
            Assert.That(document.TryGetEntry("parent", out AuthoredAssetEntry parent), Is.True);
            Assert.That(document.TryGetEntry("items", out AuthoredAssetEntry items), Is.True);
            Assert.That(
                AuthoredAssetYaml.TryDescend(
                    document,
                    items,
                    "value",
                    out AuthoredAssetEntry child
                ),
                Is.False
            );
            Assert.That(
                AuthoredAssetYaml.TryDescend(document, parent, "direct", out child),
                Is.True
            );
            Assert.That(child.InlineValue, Is.EqualTo("kept"));
            Assert.That(
                AuthoredAssetYaml.ValueWithDirectChildren(document, "parent"),
                Is.EqualTo("kept")
            );
        }

        [TestCase(false)]
        [TestCase(true)]
        public void MappingInsideSequenceRetainsItsOwnDirectChildren(bool reconstructParent)
        {
            AuthoredAssetDocument document = Document(
                "  items:",
                "  - nested:",
                "      x: 3",
                "    peer: 4"
            );
            Assert.That(document.TryGetEntry("nested", out AuthoredAssetEntry nested), Is.True);
            if (reconstructParent)
            {
                AuthoredAssetEntry equivalent = new AuthoredAssetEntry(
                    nested.Key,
                    nested.InlineValue,
                    nested.Indent,
                    nested.LineNumber,
                    nested.EndLineNumber
                );
                Assert.That(equivalent, Is.EqualTo(nested));
                nested = equivalent;
            }
            Assert.That(
                AuthoredAssetYaml.TryDescend(document, nested, "x", out AuthoredAssetEntry child),
                Is.True
            );
            Assert.That(child.InlineValue, Is.EqualTo("3"));
        }

        [TestCase(0)]
        [TestCase(2)]
        public void DirectMappingChildrenContinueAfterComments(int commentIndent)
        {
            AuthoredAssetDocument document = Document(
                "  parent:",
                "    x: 1",
                new string(' ', commentIndent) + "# comment",
                "    y: 2",
                "  sibling: root"
            );
            Assert.That(document.TryGetEntry("parent", out AuthoredAssetEntry parent), Is.True);
            Assert.That(
                AuthoredAssetYaml.TryDescend(document, parent, "y", out AuthoredAssetEntry child),
                Is.True
            );
            Assert.That(child.InlineValue, Is.EqualTo("2"));
            Assert.That(
                AuthoredAssetYaml.ValueWithDirectChildren(document, "parent"),
                Is.EqualTo("1 2")
            );
        }

        [TestCase(0)]
        [TestCase(2)]
        [TestCase(4)]
        public void SequenceMappingChildrenContinueAfterComments(int commentIndent)
        {
            AuthoredAssetDocument document = Document(
                "  items:",
                "  - nested:",
                "      before: 1",
                new string(' ', commentIndent) + "# comment",
                "      after: 2",
                "    peer: 4"
            );
            Assert.That(document.TryGetEntry("nested", out AuthoredAssetEntry parent), Is.True);
            Assert.That(
                AuthoredAssetYaml.TryDescend(
                    document,
                    parent,
                    "after",
                    out AuthoredAssetEntry child
                ),
                Is.True
            );
            Assert.That(child.InlineValue, Is.EqualTo("2"));
        }

        [Test]
        public void SequenceEnumerationContinuesAfterColumnZeroComment()
        {
            string[] lines =
            {
                "--- !u!114 &7",
                "MonoBehaviour:",
                "  items:",
                "  - value: first",
                "# comment",
                "  - value: second",
                "  sibling: root",
            };
            IReadOnlyList<AuthoredAssetDocument> documents = AuthoredAssetYaml.ReadDocuments(lines);
            Assert.That(documents[0].TryGetEntry("items", out AuthoredAssetEntry parent), Is.True);
            int count = 0;
            foreach (
                AuthoredSequenceElement element in AuthoredAssetYaml.EnumerateSequenceElements(
                    lines,
                    parent
                )
            )
            {
                ++count;
            }
            Assert.That(count, Is.EqualTo(2));
        }

        [Test]
        public void SerializedNamesPreserveExactSpellingBeforeLegacyForm()
        {
            CollectionAssert.AreEqual(
                new[] { "_value:", "value:" },
                AuthoredAssetYaml.SerializedNames("_value:")
            );
            CollectionAssert.AreEqual(
                new[] { "value" },
                AuthoredAssetYaml.SerializedNames("value")
            );
            CollectionAssert.AreEqual(new[] { "_" }, AuthoredAssetYaml.SerializedNames("_"));
            CollectionAssert.IsEmpty(AuthoredAssetYaml.SerializedNames(null));
            CollectionAssert.IsEmpty(AuthoredAssetYaml.SerializedNames(string.Empty));
        }

        [Test]
        public void CandidateNamesReadTheFirstMatchingDirectFieldInOrder()
        {
            AuthoredAssetDocument document = Document("  _speed: 1", "  speed: 2");
            string[] exactFirst = { "_speed", "speed" };
            string[] legacyFirst = { "speed", "_speed" };

            Assert.That(
                AuthoredAssetYaml.TryGetFieldFromNames(document, exactFirst, out string exactValue),
                Is.True
            );
            Assert.That(exactValue, Is.EqualTo("1"));
            Assert.That(AuthoredAssetYaml.FieldFromNames(document, exactFirst), Is.EqualTo("1"));
            Assert.That(
                AuthoredAssetYaml.TryGetFieldFromNames(
                    document,
                    legacyFirst,
                    out string legacyValue
                ),
                Is.True
            );
            Assert.That(legacyValue, Is.EqualTo("2"));
            Assert.That(AuthoredAssetYaml.FieldFromNames(document, legacyFirst), Is.EqualTo("2"));
        }

        [Test]
        public void CandidateNamesReadLegacySpellingThroughSerializedNames()
        {
            AuthoredAssetDocument document = Document("  speed: 3");
            Assert.That(
                AuthoredAssetYaml.TryGetFieldFromNames(
                    document,
                    AuthoredAssetYaml.SerializedNames("_speed"),
                    out string value
                ),
                Is.True
            );
            Assert.That(value, Is.EqualTo("3"));
            Assert.That(
                AuthoredAssetYaml.FieldFromNames(
                    document,
                    AuthoredAssetYaml.SerializedNames("_speed")
                ),
                Is.EqualTo("3")
            );
        }

        [TestCase(null, TestName = "Candidates.Null.FailsSoft")]
        [TestCase(true, TestName = "Candidates.Empty.FailsSoft")]
        public void CandidateNamesFailSoftWhenNoneCanMatch(object candidates)
        {
            AuthoredAssetDocument document = Document("  speed: 3");
            IReadOnlyList<string> names = candidates == null ? null : Array.Empty<string>();
            Assert.That(
                AuthoredAssetYaml.TryGetFieldFromNames(document, names, out string value),
                Is.False
            );
            Assert.That(value, Is.Empty);
            Assert.That(AuthoredAssetYaml.FieldFromNames(document, names), Is.Empty);
            Assert.That(
                AuthoredAssetYaml.TryGetOnlyDirectEntryFromNames(
                    document,
                    names,
                    out AuthoredAssetEntry entry
                ),
                Is.False
            );
            Assert.That(entry, Is.EqualTo(default(AuthoredAssetEntry)));
        }

        [Test]
        public void NullLiteralFieldNameStillCompilesAndFailsSoft()
        {
            AuthoredAssetDocument document = Document("  value: 1");
            Assert.That(AuthoredAssetYaml.Field(document, null), Is.Empty);
            Assert.That(AuthoredAssetYaml.TryGetField(document, null, out string value), Is.False);
            Assert.That(value, Is.Empty);
        }

        [Test]
        public void CandidateNamesReadTheFirstDuplicateDirectField()
        {
            AuthoredAssetDocument document = Document("  speed: 1", "  speed: 2", "  legacy: 3");
            string[] names = { "speed", "legacy" };
            Assert.That(
                AuthoredAssetYaml.TryGetFieldFromNames(document, names, out string value),
                Is.True
            );
            Assert.That(value, Is.EqualTo("1"));
            Assert.That(AuthoredAssetYaml.FieldFromNames(document, names), Is.EqualTo("1"));
        }
    }
}
