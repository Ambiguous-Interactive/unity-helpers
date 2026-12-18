// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Editor.Utils
{
#if UNITY_EDITOR
    using System;
    using System.Collections.Generic;
    using System.Globalization;
    using System.Text;

    public static partial class SceneCanonicalizer
    {
        private sealed class SceneDocument
        {
            internal int _classId;
            internal long _fileId;
            internal bool _stripped;
            internal string _source;
            internal int _start;
            internal int _length;
            internal bool _appendNewline;
            internal long _gameObjectId;
            internal int _componentOrdinal;
            internal bool _componentOrdinalAssigned;
            internal long _fatherId;
            internal int _childIndex;
            internal bool _hasChildIndex;
            internal int _rootIndex;
            internal string _name;
            internal string _hierarchyPath;
            internal string _key;
            internal string _normalized;
            internal long _newFileId;
        }
    }
#endif
}
