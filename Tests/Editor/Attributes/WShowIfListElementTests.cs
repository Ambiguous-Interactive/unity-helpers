// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Tests.Attributes
{
    using NUnit.Framework;
    using UnityEditor;
    using WallstopStudios.UnityHelpers.Editor.CustomDrawers;
    using WallstopStudios.UnityHelpers.Tests.Core;
    using WallstopStudios.UnityHelpers.Tests.Editor.TestTypes;

    /// <summary>
    /// <c>[WShowIf]</c> on fields of list elements: each element decides with its own values.
    /// </summary>
    [TestFixture]
    [NUnit.Framework.Category("Slow")]
    [NUnit.Framework.Category("Integration")]
    public sealed class WShowIfListElementTests : CommonTestBase
    {
        private const string Items = nameof(ListShowIfTarget.items);
        private const string Values = nameof(ListShowIfTarget.values);
        private const string Leaves = nameof(ListShowIfElement.leaves);

        private static string Element(string list, int index)
        {
            return $"{list}.Array.data[{index}]";
        }

        private static bool IsVisible(ListShowIfTarget target, string propertyPath)
        {
            using SerializedObject serialized = new(target);
            SerializedProperty property = serialized.FindProperty(propertyPath);
            Assert.IsTrue(property != null, propertyPath);
            return 0f < EditorGUI.GetPropertyHeight(property, true);
        }

        [TestCase(nameof(ListShowIfElement.dependent))]
        [TestCase(nameof(ListShowIfElement.rangeFirst))]
        [TestCase(nameof(ListShowIfElement.conditionFirst))]
        [TestCase(nameof(ListShowIfElement.dependentOnProperty))]
        [TestCase(nameof(ListShowIfElement.dependentOnMethod))]
        public void AFieldOfAnElementFollowsTheConditionOfItsElement(string field)
        {
            ListShowIfTarget target = CreateScriptableObject<ListShowIfTarget>();
            target.items.Add(new ListShowIfElement { flag = false });
            target.items.Add(new ListShowIfElement { flag = true });

            Assert.IsFalse(IsVisible(target, $"{Element(Items, 0)}.{field}"));
            Assert.IsTrue(IsVisible(target, $"{Element(Items, 1)}.{field}"));
        }

        [Test]
        public void AFieldFollowsTheMemberNextToItAndNotOneOfTheRoot([Values] bool rootFlag)
        {
            ListShowIfTarget target = CreateScriptableObject<ListShowIfTarget>();
            target.flag = rootFlag;
            target.single.flag = !rootFlag;
            target.items.Add(new ListShowIfElement { flag = !rootFlag });

            string inElement = $"{Element(Items, 0)}.{nameof(ListShowIfElement.dependent)}";
            string nested = $"{nameof(ListShowIfTarget.single)}.{nameof(ListShowIfLeaf.dependent)}";
            Assert.AreEqual(!rootFlag, IsVisible(target, inElement));
            Assert.AreEqual(!rootFlag, IsVisible(target, nested));
        }

        [Test]
        public void AFieldOfAnElementStillFindsAConditionOfTheRoot([Values] bool rootOnly)
        {
            ListShowIfTarget target = CreateScriptableObject<ListShowIfTarget>();
            target.rootOnly = rootOnly;
            target.items.Add(new ListShowIfElement());

            string path = $"{Element(Items, 0)}.{nameof(ListShowIfElement.dependentOnRoot)}";
            Assert.AreEqual(rootOnly, IsVisible(target, path));
        }

        [Test]
        public void ComputedPropertiesAndTheParameterlessOverloadWinOverRootProperties(
            [Values] bool local
        )
        {
            ListShowIfTarget target = CreateScriptableObject<ListShowIfTarget>();
            target.SameFlag = !local;
            target.ReadFlag = !local;
            ListShowIfElement item = new() { flag = local };
            target.items.Add(item);
            using SerializedObject serialized = new(target);
            string element = Element(Items, 0);

            SerializedProperty method = serialized.FindProperty(
                $"{element}.{nameof(ListShowIfElement.dependentOnMethod)}"
            );
            Assert.AreEqual(local, WShowIfPropertyDrawer.ShouldShowProperty(method));
            Assert.AreEqual(1, item.Calls);
            Assert.AreEqual(
                local,
                IsVisible(target, $"{element}.{nameof(ListShowIfElement.dependentOnProperty)}")
            );
        }

        [Test]
        public void RootAndLocalConditionsCanBeCombined([Values] bool local, [Values] bool root)
        {
            ListShowIfTarget target = CreateScriptableObject<ListShowIfTarget>();
            target.rootOnly = root;
            target.items.Add(new ListShowIfElement { flag = local });
            string element = Element(Items, 0);

            Assert.AreEqual(
                local && root,
                IsVisible(target, $"{element}.{nameof(ListShowIfElement.dependentOnBoth)}")
            );
            Assert.AreEqual(
                root,
                IsVisible(target, $"{element}.{nameof(ListShowIfElement.dependentOnRootProperty)}")
            );
        }

        [Test]
        public void AFieldInNestedListsFollowsItsInnermostElement()
        {
            ListShowIfTarget target = CreateScriptableObject<ListShowIfTarget>();
            ListShowIfElement item = new() { flag = true };
            item.leaves.Add(new ListShowIfLeaf { flag = false });
            item.leaves.Add(new ListShowIfLeaf { flag = true });
            target.items.Add(item);

            string leaves = $"{Element(Items, 0)}.{Leaves}";
            string field = nameof(ListShowIfLeaf.dependent);
            Assert.IsFalse(IsVisible(target, $"{Element(leaves, 0)}.{field}"));
            Assert.IsTrue(IsVisible(target, $"{Element(leaves, 1)}.{field}"));
        }

        [Test]
        public void ElementsOfPlainValuesAlwaysShow()
        {
            ListShowIfTarget target = CreateScriptableObject<ListShowIfTarget>();
            target.values.Add(1);
            ListShowIfElement item = new();
            item.values.Add(2);
            target.items.Add(item);

            Assert.IsTrue(IsVisible(target, Element(Values, 0)));
            Assert.IsTrue(IsVisible(target, Element($"{Element(Items, 0)}.{Values}", 0)));
        }
    }
}
