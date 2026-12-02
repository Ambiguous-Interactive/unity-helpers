// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Tests.Editor.Validation.TestTypes
{
    using System;
    using UnityEngine;

    internal sealed class ValidationFingerprintAsset
        : ScriptableObject,
            ISerializationCallbackReceiver
    {
        public int instanceID;
        public bool copyReferenceBeforeSerialization;
        public bool throwBeforeSerialization;
        public TestChoice choice;
        public Vector3 direction;
        public float ratio;
        public AnimationCurve curve = AnimationCurve.Linear(0f, 0f, 1f, 1f);
        public Gradient gradient = new Gradient();

        [NonSerialized]
        public UnityEngine.Object pendingReference;

        public ReferenceSlot nested = new ReferenceSlot();
        public ReferenceSlot[] slots = Array.Empty<ReferenceSlot>();

        [SerializeReference]
        public ManagedNode managed;

        [SerializeReference]
        public ManagedNode shared;

        /// <summary>Publishes the requested reference before Unity serializes the asset.</summary>
        public void OnBeforeSerialize()
        {
            if (throwBeforeSerialization)
                throw new InvalidOperationException("The fixture refuses to serialize.");
            if (copyReferenceBeforeSerialization)
                nested.reference = pendingReference;
        }

        /// <summary>Leaves deserialized fixture fields unchanged.</summary>
        public void OnAfterDeserialize() { }

        internal enum TestChoice
        {
            None = 0,
            First = 1,
            Second = 2,
        }

        [Serializable]
        internal sealed class ReferenceSlot
        {
            public int instanceID;
            public UnityEngine.Object reference;
        }

        [Serializable]
        internal sealed class ManagedNode
        {
            public int instanceID;
            public UnityEngine.Object reference;

            [SerializeReference]
            public ManagedNode next;
        }
    }
}
