// MIT License - Copyright (c) 2025 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Tests.Tags
{
    using System;
    using System.Collections.Generic;
    using NUnit.Framework;
    using UnityEngine;
    using WallstopStudios.UnityHelpers.Core.Random;
    using WallstopStudios.UnityHelpers.Tags;
    using WallstopStudios.UnityHelpers.Tests.Core;
    using Attribute = WallstopStudios.UnityHelpers.Tags.Attribute;

    [TestFixture]
    [NUnit.Framework.Category("Fast")]
    public sealed class AttributeTests : AttributeTagsTestBase
    {
        private static ModificationAction ActionFor(char action)
        {
            switch (action)
            {
                case 'A':
                {
                    return ModificationAction.Addition;
                }
                case 'M':
                {
                    return ModificationAction.Multiplication;
                }
                case 'O':
                {
                    return ModificationAction.Override;
                }
                default:
                {
                    throw new ArgumentOutOfRangeException(nameof(action), action, null);
                }
            }
        }

        private static float ValueFor(char action)
        {
            switch (action)
            {
                case 'A':
                {
                    return 5f;
                }
                case 'M':
                {
                    return 2f;
                }
                case 'O':
                {
                    return 42f;
                }
                default:
                {
                    throw new ArgumentOutOfRangeException(nameof(action), action, null);
                }
            }
        }

        private static AttributeModification OverrideWith(float value)
        {
            return new AttributeModification
            {
                attribute = "health",
                action = ModificationAction.Override,
                value = value,
            };
        }

        private static float Evaluate(
            float value,
            List<(EffectHandle handle, AttributeModification modification)> entries
        )
        {
            foreach ((_, AttributeModification modification) in entries)
            {
                value +=
                    modification.action == ModificationAction.Addition ? modification.value : 0f;
            }

            foreach ((_, AttributeModification modification) in entries)
            {
                value *=
                    modification.action == ModificationAction.Multiplication
                        ? modification.value
                        : 1f;
            }

            foreach ((_, AttributeModification modification) in entries)
            {
                value =
                    modification.action == ModificationAction.Override ? modification.value : value;
            }

            return value;
        }

        [SetUp]
        public void SetUp()
        {
            ResetEffectHandleId();
        }

        [Test]
        public void CurrentValueReflectsBaseValueWhenUnmodified()
        {
            Attribute attribute = new(12f);
            Assert.AreEqual(12f, attribute.CurrentValue);
            Assert.AreEqual(12f, attribute.BaseValue);
        }

        [Test]
        public void ApplyAttributeModificationWithoutHandleMutatesBase()
        {
            Attribute attribute = new(10f);
            AttributeModification modification = new()
            {
                attribute = "health",
                action = ModificationAction.Addition,
                value = 5f,
            };

            attribute.ApplyAttributeModification(modification);
            Assert.AreEqual(15f, attribute.BaseValue);
            Assert.AreEqual(15f, attribute.CurrentValue);
        }

        [Test]
        public void ApplyAndRemoveAttributeModificationWithHandleRecalculates()
        {
            Attribute attribute = new(100f);
            AttributeModification addition = new()
            {
                attribute = "health",
                action = ModificationAction.Addition,
                value = 25f,
            };

            AttributeEffect effect = Track(ScriptableObject.CreateInstance<AttributeEffect>());
            effect.name = "Buff";
            EffectHandle handle = EffectHandle.CreateInstance(effect);

            attribute.ApplyAttributeModification(addition, handle);
            Assert.AreEqual(125f, attribute.CurrentValue);
            Assert.AreEqual(100f, attribute.BaseValue);

            bool removed = attribute.RemoveAttributeModification(handle);
            Assert.IsTrue(removed);
            Assert.AreEqual(100f, attribute.CurrentValue);
        }

        [Test]
        public void ApplyAttributeModificationWithMultiplicationExecutesInOrder()
        {
            Attribute attribute = new(10f);
            AttributeEffect effect = Track(ScriptableObject.CreateInstance<AttributeEffect>());
            effect.name = "Stacking";
            EffectHandle handle = EffectHandle.CreateInstance(effect);

            attribute.ApplyAttributeModification(
                new AttributeModification
                {
                    attribute = "health",
                    action = ModificationAction.Addition,
                    value = 5f,
                },
                handle
            );
            attribute.ApplyAttributeModification(
                new AttributeModification
                {
                    attribute = "health",
                    action = ModificationAction.Multiplication,
                    value = 2f,
                },
                handle
            );

            Assert.AreEqual(30f, attribute.CurrentValue);
        }

        [Test]
        public void AttributeEqualsSupportsFloatComparisons()
        {
            Attribute attribute = new(7.25f);
            Assert.IsTrue(attribute.Equals(7.25f));
            Assert.IsFalse(attribute.Equals(7.5f));
            Assert.AreEqual("7.25", attribute.ToString());
        }

        [Test]
        public void AttributeEqualsObjectAcceptsOnlyAnotherAttribute()
        {
            Attribute attribute = new(7.25f);

            Assert.IsTrue(attribute.Equals((object)new Attribute(7.25f)));

            // Boxed numeric equality was asymmetric; compare numbers through the strongly typed overload.
            Assert.IsFalse(attribute.Equals((object)7.25f));
            Assert.IsFalse(attribute.Equals((object)7.25d));
            Assert.IsFalse(attribute.Equals((object)7));
            Assert.IsFalse(attribute.Equals((object)null));
        }

        [Test]
        public void AttributeHashCodeFollowsCurrentValue()
        {
            Attribute first = new(7.25f);
            Attribute second = new(7.25f);

            /*
                Reference-identity hashing previously placed equal-valued attributes in different dictionary
                buckets.
            */
            Assert.IsTrue(first.Equals(second));
            Assert.AreEqual(first.GetHashCode(), second.GetHashCode());

            second.ApplyAttributeModification(
                new AttributeModification
                {
                    attribute = "health",
                    action = ModificationAction.Addition,
                    value = 1f,
                }
            );

            Assert.IsFalse(first.Equals(second));
        }

        [Test]
        public void ClearCacheForcesRecalculation()
        {
            Attribute attribute = new(10f);
            AttributeModification addition = new()
            {
                attribute = "health",
                action = ModificationAction.Addition,
                value = 5f,
            };

            attribute.ApplyAttributeModification(addition);
            Assert.AreEqual(15f, attribute.CurrentValue);

            attribute.ClearCache();
            Assert.AreEqual(15f, attribute.CurrentValue);
        }

        [Test]
        public void AddProducesHandleAndAppliesAddition()
        {
            Attribute attribute = new(10f);

            EffectHandle handle = attribute.Add(5f);
            Assert.AreEqual(15f, attribute.CurrentValue);
            Assert.AreEqual(1L, handle.id);

            bool removed = attribute.RemoveAttributeModification(handle);
            Assert.IsTrue(removed);
            Assert.AreEqual(10f, attribute.CurrentValue);
        }

        [Test]
        public void SubtractStacksAsNegativeAddition()
        {
            Attribute attribute = new(20f);

            EffectHandle addition = attribute.Add(5f);
            EffectHandle subtraction = attribute.Subtract(8f);
            EffectHandle multiplier = attribute.Multiply(2f);

            Assert.AreEqual(34f, attribute.CurrentValue);

            bool subtractionRemoved = attribute.RemoveAttributeModification(subtraction);
            Assert.IsTrue(subtractionRemoved);
            Assert.AreEqual(50f, attribute.CurrentValue);

            attribute.RemoveAttributeModification(addition);
            attribute.RemoveAttributeModification(multiplier);
        }

        [Test]
        public void DivideAppliesReciprocalMultiplication()
        {
            Attribute attribute = new(12f);

            EffectHandle addition = attribute.Add(6f);
            EffectHandle division = attribute.Divide(3f);

            Assert.AreEqual(6f, attribute.CurrentValue);

            bool divisionRemoved = attribute.RemoveAttributeModification(division);
            Assert.IsTrue(divisionRemoved);
            Assert.AreEqual(18f, attribute.CurrentValue);

            attribute.RemoveAttributeModification(addition);
        }

        [Test]
        public void DivideThrowsWhenValueIsZero()
        {
            Attribute attribute = new(10f);
            Assert.Throws<ArgumentException>(() => attribute.Divide(0f));
        }

        /*
            Exercise both action orders and multiple handles; skipping a required pass otherwise yields a
            plausible but incorrect value.
        */
        [TestCase("A", 15f)]
        [TestCase("M", 20f)]
        [TestCase("O", 42f)]
        [TestCase("AA", 20f)]
        [TestCase("MM", 40f)]
        [TestCase("AM", 30f)]
        [TestCase("MA", 30f)]
        [TestCase("AAM", 40f)]
        [TestCase("AO", 42f)]
        [TestCase("OA", 42f)]
        [TestCase("MO", 42f)]
        [TestCase("OM", 42f)]
        [TestCase("AMO", 42f)]
        [TestCase("OMA", 42f)]
        public void CurrentValueAppliesEveryActionRegardlessOfAuthoringOrder(
            string actions,
            float expected
        )
        {
            foreach (bool splitAcrossHandles in new[] { false, true })
            {
                Attribute attribute = new(10f);
                AttributeEffect effect = Track(ScriptableObject.CreateInstance<AttributeEffect>());
                effect.name = "Combination";
                EffectHandle sharedHandle = EffectHandle.CreateInstance(effect);

                for (int index = 0; index < actions.Length; ++index)
                {
                    EffectHandle handle = splitAcrossHandles
                        ? EffectHandle.CreateInstance(effect)
                        : sharedHandle;
                    attribute.ApplyAttributeModification(
                        new AttributeModification
                        {
                            attribute = "health",
                            action = ActionFor(actions[index]),
                            value = ValueFor(actions[index]),
                        },
                        handle
                    );
                }

                Assert.AreEqual(
                    expected,
                    attribute.CurrentValue,
                    $"actions={actions} splitAcrossHandles={splitAcrossHandles}"
                );
            }
        }

        [Test]
        public void LastOverrideWinsAfterAnEarlierOneIsRemoved()
        {
            Attribute attribute = new(5f);
            EffectHandle first = ApplyOverride(attribute, 10f);
            EffectHandle second = ApplyOverride(attribute, 20f);
            Assert.IsTrue(attribute.RemoveAttributeModification(first));

            EffectHandle third = ApplyOverride(attribute, 30f);
            Assert.AreEqual(30f, attribute.CurrentValue);

            Assert.IsTrue(attribute.RemoveAttributeModification(third));
            Assert.AreEqual(20f, attribute.CurrentValue);
            Assert.IsFalse(attribute.RemoveAttributeModification(third));

            Assert.IsTrue(attribute.RemoveAttributeModification(second));
            Assert.AreEqual(5f, attribute.CurrentValue);
        }

        [Test]
        public void LaterOverrideOfAnEarlierHandleWins()
        {
            Attribute attribute = new(5f);
            EffectHandle first = ApplyOverride(attribute, 10f);
            EffectHandle second = ApplyOverride(attribute, 20f);
            attribute.ApplyAttributeModification(OverrideWith(30f), first);
            Assert.AreEqual(30f, attribute.CurrentValue);

            Assert.IsTrue(attribute.RemoveAttributeModification(first));
            Assert.AreEqual(20f, attribute.CurrentValue);
            Assert.IsTrue(attribute.RemoveAttributeModification(second));
        }

        [Test]
        public void ModificationsApplyInApplicationOrderAfterAnyRemoval()
        {
            PcgRandom random = new(1690);
            for (int sample = 0; sample < 200; ++sample)
            {
                Attribute attribute = new(100f);
                List<(EffectHandle handle, AttributeModification modification)> expected = new();
                AttributeEffect effect = Track(ScriptableObject.CreateInstance<AttributeEffect>());
                for (int step = 0; step < 30; ++step)
                {
                    if (0 < expected.Count && random.Next(0, 5) < 2)
                    {
                        EffectHandle removed = expected[random.Next(0, expected.Count)].handle;
                        expected.RemoveAll(entry => entry.handle.Equals(removed));
                        Assert.IsTrue(attribute.RemoveAttributeModification(removed));
                    }
                    else
                    {
                        AttributeModification modification = new()
                        {
                            attribute = "health",
                            action = ActionFor("AMO"[random.Next(0, 3)]),
                            value = random.NextFloat(0.5f, 2f),
                        };
                        EffectHandle handle = EffectHandle.CreateInstance(effect);
                        expected.Add((handle, modification));
                        attribute.ApplyAttributeModification(modification, handle);
                    }

                    Assert.AreEqual(Evaluate(100f, expected), attribute.CurrentValue);
                }
            }
        }

        [Test]
        public void ApplyingAndRemovingAModificationAllocatesNothingOnceWarm()
        {
            ThreadAllocationCounter.IgnoreWhenUnavailable();
            Attribute attribute = new(5f);
            _ = attribute.Add(1f);
            Assert.IsTrue(attribute.RemoveAttributeModification(attribute.Add(2f)));

            long allocated = ThreadAllocationCounter.MinimumAllocatedBytes(() =>
                _ = attribute.RemoveAttributeModification(attribute.Add(2f))
            );

            Assert.AreEqual(0, allocated);
            Assert.AreEqual(6f, attribute.CurrentValue);
        }

        [Test]
        public void ArithmeticHelpersThrowWhenValueIsNotFinite()
        {
            Attribute attribute = new(5f);

            Assert.Throws<ArgumentException>(() => attribute.Add(float.NaN));
            Assert.Throws<ArgumentException>(() => attribute.Subtract(float.PositiveInfinity));
            Assert.Throws<ArgumentException>(() => attribute.Multiply(float.NegativeInfinity));
            Assert.Throws<ArgumentException>(() => attribute.Divide(float.PositiveInfinity));
        }

        private EffectHandle ApplyOverride(Attribute attribute, float value)
        {
            AttributeEffect effect = Track(ScriptableObject.CreateInstance<AttributeEffect>());
            EffectHandle handle = EffectHandle.CreateInstance(effect);
            attribute.ApplyAttributeModification(OverrideWith(value), handle);
            return handle;
        }
    }
}
