// MIT License - Copyright (c) 2024 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Utils
{
    using System;
    using System.Collections.Generic;
    using Core.Attributes;
    using Core.Helper;
    using Tags;
    using UnityEngine;

    /// <summary>
    ///     Tracks sprite colors and materials by owner. Disabling suspends claims until the
    ///     next enable, when claims from destroyed components are discarded.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class SpriteRendererMetadata : MonoBehaviour
    {
        private static Dictionary<GameObject, SpriteRendererMetadata> _pendingByHost;

#if UNITY_EDITOR
        private static bool _reloadingScripts;
#endif

        // A sibling can read the original values before our first enable after a script reload.
        public Color OriginalColor => _colorStack.Count != 0 ? _colorStack[0].color : RendererColor;

        public Color CurrentColor =>
            ActiveColorCount != 0 ? _colorStack[ActiveColorCount - 1].color : RendererColor;

        public Material OriginalMaterial =>
            _materialStack.Count != 0 ? _materialStack[0].material : RendererMaterial;

        public Material CurrentMaterial =>
            ActiveMaterialCount != 0
                ? _materialStack[ActiveMaterialCount - 1].material
                : RendererMaterial;

        public IEnumerable<Material> Materials
        {
            get
            {
                for (int i = ActiveMaterialCount - 1; 0 <= i; --i)
                {
                    yield return _materialStack[i].material;
                }
            }
        }

        public IEnumerable<Color> Colors
        {
            get
            {
                for (int i = ActiveColorCount - 1; 0 <= i; --i)
                {
                    yield return _colorStack[i].color;
                }
            }
        }

        private Color RendererColor => _spriteRenderer != null ? _spriteRenderer.color : default;
        private Material RendererMaterial =>
            _spriteRenderer != null ? _spriteRenderer.sharedMaterial : null;

        private bool Enabled => enabled && gameObject.activeInHierarchy;

        private int ActiveColorCount => _colorStack.Count - _suspendedColors;
        private int ActiveMaterialCount => _materialStack.Count - _suspendedMaterials;

        private readonly List<(Component component, Color color)> _colorStack = new();
        private readonly List<(Component component, Material material)> _materialStack = new();

        private readonly List<Material> _ownedMaterials = new();

        [SiblingComponent]
        [SerializeField]
        private SpriteRenderer _spriteRenderer;

        private Material _originalSharedMaterial;
        private (GameObject host, LinkedListNode<Action> check) _pendingCleanup;

        private bool _receivedAwake;

        [NonSerialized]
        private bool _resolvingRenderer;

        /*
            Suspended claims follow the original and temporary forced claims in each list.
            Their offsets must reset with the readonly stacks on script reload.
        */
        [NonSerialized]
        private bool _suspended;

        [NonSerialized]
        private int _suspendedColors;

        [NonSerialized]
        private int _suspendedMaterials;

        internal static bool TryGetPendingOwner(GameObject host, out SpriteRendererMetadata owner)
        {
            owner = null;
            return _pendingByHost != null && _pendingByHost.TryGetValue(host, out owner);
        }

#if UNITY_EDITOR
        internal static void ReleasePendingHosts()
        {
            Dictionary<GameObject, SpriteRendererMetadata> pending = _pendingByHost;
            if (pending == null)
            {
                return;
            }

            // Detach first so each release can unlink its check without modifying this collection.
            ClearPendingIndex();
            foreach (SpriteRendererMetadata owner in pending.Values)
            {
                owner.ReleaseForEditorReload();
            }
        }

        [UnityEditor.InitializeOnLoadMethod]
        private static void RegisterForScriptReload()
        {
            UnityEditor.AssemblyReloadEvents.beforeAssemblyReload -= BeforeScriptReload;
            UnityEditor.AssemblyReloadEvents.beforeAssemblyReload += BeforeScriptReload;
        }

        private static void BeforeScriptReload()
        {
            // Later callbacks must not recreate copies. The new domain resets this flag.
            _reloadingScripts = true;

            // Pending wrappers can outlive their native object and disappear from Unity searches.
            ReleasePendingHosts();
            if (!Application.isPlaying)
            {
                return;
            }

            // Search only on reload. Avoid holding every sprite in another static collection.
            foreach (
                SpriteRendererMetadata owner in Resources.FindObjectsOfTypeAll<SpriteRendererMetadata>()
            )
            {
                if (
                    owner != null
                    && owner._materialStack.Count != 0
                    && Application.IsPlaying(owner)
                )
                {
                    owner.ReleaseForEditorReload();
                }
            }
        }

        private static void OnPlayModeChanged(UnityEditor.PlayModeStateChange state)
        {
            if (
                state == UnityEditor.PlayModeStateChange.ExitingPlayMode
                || state == UnityEditor.PlayModeStateChange.EnteredEditMode
            )
            {
                ReleasePendingHosts();
            }
        }
#endif

        private static void ClearPendingIndex()
        {
            _pendingByHost = null;
#if UNITY_EDITOR
            UnityEditor.EditorApplication.playModeStateChanged -= OnPlayModeChanged;
#endif
        }

        private static bool IsMaterialInStack(
            List<(Component component, Material material)> stack,
            Material material
        )
        {
            for (int i = 0, count = stack.Count; i < count; ++i)
            {
                if (ReferenceEquals(stack[i].material, material))
                {
                    return true;
                }
            }

            return false;
        }

        private static void RemoveClaims<T>(
            List<(Component component, T value)> stack,
            Component component,
            ref int suspended
        )
        {
            int count = stack.Count;
            int active = count - suspended;
            for (int i = count - 1; 1 <= i; --i)
            {
                Component owner = stack[i].component;
                // Identity selects a claim. Unity's null check also retires destroyed owners.
                if (ReferenceEquals(owner, component) || owner == null)
                {
                    if (active <= i)
                    {
                        --suspended;
                    }
                    stack.RemoveAt(i);
                }
            }
        }

        public void PushColor(Component component, Color color, bool force = false)
        {
            if (!PreparePush(component, force))
            {
                return;
            }

            RestoreIfActive();
            RemoveColor(component);
            _colorStack.Insert(ActiveColorCount, (component, color));
            _spriteRenderer.color = color;
        }

        public void PushBackColor(Component component, Color color, bool force = false)
        {
            if (!PreparePush(component, force))
            {
                return;
            }

            RestoreIfActive();
            RemoveColor(component);
            _colorStack.Insert(1, (component, color));
            _spriteRenderer.color = CurrentColor;
        }

        public void PopColor(Component component)
        {
            if (_colorStack.Count == 0)
            {
                return;
            }

            RestoreIfActive();
            RemoveColor(component);
            if (_spriteRenderer != null)
            {
                _spriteRenderer.color = CurrentColor;
            }
        }

        public bool TryGetColor(Component component, out Color color)
        {
            for (int i = 0, count = ActiveColorCount; i < count; ++i)
            {
                (Component component, Color color) entry = _colorStack[i];
                if (ReferenceEquals(entry.component, component))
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
            if (!PreparePush(component, force))
            {
                return null;
            }

#if UNITY_EDITOR
            if (!Application.isPlaying)
            {
                return null;
            }
#endif
            // Check before restoring. A temporary copy can still be awaiting transfer.
            int ownedCount = _ownedMaterials.Count;
            if (
                _materialStack.Count == 1
                && (
                    ownedCount == 0
                    || (ownedCount == 1 && ReferenceEquals(_ownedMaterials[0], OriginalMaterial))
                )
            )
            {
                RestoreIfActive();
                Material first = ApplyMaterial(material);
                _materialStack.Add((component, first));
                return first;
            }

            RestoreIfActive(deferMaterialRelease: true);
            RemoveMaterial(component);
            Material instanced = ApplyMaterial(material);
            _materialStack.Insert(ActiveMaterialCount, (component, instanced));
            ReleaseUnusedMaterials();
            return instanced;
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
            if (!PreparePush(component, force))
            {
                return null;
            }

#if UNITY_EDITOR
            if (!Application.isPlaying)
            {
                return null;
            }
#endif

            RestoreIfActive(deferMaterialRelease: true);
            RemoveMaterial(component);
            _materialStack.Insert(1, (component, material));
            if (!ReferenceEquals(_spriteRenderer.sharedMaterial, CurrentMaterial))
            {
                ApplyCurrentMaterial();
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

            if (_materialStack.Count == 0)
            {
                return;
            }

            RestoreIfActive();
            RemoveMaterial(component);
            ApplyCurrentMaterial();
            ReleaseUnusedMaterials();
        }

        public bool TryGetMaterial(Component component, out Material material)
        {
            for (int i = 0, count = ActiveMaterialCount; i < count; ++i)
            {
                (Component component, Material material) entry = _materialStack[i];
                if (ReferenceEquals(entry.component, component))
                {
                    material = entry.material;
                    return true;
                }
            }

            material = default;
            return false;
        }

#if UNITY_EDITOR
        internal void ReleaseForEditorReload()
        {
            ReleaseResources();
            // A never-active object may survive when scene and domain reload are disabled.
            _colorStack.Clear();
            _materialStack.Clear();
            _originalSharedMaterial = null;
            _suspendedColors = 0;
            _suspendedMaterials = 0;
            _suspended = false;
        }
#endif

        private void ApplyCurrentMaterial()
        {
            if (_spriteRenderer == null)
            {
                return;
            }

            int index = ActiveMaterialCount - 1;
            (Component owner, Material material) = _materialStack[index];
            Material applied = ApplyMaterial(material);
            if (!ReferenceEquals(applied, material))
            {
                _materialStack[index] = (owner, applied);
            }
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
            _receivedAwake = true;
            if (_materialStack.Count == 0)
            {
                if (!TryCaptureOriginal())
                {
                    // A repair can arrive before our first enable.
                    _suspended = true;
                }
            }
            else if (!Enabled)
            {
                CancelPendingCleanup();
                if (!_suspended)
                {
                    SuspendClaims();
                }
            }
        }

        private bool PreparePush(Component component, bool force)
        {
#if UNITY_EDITOR
            if (_reloadingScripts)
            {
                return false;
            }
#endif
            if (component == this || (!force && !Enabled))
            {
                return false;
            }

            if (_materialStack.Count != 0)
            {
                // A sibling may force a temporary claim before our OnDisable runs.
                if (force)
                {
                    SuspendIfInactive();
                }
                return _spriteRenderer != null;
            }

#if UNITY_EDITOR
            if (!Application.isPlaying)
            {
                return false;
            }
#endif

            if (!TryCaptureOriginal() || (!force && !Enabled))
            {
                return false;
            }

            // Unity can skip OnDestroy for a claim made before our first Awake.
            if (!_receivedAwake && _pendingCleanup.check == null)
            {
                WatchUntilAwake();
            }
            else if (_receivedAwake && !_suspended)
            {
                // A sibling can interrupt the first enable after a script reload.
                WatchPendingActivation();
            }
            return true;
        }

        private bool TryCaptureOriginal()
        {
#if UNITY_EDITOR
            if (_reloadingScripts)
            {
                return false;
            }
#endif
            if (_spriteRenderer == null && !TryGetComponent(out _spriteRenderer))
            {
                if (!TryResolveMissingRenderer())
                {
                    return false;
                }

                // A diagnostic callback may have repaired the reference and pushed a claim.
                if (_materialStack.Count != 0)
                {
                    SuspendIfInactive();
                    return true;
                }
            }

            // A replacement can arrive on the same object before the next cleanup poll.
            if (
                _pendingByHost != null
                && _pendingByHost.TryGetValue(gameObject, out SpriteRendererMetadata pending)
            )
            {
                pending.CheckPendingActivation();
            }

            // Preserve a pending enable if this is a repair after a failed capture.
            _suspended = _suspended || !Enabled;
            _colorStack.Add((this, _spriteRenderer.color));
            _originalSharedMaterial = _spriteRenderer.sharedMaterial;
            Material originalMaterial = _spriteRenderer.material;
            TrackMaterialCopy(_originalSharedMaterial, originalMaterial);
            _materialStack.Add((this, originalMaterial));
            return true;
        }

        private bool TryResolveMissingRenderer()
        {
            if (_resolvingRenderer)
            {
                return false;
            }
            _resolvingRenderer = true;
            try
            {
                this.AssignSiblingComponents();
                return this != null && _spriteRenderer != null;
            }
            finally
            {
                _resolvingRenderer = false;
            }
        }

        private void OnEnable()
        {
#if UNITY_EDITOR
            // Unity calls OnEnable without another Awake after a script reload.
            if (
                _receivedAwake
                && _materialStack.Count == 0
                && _spriteRenderer != null
                && Application.isPlaying
            )
            {
                TryCaptureOriginal();
            }
#endif
            if (_pendingCleanup.check?.List != null)
            {
                CancelPendingCleanup();
                if (!_suspended)
                {
                    // A sibling may have replaced the renderer or lost an owner since the push.
                    MarkClaimsSuspended();
                }
            }
            if (_suspended && Enabled)
            {
                RestoreClaims(deferMaterialRelease: false);
            }
        }

        private void RestoreIfActive(bool deferMaterialRelease = false)
        {
            // A sibling can push or pop from its OnEnable before ours runs.
            if (_suspended && Enabled)
            {
                RestoreClaims(deferMaterialRelease);
                // Disabling us in that callback can suppress both OnEnable and OnDisable.
                if (_receivedAwake)
                {
                    WatchPendingActivation();
                }
            }
        }

        private void RestoreClaims(bool deferMaterialRelease)
        {
            // Update both stacks even if the renderer was removed while disabled.
            _suspended = false;
            bool restoreColor = 1 < _colorStack.Count;
            bool restoreMaterial = 1 < _materialStack.Count;
            if (restoreColor)
            {
                int temporary = ActiveColorCount - 1;
                if (0 < temporary)
                {
                    _colorStack.RemoveRange(1, temporary);
                }
                _suspendedColors = 0;
                RemoveColor(null);
            }

            if (restoreMaterial)
            {
                int temporary = ActiveMaterialCount - 1;
                if (0 < temporary)
                {
                    _materialStack.RemoveRange(1, temporary);
                }
                _suspendedMaterials = 0;
                RemoveMaterial(null);
            }

            if (restoreColor && _spriteRenderer != null)
            {
                _spriteRenderer.color = CurrentColor;
            }

            if (restoreMaterial)
            {
                ApplyCurrentMaterial();
                // A push can claim the temporary copy before releasing unused materials.
                if (!deferMaterialRelease)
                {
                    ReleaseUnusedMaterials();
                }
            }
        }

        private void SuspendIfInactive()
        {
            // Unity can skip OnDisable if a callback disables us before the first OnEnable.
            if (!_suspended && !Enabled)
            {
                SuspendClaims();
            }
        }

        private void OnDisable()
        {
            if (!_suspended)
            {
                SuspendClaims();
            }
        }

        private void MarkClaimsSuspended()
        {
            _suspended = true;
            _suspendedColors = Mathf.Max(0, _colorStack.Count - 1);
            _suspendedMaterials = Mathf.Max(0, _materialStack.Count - 1);
        }

        private void SuspendClaims()
        {
            MarkClaimsSuspended();
            if (_spriteRenderer == null)
            {
                return;
            }

            if (0 < _suspendedColors)
            {
                _spriteRenderer.color = OriginalColor;
            }

            if (0 < _suspendedMaterials)
            {
                _spriteRenderer.sharedMaterial = OriginalMaterial;
            }
        }

        private void WatchUntilAwake()
        {
            if (_pendingByHost == null)
            {
                _pendingByHost = new Dictionary<GameObject, SpriteRendererMetadata>(
                    ReferenceIdentityComparer<GameObject>.Instance
                );
#if UNITY_EDITOR
                UnityEditor.EditorApplication.playModeStateChanged += OnPlayModeChanged;
#endif
            }

            // The renderer may be replaced before Awake, but the component's host is stable.
            GameObject host = gameObject;
            _pendingByHost[host] = this;
            _pendingCleanup.host = host;
            WatchPendingActivation();
        }

        private void WatchPendingActivation()
        {
            _pendingCleanup.check ??= new LinkedListNode<Action>(CheckPendingActivation);
            PendingEffectCleanup.Watch(_pendingCleanup.check);
        }

        private void CheckPendingActivation()
        {
            if (this == null)
            {
                ReleaseResources();
            }
            else if (_receivedAwake)
            {
                CancelPendingCleanup();
                SuspendIfInactive();
            }
        }

        private void CancelPendingCleanup()
        {
            if (_pendingCleanup.check == null)
            {
                return;
            }

            PendingEffectCleanup.Cancel(_pendingCleanup.check);
            GameObject host = _pendingCleanup.host;
            _pendingCleanup.host = null;
            if (
                !ReferenceEquals(host, null)
                && TryGetPendingOwner(host, out SpriteRendererMetadata owner)
                && ReferenceEquals(owner, this)
            )
            {
                _pendingByHost.Remove(host);
                if (_pendingByHost.Count == 0)
                {
                    ClearPendingIndex();
                }
            }
        }

        private void OnDestroy()
        {
            ReleaseResources();
        }

        private void ReleaseResources()
        {
            CancelPendingCleanup();
            _pendingCleanup = default;
            if (_spriteRenderer != null)
            {
                if (1 < ActiveColorCount && _spriteRenderer.color == CurrentColor)
                {
                    _spriteRenderer.color = OriginalColor;
                }

                if (IsOwnedMaterial(_spriteRenderer.sharedMaterial))
                {
                    _spriteRenderer.sharedMaterial = _originalSharedMaterial;
                }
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
            Material current = _spriteRenderer != null ? _spriteRenderer.sharedMaterial : null;
            for (int i = _ownedMaterials.Count - 1; 0 <= i; --i)
            {
                Material material = _ownedMaterials[i];
                if (
                    ReferenceEquals(material, current)
                    || IsMaterialInStack(_materialStack, material)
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
            RemoveClaims(_colorStack, component, ref _suspendedColors);
        }

        private void RemoveMaterial(Component component)
        {
            RemoveClaims(_materialStack, component, ref _suspendedMaterials);
        }
    }
}
