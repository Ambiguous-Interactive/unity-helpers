// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Tests.Editor.Validation
{
    using System;
    using System.Collections.Generic;
    using NUnit.Framework;
    using UnityEditor;
    using UnityEngine;
    using WallstopStudios.UnityHelpers.Editor.Validation.Continuous;
    using WallstopStudios.UnityHelpers.Tests.Core;
    using WallstopStudios.UnityHelpers.Tests.Editor.Validation.TestTypes;
    using Object = UnityEngine.Object;

    [TestFixture]
    public sealed class ValidationFingerprintTests : CommonTestBase
    {
        private bool _sentinelEnabled;
        private string _folder;
        private bool _previousAutoRun;

        [SetUp]
        public void SetUp()
        {
            _sentinelEnabled = ValidationPreferences.Enabled;
            ValidationPreferences.Enabled = true;
            _previousAutoRun = ValidationAutoRun.Enabled;
            ValidationAutoRun.Enabled = false;
            _folder = "Assets/SentinelFingerprint" + Guid.NewGuid().ToString("N");
            TrackFolder(_folder);
            Assert.IsNotEmpty(
                AssetDatabase.CreateFolder("Assets", _folder.Substring("Assets/".Length))
            );
        }

        [TearDown]
        public void RestoreAutomaticValidation()
        {
            ValidationAutoRun.Enabled = _previousAutoRun;
            ValidationPreferences.Enabled = _sentinelEnabled;
        }

        [OneTimeTearDown]
        public override void OneTimeTearDown()
        {
            try
            {
                CleanupTrackedFoldersAndAssets();
            }
            finally
            {
                base.OneTimeTearDown();
            }
        }

        [TestCase(false)]
        [TestCase(true)]
        public void ScalarNamedInstanceIdChangesFingerprint(bool nested)
        {
            ValidationFingerprintAsset subject =
                CreateScriptableObject<ValidationFingerprintAsset>();
            subject.instanceID = 11;
            subject.nested.instanceID = 11;
            string path = _folder + "/Transient.asset";
            string before = ValidationProjectRule.Fingerprint(subject, path);
            if (nested)
                subject.nested.instanceID = 17;
            else
                subject.instanceID = 17;
            Assert.AreNotEqual(before, ValidationProjectRule.Fingerprint(subject, path));
        }

        [Test]
        public void VectorChangesInvalidateFingerprint()
        {
            ValidationFingerprintAsset subject =
                CreateScriptableObject<ValidationFingerprintAsset>();
            string path = _folder + "/Transient.asset";
            subject.direction = new Vector3(1f, 2f, 3f);
            string before = ValidationProjectRule.Fingerprint(subject, path);
            subject.direction = new Vector3(1f, 2f, 4f);
            Assert.AreNotEqual(before, ValidationProjectRule.Fingerprint(subject, path));
        }

        [Test]
        public void GradientChangesInvalidateFingerprint()
        {
            ValidationFingerprintAsset subject =
                CreateScriptableObject<ValidationFingerprintAsset>();
            subject.gradient.SetKeys(
                new[] { new GradientColorKey(Color.red, 0f) },
                new[] { new GradientAlphaKey(1f, 0f) }
            );
            string path = _folder + "/Transient.asset";
            string before = ValidationProjectRule.Fingerprint(subject, path);
            subject.gradient.SetKeys(
                new[] { new GradientColorKey(Color.blue, 0f) },
                new[] { new GradientAlphaKey(1f, 0f) }
            );
            Assert.AreNotEqual(before, ValidationProjectRule.Fingerprint(subject, path));
        }

        [Test]
        public void EnumChangesInvalidateFingerprint()
        {
            ValidationFingerprintAsset subject =
                CreateScriptableObject<ValidationFingerprintAsset>();
            string path = _folder + "/Transient.asset";
            subject.choice = ValidationFingerprintAsset.TestChoice.First;
            string before = ValidationProjectRule.Fingerprint(subject, path);
            subject.choice = ValidationFingerprintAsset.TestChoice.Second;
            Assert.AreNotEqual(before, ValidationProjectRule.Fingerprint(subject, path));
        }

        [Test]
        public void NonFiniteFloatKeepsFingerprintUsable()
        {
            ValidationFingerprintAsset subject =
                CreateScriptableObject<ValidationFingerprintAsset>();
            string path = _folder + "/Transient.asset";
            subject.ratio = float.NaN;
            string before = ValidationProjectRule.Fingerprint(subject, path);
            Assert.IsNotEmpty(before);
            subject.instanceID = 7;
            Assert.AreNotEqual(before, ValidationProjectRule.Fingerprint(subject, path));
        }

        [Test]
        public void AnimationCurveSettingsChangeFingerprint()
        {
            ValidationFingerprintAsset subject =
                CreateScriptableObject<ValidationFingerprintAsset>();
            string path = _folder + "/Transient.asset";
            string before = ValidationProjectRule.Fingerprint(subject, path);
            subject.curve.postWrapMode = WrapMode.PingPong;
            Assert.AreNotEqual(before, ValidationProjectRule.Fingerprint(subject, path));
        }

        [Test]
        public void AnimationCurveWeightsChangeFingerprint()
        {
            ValidationFingerprintAsset subject =
                CreateScriptableObject<ValidationFingerprintAsset>();
            subject.curve = new AnimationCurve(
                new Keyframe(0f, 0f)
                {
                    weightedMode = WeightedMode.Both,
                    inWeight = 0.2f,
                    outWeight = 0.3f,
                }
            );
            string path = _folder + "/Transient.asset";
            string before = ValidationProjectRule.Fingerprint(subject, path);
            Keyframe[] keys = subject.curve.keys;
            keys[0].inWeight = 0.5f;
            subject.curve.keys = keys;
            Assert.AreNotEqual(before, ValidationProjectRule.Fingerprint(subject, path));
        }

        [Test]
        public void NativeNestedAndArrayPropertyPathsIdentifyTheirJsonReferenceNodes()
        {
            ValidationFingerprintAsset subject =
                CreateScriptableObject<ValidationFingerprintAsset>();
            ValidationFingerprintAsset reference =
                CreateScriptableObject<ValidationFingerprintAsset>();
            subject.instanceID = 11;
            subject.nested.instanceID = 17;
            subject.nested.reference = reference;
            subject.slots = new[]
            {
                new ValidationFingerprintAsset.ReferenceSlot
                {
                    instanceID = 23,
                    reference = reference,
                },
                new ValidationFingerprintAsset.ReferenceSlot
                {
                    instanceID = 31,
                    reference = reference,
                },
            };
            Dictionary<string, string> paths = new Dictionary<string, string>(
                StringComparer.Ordinal
            )
            {
                [nameof(subject.nested) + "." + nameof(subject.nested.reference)] = "stable-inner",
                [nameof(subject.slots) + ".Array.data[0]." + nameof(subject.nested.reference)] =
                    "stable-first",
                [nameof(subject.slots) + ".Array.data[1]." + nameof(subject.nested.reference)] =
                    "stable-second",
            };
            using (SerializedObject serialized = new SerializedObject(subject))
            {
                foreach (KeyValuePair<string, string> entry in paths)
                {
                    SerializedProperty property = serialized.FindProperty(entry.Key);
                    Assert.IsTrue(property != null, entry.Key);
                    Assert.AreEqual(SerializedPropertyType.ObjectReference, property.propertyType);
                    Assert.AreSame(reference, property.objectReferenceValue);
                }
            }
            string normalized = ValidationProjectRule.NormalizeReferences(
                EditorJsonUtility.ToJson(subject),
                paths,
                hasEditorRoot: true
            );
            StringAssert.Contains("\"reference\":\"stable-inner\"", normalized);
            StringAssert.Contains("\"reference\":\"stable-first\"", normalized);
            StringAssert.Contains("\"reference\":\"stable-second\"", normalized);
            foreach (int scalar in new[] { 11, 17, 23, 31 })
                StringAssert.Contains("\"instanceID\":" + scalar, normalized);
        }

        [TestCase(false, false)]
        [TestCase(false, true)]
        [TestCase(true, false)]
        [TestCase(true, true)]
        public void SwitchingTransientReferencesChangesFingerprint(
            bool component,
            bool initiallyNull
        )
        {
            ValidationFingerprintAsset subject =
                CreateScriptableObject<ValidationFingerprintAsset>();
            Object first;
            Object second;
            if (component)
            {
                first = Track(new GameObject("Same")).transform;
                second = Track(new GameObject("Same")).transform;
            }
            else
            {
                first = CreateScriptableObject<ValidationFingerprintAsset>();
                second = CreateScriptableObject<ValidationFingerprintAsset>();
                first.name = "Same";
                second.name = "Same";
            }
            string path = _folder + "/Transient.asset";
            Object original = initiallyNull ? null : first;
            subject.nested.reference = original;
            string before = ValidationProjectRule.Fingerprint(subject, path);
            Assert.AreEqual(before, ValidationProjectRule.Fingerprint(subject, path));
            subject.nested.reference = second;
            Assert.AreNotEqual(before, ValidationProjectRule.Fingerprint(subject, path));
            subject.nested.reference = original;
            Assert.AreEqual(before, ValidationProjectRule.Fingerprint(subject, path));
        }

        [Test]
        public void DistinctManagedReferencesChangeFingerprint()
        {
            ValidationFingerprintAsset subject =
                CreateScriptableObject<ValidationFingerprintAsset>();
            subject.managed = new ValidationFingerprintAsset.ManagedNode { instanceID = 1 };
            subject.shared = subject.managed;
            string path = _folder + "/Transient.asset";
            string before = ValidationProjectRule.Fingerprint(subject, path);
            subject.shared = new ValidationFingerprintAsset.ManagedNode { instanceID = 1 };
            Assert.AreNotEqual(before, ValidationProjectRule.Fingerprint(subject, path));
        }

        [Test]
        public void SerializationCallbackFailureReturnsEmptyFingerprint()
        {
            ValidationFingerprintAsset subject =
                CreateScriptableObject<ValidationFingerprintAsset>();
            subject.throwBeforeSerialization = true;
            Assert.IsEmpty(
                ValidationProjectRule.Fingerprint(subject, _folder + "/Transient.asset")
            );
        }

        [Test]
        public void AnimationCurveTangentModesChangeFingerprint()
        {
            ValidationFingerprintAsset subject =
                CreateScriptableObject<ValidationFingerprintAsset>();
            string path = _folder + "/Transient.asset";
            string before = ValidationProjectRule.Fingerprint(subject, path);
            AnimationUtility.SetKeyLeftTangentMode(
                subject.curve,
                0,
                AnimationUtility.TangentMode.Constant
            );
            Assert.AreNotEqual(before, ValidationProjectRule.Fingerprint(subject, path));
        }

        [Test]
        public void SerializationCallbackReferenceChangesInvalidateFingerprint()
        {
            ValidationFingerprintAsset subject =
                CreateScriptableObject<ValidationFingerprintAsset>();
            ValidationFingerprintAsset first = CreateScriptableObject<ValidationFingerprintAsset>();
            ValidationFingerprintAsset second =
                CreateScriptableObject<ValidationFingerprintAsset>();
            first.name = "Same";
            second.name = "Same";
            subject.copyReferenceBeforeSerialization = true;
            subject.pendingReference = first;
            subject.nested.reference = first;
            string path = _folder + "/Transient.asset";
            string before = ValidationProjectRule.Fingerprint(subject, path);
            subject.pendingReference = second;
            Assert.AreNotEqual(before, ValidationProjectRule.Fingerprint(subject, path));
            Assert.AreSame(second, subject.nested.reference);
            subject.pendingReference = first;
            Assert.AreEqual(before, ValidationProjectRule.Fingerprint(subject, path));
        }

        [Test]
        public void PersistentReferencesKeepFingerprintAfterAssetUnloadAndReload()
        {
            ValidationFingerprintAsset reference =
                CreateScriptableObject<ValidationFingerprintAsset>();
            string referencePath = _folder + "/Reference.asset";
            TrackAssetPath(referencePath);
            AssetDatabase.CreateAsset(reference, referencePath);
            ValidationFingerprintAsset subject =
                CreateScriptableObject<ValidationFingerprintAsset>();
            subject.nested.reference = reference;
            subject.slots = new[]
            {
                new ValidationFingerprintAsset.ReferenceSlot { reference = reference },
            };
            string subjectPath = _folder + "/Subject.asset";
            TrackAssetPath(subjectPath);
            AssetDatabase.CreateAsset(subject, subjectPath);
            AssetDatabase.SaveAssets();
            string referenceIdentity = GlobalObjectId.GetGlobalObjectIdSlow(reference).ToString();
            string before = ValidationProjectRule.Fingerprint(subject, subjectPath);
            string originalJson = EditorJsonUtility.ToJson(subject);
            Resources.UnloadAsset(subject);
            Resources.UnloadAsset(reference);
            Assert.IsTrue(subject == null);
            Assert.IsTrue(reference == null);
            ValidationFingerprintAsset reloaded = Track(
                AssetDatabase.LoadAssetAtPath<ValidationFingerprintAsset>(subjectPath)
            );
            Assert.IsTrue(reloaded != null);
            Assert.IsTrue(reloaded.nested.reference != null);
            string reloadedJson = EditorJsonUtility.ToJson(reloaded);
            if (string.Equals(originalJson, reloadedJson, StringComparison.Ordinal))
            {
                Assert.Ignore(
                    "Unity reused native reference identifiers after reload; raw JSON did not change, so reference normalization was not exercised."
                );
            }
            Assert.AreEqual(
                referenceIdentity,
                GlobalObjectId.GetGlobalObjectIdSlow(reloaded.nested.reference).ToString()
            );
            Assert.AreEqual(before, ValidationProjectRule.Fingerprint(reloaded, subjectPath));
        }

        [Test]
        public void CyclicManagedReferencesFinishFingerprinting()
        {
            ValidationFingerprintAsset subject =
                CreateScriptableObject<ValidationFingerprintAsset>();
            subject.managed = new ValidationFingerprintAsset.ManagedNode { instanceID = 7 };
            subject.managed.next = subject.managed;
            string fingerprint = ValidationProjectRule.Fingerprint(
                subject,
                _folder + "/Transient.asset"
            );
            Assert.IsNotEmpty(fingerprint);
            Assert.AreEqual(
                fingerprint,
                ValidationProjectRule.Fingerprint(subject, _folder + "/Transient.asset")
            );
        }

        [TestCase(false)]
        [TestCase(true)]
        public void TransientReferenceChangesInsideManagedCyclesChangeFingerprint(bool shared)
        {
            ValidationFingerprintAsset subject =
                CreateScriptableObject<ValidationFingerprintAsset>();
            ValidationFingerprintAsset first = CreateScriptableObject<ValidationFingerprintAsset>();
            ValidationFingerprintAsset second =
                CreateScriptableObject<ValidationFingerprintAsset>();
            first.name = "Same";
            second.name = "Same";
            subject.managed = new ValidationFingerprintAsset.ManagedNode { reference = first };
            subject.managed.next = subject.managed;
            if (shared)
                subject.shared = subject.managed;
            string path = _folder + "/Transient.asset";
            string before = ValidationProjectRule.Fingerprint(subject, path);
            Assert.AreEqual(before, ValidationProjectRule.Fingerprint(subject, path));
            subject.managed.reference = second;
            Assert.AreNotEqual(before, ValidationProjectRule.Fingerprint(subject, path));
            subject.managed.reference = first;
            Assert.AreEqual(before, ValidationProjectRule.Fingerprint(subject, path));
        }

        [Test]
        public void ScalarEditsInsideManagedCyclesChangeFingerprint()
        {
            ValidationFingerprintAsset subject =
                CreateScriptableObject<ValidationFingerprintAsset>();
            subject.managed = new ValidationFingerprintAsset.ManagedNode { instanceID = 7 };
            subject.managed.next = subject.managed;
            string path = _folder + "/Transient.asset";
            string before = ValidationProjectRule.Fingerprint(subject, path);
            subject.managed.instanceID = 19;
            Assert.AreNotEqual(before, ValidationProjectRule.Fingerprint(subject, path));
        }
    }
}
