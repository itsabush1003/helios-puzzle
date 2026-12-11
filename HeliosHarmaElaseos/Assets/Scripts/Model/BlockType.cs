namespace HeliosHarmaElaseos.Model
{
    /// <summary>
    /// Represents the tile type stored in the model grid.
    /// </summary>
    public enum BlockType
    {
        Empty,
        PhotoSphere,
        Sunspot,
        Special
    }

    public static class Extension4BlockType
    {
        public static bool CanClear(this BlockType type)
        {
            return type != BlockType.Empty && type != BlockType.PhotoSphere;
        }
    }
}
