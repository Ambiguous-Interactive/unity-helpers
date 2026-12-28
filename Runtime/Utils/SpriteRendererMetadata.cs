// MIT License - Copyright (c) 2024 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Utils
{
    using System.Collections.Generic;
    using Core.Attributes;
    using Core.Helper;
    using UnityEngine;

    /// <summary>
    ///     Keeps stack-like track of Colors and Materials of SpriteRenderers
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class SpriteRendererMetadata : MonoBehaviour
    {
        public Color OriginalColor => _colorStack[0].color;

        public Color CurrentColor => _colorStack[^1].color;

        public Material OriginalMaterial => _materialStack[0].material;

        public Material CurrentMaterial => _materialStack[^1].material;

        public IEnumerable<Material> Materials
        {
            get
            {
                for (int i = _materialStack.Count - 1; 0 <= i; --i)
                {
                    yield return _materialStack[i].material;
                }
            }
        }

        public IEnumerable<Color> Colors
        {
            get
            {
                for (int i = _colorStack.Count - 1; 0 <= i; --i)
                {
                    yield return _colorStack[i].color;
                }
            }
        }

        private bool Enabled => enabled && gameObject.activeInHierarchy;

        private readonly List<(Component component, Color color)> _colorStack = new();
        private readonly List<(Component component, Material material)> _materialStack = new();

        private readonly List<(Component component, Color color)> _colorStackCache = new();
        private readonly List<(Component component, Material material)> _materialStackCache = new();
        private readonly List<Material> _ownedMaterials = new();

        [SiblingComponent]
        [SerializeField]
        private SpriteRenderer _spriteRenderer;

        private bool _enabled;
        private bool _restoringMaterials;
        private Material _originalSharedMaterial;

        private static bool IsMaterialInStack(
            List<(Component component, Material material)> stack,
            Material material
        )
        {
            foreach ((Component component, Material material) entry in stack)
            {
                if (ReferenceEquals(entry.material, material))
                {
                    return true;
                }
            }

            return false;
        }

        public void PushColor(Component component, Color color, bool force = false)
        {
            if (component == this)
            {
                return;
            }

            if (!force && !Enabled)
            {
                return;
            }

            InternalPushColor(component, color);
        }

        public void PushBackColor(Component component, Color color, bool force = false)
        {
            if (component == this)
            {
                return;
            }

            if (!force && !Enabled)
            {
                return;
            }

            RemoveColor(component);
            _colorStack.Insert(1, (component, color));
            _spriteRenderer.color = CurrentColor;
        }

        public void PopColor(Component component)
        {
            RemoveColor(component);
            _spriteRenderer.color = CurrentColor;
        }

        public bool TryGetColor(Component component, out Color color)
        {
            foreach ((Component component, Color color) entry in _colorStack)
            {
                if (entry.component == component)
                {
                    color = entry.color;
                    return true;
                }
            }

            color = default;
            return false;
        }

        /// <summary>
        ///     Inserts a material as "first in the queue".
        /// </summary>
        /// <param name="component">Component that owns the material.</param>
        /// <param name="material">Material to use.</param>
        /// <param name="force">If true, overrides the enabled check.</param>
        /// <returns>The instanced material, if possible.</returns>
        /// <remarks>The metadata owns any material copy returned by this method.</remarks>
        public Material PushMaterial(Component component, Material material, bool force = false)
        {
            if (component == this)
            {
                return null;
            }

            if (!force && !Enabled)
            {
                return null;
            }

#if UNITY_EDITOR
            if (!Application.isPlaying)
            {
                return null;
            }
#endif
            return InternalPushMaterial(component, material);
        }

        /// <summary>
        ///     Inserts a material as "last in the queue".
        /// </summary>
        /// <param name="component">Component that owns the material.</param>
        /// <param name="material">Material to use.</param>
        /// <param name="force">If true, overrides the enabled check.</param>
        /// <returns>The instanced material, if possible.</returns>
        /// <remarks>The metadata owns any material copy returned by this method.</remarks>
        public Material PushBackMaterial(Component component, Material material, bool force = false)
        {
            if (component == this)
            {
                return null;
            }

            if (!force && !Enabled)
            {
                return null;
            }

#if UNITY_EDITOR
            if (!Application.isPlaying)
            {
                return null;
            }
#endif

            RemoveMaterial(component);
            _materialStack.Insert(1, (component, material));
            Material current = CurrentMaterial;
            if (!ReferenceEquals(_spriteRenderer.sharedMaterial, current))
            {
                Material instanced = ApplyMaterial(current);
                Component currentComponent = _materialStack[^1].component;
                _materialStack[^1] = (currentComponent, instanced);
            }

            ReleaseUnusedMaterials();
            return _materialStack[1].material;
        }

        public void PopMaterial(Component component)
        {
#if UNITY_EDITOR
            if (!Application.isPlaying)
            {
                return;
            }
#endif

            RemoveMaterial(component);
            Material instanced = ApplyMaterial(CurrentMaterial);
            Component currentComponent = _materialStack[^1].component;
            _materialStack[^1] = (currentComponent, instanced);
            ReleaseUnusedMaterials();
        }

        public bool TryGetMaterial(Component component, out Material material)
        {
            foreach ((Component component, Material material) entry in _materialStack)
            {
                if (entry.component == component)
                {
                    material = entry.material;
                    return true;
                }
            }

            material = default;
            return false;
        }

        private void InternalPushColor(Component component, Color color)
        {
            RemoveColor(component);
            _colorStack.Add((component, color));
            _spriteRenderer.color = CurrentColor;
        }

        private Material InternalPushMaterial(Component component, Material material)
        {
            RemoveMaterial(component);
            Material instanced = ApplyMaterial(material);
            _materialStack.Add((component, instanced));
            ReleaseUnusedMaterials();
            return instanced;
        }

        private Material ApplyMaterial(Material material)
        {
            if (IsOwnedMaterial(material))
            {
                _spriteRenderer.sharedMaterial = material;
                return material;
            }

            _spriteRenderer.material = material;
            Material instanced = _spriteRenderer.material;
            TrackMaterialCopy(material, instanced);
            return instanced;
        }

        private void Awake()
        {
            if (_spriteRenderer == null)
            {
                this.AssignSiblingComponents();
            }

            InternalPushColor(this, _spriteRenderer.color);
            _colorStackCache.AddRange(_colorStack);
            _originalSharedMaterial = _spriteRenderer.sharedMaterial;
            Material originalMaterial = _spriteRenderer.material;
            TrackMaterialCopy(_originalSharedMaterial, originalMaterial);
            _ = InternalPushMaterial(this, originalMaterial);
            _materialStackCache.AddRange(_materialStack);
        }

        private void OnEnable()
        {
            // Ignore the OnEnable call from when the object is first initialized
            if (!_enabled)
            {
                _enabled = true;
                return;
            }

            _colorStack.Clear();
            if (0 < _colorStackCache.Count)
            {
                _colorStack.Add(_colorStackCache[0]);
            }

            using PooledResource<List<(Component component, Color color)>> colorBufferResource =
                Buffers<(Component component, Color color)>.List.Get(
                    out List<(Component component, Color color)> colorBuffer
                );
            colorBuffer.AddRange(_colorStackCache);
            int colorBufferCount = colorBuffer.Count;
            for (int i = 1; i < colorBufferCount; ++i)
            {
                (Component component, Color color) entry = colorBuffer[i];
                PushColor(entry.component, entry.color, force: true);
            }

            bool wasRestoringMaterials = _restoringMaterials;
            _restoringMaterials = true;
            try
            {
                _materialStack.Clear();
                if (0 < _materialStackCache.Count)
                {
                    _materialStack.Add(_materialStackCache[0]);
                }

                using PooledResource<
                    List<(Component component, Material material)>
                > materialBufferResource = Buffers<(
                    Component component,
                    Material material
                )>.List.Get(out List<(Component component, Material material)> materialBuffer);
                materialBuffer.AddRange(_materialStackCache);
                int materialBufferCount = materialBuffer.Count;
                for (int i = 1; i < materialBufferCount; ++i)
                {
                    (Component component, Material material) entry = materialBuffer[i];
                    PushMaterial(entry.component, entry.material, force: true);
                }
            }
            finally
            {
                _restoringMaterials = wasRestoringMaterials;
            }
            ReleaseUnusedMaterials();
        }

        private void OnDisable()
        {
            using PooledResource<List<(Component component, Color color)>> colorBufferResource =
                Buffers<(Component component, Color color)>.List.Get(
                    out List<(Component component, Color color)> colorBuffer
                );
            colorBuffer.AddRange(_colorStack);
            for (int i = colorBuffer.Count - 1; 1 <= i; --i)
            {
                PopColor(colorBuffer[i].component);
            }

            _colorStackCache.Clear();
            _colorStackCache.AddRange(colorBuffer);

            using PooledResource<
                List<(Component component, Material material)>
            > materialBufferResource = Buffers<(Component component, Material material)>.List.Get(
                out List<(Component component, Material material)> materialBuffer
            );
            materialBuffer.AddRange(_materialStack);

            bool wasRestoringMaterials = _restoringMaterials;
            _restoringMaterials = true;
            try
            {
                for (int i = materialBuffer.Count - 1; 1 <= i; --i)
                {
                    PopMaterial(materialBuffer[i].component);
                }

                _materialStackCache.Clear();
                _materialStackCache.AddRange(materialBuffer);
            }
            finally
            {
                _restoringMaterials = wasRestoringMaterials;
            }
            ReleaseUnusedMaterials();
        }

        private void OnDestroy()
        {
            if (_spriteRenderer != null && IsOwnedMaterial(_spriteRenderer.sharedMaterial))
            {
                _spriteRenderer.sharedMaterial = _originalSharedMaterial;
            }

            foreach (Material material in _ownedMaterials)
            {
                material.Destroy();
            }
            _ownedMaterials.Clear();
        }

        private void TrackMaterialCopy(Material source, Material instance)
        {
            if (instance == null || ReferenceEquals(source, instance) || IsOwnedMaterial(instance))
            {
                return;
            }

            _ownedMaterials.Add(instance);
        }

        private bool IsOwnedMaterial(Material material)
        {
            foreach (Material owned in _ownedMaterials)
            {
                if (ReferenceEquals(owned, material))
                {
                    return true;
                }
            }

            return false;
        }

        private void ReleaseUnusedMaterials()
        {
            if (_restoringMaterials)
            {
                return;
            }

            Material current = _spriteRenderer != null ? _spriteRenderer.sharedMaterial : null;
            for (int i = _ownedMaterials.Count - 1; 0 <= i; --i)
            {
                Material material = _ownedMaterials[i];
                if (
                    ReferenceEquals(material, current)
                    || IsMaterialInStack(_materialStack, material)
                    || IsMaterialInStack(_materialStackCache, material)
                )
                {
                    continue;
                }

                _ownedMaterials.RemoveAt(i);
                material.Destroy();
            }
        }

        private void RemoveColor(Component component)
        {
            if (component == this)
            {
                return;
            }

            for (int i = _colorStack.Count - 1; 0 <= i; --i)
            {
                (Component component, Color color) stackEntry = _colorStack[i];
                if (stackEntry.component == component || stackEntry.component == null)
                {
                    _colorStack.RemoveAt(i);
                }
            }

            for (int i = _colorStackCache.Count - 1; 0 <= i; --i)
            {
                (Component component, Color color) stackEntry = _colorStackCache[i];
                if (stackEntry.component == component || stackEntry.component == null)
                {
                    _colorStackCache.RemoveAt(i);
                }
            }
        }

        private void RemoveMaterial(Component component)
        {
            if (component == this)
            {
                return;
            }

            for (int i = _materialStack.Count - 1; 0 <= i; --i)
            {
                (Component component, Material material) stackEntry = _materialStack[i];
                if (stackEntry.component == component || stackEntry.component == null)
                {
                    _materialStack.RemoveAt(i);
                }
            }

            for (int i = _materialStackCache.Count - 1; 0 <= i; --i)
            {
                (Component component, Material material) stackEntry = _materialStackCache[i];
                if (stackEntry.component == component || stackEntry.component == null)
                {
                    _materialStackCache.RemoveAt(i);
                }
            }
        }
    }
}
