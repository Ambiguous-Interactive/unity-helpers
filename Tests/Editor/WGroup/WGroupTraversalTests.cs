// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Tests.WGroup
{
#if UNITY_EDITOR
    using System;
    using System.Collections.Generic;
    using NUnit.Framework;
    using UnityEditor;
    using UnityEngine;
    using WallstopStudios.UnityHelpers.Core.Helper;
    using WallstopStudios.UnityHelpers.Editor.Utils.WGroup;
    using WallstopStudios.UnityHelpers.Tests.Core;
    using Object = UnityEngine.Object;

    /// <summary>Checks the order and visibility of fields in nested Inspector groups.</summary>
    [TestFixture]
    [Category("Slow")]
    [Category("Integration")]
    public sealed class WGroupTraversalTests : SynchronousEditorTestBase
    {
        private const string ScriptPath = "m_Script";

        private static WGroupDefinition RequireGroup(WGroupLayout layout, string name)
        {
            Assert.That(layout.TryGetGroup(name, out WGroupDefinition group), Is.True, name);
            return group;
        }

        private static List<string> VisiblePaths(
            WGroupLayout layout,
            WGroupDefinition closed = null
        )
        {
            List<string> paths = new();
            Visit(layout.Operations);
            return paths;

            void Visit(IReadOnlyList<WGroupDrawOperation> operations)
            {
                foreach (WGroupDrawOperation operation in operations)
                {
                    if (operation.Type == WGroupDrawOperationType.Group)
                    {
                        if (operation.Group != closed)
                        {
                            Visit(operation.Group.Content);
                        }
                    }
                    else if (!operation.IsHiddenInInspector)
                    {
                        paths.Add(operation.PropertyPath);
                    }
                }
            }
        }

        private static List<string> SerializedPaths(SerializedObject owner)
        {
            List<string> paths = new();
            using SerializedProperty iterator = owner.GetIterator();
            bool enterChildren = true;
            while (iterator.NextVisible(enterChildren))
            {
                enterChildren = false;
                string path = iterator.propertyPath;
                if (!string.Equals(path, ScriptPath, StringComparison.Ordinal))
                {
                    paths.Add(path);
                }
            }
            return paths;
        }

        /// <summary>Keeps each traversal independent of earlier selections.</summary>
        [SetUp]
        [TearDown]
        public void ClearLayoutCache()
        {
            WGroupLayoutBuilder.ClearCache();
        }

        /// <summary>Checks inherited and derived fields against the serialized order.</summary>
        [TestCase(false)]
        [TestCase(true)]
        public void InheritedGroupFollowsSerializedOrder(bool multiple)
        {
            using SerializedObject owner = Select<WGroupDerivedCharacter>(multiple);
            string identity = SerializedMemberNames.BackingFieldFor(
                nameof(WGroupCharacterBase.Identity)
            );
            const string Armor = nameof(WGroupCharacterBase.armor);
            const string Cost = nameof(WGroupDerivedCharacter.cost);
            const string Damage = nameof(WGroupDerivedCharacter.damage);
            const string Speed = nameof(WGroupDerivedCharacter.speed);
            List<string> paths = SerializedPaths(owner);
            Assert.That(paths, Is.EqualTo(new[] { identity, Armor, Cost, Damage, Speed }));

            WGroupLayout layout = WGroupLayoutBuilder.Build(owner, ScriptPath);
            WGroupDefinition combat = RequireGroup(layout, WGroupCharacterBase.Combat);
            WGroupDefinition attacks = RequireGroup(layout, WGroupDerivedCharacter.Attacks);

            Assert.That(combat.ChildGroups, Is.EqualTo(new[] { attacks }));
            Assert.That(combat.PropertyPaths, Is.EqualTo(new[] { Armor, Cost }));
            Assert.That(attacks.PropertyPaths, Is.EqualTo(new[] { Cost, Damage }));
            Assert.That(VisiblePaths(layout), Is.EqualTo(paths));
            Assert.That(
                VisiblePaths(layout, attacks),
                Is.EqualTo(new[] { identity, Armor, Speed })
            );
            Assert.That(VisiblePaths(layout, combat), Is.EqualTo(new[] { identity, Speed }));
            Assert.That(owner.hasModifiedProperties, Is.False);
        }

        /// <summary>Checks that repeated declarations share a single inclusion slot.</summary>
        [TestCase(false)]
        [TestCase(true)]
        public void RepeatedChildTakesOneParentSlot(bool multiple)
        {
            using SerializedObject owner = Select<WGroupRepeatedChildTarget>(multiple);
            WGroupLayout layout = WGroupLayoutBuilder.Build(owner, ScriptPath);
            WGroupDefinition parent = RequireGroup(layout, WGroupRepeatedChildTarget.Character);
            WGroupDefinition child = RequireGroup(layout, WGroupRepeatedChildTarget.Combat);
            const string Identity = nameof(WGroupRepeatedChildTarget.identity);
            const string Speed = nameof(WGroupRepeatedChildTarget.speed);
            const string Outside = nameof(WGroupRepeatedChildTarget.outside);

            Assert.That(child.Collapsible, Is.True);
            Assert.That(parent.DirectPropertyPaths, Is.EqualTo(new[] { Identity, Speed }));
            Assert.That(VisiblePaths(layout), Is.EqualTo(SerializedPaths(owner)));
            Assert.That(
                VisiblePaths(layout, child),
                Is.EqualTo(new[] { Identity, Speed, Outside })
            );
            Assert.That(owner.hasModifiedProperties, Is.False);
        }

        /// <summary>Checks that closing a nested group hides repeated ancestor fields.</summary>
        [TestCase(false)]
        [TestCase(true)]
        public void RepeatedAncestorsLeaveFieldsInsideTheirDeepestFoldout(bool multiple)
        {
            using SerializedObject owner = Select<WGroupRepeatedChainTarget>(multiple);
            WGroupLayout layout = WGroupLayoutBuilder.Build(owner, ScriptPath);
            WGroupDefinition character = RequireGroup(layout, WGroupRepeatedChainTarget.Character);
            WGroupDefinition combat = RequireGroup(layout, WGroupRepeatedChainTarget.Combat);
            WGroupDefinition attacks = RequireGroup(layout, WGroupRepeatedChainTarget.Attacks);
            const string Armor = nameof(WGroupRepeatedChainTarget.armor);
            const string Block = nameof(WGroupRepeatedChainTarget.block);
            const string Cost = nameof(WGroupRepeatedChainTarget.cost);
            const string Damage = nameof(WGroupRepeatedChainTarget.damage);
            const string Range = nameof(WGroupRepeatedChainTarget.range);
            const string Speed = nameof(WGroupRepeatedChainTarget.speed);
            const string Outside = nameof(WGroupRepeatedChainTarget.outside);

            Assert.That(VisiblePaths(layout), Is.EqualTo(SerializedPaths(owner)));
            Assert.That(character.DirectPropertyPaths, Is.EqualTo(new[] { Speed }));
            Assert.That(combat.DirectPropertyPaths, Is.EqualTo(new[] { Armor, Block }));
            Assert.That(attacks.DirectPropertyPaths, Is.EqualTo(new[] { Cost, Damage, Range }));
            Assert.That(
                VisiblePaths(layout, attacks),
                Is.EqualTo(new[] { Armor, Block, Speed, Outside })
            );
            Assert.That(VisiblePaths(layout, combat), Is.EqualTo(new[] { Speed, Outside }));
            Assert.That(WGroupLayoutBuilder.Build(owner, ScriptPath), Is.SameAs(layout));
            Assert.That(owner.hasModifiedProperties, Is.False);
        }

        /// <summary>Checks that sibling and independent groups keep their shared fields.</summary>
        [TestCase(false)]
        [TestCase(true)]
        public void RepeatedFieldsRemainInBothSiblingsAndTheIndependentGroup(bool multiple)
        {
            using SerializedObject owner = Select<WGroupSharedMemberTarget>(multiple);
            WGroupLayout layout = WGroupLayoutBuilder.Build(owner, ScriptPath);
            WGroupDefinition combat = RequireGroup(layout, WGroupSharedMemberTarget.Combat);
            WGroupDefinition primary = RequireGroup(layout, WGroupSharedMemberTarget.Primary);
            WGroupDefinition secondary = RequireGroup(layout, WGroupSharedMemberTarget.Secondary);
            WGroupDefinition summary = RequireGroup(layout, WGroupSharedMemberTarget.Summary);
            const string Cost = nameof(WGroupSharedMemberTarget.cost);
            const string Damage = nameof(WGroupSharedMemberTarget.damage);
            List<string> paths = SerializedPaths(owner);

            Assert.That(combat.ChildGroups, Is.EqualTo(new[] { primary, secondary }));
            Assert.That(combat.DirectPropertyPaths, Is.Empty);
            Assert.That(primary.DirectPropertyPaths, Is.EqualTo(paths));
            Assert.That(secondary.DirectPropertyPaths, Is.EqualTo(paths));
            Assert.That(summary.DirectPropertyPaths, Is.EqualTo(paths));
            Assert.That(
                VisiblePaths(layout),
                Is.EqualTo(new[] { Cost, Damage, Cost, Damage, Cost, Damage })
            );
            Assert.That(
                VisiblePaths(layout, primary),
                Is.EqualTo(new[] { Cost, Damage, Cost, Damage })
            );
            Assert.That(VisiblePaths(layout, combat), Is.EqualTo(paths));
            Assert.That(owner.hasModifiedProperties, Is.False);
        }

        /// <summary>Checks that groups starting on one field open and close independently.</summary>
        [TestCase(false)]
        [TestCase(true)]
        public void SharedFirstFieldReachesBothSiblingsInsideTheSameParent(bool multiple)
        {
            using SerializedObject owner = Select<WGroupSharedAnchorTarget>(multiple);
            WGroupLayout layout = WGroupLayoutBuilder.Build(owner, ScriptPath);
            WGroupDefinition combat = RequireGroup(layout, WGroupSharedAnchorTarget.Combat);
            WGroupDefinition primary = RequireGroup(layout, WGroupSharedAnchorTarget.Primary);
            WGroupDefinition secondary = RequireGroup(layout, WGroupSharedAnchorTarget.Secondary);
            const string Cost = nameof(WGroupSharedAnchorTarget.cost);
            const string Damage = nameof(WGroupSharedAnchorTarget.damage);
            const string Range = nameof(WGroupSharedAnchorTarget.range);
            const string Outside = nameof(WGroupSharedAnchorTarget.outside);

            Assert.That(combat.ChildGroups, Is.EqualTo(new[] { primary, secondary }));
            Assert.That(combat.DirectPropertyPaths, Is.Empty);
            Assert.That(
                VisiblePaths(layout),
                Is.EqualTo(new[] { Cost, Damage, Cost, Range, Outside })
            );
            Assert.That(VisiblePaths(layout, primary), Is.EqualTo(new[] { Cost, Range, Outside }));
            Assert.That(
                VisiblePaths(layout, secondary),
                Is.EqualTo(new[] { Cost, Damage, Outside })
            );
            Assert.That(VisiblePaths(layout, combat), Is.EqualTo(new[] { Outside }));
            Assert.That(owner.hasModifiedProperties, Is.False);
        }

        /// <summary>Checks that cached layouts bind to the active selection and array element.</summary>
        [Test]
        public void ReusingLayoutForMixedValuesEditsOnlyTheCurrentSelectionAndElement()
        {
            WGroupDerivedCharacter previous = CreateScriptableObject<WGroupDerivedCharacter>();
            WGroupLayout first;
            using (SerializedObject owner = new(previous))
            {
                first = WGroupLayoutBuilder.Build(owner, ScriptPath);
            }

            WGroupDerivedCharacter left = CreateScriptableObject<WGroupDerivedCharacter>();
            WGroupDerivedCharacter right = CreateScriptableObject<WGroupDerivedCharacter>();
            left.damage = new[] { 10, 20 };
            right.damage = new[] { 30, 40, 50 };
            using SerializedObject selection = new(new Object[] { left, right });
            WGroupLayout layout = WGroupLayoutBuilder.Build(selection, ScriptPath);
            Assert.That(layout, Is.SameAs(first));
            Assert.That(selection.hasModifiedProperties, Is.False);
            List<string> paths = VisiblePaths(layout);
            Assert.That(paths, Is.EqualTo(SerializedPaths(selection)));

            using SerializedProperty damage = selection.FindProperty(paths[3]);
            Assert.That(damage.propertyPath, Is.EqualTo(nameof(WGroupDerivedCharacter.damage)));
            using SerializedProperty element = damage.GetArrayElementAtIndex(1);
            Assert.That(element.hasMultipleDifferentValues, Is.True);
            element.intValue = 99;
            selection.ApplyModifiedPropertiesWithoutUndo();

            Assert.That(left.damage, Is.EqualTo(new[] { 10, 99 }));
            Assert.That(right.damage, Is.EqualTo(new[] { 30, 99, 50 }));
            Assert.That(previous.damage, Is.EqualTo(new[] { 4, 6 }));
        }

        private SerializedObject Select<T>(bool multiple)
            where T : ScriptableObject
        {
            T first = CreateScriptableObject<T>();
            if (!multiple)
            {
                return new SerializedObject(first);
            }

            T second = CreateScriptableObject<T>();
            Object[] targets = { first, second };
            return new SerializedObject(targets);
        }
    }
#endif
}
