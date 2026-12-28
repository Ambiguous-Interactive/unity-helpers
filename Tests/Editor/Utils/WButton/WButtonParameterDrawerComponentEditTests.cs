// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

#if UNITY_EDITOR
namespace WallstopStudios.UnityHelpers.Tests.Editor.Utils.WButton
{
    using NUnit.Framework;
    using UnityEngine;
    using WallstopStudios.UnityHelpers.Editor.Utils.WButton;

    [TestFixture]
    [NUnit.Framework.Category("Fast")]
    public sealed class WButtonParameterDrawerComponentEditTests
    {
        private static WButtonParameterState[] BuildStates(
            string methodName,
            params object[] values
        )
        {
            System.Reflection.ParameterInfo parameter =
                CompositeParameterTestTarget.GetParameterInfo(methodName);
            WButtonParameterMetadata metadata = new(parameter, 0);
            WButtonParameterState[] states = new WButtonParameterState[values.Length];
            for (int index = 0; index < values.Length; ++index)
            {
                states[index] = new WButtonParameterState(metadata);
                states[index].CurrentValue = values[index];
            }

            return states;
        }

        [Test]
        public void ComponentEditChangesOnlyTheEditedComponentForVector2()
        {
            WButtonParameterState[] states = BuildStates(
                nameof(CompositeParameterTestTarget.TakesVector2),
                new Vector2(1f, 2f),
                new Vector2(3f, 4f)
            );
            WButtonParameterDrawer.ApplyComponentEdit(states, 0, 9f);
            Assert.AreEqual(new Vector2(9f, 2f), states[0].CurrentValue);
            Assert.AreEqual(new Vector2(9f, 4f), states[1].CurrentValue);
        }

        [Test]
        public void ComponentEditChangesOnlyTheEditedComponentForVector3()
        {
            WButtonParameterState[] states = BuildStates(
                nameof(CompositeParameterTestTarget.TakesVector3),
                new Vector3(1f, 2f, 3f),
                new Vector3(4f, 5f, 6f)
            );
            WButtonParameterDrawer.ApplyComponentEdit(states, 0, 9f);
            Assert.AreEqual(new Vector3(9f, 2f, 3f), states[0].CurrentValue);
            Assert.AreEqual(new Vector3(9f, 5f, 6f), states[1].CurrentValue);
        }

        [Test]
        public void ComponentEditChangesOnlyTheEditedComponentForVector4()
        {
            WButtonParameterState[] states = BuildStates(
                nameof(CompositeParameterTestTarget.TakesVector4),
                new Vector4(1f, 2f, 3f, 4f),
                new Vector4(5f, 6f, 7f, 8f)
            );
            WButtonParameterDrawer.ApplyComponentEdit(states, 2, 9f);
            Assert.AreEqual(new Vector4(1f, 2f, 9f, 4f), states[0].CurrentValue);
            Assert.AreEqual(new Vector4(5f, 6f, 9f, 8f), states[1].CurrentValue);
        }

        [Test]
        public void ComponentEditChangesOnlyTheEditedComponentForRect()
        {
            WButtonParameterState[] states = BuildStates(
                nameof(CompositeParameterTestTarget.TakesRect),
                new Rect(0f, 0f, 10f, 20f),
                new Rect(1f, 1f, 30f, 40f)
            );
            WButtonParameterDrawer.ApplyComponentEdit(states, 2, 5f);
            Assert.AreEqual(new Rect(0f, 0f, 5f, 20f), states[0].CurrentValue);
            Assert.AreEqual(new Rect(1f, 1f, 5f, 40f), states[1].CurrentValue);
        }

        [Test]
        public void ComponentEditChangesOnlyTheEditedComponentForBoundsCenter()
        {
            WButtonParameterState[] states = BuildStates(
                nameof(CompositeParameterTestTarget.TakesBounds),
                new Bounds(new Vector3(1f, 2f, 3f), new Vector3(4f, 4f, 4f)),
                new Bounds(new Vector3(5f, 6f, 7f), new Vector3(8f, 8f, 8f))
            );
            WButtonParameterDrawer.ApplyComponentEdit(states, 0, 9f);
            Assert.AreEqual(new Vector3(9f, 2f, 3f), ((Bounds)states[0].CurrentValue).center);
            Assert.AreEqual(new Vector3(9f, 6f, 7f), ((Bounds)states[1].CurrentValue).center);
            Assert.AreEqual(new Vector3(4f, 4f, 4f), ((Bounds)states[0].CurrentValue).size);
            Assert.AreEqual(new Vector3(8f, 8f, 8f), ((Bounds)states[1].CurrentValue).size);
        }

        [Test]
        public void BoundsExtentsComponentEditMapsToSize()
        {
            WButtonParameterState[] states = BuildStates(
                nameof(CompositeParameterTestTarget.TakesBounds),
                new Bounds(Vector3.zero, new Vector3(2f, 2f, 2f)),
                new Bounds(Vector3.zero, new Vector3(4f, 4f, 4f))
            );
            WButtonParameterDrawer.ApplyComponentEdit(states, 3, 1.5f);
            Assert.AreEqual(new Vector3(3f, 2f, 2f), ((Bounds)states[0].CurrentValue).size);
            Assert.AreEqual(new Vector3(3f, 4f, 4f), ((Bounds)states[1].CurrentValue).size);
        }

        [Test]
        public void QuaternionComponentEditNormalizesEachTarget()
        {
            WButtonParameterState[] states = BuildStates(
                nameof(CompositeParameterTestTarget.TakesQuaternion),
                new Quaternion(0f, 0f, 0f, 1f),
                new Quaternion(0f, 0f, 0f, 1f)
            );
            WButtonParameterDrawer.ApplyComponentEdit(states, 0, 1f);
            Quaternion first = (Quaternion)states[0].CurrentValue;
            Quaternion second = (Quaternion)states[1].CurrentValue;
            Assert.AreEqual(
                1f,
                first.x * first.x + first.y * first.y + first.z * first.z + first.w * first.w,
                0.0001f
            );
            Assert.AreEqual(
                1f,
                second.x * second.x
                    + second.y * second.y
                    + second.z * second.z
                    + second.w * second.w,
                0.0001f
            );
            Assert.AreEqual(0.7071068f, first.x, 0.0001f);
            Assert.AreEqual(0.7071068f, first.w, 0.0001f);
        }

        [Test]
        public void ComponentEditInReverseSelectionOrderKeepsPerObjectComponents()
        {
            WButtonParameterState[] states = BuildStates(
                nameof(CompositeParameterTestTarget.TakesVector3),
                new Vector3(4f, 5f, 6f),
                new Vector3(1f, 2f, 3f)
            );
            WButtonParameterDrawer.ApplyComponentEdit(states, 0, 9f);
            Assert.AreEqual(new Vector3(9f, 5f, 6f), states[0].CurrentValue);
            Assert.AreEqual(new Vector3(9f, 2f, 3f), states[1].CurrentValue);
        }

        [Test]
        public void ComponentsDifferReportsOnlyTheComponentsThatDiffer()
        {
            WButtonParameterState[] states = BuildStates(
                nameof(CompositeParameterTestTarget.TakesVector3),
                new Vector3(1f, 2f, 3f),
                new Vector3(1f, 5f, 3f)
            );
            Assert.IsFalse(WButtonParameterDrawer.ComponentsDiffer(states, 0));
            Assert.IsTrue(WButtonParameterDrawer.ComponentsDiffer(states, 1));
            Assert.IsFalse(WButtonParameterDrawer.ComponentsDiffer(states, 2));
        }

        [Test]
        public void ComponentsDifferReturnsFalseForSingleSelection()
        {
            WButtonParameterState[] states = BuildStates(
                nameof(CompositeParameterTestTarget.TakesVector3),
                new Vector3(1f, 2f, 3f)
            );
            Assert.IsFalse(WButtonParameterDrawer.ComponentsDiffer(states, 0));
            Assert.IsFalse(WButtonParameterDrawer.ComponentsDiffer(states, 1));
            Assert.IsFalse(WButtonParameterDrawer.ComponentsDiffer(states, 2));
        }

        [Test]
        public void ComponentEditFallsBackToDefaultValueWhenCurrentValueIsNull()
        {
            WButtonParameterState[] states = BuildStates(
                nameof(CompositeParameterTestTarget.TakesVector3),
                null,
                null
            );
            WButtonParameterDrawer.ApplyComponentEdit(states, 1, 2f);
            Assert.AreEqual(new Vector3(0f, 2f, 0f), states[0].CurrentValue);
            Assert.AreEqual(new Vector3(0f, 2f, 0f), states[1].CurrentValue);
        }
    }
}
#endif
