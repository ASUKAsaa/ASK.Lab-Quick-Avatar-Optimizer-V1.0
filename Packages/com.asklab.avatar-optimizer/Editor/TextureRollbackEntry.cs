using System;

namespace ASK.Lab.AvatarOptimizer
{
    // Temporary in-memory transaction record used only if an apply operation fails midway.
    [Serializable]
    internal sealed class TextureRollbackEntry
    {
        public string assetPath;
        public int originalMaxTextureSize;
        public int optimizedMaxTextureSize;
    }
}
